using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2DacAndLedTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ CreatePlatform(ArduinoVentunoQCompanion companion)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", () => companion);
    }

    private static ArduinoVentunoQ CreateUnavailablePlatform()
    {
        var platform = new ArduinoVentunoQ(
            ValidCompatible,
            "Arduino Ventuno Q",
            () => throw new BridgeTransportException("router socket missing"));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        Assert.Equal(ArduinoVentunoQBridgeState.Unavailable, platform.BridgeStatus.State);
        return platform;
    }

    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static ArduinoVentunoQ.BridgePin CreateBridgePin(int logicalPin, string name, params IChannelInfo[] channels)
    {
        return new ArduinoVentunoQ.BridgePin(
            null,
            name,
            name,
            logicalPin,
            channels.Length == 0 ? null : channels);
    }

    private static ArduinoVentunoQ.BridgePin CreateBridgePinFromPlatform(ArduinoVentunoQ platform, string name)
    {
        return Assert.IsType<ArduinoVentunoQ.BridgePin>(platform.GetPin(name));
    }

    private static void AddDigitalChannel(List<IChannelInfo> channels, string name)
    {
        channels.Add(new DigitalChannelInfo(name));
    }

    private static void AddAnalogChannel(List<IChannelInfo> channels, string name, bool outputCapable)
    {
        channels.Add(new AnalogChannelInfo(name, 12, inputCapable: true, outputCapable));
    }

    [Fact]
    public async Task CreateAnalogOutputPort_Supports_A0_And_A1_And_Writes_Expected_Values()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        using var dac0 = Assert.IsType<ArduinoVentunoQ.BridgeAnalogOutputPort>(
            platform.CreateAnalogOutputPort(platform.GetPin("A0")));
        using var dac1 = Assert.IsType<ArduinoVentunoQ.BridgeAnalogOutputPort>(
            platform.CreateAnalogOutputPort(platform.GetPin("D15")));

        await dac0.GenerateOutput(0U);
        await dac0.GenerateOutput(4095U);
        await dac0.GenerateOutput(new Voltage(1.65d, Voltage.UnitType.Volts));
        await dac0.GenerateOutput(new Voltage(2.5d, Voltage.UnitType.Volts), 5.0d);
        await dac1.GenerateOutput(ArduinoVentunoQCompanion.DacMaxRawValue);

        var dacRequests = requests.Where(r => r.Method == ArduinoVentunoQCompanion.DacWriteMethod).ToArray();
        Assert.Equal(5, dacRequests.Length);
        Assert.Equal(new[] { 0, 4095, 2048, 2048, 4095 }, dacRequests.Select(r => r.Parameters[1].AsInt32()).ToArray());
        Assert.Equal(new[] { 14, 14, 14, 14, 15 }, dacRequests.Select(r => r.Parameters[0].AsInt32()).ToArray());
    }

    [Fact]
    public async Task AnalogOutputPort_Validates_Raw_Voltage_And_Reference_Values()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true));

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        using var port = Assert.IsType<ArduinoVentunoQ.BridgeAnalogOutputPort>(
            platform.CreateAnalogOutputPort(platform.GetPin("A0")));

        var raw = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.GenerateOutput(4096U));
        Assert.Equal("digitalValue", raw.ParamName);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.GenerateOutput(new Voltage(-0.1d, Voltage.UnitType.Volts)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.GenerateOutput(new Voltage(3.31d, Voltage.UnitType.Volts)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.GenerateOutput(new Voltage(1.0d, Voltage.UnitType.Volts), 0d));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.GenerateOutput(new Voltage(1.0d, Voltage.UnitType.Volts), double.NaN));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.GenerateOutput(new Voltage(1.0d, Voltage.UnitType.Volts), -1d));
    }

    [Fact]
    public async Task AnalogOutputPort_Propagates_Rpc_Error_Timeout_And_Disconnect()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => method switch
            {
                ArduinoVentunoQCompanion.InfoMethod => Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion),
                ArduinoVentunoQCompanion.DacWriteMethod => Task.FromException<object?>(
                    new BridgeRpcException(ArduinoVentunoQCompanion.DacErrorCode, "dac fault")),
                _ => Task.FromResult<object?>(true)
            });
            await using var client = CreateClient(endpoint);
            var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
            platform.Initialize(MeadowPlatform.EmbeddedLinux);
            using var port = platform.CreateAnalogOutputPort(platform.GetPin("A0"));

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => port.GenerateOutput(123U));
            Assert.Equal(ArduinoVentunoQCompanion.DacErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.DacWriteMethod, error.Method);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) => method switch
            {
                ArduinoVentunoQCompanion.InfoMethod => Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion),
                ArduinoVentunoQCompanion.DacWriteMethod => never.Task,
                _ => Task.FromResult<object?>(true)
            });
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
            platform.Initialize(MeadowPlatform.EmbeddedLinux);
            using var port = platform.CreateAnalogOutputPort(platform.GetPin("A0"));

            var timeout = await Assert.ThrowsAsync<BridgeTimeoutException>(() => port.GenerateOutput(123U));
            Assert.Contains(ArduinoVentunoQCompanion.DacWriteMethod, timeout.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var pin = CreateBridgePin(
                14,
                "A0",
                new DigitalChannelInfo("A0"),
                new AnalogChannelInfo("A0", ArduinoVentunoQCompanion.DacResolutionBits, inputCapable: true, outputCapable: true));
            using var port = new ArduinoVentunoQ.BridgeAnalogOutputPort(pin, companion);
            var call = port.GenerateOutput(123U);
            var request = await endpoint.ReadRequestAsync();
            Assert.Equal(ArduinoVentunoQCompanion.DacWriteMethod, request[2].AsString());
            await endpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }
    }

    [Fact]
    public async Task AnalogOutputPort_Disposes_Once_And_Throws_After_Dispose()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var disposeCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
            Task.FromResult<object?>(true));
        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var pin = CreateBridgePin(
            14,
            "A0",
            new DigitalChannelInfo("A0"),
            new AnalogChannelInfo("A0", ArduinoVentunoQCompanion.DacResolutionBits, inputCapable: true, outputCapable: true));
        var port = new ArduinoVentunoQ.BridgeAnalogOutputPort(pin, companion, () => Interlocked.Increment(ref disposeCount));

        await port.GenerateOutput(1U);
        port.Dispose();
        port.Dispose();

        Assert.Equal(1, Volatile.Read(ref disposeCount));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => port.GenerateOutput(1U));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => port.GenerateOutput(new Voltage(1d, Voltage.UnitType.Volts)));
    }

    [Fact]
    public void BridgeAnalogOutputPort_Rejects_Pins_Without_Output_Capable_Analog_Channel()
    {
        var companion = new ArduinoVentunoQCompanion(new ArduinoRouterClient(
            _ => ValueTask.FromException<IBridgeTransport>(new IOException("unused")),
            TimeSpan.FromSeconds(1)));
        var digitalOnly = CreateBridgePin(14, "A0", new DigitalChannelInfo("A0"));
        var inputOnlyAnalog = CreateBridgePin(
            16,
            "A2",
            new DigitalChannelInfo("A2"),
            new AnalogChannelInfo("A2", 12, inputCapable: true, outputCapable: false));

        var digitalException = Assert.Throws<ArgumentException>(() =>
            new ArduinoVentunoQ.BridgeAnalogOutputPort(digitalOnly, companion));
        Assert.Contains("analog output", digitalException.Message, StringComparison.OrdinalIgnoreCase);

        var analogException = Assert.Throws<ArgumentException>(() =>
            new ArduinoVentunoQ.BridgeAnalogOutputPort(inputOnlyAnalog, companion));
        Assert.Contains("analog output", analogException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAnalogOutputPort_Rejects_Unsupported_Pins_And_Unavailable_Bridge()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Throws<ArgumentNullException>(() => platform.CreateAnalogOutputPort(null!));

        var led = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogOutputPort(platform.GetPin("pca963x:red")));
        Assert.Contains("analog output", led.Message, StringComparison.OrdinalIgnoreCase);

        var button = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogOutputPort(platform.GetPin("UserButton")));
        Assert.Contains("DAC", button.Message, StringComparison.OrdinalIgnoreCase);

        var mcLed = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogOutputPort(platform.GetPin("McLed1Red")));
        Assert.Contains("DAC", mcLed.Message, StringComparison.OrdinalIgnoreCase);

        var d3 = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogOutputPort(platform.GetPin("D3")));
        Assert.Contains("A0/DAC0", d3.Message, StringComparison.Ordinal);
        Assert.Contains("A1/DAC1", d3.Message, StringComparison.Ordinal);

        var unavailable = CreateUnavailablePlatform();
        Assert.Throws<ArgumentNullException>(() => unavailable.CreateAnalogOutputPort(null!));
        var ledUnavailable = Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateAnalogOutputPort(unavailable.GetPin("pca963x:red")));
        Assert.Contains("analog output", ledUnavailable.Message, StringComparison.OrdinalIgnoreCase);
        var nonDacUnavailable = Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateAnalogOutputPort(CreateBridgePin(3, "D3")));
        Assert.Contains("DAC-capable", nonDacUnavailable.Message, StringComparison.OrdinalIgnoreCase);

        var dacPin = CreateBridgePin(
            14,
            "A0",
            new DigitalChannelInfo("A0"),
            new AnalogChannelInfo("A0", 12, inputCapable: true, outputCapable: true));
        var bridgeUnavailable = Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateAnalogOutputPort(dacPin));
        Assert.Contains("Bridge", bridgeUnavailable.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", bridgeUnavailable.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAnalogOutputPort_Tracks_Dac_And_Analog_Input_Conflicts()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var a0 = platform.GetPin("A0");
        var a1 = platform.GetPin("A1");

        var dac = platform.CreateAnalogOutputPort(a0);
        var duplicate = Assert.Throws<InvalidOperationException>(() => platform.CreateAnalogOutputPort(a0));
        Assert.Contains("already has an active DAC", duplicate.Message, StringComparison.OrdinalIgnoreCase);

        var blockedInput = Assert.Throws<InvalidOperationException>(() => platform.CreateAnalogInputPort(a0, null));
        Assert.Contains("DAC", blockedInput.Message, StringComparison.OrdinalIgnoreCase);

        dac.Dispose();
        var input = platform.CreateAnalogInputPort(a0, null);
        var blockedDac = Assert.Throws<InvalidOperationException>(() => platform.CreateAnalogOutputPort(a0));
        Assert.Contains("analog input", blockedDac.Message, StringComparison.OrdinalIgnoreCase);
        var array = platform.CreateAnalogInputArray(a0, a0);

        var arrayBlockedByDac = platform.CreateAnalogOutputPort(a1);
        var arrayConflict = Assert.Throws<InvalidOperationException>(() => platform.CreateAnalogInputArray(a1));
        Assert.Contains("DAC", arrayConflict.Message, StringComparison.OrdinalIgnoreCase);
        arrayBlockedByDac.Dispose();

        input.Dispose();
        input.Dispose();
        var stillReserved = Assert.Throws<InvalidOperationException>(() => platform.CreateAnalogOutputPort(a0));
        Assert.Contains("analog input", stillReserved.Message, StringComparison.OrdinalIgnoreCase);
        Assert.IsAssignableFrom<IDisposable>(array).Dispose();
        using var recreated = platform.CreateAnalogOutputPort(a0);
        Assert.IsType<ArduinoVentunoQ.BridgeAnalogOutputPort>(recreated);
    }

    [Fact]
    public async Task McLed_Pins_Expose_Verified_Logical_Channels_And_Resolve_Case_Insensitively()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var expected = new (string Name, int LedIndex, int Channel, string Color)[]
        {
            ("McLed1Red", 0, 0, "Red"),
            ("McLed1Green", 0, 1, "Green"),
            ("McLed1Blue", 0, 2, "Blue"),
            ("McLed2Red", 1, 0, "Red"),
            ("McLed2Green", 1, 1, "Green"),
            ("McLed2Blue", 1, 2, "Blue"),
            ("McLed3Red", 2, 0, "Red"),
            ("McLed3Green", 2, 1, "Green"),
            ("McLed3Blue", 2, 2, "Blue"),
            ("McLed4Red", 3, 0, "Red"),
            ("McLed4Green", 3, 1, "Green"),
            ("McLed4Blue", 3, 2, "Blue")
        };

        Assert.Equal(40, platform.Pins.AllPins.Count);
        Assert.DoesNotContain(platform.Pins.AllPins, p => p is ArduinoVentunoQ.McLedPin);

        foreach (var entry in expected)
        {
            var pin = Assert.IsType<ArduinoVentunoQ.McLedPin>(platform.GetPin(entry.Name));
            Assert.Equal(entry.Name, pin.Name);
            Assert.Equal(entry.Name, pin.Key);
            Assert.Equal(entry.LedIndex, pin.LedIndex);
            Assert.Equal(entry.Channel, pin.Channel);
            Assert.Equal(entry.Color, pin.Color);
            Assert.True(pin.ActiveLow);
            var lower = Assert.IsType<ArduinoVentunoQ.McLedPin>(platform.GetPin(entry.Name.ToLowerInvariant()));
            Assert.Equal(pin.LedIndex, lower.LedIndex);
            Assert.Equal(pin.Channel, lower.Channel);
            Assert.IsType<ArduinoVentunoQ.McLedPin>(platform.Pins.ResolveExtendedPin(entry.Name.ToUpperInvariant()));

            var channel = Assert.Single(pin.SupportedChannels!);
            var digital = Assert.IsType<DigitalChannelInfo>(channel);
            Assert.False(digital.InputCapable);
            Assert.True(digital.OutputCapable);
            Assert.False(digital.InterruptCapable);
            Assert.False(digital.PullDownCapable);
            Assert.False(digital.PullUpCapable);
            Assert.True(digital.InverseLogic);
        }

        var unavailable = CreateUnavailablePlatform();
        Assert.Equal(12, unavailable.Pins.AllPins.Count);
        Assert.IsType<ArduinoVentunoQ.McLedPin>(unavailable.GetPin("mcled4blue"));
        Assert.Throws<KeyNotFoundException>(() => unavailable.GetPin("McLed5Red"));
    }

    [Fact]
    public async Task CreateDigitalOutputPort_For_All_McLed_Channels_Uses_Logical_ActiveLow_State()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<object?[]>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoVentunoQCompanion.McLedWriteMethod)
            {
                lock (requests)
                {
                    requests.Add(parameters.ToArray());
                }

                return Task.FromResult<object?>(true);
            }

            return Task.FromResult<object?>(true);
        });
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var names = new[]
        {
            "McLed1Red", "McLed1Green", "McLed1Blue",
            "McLed2Red", "McLed2Green", "McLed2Blue",
            "McLed3Red", "McLed3Green", "McLed3Blue",
            "McLed4Red", "McLed4Green", "McLed4Blue"
        };

        for (var i = 0; i < names.Length; i++)
        {
            var pin = platform.GetPin(names[i]);
            using var port = Assert.IsType<ArduinoVentunoQ.McLedOutputPort>(
                platform.CreateDigitalOutputPort(pin, initialState: true));
            Assert.True(port.State);
            port.State = false;
            Assert.False(port.State);
        }

        lock (requests)
        {
            Assert.Equal(24, requests.Count);
            for (var i = 0; i < names.Length; i++)
            {
                var created = requests[i * 2];
                var toggled = requests[i * 2 + 1];
                Assert.Equal(i / 3, created[0].AsInt32());
                Assert.Equal(i % 3, created[1].AsInt32());
                Assert.True(created[2].AsBoolean());
                Assert.Equal(i / 3, toggled[0].AsInt32());
                Assert.Equal(i % 3, toggled[1].AsInt32());
                Assert.False(toggled[2].AsBoolean());
            }
        }
    }

    [Fact]
    public async Task McLedOutputPort_Propagates_Rpc_Error_Timeout_And_Disconnect_And_Preserves_State()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            var failWrites = false;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                if (method == ArduinoVentunoQCompanion.McLedWriteMethod && failWrites)
                {
                    return Task.FromException<object?>(
                        new BridgeRpcException(ArduinoVentunoQCompanion.McLedErrorCode, "mcled fault"));
                }

                return Task.FromResult<object?>(true);
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var pin = new ArduinoVentunoQ.McLedPin(
                null,
                "McLed1Red",
                "McLed1Red",
                0,
                0,
                new[] { new DigitalChannelInfo("McLed1Red", false, true, false, false, false, inverseLogic: true) });
            using var port = new ArduinoVentunoQ.McLedOutputPort(pin, companion, initialState: false);
            failWrites = true;

            var error = Assert.Throws<BridgeRpcException>(() => port.State = true);
            Assert.Equal(ArduinoVentunoQCompanion.McLedErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.McLedWriteMethod, error.Method);
            Assert.False(port.State);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var mode = 0;
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                if (method != ArduinoVentunoQCompanion.McLedWriteMethod)
                {
                    return Task.FromResult<object?>(true);
                }

                return mode == 0 ? Task.FromResult<object?>(true) : never.Task;
            });
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);
            var pin = new ArduinoVentunoQ.McLedPin(
                null,
                "McLed1Green",
                "McLed1Green",
                0,
                1,
                new[] { new DigitalChannelInfo("McLed1Green", false, true, false, false, false, inverseLogic: true) });
            using var port = new ArduinoVentunoQ.McLedOutputPort(pin, companion, initialState: true);
            mode = 1;

            var timeout = Assert.Throws<BridgeTimeoutException>(() => port.State = false);
            Assert.Contains(ArduinoVentunoQCompanion.McLedWriteMethod, timeout.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True(port.State);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(true));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var pin = new ArduinoVentunoQ.McLedPin(
                null,
                "McLed1Blue",
                "McLed1Blue",
                0,
                2,
                new[] { new DigitalChannelInfo("McLed1Blue", false, true, false, false, false, inverseLogic: true) });
            using var port = new ArduinoVentunoQ.McLedOutputPort(pin, companion, initialState: false);
            await endpoint.DisposeAsync();

            Assert.Throws<BridgeTransportException>(() => port.State = true);
            Assert.False(port.State);
        }
    }

    [Fact]
    public async Task McLedOutputPort_Rejects_Invalid_Pins_Output_Types_And_Disposed_Writes()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref requests);
            return method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true);
        });
        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var platform = CreatePlatform(companion);
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var validPin = Assert.IsType<ArduinoVentunoQ.McLedPin>(platform.GetPin("McLed1Red"));
        var beforeRejects = Volatile.Read(ref requests);

        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalOutputPort(validPin, false, OutputType.OpenDrain));

        var invalidIndexPin = new ArduinoVentunoQ.McLedPin(
            null,
            "McLedBad",
            "McLedBad",
            4,
            0,
            new[] { new DigitalChannelInfo("McLedBad", false, true, false, false, false, inverseLogic: true) });
        var ledException = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateDigitalOutputPort(invalidIndexPin));
        Assert.Equal("pin", ledException.ParamName);

        var invalidChannelPin = new ArduinoVentunoQ.McLedPin(
            null,
            "McLedBadChannel",
            "McLedBadChannel",
            0,
            3,
            new[] { new DigitalChannelInfo("McLedBadChannel", false, true, false, false, false, inverseLogic: true) });
        var channelException = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateDigitalOutputPort(invalidChannelPin));
        Assert.Equal("pin", channelException.ParamName);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.McLedOutputPort(invalidIndexPin, companion, false));
        Assert.Throws<PlatformNotSupportedException>(() =>
            new ArduinoVentunoQ.McLedOutputPort(validPin, companion, false, OutputType.OpenDrain));
        Assert.Equal(beforeRejects, Volatile.Read(ref requests));

        var port = new ArduinoVentunoQ.McLedOutputPort(validPin, companion, false);
        port.Dispose();
        Assert.Throws<ObjectDisposedException>(() => port.State = true);
    }

    [Fact]
    public async Task McLed_Input_Pwm_Analog_And_Interrupt_Use_Are_Explicitly_Unsupported()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(true));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var pin = Assert.IsType<ArduinoVentunoQ.McLedPin>(platform.GetPin("McLed2Green"));

        var input = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateDigitalInputPort(pin));
        Assert.Contains("active-low", input.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("input", input.Message, StringComparison.OrdinalIgnoreCase);

        var pwm = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(pin, new Frequency(1000d, Frequency.UnitType.Hertz)));
        Assert.Contains("brightness", pwm.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PWM", pwm.Message, StringComparison.OrdinalIgnoreCase);

        var analog = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogOutputPort(pin));
        Assert.Contains("DAC", analog.Message, StringComparison.OrdinalIgnoreCase);

        var interrupt = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled));
        Assert.Contains("active-low", interrupt.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("brightness/PWM", interrupt.Message, StringComparison.OrdinalIgnoreCase);

        var bidirectional = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateBiDirectionalPort(pin, false));
        Assert.Contains("active-low", bidirectional.Message, StringComparison.OrdinalIgnoreCase);

        var counter = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateCounter(pin, InterruptMode.EdgeRising));
        Assert.Contains("MCU RGB LED", counter.Message, StringComparison.OrdinalIgnoreCase);

        var analyzer = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalSignalAnalyzer(pin, captureDutyCycle: false));
        Assert.Contains("MCU RGB LED", analyzer.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task McLed_Requires_Bridge_And_Rejects_Output_When_Bridge_Unavailable()
    {
        var unavailable = CreateUnavailablePlatform();
        var pin = Assert.IsType<ArduinoVentunoQ.McLedPin>(unavailable.GetPin("McLed1Blue"));

        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateDigitalOutputPort(pin, true));
        Assert.Contains("Bridge", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", exception.Message, StringComparison.OrdinalIgnoreCase);

        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.McLedErrorCode, "mcled fault")));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var error = Assert.Throws<BridgeRpcException>(() =>
            platform.CreateDigitalOutputPort(platform.GetPin("McLed1Red"), true));
        Assert.Equal(ArduinoVentunoQCompanion.McLedErrorCode, error.Code);
    }
}
