using Meadow;
using Meadow.Hardware;
using Meadow.Logging;
using System;
using System.Reflection;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoUnoQPlatformSelectionTests
{
    private class TestArduinoUnoQApp : App<ArduinoUnoQ>
    {
    }

    [Fact]
    public void EmbeddedLinux_Selects_App_Targeting_ArduinoUnoQ()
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

        var result = method!.Invoke(null, new object?[] { MeadowPlatform.EmbeddedLinux, typeof(TestArduinoUnoQApp) });
        Assert.NotNull(result);

        var tuple = (ValueTuple<Type, Type, Type?>)result!;
        Assert.Equal(typeof(TestArduinoUnoQApp), tuple.Item1);
        Assert.Equal(typeof(ArduinoUnoQ), tuple.Item2);
        Assert.Null(tuple.Item3);
    }
}
