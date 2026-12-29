using Meadow.Hardware;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Meadow.Networking;

internal static class LinuxNetworkAdapterManager
{
    public static INetworkAdapterCollection GetNetworkAdapters()
    {
        // First, check for NetworkManager (nmcli)
        var nmcliResult = Linux.ExecuteBashCommandLine("nmcli --help");
        if (!string.IsNullOrWhiteSpace(nmcliResult.StdOut))
        {
            return new NmCliNetworkAdapterCollection();
        }

        // Fallback to ip command from iproute2
        // dev note: oddly `ip --help` sends back the result in stderr
        var ipResult = Linux.ExecuteBashCommandLine("ip address");
        if (!string.IsNullOrWhiteSpace(ipResult.StdOut))
        {
            return new IpNetworkAdapterCollection();
        }

        // Minimal runtime containers may not include nmcli or iproute2. Keep the
        // platform usable and expose an empty adapter list instead of failing startup.
        Resolver.Log.Warn("No supported network manager found (nmcli or ip); network adapter discovery is unavailable.");
        return new EmptyNetworkAdapterCollection();
    }
}

internal sealed class EmptyNetworkAdapterCollection : INetworkAdapterCollection
{
#pragma warning disable CS0067 // The event is never used
    public event NetworkConnectionHandler? NetworkConnected;
    public event NetworkDisconnectionHandler? NetworkDisconnected;
#pragma warning restore CS0067

    public INetworkAdapter this[int index] =>
        throw new ArgumentOutOfRangeException(nameof(index), "The network adapter collection is empty.");

    public IEnumerator<INetworkAdapter> GetEnumerator()
    {
        return Enumerable.Empty<INetworkAdapter>().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public Task Refresh()
    {
        return Task.CompletedTask;
    }
}
