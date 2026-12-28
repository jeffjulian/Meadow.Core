using Meadow;
using Meadow.Hardware;
using Meadow.Logging;
using System;
using System.Reflection;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQPlatformSelectionTests
{
    private class TestArduinoVentunoQApp : App<ArduinoVentunoQ>
    {
    }

    [Fact]
    public void EmbeddedLinux_Selects_App_Targeting_ArduinoVentunoQ()
    {
        lock (typeof(Resolver))
        {
            if (Resolver.Log == null)
            {
                Resolver.Services.GetOrCreate<Logger>();
            }
        }

        var method = typeof(MeadowOS).GetMethod(
            "GetConstructionTypesForPlatform",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var result = method!.Invoke(null, new object?[] { MeadowPlatform.EmbeddedLinux, typeof(TestArduinoVentunoQApp) });
        Assert.NotNull(result);

        var tuple = (ValueTuple<Type, Type, Type?>)result!;
        Assert.Equal(typeof(TestArduinoVentunoQApp), tuple.Item1);
        Assert.Equal(typeof(ArduinoVentunoQ), tuple.Item2);
        Assert.Null(tuple.Item3);
    }
}
