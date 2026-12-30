using Meadow;
using Meadow.Hardware;
using Meadow.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace M4L.Unit.Tests;

internal sealed class FakeGpiod : Gpiod
{
    private readonly IChipCollection _chips = new FakeChipCollection();

    public FakeGpiod()
        : base(logger: null)
    {
    }

    public Func<GpiodPin, ILineInfo?>? OnGetLine { get; set; }

    public int GetLineCallCount { get; private set; }

    public GpiodPin? LastRequestedPin { get; private set; }

    public override IChipCollection Chips => _chips;

    public override ILineInfo GetLine(GpiodPin pin)
    {
        GetLineCallCount++;
        LastRequestedPin = pin;
        var line = OnGetLine?.Invoke(pin);
        return line!;
    }

    public override ILineInfo GetLine(LinuxFlexiPin pin)
    {
        throw new NotSupportedException("The user button test seam does not support LinuxFlexiPin.");
    }
}

internal sealed class FakeChipCollection : IChipCollection
{
    private readonly List<ChipInfo> _chips = new();

    public int Count => _chips.Count;

    public ChipInfo this[int index] => _chips[index];

    public ChipInfo? this[string name] => _chips.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool Contains(string name) => this[name] != null;

    public void Add(ChipInfo chip)
    {
        if (chip == null)
        {
            throw new ArgumentNullException(nameof(chip));
        }

        _chips.Add(chip);
    }

    public IEnumerator<ChipInfo> GetEnumerator() => _chips.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class FakeLineInfo : ILineInfo
{
    private readonly object _sync = new();
    private readonly List<GpiodLineBias> _inputBiases = new();
    private bool _value;
    private bool _released;
    private int _getValueCount;
    private int _releaseCount;

    public string Name { get; set; } = string.Empty;

    public string Consumer { get; set; } = string.Empty;

    public int Offset { get; set; }

    public bool IsInvalid { get; set; }

    public Exception? RequestInputException { get; set; }

    public List<GpiodLineBias> InputBiases
    {
        get
        {
            lock (_sync)
            {
                return _inputBiases.ToList();
            }
        }
    }

    public int GetValueCallCount => Volatile.Read(ref _getValueCount);

    public int ReleaseCallCount => Volatile.Read(ref _releaseCount);

    public bool IsReleased => Volatile.Read(ref _released);

    public bool Value
    {
        get
        {
            lock (_sync)
            {
                return _value;
            }
        }
        set
        {
            lock (_sync)
            {
                _value = value;
            }
        }
    }

    public event LineEdgeEventHandler? InterruptOccurred
    {
        add { }
        remove { }
    }

    public bool RequestOutput(GpiodLineBias bias, bool initialState)
    {
        throw new NotSupportedException("The fake user button line is input-only.");
    }

    public void RequestInput(GpiodLineBias bias)
    {
        lock (_sync)
        {
            if (RequestInputException != null)
            {
                throw RequestInputException;
            }

            _inputBiases.Add(bias);
        }
    }

    public void RequestInterrupts(InterruptMode mode, GpiodLineBias bias)
    {
        throw new NotSupportedException("The fake user button line does not support interrupts.");
    }

    public void Release()
    {
        Interlocked.Increment(ref _releaseCount);
        Volatile.Write(ref _released, true);
    }

    public void SetValue(bool state)
    {
        throw new NotSupportedException("The fake user button line is input-only.");
    }

    public bool GetValue()
    {
        Interlocked.Increment(ref _getValueCount);
        lock (_sync)
        {
            return _value;
        }
    }
}

internal sealed class FakeSocketCanSocket : ISocketCanSocket
{
    private readonly object _gate = new();
    private readonly Queue<SocketCanFrame> _receiveQueue = new();
    private readonly List<SocketCanFrame> _writtenFrames = new();
    private readonly List<bool> _fdChanges = new();
    private bool _isFdEnabled;
    private bool _disposed;
    private int _disposeCount;
    private int _clearCount;
    private int _tryReadCount;
    private Exception? _backgroundReadException;

    public FakeSocketCanSocket(
        string interfaceName = "can0",
        bool supportsFd = false,
        bool isFdEnabled = false)
    {
        InterfaceName = interfaceName;
        SupportsFd = supportsFd;
        _isFdEnabled = isFdEnabled;
    }

    public string InterfaceName { get; }

    public bool SupportsFd { get; }

