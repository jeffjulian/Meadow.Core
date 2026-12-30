using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2UartTests
{
    private const string ValidCompatible = "arduino,monza";

    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static ArduinoVentunoQ CreatePlatform(ArduinoVentunoQCompanion companion)
    {
        return new ArduinoVentunoQ(ValidCompatible, "Arduino Ventuno Q", () => companion);
    }

    private static ArduinoVentunoQ CreateUnavailablePlatform()
    {
        var platform = new ArduinoVentunoQ(
            ValidCompatible,
            "Arduino Ventuno Q",
            () => throw new BridgeTransportException("router socket missing"));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        Assert.Equal(ArduinoVentunoQBridgeState.Unavailable, platform.BridgeStatus.State);
        return platform;
    }

    private static SerialPortName CreatePortName(string systemName = "Serial1")
    {
        return SerialPortName.Create(systemName, new object());
    }

    private static Task<object?> RespondToBasicUart(
        uint messageId,
        string method,
        object?[] parameters,
        Action<string, object?[]>? onRequest)
    {
        onRequest?.Invoke(method, parameters.ToArray());
        return method switch
        {
            ArduinoVentunoQCompanion.InfoMethod => Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion),
            ArduinoVentunoQCompanion.UartConfigureMethod => Task.FromResult<object?>(true),
            ArduinoVentunoQCompanion.UartWriteMethod => Task.FromResult<object?>(Assert.IsType<byte[]>(parameters[0]).Length),
            ArduinoVentunoQCompanion.UartReadMethod => Task.FromResult<object?>(Array.Empty<byte>()),
            ArduinoVentunoQCompanion.UartAvailableMethod => Task.FromResult<object?>(0),
            ArduinoVentunoQCompanion.UartClearMethod => Task.FromResult<object?>(true),
            ArduinoVentunoQCompanion.UartCloseMethod => Task.FromResult<object?>(true),
            _ => Task.FromResult<object?>(true)
        };
    }

    [Fact]
    public async Task BridgeUartSerialPort_Open_Close_Configuration_And_Callbacks()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
            RespondToBasicUart(id, method, parameters, (m, p) =>
            {
                lock (requests)
                {
                    requests.Add((m, p));
                }
            }));

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var openingCount = 0;
        var closedCount = 0;
        var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.Even,
            StopBits.Two,
            128,
            () => Interlocked.Increment(ref openingCount),
            () => Interlocked.Increment(ref closedCount));

        using (port)
        {
            Assert.False(port.IsOpen);
            Assert.Equal("Serial1", port.PortName);
            Assert.Equal(128, port.ReceiveBufferSize);
            Assert.Equal(115200, port.BaudRate);
            Assert.Equal(8, port.DataBits);
            Assert.Equal(Parity.Even, port.Parity);
            Assert.Equal(StopBits.Two, port.StopBits);
            Assert.Equal("Serial1: 115200,8,e,2", port.ToString());
            Assert.Equal(0, port.BytesToRead);
            Assert.Equal(0, openingCount);
            Assert.Equal(0, closedCount);

            port.BaudRate = 115200;
            port.BaudRate = 9600;
            port.DataBits = 7;
            port.Parity = Parity.Odd;
            port.StopBits = StopBits.One;
            Assert.Equal("Serial1: 9600,7,o,1", port.ToString());
            Assert.DoesNotContain(requests, r => r.Method == ArduinoVentunoQCompanion.UartConfigureMethod);

            port.Open();
            Assert.True(port.IsOpen);
            Assert.Equal(1, openingCount);
            Assert.Equal(0, closedCount);

            var configure = Assert.Single(requests, r => r.Method == ArduinoVentunoQCompanion.UartConfigureMethod);
            Assert.Equal(
                new[] { 9600, 7, (int)Parity.Odd, (int)StopBits.One },
                configure.Parameters.Select(p => p.AsInt32()).ToArray());

            var openAgain = Assert.Throws<InvalidOperationException>(() => port.Open());
            Assert.Contains("already open", openAgain.Message, StringComparison.OrdinalIgnoreCase);

            port.BaudRate = 9600;
            var baud = Assert.Throws<IOException>(() => port.BaudRate = 115200);
            Assert.Contains("BaudRate", baud.Message, StringComparison.Ordinal);
            Assert.Contains("Open port", baud.Message, StringComparison.Ordinal);
            Assert.Throws<IOException>(() => port.DataBits = 8);
            Assert.Throws<IOException>(() => port.Parity = Parity.None);
            Assert.Throws<IOException>(() => port.StopBits = StopBits.Two);
            Assert.Equal(9600, port.BaudRate);
            Assert.Equal(7, port.DataBits);
            Assert.Equal(Parity.Odd, port.Parity);
            Assert.Equal(StopBits.One, port.StopBits);

            port.Close();
            Assert.False(port.IsOpen);
            Assert.Equal(1, closedCount);
            Assert.Single(requests, r => r.Method == ArduinoVentunoQCompanion.UartCloseMethod);

            port.Close();
            Assert.Equal(1, closedCount);
            Assert.Single(requests, r => r.Method == ArduinoVentunoQCompanion.UartCloseMethod);

            port.Open();
            Assert.True(port.IsOpen);
            Assert.Equal(2, openingCount);
            Assert.Equal(2, requests.Count(r => r.Method == ArduinoVentunoQCompanion.UartConfigureMethod));
        }

        Assert.Equal(2, closedCount);
        port.Dispose();
        Assert.Equal(2, closedCount);
        Assert.Equal(2, requests.Count(r => r.Method == ArduinoVentunoQCompanion.UartCloseMethod));
    }

    [Fact]
    public async Task BridgeUartSerialPort_Open_Failure_Invokes_Closed_And_Does_Not_Leave_Session()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            var requests = new List<string>();
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                lock (requests)
                {
                    requests.Add(method);
                }

                return method switch
                {
                    ArduinoVentunoQCompanion.UartConfigureMethod => Task.FromException<object?>(
                        new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart configure failed")),
                    ArduinoVentunoQCompanion.UartCloseMethod => Task.FromResult<object?>(true),
                    _ => Task.FromResult<object?>(true)
                };
            });

            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var openingCount = 0;
            var closedCount = 0;
            using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                CreatePortName(),
                115200,
                8,
                Parity.None,
                StopBits.One,
                64,
                () => Interlocked.Increment(ref openingCount),
                () => Interlocked.Increment(ref closedCount));

            var error = Assert.Throws<BridgeRpcException>(() => port.Open());
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartConfigureMethod, error.Method);
            Assert.False(port.IsOpen);
            Assert.Equal(1, openingCount);
            Assert.Equal(1, closedCount);

            port.Close();
            Assert.DoesNotContain(requests, m => m == ArduinoVentunoQCompanion.UartCloseMethod);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var requests = 0;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                Interlocked.Increment(ref requests);
                return Task.FromResult<object?>(true);
            });

            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var openingCount = 0;
            var closedCount = 0;
            using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                CreatePortName(),
                115200,
                8,
                Parity.None,
                StopBits.One,
                64,
                () =>
                {
                    Interlocked.Increment(ref openingCount);
                    throw new InvalidOperationException("opening blocked");
                },
                () => Interlocked.Increment(ref closedCount));

            var error = Assert.Throws<InvalidOperationException>(() => port.Open());
            Assert.Contains("opening blocked", error.Message, StringComparison.Ordinal);
            Assert.False(port.IsOpen);
            Assert.Equal(1, openingCount);
            Assert.Equal(0, closedCount);
            Assert.Equal(0, Volatile.Read(ref requests));
        }
    }

    [Fact]
    public async Task BridgeUartSerialPort_Validates_Constructor_And_Property_Framing()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var portName = CreatePortName();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 0, 8, Parity.None, StopBits.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 4_000_001, 8, Parity.None, StopBits.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 4, Parity.None, StopBits.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 9, Parity.None, StopBits.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 8, (Parity)99, StopBits.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 8, Parity.None, StopBits.None, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 8, Parity.None, StopBits.OnePointFive, 64));
        var buffer = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ArduinoVentunoQ.BridgeUartSerialPort(companion, portName, 9600, 8, Parity.None, StopBits.One, 0));
        Assert.Equal("readBufferSize", buffer.ParamName);

        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            portName,
            9600,
            8,
            Parity.None,
            StopBits.One,
            64);

        var lowBaud = Assert.Throws<ArgumentOutOfRangeException>(() => port.BaudRate = 0);
        Assert.Equal("value", lowBaud.ParamName);
        var highBaud = Assert.Throws<ArgumentOutOfRangeException>(() => port.BaudRate = 4_000_001);
        Assert.Equal("value", highBaud.ParamName);
        var lowBits = Assert.Throws<ArgumentOutOfRangeException>(() => port.DataBits = 4);
        Assert.Equal("value", lowBits.ParamName);
        var highBits = Assert.Throws<ArgumentOutOfRangeException>(() => port.DataBits = 9);
        Assert.Equal("value", highBits.ParamName);
        var badParity = Assert.Throws<ArgumentOutOfRangeException>(() => port.Parity = (Parity)99);
        Assert.Equal("value", badParity.ParamName);
        var badStop = Assert.Throws<ArgumentOutOfRangeException>(() => port.StopBits = StopBits.OnePointFive);
        Assert.Equal("value", badStop.ParamName);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task BridgeUartSerialPort_Write_Chunks_And_Validates_Arguments_And_Closed_Port()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var chunks = new List<byte[]>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.UartWriteMethod)
            {
                var chunk = Assert.IsType<byte[]>(parameters[0]);
                lock (chunks)
                {
                    chunks.Add(chunk);
                }

                return Task.FromResult<object?>(chunk.Length);
            }

            return RespondToBasicUart(id, method, parameters, null);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.None,
            StopBits.One,
            256);

        var closed = Assert.Throws<InvalidOperationException>(() => port.Write(new byte[] { 1 }));
        Assert.Contains("closed port", closed.Message, StringComparison.OrdinalIgnoreCase);

        port.Open();
        Assert.Equal(0, port.Write(Array.Empty<byte>()));
        Assert.Empty(chunks);

        var payload = Enumerable.Range(0, 130).Select(i => (byte)(i % 251)).ToArray();
        Assert.Equal(130, port.Write(payload));
        Assert.Equal(new[] { 64, 64, 2 }, chunks.Select(c => c.Length).ToArray());
        Assert.Equal(payload, chunks.SelectMany(c => c).ToArray());

        Assert.Throws<ArgumentNullException>(() => port.Write(null!));
        var badOffset = Assert.Throws<ArgumentOutOfRangeException>(() => port.Write(payload, -1, 1));
        Assert.Equal("offset", badOffset.ParamName);
        var badCount = Assert.Throws<ArgumentOutOfRangeException>(() => port.Write(payload, 0, -1));
        Assert.Equal("count", badCount.ParamName);
        var tooLarge = Assert.Throws<ArgumentException>(() => port.Write(payload, 120, 20));
        Assert.Equal("count", tooLarge.ParamName);
        Assert.Equal(new[] { 64, 64, 2 }, chunks.Select(c => c.Length).ToArray());
    }

    [Fact]
    public async Task BridgeUartSerialPort_Read_Peek_BytesToRead_And_ReadAll()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var stream = new byte[] { 10, 20, 30 };
        var offset = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            switch (method)
            {
                case ArduinoVentunoQCompanion.UartReadMethod:
                    var request = parameters[0].AsInt32();
                    if (offset >= stream.Length || request == 0)
                    {
                        return Task.FromResult<object?>(Array.Empty<byte>());
                    }

                    var count = Math.Min(request, stream.Length - offset);
                    var response = stream.AsSpan(offset, count).ToArray();
                    offset += count;
                    return Task.FromResult<object?>(response);
                case ArduinoVentunoQCompanion.UartAvailableMethod:
                    return Task.FromResult<object?>(Math.Max(0, stream.Length - offset));
                default:
                    return RespondToBasicUart(id, method, parameters, null);
            }
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.None,
            StopBits.One,
            64);

        Assert.Equal(0, port.BytesToRead);
        var closedRead = Assert.Throws<InvalidOperationException>(() => port.ReadAll());
        Assert.Contains("closed port", closedRead.Message, StringComparison.OrdinalIgnoreCase);

        port.Open();
        Assert.Equal(3, port.BytesToRead);
        Assert.Equal(10, port.Peek());
        Assert.Equal(10, port.Peek());
        Assert.Equal(3, port.BytesToRead);
        Assert.Equal(10, port.ReadByte());
        var one = new byte[1];
        Assert.Equal(1, port.Read(one, 0, 1));
        Assert.Equal(20, one[0]);
        Assert.Equal(new byte[] { 30 }, port.ReadAll());
        Assert.Equal(-1, port.Peek());
        Assert.Equal(0, port.BytesToRead);

        var empty = new byte[1];
        port.ReadTimeout = TimeSpan.Zero;
        Assert.Equal(0, port.Read(empty, 0, 1));
        Assert.Equal(0, port.Read(empty, 0, 0));

        Assert.Throws<ArgumentNullException>(() => port.Read(null!, 0, 1));
        var badOffset = Assert.Throws<ArgumentOutOfRangeException>(() => port.Read(empty, -1, 1));
        Assert.Equal("offset", badOffset.ParamName);
        var badCount = Assert.Throws<ArgumentOutOfRangeException>(() => port.Read(empty, 0, -1));
        Assert.Equal("count", badCount.ParamName);
        var tooLarge = Assert.Throws<ArgumentException>(() => port.Read(empty, 1, 1));
        Assert.Equal("count", tooLarge.ParamName);
    }

    [Fact]
    public async Task BridgeUartSerialPort_Read_Timeout_Modes_Work()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var readCalls = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.UartReadMethod)
            {
                Interlocked.Increment(ref readCalls);
                return Task.FromResult<object?>(Array.Empty<byte>());
            }

            return RespondToBasicUart(id, method, parameters, null);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            57600,
            8,
            Parity.None,
            StopBits.One,
            64);

        var closed = Assert.Throws<InvalidOperationException>(() => port.Read(new byte[1], 0, 1));
        Assert.Contains("closed port", closed.Message, StringComparison.OrdinalIgnoreCase);
        var closedPeek = Assert.Throws<InvalidOperationException>(() => port.Peek());
        Assert.Contains("closed port", closedPeek.Message, StringComparison.OrdinalIgnoreCase);

        port.Open();
        port.ReadTimeout = TimeSpan.Zero;
        Assert.Equal(0, port.Read(new byte[1], 0, 1));
        Assert.Equal(1, Volatile.Read(ref readCalls));

        port.ReadTimeout = TimeSpan.FromMilliseconds(60);
        var timeout = Assert.Throws<TimeoutException>(() => port.Read(new byte[1], 0, 1));
        Assert.Contains("57600", port.ToString());
        Assert.Contains("Serial1", timeout.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BridgeUartSerialPort_Buffer_Overrun_Drops_Oldest_And_Raises_Event()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var readCalls = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            if (method == ArduinoVentunoQCompanion.UartReadMethod)
            {
                var call = Interlocked.Increment(ref readCalls);
                return Task.FromResult<object?>(call == 1 ? new byte[] { 1, 2, 3, 4 } : new byte[] { 5, 6, 7, 8 });
            }

            return RespondToBasicUart(id, method, parameters, null);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.None,
            StopBits.One,
            2);

        var overruns = 0;
        port.BufferOverrun += (_, _) => Interlocked.Increment(ref overruns);
        port.Open();

        var buffer = new byte[4];
        var read = port.Read(buffer, 0, 4);
        Assert.Equal(2, read);
        Assert.Equal(new byte[] { 3, 4, 0, 0 }, buffer);
        Assert.Equal(1, Volatile.Read(ref overruns));

        port.BufferOverrun += (_, _) => throw new InvalidOperationException("consumer failure");
        var second = new byte[4];
        Assert.Equal(2, port.Read(second, 0, 4));
        Assert.Equal(new byte[] { 7, 8, 0, 0 }, second);
        Assert.Equal(2, Volatile.Read(ref overruns));
    }

    [Fact]
    public async Task BridgeUartSerialPort_ClearReceiveBuffer_Clears_Local_State_And_Calls_Mcu_Only_When_Open()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var readCalls = 0;
        var clearCalls = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            switch (method)
            {
                case ArduinoVentunoQCompanion.UartReadMethod:
                    Interlocked.Increment(ref readCalls);
                    return Task.FromResult<object?>(Volatile.Read(ref readCalls) == 1 ? new byte[] { 0xAB } : Array.Empty<byte>());
                case ArduinoVentunoQCompanion.UartAvailableMethod:
                    return Task.FromResult<object?>(0);
                case ArduinoVentunoQCompanion.UartClearMethod:
                    Interlocked.Increment(ref clearCalls);
                    return Task.FromResult<object?>(true);
                default:
                    return RespondToBasicUart(id, method, parameters, null);
            }
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.None,
            StopBits.One,
            64);

        port.ClearReceiveBuffer();
        Assert.Equal(0, Volatile.Read(ref clearCalls));

        port.Open();
        Assert.Equal(0xAB, port.Peek());
        Assert.Equal(1, port.BytesToRead);
        port.ClearReceiveBuffer();
        Assert.Equal(1, Volatile.Read(ref clearCalls));
        Assert.Equal(0, port.BytesToRead);
        Assert.Equal(-1, port.Peek());

        port.Close();
        port.ClearReceiveBuffer();
        Assert.Equal(1, Volatile.Read(ref clearCalls));

        port.Dispose();
        Assert.Throws<ObjectDisposedException>(() => port.ClearReceiveBuffer());
    }

    [Fact]
    public async Task BridgeUartSerialPort_Polling_Raises_DataReceived_And_Stops_On_Close()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var delivered = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            switch (method)
            {
                case ArduinoVentunoQCompanion.UartAvailableMethod:
                    return Task.FromResult<object?>(Volatile.Read(ref delivered) == 0 ? 1 : 0);
                case ArduinoVentunoQCompanion.UartReadMethod:
                    Interlocked.Exchange(ref delivered, 1);
                    return Task.FromResult<object?>(new byte[] { 0x5A });
                default:
                    return RespondToBasicUart(id, method, parameters, null);
            }
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
            companion,
            CreatePortName(),
            115200,
            8,
            Parity.None,
            StopBits.One,
            64);

        var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        port.DataReceived += (_, e) =>
        {
            Assert.Equal(SerialDataType.Chars, e.EventType);
            received.TrySetResult(true);
        };

        port.Open();
        var completed = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(received.Task, completed);
        Assert.True(await received.Task);
        Assert.Equal(0x5A, port.ReadByte());
        port.Close();
    }

    [Fact]
    public async Task BridgeUartSerialPort_Propagates_Rpc_Errors_Timeouts_And_Disconnect()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            var failRead = false;
            var failWrite = false;
            var failClose = false;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                if (method == ArduinoVentunoQCompanion.UartReadMethod && failRead)
                {
                    return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart read failed"));
                }

                if (method == ArduinoVentunoQCompanion.UartWriteMethod && failWrite)
                {
                    return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart write failed"));
                }

                if (method == ArduinoVentunoQCompanion.UartCloseMethod && failClose)
                {
                    return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart close failed"));
                }

                return RespondToBasicUart(id, method, parameters, null);
            });

            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var closedCount = 0;
            using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                CreatePortName(),
                115200,
                8,
                Parity.None,
                StopBits.One,
                64,
                onClosed: () => Interlocked.Increment(ref closedCount));
            port.Open();
            port.ReadTimeout = TimeSpan.Zero;

            failWrite = true;
            var writeError = Assert.Throws<BridgeRpcException>(() => port.Write(new byte[] { 1 }));
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, writeError.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartWriteMethod, writeError.Method);

            failRead = true;
            var readError = Assert.Throws<BridgeRpcException>(() => port.Read(new byte[1], 0, 1));
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, readError.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartReadMethod, readError.Method);

            failClose = true;
            var closeError = Assert.Throws<BridgeRpcException>(() => port.Close());
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, closeError.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartCloseMethod, closeError.Method);
            Assert.False(port.IsOpen);
            Assert.Equal(1, closedCount);

            port.Close();
            Assert.Equal(1, closedCount);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.UartWriteMethod
                    ? never.Task
                    : RespondToBasicUart(id, method, parameters, null));

            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);
            using var port = new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                CreatePortName(),
                115200,
                8,
                Parity.None,
                StopBits.One,
                64);
            port.Open();

            var timeout = Assert.Throws<BridgeTimeoutException>(() => port.Write(new byte[] { 1, 2, 3 }));
            Assert.Contains(ArduinoVentunoQCompanion.UartWriteMethod, timeout.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => RespondToBasicUart(id, method, parameters, null));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var closedCount = 0;
            var port = new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                CreatePortName(),
                115200,
                8,
                Parity.None,
                StopBits.One,
                64,
                onClosed: () => Interlocked.Increment(ref closedCount));
            port.Open();
            port.ReadTimeout = TimeSpan.Zero;

            await endpoint.DisposeAsync();

            Assert.Throws<BridgeTransportException>(() => port.Write(new byte[] { 1 }));
            Assert.Throws<BridgeTransportException>(() => port.Read(new byte[1], 0, 1));
            Assert.Throws<BridgeTransportException>(() => port.Close());
            Assert.False(port.IsOpen);
            Assert.Equal(1, closedCount);
            port.Dispose();
        }
    }

    [Fact]
    public async Task CreateSerialPort_Routes_Mcu_Uart_Names_To_Bridge_Port_Without_Local_Serial_Fallback()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => RespondToBasicUart(id, method, parameters, null));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        foreach (var name in new[] { "Serial1", "serial1", "D0", "d1" })
        {
            var port = platform.CreateSerialPort(SerialPortName.Create(name, platform));
            using var _ = port;
            Assert.IsType<ArduinoVentunoQ.BridgeUartSerialPort>(port);
            Assert.Equal(name, port.PortName);
            Assert.IsNotType<LinuxSerialPort>(port);
        }

        Assert.True(ArduinoVentunoQ.IsMcuUartPortName("Serial1"));
        Assert.True(ArduinoVentunoQ.IsMcuUartPortName(" d0 "));
        Assert.True(ArduinoVentunoQ.IsMcuUartPortName("D1"));
        Assert.False(ArduinoVentunoQ.IsMcuUartPortName(null));
        Assert.False(ArduinoVentunoQ.IsMcuUartPortName(""));
        Assert.False(ArduinoVentunoQ.IsMcuUartPortName("Serial2"));
        Assert.False(ArduinoVentunoQ.IsMcuUartPortName("/dev/ttySTM0"));
        Assert.False(ArduinoVentunoQ.IsMcuUartPortName("/dev/ttyUSB0"));

        var unavailable = CreateUnavailablePlatform();
        var unavailableName = SerialPortName.Create("Serial1", unavailable);
        var missing = Assert.Throws<PlatformNotSupportedException>(() => unavailable.CreateSerialPort(unavailableName));
        Assert.Contains("Bridge", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", missing.Message, StringComparison.OrdinalIgnoreCase);

        var nonMcu = unavailable.CreateSerialPort(SerialPortName.Create("/dev/ttyUSB0", unavailable));
        using var nonMcuDisposable = nonMcu;
        Assert.IsType<LinuxSerialPort>(nonMcu);
    }

    [Fact]
    public async Task CreateSerialPort_Validates_Mcu_Uart_Framing_Before_RequireCompanion_And_Sends_No_Rpc()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requestCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref requestCount);
            return RespondToBasicUart(id, method, parameters, null);
        });
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var portName = SerialPortName.Create("Serial1", platform);
        var before = Volatile.Read(ref requestCount);

        var badBaud = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, baudRate: 0));
        Assert.Equal("baudRate", badBaud.ParamName);
        var highBaud = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, baudRate: 4_000_001));
        Assert.Equal("baudRate", highBaud.ParamName);
        var badBits = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, dataBits: 4));
        Assert.Equal("dataBits", badBits.ParamName);
        var badParity = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, parity: (Parity)99));
        Assert.Equal("parity", badParity.ParamName);
        var badStop = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, stopBits: StopBits.None));
        Assert.Equal("stopBits", badStop.ParamName);
        var badBuffer = Assert.Throws<ArgumentOutOfRangeException>(() => platform.CreateSerialPort(portName, readBufferSize: 0));
        Assert.Equal("readBufferSize", badBuffer.ParamName);
        Assert.Equal(before, Volatile.Read(ref requestCount));

        var unavailable = CreateUnavailablePlatform();
        var unavailableName = SerialPortName.Create("Serial1", unavailable);
        Assert.Throws<ArgumentOutOfRangeException>(() => unavailable.CreateSerialPort(unavailableName, baudRate: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => unavailable.CreateSerialPort(unavailableName, dataBits: 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => unavailable.CreateSerialPort(unavailableName, readBufferSize: 0));
        Assert.Throws<PlatformNotSupportedException>(() => unavailable.CreateSerialPort(unavailableName));
    }

    [Fact]
    public async Task CreateSerialMessagePort_Mcu_Uart_Aliases_Use_Bridge_Backed_Port()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => RespondToBasicUart(id, method, parameters, null));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);

        var suffixName = SerialPortName.Create("Serial1", platform);
        var suffixPort = platform.CreateSerialMessagePort(suffixName, new byte[] { 13, 10 }, preserveDelimiter: true, baudRate: 57600);
        Assert.Equal("Serial1", suffixPort.PortName);
        Assert.Equal(57600, suffixPort.BaudRate);
        Assert.False(suffixPort.IsOpen);
        if (suffixPort is IDisposable suffixDisposable)
        {
            suffixDisposable.Dispose();
        }

        var prefixName = SerialPortName.Create("D0", platform);
        var prefixPort = platform.CreateSerialMessagePort(prefixName, new byte[] { 0xAA }, preserveDelimiter: false, messageLength: 4, baudRate: 115200, dataBits: 8, parity: Parity.None, stopBits: StopBits.One, readBufferSize: 512);
        Assert.Equal("D0", prefixPort.PortName);
        Assert.Equal(115200, prefixPort.BaudRate);
        Assert.False(prefixPort.IsOpen);
        if (prefixPort is IDisposable prefixDisposable)
        {
            prefixDisposable.Dispose();
        }

        var unavailable = CreateUnavailablePlatform();
        Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateSerialMessagePort(SerialPortName.Create("Serial1", unavailable), new byte[] { 13 }, true));
        Assert.Throws<PlatformNotSupportedException>(() =>
            unavailable.CreateSerialMessagePort(SerialPortName.Create("D1", unavailable), new byte[] { 13 }, true, messageLength: 4, baudRate: 9600, dataBits: 8, parity: Parity.None, stopBits: StopBits.One, readBufferSize: 512));
    }

    [Fact]
    public async Task Mcu_Uart_And_D0_D1_Gpio_Conflicts_Are_Tracked_And_Released()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => RespondToBasicUart(id, method, parameters, null));
        await using var client = CreateClient(endpoint);
        var platform = CreatePlatform(new ArduinoVentunoQCompanion(client));
        platform.Initialize(MeadowPlatform.EmbeddedLinux);
        var serialName = SerialPortName.Create("Serial1", platform);

        var d0Output = platform.CreateDigitalOutputPort(platform.GetPin("D0"));
        var d0Input = platform.CreateDigitalInputPort(platform.GetPin("D0"));
        var blockedByD0 = Assert.Throws<PlatformNotSupportedException>(() => platform.CreateSerialPort(serialName));
        Assert.Contains("D0/D1", blockedByD0.Message, StringComparison.Ordinal);
        Assert.Contains("/dev/tty*", blockedByD0.Message, StringComparison.Ordinal);
        d0Output.Dispose();
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateSerialPort(serialName));
        d0Input.Dispose();

        var d1Input = platform.CreateDigitalInputPort(platform.GetPin("D1"));
        Assert.Throws<PlatformNotSupportedException>(() => platform.CreateSerialPort(serialName));
        d1Input.Dispose();

        using (var uart = Assert.IsType<ArduinoVentunoQ.BridgeUartSerialPort>(platform.CreateSerialPort(serialName)))
        {
            uart.Open();
            var blockedOutput = Assert.Throws<PlatformNotSupportedException>(() =>
                platform.CreateDigitalOutputPort(platform.GetPin("D0")));
            Assert.Contains("MCU UART session", blockedOutput.Message, StringComparison.OrdinalIgnoreCase);
            var blockedInput = Assert.Throws<PlatformNotSupportedException>(() =>
                platform.CreateDigitalInputPort(platform.GetPin("D1")));
            Assert.Contains("MCU UART session", blockedInput.Message, StringComparison.OrdinalIgnoreCase);
            var duplicateSession = Assert.Throws<InvalidOperationException>(() => platform.CreateSerialPort(serialName));
            Assert.Contains("already open", duplicateSession.Message, StringComparison.OrdinalIgnoreCase);
        }

        using (var uart = platform.CreateDigitalOutputPort(platform.GetPin("D0")))
        {
        }

        var uart1 = Assert.IsType<ArduinoVentunoQ.BridgeUartSerialPort>(platform.CreateSerialPort(serialName));
        var uart2 = Assert.IsType<ArduinoVentunoQ.BridgeUartSerialPort>(platform.CreateSerialPort(serialName));
        uart1.Open();
        var secondOpen = Assert.Throws<InvalidOperationException>(() => uart2.Open());
        Assert.Contains("already open", secondOpen.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(uart2.IsOpen);
        uart2.Dispose();
        Assert.True(uart1.IsOpen);
        uart1.Dispose();

        using var afterRelease = platform.CreateDigitalOutputPort(platform.GetPin("D1"));
    }
}
