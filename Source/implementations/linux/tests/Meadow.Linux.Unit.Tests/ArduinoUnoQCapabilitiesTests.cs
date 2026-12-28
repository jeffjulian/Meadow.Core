using Meadow;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoUnoQCapabilitiesTests
{
    [Fact]
    public void Linux_Mpu_Capabilities_Match_Verified_Hardware()
    {
        var capabilities = ArduinoUnoQ.CreateCapabilities();

        Assert.True(capabilities.Network.HasWiFi);
        Assert.False(capabilities.Network.HasEthernet);
        Assert.False(capabilities.Analog.HasAdc);
        Assert.Null(capabilities.Analog.AdcResolution);
        Assert.True(capabilities.Storage.HasSd);
    }
}
