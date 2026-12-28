using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoUnoQBridgeTests
{
    private const string ValidCompatible = "arduino,imola";

    private static ArduinoUnoQ CreatePlatform(ArduinoUnoQCompanion companion)
    {
        return new ArduinoUnoQ(ValidCompatible, "Arduino Uno Q", () => companion);
    }

    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("Condition was not met within the expected time.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private static void Record(
        ConcurrentQueue<(string Method, object?[] Parameters)> calls,
        uint messageId,
        string method,
        object?[] parameters)
    {
        _ = messageId;
        calls.Enqueue((method, parameters.ToArray()));
    }

    [Fact]
    public async Task TryInitializeBridge_With_Valid_Companion_Reports_Available_And_Exposes_Bridge_Pins()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            return method == ArduinoUnoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoUnoQCompanion(client);
        var platform = CreatePlatform(companion);

        Assert.Equal(ArduinoUnoQBridgeState.NotInitialized, platform.BridgeStatus.State);
        Assert.False(platform.BridgeStatus.IsInitialized);
        Assert.False(platform.BridgeStatus.IsAvailable);
        Assert.Null(platform.BridgeCompanion);
        Assert.Equal(6, platform.Pins.AllPins.Count);

        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Equal(ArduinoUnoQBridgeState.Available, platform.BridgeStatus.State);
        Assert.True(platform.BridgeStatus.IsInitialized);
        Assert.True(platform.BridgeStatus.IsAvailable);
        Assert.Equal(ArduinoUnoQCompanion.ProtocolVersion, platform.BridgeStatus.ProtocolVersion);
        Assert.Null(platform.BridgeStatus.UnavailableReason);
        Assert.Equal(ArduinoRouterClient.DefaultSocketPath, platform.BridgeStatus.SocketPath);
        Assert.Same(companion, platform.BridgeCompanion);

        Assert.Equal(34, platform.Pins.AllPins.Count);
        Assert.Equal(34, platform.Pins.AllPins.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(34, platform.Pins.AllPins.Select(p => p.Key.ToString()!).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        for (var logicalPin = 0; logicalPin <= 21; logicalPin++)
        {
            var pin = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin($"D{logicalPin}"));
            Assert.Equal(logicalPin, pin.LogicalPin);
            Assert.Equal($"D{logicalPin}", pin.Name);
        }

        for (var analogIndex = 0; analogIndex < 6; analogIndex++)
        {
            var pin = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin($"A{analogIndex}"));
            Assert.Equal(14 + analogIndex, pin.LogicalPin);
            Assert.True(pin.IsAnalogCapable);

            var alias = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin($"D{14 + analogIndex}"));
            Assert.Equal(pin.LogicalPin, alias.LogicalPin);
        }

        Assert.Equal("D13", platform.GetPin("d13").Name);
        Assert.Equal("A0", platform.GetPin("a0").Name);

        var d13 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D13"));
        Assert.Contains(d13.SupportedChannels!, c => c is IPwmChannelInfo);
        Assert.Contains(d13.SupportedChannels!, c => c is ISpiChannelInfo spi && spi.LineTypes == SpiLineType.Clock);
        Assert.Contains(d13.SupportedChannels!, c => c is IDigitalChannelInfo digital && digital.InputCapable && digital.OutputCapable && !digital.InterruptCapable);

        var d11 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D11"));
        Assert.Contains(d11.SupportedChannels!, c => c is ISpiChannelInfo spi && spi.LineTypes == SpiLineType.MOSI);

        var d12 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D12"));
        Assert.Contains(d12.SupportedChannels!, c => c is ISpiChannelInfo spi && spi.LineTypes == SpiLineType.MISO);

        var d10 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D10"));
        Assert.Contains(d10.SupportedChannels!, c => c is ISpiChannelInfo spi && spi.LineTypes == SpiLineType.ChipSelect);

        var d20 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D20"));
        Assert.Contains(d20.SupportedChannels!, c => c is II2cChannelInfo i2c && i2c.ChannelFunction == I2cChannelFunctionType.Data && i2c.BusNumber == 0);

        var d21 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D21"));
        Assert.Contains(d21.SupportedChannels!, c => c is II2cChannelInfo i2c && i2c.ChannelFunction == I2cChannelFunctionType.Clock && i2c.BusNumber == 0);

        var a0 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("A0"));
        var analogChannel = Assert.Single(a0.SupportedChannels!.OfType<IAnalogChannelInfo>());
        Assert.Equal(14, analogChannel.Precision);
        Assert.True(analogChannel.InputCapable);
        Assert.False(analogChannel.OutputCapable);

        var d4 = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D4"));
        Assert.False(d4.IsPwmCapable);
        Assert.DoesNotContain(d4.SupportedChannels!, c => c is IPwmChannelInfo);

        var pwmCapable = platform.Pins.AllPins
            .OfType<ArduinoUnoQ.BridgePin>()
            .Where(p => p.Name.StartsWith("D", StringComparison.Ordinal) && p.IsPwmCapable)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            new[] { "D10", "D11", "D12", "D13", "D2", "D20", "D21", "D3", "D5", "D6", "D7", "D8", "D9" }.OrderBy(n => n, StringComparer.Ordinal),
            pwmCapable);

        Assert.Single(calls);
        Assert.Equal(ArduinoUnoQCompanion.InfoMethod, calls.First().Method);
        Assert.Empty(calls.First().Parameters);

        Assert.True(platform.TryInitializeBridge());
        Assert.Single(calls);
    }

    [Fact]
    public async Task TryInitializeBridge_When_Companion_Method_Is_Missing_Reports_Unavailable_And_Keeps_Led_Only_Pinout()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((_, method, _) =>
            throw new BridgeRpcException(
                BridgeRpcException.MethodNotAvailableCode,
                $"method {method} not available"));

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));

        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Equal(ArduinoUnoQBridgeState.Unavailable, platform.BridgeStatus.State);
        Assert.True(platform.BridgeStatus.IsInitialized);
        Assert.False(platform.BridgeStatus.IsAvailable);
        Assert.Null(platform.BridgeCompanion);
        Assert.Null(platform.BridgeStatus.ProtocolVersion);
        Assert.Equal(ArduinoRouterClient.DefaultSocketPath, platform.BridgeStatus.SocketPath);
        Assert.False(string.IsNullOrWhiteSpace(platform.BridgeStatus.UnavailableReason));
        Assert.Contains("not registered", platform.BridgeStatus.UnavailableReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("companion", platform.BridgeStatus.UnavailableReason!, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(6, platform.Pins.AllPins.Count);
        Assert.All(platform.Pins.AllPins, pin => Assert.StartsWith("unoq:", pin.Name));

        var getPinException = Assert.Throws<KeyNotFoundException>(() => platform.GetPin("D13"));
        Assert.Contains("D13", getPinException.Message);
        Assert.Contains("Bridge", getPinException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", getPinException.Message, StringComparison.OrdinalIgnoreCase);

        var i2cException = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateI2cBus());
        Assert.Contains("Bridge", i2cException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", i2cException.Message, StringComparison.OrdinalIgnoreCase);

        var spiException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateSpiBus(0, new Frequency(1, Frequency.UnitType.Megahertz)));
        Assert.Contains("Bridge", spiException.Message, StringComparison.OrdinalIgnoreCase);

        var pwmException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(platform.Pins.UserRed1, new Frequency(500, Frequency.UnitType.Hertz)));
        Assert.Contains("LED", pwmException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TryInitializeBridge_When_Transport_Fails_Records_Unavailable_Reason_And_Keeps_Led_Only_Pinout()
    {
        var client = new ArduinoRouterClient(
            _ => ValueTask.FromException<IBridgeTransport>(new BridgeTransportException("router socket missing")),
            TimeSpan.FromSeconds(2));
        await using var _ = client;

        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Equal(ArduinoUnoQBridgeState.Unavailable, platform.BridgeStatus.State);
        Assert.False(platform.BridgeStatus.IsAvailable);
        Assert.Null(platform.BridgeCompanion);
        Assert.Contains("router socket missing", platform.BridgeStatus.UnavailableReason!, StringComparison.Ordinal);
        Assert.Contains("Arduino Router", platform.BridgeStatus.UnavailableReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(6, platform.Pins.AllPins.Count);
    }

    [Fact]
    public async Task TryInitializeBridge_When_Protocol_Version_Is_Wrong_Reports_Unavailable()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((_, _, _) => Task.FromResult<object?>("meadow/unoq/v2"));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));

        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Equal(ArduinoUnoQBridgeState.Unavailable, platform.BridgeStatus.State);
        Assert.False(platform.BridgeStatus.IsAvailable);
        Assert.Contains("meadow/unoq/v2", platform.BridgeStatus.UnavailableReason!, StringComparison.Ordinal);
        Assert.Equal(6, platform.Pins.AllPins.Count);
    }

    [Fact]
    public async Task TryInitializeBridge_Retries_After_Unavailable_Probe_And_Exposes_Pins_When_Available()
    {
        await using var missingEndpoint = new MockBridgeEndpoint();
        missingEndpoint.StartAutoResponder((_, method, _) =>
            throw new BridgeRpcException(
                BridgeRpcException.MethodNotAvailableCode,
                $"method {method} not available"));
        await using var missingClient = CreateClient(missingEndpoint);
        var missingCompanion = new ArduinoUnoQCompanion(missingClient);
        await missingClient.DisposeAsync();

        await using var goodEndpoint = new MockBridgeEndpoint();
        goodEndpoint.StartAutoResponder((_, _, _) =>
            Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion));
        await using var goodClient = CreateClient(goodEndpoint);
        var goodCompanion = new ArduinoUnoQCompanion(goodClient);

        var attempts = 0;
        var platform = new ArduinoUnoQ(ValidCompatible, "Arduino Uno Q", () =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            return attempt == 1 ? missingCompanion : goodCompanion;
        });

        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        Assert.Equal(ArduinoUnoQBridgeState.Unavailable, platform.BridgeStatus.State);
        Assert.Equal(6, platform.Pins.AllPins.Count);

        Assert.True(platform.TryInitializeBridge());
        Assert.Equal(ArduinoUnoQBridgeState.Available, platform.BridgeStatus.State);
        Assert.Same(goodCompanion, platform.BridgeCompanion);
        Assert.Equal(34, platform.Pins.AllPins.Count);
        Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D13"));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task Bridge_Digital_Output_And_Input_Round_Trip_And_Map_Modes()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            return method switch
            {
                ArduinoUnoQCompanion.InfoMethod => Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion),
                ArduinoUnoQCompanion.DigitalConfigureMethod => Task.FromResult<object?>(true),
                ArduinoUnoQCompanion.DigitalWriteMethod => Task.FromResult<object?>(true),
                ArduinoUnoQCompanion.DigitalReadMethod => Task.FromResult<object?>(true),
                _ => Task.FromResult<object?>(null)
            };
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var outputPin = platform.GetPin("D13");
        using (var output = platform.CreateDigitalOutputPort(outputPin, false))
        {
            Assert.IsType<ArduinoUnoQ.BridgeDigitalOutputPort>(output);
            Assert.False(output.InitialState);
            Assert.False(output.State);
            output.State = true;
            Assert.True(output.State);
        }

        var inputPin = Assert.IsType<ArduinoUnoQ.BridgePin>(platform.GetPin("D5"));
        using (var input = platform.CreateDigitalInputPort(inputPin, ResistorMode.InternalPullUp))
        {
            Assert.IsType<ArduinoUnoQ.BridgeDigitalInputPort>(input);
            Assert.Equal(ResistorMode.InternalPullUp, input.Resistor);
            Assert.True(input.State);

            input.Resistor = ResistorMode.InternalPullDown;
            Assert.Equal(ResistorMode.InternalPullDown, input.Resistor);

            input.Resistor = ResistorMode.ExternalPullUp;
            Assert.Equal(ResistorMode.ExternalPullUp, input.Resistor);
            Assert.True(input.State);
        }

        using (var defaultInput = platform.CreateDigitalInputPort(platform.GetPin("D6")))
        {
            Assert.Equal(ResistorMode.Disabled, defaultInput.Resistor);
            Assert.True(defaultInput.State);
        }

        var recorded = calls.ToArray();
        Assert.Equal(11, recorded.Length);

        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, recorded[1].Method);
        Assert.Equal(2, recorded[1].Parameters.Length);
        Assert.Equal(13, recorded[1].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoUnoQPinMode.Output, recorded[1].Parameters[1].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalWriteMethod, recorded[2].Method);
        Assert.Equal(2, recorded[2].Parameters.Length);
        Assert.Equal(13, recorded[2].Parameters[0].AsInt32());
        Assert.False(recorded[2].Parameters[1].AsBoolean());

        Assert.Equal(ArduinoUnoQCompanion.DigitalWriteMethod, recorded[3].Method);
        Assert.Equal(2, recorded[3].Parameters.Length);
        Assert.Equal(13, recorded[3].Parameters[0].AsInt32());
        Assert.True(recorded[3].Parameters[1].AsBoolean());

        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, recorded[4].Method);
        Assert.Equal(2, recorded[4].Parameters.Length);
        Assert.Equal(5, recorded[4].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoUnoQPinMode.InputPullUp, recorded[4].Parameters[1].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalReadMethod, recorded[5].Method);
        Assert.Single(recorded[5].Parameters);
        Assert.Equal(5, recorded[5].Parameters[0].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, recorded[6].Method);
        Assert.Equal(2, recorded[6].Parameters.Length);
        Assert.Equal(5, recorded[6].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoUnoQPinMode.InputPullDown, recorded[6].Parameters[1].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, recorded[7].Method);
        Assert.Equal(2, recorded[7].Parameters.Length);
        Assert.Equal(5, recorded[7].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoUnoQPinMode.Input, recorded[7].Parameters[1].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalReadMethod, recorded[8].Method);
        Assert.Single(recorded[8].Parameters);
        Assert.Equal(5, recorded[8].Parameters[0].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, recorded[9].Method);
        Assert.Equal(2, recorded[9].Parameters.Length);
        Assert.Equal(6, recorded[9].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoUnoQPinMode.Input, recorded[9].Parameters[1].AsInt32());

        Assert.Equal(ArduinoUnoQCompanion.DigitalReadMethod, recorded[10].Method);
        Assert.Single(recorded[10].Parameters);
        Assert.Equal(6, recorded[10].Parameters[0].AsInt32());

        var outputTypeException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalOutputPort(outputPin, false, OutputType.OpenDrain));
        Assert.Contains("push-pull", outputTypeException.Message, StringComparison.OrdinalIgnoreCase);

        var interruptException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInterruptPort(inputPin, InterruptMode.EdgeBoth, ResistorMode.Disabled));
        Assert.Contains("Bridge", interruptException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("companion", interruptException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Bridge_Analog_Input_Reads_14_Bit_Raw_Value_And_Validates_Range()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.AnalogReadMethod)
            {
                var pin = parameters[0].AsInt32();
                return Task.FromResult<object?>(pin == 16 ? 16384 : 8191);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var port = platform.CreateAnalogInputPort(platform.GetPin("A0"));
        Assert.IsType<ArduinoUnoQ.BridgeAnalogInputPort>(port);
        Assert.Equal(14, port.Channel.Precision);

        var voltage = await port.Read();
        Assert.Equal((double)3.3f * 8191d / 16383d, voltage.Volts, 10);

        var observable = platform.CreateAnalogInputPort(
            platform.GetPin("A1"),
            sampleCount: 2,
            sampleInterval: TimeSpan.Zero,
            voltageReference: new Voltage(3.3d, Voltage.UnitType.Volts));
        Assert.IsType<ArduinoUnoQ.BridgeAnalogInputPort>(observable);
        var observableVoltage = await observable.Read();
        Assert.Equal(3.3d * 8191d / 16383d, observableVoltage.Volts, 10);
        Assert.Equal(2, observable.SampleCount);
        Assert.Equal(2, observable.VoltageSampleBuffer.Length);

        var array = platform.CreateAnalogInputArray(platform.GetPin("A0"), platform.GetPin("A1"));
        Assert.IsType<ArduinoUnoQ.BridgeAnalogInputArray>(array);
        array.Refresh();
        Assert.Equal(2, array.CurrentValues.Length);
        Assert.All(array.CurrentValues, value => Assert.Equal(3.3d * 8191d / 16383d, value, 10));

        var outOfRangePort = platform.CreateAnalogInputPort(platform.GetPin("A2"));
        var protocolException = await Assert.ThrowsAsync<BridgeProtocolException>(() => outOfRangePort.Read());
        Assert.Contains("16384", protocolException.Message, StringComparison.Ordinal);

        var analogCalls = calls.Where(c => c.Method == ArduinoUnoQCompanion.AnalogReadMethod).ToArray();
        Assert.Equal(6, analogCalls.Length);
        Assert.Equal(new[] { 14, 15, 15, 14, 15, 16 }, analogCalls.Select(c => c.Parameters[0].AsInt32()).ToArray());

        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputPort(platform.GetPin("D13")));
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputPort(platform.Pins.UserRed1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(platform.GetPin("A0"), sampleCount: 0, sampleInterval: TimeSpan.Zero, new Voltage(3.3d, Voltage.UnitType.Volts)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(platform.GetPin("A0"), sampleCount: 1, sampleInterval: TimeSpan.Zero, new Voltage(0d, Voltage.UnitType.Volts)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(platform.GetPin("A0"), sampleCount: 1, sampleInterval: TimeSpan.FromMilliseconds(-1), new Voltage(3.3d, Voltage.UnitType.Volts)));
    }

    [Fact]
    public async Task Bridge_Pwm_Port_Uses_Fixed_500Hz_And_8bit_Duty_Rpc()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.PwmWriteMethod)
            {
                return Task.FromResult<object?>(true);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var pin = platform.GetPin("D3");
        var port = platform.CreatePwmPort(pin, new Frequency(500, Frequency.UnitType.Hertz), 0.25f, false);
        Assert.IsType<ArduinoUnoQ.BridgePwmPort>(port);
        Assert.Equal(500d, port.Frequency.Hertz, 6);
        Assert.Equal(0.002d, port.Period.Seconds, 9);
        Assert.False(port.State);
        Assert.DoesNotContain(calls, c => c.Method == ArduinoUnoQCompanion.PwmWriteMethod);

        port.Start();
        Assert.True(port.State);

        port.DutyCycle = 0.5d;
        port.Inverted = true;
        port.DutyCycle = 0.25d;
        port.Inverted = false;
        port.Stop();
        Assert.False(port.State);

        port.DutyCycle = 0.75d;
        port.Start();
        Assert.True(port.State);
        port.Stop();

        var pwmCalls = calls.Where(c => c.Method == ArduinoUnoQCompanion.PwmWriteMethod).ToArray();
        Assert.Equal(8, pwmCalls.Length);
        Assert.All(pwmCalls, call => Assert.Equal(2, call.Parameters.Length));
        Assert.All(pwmCalls, call => Assert.Equal(3, call.Parameters[0].AsInt32()));
        Assert.Equal(new[] { 64, 128, 128, 191, 64, 0, 191, 0 }, pwmCalls.Select(c => c.Parameters[1].AsInt32()).ToArray());

        var frequencyException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(pin, new Frequency(100, Frequency.UnitType.Hertz)));
        Assert.Contains("500", frequencyException.Message, StringComparison.Ordinal);

        var nonPwmException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(platform.GetPin("D4"), new Frequency(500, Frequency.UnitType.Hertz)));
        Assert.Contains("not PWM-capable", nonPwmException.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreatePwmPort(pin, new Frequency(500, Frequency.UnitType.Hertz), 1.5f));
        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(platform.Pins.UserRed1, new Frequency(500, Frequency.UnitType.Hertz)));

        port.Frequency = new Frequency(500, Frequency.UnitType.Hertz);
        Assert.Throws<PlatformNotSupportedException>(() => port.Frequency = new Frequency(50, Frequency.UnitType.Hertz));
        Assert.Throws<PlatformNotSupportedException>(() => port.Period = TimePeriod.FromMilliseconds(1));
        port.Period = TimePeriod.FromMilliseconds(2);
        Assert.Throws<ArgumentOutOfRangeException>(() => port.Duration = TimePeriod.FromMilliseconds(3));
    }

    [Fact]
    public async Task Bridge_Spi_Bus_Configures_And_Transfers_Through_Companion()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.SpiConfigureMethod)
            {
                return Task.FromResult<object?>(true);
            }

            if (method == ArduinoUnoQCompanion.SpiTransferMethod)
            {
                var tx = parameters[1].AsBytes();
                var rx = new byte[tx.Length];
                Array.Fill(rx, (byte)0x5A);
                return Task.FromResult<object?>(rx);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var bus = platform.CreateSpiBus(0, new Frequency(2, Frequency.UnitType.Megahertz));
        Assert.IsType<ArduinoUnoQ.BridgeSpiBus>(bus);
        Assert.DoesNotContain(calls, c => c.Method == ArduinoUnoQCompanion.SpiTransferMethod);

        var writeBuffer = new byte[] { 1, 2, 3 };
        bus.Write(null, writeBuffer);

        var readBuffer = new byte[2];
        bus.Read(null, readBuffer);
        Assert.Equal(new byte[] { 0x5A, 0x5A }, readBuffer);

        var exchangeWrite = new byte[] { 9, 8 };
        var exchangeRead = new byte[2];
        bus.Exchange(null, exchangeWrite, exchangeRead);
        Assert.Equal(new byte[] { 0x5A, 0x5A }, exchangeRead);

        var largeWrite = new byte[70];
        bus.Write(null, largeWrite);

        var pinBus = platform.CreateSpiBus(
            platform.GetPin("D13"),
            platform.GetPin("D11"),
            platform.GetPin("D12"),
            SpiClockConfiguration.Mode.Mode3,
            new Frequency(4, Frequency.UnitType.Megahertz));
        Assert.IsType<ArduinoUnoQ.BridgeSpiBus>(pinBus);
        Assert.Equal(8, bus.Configuration.BitsPerWord);

        var configured = calls.Where(c => c.Method == ArduinoUnoQCompanion.SpiConfigureMethod).ToArray();
        Assert.Equal(2, configured.Length);
        Assert.Equal(new[] { 0, 0, 2000000 }, configured[0].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 0, 3, 4000000 }, configured[1].Parameters.Select(p => p.AsInt32()).ToArray());

        var transfers = calls.Where(c => c.Method == ArduinoUnoQCompanion.SpiTransferMethod).ToArray();
        Assert.Equal(5, transfers.Length);
        Assert.All(transfers, transfer => Assert.Equal(0, transfer.Parameters[0].AsInt32()));
        Assert.Equal(new byte[] { 1, 2, 3 }, transfers[0].Parameters[1].AsBytes());
        Assert.Equal(new byte[] { 0, 0 }, transfers[1].Parameters[1].AsBytes());
        Assert.Equal(new byte[] { 9, 8 }, transfers[2].Parameters[1].AsBytes());
        Assert.Equal(64, transfers[3].Parameters[1].AsBytes().Length);
        Assert.Equal(6, transfers[4].Parameters[1].AsBytes().Length);
        Assert.Equal(new byte[64], transfers[3].Parameters[1].AsBytes());
        Assert.Equal(new byte[6], transfers[4].Parameters[1].AsBytes());

        Assert.Throws<ArgumentException>(() =>
            platform.CreateSpiBus(
                platform.GetPin("D12"),
                platform.GetPin("D11"),
                platform.GetPin("D13"),
                SpiClockConfiguration.Mode.Mode0,
                new Frequency(1, Frequency.UnitType.Megahertz)));
        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateSpiBus(1, new Frequency(1, Frequency.UnitType.Megahertz)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(
                platform.GetPin("D13"),
                platform.GetPin("D11"),
                platform.GetPin("D12"),
                (SpiClockConfiguration.Mode)99,
                new Frequency(1, Frequency.UnitType.Megahertz)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(0, new Frequency(0, Frequency.UnitType.Hertz)));

        var unsupportedBits = platform.CreateSpiBus(
            platform.GetPin("D13"),
            platform.GetPin("D11"),
            platform.GetPin("D12"),
            new SpiClockConfiguration(new Frequency(1, Frequency.UnitType.Megahertz), SpiClockConfiguration.Mode.Mode0));
        unsupportedBits.Configuration.BitsPerWord = 16;
        Assert.Throws<PlatformNotSupportedException>(() => unsupportedBits.Write(null, new byte[] { 1 }));
    }

    [Fact]
    public async Task Bridge_I2c_Bus_Configures_Writes_Reads_And_Exchanges()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.I2cConfigureMethod)
            {
                return Task.FromResult<object?>(true);
            }

            if (method == ArduinoUnoQCompanion.I2cWriteMethod)
            {
                return Task.FromResult<object?>(parameters[2].AsBytes().Length);
            }

            if (method == ArduinoUnoQCompanion.I2cReadMethod)
            {
                var length = parameters[2].AsInt32();
                var data = new byte[length];
                Array.Fill(data, (byte)0xAB);
                return Task.FromResult<object?>(data);
            }

            if (method == ArduinoUnoQCompanion.I2cExchangeMethod)
            {
                var readLength = parameters[3].AsInt32();
                var data = new byte[readLength];
                Array.Fill(data, (byte)0xCD);
                return Task.FromResult<object?>(data);
            }

            return Task.FromResult<object?>(null);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        using var bus = platform.CreateI2cBus(0, I2cBusSpeed.Fast);
        Assert.IsType<ArduinoUnoQ.BridgeI2cBus>(bus);
        Assert.Equal(I2cBusSpeed.Fast, bus.BusSpeed);

        bus.Write(0x40, new byte[] { 1, 2, 3 });

        var readBuffer = new byte[2];
        bus.Read(0x40, readBuffer);
        Assert.Equal(new byte[] { 0xAB, 0xAB }, readBuffer);

        var exchangeRead = new byte[3];
        bus.Exchange(0x40, new byte[] { 9 }, exchangeRead);
        Assert.Equal(new byte[] { 0xCD, 0xCD, 0xCD }, exchangeRead);

        var largeWrite = new byte[70];
        bus.Write(0x40, largeWrite);

        bus.BusSpeed = I2cBusSpeed.FastPlus;
        Assert.Equal(I2cBusSpeed.FastPlus, bus.BusSpeed);
        Assert.Throws<ArgumentOutOfRangeException>(() => bus.BusSpeed = I2cBusSpeed.High);

        var pinBus = platform.CreateI2cBus(
            platform.GetPin("D21"),
            platform.GetPin("D20"),
            I2cBusSpeed.Standard);
        Assert.IsType<ArduinoUnoQ.BridgeI2cBus>(pinBus);
        pinBus.Dispose();

        var arrayBus = platform.CreateI2cBus(
            new[] { platform.GetPin("D21"), platform.GetPin("D20") },
            I2cBusSpeed.Standard);
        Assert.IsType<ArduinoUnoQ.BridgeI2cBus>(arrayBus);
        arrayBus.Dispose();

        var configured = calls.Where(c => c.Method == ArduinoUnoQCompanion.I2cConfigureMethod).ToArray();
        Assert.Equal(4, configured.Length);
        Assert.Equal(new[] { 0, 400000 }, configured[0].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 0, 1000000 }, configured[1].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 0, 100000 }, configured[2].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 0, 100000 }, configured[3].Parameters.Select(p => p.AsInt32()).ToArray());

        var writes = calls.Where(c => c.Method == ArduinoUnoQCompanion.I2cWriteMethod).ToArray();
        Assert.Equal(3, writes.Length);
        Assert.Equal(0, writes[0].Parameters[0].AsInt32());
        Assert.Equal(64, writes[0].Parameters[1].AsInt32());
        Assert.Equal(new byte[] { 1, 2, 3 }, writes[0].Parameters[2].AsBytes());
        Assert.Equal(0, writes[1].Parameters[0].AsInt32());
        Assert.Equal(64, writes[1].Parameters[1].AsInt32());
        Assert.Equal(new byte[64], writes[1].Parameters[2].AsBytes());
        Assert.Equal(0, writes[2].Parameters[0].AsInt32());
        Assert.Equal(64, writes[2].Parameters[1].AsInt32());
        Assert.Equal(new byte[6], writes[2].Parameters[2].AsBytes());

        var reads = calls.Where(c => c.Method == ArduinoUnoQCompanion.I2cReadMethod).ToArray();
        Assert.Single(reads);
        Assert.Equal(new[] { 0, 64, 2 }, reads[0].Parameters.Select(p => p.AsInt32()).ToArray());

        var exchanges = calls.Where(c => c.Method == ArduinoUnoQCompanion.I2cExchangeMethod).ToArray();
        Assert.Single(exchanges);
        Assert.Equal(4, exchanges[0].Parameters.Length);
        Assert.Equal(0, exchanges[0].Parameters[0].AsInt32());
        Assert.Equal(64, exchanges[0].Parameters[1].AsInt32());
        Assert.Equal(new byte[] { 9 }, exchanges[0].Parameters[2].AsBytes());
        Assert.Equal(3, exchanges[0].Parameters[3].AsInt32());

        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateI2cBus(3, I2cBusSpeed.Standard));
        Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateI2cBus(0, I2cBusSpeed.High));
        Assert.Throws<ArgumentException>(() =>
            platform.CreateI2cBus(platform.GetPin("D20"), platform.GetPin("D21"), I2cBusSpeed.Standard));
        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateI2cBus(platform.Pins.UserRed1, platform.Pins.UserGreen1, I2cBusSpeed.Standard));
        Assert.Throws<ObjectDisposedException>(() => pinBus.Write(0x40, new byte[] { 1 }));
        Assert.Throws<ObjectDisposedException>(() => pinBus.Read(0x40, new byte[1]));
        Assert.Throws<ObjectDisposedException>(() => pinBus.Exchange(0x40, new byte[] { 1 }, new byte[1]));

        bus.Dispose();
        Assert.Throws<ObjectDisposedException>(() => bus.Write(0x40, new byte[] { 1 }));
    }

    [Fact]
    public async Task Bridge_Operations_Propagate_Sketch_Application_Errors_Unchanged()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((_, method, _) =>
        {
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            throw new BridgeRpcException(1001, "invalid pin");
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var exception = Assert.Throws<BridgeRpcException>(() =>
            platform.CreateDigitalInputPort(platform.GetPin("D13")));

        Assert.Equal(1001, exception.Code);
        Assert.False(exception.IsMethodNotAvailable);
        Assert.Equal(ArduinoUnoQCompanion.DigitalConfigureMethod, exception.Method);
        Assert.Contains("1001", exception.Message, StringComparison.Ordinal);
        Assert.Contains("invalid pin", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bridge_Operations_Propagate_Missing_Method_Error()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var missing = false;
        var calls = new ConcurrentQueue<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Record(calls, id, method, parameters);
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.DigitalConfigureMethod)
            {
                return Task.FromResult<object?>(true);
            }

            if (method == ArduinoUnoQCompanion.DigitalReadMethod && Volatile.Read(ref missing))
            {
                throw new BridgeRpcException(BridgeRpcException.MethodNotAvailableCode, $"method {method} not available");
            }

            return Task.FromResult<object?>(false);
        });

        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        using var input = platform.CreateDigitalInputPort(platform.GetPin("D5"));
        Assert.False(input.State);

        Volatile.Write(ref missing, true);
        var exception = Assert.Throws<BridgeRpcException>(() => _ = input.State);

        Assert.Equal(BridgeRpcException.MethodNotAvailableCode, exception.Code);
        Assert.True(exception.IsMethodNotAvailable);
        Assert.Equal(ArduinoUnoQCompanion.DigitalReadMethod, exception.Method);
        Assert.Equal(2, calls.Count(c => c.Method == ArduinoUnoQCompanion.DigitalReadMethod));
    }

    [Fact]
    public async Task Bridge_Operations_Propagate_Timeout()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var neverCompletes = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((_, method, _) =>
        {
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            return neverCompletes.Task;
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(200));
        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var port = platform.CreateAnalogInputPort(platform.GetPin("A0"));
        var exception = await Assert.ThrowsAsync<BridgeTimeoutException>(() => port.Read());

        Assert.Contains(ArduinoUnoQCompanion.AnalogReadMethod, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bridge_Operations_Propagate_Disconnect_Without_Fallback()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((_, method, parameters) =>
        {
            if (method == ArduinoUnoQCompanion.InfoMethod)
            {
                return Task.FromResult<object?>(ArduinoUnoQCompanion.ProtocolVersion);
            }

            if (method == ArduinoUnoQCompanion.DigitalConfigureMethod)
            {
                return Task.FromResult<object?>(true);
            }

            if (method == ArduinoUnoQCompanion.DigitalReadMethod)
            {
                return Task.FromResult<object?>(true);
            }

            return Task.FromResult<object?>(false);
        });

        var connectionCount = 0;
        var client = new ArduinoRouterClient(
            _ =>
            {
                var connection = Interlocked.Increment(ref connectionCount);
                if (connection == 1)
                {
                    return ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport());
                }

                return ValueTask.FromException<IBridgeTransport>(
                    new BridgeTransportException("router connection lost"));
            },
            TimeSpan.FromSeconds(3));
        await using var clientScope = client;

        var platform = CreatePlatform(new ArduinoUnoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        Assert.Equal(ArduinoUnoQBridgeState.Available, platform.BridgeStatus.State);

        using var input = platform.CreateDigitalInputPort(platform.GetPin("D5"));
        Assert.True(input.State);

        await endpoint.DisposeAsync();
        await WaitUntilAsync(() => !client.IsConnected, TimeSpan.FromSeconds(2));

        var exception = Assert.Throws<BridgeTransportException>(() => _ = input.State);
        Assert.Contains("router connection lost", exception.Message, StringComparison.Ordinal);
        Assert.Equal(2, connectionCount);
        Assert.Equal(ArduinoUnoQBridgeState.Available, platform.BridgeStatus.State);
    }
}
