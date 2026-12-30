using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow;

public partial class ArduinoVentunoQ
{
    /// <summary>
    /// Represents a Bridge-backed <see cref="ISerialPort"/> for the STM32H5F5 MCU <c>Serial1</c> UART on D0/D1.
    /// </summary>
    /// <remarks>
    /// This port never opens a Linux serial device node (<c>/dev/tty*</c>) and is not backed by
    /// <see cref="LinuxSerialPort"/> or any local serial hardware. <see cref="Open"/> sends a synchronous
    /// <c>meadow/ventunoq/v1/uart/configure</c> RPC, writes are chunked into 64-byte
    /// <c>uart/write</c> RPCs, and reads use the non-blocking <c>uart/read</c> and <c>uart/available</c> RPCs.
    /// <see cref="DataReceived"/> uses an optional polling task (only started while the port is open and a
    /// subscriber is attached) because the Bridge protocol has no asynchronous MCU-to-MPU push stream.
    /// The MCU <c>Serial1</c> is shared with D0/D1 GPIO; the platform rejects simultaneous use of D0/D1
    /// digital ports and an open MCU UART session. Bridge RPC failures propagate as
    /// <see cref="BridgeException"/> subtypes with no local serial fallback.
    /// </remarks>
    public class BridgeUartSerialPort : ISerialPort
    {
        private readonly ArduinoVentunoQCompanion _companion;
        private readonly SerialPortName _portName;
        private readonly Action? _onOpening;
        private readonly Action? _onClosed;
        private readonly object _sync = new();
        private readonly object _ioGate = new();
        private readonly Queue<byte> _receiveBuffer = new();
        private readonly int _receiveBufferSize;

        private int _baudRate;
        private int _dataBits;
        private Parity _parity;
        private StopBits _stopBits;
        private TimeSpan _readTimeout = TimeSpan.FromMilliseconds(-1);
        private TimeSpan _writeTimeout = TimeSpan.FromMilliseconds(-1);
        private bool _isOpen;
        private bool _disposed;
        private SerialDataReceivedEventHandler? _dataReceivedHandler;
        private EventHandler? _bufferOverrunHandler;
        private CancellationTokenSource? _pollCancellation;
        private Task? _pollTask;
        private bool _sessionAcquired;

        internal BridgeUartSerialPort(
            ArduinoVentunoQCompanion companion,
            SerialPortName portName,
            int baudRate,
            int dataBits,
            Parity parity,
            StopBits stopBits,
            int readBufferSize,
            Action? onOpening = null,
            Action? onClosed = null)
        {
            _companion = companion ?? throw new ArgumentNullException(nameof(companion));
            _portName = portName ?? throw new ArgumentNullException(nameof(portName));
            if (readBufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(readBufferSize), readBufferSize, "Receive buffer size must be greater than zero.");
            }

            _receiveBufferSize = readBufferSize;
            ValidateFraming(baudRate, dataBits, parity, stopBits);
            _baudRate = baudRate;
            _dataBits = dataBits;
            _parity = parity;
            _stopBits = stopBits;
            _onOpening = onOpening;
            _onClosed = onClosed;
        }

        /// <inheritdoc/>
        public int BaudRate
        {
            get
            {
                lock (_sync)
                {
                    return _baudRate;
                }
            }
            set
            {
                if (value <= 0 || value > ArduinoVentunoQCompanion.UartMaxBaudRate)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        $"VENTUNO Q MCU UART baud rate must be in the range 1..{ArduinoVentunoQCompanion.UartMaxBaudRate}.");
                }

