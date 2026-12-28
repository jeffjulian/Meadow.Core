using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Meadow.Bridge;

/// <summary>
/// Represents a notification sent by the Arduino Router to this client.
/// </summary>
public sealed class BridgeNotification
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeNotification"/> class.
    /// </summary>
    /// <param name="method">The notification method name.</param>
    /// <param name="parameters">The notification parameters.</param>
    public BridgeNotification(string method, IReadOnlyList<object?> parameters)
    {
        Method = method;
        Parameters = parameters;
    }

    /// <summary>
    /// Gets the notification method name.
    /// </summary>
    public string Method { get; }

    /// <summary>
    /// Gets the notification parameters.
    /// </summary>
    public IReadOnlyList<object?> Parameters { get; }
}

/// <summary>
/// A MessagePack-RPC client for the Arduino Router Unix domain socket.
/// </summary>
/// <remarks>
/// <para>
/// The client speaks the Arduino Router MessagePack-RPC protocol directly over
/// <c>/var/run/arduino-router.sock</c>. It never opens <c>/dev/ttyHS1</c> and does not drive Linux GPIO
/// or internal Linux I2C/SPI buses.
/// </para>
/// <para>
/// Requests are encoded as MessagePack arrays <c>[0, msgid, method, [args...]]</c>, responses as
/// <c>[1, msgid, error, result]</c>, and notifications as <c>[2, method, [args...]]</c>.
/// Multiple RPC objects are concatenated on the stream without additional length framing.
/// </para>
/// <para>
/// <b>Concurrency and threading:</b> <see cref="CallAsync"/> is safe to call concurrently from multiple threads.
/// Outgoing writes are serialized and responses are correlated by request ID by a single background read loop;
/// the read loop and all internal awaits use <c>ConfigureAwait(false)</c>, so synchronous wrappers such as
/// <see cref="Call"/> are safe from any thread. Pending calls time out independently. A transport failure fails
/// all pending calls with <see cref="BridgeTransportException"/>. The next call lazily reconnects if the router
/// restarted.
/// </para>
/// <para>
/// <b>Sketch-side size limit:</b> Arduino_RouterBridge 0.4.4 / Arduino_RPClite &gt;= 0.4.0 configure the MCU request
/// buffer to <see cref="SketchRequestBufferBytes"/> (256) bytes via <c>$/setMaxMsgSize</c> during <c>Bridge.begin()</c>.
/// Larger payloads must be split into multiple smaller calls by the caller or by higher-level companion methods.
/// The generic client does not silently truncate or split payloads.
/// </para>
/// </remarks>
public sealed class ArduinoRouterClient : IAsyncDisposable
{
    /// <summary>
    /// The default Arduino Router Unix domain socket path.
    /// </summary>
    public const string DefaultSocketPath = "/var/run/arduino-router.sock";

    /// <summary>
    /// The default per-call timeout.
    /// </summary>
    public static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The request buffer size configured in the MCU sketch by Arduino_RouterBridge 0.4.4 / Arduino_RPClite &gt;= 0.4.0.
    /// Multi-byte RPC payloads larger than this limit must be chunked.
    /// </summary>
    public const int SketchRequestBufferBytes = 256;

    /// <summary>
    /// MessagePack-RPC message type for a request.
    /// </summary>
    public const byte RequestMessageType = 0;

    /// <summary>
    /// MessagePack-RPC message type for a response.
    /// </summary>
    public const byte ResponseMessageType = 1;

    /// <summary>
    /// MessagePack-RPC message type for a notification.
    /// </summary>
    public const byte NotificationMessageType = 2;

    private static readonly TimeSpan NotificationWorkerShutdownWait = TimeSpan.FromMilliseconds(250);

