using Meadow.Bridge;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoRouterClientHardeningTests
{
    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout);
    }

    [Fact]
    public async Task CallAsync_WriteLockContention_Times_Out_As_BridgeTimeoutException()
    {
        var stream = new BlockingWriteStream();
        var transport = new TrackingBridgeTransport(stream);
        await using var client = new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(transport),
            TimeSpan.FromSeconds(5));

        using var firstCallCancellation = new CancellationTokenSource();
        var firstCall = client.CallAsync(
            "meadow/unoq/v1/first",
            timeout: TimeSpan.FromSeconds(5),
            cancellationToken: firstCallCancellation.Token);
        await stream.FirstWriteStarted.WaitAsync(TimeSpan.FromSeconds(5));

        var exception = await Assert.ThrowsAsync<BridgeTimeoutException>(() =>
            client.CallAsync("meadow/unoq/v1/second", timeout: TimeSpan.FromMilliseconds(100)));

        Assert.Contains("second", exception.Message);
        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, client.PendingCallCount);

        firstCallCancellation.Cancel();
        var firstException = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstCall);
        Assert.IsNotType<BridgeTimeoutException>(firstException);
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task CallAsync_WriteLockContention_Honors_Caller_Cancellation()
    {
        var stream = new BlockingWriteStream();
        var transport = new TrackingBridgeTransport(stream);
        await using var client = new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(transport),
            TimeSpan.FromSeconds(5));

        using var firstCallCancellation = new CancellationTokenSource();
        var firstCall = client.CallAsync(
            "meadow/unoq/v1/first",
            timeout: TimeSpan.FromSeconds(5),
            cancellationToken: firstCallCancellation.Token);
        await stream.FirstWriteStarted.WaitAsync(TimeSpan.FromSeconds(5));

        using var secondCallCancellation = new CancellationTokenSource();
        var secondCall = client.CallAsync(
            "meadow/unoq/v1/second",
            timeout: TimeSpan.FromSeconds(5),
            cancellationToken: secondCallCancellation.Token);
        secondCallCancellation.Cancel();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => secondCall);
        Assert.IsNotType<BridgeTimeoutException>(exception);
        Assert.Equal(1, client.PendingCallCount);

        firstCallCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstCall);
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task CallAsync_Missing_Transport_Does_Not_Leak_Pending_Entry()
    {
        var client = new ArduinoRouterClient(
            _ =>
            {
                throw new BridgeTransportException("The Arduino Router connection is unavailable.");
            },
            TimeSpan.FromSeconds(1));

        try
        {
            await Assert.ThrowsAsync<BridgeTransportException>(() => client.CallAsync("meadow/unoq/v1/missing"));
            Assert.Equal(0, client.PendingCallCount);
        }
        finally
        {
            await client.DisposeAsync();
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CallAsync("meadow/unoq/v1/missing"));
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task CallAsync_Timeout_Removes_Pending_Entry()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((id, method, parameters) => never.Task);

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<BridgeTimeoutException>(() => client.CallAsync("meadow/unoq/v1/slow"));
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task DisposeAsync_Fails_InFlight_Call_With_ObjectDisposedException_And_Clears_Pending()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/inflight");
        var request = await endpoint.ReadRequestAsync();
        Assert.Equal("meadow/unoq/v1/inflight", request[2].AsString());
        Assert.Equal(1, client.PendingCallCount);

        await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(nameof(ArduinoRouterClient), exception.ObjectName);
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task DisposeAsync_Fails_All_Pending_Calls_And_Rejects_New_Calls()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var calls = Enumerable.Range(0, 8)
            .Select(i => client.CallAsync("meadow/unoq/v1/pending", new object?[] { i }))
            .ToArray();
        Assert.Equal(calls.Length, client.PendingCallCount);

        await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        foreach (var call in calls)
        {
            var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(nameof(ArduinoRouterClient), exception.ObjectName);
        }

        Assert.Equal(0, client.PendingCallCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CallAsync("meadow/unoq/v1/after"));
    }

    [Fact]
    public async Task DisposeAsync_While_Call_Waits_On_WriteLock_Does_Not_Throw_Semaphore_ObjectDisposedException()
    {
        var stream = new BlockingWriteStream();
        var transport = new TrackingBridgeTransport(stream);
        var client = new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(transport),
            TimeSpan.FromSeconds(5));

        var firstCall = client.CallAsync("meadow/unoq/v1/first", timeout: TimeSpan.FromSeconds(5));
        await stream.FirstWriteStarted.WaitAsync(TimeSpan.FromSeconds(5));
        var secondCall = client.CallAsync("meadow/unoq/v1/second", timeout: TimeSpan.FromSeconds(5));
        Assert.Equal(2, client.PendingCallCount);

        await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        foreach (var call in new[] { firstCall, secondCall })
        {
            var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(nameof(ArduinoRouterClient), exception.ObjectName);
        }

        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task DisposeAsync_While_Connect_Is_InFlight_Completes_And_Disposes_Late_Transport()
    {
        var connectStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateStream = new BlockingWriteStream();
        var lateTransport = new TrackingBridgeTransport(lateStream);
        var client = new ArduinoRouterClient(
            async _ =>
            {
                connectStarted.TrySetResult();
                await releaseConnect.Task.ConfigureAwait(false);
                return lateTransport;
            },
            TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/connect-race");
        await connectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        releaseConnect.TrySetResult();

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(nameof(ArduinoRouterClient), exception.ObjectName);
        Assert.True(lateTransport.IsDisposed);
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task DisposeAsync_Cancels_Connect_That_Honors_Cancellation()
    {
        var connectStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ArduinoRouterClient(
            async cancellationToken =>
            {
                connectStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                return new TrackingBridgeTransport(new BlockingWriteStream());
            },
            TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/connect-cancel");
        await connectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(nameof(ArduinoRouterClient), exception.ObjectName);
        Assert.Equal(0, client.PendingCallCount);
    }

    [Fact]
    public async Task Notification_Throwing_Handler_Is_Isolated_And_Order_Is_Preserved()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var received = new List<string>();
        var allReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.NotificationReceived += (_, _) =>
        {
            throw new InvalidOperationException("handler failure");
        };
        client.NotificationReceived += (_, notification) =>
        {
            lock (received)
            {
                received.Add($"{notification.Method}:{notification.Parameters[0].AsInt32()}");
                if (received.Count == 3)
                {
                    allReceived.TrySetResult();
                }
            }
        };

        var initial = client.CallAsync("meadow/unoq/v1/initial");
        var initialRequest = await endpoint.ReadRequestAsync();
        var initialMessageId = (uint)initialRequest[1].AsInt64();

        using var notificationBuffer = new MemoryStream();
        for (var i = 1; i <= 3; i++)
        {
            var bytes = BridgeMsgPack.Serialize(new object?[]
            {
                (byte)ArduinoRouterClient.NotificationMessageType,
                "meadow/unoq/v1/event",
                new object?[] { i }
            });
            notificationBuffer.Write(bytes, 0, bytes.Length);
        }

        await endpoint.WriteRawAsync(notificationBuffer.ToArray());
        await endpoint.WriteResponseAsync(initialMessageId, "ok");
        Assert.Equal("ok", (await initial).AsString());

        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        lock (received)
        {
            Assert.Equal(
                new[]
                {
                    "meadow/unoq/v1/event:1",
                    "meadow/unoq/v1/event:2",
                    "meadow/unoq/v1/event:3"
                },
                received.ToArray());
        }

        Assert.True(client.IsConnected);

        var after = client.CallAsync("meadow/unoq/v1/after");
        var afterRequest = await endpoint.ReadRequestAsync();
        await endpoint.WriteResponseAsync((uint)afterRequest[1].AsInt64(), "still-ok");
        Assert.Equal("still-ok", (await after).AsString());
    }

    [Fact]
    public async Task Notification_Handler_Can_Call_Rpc_Reentrantly()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            Task.FromResult<object?>(method == "meadow/unoq/v1/ping" ? "pong" : "ok"));

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));
        var reentrantResult = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.NotificationReceived += (_, notification) =>
        {
            if (notification.Method != "meadow/unoq/v1/reentrant")
            {
                return;
            }

            try
            {
                var result = client.Call("meadow/unoq/v1/ping");
                reentrantResult.TrySetResult(result?.ToString());
            }
            catch (Exception ex)
            {
                reentrantResult.TrySetException(ex);
            }
        };

        Assert.Equal("ok", (await client.CallAsync("meadow/unoq/v1/initial")).AsString());
        await endpoint.WriteRawAsync(BridgeMsgPack.Serialize(new object?[]
        {
            (byte)ArduinoRouterClient.NotificationMessageType,
            "meadow/unoq/v1/reentrant",
            Array.Empty<object?>()
        }));

        var result = await reentrantResult.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("pong", result);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task DisposeAsync_Does_Not_Hang_When_Notification_Handler_Is_Slow()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>("ok"));

        var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));
        var handlerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandler = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.NotificationReceived += (_, _) =>
        {
            handlerStarted.TrySetResult();
            releaseHandler.Task.GetAwaiter().GetResult();
        };

        try
        {
            Assert.Equal("ok", (await client.CallAsync("meadow/unoq/v1/initial")).AsString());
            await endpoint.WriteRawAsync(BridgeMsgPack.Serialize(new object?[]
            {
                (byte)ArduinoRouterClient.NotificationMessageType,
                "meadow/unoq/v1/slow",
                Array.Empty<object?>()
            }));
            await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseHandler.TrySetResult();
            await client.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task MsgPackStreamReader_Honors_Cancellation_Mid_Binary()
    {
        var stream = new PartialReadThenBlockingStream(new byte[] { 0xC4, 0x04, 0x01 });
        var reader = new MsgPackStreamReader(stream);
        using var cancellation = new CancellationTokenSource();

        var readTask = reader.ReadValueAsync(cancellation.Token).AsTask();
        await stream.BlockedReadStarted.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => readTask.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task MsgPackStreamReader_Rejects_Overly_Large_Array_Length()
    {
        var exception = await ReadProtocolErrorAsync(new byte[] { 0xDD, 0x7F, 0xFF, 0xFF, 0xFF });
        Assert.Contains("array length", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("maximum", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MsgPackStreamReader_Rejects_Overly_Large_Map_Length()
    {
        var exception = await ReadProtocolErrorAsync(new byte[] { 0xDF, 0x7F, 0xFF, 0xFF, 0xFF });
        Assert.Contains("map length", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("maximum", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MsgPackStreamReader_Rejects_Overly_Large_String_Length()
    {
        var exception = await ReadProtocolErrorAsync(new byte[] { 0xDB, 0x7F, 0xFF, 0xFF, 0xFF });
        Assert.Contains("string length", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("maximum", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MsgPackStreamReader_Rejects_Overly_Large_Binary_Length()
    {
        var exception = await ReadProtocolErrorAsync(new byte[] { 0xC6, 0x7F, 0xFF, 0xFF, 0xFF });
        Assert.Contains("binary length", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("maximum", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MsgPackStreamReader_Rejects_Too_Deep_Nesting()
    {
        var bytes = Enumerable.Repeat((byte)0x91, 10).ToArray();
        var limits = new MsgPackReaderLimits { MaxDepth = 4 };
        var exception = await ReadProtocolErrorAsync(bytes, limits);
        Assert.Contains("nesting depth", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4", exception.Message);
    }

    [Fact]
    public async Task MsgPackStreamReader_Enforces_Total_Element_And_Byte_Budgets()
    {
        var elementLimits = new MsgPackReaderLimits
        {
            MaxArrayElements = 8,
            MaxTotalElements = 3
        };
        var elementException = await ReadProtocolErrorAsync(new byte[] { 0x94 }, elementLimits);
        Assert.Contains("budget", elementException.Message, StringComparison.OrdinalIgnoreCase);

        var byteLimits = new MsgPackReaderLimits
        {
            MaxStringBytes = 8,
            MaxTotalBytes = 3
        };
        var byteException = await ReadProtocolErrorAsync(new byte[] { 0xA5 }, byteLimits);
        Assert.Contains("budget", byteException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsgPackReaderLimits_Defaults_Are_Generous()
    {
        var limits = MsgPackReaderLimits.Default;
        Assert.True(limits.MaxDepth >= 32);
        Assert.True(limits.MaxArrayElements >= 1024);
        Assert.True(limits.MaxMapEntries >= 1024);
        Assert.True(limits.MaxStringBytes >= 64 * 1024);
        Assert.True(limits.MaxBinaryBytes >= 64 * 1024);
        Assert.True(limits.MaxTotalElements >= limits.MaxArrayElements);
        Assert.True(limits.MaxTotalBytes >= limits.MaxStringBytes);
    }

    [Fact]
    public async Task BridgeMsgPack_RoundTrips_Typed_String_Keyed_Dictionaries()
    {
        var values = new object?[]
        {
            new Dictionary<string, string> { ["name"] = "Meadow", ["mode"] = "unoq" },
            new Dictionary<string, int> { ["count"] = 3, ["pin"] = 13 },
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string> { ["ro"] = "yes" }),
            new TestStringMap(new Dictionary<string, int> { ["alpha"] = 1, ["beta"] = 2 }),
            new List<KeyValuePair<string, int>> { new("a", 1), new("b", 2) }
        };

        var decoded = (await DecodeAsync(BridgeMsgPack.Serialize(values))).AsArray();

        var stringMap = Assert.IsType<Dictionary<string, object?>>(decoded[0]);
        Assert.Equal("Meadow", stringMap["name"].AsString());
        Assert.Equal("unoq", stringMap["mode"].AsString());

        var intMap = Assert.IsType<Dictionary<string, object?>>(decoded[1]);
        Assert.Equal(3, intMap["count"].AsInt32());
        Assert.Equal(13, intMap["pin"].AsInt32());

        var readOnlyMap = Assert.IsType<Dictionary<string, object?>>(decoded[2]);
        Assert.Equal("yes", readOnlyMap["ro"].AsString());

        var customMap = Assert.IsType<Dictionary<string, object?>>(decoded[3]);
        Assert.Equal(1, customMap["alpha"].AsInt32());
        Assert.Equal(2, customMap["beta"].AsInt32());

        var pairMap = Assert.IsType<Dictionary<string, object?>>(decoded[4]);
        Assert.Equal(1, pairMap["a"].AsInt32());
        Assert.Equal(2, pairMap["b"].AsInt32());
    }

    [Fact]
    public void BridgeMsgPack_Rejects_NonString_Map_Keys()
    {
        var dictionaryException = Assert.Throws<NotSupportedException>(() =>
            BridgeMsgPack.Serialize(new Dictionary<int, string> { [1] = "one" }));
        Assert.Contains("string", dictionaryException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("key", dictionaryException.Message, StringComparison.OrdinalIgnoreCase);

        var pairException = Assert.Throws<NotSupportedException>(() =>
            BridgeMsgPack.Serialize(new List<KeyValuePair<int, string>> { new(1, "one") }));
        Assert.Contains("string", pairException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("key", pairException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BridgeMsgPackValueExtensions_AsInt64_Rejects_NonFinite_OutOfRange_And_Fractional_FloatingPoint()
    {
        Assert.Equal(42, (42.0).AsInt64());
        Assert.Equal(-42, (-42.0).AsInt64());
        Assert.Equal(3, (3.0f).AsInt64());
        Assert.Equal(long.MinValue, ((double)long.MinValue).AsInt64());
        Assert.Equal(9007199254740992L, (9007199254740992.0).AsInt64());

        Assert.Throws<BridgeProtocolException>(() => double.PositiveInfinity.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => double.NegativeInfinity.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => double.NaN.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => (1e30).AsInt64());
        Assert.Throws<BridgeProtocolException>(() => (-1e30).AsInt64());
        Assert.Throws<BridgeProtocolException>(() => ((double)long.MaxValue).AsInt64());
        Assert.Throws<BridgeProtocolException>(() => (2.5).AsInt64());

        Assert.Throws<BridgeProtocolException>(() => float.PositiveInfinity.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => float.NegativeInfinity.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => float.NaN.AsInt64());
        Assert.Throws<BridgeProtocolException>(() => (1e30f).AsInt64());
        Assert.Throws<BridgeProtocolException>(() => ((float)long.MaxValue).AsInt64());
        Assert.Throws<BridgeProtocolException>(() => (2.5f).AsInt64());
    }

    private static async Task<BridgeProtocolException> ReadProtocolErrorAsync(byte[] bytes, MsgPackReaderLimits? limits = null)
    {
        using var stream = new MemoryStream(bytes);
        var reader = limits == null ? new MsgPackStreamReader(stream) : new MsgPackStreamReader(stream, limits);
        return await Assert.ThrowsAsync<BridgeProtocolException>(async () =>
        {
            await reader.ReadValueAsync();
        });
    }

    private static async Task<object?> DecodeAsync(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var reader = new MsgPackStreamReader(stream);
        return await reader.ReadValueAsync();
    }

    private sealed class TrackingBridgeTransport : IBridgeTransport
    {
        private readonly Stream _stream;
        private int _disposed;

        public TrackingBridgeTransport(Stream stream)
        {
            _stream = stream;
        }

        public Stream Stream => _stream;

        public bool IsDisposed => Volatile.Read(ref _disposed) == 1;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _stream.Dispose();
            }
            return default;
        }
    }

    private sealed class TestStringMap : IReadOnlyDictionary<string, int>
    {
        private readonly Dictionary<string, int> _inner;

        public TestStringMap(Dictionary<string, int> inner)
        {
            _inner = inner;
        }

        public int this[string key] => _inner[key];

        public IEnumerable<string> Keys => _inner.Keys;

        public IEnumerable<int> Values => _inner.Values;

        public int Count => _inner.Count;

        public bool ContainsKey(string key) => _inner.ContainsKey(key);

        public bool TryGetValue(string key, out int value) => _inner.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, int>> GetEnumerator() => _inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private abstract class TestStreamBase : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("ReadAsync is not implemented.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException("WriteAsync is not implemented.");
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class BlockingWriteStream : TestStreamBase
    {
        private readonly TaskCompletionSource _firstWriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseFirstWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writeCount;

        public Task FirstWriteStarted => _firstWriteStarted.Task;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _writeCount) == 1)
            {
                _firstWriteStarted.TrySetResult();
                await _releaseFirstWrite.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private sealed class PartialReadThenBlockingStream : TestStreamBase
    {
        private readonly byte[] _prefix;
        private readonly TaskCompletionSource _blockedReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _readCount;

        public PartialReadThenBlockingStream(byte[] prefix)
        {
            _prefix = prefix;
        }

        public Task BlockedReadStarted => _blockedReadStarted.Task;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _readCount) == 1)
            {
                var count = Math.Min(buffer.Length, _prefix.Length);
                _prefix.AsSpan(0, count).CopyTo(buffer.Span);
                return count;
            }

            _blockedReadStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }
}
