using Meadow.Bridge;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoRouterClientTests
{
    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout);
    }

    [Fact]
    public async Task CallAsync_Sends_Request_And_Correlates_Response()
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        object?[]? receivedParameters = null;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedParameters = parameters;
            return Task.FromResult<object?>(new object?[] { 42, true, "ok" });
        });

        await using var client = CreateClient(endpoint);
        var result = await client.CallAsync("meadow/unoq/v1/echo", new object?[] { 7, "value", new byte[] { 1, 2, 3 } });

        Assert.Equal("meadow/unoq/v1/echo", receivedMethod);
        Assert.NotNull(receivedParameters);
        Assert.Equal(7, receivedParameters![0].AsInt32());
        Assert.Equal("value", receivedParameters[1].AsString());
        Assert.Equal(new byte[] { 1, 2, 3 }, receivedParameters[2].AsBytes());

        var array = result.AsArray();
        Assert.Equal(42, array[0].AsInt32());
        Assert.True(array[1].AsBoolean());
        Assert.Equal("ok", array[2].AsString());
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task CallAsync_Throws_BridgeRpcException_For_Missing_Method()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            throw new BridgeRpcException(BridgeRpcException.MethodNotAvailableCode, $"method {method} not available");
        });

        await using var client = CreateClient(endpoint);
        var exception = await Assert.ThrowsAsync<BridgeRpcException>(() =>
            client.CallAsync("meadow/unoq/v1/missing"));

        Assert.Equal(BridgeRpcException.MethodNotAvailableCode, exception.Code);
        Assert.True(exception.IsMethodNotAvailable);
        Assert.Contains("meadow/unoq/v1/missing", exception.Message);
        Assert.Contains("not available", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallAsync_Throws_BridgeTimeoutException_When_No_Response_Arrives()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((id, method, parameters) => never.Task);

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromMilliseconds(100));
        var exception = await Assert.ThrowsAsync<BridgeTimeoutException>(() =>
            client.CallAsync("meadow/unoq/v1/slow"));

        Assert.Contains("slow", exception.Message);
        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallAsync_Honors_Caller_Cancellation()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((id, method, parameters) => never.Task);

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.CallAsync("meadow/unoq/v1/cancel", timeout: TimeSpan.FromSeconds(5), cancellationToken: cancellation.Token));

        Assert.IsNotType<BridgeTimeoutException>(exception);
    }

    [Fact]
    public async Task CallAsync_Supports_Concurrent_Callers_With_Out_Of_Order_Responses()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder(async (id, method, parameters) =>
        {
            var delayMs = parameters[0].AsInt32();
            await Task.Delay(delayMs).ConfigureAwait(false);
            return parameters[1];
        });

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var calls = Enumerable.Range(0, 12)
            .Select(i => client.CallAsync(
                "meadow/unoq/v1/concurrent",
                new object?[] { (12 - i) * 10, $"call-{i}" }))
            .ToArray();

        var results = await Task.WhenAll(calls);

        for (var i = 0; i < results.Length; i++)
        {
            Assert.Equal($"call-{i}", results[i].AsString());
        }
    }

    [Fact]
    public async Task CallAsync_Throws_BridgeTransportException_When_Router_Socket_Is_Missing()
    {
        var missingSocket = Path.Combine(
            Path.GetTempPath(),
            $"meadow-bridge-missing-{Guid.NewGuid():N}.sock");

        await using var client = new ArduinoRouterClient(missingSocket, TimeSpan.FromSeconds(2));

        var exception = await Assert.ThrowsAsync<BridgeTransportException>(() =>
            client.CallAsync("meadow/unoq/v1/echo"));

        Assert.Contains(missingSocket, exception.Message);
        Assert.Contains("arduino-router", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ttyHS1", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallAsync_Reconnects_After_Router_Disconnect()
    {
        var endpoints = new List<MockBridgeEndpoint>();
        var connectionCount = 0;

        ArduinoRouterClient client = new(_ =>
        {
            var endpoint = new MockBridgeEndpoint();
            endpoints.Add(endpoint);
            var index = Interlocked.Increment(ref connectionCount);
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>($"connection-{index}"));
            return ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport());
        }, TimeSpan.FromSeconds(5));

        try
        {
            var first = await client.CallAsync("meadow/unoq/v1/echo");
            Assert.Equal("connection-1", first.AsString());
            Assert.Single(endpoints);

            await endpoints[0].DisposeAsync();
            await WaitUntilAsync(() => !client.IsConnected, TimeSpan.FromSeconds(2));

            var second = await client.CallAsync("meadow/unoq/v1/echo");
            Assert.Equal("connection-2", second.AsString());
            Assert.Equal(2, endpoints.Count);
            Assert.Equal(2, connectionCount);
        }
        finally
        {
            await client.DisposeAsync();
            foreach (var endpoint in endpoints)
            {
                await endpoint.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Pending_Call_Fails_When_Router_Disconnects()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/inflight");

        // Read the request on the mock router side so we know the call is in flight.
        var request = await endpoint.ReadRequestAsync();
        Assert.Equal("meadow/unoq/v1/inflight", request[2].AsString());

        await endpoint.DisposeAsync();

        var exception = await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        Assert.Contains("closed", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallAsync_Throws_BridgeProtocolException_For_Malformed_MessagePack()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/malformed");
        var request = await endpoint.ReadRequestAsync();
        Assert.Equal(0, request[0].AsInt32());

        await endpoint.WriteRawAsync(new byte[] { 0xC1 });

        await Assert.ThrowsAsync<BridgeProtocolException>(() => call);
    }

    [Fact]
    public async Task CallAsync_Throws_BridgeProtocolException_For_Malformed_Response_Shape()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/malformed-shape");
        var request = await endpoint.ReadRequestAsync();
        var messageId = (uint)request[1].AsInt64();

        await endpoint.WriteRawAsync(BridgeMsgPack.Serialize(new object?[] { (byte)1, messageId }));

        await Assert.ThrowsAsync<BridgeProtocolException>(() => call);
    }

    [Fact]
    public async Task CallAsync_Ignores_Unknown_Response_Ids()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var call = client.CallAsync("meadow/unoq/v1/echo");
        var request = await endpoint.ReadRequestAsync();
        var messageId = (uint)request[1].AsInt64();

        await endpoint.WriteResponseAsync(messageId + 100, "wrong-id");
        await endpoint.WriteResponseAsync(messageId, "right-id");

        var result = await call;
        Assert.Equal("right-id", result.AsString());
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task CallAsync_Handles_Notification_Before_Response()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromSeconds(5));

        var notificationCompletion = new TaskCompletionSource<BridgeNotification>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.NotificationReceived += (_, n) => notificationCompletion.TrySetResult(n);

        var call = client.CallAsync("meadow/unoq/v1/echo");
        var request = await endpoint.ReadRequestAsync();
        var messageId = (uint)request[1].AsInt64();

        var notifyBytes = BridgeMsgPack.Serialize(new object?[]
        {
            (byte)2,
            "meadow/unoq/v1/event",
            new object?[] { 5, "payload" }
        });
        await endpoint.WriteRawAsync(notifyBytes);
        await endpoint.WriteResponseAsync(messageId, "done");

        var result = await call;
        Assert.Equal("done", result.AsString());
        var notification = await notificationCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("meadow/unoq/v1/event", notification.Method);
        Assert.Equal(2, notification.Parameters.Count);
        Assert.Equal(5, notification.Parameters[0].AsInt32());
        Assert.Equal("payload", notification.Parameters[1].AsString());
    }

    [Fact]
    public async Task CallAsync_After_Dispose_Throws_ObjectDisposedException()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>("ok"));
        var client = CreateClient(endpoint);

        Assert.Equal("ok", (await client.CallAsync("meadow/unoq/v1/echo")).AsString());
        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CallAsync("meadow/unoq/v1/echo"));
    }

    [Fact]
    public async Task Call_Rejects_Empty_Method_And_Invalid_Timeout()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint);

        await Assert.ThrowsAsync<ArgumentException>(() => client.CallAsync(" "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.CallAsync("meadow/unoq/v1/echo", timeout: TimeSpan.Zero));
    }

    [Fact]
    public async Task BridgeMsgPack_RoundTrips_Supported_Values()
    {
        var value = new object?[]
        {
            null,
            true,
            false,
            "hello",
            new string('x', 40),
            -1,
            127,
            128,
            1000,
            100000,
            -100000,
            long.MaxValue,
            3.5f,
            2.25d,
            new byte[] { 0, 1, 255 },
            new Dictionary<string, object?> { ["key"] = "value" }
        };

        var bytes = BridgeMsgPack.Serialize(value);
        using var stream = new MemoryStream(bytes);
        var reader = new MsgPackStreamReader(stream);
        var decoded = (await reader.ReadValueAsync()).AsArray();

        Assert.Null(decoded[0]);
        Assert.True(decoded[1].AsBoolean());
        Assert.False(decoded[2].AsBoolean());
        Assert.Equal("hello", decoded[3].AsString());
        Assert.Equal(new string('x', 40), decoded[4].AsString());
        Assert.Equal(-1, decoded[5].AsInt32());
        Assert.Equal(127, decoded[6].AsInt32());
        Assert.Equal(128, decoded[7].AsInt32());
        Assert.Equal(1000, decoded[8].AsInt32());
        Assert.Equal(100000, decoded[9].AsInt32());
        Assert.Equal(-100000, decoded[10].AsInt32());
        Assert.Equal(long.MaxValue, decoded[11].AsInt64());
        Assert.Equal(3.5f, Assert.IsType<float>(decoded[12]));
        Assert.Equal(2.25d, Assert.IsType<double>(decoded[13]));
        Assert.Equal(new byte[] { 0, 1, 255 }, decoded[14].AsBytes());
        var map = Assert.IsType<Dictionary<string, object?>>(decoded[15]);
        Assert.Equal("value", map["key"].AsString());
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("Condition was not met within the expected time.");
            }
            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
