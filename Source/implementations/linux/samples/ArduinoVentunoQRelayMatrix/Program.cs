using Meadow;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;

namespace ArduinoVentunoQRelayMatrix;

public class Program
{
    private static readonly HashSet<string> LocalCoreAssemblyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Meadow.Contracts",
        "Meadow.Foundation",
        "Meadow.Logging",
        "Meadow.Units"
    };

    public static async Task Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += ResolveLocalCoreAssembly;
        await MeadowOS.Start(args);
    }

    private static Assembly? ResolveLocalCoreAssembly(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        if (assemblyName.Name is null || !LocalCoreAssemblyNames.Contains(assemblyName.Name))
        {
            return null;
        }

        // The Grove relay driver package references version 2.5.0.0 of these assemblies, while
        // this repository builds them from source as version 1.0.0.0. The publish output contains
        // the local project builds (the package runtime assets are excluded in the csproj), so
        // bind the driver's compile-time references to the local assemblies in the app folder.
        var localPath = Path.Combine(AppContext.BaseDirectory, $"{assemblyName.Name}.dll");
        if (!File.Exists(localPath))
        {
            return null;
        }

        foreach (var loaded in context.Assemblies)
        {
            if (string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
            {
                return loaded;
            }
        }

        return context.LoadFromAssemblyPath(localPath);
    }
}
