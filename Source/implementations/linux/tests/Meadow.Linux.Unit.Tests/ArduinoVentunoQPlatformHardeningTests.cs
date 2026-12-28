using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Pinouts;
using Meadow.Units;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQPlatformHardeningTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ CreatePlatform(ArduinoVentunoQCompanion companion)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", () => companion);
    }

    private static ArduinoVentunoQ CreateUnavailableBridgePlatform()
    {
        var platform = new ArduinoVentunoQ(
            ValidCompatible,
            "Arduino Ventuno Q",
            () => throw new BridgeTransportException("router socket missing"));

        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        Assert.Equal(ArduinoVentunoQBridgeState.Unavailable, platform.BridgeStatus.State);
        Assert.False(platform.BridgeStatus.IsAvailable);
        Assert.Null(platform.BridgeCompanion);
        Assert.Equal(12, platform.Pins.AllPins.Count);
        return platform;
    }

    private static ArduinoVentunoQ.BridgePin CreateBridgePin(int logicalPin, string? name = null)
    {
        var pinName = name ?? $"D{logicalPin}";
        return new ArduinoVentunoQ.BridgePin(null, pinName, pinName, logicalPin, supportedChannels: null);
    }

    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static PlatformNotSupportedException AssertBridgeUnavailable(
        string expectedOperationFragment,
        Action action)
    {
        var exception = Assert.Throws<PlatformNotSupportedException>(action);
        Assert.Contains("Bridge", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedOperationFragment, exception.Message, StringComparison.OrdinalIgnoreCase);
        return exception;
    }

    [Fact]
    public void TestOnly_Constructor_Leaves_Status_NotInitialized_And_Led_Only_Pinout()
    {
        var platform = new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q");
        var status = platform.BridgeStatus;

        Assert.Equal(ArduinoVentunoQBridgeState.NotInitialized, status.State);
        Assert.False(status.IsInitialized);
        Assert.False(status.IsAvailable);
        Assert.Null(status.ProtocolVersion);
        Assert.Null(status.SocketPath);
        Assert.Null(status.UnavailableReason);
        Assert.Null(platform.BridgeCompanion);
        Assert.Equal(12, platform.Pins.AllPins.Count);
        Assert.All(platform.Pins.AllPins, pin => Assert.StartsWith("pca963x:", pin.Name));

        Assert.False(platform.TryInitializeBridge());
        Assert.Same(status, platform.BridgeStatus);
        Assert.Equal(ArduinoVentunoQBridgeState.NotInitialized, platform.BridgeStatus.State);
        Assert.Equal(12, platform.Pins.AllPins.Count);
    }

    [Fact]
    public async Task BridgeStatus_Snapshot_Is_Immutable_And_Replaced_On_Probe_Outcome()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((_, method, _) =>
            method == ArduinoVentunoQCompanion.InfoMethod
                ? Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion)
                : Task.FromResult<object?>(null));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));

        var initial = platform.BridgeStatus;
        Assert.Equal(ArduinoVentunoQBridgeState.NotInitialized, initial.State);

        Assert.True(platform.TryInitializeBridge());

        var updated = platform.BridgeStatus;
        Assert.NotSame(initial, updated);
        Assert.Equal(ArduinoVentunoQBridgeState.NotInitialized, initial.State);
        Assert.False(initial.IsInitialized);
        Assert.False(initial.IsAvailable);
        Assert.Null(initial.ProtocolVersion);
        Assert.Null(initial.SocketPath);
        Assert.Null(initial.UnavailableReason);

        Assert.Equal(ArduinoVentunoQBridgeState.Available, updated.State);
        Assert.True(updated.IsInitialized);
        Assert.True(updated.IsAvailable);
        Assert.Equal(ArduinoVentunoQCompanion.ProtocolVersion, updated.ProtocolVersion);
        Assert.Equal(ArduinoRouterClient.DefaultSocketPath, updated.SocketPath);
        Assert.Null(updated.UnavailableReason);

        var failedPlatform = new ArduinoVentunoQ(
            ValidCompatible,
            "Arduino Ventuno Q",
            () => throw new BridgeTransportException("router socket missing"));
        var failedInitial = failedPlatform.BridgeStatus;

        Assert.False(failedPlatform.TryInitializeBridge());

        var failedUpdated = failedPlatform.BridgeStatus;
        Assert.NotSame(failedInitial, failedUpdated);
        Assert.Equal(ArduinoVentunoQBridgeState.NotInitialized, failedInitial.State);
        Assert.Null(failedInitial.SocketPath);
        Assert.Equal(ArduinoVentunoQBridgeState.Unavailable, failedUpdated.State);
        Assert.True(failedUpdated.IsInitialized);
        Assert.False(failedUpdated.IsAvailable);
        Assert.Null(failedUpdated.ProtocolVersion);
        Assert.Equal(ArduinoRouterClient.DefaultSocketPath, failedUpdated.SocketPath);
        Assert.Contains("router socket missing", failedUpdated.UnavailableReason!, StringComparison.Ordinal);
        Assert.Equal(12, failedPlatform.Pins.AllPins.Count);
    }

    [Fact]
    public async Task BridgeStatus_Public_Surface_Is_ReadOnly_And_Snapshots_Are_Thread_Visible()
    {
        var publicConstructors = typeof(ArduinoVentunoQBridgeStatus).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.Empty(publicConstructors);

        var properties = typeof(ArduinoVentunoQBridgeStatus).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(properties);
        Assert.All(properties, property => Assert.Null(property.SetMethod));

        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder(async (_, method, _) =>
        {
            if (method == ArduinoVentunoQCompanion.InfoMethod)
            {
                await Task.Delay(20).ConfigureAwait(false);
                return (object?)ArduinoVentunoQCompanion.ProtocolVersion;
            }

            return null;
        });
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));

        var seenAvailable = false;
        void Inspect(ArduinoVentunoQBridgeStatus snapshot)
        {
            switch (snapshot.State)
            {
                case ArduinoVentunoQBridgeState.NotInitialized:
                    Assert.False(snapshot.IsInitialized);
                    Assert.False(snapshot.IsAvailable);
                    Assert.Null(snapshot.ProtocolVersion);
                    Assert.Null(snapshot.UnavailableReason);
                    break;
                case ArduinoVentunoQBridgeState.Unavailable:
                    Assert.True(snapshot.IsInitialized);
                    Assert.False(snapshot.IsAvailable);
                    Assert.Null(snapshot.ProtocolVersion);
                    Assert.False(string.IsNullOrWhiteSpace(snapshot.UnavailableReason));
                    Assert.False(string.IsNullOrWhiteSpace(snapshot.SocketPath));
                    break;
                case ArduinoVentunoQBridgeState.Available:
                    Assert.True(snapshot.IsInitialized);
                    Assert.True(snapshot.IsAvailable);
                    Assert.Equal(ArduinoVentunoQCompanion.ProtocolVersion, snapshot.ProtocolVersion);
                    Assert.Equal(ArduinoRouterClient.DefaultSocketPath, snapshot.SocketPath);
                    Assert.Null(snapshot.UnavailableReason);
                    seenAvailable = true;
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected Bridge state '{snapshot.State}'.");
            }
        }

        var initializeTask = Task.Run(() => platform.TryInitializeBridge());
        while (!initializeTask.IsCompleted)
        {
            Inspect(platform.BridgeStatus);
            Thread.Yield();
        }

        Assert.True(await initializeTask);
        Inspect(platform.BridgeStatus);
        Assert.True(seenAvailable);
    }

    [Fact]
    public void I2c_Validation_Occurs_Before_RequireCompanion_With_Unavailable_Bridge()
    {
        var platform = CreateUnavailableBridgePlatform();
        var clock = CreateBridgePin(20, "D20");
        var data = CreateBridgePin(21, "D21");

        var busException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateI2cBus(3, I2cBusSpeed.Standard));
        Assert.Contains("requested bus 3", busException.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("unavailable", busException.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateI2cBus(0, I2cBusSpeed.High));
        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateI2cBus(-1, I2cBusSpeed.Standard));
        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateI2cBus(null!, data, I2cBusSpeed.Standard));
        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateI2cBus(clock, null!, I2cBusSpeed.Standard));

        var ledClock = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateI2cBus(platform.Pins.Led1Red, data, I2cBusSpeed.Standard));
        Assert.Contains("LED", ledClock.Message, StringComparison.OrdinalIgnoreCase);

        var badClock = Assert.Throws<ArgumentException>(() =>
            platform.CreateI2cBus(CreateBridgePin(21, "D21"), data, I2cBusSpeed.Standard));
        Assert.Contains("I2C Clock", badClock.Message, StringComparison.Ordinal);
        var badData = Assert.Throws<ArgumentException>(() =>
            platform.CreateI2cBus(clock, CreateBridgePin(20, "D20"), I2cBusSpeed.Standard));
        Assert.Contains("I2C Data", badData.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateI2cBus(clock, data, I2cBusSpeed.High));

        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateI2cBus((IPin[])null!, I2cBusSpeed.Standard));
        Assert.Throws<ArgumentException>(() =>
            platform.CreateI2cBus(new[] { clock }, I2cBusSpeed.Standard));

        AssertBridgeUnavailable("I2C", () => platform.CreateI2cBus(0, I2cBusSpeed.Standard));
        AssertBridgeUnavailable("I2C", () => platform.CreateI2cBus(clock, data, I2cBusSpeed.Standard));
        AssertBridgeUnavailable("I2C", () => platform.CreateI2cBus(new[] { clock, data }, I2cBusSpeed.Standard));
    }

    [Fact]
    public void Spi_Validation_Occurs_Before_RequireCompanion_With_Unavailable_Bridge()
    {
        var platform = CreateUnavailableBridgePlatform();
        var clock = CreateBridgePin(13, "D13");
        var mosi = CreateBridgePin(11, "D11");
        var miso = CreateBridgePin(12, "D12");
        var speed = new Frequency(1, Frequency.UnitType.Megahertz);

        var busException = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateSpiBus(1, speed));
        Assert.Contains("requested bus 1", busException.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("unavailable", busException.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(0, new Frequency(0, Frequency.UnitType.Hertz)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(0, new Frequency(double.MaxValue, Frequency.UnitType.Hertz)));

        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateSpiBus(null!, mosi, miso, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateSpiBus(clock, null!, miso, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Throws<ArgumentNullException>(() =>
            platform.CreateSpiBus(clock, mosi, null!, SpiClockConfiguration.Mode.Mode0, speed));

        var ledClock = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateSpiBus(platform.Pins.Led1Red, mosi, miso, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Contains("LED", ledClock.Message, StringComparison.OrdinalIgnoreCase);

        var badClock = Assert.Throws<ArgumentException>(() =>
            platform.CreateSpiBus(CreateBridgePin(12, "D12"), mosi, miso, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Contains("SPI Clock", badClock.Message, StringComparison.Ordinal);
        var badMosi = Assert.Throws<ArgumentException>(() =>
            platform.CreateSpiBus(clock, miso, miso, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Contains("SPI MOSI", badMosi.Message, StringComparison.Ordinal);
        var badMiso = Assert.Throws<ArgumentException>(() =>
            platform.CreateSpiBus(clock, mosi, clock, SpiClockConfiguration.Mode.Mode0, speed));
        Assert.Contains("SPI MISO", badMiso.Message, StringComparison.Ordinal);

        var badMode = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(clock, mosi, miso, (SpiClockConfiguration.Mode)99, speed));
        Assert.Equal("mode", badMode.ParamName);
        var badSpeed = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(clock, mosi, miso, SpiClockConfiguration.Mode.Mode0, new Frequency(0, Frequency.UnitType.Hertz)));
        Assert.Equal("speed", badSpeed.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateSpiBus(clock, mosi, miso, SpiClockConfiguration.Mode.Mode0, new Frequency(double.MaxValue, Frequency.UnitType.Hertz)));

        AssertBridgeUnavailable("SPI", () => platform.CreateSpiBus(0, speed));
        AssertBridgeUnavailable("SPI", () =>
            platform.CreateSpiBus(clock, mosi, miso, SpiClockConfiguration.Mode.Mode0, speed));
    }

    [Fact]
    public void Analog_Validation_Occurs_Before_RequireCompanion_With_Unavailable_Bridge()
    {
        var platform = CreateUnavailableBridgePlatform();
        var a0 = CreateBridgePin(14, "A0");
        var a1 = CreateBridgePin(15, "A1");
        var d13 = CreateBridgePin(13, "D13");
        var genericPin = new LinuxFlexiPin(null, "D37", "D37", 37, "gpiochip1", 37);
        var reference = new Voltage(3.3d, Voltage.UnitType.Volts);

        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputPort(platform.Pins.Led1Red));
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputPort(genericPin));
        var nonAnalog = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputPort(d13));
        Assert.Contains("not analog input capable", nonAnalog.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(a0, new Voltage(0d, Voltage.UnitType.Volts)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(a0, new Voltage(-1d, Voltage.UnitType.Volts)));

        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogInputPort(platform.Pins.Led1Red, 1, TimeSpan.Zero, reference));
        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogInputPort(genericPin, 1, TimeSpan.Zero, reference));
        var nonAnalogObservable = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogInputPort(d13, 1, TimeSpan.Zero, reference));
        Assert.Contains("not analog input capable", nonAnalogObservable.Message, StringComparison.OrdinalIgnoreCase);

        var badSampleCount = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(a0, 0, TimeSpan.Zero, reference));
        Assert.Equal("sampleCount", badSampleCount.ParamName);
        var badInterval = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(a0, 1, TimeSpan.FromMilliseconds(-1), reference));
        Assert.Equal("sampleInterval", badInterval.ParamName);
        var badReference = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateAnalogInputPort(a0, 1, TimeSpan.Zero, new Voltage(0d, Voltage.UnitType.Volts)));
        Assert.Equal("reference", badReference.ParamName);

        Assert.Throws<ArgumentNullException>(() => platform.CreateAnalogInputArray((IPin[])null!));
        Assert.Throws<ArgumentException>(() => platform.CreateAnalogInputArray());
        Assert.Throws<ArgumentException>(() => platform.CreateAnalogInputArray(a0, null!));
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputArray(platform.Pins.Led1Red));
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputArray(genericPin));
        var nonAnalogArray = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateAnalogInputArray(a0, d13));
        Assert.Contains("not analog input capable", nonAnalogArray.Message, StringComparison.OrdinalIgnoreCase);

        AssertBridgeUnavailable("Analog input", () => platform.CreateAnalogInputPort(a0));
        AssertBridgeUnavailable("Analog input", () => platform.CreateAnalogInputPort(a0, reference));
        AssertBridgeUnavailable("Analog input", () =>
            platform.CreateAnalogInputPort(a0, 1, TimeSpan.Zero, reference));
        AssertBridgeUnavailable("Analog input", () => platform.CreateAnalogInputArray(a0, a1));
    }

    [Fact]
    public void Pwm_Validation_Occurs_Before_RequireCompanion_With_Unavailable_Bridge()
    {
        var platform = CreateUnavailableBridgePlatform();
        var d3 = CreateBridgePin(3, "D3");
        var d4 = CreateBridgePin(4, "D4");
        var genericPin = new LinuxFlexiPin(null, "D37", "D37", 37, "gpiochip1", 37);
        var fixedFrequency = new Frequency(500, Frequency.UnitType.Hertz);

        var ledException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(platform.Pins.Led1Red, fixedFrequency));
        Assert.Contains("LED", ledException.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<PlatformNotSupportedException>(() => platform.CreatePwmPort(genericPin, fixedFrequency));

        var nonPwm = Assert.Throws<PlatformNotSupportedException>(() => platform.CreatePwmPort(d4, fixedFrequency));
        Assert.Contains("not PWM-capable", nonPwm.Message, StringComparison.OrdinalIgnoreCase);

        var badFrequency = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(d3, new Frequency(100, Frequency.UnitType.Hertz)));
        Assert.Contains("500", badFrequency.Message, StringComparison.Ordinal);

        Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreatePwmPort(d3, fixedFrequency, 1.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreatePwmPort(d3, fixedFrequency, -0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreatePwmPort(d3, fixedFrequency, float.NaN));

        AssertBridgeUnavailable("PWM", () => platform.CreatePwmPort(d3, fixedFrequency));
        AssertBridgeUnavailable("PWM", () => platform.CreatePwmPort(d3, fixedFrequency, 0.25f, invert: true));
    }

    [Fact]
    public void DigitalInput_Validation_Occurs_Before_RequireCompanion_With_Unavailable_Bridge()
    {
        var platform = CreateUnavailableBridgePlatform();
        var d5 = CreateBridgePin(5, "D5");
        var genericPin = new LinuxFlexiPin(null, "D37", "D37", 37, "gpiochip1", 37);

        var ledException = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInputPort(platform.Pins.Led1Red, ResistorMode.Disabled));
        Assert.Contains("LED", ledException.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateDigitalInputPort(genericPin, ResistorMode.Disabled));

        var badResistor = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateDigitalInputPort(d5, (ResistorMode)99));
        Assert.Equal("resistorMode", badResistor.ParamName);

        AssertBridgeUnavailable("Digital input", () => platform.CreateDigitalInputPort(d5));
        AssertBridgeUnavailable("Digital input", () =>
            platform.CreateDigitalInputPort(d5, ResistorMode.InternalPullUp));
    }

    [Fact]
    public async Task Pinout_Caches_PinLists_And_Switches_Thread_Safely()
    {
        var pinout = new ArduinoVentunoQPinout();
        var ledOnly = pinout.AllPins;

        Assert.Equal(12, ledOnly.Count);
        Assert.Same(ledOnly, pinout.AllPins);

        var observedCounts = new ConcurrentBag<int>();
        using var start = new ManualResetEventSlim(false);
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < 100; i++)
            {
                var pins = pinout.AllPins;
                observedCounts.Add(pins.Count);
                Assert.Equal(pins.Count, pins.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            }
        })).ToArray();

        start.Set();
        for (var i = 0; i < 50; i++)
        {
            pinout.SetBridgeAvailable(true);
            pinout.SetBridgeAvailable(false);
        }

        await Task.WhenAll(readers);
        Assert.All(observedCounts, count => Assert.True(count == 12 || count == 40, $"Unexpected pin count {count}."));
        Assert.Equal(12, pinout.AllPins.Count);
    }
}