                lock (_sync)
                {
                    if (value == _baudRate)
                    {
                        return;
                    }

                    ThrowIfOpenForConfigurationChange(nameof(BaudRate));
                    _baudRate = value;
                }
            }
        }

        /// <inheritdoc/>
        public int DataBits
        {
            get
            {
                lock (_sync)
                {
                    return _dataBits;
                }
            }
            set
            {
                if (value < 5 || value > 8)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "VENTUNO Q MCU UART data bits must be in the range 5..8.");
                }

                lock (_sync)
                {
                    if (value == _dataBits)
                    {
                        return;
                    }

                    ThrowIfOpenForConfigurationChange(nameof(DataBits));
                    _dataBits = value;
                }
            }
        }

        /// <inheritdoc/>
        public Parity Parity
        {
            get
            {
                lock (_sync)
                {
                    return _parity;
                }
            }
            set
            {
                if (!Enum.IsDefined(typeof(Parity), value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "VENTUNO Q MCU UART parity must be None, Odd, or Even.");
                }

                lock (_sync)
                {
                    if (value == _parity)
                    {
                        return;
                    }

                    ThrowIfOpenForConfigurationChange(nameof(Parity));
                    _parity = value;
                }
            }
        }

        /// <inheritdoc/>
        public StopBits StopBits
        {
            get
            {
                lock (_sync)
                {
                    return _stopBits;
                }
            }
            set
            {
                if (value != StopBits.One && value != StopBits.Two)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "VENTUNO Q MCU UART stop bits must be StopBits.One or StopBits.Two.");
                }

                lock (_sync)
                {
                    if (value == _stopBits)
                    {
                        return;
                    }

                    ThrowIfOpenForConfigurationChange(nameof(StopBits));
                    _stopBits = value;
                }
            }
        }

        /// <inheritdoc/>
        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    return _isOpen;
                }
            }
        }

        /// <inheritdoc/>
        public string PortName => _portName.SystemName;

        /// <inheritdoc/>
        public int ReceiveBufferSize => _receiveBufferSize;

        /// <inheritdoc/>
        public TimeSpan ReadTimeout
        {
            get => _readTimeout;
            set => _readTimeout = value;
        }

        /// <inheritdoc/>
        public TimeSpan WriteTimeout
        {
            get => _writeTimeout;
            set => _writeTimeout = value;
        }

        /// <inheritdoc/>
        public int BytesToRead
        {
            get
            {
                if (!IsOpen)
                {
                    return 0;
                }

                var localCount = LocalBufferedCount();
                int mcuAvailable;
                lock (_ioGate)
                {
                    mcuAvailable = _companion.UartAvailable();
                }

                return localCount + mcuAvailable;
            }
        }

        /// <inheritdoc/>
        public event SerialDataReceivedEventHandler DataReceived
        {
            add
            {
                if (value == null)
                {
                    return;
                }

                bool startPolling;
                lock (_sync)
                {
                    _dataReceivedHandler += value;
                    startPolling = _isOpen;
                }

                if (startPolling)
                {
                    StartPolling();
                }
            }
            remove
            {
                lock (_sync)
                {
                    _dataReceivedHandler -= value;
                }
            }
        }

        /// <inheritdoc/>
        public event EventHandler? BufferOverrun
        {
            add
            {
                lock (_sync)
                {
                    _bufferOverrunHandler += value;
                }
            }
            remove
            {
                lock (_sync)
                {
                    _bufferOverrunHandler -= value;
                }
            }
        }

        /// <inheritdoc/>
        public void Open()
        {
            lock (_sync)
            {
                ThrowIfDisposed();
                if (_isOpen)
                {
                    throw new InvalidOperationException("Port is already open");
                }

                ValidateFraming(_baudRate, _dataBits, _parity, _stopBits);
            }

            _onOpening?.Invoke();
            try
            {
                lock (_ioGate)
                {
                    _companion.UartConfigure(_baudRate, _dataBits, _parity, _stopBits);
                }
            }
            catch
            {
                _onClosed?.Invoke();
                throw;
            }

            bool startPolling;
            lock (_sync)
            {
                _sessionAcquired = true;
                _isOpen = true;
                startPolling = _dataReceivedHandler != null;
            }

            if (startPolling)
            {
                StartPolling();
            }
        }

        /// <inheritdoc/>
        public void Close()
        {
            Exception? closeError = null;
            lock (_sync)
            {
                if (!_isOpen && !_sessionAcquired)
                {
                    return;
                }
            }

            StopPolling();

            try
            {
                lock (_ioGate)
                {
                    _companion.UartClose();
                }
            }
            catch (Exception ex)
            {
                closeError = ex;
            }
            finally
            {
                lock (_sync)
                {
                    _isOpen = false;
                    _receiveBuffer.Clear();
                    if (_sessionAcquired)
                    {
                        _sessionAcquired = false;
                        _onClosed?.Invoke();
                    }
                }
            }

            if (closeError != null)
            {
                ExceptionDispatchInfo.Capture(closeError).Throw();
            }
        }

        /// <inheritdoc/>
        public void ClearReceiveBuffer()
        {
            ThrowIfDisposed();
            bool open;
            lock (_sync)
            {
                _receiveBuffer.Clear();
                open = _isOpen;
            }

            if (open)
            {
                lock (_ioGate)
                {
                    _companion.UartClear();
                }
            }
        }

        /// <inheritdoc/>
        public int Peek()
        {
            EnsureOpenForRead();
            if (LocalBufferedCount() == 0)
            {
                var fetched = ReadFromCompanion(1);
                if (fetched.Length > 0)
                {
                    AppendToReceiveBuffer(fetched);
                }
            }

            lock (_sync)
            {
                return _receiveBuffer.Count == 0 ? -1 : _receiveBuffer.Peek();
            }
        }

        /// <inheritdoc/>
        public int ReadByte()
        {
            EnsureOpenForRead();
            var buffer = new byte[1];
            var read = Read(buffer, 0, 1);
            return read > 0 ? buffer[0] : -1;
        }

        /// <inheritdoc/>
        public int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (offset < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), offset, "Offset must not be negative.");
            }

            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not be negative.");
            }

            if (count > buffer.Length - offset)
            {
                throw new ArgumentException("Count is larger than the available buffer space.", nameof(count));
            }

            EnsureOpenForRead();
            if (count == 0)
            {
                return 0;
            }

            var timeout = ReadTimeout;
            var deadline = timeout > TimeSpan.Zero ? DateTime.UtcNow + timeout : (DateTime?)null;

            while (true)
            {
                var copied = CopyFromReceiveBuffer(buffer, offset, count);
                if (copied > 0)
                {
                    return copied;
                }

                if (!IsOpen)
                {
                    throw new InvalidOperationException("Cannot read from a closed port");
                }

                var fetched = ReadFromCompanion(count);
                if (fetched.Length > 0)
                {
                    AppendToReceiveBuffer(fetched);
                    continue;
                }

                if (timeout == TimeSpan.Zero)
                {
                    return 0;
                }

                if (deadline.HasValue && DateTime.UtcNow >= deadline.Value)
                {
                    throw new TimeoutException(
                        $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for data from the VENTUNO Q MCU UART '{PortName}'.");
                }

                Thread.Sleep(10);
            }
        }

        /// <inheritdoc/>
        public byte[] ReadAll()
        {
            EnsureOpenForRead();

            byte[] buffered;
            lock (_sync)
            {
                buffered = _receiveBuffer.Count == 0 ? Array.Empty<byte>() : _receiveBuffer.ToArray();
                _receiveBuffer.Clear();
            }

            int available;
            lock (_ioGate)
            {
                available = _companion.UartAvailable();
            }

            if (available <= 0)
            {
                return buffered;
            }

            var more = ReadFromCompanion(available);
            if (more.Length == 0)
            {
                return buffered;
            }

            var result = new byte[buffered.Length + more.Length];
            Buffer.BlockCopy(buffered, 0, result, 0, buffered.Length);
            Buffer.BlockCopy(more, 0, result, buffered.Length, more.Length);
            return result;
        }

        /// <inheritdoc/>
        public int Write(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return Write(buffer, 0, buffer.Length);
        }

        /// <inheritdoc/>
        public int Write(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (offset < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), offset, "Offset must not be negative.");
            }

            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count must not be negative.");
            }

            if (count > buffer.Length - offset)
            {
                throw new ArgumentException("Count is larger than the available buffer space.", nameof(count));
            }

            ThrowIfDisposed();
            if (!IsOpen)
            {
                throw new InvalidOperationException("Cannot write to a closed port");
            }

            if (count == 0)
            {
                return 0;
            }

            var timeout = WriteTimeout > TimeSpan.Zero ? (TimeSpan?)WriteTimeout : null;
            lock (_ioGate)
            {
                return _companion.UartWrite(new ReadOnlyMemory<byte>(buffer, offset, count), timeout);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                Close();
            }
            finally
            {
                _disposed = true;
                StopPolling();
            }
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            var parity = _parity switch
            {
                Parity.Even => 'e',
                Parity.Odd => 'o',
                _ => 'n'
            };

            return $"{PortName}: {_baudRate},{_dataBits},{parity},{(_stopBits == StopBits.Two ? 2 : 1)}";
        }

        internal static void ValidateFraming(int baudRate, int dataBits, Parity parity, StopBits stopBits)
        {
            if (baudRate <= 0 || baudRate > ArduinoVentunoQCompanion.UartMaxBaudRate)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(baudRate),
                    baudRate,
                    $"VENTUNO Q MCU UART baud rate must be in the range 1..{ArduinoVentunoQCompanion.UartMaxBaudRate}.");
            }

            if (dataBits < 5 || dataBits > 8)
            {
                throw new ArgumentOutOfRangeException(nameof(dataBits), dataBits, "VENTUNO Q MCU UART data bits must be in the range 5..8.");
            }

            if (!Enum.IsDefined(typeof(Parity), parity))
            {
                throw new ArgumentOutOfRangeException(nameof(parity), parity, "VENTUNO Q MCU UART parity must be None, Odd, or Even.");
            }

            if (stopBits != StopBits.One && stopBits != StopBits.Two)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(stopBits),
                    stopBits,
                    "VENTUNO Q MCU UART stop bits must be StopBits.One or StopBits.Two.");
            }
        }

        private void ThrowIfOpenForConfigurationChange(string propertyName)
        {
            if (_isOpen)
            {
                throw new IOException($"You cannot change {propertyName} on an Open port");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(BridgeUartSerialPort));
            }
        }

        private void EnsureOpenForRead()
        {
            ThrowIfDisposed();
            lock (_sync)
            {
                if (!_isOpen)
                {
                    throw new InvalidOperationException("Cannot read from a closed port");
                }
            }
        }

        private int LocalBufferedCount()
        {
            lock (_sync)
            {
                return _receiveBuffer.Count;
            }
        }

        private int CopyFromReceiveBuffer(byte[] buffer, int offset, int count)
        {
            lock (_sync)
            {
                var copied = 0;
                while (copied < count && _receiveBuffer.Count > 0)
                {
                    buffer[offset + copied] = _receiveBuffer.Dequeue();
                    copied++;
                }

                return copied;
            }
        }

        private byte[] ReadFromCompanion(int length)
        {
            lock (_ioGate)
            {
                return _companion.UartRead(length);
            }
        }

        private void AppendToReceiveBuffer(byte[] data)
        {
            var overrun = false;
            lock (_sync)
            {
                foreach (var b in data)
                {
                    if (_receiveBuffer.Count >= _receiveBufferSize)
                    {
                        _receiveBuffer.Dequeue();
                        overrun = true;
                    }

                    _receiveBuffer.Enqueue(b);
                }
            }

            if (overrun)
            {
                RaiseBufferOverrun();
            }
        }

        private void RaiseBufferOverrun()
        {
            EventHandler? handler;
            lock (_sync)
            {
                handler = _bufferOverrunHandler;
            }

            if (handler == null)
            {
                return;
            }

            try
            {
                handler(this, EventArgs.Empty);
            }
            catch
            {
                // Consumer event handler failures must not break the receive loop.
            }
        }

        private void RaiseDataReceived()
        {
            SerialDataReceivedEventHandler? handler;
            lock (_sync)
            {
                handler = _dataReceivedHandler;
            }

            if (handler == null)
            {
                return;
            }

            try
            {
                handler(this, new SerialDataReceivedEventArgs(SerialDataType.Chars));
            }
            catch
            {
                // Consumer event handler failures must not break the polling loop.
            }
        }

        private void StartPolling()
        {
            lock (_sync)
            {
                if (!_isOpen || _dataReceivedHandler == null || _pollTask != null)
                {
                    return;
                }

                _pollCancellation = new CancellationTokenSource();
                var token = _pollCancellation.Token;
                _pollTask = Task.Run(() => PollLoopAsync(token));
            }
        }

        private void StopPolling()
        {
            CancellationTokenSource? cts;
            Task? task;
            lock (_sync)
            {
                cts = _pollCancellation;
                task = _pollTask;
                _pollCancellation = null;
                _pollTask = null;
            }

            if (cts == null)
            {
                return;
            }

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                task?.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException ex) when (ex.InnerException is OperationCanceledException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        private async Task PollLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (!IsOpen)
                    {
                        break;
                    }

                    int available;
                    lock (_ioGate)
                    {
                        available = _companion.UartAvailable();
                    }

                    if (available > 0)
                    {
                        var chunk = ReadFromCompanion(Math.Min(available, ArduinoVentunoQCompanion.UartMaxChunkBytes));
                        if (chunk.Length > 0)
                        {
                            AppendToReceiveBuffer(chunk);
                            RaiseDataReceived();
                        }
                    }

                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception)
                {
                    try
                    {
                        await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
    }
}