    private readonly Func<CancellationToken, ValueTask<IBridgeTransport>> _transportFactory;
    private readonly TimeSpan _defaultTimeout;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly CancellationToken _lifetimeToken;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<uint, PendingCall> _pending = new();
    private IBridgeTransport? _transport;
    private Task? _readLoop;
    private Channel<BridgeNotification>? _notificationChannel;
    private Task? _notificationWorker;
    private uint _nextMessageId;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoRouterClient"/> class targeting the supplied Unix socket path.
    /// </summary>
    /// <param name="socketPath">The Arduino Router Unix domain socket path. Defaults to <see cref="DefaultSocketPath"/>.</param>
    /// <param name="defaultTimeout">The default per-call timeout. Defaults to <see cref="DefaultCallTimeout"/>.</param>
    public ArduinoRouterClient(string socketPath = DefaultSocketPath, TimeSpan? defaultTimeout = null)
        : this(CreateSocketFactory(socketPath), defaultTimeout, socketPath)
    {
    }

    internal ArduinoRouterClient(
        Func<CancellationToken, ValueTask<IBridgeTransport>> transportFactory,
        TimeSpan? defaultTimeout = null,
        string? socketPath = null)
    {
        _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
        _defaultTimeout = ValidateTimeout(defaultTimeout ?? DefaultCallTimeout);
        SocketPath = socketPath;
        _lifetimeToken = _lifetimeCts.Token;
    }

    /// <summary>
    /// Gets the configured Unix socket path, when using the default Unix socket transport.
    /// </summary>
    public string? SocketPath { get; }

    /// <summary>
    /// Gets a value indicating whether the client currently has an active transport connection.
    /// </summary>
    public bool IsConnected
    {
        get
        {
            lock (_sync)
            {
                return !_disposed && _transport != null && _readLoop is { IsCompleted: false };
            }
        }
    }

    /// <summary>
    /// Gets the number of pending RPC calls. Intended for internal diagnostics and tests.
    /// </summary>
    internal int PendingCallCount => _pending.Count;

    /// <summary>
    /// Raised when the router sends a MessagePack-RPC notification.
    /// </summary>
    /// <remarks>
    /// Handlers are invoked sequentially in arrival order on a background worker, off the transport read loop.
    /// Each handler in the invocation list is isolated: an exception thrown by one handler is caught and does not
    /// tear down the connection or prevent other handlers from running. Handlers may synchronously call
    /// <see cref="Call"/> or <see cref="CallAsync"/>; the read loop remains active while handlers execute, so such
    /// reentrant calls can receive their responses. Long-running or blocking handlers delay subsequent notifications;
    /// disposal signals the worker to stop but does not wait indefinitely for a blocked handler.
    /// </remarks>
    public event EventHandler<BridgeNotification>? NotificationReceived;

