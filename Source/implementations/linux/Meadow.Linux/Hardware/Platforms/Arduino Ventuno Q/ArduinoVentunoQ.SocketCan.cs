using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace Meadow;

/// <summary>
/// Represents a SocketCAN bus transport service for the Arduino VENTUNO Q Linux MPU.
/// </summary>
internal interface ISocketCanTransport
{
    /// <summary>
    /// Opens the verified SocketCAN interface for the requested zero-based CAN bus number.
    /// </summary>
    /// <param name="busNumber">The zero-based discovered CAN interface index.</param>
    /// <param name="bitrate">The requested CAN or CAN-FD bitrate.</param>
    /// <returns>An open SocketCAN socket wrapper.</returns>
    ISocketCanSocket OpenSocket(int busNumber, CanBitrate bitrate);
}

/// <summary>
/// Represents one open SocketCAN socket used by <see cref="ArduinoVentunoQ.SocketCanBus"/>.
/// </summary>
internal interface ISocketCanSocket : IDisposable
{
    /// <summary>Gets the discovered Linux network interface name (for example <c>can0</c>).</summary>
    string InterfaceName { get; }

    /// <summary>Gets a value indicating whether the interface currently supports CAN-FD frames.</summary>
    bool SupportsFd { get; }

    /// <summary>Gets a value indicating whether CAN-FD frames are enabled on this socket.</summary>
    bool IsFdEnabled { get; }

    /// <summary>Enables or disables CAN-FD frame reception/transmission on this socket.</summary>
    /// <param name="enabled"><c>true</c> to enable CAN-FD frames; <c>false</c> for classic CAN.</param>
    void SetFdEnabled(bool enabled);

    /// <summary>Writes one CAN or CAN-FD frame to the socket.</summary>
    /// <param name="frame">The frame to write.</param>
    void WriteFrame(SocketCanFrame frame);

    /// <summary>Attempts to read one CAN or CAN-FD frame from the socket.</summary>
    /// <param name="timeoutMilliseconds">The maximum time to wait, in milliseconds; <c>0</c> is non-blocking.</param>
    /// <param name="frame">Receives the frame when available.</param>
    /// <returns><c>true</c> when a frame was read; otherwise <c>false</c>.</returns>
    bool TryReadFrame(int timeoutMilliseconds, out SocketCanFrame frame);

    /// <summary>Discards all frames currently queued in the socket receive buffer.</summary>
    void ClearReceiveBuffers();
}

