using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow.Bridge;

/// <summary>
/// Abstracts the bidirectional byte stream used by <see cref="ArduinoRouterClient"/>.
/// Implementations are created by the client's transport factory; tests supply in-memory mock transports.
/// </summary>
public interface IBridgeTransport : IAsyncDisposable
{
    /// <summary>
    /// Gets the bidirectional stream used for MessagePack-RPC traffic.
    /// The stream is owned by the transport and disposed when the transport is disposed.
    /// </summary>
    Stream Stream { get; }
}

/// <summary>
/// Connects to the Arduino Router Unix domain socket (by default <c>/var/run/arduino-router.sock</c>).
/// This transport never opens <c>/dev/ttyHS1</c>; all MCU communication goes through the router socket.
/// </summary>
internal sealed class UnixSocketBridgeTransport : IBridgeTransport
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;

    private UnixSocketBridgeTransport(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: false);
    }

    /// <inheritdoc/>
    public Stream Stream => _stream;

    /// <summary>
    /// Connects to the Arduino Router Unix domain socket.
    /// </summary>
    /// <param name="socketPath">The Unix domain socket path.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A connected transport.</returns>
    /// <exception cref="BridgeTransportException">Thrown when the socket is missing, refused, or unreachable.</exception>
    public static async ValueTask<IBridgeTransport> ConnectAsync(string socketPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(socketPath))
        {
            throw new BridgeTransportException("Arduino Router socket path must not be empty.");
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken).ConfigureAwait(false);
            return new UnixSocketBridgeTransport(socket);
        }
        catch (OperationCanceledException)
        {
            socket.Dispose();
            throw;
        }
        catch (SocketException ex)
        {
            socket.Dispose();
            throw new BridgeTransportException(
                $"Unable to connect to the Arduino Router socket at '{socketPath}'. " +
                "Ensure arduino-router is running and the current user has permission to access the socket. " +
                "Do not open /dev/ttyHS1 directly; MCU access must go through the router socket. " +
                $"Socket error: {ex.SocketErrorCode}.",
                ex);
        }
        catch (Exception ex)
        {
            socket.Dispose();
            throw new BridgeTransportException(
                $"Unable to connect to the Arduino Router socket at '{socketPath}': {ex.Message}",
                ex);
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        _stream.Dispose();
        _socket.Dispose();
        return default;
    }
}
