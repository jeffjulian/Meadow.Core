using Meadow;
using Meadow.Hardware;
using Meadow.Pinouts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoUnoQPinoutTests
{
    private static readonly (string Property, string Name, string Key, string LedClassName)[] ExpectedPins =
    {
        ("UserRed1", "unoq:user-red1", "UserRed1", "unoq:user-red1"),
        ("UserGreen1", "unoq:user-green1", "UserGreen1", "unoq:user-green1"),
        ("UserBlue1", "unoq:user-blue1", "UserBlue1", "unoq:user-blue1"),
        ("PanicRed2", "unoq:panic-red2", "PanicRed2", "unoq:panic-red2"),
        ("WlanGreen2", "unoq:wlan-green2", "WlanGreen2", "unoq:wlan-green2"),
        ("BtBlue2", "unoq:bt-blue2", "BtBlue2", "unoq:bt-blue2"),
    };

    [Fact]
    public void Pinout_Exposes_Exactly_Six_Led_Pins()
    {
        var pinout = new ArduinoUnoQPinout();

        Assert.Equal(6, pinout.AllPins.Count);
        Assert.Equal(
            ExpectedPins.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase),
            pinout.AllPins.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(
            ExpectedPins.Select(p => p.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase),
            pinout.AllPins.Select(p => p.Key.ToString()!).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(6, pinout.AllPins.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(6, pinout.AllPins.Select(p => p.Key.ToString()!).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Pinout_Pins_Have_Exact_Led_Class_Names_And_Output_Only_Channels()
    {
        var pinout = new ArduinoUnoQPinout();

        foreach (var expected in ExpectedPins)
        {
            var pin = pinout.AllPins.Single(p => p.Name == expected.Name);
            var ledPin = Assert.IsType<ArduinoUnoQ.LedPin>(pin);

            Assert.Equal(expected.Name, ledPin.Name);
            Assert.Equal(expected.Key, ledPin.Key);
            Assert.Equal(expected.LedClassName, ledPin.LedClassName);
            Assert.NotNull(ledPin.SupportedChannels);
            var channel = Assert.Single(ledPin.SupportedChannels!);
            var digital = Assert.IsType<DigitalChannelInfo>(channel);
            Assert.False(digital.InputCapable);
            Assert.True(digital.OutputCapable);
            Assert.False(digital.InterruptCapable);
            Assert.False(digital.PullDownCapable);
            Assert.False(digital.PullUpCapable);
        }
    }

    [Fact]
    public void Pinout_Exposes_Only_Expected_Pin_Properties()
    {
        var properties = typeof(ArduinoUnoQPinout)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(IPin) && p.GetIndexParameters().Length == 0)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ExpectedPins.Select(p => p.Property).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
            properties);
    }

    [Fact]
    public void Pinout_Indexer_Is_CaseInsensitive_For_Name_And_Key()
    {
        var pinout = new ArduinoUnoQPinout();

        Assert.Equal("unoq:user-red1", pinout["unoq:user-red1"].Name);
        Assert.Equal("unoq:user-red1", pinout["UNOQ:USER-RED1"].Name);
        Assert.Equal("unoq:user-red1", pinout["UserRed1"].Name);
        Assert.Equal("unoq:user-red1", pinout["userred1"].Name);
        Assert.Equal("WlanGreen2", pinout["wlangreen2"].Key);
        Assert.Throws<KeyNotFoundException>(() => pinout["D13"]);
    }

    [Fact]
    public void Pinout_Has_No_RaspberryPi_Or_Header_Aliases()
    {
        var pinout = new ArduinoUnoQPinout();
        var forbiddenPrefixes = new[] { "GPIO", "SPI", "I2C", "ACT", "PIN" };

        static void AssertNoForbiddenPrefix(string value, string[] prefixes)
        {
            foreach (var prefix in prefixes)
            {
                Assert.False(
                    value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                    $"'{value}' must not start with forbidden alias prefix '{prefix}'.");
            }
        }

        foreach (var pin in pinout.AllPins)
        {
            Assert.StartsWith("unoq:", pin.Name);
            AssertNoForbiddenPrefix(pin.Name, forbiddenPrefixes);
            AssertNoForbiddenPrefix(pin.Key.ToString()!, forbiddenPrefixes);
        }

        var pinProperties = typeof(ArduinoUnoQPinout)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(IPin) && p.GetIndexParameters().Length == 0)
            .Select(p => p.Name);

        foreach (var property in pinProperties)
        {
            AssertNoForbiddenPrefix(property, forbiddenPrefixes);
        }
    }
}