    public bool BackgroundReceiveEnabled { get; set; }

    public bool SuppressFdEnable { get; set; }

    public Exception? WriteException { get; set; }

    public Exception? DisposeException { get; set; }

    public Exception? BackgroundReadException
    {
        get
        {
            lock (_gate)
            {
                return _backgroundReadException;
            }
        }
        set
        {
            lock (_gate)
            {
                _backgroundReadException = value;
                Monitor.PulseAll(_gate);
            }
        }
    }

    public int DisposeCallCount => Volatile.Read(ref _disposeCount);

    public int ClearCallCount => Volatile.Read(ref _clearCount);

    public int TryReadFrameCallCount => Volatile.Read(ref _tryReadCount);

    public bool IsFdEnabled
    {
        get
        {
            lock (_gate)
            {
                return _isFdEnabled;
            }
        }
    }

    public IReadOnlyList<bool> FdChanges
    {
        get
        {
            lock (_gate)
            {
                return _fdChanges.ToList();
            }
        }
    }

    public IReadOnlyList<SocketCanFrame> WrittenFrames
    {
        get
        {
            lock (_gate)
            {
                return _writtenFrames.ToList();
            }
        }
    }

    public int QueuedCount
    {
        get
        {
            lock (_gate)
            {
                return _receiveQueue.Count;
            }
        }
    }

    public void SetFdEnabled(bool enabled)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (enabled && !SupportsFd)
            {
                throw new PlatformNotSupportedException($"CAN-FD is not supported on '{InterfaceName}'.");
            }

            _fdChanges.Add(enabled);
            _isFdEnabled = enabled && !SuppressFdEnable;
        }
    }

    public void WriteFrame(SocketCanFrame frame)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (WriteException != null)
            {
                throw WriteException;
            }

            _writtenFrames.Add(frame);
        }
    }

    public bool TryReadFrame(int timeoutMilliseconds, out SocketCanFrame frame)
    {
        frame = default;
        Interlocked.Increment(ref _tryReadCount);
        lock (_gate)
        {
            ThrowIfDisposed();

            if (timeoutMilliseconds > 0 && _backgroundReadException != null)
            {
                var exception = _backgroundReadException;
                _backgroundReadException = null;
                throw exception;
            }

            if (timeoutMilliseconds > 0 && !BackgroundReceiveEnabled)
            {
                var deadline = Environment.TickCount64 + timeoutMilliseconds;
                while (true)
                {
                    var remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0)
                    {
                        return false;
                    }

                    Monitor.Wait(_gate, (int)Math.Min(remaining, int.MaxValue));
                }
            }

            if (_receiveQueue.Count == 0)
            {
                if (timeoutMilliseconds <= 0)
                {
                    return false;
                }

                var deadline = Environment.TickCount64 + timeoutMilliseconds;
                while (_receiveQueue.Count == 0)
                {
                    var remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0)
                    {
                        return false;
                    }

                    Monitor.Wait(_gate, (int)Math.Min(remaining, int.MaxValue));
                }
            }

            frame = _receiveQueue.Dequeue();
            return true;
        }
    }

    public void ClearReceiveBuffers()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _receiveQueue.Clear();
            Interlocked.Increment(ref _clearCount);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Interlocked.Increment(ref _disposeCount);
            Monitor.PulseAll(_gate);
        }

        if (DisposeException != null)
        {
            throw DisposeException;
        }
    }

    public void Enqueue(params SocketCanFrame[] frames)
    {
        lock (_gate)
        {
            foreach (var frame in frames)
            {
                _receiveQueue.Enqueue(frame);
            }

            Monitor.PulseAll(_gate);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FakeSocketCanSocket));
        }
    }
}

internal sealed class FakeSocketCanTransport : ISocketCanTransport
{
    private readonly List<(int BusNumber, CanBitrate Bitrate)> _requests = new();
    private readonly object _sync = new();

    public Func<int, CanBitrate, ISocketCanSocket?>? OnOpen { get; set; }

    public IReadOnlyList<(int BusNumber, CanBitrate Bitrate)> OpenRequests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToList();
            }
        }
    }

    public ISocketCanSocket OpenSocket(int busNumber, CanBitrate bitrate)
    {
        lock (_sync)
        {
            _requests.Add((busNumber, bitrate));
        }

        var socket = OnOpen?.Invoke(busNumber, bitrate);
        return socket!;
    }
}
