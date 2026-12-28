using Meadow;
using Meadow.Hardware;
using Meadow.Units;
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace M4L.Unit.Tests;

public class LinuxLedOutputPortTests
{
    private const string UserRedLed = "test-led";

    [Fact]
    public void LedOutputPort_Reads_And_Writes_Brightness_Using_Custom_Root()
    {
        var root = CreateTempRoot();
        try
        {
            var ledDirectory = Path.Combine(root, UserRedLed);
            Directory.CreateDirectory(ledDirectory);
            var brightnessPath = Path.Combine(ledDirectory, "brightness");
            File.WriteAllText(brightnessPath, "0\n");

            var pin = CreateLedPin(UserRedLed);
            var port = new LinuxLedOutputPort(pin, pin.LedClassName, initialState: true, root);

            Assert.Equal(brightnessPath, port.BrightnessPath);
            Assert.True(port.InitialState);
            Assert.Equal("0\n", File.ReadAllText(brightnessPath));
            Assert.False(port.State);

            port.State = true;
            Assert.Equal("1", File.ReadAllText(brightnessPath).Trim());
            Assert.True(port.State);

            port.State = false;
            Assert.Equal("0", File.ReadAllText(brightnessPath).Trim());
            Assert.False(port.State);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void LedOutputPort_Channel_Is_Output_Only()
    {
        var root = CreateTempRoot();
        try
        {
            var pin = CreateLedPin(UserRedLed);
            var port = new LinuxLedOutputPort(pin, pin.LedClassName, initialState: false, root);

            Assert.Equal(pin, port.Pin);
            Assert.False(port.Channel.InputCapable);
            Assert.True(port.Channel.OutputCapable);
            Assert.False(port.Channel.InterruptCapable);
            Assert.False(port.Channel.PullDownCapable);
            Assert.False(port.Channel.PullUpCapable);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void LedOutputPort_Missing_Brightness_File_Throws_Clear_FileNotFoundException()
    {
        var root = CreateTempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, UserRedLed));
            var pin = CreateLedPin(UserRedLed);
            var port = new LinuxLedOutputPort(pin, pin.LedClassName, initialState: false, root);

            var readException = Assert.Throws<FileNotFoundException>(() => _ = port.State);
            Assert.Contains("not found", readException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(UserRedLed, readException.Message, StringComparison.Ordinal);

            var writeException = Assert.Throws<FileNotFoundException>(() => port.State = true);
            Assert.Contains("not found", writeException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(UserRedLed, writeException.Message, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void LedOutputPort_Permission_Denied_Throws_Actionable_UnauthorizedAccessException()
    {
        var root = CreateTempRoot();
        try
        {
            // A directory at the brightness path makes file access fail with access denied
            // regardless of whether the test process is elevated.
            Directory.CreateDirectory(Path.Combine(root, UserRedLed, "brightness"));
            var pin = CreateLedPin(UserRedLed);
            var port = new LinuxLedOutputPort(pin, pin.LedClassName, initialState: false, root);

            var readException = Assert.Throws<UnauthorizedAccessException>(() => _ = port.State);
            Assert.Contains("gpiod", readException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("chmod", readException.Message, StringComparison.OrdinalIgnoreCase);

            var writeException = Assert.Throws<UnauthorizedAccessException>(() => port.State = true);
            Assert.Contains("gpiod", writeException.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("chmod", writeException.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void ArduinoUnoQ_LedOutputPort_Active_Trigger_Blocks_State_False_Without_Writing_Files()
    {
        var root = CreateTempRoot();
        try
        {
            var ledDirectory = Path.Combine(root, UserRedLed);
            Directory.CreateDirectory(ledDirectory);
            var brightnessPath = Path.Combine(ledDirectory, "brightness");
            var triggerPath = Path.Combine(ledDirectory, "trigger");
            const string activeTriggerText = "none panic default-on [default-on] bluetooth-power\n";
            const string brightnessText = "1\n";
            File.WriteAllText(brightnessPath, brightnessText);
            File.WriteAllText(triggerPath, activeTriggerText);

            var pin = CreateLedPin(UserRedLed);
            using var port = new ArduinoUnoQ.LedOutputPort(pin, pin.LedClassName, initialState: false, root);

            var exception = Assert.Throws<InvalidOperationException>(() => port.State = false);

            Assert.Contains("default-on", exception.Message, StringComparison.Ordinal);
            Assert.Contains(triggerPath, exception.Message, StringComparison.Ordinal);
            Assert.Contains("detach", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("clear", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(brightnessText, File.ReadAllText(brightnessPath));
            Assert.Equal(activeTriggerText, File.ReadAllText(triggerPath));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void ArduinoUnoQ_LedOutputPort_Active_Trigger_Allows_State_True_And_Leaves_Trigger_Unchanged()
    {
        var root = CreateTempRoot();
        try
        {
            var ledDirectory = Path.Combine(root, UserRedLed);
            Directory.CreateDirectory(ledDirectory);
            var brightnessPath = Path.Combine(ledDirectory, "brightness");
            var triggerPath = Path.Combine(ledDirectory, "trigger");
            const string activeTriggerText = "none [default-on] bluetooth-power\n";
            File.WriteAllText(brightnessPath, "0\n");
            File.WriteAllText(triggerPath, activeTriggerText);

            var pin = CreateLedPin(UserRedLed);
            using var port = new ArduinoUnoQ.LedOutputPort(pin, pin.LedClassName, initialState: false, root);

            port.State = true;

            Assert.Equal("1", File.ReadAllText(brightnessPath).Trim());
            Assert.Equal(activeTriggerText, File.ReadAllText(triggerPath));
            Assert.True(port.State);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void ArduinoUnoQ_LedOutputPort_Inactive_None_Trigger_Allows_State_False()
    {
        var root = CreateTempRoot();
        try
        {
            var ledDirectory = Path.Combine(root, UserRedLed);
            Directory.CreateDirectory(ledDirectory);
            var brightnessPath = Path.Combine(ledDirectory, "brightness");
            var triggerPath = Path.Combine(ledDirectory, "trigger");
            const string triggerText = "default-on [none] rfkill0\n";
            File.WriteAllText(brightnessPath, "1\n");
            File.WriteAllText(triggerPath, triggerText);

            var pin = CreateLedPin(UserRedLed);
            using var port = new ArduinoUnoQ.LedOutputPort(pin, pin.LedClassName, initialState: false, root);

            port.State = false;

            Assert.Equal("0", File.ReadAllText(brightnessPath).Trim());
            Assert.Equal(triggerText, File.ReadAllText(triggerPath));
            Assert.False(port.State);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void ArduinoUnoQ_LedOutputPort_Missing_Trigger_File_Allows_State_False()
    {
        var root = CreateTempRoot();
        try
        {
            var ledDirectory = Path.Combine(root, UserRedLed);
            Directory.CreateDirectory(ledDirectory);
            var brightnessPath = Path.Combine(ledDirectory, "brightness");
            var triggerPath = Path.Combine(ledDirectory, "trigger");
            File.WriteAllText(brightnessPath, "1\n");

            var pin = CreateLedPin(UserRedLed);
            using var port = new ArduinoUnoQ.LedOutputPort(pin, pin.LedClassName, initialState: false, root);

            port.State = false;

            Assert.Equal("0", File.ReadAllText(brightnessPath).Trim());
            Assert.False(File.Exists(triggerPath));
            Assert.False(port.State);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("/abs")]
    public void LedPin_Rejects_Unsafe_Led_Class_Names(string ledClassName)
    {
        Assert.Throws<ArgumentException>(() =>
            new LinuxLedPin(null, "name", "key", ledClassName));
    }

    [Fact]
    public void LedOutputPort_Rejects_Unsafe_Led_Class_Name()
    {
        var root = CreateTempRoot();
        try
        {
            var pin = CreateLedPin(UserRedLed);

            Assert.Throws<ArgumentException>(() =>
                new LinuxLedOutputPort(pin, "../escape", initialState: false, root));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public void RaspberryPi_LedPin_And_Port_Preserve_Led_Class_Path()
    {
        var pin = new RaspberryPi.LedPin(null, "ACT", "ACT", null);

        Assert.Equal("ACT", pin.LedClassName);

        using var port = pin.CreateOutputPort(false);
        var piPort = Assert.IsType<RaspberryPi.LedOutputPort>(port);
        Assert.Equal(Path.Combine("/sys/class/leds", "ACT", "brightness"), piPort.BrightnessPath);
    }

    [Fact]
    public void Linux_CreateDigitalOutputPort_Uses_RaspberryPi_LedPort()
    {
        var pi = (RaspberryPi)RuntimeHelpers.GetUninitializedObject(typeof(RaspberryPi));
        var pin = new RaspberryPi.LedPin(null, "ACT", "ACT", null);

        using var port = pi.CreateDigitalOutputPort(pin, false);

        Assert.IsType<RaspberryPi.LedOutputPort>(port);
        Assert.Equal("ACT", port.Pin.Name);
    }

    [Fact]
    public void RaspberryPi_CreateSpiBus_Rejects_Led_Pins_In_Any_Line_Position()
    {
        var pi = (RaspberryPi)RuntimeHelpers.GetUninitializedObject(typeof(RaspberryPi));
        var ledPin = new RaspberryPi.LedPin(null, "ACT", "ACT", null);
        var regularPin = new GpiodPin(null, "GPIO4", "GPIO4", "gpiochip0", 4);
        var speed = new Frequency(1, Frequency.UnitType.Megahertz);

        var pinSets = new[]
        {
            (Clock: (IPin)ledPin, Mosi: (IPin)regularPin, Miso: (IPin)regularPin),
            (Clock: (IPin)regularPin, Mosi: (IPin)ledPin, Miso: (IPin)regularPin),
            (Clock: (IPin)regularPin, Mosi: (IPin)regularPin, Miso: (IPin)ledPin),
        };

        foreach (var pins in pinSets)
        {
            var exception = Assert.Throws<PlatformNotSupportedException>(() =>
                pi.CreateSpiBus(pins.Clock, pins.Mosi, pins.Miso, SpiClockConfiguration.Mode.Mode0, speed));

            Assert.Contains("LED", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static ArduinoUnoQ.LedPin CreateLedPin(string ledClassName)
    {
        return new ArduinoUnoQ.LedPin(null, ledClassName, ledClassName, ledClassName, null);
    }

    private static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "meadow-led-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTempRoot(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }
}
