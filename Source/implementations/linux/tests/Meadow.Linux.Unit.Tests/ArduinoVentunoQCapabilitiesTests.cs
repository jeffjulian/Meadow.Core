using Meadow;
using System.Linq;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQCapabilitiesTests
{
    [Fact]
    public void Linux_Mpu_Capabilities_Match_Verified_Hardware()
    {
        var capabilities = ArduinoVentunoQ.CreateCapabilities();

        Assert.True(capabilities.Network.HasWiFi);
        Assert.True(capabilities.Network.HasEthernet);
        Assert.False(capabilities.Analog.HasAdc);
        Assert.Null(capabilities.Analog.AdcResolution);
        Assert.True(capabilities.Storage.HasSd);
    }

    [Fact]
    public void Capabilities_Describe_Linux_Mpu_Only_And_Do_Not_Advertise_Mcu_Or_Bluetooth()
    {
        var capabilities = ArduinoVentunoQ.CreateCapabilities();

        Assert.Equal(
            new[] { nameof(DeviceCapabilities.Analog), nameof(DeviceCapabilities.Network), nameof(DeviceCapabilities.Storage) }.OrderBy(n => n).ToArray(),
            typeof(DeviceCapabilities).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray());
        Assert.Equal(
            new[] { nameof(NetworkCapabilities.HasEthernet), nameof(NetworkCapabilities.HasWiFi) }.OrderBy(n => n).ToArray(),
            typeof(NetworkCapabilities).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray());

        var advertised = new[]
        {
            typeof(DeviceCapabilities),
            typeof(NetworkCapabilities),
            typeof(AnalogCapabilities),
            typeof(StorageCapabilities)
        }
        .SelectMany(type => type.GetProperties().Select(p => p.Name))
        .ToArray();

        Assert.DoesNotContain(advertised, name => name.Contains("Bluetooth", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(advertised, name => name.Contains("Mcu", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(advertised, name => name.Contains("Can", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(advertised, name => name.Contains("Dac", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(advertised, name => name.Contains("Pwm", System.StringComparison.OrdinalIgnoreCase));

        Assert.True(capabilities.Network.HasWiFi);
        Assert.True(capabilities.Network.HasEthernet);
        Assert.False(capabilities.Analog.HasAdc);
        Assert.True(capabilities.Storage.HasSd);
    }
}