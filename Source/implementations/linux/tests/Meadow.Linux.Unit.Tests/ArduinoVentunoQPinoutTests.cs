using Meadow;
using Meadow.Hardware;
using Meadow.Pinouts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQPinoutTests
{
    private static readonly (string Property, string Name, string Key, string LedClassName)[] ExpectedPins =
    {
        ("Led1Red", "pca963x:red", "Led1Red", "pca963x:red"),
        ("Led1Green", "pca963x:green", "Led1Green", "pca963x:green"),
        ("Led1Blue", "pca963x:blue", "Led1Blue", "pca963x:blue"),
        ("Led2Red", "pca963x:red_1", "Led2Red", "pca963x:red_1"),
        ("Led2Green", "pca963x:green_1", "Led2Green", "pca963x:green_1"),
        ("Led2Blue", "pca963x:blue_1", "Led2Blue", "pca963x:blue_1"),
        ("Led3Red", "pca963x:red_2", "Led3Red", "pca963x:red_2"),
        ("Led3Green", "pca963x:green_2", "Led3Green", "pca963x:green_2"),
        ("Led3Blue", "pca963x:blue_2", "Led3Blue", "pca963x:blue_2"),
        ("Led4Red", "pca963x:red_3", "Led4Red", "pca963x:red_3"),
        ("Led4Green", "pca963x:green_3", "Led4Green", "pca963x:green_3"),
        ("Led4Blue", "pca963x:blue_3", "Led4Blue", "pca963x:blue_3"),
    };

    [Fact]
    public void Pinout_Exposes_Exactly_Twelve_Led_Pins()
    {
        var pinout = new ArduinoVentunoQPinout();

        Assert.Equal(12, pinout.AllPins.Count);
        Assert.Equal(
            ExpectedPins.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase),
            pinout.AllPins.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(
            ExpectedPins.Select(p => p.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase),
            pinout.AllPins.Select(p => p.Key.ToString()!).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(12, pinout.AllPins.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(12, pinout.AllPins.Select(p => p.Key.ToString()!).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Pinout_Pins_Have_Exact_Led_Class_Names_And_Output_Only_Channels()
    {
        var pinout = new ArduinoVentunoQPinout();

        foreach (var expected in ExpectedPins)
        {
            var pin = pinout.AllPins.Single(p => p.Name == expected.Name);
            var ledPin = Assert.IsType<ArduinoVentunoQ.LedPin>(pin);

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
        var properties = typeof(ArduinoVentunoQPinout)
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
        var pinout = new ArduinoVentunoQPinout();

        Assert.Equal("pca963x:red", pinout["pca963x:red"].Name);
        Assert.Equal("pca963x:red", pinout["PCA963X:RED"].Name);
        Assert.Equal("pca963x:red", pinout["Led1Red"].Name);
        Assert.Equal("pca963x:red", pinout["led1red"].Name);
        Assert.Equal("Led2Green", pinout["led2green"].Key);
        Assert.Throws<KeyNotFoundException>(() => pinout["D13"]);
    }

    [Fact]
    public void Pinout_Has_No_RaspberryPi_Or_Header_Aliases()
    {
        var pinout = new ArduinoVentunoQPinout();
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
            Assert.StartsWith("pca963x:", pin.Name);
            AssertNoForbiddenPrefix(pin.Name, forbiddenPrefixes);
            AssertNoForbiddenPrefix(pin.Key.ToString()!, forbiddenPrefixes);
        }

        var pinProperties = typeof(ArduinoVentunoQPinout)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(IPin) && p.GetIndexParameters().Length == 0)
            .Select(p => p.Name);

        foreach (var property in pinProperties)
        {
            AssertNoForbiddenPrefix(property, forbiddenPrefixes);
        }
    }
}