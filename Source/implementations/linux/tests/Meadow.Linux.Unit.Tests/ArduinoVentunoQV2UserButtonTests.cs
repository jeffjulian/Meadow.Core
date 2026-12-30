using Meadow;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2UserButtonTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoVentunoQ CreatePlatform(Func<Gpiod?> gpiodFactory)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", null, gpiodFactory);
    }

    private static ArduinoVentunoQ.UserButtonPin CreatePin(
        ArduinoVentunoQ platform,
        string chip = ArduinoVentunoQ.UserButtonGpioChip,
        int offset = ArduinoVentunoQ.UserButtonGpioOffset)
    {
        return new ArduinoVentunoQ.UserButtonPin(platform, "UserButton", "UserButton", chip, offset, null);
    }

    [Fact]
    public void Platform_GetPin_Returns_Verified_UserButton_Pin_With_Input_Only_Channel()
    {
        var platform = CreatePlatform(() => new FakeGpiod());

        var upper = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(platform.GetPin("UserButton"));
        var lower = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(platform.GetPin("userbutton"));
        Assert.Equal("UserButton", upper.Name);
        Assert.Equal("UserButton", upper.Key);
        Assert.Equal("gpiochip2", upper.Chip);
        Assert.Equal(79, upper.Offset);
        Assert.NotSame(upper, lower);
        Assert.Equal("gpiochip2", lower.Chip);
        Assert.Equal(79, lower.Offset);

        var channel = Assert.IsType<DigitalChannelInfo>(Assert.Single(upper.SupportedChannels!));
        Assert.True(channel.InputCapable);
        Assert.False(channel.OutputCapable);
        Assert.False(channel.InterruptCapable);
        Assert.True(channel.PullUpCapable);
        Assert.True(channel.PullDownCapable);
        Assert.True(channel.InverseLogic);

        Assert.DoesNotContain(platform.Pins.AllPins, pin => pin.Name == "UserButton");
        Assert.Equal(12, platform.Pins.AllPins.Count);
        Assert.Throws<KeyNotFoundException>(() => platform.GetPin("User Button"));
        Assert.Throws<KeyNotFoundException>(() => platform.GetPin("NoSuchPin"));
    }

    [Fact]
    public void UserButtonInputPort_Reports_Active_Low_State_And_Releases_Once()
    {
        var line = new FakeLineInfo { Name = "Home Key", Offset = 79 };
        var gpiod = new FakeGpiod
        {
            OnGetLine = pin =>
            {
                Assert.Equal("gpiochip2", Assert.IsType<ArduinoVentunoQ.UserButtonPin>(pin).Chip);
                Assert.Equal(79, Assert.IsType<ArduinoVentunoQ.UserButtonPin>(pin).Offset);
                return line;
            }
        };
        var platform = CreatePlatform(() => gpiod);
        var pin = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(platform.GetPin("UserButton"));

        var port = Assert.IsType<ArduinoVentunoQ.UserButtonInputPort>(
            platform.CreateDigitalInputPort(pin, ResistorMode.InternalPullUp));

        Assert.Equal(1, gpiod.GetLineCallCount);
        Assert.Same(pin, gpiod.LastRequestedPin);
        Assert.Equal(new[] { GpiodLineBias.PullUp }, line.InputBiases.ToArray());
        Assert.Equal(ResistorMode.InternalPullUp, port.Resistor);

        // Active-low per device tree: raw low (0) means pressed (logical true).
        line.Value = false;
        Assert.True(port.State);
        line.Value = true;
        Assert.False(port.State);
        line.Value = false;
        Assert.True(port.State);
        Assert.Equal(3, line.GetValueCallCount);

        port.Resistor = ResistorMode.InternalPullUp;
        Assert.Equal(ResistorMode.InternalPullUp, port.Resistor);
        var changed = Assert.Throws<NotSupportedException>(() => port.Resistor = ResistorMode.InternalPullDown);
        Assert.Contains("ResistorMode", changed.Message, StringComparison.Ordinal);
        Assert.Equal(ResistorMode.InternalPullUp, port.Resistor);
        Assert.Throws<ArgumentOutOfRangeException>(() => port.Resistor = (ResistorMode)99);

        Assert.Equal(0, line.ReleaseCallCount);
        port.Dispose();
        Assert.Equal(1, line.ReleaseCallCount);
        Assert.True(line.IsReleased);
        Assert.Throws<ObjectDisposedException>(() => _ = port.State);

        port.Dispose();
        Assert.Equal(1, line.ReleaseCallCount);
    }

    [Theory]
    [InlineData(ResistorMode.Disabled, GpiodLineBias.Disabled)]
    [InlineData(ResistorMode.ExternalPullDown, GpiodLineBias.Disabled)]
    [InlineData(ResistorMode.ExternalPullUp, GpiodLineBias.Disabled)]
    [InlineData(ResistorMode.InternalPullUp, GpiodLineBias.PullUp)]
    [InlineData(ResistorMode.InternalPullDown, GpiodLineBias.PullDown)]
    public void UserButtonInputPort_Maps_Resistor_Mode_To_Gpiod_Line_Bias(
        ResistorMode resistorMode,
        GpiodLineBias expectedBias)
    {
        var line = new FakeLineInfo();
        var gpiod = new FakeGpiod { OnGetLine = _ => line };
        var platform = CreatePlatform(() => gpiod);
        var pin = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(platform.GetPin("UserButton"));

        using var port = Assert.IsType<ArduinoVentunoQ.UserButtonInputPort>(
            platform.CreateDigitalInputPort(pin, resistorMode));

        Assert.Equal(new[] { expectedBias }, line.InputBiases.ToArray());
        Assert.Equal(resistorMode, port.Resistor);

        var same = port.Resistor;
        port.Resistor = same;
        Assert.Equal(expectedBias, Assert.Single(line.InputBiases));
        Assert.Equal(1, gpiod.GetLineCallCount);
    }

    [Fact]
    public void UserButtonInputPort_Invalid_Resistor_Mode_Throws_Before_Gpiod_Factory()
    {
        var factoryCalls = 0;
        var platform = CreatePlatform(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return new FakeGpiod();
        });
        var pin = CreatePin(platform);

        var direct = Assert.Throws<ArgumentOutOfRangeException>(() =>
            platform.CreateDigitalInputPort(pin, (ResistorMode)99));
        Assert.Equal("resistorMode", direct.ParamName);
        Assert.Equal(0, Volatile.Read(ref factoryCalls));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArduinoVentunoQ.UserButtonInputPort.NormalizeResistorMode((ResistorMode)99));
        Assert.Equal(ResistorMode.Disabled, ArduinoVentunoQ.UserButtonInputPort.NormalizeResistorMode(ResistorMode.Disabled));
        Assert.Equal(GpiodLineBias.Disabled, ArduinoVentunoQ.UserButtonInputPort.MapResistorMode(ResistorMode.Disabled));
        Assert.Equal(GpiodLineBias.Disabled, ArduinoVentunoQ.UserButtonInputPort.MapResistorMode(ResistorMode.ExternalPullUp));
        Assert.Equal(GpiodLineBias.Disabled, ArduinoVentunoQ.UserButtonInputPort.MapResistorMode(ResistorMode.ExternalPullDown));
        Assert.Equal(GpiodLineBias.PullUp, ArduinoVentunoQ.UserButtonInputPort.MapResistorMode(ResistorMode.InternalPullUp));
        Assert.Equal(GpiodLineBias.PullDown, ArduinoVentunoQ.UserButtonInputPort.MapResistorMode(ResistorMode.InternalPullDown));
    }

    [Fact]
    public void UserButtonInputPort_Wrong_Chip_Or_Offset_Is_Rejected_Before_Gpiod_Factory()
    {
        var factoryCalls = 0;
        var platform = CreatePlatform(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return new FakeGpiod();
        });

        var wrongChip = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInputPort(CreatePin(platform, chip: "gpiochip9")));
        Assert.Contains("verified", wrongChip.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gpiochip2", wrongChip.Message, StringComparison.Ordinal);
        Assert.Contains("79", wrongChip.Message, StringComparison.Ordinal);

        var wrongOffset = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInputPort(CreatePin(platform, offset: 80)));
        Assert.Contains("verified", wrongOffset.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gpiochip2", wrongOffset.Message, StringComparison.Ordinal);
        Assert.Contains("79", wrongOffset.Message, StringComparison.Ordinal);

        Assert.Equal(0, Volatile.Read(ref factoryCalls));
    }

    [Fact]
    public void UserButtonInputPort_Missing_Gpiod_Throws_Explicit_PlatformNotSupportedException()
    {
        var nullFactoryPlatform = CreatePlatform(() => null);
        var pinFromNullFactory = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(nullFactoryPlatform.GetPin("UserButton"));
        var nullError = Assert.Throws<PlatformNotSupportedException>(() =>
            nullFactoryPlatform.CreateDigitalInputPort(pinFromNullFactory));
        Assert.Contains("libgpiod", nullError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gpiochip2", nullError.Message, StringComparison.Ordinal);
        Assert.Contains("79", nullError.Message, StringComparison.Ordinal);
        Assert.Contains("not available", nullError.Message, StringComparison.OrdinalIgnoreCase);

        var throwingPlatform = CreatePlatform(() => throw new DllNotFoundException("libgpiod.so missing"));
        var throwingPin = Assert.IsType<ArduinoVentunoQ.UserButtonPin>(throwingPlatform.GetPin("UserButton"));
        var throwingError = Assert.Throws<PlatformNotSupportedException>(() =>
            throwingPlatform.CreateDigitalInputPort(throwingPin));
        Assert.Contains("libgpiod", throwingError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gpiochip2", throwingError.Message, StringComparison.Ordinal);
        Assert.Contains("libgpiod.so missing", throwingError.Message, StringComparison.Ordinal);
        Assert.IsType<DllNotFoundException>(throwingError.InnerException);
    }

    [Fact]
    public void UserButtonInputPort_Wraps_GetLine_And_RequestInput_Errors()
    {
        var gpiod = new FakeGpiod();
        var platform = CreatePlatform(() => gpiod);
        var pin = CreatePin(platform);

        var getLineFailures = new Exception[]
        {
            new NativeException("native line failure"),
            new InvalidOperationException("invalid line failure"),
            new IOException("io line failure")
        };

        foreach (var failure in getLineFailures)
        {
            gpiod.OnGetLine = _ => throw failure;
            var accessError = Assert.Throws<PlatformNotSupportedException>(() =>
                platform.CreateDigitalInputPort(pin, ResistorMode.Disabled));
            Assert.Contains("gpiochip2", accessError.Message, StringComparison.Ordinal);
            Assert.Contains("79", accessError.Message, StringComparison.Ordinal);
            Assert.Contains(failure.Message, accessError.Message, StringComparison.Ordinal);
            Assert.Same(failure, accessError.InnerException);
        }

        gpiod.OnGetLine = _ => null;
        var nullLine = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInputPort(pin, ResistorMode.Disabled));
        Assert.Contains("not available", nullLine.Message, StringComparison.OrdinalIgnoreCase);

        gpiod.OnGetLine = _ => new FakeLineInfo { IsInvalid = true };
        var invalidLine = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInputPort(pin, ResistorMode.Disabled));
        Assert.Contains("not available", invalidLine.Message, StringComparison.OrdinalIgnoreCase);

        var requestFailures = new Exception[]
        {
            new NativeException("native request busy"),
            new InvalidOperationException("invalid request busy"),
            new IOException("io request busy")
        };

        foreach (var failure in requestFailures)
        {
            var line = new FakeLineInfo { RequestInputException = failure };
            gpiod.OnGetLine = _ => line;
            var requestError = Assert.Throws<PlatformNotSupportedException>(() =>
                platform.CreateDigitalInputPort(pin, ResistorMode.Disabled));
            Assert.Contains("Unable to request", requestError.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("gpio-keys", requestError.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Home Key", requestError.Message, StringComparison.Ordinal);
            Assert.Contains(failure.Message, requestError.Message, StringComparison.Ordinal);
            Assert.Same(failure, requestError.InnerException);
            Assert.Equal(0, line.ReleaseCallCount);
        }
    }

    [Fact]
    public void UserButtonInputPort_Unsupported_Operations_Throw_Explicit_PlatformNotSupportedException()
    {
        var platform = CreatePlatform(() => new FakeGpiod());
        var pin = platform.GetPin("UserButton");

        var output = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateDigitalOutputPort(pin));
        Assert.Contains("input-only", output.Message, StringComparison.OrdinalIgnoreCase);

        var pwm = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreatePwmPort(pin, new Frequency(1000d, Frequency.UnitType.Hertz)));
        Assert.Contains("user button", pwm.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PWM", pwm.Message, StringComparison.OrdinalIgnoreCase);

        var dac = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogOutputPort(pin));
        Assert.Contains("DAC", dac.Message, StringComparison.OrdinalIgnoreCase);

        var analog = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogInputPort(pin));
        Assert.Contains("Analog inputs", analog.Message, StringComparison.OrdinalIgnoreCase);
        var observableAnalog = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateAnalogInputPort(pin, 2, TimeSpan.FromMilliseconds(1), new Voltage(3.3, Voltage.UnitType.Volts)));
        Assert.Contains("Analog inputs", observableAnalog.Message, StringComparison.OrdinalIgnoreCase);

        var interrupt = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled));
        Assert.Contains("user button", interrupt.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Interrupts", interrupt.Message, StringComparison.OrdinalIgnoreCase);
        var interruptDebounced = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalInterruptPort(pin, InterruptMode.EdgeBoth, ResistorMode.Disabled, TimeSpan.FromMilliseconds(1), TimeSpan.Zero));
        Assert.Contains("user button", interruptDebounced.Message, StringComparison.OrdinalIgnoreCase);

        var bidirectional = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateBiDirectionalPort(pin, false));
        Assert.Contains("user button", bidirectional.Message, StringComparison.OrdinalIgnoreCase);
        var bidirectionalInterrupt = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateBiDirectionalInterruptPort(pin, false, InterruptMode.EdgeBoth, ResistorMode.Disabled, PortDirectionType.Input, TimeSpan.Zero, TimeSpan.Zero));
        Assert.Contains("user button", bidirectionalInterrupt.Message, StringComparison.OrdinalIgnoreCase);

        var counter = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateCounter(pin, InterruptMode.EdgeRising));
        Assert.Contains("user button", counter.Message, StringComparison.OrdinalIgnoreCase);

        var analyzer = Assert.Throws<PlatformNotSupportedException>(() =>
            platform.CreateDigitalSignalAnalyzer(pin, captureDutyCycle: false));
        Assert.Contains("user button", analyzer.Message, StringComparison.OrdinalIgnoreCase);
    }
}
