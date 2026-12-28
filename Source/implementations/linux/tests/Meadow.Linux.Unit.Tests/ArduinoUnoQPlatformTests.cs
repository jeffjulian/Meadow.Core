using Meadow;
using Meadow.Hardware;
using Meadow.Pinouts;
using Meadow.Units;
using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoUnoQPlatformTests
{
    private const string ValidCompatible = "arduino,imola";

    private static ArduinoUnoQ CreatePlatform()
    {
        return new ArduinoUnoQ(ValidCompatible, "Something Else");
    }

    [Fact]
    public void Constructor_Throws_For_Non_UnoQ_Board_With_Detected_Values()
    {
        var compatible = string.Join("\0", new[] { "raspberrypi,4-model-b", "brcm,bcm2711" });

        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
            new ArduinoUnoQ(compatible, "Raspberry Pi 4 Model B"));

        Assert.Contains("Arduino UNO Q", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("raspberrypi,4-model-b", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Raspberry Pi 4 Model B", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Constructor_Rejects_Conflicting_Compatible_And_Model()
    {
        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
            new ArduinoUnoQ("some,other,board", "Arduino Uno Q"));

        Assert.Contains("some,other,board", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Arduino Uno Q", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Information_Reports_Arduino_UnoQ_And_EmbeddedLinux()
    {
        var platform = CreatePlatform();

        Assert.Equal("Arduino Uno Q", platform.Information.Model);
        Assert.Equal(MeadowPlatform.EmbeddedLinux, platform.Information.Platform);
    }

    [Fact]
    public void Constructor_Accepts_Compact_Model_Fallback_With_Trailing_Nul_When_Compatible_Is_Missing()
    {
        var platform = new ArduinoUnoQ(null, "Arduino UnoQ\0");

        Assert.Equal("Arduino Uno Q", platform.Information.Model);
        Assert.Equal(MeadowPlatform.EmbeddedLinux, platform.Information.Platform);
    }

    [Fact]
    public void Instance_Capabilities_Match_Verified_Hardware()
    {
        var platform = CreatePlatform();

        Assert.True(platform.Capabilities.Network.HasWiFi);
        Assert.False(platform.Capabilities.Network.HasEthernet);
        Assert.False(platform.Capabilities.Analog.HasAdc);
        Assert.Null(platform.Capabilities.Analog.AdcResolution);
        Assert.True(platform.Capabilities.Storage.HasSd);
    }

    [Fact]
    public void Initialize_Leaves_Gpio_Drivers_Uninitialized()
    {
        var platform = CreatePlatform();

        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var gpiodField = typeof(Linux).GetField("_gpiod", BindingFlags.Instance | BindingFlags.NonPublic);
        var sysfsField = typeof(Linux).GetField("_sysfs", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(gpiodField);
        Assert.NotNull(sysfsField);
        Assert.Null(gpiodField!.GetValue(platform));
        Assert.Null(sysfsField!.GetValue(platform));
    }

    [Fact]
    public void GetPin_Matches_Name_And_Key_CaseInsensitively()
    {
        var platform = CreatePlatform();

        Assert.Equal("unoq:user-red1", platform.GetPin("unoq:user-red1").Name);
        Assert.Equal("unoq:user-red1", platform.GetPin("UNOQ:USER-RED1").Name);
        Assert.Equal("unoq:user-red1", platform.GetPin("UserRed1").Name);
        Assert.Equal("PanicRed2", platform.GetPin("panicred2").Key);
        Assert.Throws<ArgumentException>(() => platform.GetPin(" "));
        Assert.Throws<KeyNotFoundException>(() => platform.GetPin("D13"));
    }

    [Fact]
    public void CreateDigitalOutputPort_Returns_LedOutputPort_For_LedPin()
    {
        var platform = CreatePlatform();

        using var port = platform.CreateDigitalOutputPort(platform.Pins.UserRed1, false);

        Assert.IsType<ArduinoUnoQ.LedOutputPort>(port);
        Assert.Equal("unoq:user-red1", port.Pin.Name);
        Assert.False(port.InitialState);
    }

    [Fact]
    public void CreateDigitalOutputPort_Rejects_Non_UnoQ_Led_Pins()
    {
        var platform = CreatePlatform();
        var genericLedPin = new LinuxLedPin(null, "status", "status", "status");
        var raspberryPiLedPin = new RaspberryPi.LedPin(null, "ACT", "ACT", null);

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreateDigitalOutputPort(genericLedPin)),
            Record.Exception(() => platform.CreateDigitalOutputPort(raspberryPiLedPin)),
        };

        AssertAllNotSupported(exceptions, "six onboard LED outputs", "general GPIO");
    }

    [Fact]
    public void Non_Led_Gpio_Pins_Are_Rejected_By_All_Gpio_Apis_Before_Driver_Access()
    {
        var platform = CreatePlatform();
        var pins = new IPin[]
        {
            new LinuxFlexiPin(null, "D37", "D37", 37, "gpiochip1", 37),
            new GpiodPin(null, "D70", "D70", "gpiochip1", 70),
        };

        foreach (var pin in pins)
        {
            var exceptions = new[]
            {
                Record.Exception(() => platform.CreateDigitalOutputPort(pin)),
                Record.Exception(() => platform.CreateDigitalInputPort(pin)),
                Record.Exception(() => platform.CreateDigitalInputPort(pin, ResistorMode.Disabled)),
                Record.Exception(() => platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled)),
                Record.Exception(() => platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled, TimeSpan.Zero, TimeSpan.Zero)),
                Record.Exception(() => platform.CreateBiDirectionalPort(pin)),
                Record.Exception(() => platform.CreateBiDirectionalPort(pin, false)),
                Record.Exception(() => platform.CreateBiDirectionalPort(pin, false, InterruptMode.None, ResistorMode.Disabled, PortDirectionType.Input, TimeSpan.Zero, TimeSpan.Zero)),
                Record.Exception(() => platform.CreateBiDirectionalInterruptPort(pin, false, InterruptMode.None, ResistorMode.Disabled, PortDirectionType.Input, TimeSpan.Zero, TimeSpan.Zero)),
                Record.Exception(() => platform.CreateCounter(pin, InterruptMode.EdgeFalling)),
                Record.Exception(() => platform.CreateDigitalSignalAnalyzer(pin, false)),
            };

            AssertAllNotSupported(exceptions, "Bridge", "MCU", "GPIO");
        }
    }

    [Fact]
    public void I2c_AllOverloads_Throw_PlatformNotSupportedException()
    {
        var platform = CreatePlatform();
        var clock = platform.Pins.UserRed1;
        var data = platform.Pins.UserGreen1;

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreateI2cBus()),
            Record.Exception(() => platform.CreateI2cBus(1, I2cBusSpeed.Standard)),
            Record.Exception(() => platform.CreateI2cBus(new[] { clock, data }, I2cBusSpeed.Standard)),
            Record.Exception(() => platform.CreateI2cBus(clock, data, I2cBusSpeed.Standard)),
        };

        AssertAllNotSupported(exceptions, "Bridge", "MCU");
    }

    [Fact]
    public void Spi_AllOverloads_Throw_PlatformNotSupportedException()
    {
        var platform = CreatePlatform();
        var clock = platform.Pins.UserRed1;
        var copi = platform.Pins.UserGreen1;
        var cipo = platform.Pins.UserBlue1;
        var speed = new Frequency(1, Frequency.UnitType.Megahertz);
        var config = new SpiClockConfiguration(speed, SpiClockConfiguration.Mode.Mode0);

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreateSpiBus(0, speed)),
            Record.Exception(() => platform.CreateSpiBus(clock, copi, cipo, config)),
            Record.Exception(() => platform.CreateSpiBus(clock, copi, cipo, speed)),
            Record.Exception(() => platform.CreateSpiBus(clock, copi, cipo, SpiClockConfiguration.Mode.Mode0, speed)),
        };

        AssertAllNotSupported(exceptions, "Bridge", "MCU");
    }

    [Fact]
    public void Analog_AllOverloads_Throw_PlatformNotSupportedException()
    {
        var platform = CreatePlatform();
        var pin = platform.Pins.UserRed1;
        var reference = new Voltage(3.3, Voltage.UnitType.Volts);

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreateAnalogInputPort(pin)),
            Record.Exception(() => platform.CreateAnalogInputPort(pin, 3.3f)),
            Record.Exception(() => platform.CreateAnalogInputPort(pin, reference)),
            Record.Exception(() => platform.CreateAnalogInputPort(pin, 1, TimeSpan.FromSeconds(1), reference)),
        };

        AssertAllNotSupported(exceptions, "Bridge", "MCU");
    }

    [Fact]
    public void Interface_And_Default_Interface_Analog_Dispatch_Throw_PlatformNotSupportedException()
    {
        var platform = CreatePlatform();
        var pin = platform.Pins.UserRed1;
        var analog = (IAnalogInputController)platform;
        var observable = (IObservableAnalogInputController)platform;
        var analogArray = (IAnalogInputArrayController)platform;

        var exceptions = new[]
        {
            Record.Exception(() => analog.CreateAnalogInputPort(pin)),
            Record.Exception(() => analog.CreateAnalogInputPort(pin, new Voltage(3.3, Voltage.UnitType.Volts))),
            Record.Exception(() => observable.CreateAnalogInputPort(pin)),
            Record.Exception(() => observable.CreateAnalogInputPort(pin, 1)),
            Record.Exception(() => observable.CreateAnalogInputPort(pin, 1, TimeSpan.FromSeconds(1))),
            Record.Exception(() => analogArray.CreateAnalogInputArray(pin)),
        };

        AssertAllNotSupported(exceptions, "Bridge", "MCU");
    }

    [Fact]
    public void Pwm_Throw_PlatformNotSupportedException()
    {
        var platform = CreatePlatform();
        var pin = platform.Pins.UserRed1;
        var frequency = new Frequency(100, Frequency.UnitType.Hertz);

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreatePwmPort(pin, frequency)),
            Record.Exception(() => platform.CreatePwmPort(pin, frequency, 0.5f, false)),
        };

        AssertAllNotSupported(exceptions, "Bridge", "MCU");
    }

    [Fact]
    public void LedPins_Are_Rejected_By_Input_Interrupt_BiDirectional_Counter_Analyzer_And_Pwm_Apis()
    {
        var platform = CreatePlatform();
        var pin = platform.Pins.UserRed1;

        var exceptions = new[]
        {
            Record.Exception(() => platform.CreateDigitalInputPort(pin)),
            Record.Exception(() => platform.CreateDigitalInputPort(pin, ResistorMode.Disabled)),
            Record.Exception(() => platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled)),
            Record.Exception(() => platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled, TimeSpan.Zero, TimeSpan.Zero)),
            Record.Exception(() => platform.CreateBiDirectionalPort(pin)),
            Record.Exception(() => platform.CreateBiDirectionalPort(pin, false)),
            Record.Exception(() => platform.CreateBiDirectionalPort(pin, false, InterruptMode.None, ResistorMode.Disabled, PortDirectionType.Input, TimeSpan.Zero, TimeSpan.Zero)),
            Record.Exception(() => platform.CreateBiDirectionalInterruptPort(pin, false, InterruptMode.None, ResistorMode.Disabled, PortDirectionType.Input, TimeSpan.Zero, TimeSpan.Zero)),
            Record.Exception(() => platform.CreateCounter(pin, InterruptMode.EdgeFalling)),
            Record.Exception(() => platform.CreateDigitalSignalAnalyzer(pin, false)),
            Record.Exception(() => platform.CreatePwmPort(pin, new Frequency(100, Frequency.UnitType.Hertz))),
        };

        AssertAllNotSupported(exceptions, "LED");
    }

    [Theory]
    [InlineData("ttyHS1")]
    [InlineData("/dev/ttyHS1")]
    [InlineData("/dev//ttyHS1")]
    [InlineData("//dev///ttyHS1")]
    [InlineData("/dev/./ttyHS1")]
    [InlineData("/dev/serial/../ttyHS1")]
    [InlineData("serial/../ttyHS1")]
    [InlineData("/DEV/TTYHS1")]
    [InlineData("ttyhs1")]
    public void IsReservedSerialPort_Recognizes_Canonical_Reserved_Port(string systemName)
    {
        Assert.True(ArduinoUnoQ.IsReservedSerialPort(systemName));
    }

    [Theory]
    [InlineData("ttyS0")]
    [InlineData("/dev/ttyS0")]
    [InlineData("/dev/ttyHS10")]
    [InlineData("/dev/ttyHS1-aux")]
    [InlineData("dev/ttyHS1")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void IsReservedSerialPort_Allows_Other_Ports(string? systemName)
    {
        Assert.False(ArduinoUnoQ.IsReservedSerialPort(systemName));
    }

    [Theory]
    [InlineData("ttyHS1")]
    [InlineData("/dev/ttyHS1")]
    [InlineData("/dev//ttyHS1")]
    [InlineData("/dev/./ttyHS1")]
    [InlineData("/dev/serial/../ttyHS1")]
    [InlineData("serial/../ttyHS1")]
    public void CreateSerialPort_Rejects_Reserved_TtyHS1(string systemName)
    {
        var platform = CreatePlatform();
        var portName = SerialPortName.Create(systemName, platform);

        var exception = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateSerialPort(portName));

        Assert.Contains("arduino-router", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/dev/ttyHS1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("must not be opened directly", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateSerialMessagePort_Rejects_Reserved_TtyHS1()
    {
        var platform = CreatePlatform();
        var portName = SerialPortName.Create("/dev/ttyHS1", platform);

        Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateSerialMessagePort(portName, new byte[] { 13, 10 }, preserveDelimiter: true));
    }

    private static void AssertAllNotSupported(Exception?[] exceptions, params string[] expectedMessageFragments)
    {
        foreach (var exception in exceptions)
        {
            var notSupported = Assert.IsType<PlatformNotSupportedException>(exception);
            Assert.False(string.IsNullOrWhiteSpace(notSupported.Message));
            foreach (var fragment in expectedMessageFragments)
            {
                Assert.True(
                    notSupported.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase),
                    $"Expected message to contain '{fragment}', but was: {notSupported.Message}");
            }
        }
    }
}
