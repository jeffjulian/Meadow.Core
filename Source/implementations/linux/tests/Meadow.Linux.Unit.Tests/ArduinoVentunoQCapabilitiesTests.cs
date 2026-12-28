using Meadow;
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
}