    /// <summary>
    /// Calls an Arduino Router RPC method and waits for its response.
    /// </summary>
    /// <param name="method">The RPC method name.</param>
    /// <param name="parameters">The positional parameters to send.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The decoded RPC result value (may be <c>null</c> for MessagePack nil).</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="method"/> is null or whitespace.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or MCU sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeTimeoutException">Thrown when the call exceeds the timeout.</exception>
    /// <exception cref="BridgeTransportException">Thrown when the router socket is unavailable or the connection fails.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the router sends a malformed response.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<object?> CallAsync(
        string method,
        IReadOnlyList<object?>? parameters = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            throw new ArgumentException("RPC method name must not be null or whitespace.", nameof(method));
        }

        ThrowIfDisposed();

        var effectiveTimeout = timeout.HasValue ? ValidateTimeout(timeout.Value) : _defaultTimeout;
        var parameterArray = parameters == null ? Array.Empty<object?>() : CopyParameters(parameters);
        var messageId = Interlocked.Increment(ref _nextMessageId);
        if (messageId == 0)
        {
            messageId = Interlocked.Increment(ref _nextMessageId);
        }

        var request = BridgeMsgPack.Serialize(new object?[]
        {
            RequestMessageType,
            messageId,
            method,
            parameterArray
        });

        using var timeoutCts = new CancellationTokenSource();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token, _lifetimeToken);
        if (effectiveTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(effectiveTimeout);
        }

        try
        {
            await EnsureConnectedAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ThrowForCancellation(cancellationToken, timeoutCts, method, effectiveTimeout);
            throw;
        }

        var pending = new PendingCall(method, messageId);
        IBridgeTransport transport;
        lock (_sync)
        {
            ThrowIfDisposedLocked();
            transport = _transport ?? throw new BridgeTransportException(
                "The Arduino Router connection is not available. Ensure arduino-router is running.");
            _pending[messageId] = pending;
        }

        try
        {
            try
            {
                await _writeLock.WaitAsync(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ThrowForCancellation(cancellationToken, timeoutCts, method, effectiveTimeout);
                throw;
            }

            try
            {
                await transport.Stream.WriteAsync(request.AsMemory(), linkedCts.Token).ConfigureAwait(false);
                await transport.Stream.FlushAsync(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ThrowForCancellation(cancellationToken, timeoutCts, method, effectiveTimeout);
                throw;
            }
            catch (Exception ex)
            {
                if (_lifetimeToken.IsCancellationRequested)
                {
                    throw new ObjectDisposedException(nameof(ArduinoRouterClient));
                }

                var failure = new BridgeTransportException(
                    $"Failed to send RPC request '{method}' to the Arduino Router. The connection may have been closed.",
                    ex);
                DetachConnection(transport, failure);
                throw failure;
            }
            finally
            {
                _writeLock.Release();
            }

            try
            {
                var result = await pending.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                return result;
            }
            catch (OperationCanceledException)
            {
                ThrowForCancellation(cancellationToken, timeoutCts, method, effectiveTimeout);
                throw;
            }
        }
        finally
        {
            _pending.TryRemove(messageId, out _);
        }
    }

    /// <summary>
    /// Synchronous wrapper around <see cref="CallAsync"/>.
    /// </summary>
    /// <param name="method">The RPC method name.</param>
    /// <param name="parameters">The positional parameters to send.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The decoded RPC result value.</returns>
    public object? Call(
        string method,
        IReadOnlyList<object?>? parameters = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        return CallAsync(method, parameters, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Ensures a transport connection is established, lazily reconnecting after a router restart or disconnect.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the connection attempt.</returns>
    internal async Task EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken);
        try
        {
            await _connectLock.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (_lifetimeToken.IsCancellationRequested)
            {
                throw new ObjectDisposedException(nameof(ArduinoRouterClient));
            }
            throw;
        }

        try
        {
            ThrowIfDisposed();

            if (IsConnected)
            {
                return;
            }

            IBridgeTransport transport;
            try
            {
                transport = await _transportFactory(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
            {
                throw new ObjectDisposedException(nameof(ArduinoRouterClient));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (BridgeTransportException) when (_lifetimeToken.IsCancellationRequested)
            {
                throw new ObjectDisposedException(nameof(ArduinoRouterClient));
            }
            catch (BridgeTransportException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (_lifetimeToken.IsCancellationRequested)
                {
                    throw new ObjectDisposedException(nameof(ArduinoRouterClient));
                }

                var location = string.IsNullOrEmpty(SocketPath) ? "the Arduino Router" : $"the Arduino Router socket '{SocketPath}'";
                throw new BridgeTransportException(
                    $"Unable to connect to {location}. Ensure arduino-router is running and the current user can access the socket.",
                    ex);
            }

            var reader = new MsgPackStreamReader(transport.Stream);
            IBridgeTransport? transportToDispose = null;
            lock (_sync)
            {
                if (_disposed)
                {
                    transportToDispose = transport;
                }
                else
                {
                    _transport = transport;
                    _readLoop = Task.Run(() => ReadLoopAsync(transport, reader, _lifetimeToken));
                }
            }

            if (transportToDispose != null)
            {
                await SafeDisposeAsync(transportToDispose).ConfigureAwait(false);
                throw new ObjectDisposedException(nameof(ArduinoRouterClient));
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private async Task ReadLoopAsync(IBridgeTransport transport, MsgPackStreamReader reader, CancellationToken cancellationToken)
    {
        Exception failure;
        try
        {
            while (true)
            {
                var value = await reader.ReadValueAsync(cancellationToken).ConfigureAwait(false);
                HandleIncoming(value);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (BridgeProtocolException ex)
        {
            failure = ex;
        }
        catch (EndOfStreamException ex)
        {
            failure = new BridgeTransportException("The Arduino Router closed the connection.", ex);
        }
        catch (ObjectDisposedException ex)
        {
            failure = new BridgeTransportException("The Arduino Router connection was closed.", ex);
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            failure = new BridgeTransportException("The Arduino Router connection failed.", ex);
        }
        catch (Exception ex)
        {
            failure = new BridgeTransportException("The Arduino Router read loop failed.", ex);
        }

        DetachConnection(transport, failure);
    }

    private void HandleIncoming(object? value)
    {
        if (value is not object?[] message || message.Length < 1)
        {
            throw new BridgeProtocolException("The Arduino Router sent a MessagePack value that is not an RPC message array.");
        }

        var messageType = message[0].AsInt64();
        switch (messageType)
        {
            case ResponseMessageType:
                HandleResponse(message);
                break;
            case NotificationMessageType:
                HandleNotification(message);
                break;
            default:
                throw new BridgeProtocolException($"Unsupported MessagePack-RPC message type {messageType}.");
        }
    }

    private void HandleResponse(object?[] message)
    {
        if (message.Length < 2)
        {
            throw new BridgeProtocolException("The Arduino Router sent a response without a message ID.");
        }

        var rawMessageId = message[1];
        uint messageId;
        try
        {
            var parsedId = rawMessageId.AsInt64();
            if (parsedId < 0 || parsedId > uint.MaxValue)
            {
                throw new BridgeProtocolException($"The Arduino Router response has an invalid message ID {parsedId}.");
            }
            messageId = (uint)parsedId;
        }
        catch (BridgeProtocolException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BridgeProtocolException("The Arduino Router sent a response with a non-integer message ID.", ex);
        }

        if (!_pending.TryGetValue(messageId, out var pending))
        {
            // Responses for unknown IDs are ignored so a late response cannot break the connection.
            return;
        }

        if (message.Length != 4)
        {
            pending.TrySetException(new BridgeProtocolException(
                $"The Arduino Router sent a malformed response for message ID {messageId}: expected 4 array elements, received {message.Length}."));
            return;
        }

        var error = message[2];
        var result = message[3];

        if (error == null)
        {
            pending.TrySetResult(result);
            return;
        }

        if (error is object?[] errorArray && errorArray.Length >= 2)
        {
            int code;
            try
            {
                code = errorArray[0].AsInt32();
            }
            catch (Exception ex)
            {
                pending.TrySetException(new BridgeProtocolException(
                    $"The Arduino Router sent a response error for message ID {messageId} with a non-integer error code.",
                    ex));
                return;
            }

            var errorMessage = errorArray[1] as string ?? errorArray[1]?.ToString() ?? string.Empty;
            pending.TrySetException(new BridgeRpcException(code, errorMessage, pending.Method));
            return;
        }

        pending.TrySetException(new BridgeProtocolException(
            $"The Arduino Router sent a malformed error payload for message ID {messageId}."));
    }

    private void HandleNotification(object?[] message)
    {
        if (message.Length < 3 || message[1] is not string method || message[2] is not object?[] arguments)
        {
            throw new BridgeProtocolException("The Arduino Router sent a malformed notification.");
        }

        if (NotificationReceived == null)
        {
            return;
        }

        var notification = new BridgeNotification(method, arguments);
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            var channel = _notificationChannel;
            if (channel == null)
            {
                channel = Channel.CreateUnbounded<BridgeNotification>(new UnboundedChannelOptions
                {
                    SingleReader = true
                });
                _notificationChannel = channel;
            }

            if (_notificationWorker == null)
            {
                var reader = channel.Reader;
                _notificationWorker = Task.Run(() => NotificationLoopAsync(reader, _lifetimeToken));
            }

            channel.Writer.TryWrite(notification);
        }
    }

    private async Task NotificationLoopAsync(ChannelReader<BridgeNotification> reader, CancellationToken cancellationToken)
    {
        try
        {
            while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (reader.TryRead(out var notification))
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    DispatchNotification(notification);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ChannelClosedException)
        {
        }
    }

    private void DispatchNotification(BridgeNotification notification)
    {
        var handlers = NotificationReceived;
        if (handlers == null)
        {
            return;
        }

        foreach (var handlerDelegate in handlers.GetInvocationList())
        {
            var handler = (EventHandler<BridgeNotification>)handlerDelegate;
            try
            {
                handler(this, notification);
            }
            catch
            {
                // Isolate handler failures so one subscriber cannot tear down the connection or other subscribers.
            }
        }
    }

    private void DetachConnection(IBridgeTransport transport, Exception failure)
    {
        var failed = new List<PendingCall>();
        lock (_sync)
        {
            if (!ReferenceEquals(_transport, transport))
            {
                return;
            }

            _transport = null;
            _readLoop = null;
            foreach (var entry in _pending)
            {
                if (_pending.TryRemove(entry.Key, out var pending))
                {
                    failed.Add(pending);
                }
            }
        }

        _ = SafeDisposeAsync(transport);
        foreach (var pending in failed)
        {
            pending.TrySetException(failure);
        }
    }

    private static async Task SafeDisposeAsync(IBridgeTransport transport)
    {
        try
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Disposal failures are ignored while tearing down a failed connection.
        }
    }

    private void ThrowForCancellation(
        CancellationToken callerToken,
        CancellationTokenSource timeoutCts,
        string method,
        TimeSpan effectiveTimeout)
    {
        if (_lifetimeToken.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(ArduinoRouterClient));
        }

        if (timeoutCts.IsCancellationRequested && !callerToken.IsCancellationRequested)
        {
            throw new BridgeTimeoutException(
                $"Arduino Router RPC call '{method}' timed out after {effectiveTimeout.TotalMilliseconds:0} ms.");
        }

        throw new OperationCanceledException(callerToken);
    }

    private void ThrowIfDisposed()
    {
        lock (_sync)
        {
            ThrowIfDisposedLocked();
        }
    }

    private void ThrowIfDisposedLocked()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(ArduinoRouterClient));
        }
    }

    private static object?[] CopyParameters(IReadOnlyList<object?> parameters)
    {
        var copy = new object?[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            copy[i] = parameters[i];
        }
        return copy;
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout)
    {
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            return timeout;
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be greater than zero or Timeout.InfiniteTimeSpan.");
        }

        return timeout;
    }

    private static Func<CancellationToken, ValueTask<IBridgeTransport>> CreateSocketFactory(string socketPath)
    {
        if (string.IsNullOrWhiteSpace(socketPath))
        {
            throw new ArgumentException("Arduino Router socket path must not be null or whitespace.", nameof(socketPath));
        }

        return cancellationToken => UnixSocketBridgeTransport.ConnectAsync(socketPath, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        IBridgeTransport? transport;
        List<PendingCall> pendingCalls = new();
        Channel<BridgeNotification>? notificationChannel;
        Task? notificationWorker;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            transport = _transport;
            _transport = null;
            _readLoop = null;
            notificationChannel = _notificationChannel;
            notificationWorker = _notificationWorker;
            _notificationChannel = null;
            _notificationWorker = null;
            foreach (var entry in _pending)
            {
                if (_pending.TryRemove(entry.Key, out var pending))
                {
                    pendingCalls.Add(pending);
                }
            }
        }

        foreach (var pending in pendingCalls)
        {
            pending.TrySetException(new ObjectDisposedException(nameof(ArduinoRouterClient)));
        }

        notificationChannel?.Writer.TryComplete();

        // The lifetime token source is intentionally not disposed: in-flight operations may still be
        // observing registrations on the token while unwinding, and cancellation is idempotent.
        _lifetimeCts.Cancel();

        if (notificationWorker != null)
        {
            try
            {
                await notificationWorker.WaitAsync(NotificationWorkerShutdownWait).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // A blocked notification handler must not make disposal hang indefinitely.
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (transport != null)
        {
            await SafeDisposeAsync(transport).ConfigureAwait(false);
        }
    }

    private sealed class PendingCall
    {
        private readonly TaskCompletionSource<object?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public PendingCall(string method, uint messageId)
        {
            Method = method;
            MessageId = messageId;
        }

        public string Method { get; }

        public uint MessageId { get; }

        public Task<object?> Task => _completion.Task;

        public void TrySetResult(object? result) => _completion.TrySetResult(result);

        public void TrySetException(Exception exception) => _completion.TrySetException(exception);
    }
}