/// <summary>
/// Represents a platform-independent SocketCAN frame transferred through <see cref="ISocketCanSocket"/>.
/// </summary>
internal readonly struct SocketCanFrame
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SocketCanFrame"/> structure.
    /// </summary>
    /// <param name="id">The CAN identifier (11-bit or 29-bit depending on <paramref name="isExtended"/>).</param>
    /// <param name="payload">The frame payload or remote-transfer DLC placeholder.</param>
    /// <param name="isExtended">Whether the frame uses a 29-bit extended identifier.</param>
    /// <param name="isRemote">Whether the frame is a remote transfer request frame.</param>
    /// <param name="isError">Whether the frame is a SocketCAN error frame.</param>
    /// <param name="isFd">Whether the frame uses the CAN-FD frame format.</param>
    /// <param name="errorInfo">Optional error counters associated with a SocketCAN error frame.</param>
    public SocketCanFrame(
        int id,
        byte[]? payload = null,
        bool isExtended = false,
        bool isRemote = false,
        bool isError = false,
        bool isFd = false,
        CanErrorInfo? errorInfo = null)
    {
        Id = id;
        Payload = payload ?? Array.Empty<byte>();
        IsExtended = isExtended;
        IsRemote = isRemote;
        IsError = isError;
        IsFd = isFd;
        ErrorInfo = errorInfo;
    }

    /// <summary>Gets the CAN identifier.</summary>
    public int Id { get; }

    /// <summary>Gets the payload bytes or remote-transfer DLC bytes.</summary>
    public byte[] Payload { get; }

    /// <summary>Gets a value indicating whether the frame uses an extended 29-bit identifier.</summary>
    public bool IsExtended { get; }

    /// <summary>Gets a value indicating whether the frame is a remote transfer request frame.</summary>
    public bool IsRemote { get; }

    /// <summary>Gets a value indicating whether the frame is a SocketCAN error frame.</summary>
    public bool IsError { get; }

    /// <summary>Gets a value indicating whether the frame uses the CAN-FD frame format.</summary>
    public bool IsFd { get; }

    /// <summary>Gets the optional error counters for a SocketCAN error frame.</summary>
    public CanErrorInfo? ErrorInfo { get; }
}

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Linux SocketCAN implementation of <see cref="ICanBus"/> for the Arduino VENTUNO Q.
    /// </summary>
    /// <remarks>
    /// The bus is created over a verified SocketCAN interface discovered by the Linux transport; it never
    /// falls back to MCU GPIO bit-banging. Standard (11-bit) and extended (29-bit) data/remote frames are
    /// supported. Classic CAN payloads are limited to 8 bytes; when the bus bitrate is
    /// <see cref="CanBitrate.Can_FD"/> payloads up to 64 bytes are sent using CAN-FD frames. Acceptance filters
    /// are evaluated in software against every received frame; an empty filter collection accepts all frames.
    /// SocketCAN error frames raise <see cref="BusError"/>. Frames are queued for <see cref="ReadFrame"/> and
    /// also delivered through <see cref="FrameReceived"/>. Disposing the bus stops the receive thread, disposes
    /// the underlying socket, and makes subsequent operations throw <see cref="ObjectDisposedException"/>.
    /// </remarks>
    public class SocketCanBus : ICanBus, IDisposable
    {
        private const int MaxReceiveQueue = 1024;
        private const int MaxAcceptanceFilterCount = 32;

        private readonly ISocketCanSocket _socket;
        private readonly object _sync = new();
        private readonly object _receiveLock = new();
        private readonly object _sendLock = new();
        private readonly object _queueLock = new();
        private readonly object _filterLock = new();
        private readonly Queue<ICanFrame> _receivedFrames = new();
        private readonly List<CanAcceptanceFilter> _filterSnapshot = new();
        private readonly CanAcceptanceFilterCollection _acceptanceFilters;
        private readonly Thread _receiveThread;
        private int _disposed;
        private volatile bool _stopRequested;
        private CanBitrate _bitrate;

        internal SocketCanBus(ISocketCanSocket socket, int busNumber, CanBitrate bitrate)
        {
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            if (busNumber < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(busNumber), busNumber, "CAN bus number must not be negative.");
            }

            if (!Enum.IsDefined(typeof(CanBitrate), bitrate))
            {
                throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown CAN bitrate.");
            }

            if (bitrate == CanBitrate.Can_FD)
            {
                if (!socket.SupportsFd)
                {
                    throw new PlatformNotSupportedException(
                        $"CAN-FD is not enabled or supported on SocketCAN interface '{socket.InterfaceName}' (bus {busNumber}). " +
                        "Configure CAN-FD on the interface before selecting CanBitrate.Can_FD.");
                }

                socket.SetFdEnabled(true);
            }

            BusNumber = busNumber;
            _bitrate = bitrate;
            _acceptanceFilters = new CanAcceptanceFilterCollection(MaxAcceptanceFilterCount);
            _acceptanceFilters.CollectionChanged += OnAcceptanceFiltersChanged;
            _receiveThread = new Thread(ReceiveLoop)
            {
                IsBackground = true,
                Name = $"VENTUNO Q SocketCAN {busNumber} ({socket.InterfaceName})"
            };
            _receiveThread.Start();
        }

        /// <summary>Gets the requested zero-based CAN bus number.</summary>
        public int BusNumber { get; }

        /// <summary>Gets the discovered Linux SocketCAN interface name backing this bus.</summary>
        public string InterfaceName => _socket.InterfaceName;

        /// <summary>Gets a value indicating whether this bus has been disposed.</summary>
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        /// <inheritdoc/>
        public event EventHandler<ICanFrame>? FrameReceived;

        /// <inheritdoc/>
        public event EventHandler<CanErrorInfo>? BusError;

        /// <inheritdoc/>
        public CanBitrate BitRate
        {
            get
            {
                lock (_sync)
                {
                    ThrowIfDisposed();
                    return _bitrate;
                }
            }
            set
            {
                if (!Enum.IsDefined(typeof(CanBitrate), value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown CAN bitrate.");
                }

                lock (_sync)
                {
                    ThrowIfDisposed();
                    if (value == _bitrate)
                    {
                        return;
                    }

                    if (value == CanBitrate.Can_FD && !_socket.SupportsFd)
                    {
                        throw new PlatformNotSupportedException(
                            $"CAN-FD is not enabled or supported on SocketCAN interface '{_socket.InterfaceName}' (bus {BusNumber}). " +
                            "Configure CAN-FD on the interface before selecting CanBitrate.Can_FD.");
                    }

                    _socket.SetFdEnabled(value == CanBitrate.Can_FD);
                    _bitrate = value;
                }
            }
        }

        /// <inheritdoc/>
        public CanAcceptanceFilterCollection AcceptanceFilters => _acceptanceFilters;

        /// <inheritdoc/>
        public void WriteFrame(ICanFrame frame)
        {
            if (frame == null)
            {
                throw new ArgumentNullException(nameof(frame));
            }

            ThrowIfDisposed();
            var socketFrame = ToSocketCanFrame(frame);
            lock (_sendLock)
            {
                ThrowIfDisposed();
                _socket.WriteFrame(socketFrame);
            }
        }

        /// <inheritdoc/>
        public bool IsFrameAvailable()
        {
            ThrowIfDisposed();
            PumpAvailable();
            lock (_queueLock)
            {
                return _receivedFrames.Count > 0;
            }
        }

        /// <inheritdoc/>
        public ICanFrame? ReadFrame()
        {
            ThrowIfDisposed();
            PumpAvailable();
            lock (_queueLock)
            {
                return _receivedFrames.Count > 0 ? _receivedFrames.Dequeue() : null;
            }
        }

        /// <inheritdoc/>
        public void ClearReceiveBuffers()
        {
            ThrowIfDisposed();
            try
            {
                lock (_receiveLock)
                {
                    ThrowIfDisposed();
                    _socket.ClearReceiveBuffers();
                }
            }
            finally
            {
                lock (_queueLock)
                {
                    _receivedFrames.Clear();
                }
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _stopRequested = true;
            if (_receiveThread != null && _receiveThread != Thread.CurrentThread)
            {
                try
                {
                    _receiveThread.Join(TimeSpan.FromSeconds(2));
                }
                catch (ThreadStateException)
                {
                }
            }

            lock (_receiveLock)
            {
                try
                {
                    _socket.Dispose();
                }
                catch (Exception)
                {
                    // Disposal must remain idempotent and must not throw after the bus is marked disposed.
                }
            }

            lock (_queueLock)
            {
                _receivedFrames.Clear();
            }
        }

        private void OnAcceptanceFiltersChanged(
            object? sender,
            (CollectionChangeAction Action, CanAcceptanceFilter Filter) change)
        {
            _ = sender;
            lock (_filterLock)
            {
                if (change.Action == CollectionChangeAction.Add)
                {
                    _filterSnapshot.Add(change.Filter);
                }
                else if (change.Action == CollectionChangeAction.Remove)
                {
                    _filterSnapshot.Remove(change.Filter);
                }
            }
        }

        private void ReceiveLoop()
        {
            while (!_stopRequested)
            {
                try
                {
                    SocketCanFrame frame;
                    bool received;
                    lock (_receiveLock)
                    {
                        if (_stopRequested || Volatile.Read(ref _disposed) != 0)
                        {
                            break;
                        }

                        received = _socket.TryReadFrame(50, out frame);
                    }

                    if (received)
                    {
                        ProcessSocketCanFrame(frame);
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception)
                {
                    if (_stopRequested || Volatile.Read(ref _disposed) != 0)
                    {
                        break;
                    }

                    RaiseBusError(new CanErrorInfo());
                    try
                    {
                        Thread.Sleep(50);
                    }
                    catch (ThreadInterruptedException)
                    {
                        break;
                    }
                }
            }
        }

        private void PumpAvailable()
        {
            for (var i = 0; i < 64; i++)
            {
                SocketCanFrame frame;
                bool received;
                lock (_receiveLock)
                {
                    ThrowIfDisposed();
                    received = _socket.TryReadFrame(0, out frame);
                }

                if (!received)
                {
                    return;
                }

                ProcessSocketCanFrame(frame);
            }
        }

        private void ProcessSocketCanFrame(SocketCanFrame frame)
        {
            if (frame.IsError)
            {
                RaiseBusError(frame.ErrorInfo ?? new CanErrorInfo());
                return;
            }

            if (!MatchesAcceptanceFilters(frame))
            {
                return;
            }

            var meadowFrame = ToMeadowFrame(frame);
            lock (_queueLock)
            {
                if (_receivedFrames.Count >= MaxReceiveQueue)
                {
                    _receivedFrames.Dequeue();
                }

                _receivedFrames.Enqueue(meadowFrame);
            }

            RaiseFrameReceived(meadowFrame);
        }

        private bool MatchesAcceptanceFilters(SocketCanFrame frame)
        {
            lock (_filterLock)
            {
                if (_filterSnapshot.Count == 0)
                {
                    return true;
                }

                foreach (var filter in _filterSnapshot)
                {
                    if (MatchesFilter(filter, frame))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private static bool MatchesFilter(CanAcceptanceFilter filter, SocketCanFrame frame)
        {
            switch (filter)
            {
                case CanStandardExactAcceptanceFilter exact:
                    return !frame.IsExtended && frame.Id == exact.AcceptID;
                case CanStandardRangeAcceptanceFilter range:
                    return !frame.IsExtended && frame.Id >= range.FirstAcceptID && frame.Id <= range.LastAcceptID;
                case CanExtendedExactAcceptanceFilter extendedExact:
                    return frame.IsExtended && frame.Id == extendedExact.AcceptID;
                case CanExtendedRangeAcceptanceFilter extendedRange:
                    return frame.IsExtended && frame.Id >= extendedRange.FirstAcceptID && frame.Id <= extendedRange.LastAcceptID;
                default:
                    return false;
            }
        }

        private void RaiseFrameReceived(ICanFrame frame)
        {
            var handler = FrameReceived;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(this, frame);
            }
            catch (Exception)
            {
                // Consumer event handler failures must not stop the receive loop.
            }
        }

        private void RaiseBusError(CanErrorInfo info)
        {
            var handler = BusError;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(this, info);
            }
            catch (Exception)
            {
                // Consumer event handler failures must not stop the receive loop.
            }
        }

        private SocketCanFrame ToSocketCanFrame(ICanFrame frame)
        {
            switch (frame)
            {
                case StandardDataFrame standard:
                    return CreateDataFrame(standard, isExtended: false);
                case ExtendedDataFrame extended:
                    return CreateDataFrame(extended, isExtended: true);
                case StandardRtrFrame standardRtr:
                    return CreateRtrFrame(standardRtr, isExtended: false);
                case ExtendedRtrFrame extendedRtr:
                    return CreateRtrFrame(extendedRtr, isExtended: true);
                case RemoteTransferRequestFrame rtr:
                    return CreateRtrFrame(rtr, isExtended: rtr.ID > 0x7FF);
                case Frame unsupported:
                    throw new NotSupportedException(
                        $"Writing CAN frame type '{unsupported.GetType().Name}' is not supported on the Arduino VENTUNO Q SocketCAN bus. " +
                        "Only standard/extended data frames and remote transfer request frames are supported.");
                default:
                    throw new ArgumentException(
                        $"Frame type '{frame.GetType().Name}' is not a Meadow CAN frame and cannot be written.",
                        nameof(frame));
            }
        }

        private SocketCanFrame CreateDataFrame(DataFrame frame, bool isExtended)
        {
            ValidateIdentifier(frame.ID, isExtended);
            var payload = frame.Payload ?? Array.Empty<byte>();
            if (payload.Length > 64)
            {
                throw new ArgumentException(
                    $"CAN payload length must be 0..64 bytes; received {payload.Length} bytes.",
                    nameof(frame));
            }

            if (payload.Length > 8)
            {
                if (_bitrate != CanBitrate.Can_FD)
                {
                    throw new ArgumentException(
                        $"Classic CAN payload length must be 0..8 bytes; received {payload.Length} bytes. " +
                        "CAN-FD payloads require creating the bus with CanBitrate.Can_FD on a CAN-FD capable interface.",
                        nameof(frame));
                }

                if (!_socket.IsFdEnabled)
                {
                    throw new PlatformNotSupportedException(
                        $"CAN-FD is not enabled on SocketCAN interface '{_socket.InterfaceName}'; payloads larger than 8 bytes are unavailable.");
                }
            }

            return new SocketCanFrame(
                frame.ID,
                payload,
                isExtended: isExtended,
                isRemote: false,
                isError: false,
                isFd: payload.Length > 8);
        }

        private static SocketCanFrame CreateRtrFrame(DataFrame frame, bool isExtended)
        {
            ValidateIdentifier(frame.ID, isExtended);
            var payload = frame.Payload ?? Array.Empty<byte>();
            if (payload.Length > 8)
            {
                throw new ArgumentException(
                    $"Remote transfer request frames support a DLC/payload length of 0..8 bytes; received {payload.Length} bytes. " +
                    "CAN-FD remote transfer request frames are not supported.",
                    nameof(frame));
            }

            return new SocketCanFrame(
                frame.ID,
                payload,
                isExtended: isExtended,
                isRemote: true,
                isError: false,
                isFd: false);
        }

        private static void ValidateIdentifier(int id, bool isExtended)
        {
            var maxId = isExtended ? 0x1FFFFFFF : 0x7FF;
            if (id < 0 || id > maxId)
            {
                var kind = isExtended ? "extended (29-bit)" : "standard (11-bit)";
                throw new ArgumentOutOfRangeException(
                    nameof(id),
                    id,
                    $"{kind} CAN identifier must be in the range 0..0x{maxId:X}.");
            }
        }

        private static ICanFrame ToMeadowFrame(SocketCanFrame frame)
        {
            var payload = frame.Payload.Length == 0 ? Array.Empty<byte>() : (byte[])frame.Payload.Clone();
            if (frame.IsRemote)
            {
                if (frame.IsExtended)
                {
                    return new ExtendedRtrFrame { ID = frame.Id, Payload = payload };
                }

                return new StandardRtrFrame { ID = frame.Id, Payload = payload };
            }

            if (frame.IsExtended)
            {
                return new ExtendedDataFrame { ID = frame.Id, Payload = payload };
            }

            return new StandardDataFrame { ID = frame.Id, Payload = payload };
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                throw new ObjectDisposedException(nameof(SocketCanBus));
            }
        }
    }

    /// <summary>
    /// Creates a SocketCAN bus for the requested zero-based discovered CAN interface index.
    /// </summary>
    /// <inheritdoc/>
    public ICanBus CreateCanBus(CanBitrate bitrate, int busNumber)
    {
        if (busNumber < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(busNumber), busNumber, "CAN bus number must not be negative.");
        }

        if (!Enum.IsDefined(typeof(CanBitrate), bitrate))
        {
            throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Unknown CAN bitrate.");
        }

        ISocketCanTransport? transport;
        try
        {
            transport = _socketCanTransportFactory();
        }
        catch (Exception ex) when (ex is not PlatformNotSupportedException and not UnauthorizedAccessException)
        {
            throw new PlatformNotSupportedException(
                $"Unable to initialize the SocketCAN transport for the Arduino VENTUNO Q (bus {busNumber}). " +
                "The VENTUNO Q never falls back to MCU GPIO bit-banging for CAN. " +
                $"Detail: {ex.Message}",
                ex);
        }

        if (transport == null)
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN transport is not available for the Arduino VENTUNO Q (bus {busNumber}). " +
                "The VENTUNO Q never falls back to MCU GPIO bit-banging for CAN.");
        }

        var socket = transport.OpenSocket(busNumber, bitrate);
        if (socket == null)
        {
            throw new PlatformNotSupportedException(
                $"SocketCAN transport did not return an open socket for CAN bus {busNumber}. " +
                "Ensure a SocketCAN interface is present and the VENTUNO Q never falls back to MCU GPIO bit-banging.");
        }

        try
        {
            return new SocketCanBus(socket, busNumber, bitrate);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
