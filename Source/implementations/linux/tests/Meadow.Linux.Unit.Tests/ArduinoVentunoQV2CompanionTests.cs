using Meadow;
using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQV2CompanionTests
{
    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    private static async Task WaitForDisconnectRequestAsync(MockBridgeEndpoint endpoint, string expectedMethod)
    {
        var request = await endpoint.ReadRequestAsync();
        Assert.Equal(expectedMethod, request[2].AsString());
    }

    [Fact]
    public void V2_Protocol_Constants_Match_Companion_Contract()
    {
        Assert.Equal("meadow/ventunoq/v1/dac/write", ArduinoVentunoQCompanion.DacWriteMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/configure", ArduinoVentunoQCompanion.UartConfigureMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/write", ArduinoVentunoQCompanion.UartWriteMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/read", ArduinoVentunoQCompanion.UartReadMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/available", ArduinoVentunoQCompanion.UartAvailableMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/clear", ArduinoVentunoQCompanion.UartClearMethod);
        Assert.Equal("meadow/ventunoq/v1/uart/close", ArduinoVentunoQCompanion.UartCloseMethod);
        Assert.Equal("meadow/ventunoq/v1/mcled/write", ArduinoVentunoQCompanion.McLedWriteMethod);
        Assert.Equal("meadow/ventunoq/v1/matrix/grayscale-bits", ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod);
        Assert.Equal("meadow/ventunoq/v1/matrix/grayscale-frame", ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod);

        Assert.Equal(1010, ArduinoVentunoQCompanion.DacErrorCode);
        Assert.Equal(1011, ArduinoVentunoQCompanion.UartErrorCode);
        Assert.Equal(1012, ArduinoVentunoQCompanion.McLedErrorCode);
        Assert.Equal(12, ArduinoVentunoQCompanion.DacResolutionBits);
        Assert.Equal(4095, ArduinoVentunoQCompanion.DacMaxRawValue);
        Assert.Equal(3.3, ArduinoVentunoQCompanion.DacNominalReferenceVoltage);
        Assert.Equal(14, ArduinoVentunoQCompanion.Dac0LogicalPin);
        Assert.Equal(15, ArduinoVentunoQCompanion.Dac1LogicalPin);
        Assert.Equal(4, ArduinoVentunoQCompanion.McRgbLedCount);
        Assert.Equal(3, ArduinoVentunoQCompanion.McRgbLedChannelsPerGroup);
        Assert.Equal(64, ArduinoVentunoQCompanion.UartMaxChunkBytes);
        Assert.Equal(4_000_000, ArduinoVentunoQCompanion.UartMaxBaudRate);
        Assert.Equal(104, ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes);
        Assert.Equal(3, ArduinoVentunoQCompanion.MatrixGrayscaleMaxBits);
        Assert.Equal(7, ArduinoVentunoQCompanion.MatrixGrayscaleMaxLevel);
    }

    [Fact]
    public void Dac_Conversion_Boundaries_And_Rounding()
    {
        Assert.Equal(0d, ArduinoVentunoQCompanion.DacRawToVoltage(0));
        Assert.Equal(0d, ArduinoVentunoQCompanion.DacRawToVoltage(0, 5.0));
        Assert.Equal(5.0, ArduinoVentunoQCompanion.DacRawToVoltage(4095, 5.0));
        Assert.InRange(Math.Abs(ArduinoVentunoQCompanion.DacRawToVoltage(4095) - 3.3), 0d, 1e-12);
        Assert.InRange(
            Math.Abs(ArduinoVentunoQCompanion.DacRawToVoltage(2048) - (2048d / 4095d * 3.3)),
            0d,
            1e-12);

        Assert.Equal(0, ArduinoVentunoQCompanion.DacVoltageToRaw(0));
        Assert.Equal(4095, ArduinoVentunoQCompanion.DacVoltageToRaw(3.3));
        Assert.Equal(2048, ArduinoVentunoQCompanion.DacVoltageToRaw(1.65));
        Assert.Equal(2048, ArduinoVentunoQCompanion.DacVoltageToRaw(2.5, 5.0));
        Assert.Equal(4095, ArduinoVentunoQCompanion.DacVoltageToRaw(5.0, 5.0));
        Assert.Equal(1, ArduinoVentunoQCompanion.DacVoltageToRaw(0.5, 4095.0));
        Assert.Equal(3, ArduinoVentunoQCompanion.DacVoltageToRaw(2.5, 4095.0));
        Assert.Equal(2, ArduinoVentunoQCompanion.DacVoltageToRaw(1.5, 4095.0));
    }

    [Fact]
    public void Dac_Conversion_Rejects_Invalid_Values()
    {
        var rawLow = Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacRawToVoltage(-1));
        Assert.Equal("rawValue", rawLow.ParamName);
        var rawHigh = Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacRawToVoltage(4096));
        Assert.Equal("rawValue", rawHigh.ParamName);

        var refZero = Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacRawToVoltage(0, 0d));
        Assert.Equal("referenceVoltage", refZero.ParamName);
        var refNegative = Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(0d, -1d));
        Assert.Equal("referenceVoltage", refNegative.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(0d, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(0d, double.PositiveInfinity));

        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(-0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(3.3001));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArduinoVentunoQCompanion.DacVoltageToRaw(double.PositiveInfinity));
    }

    [Fact]
    public async Task DacWriteAsync_Sends_LogicalPin_And_Raw_Value()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.DacWriteAsync(ArduinoVentunoQCompanion.Dac0LogicalPin, 0);
        await companion.DacWriteAsync(ArduinoVentunoQCompanion.Dac1LogicalPin, ArduinoVentunoQCompanion.DacMaxRawValue);

        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.Equal(ArduinoVentunoQCompanion.DacWriteMethod, request.Method));
        Assert.Equal(ArduinoVentunoQCompanion.Dac0LogicalPin, requests[0].Parameters[0].AsInt32());
        Assert.Equal(0, requests[0].Parameters[1].AsInt32());
        Assert.Equal(ArduinoVentunoQCompanion.Dac1LogicalPin, requests[1].Parameters[0].AsInt32());
        Assert.Equal(ArduinoVentunoQCompanion.DacMaxRawValue, requests[1].Parameters[1].AsInt32());
    }

    [Fact]
    public async Task DacWriteVoltageAsync_Converts_And_Sends_Raw_Value_And_Sync_Wrappers_Work()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.DacWriteVoltageAsync(ArduinoVentunoQCompanion.Dac0LogicalPin, 1.65);
        await companion.DacWriteVoltageAsync(ArduinoVentunoQCompanion.Dac1LogicalPin, 2.5, 5.0);
        companion.DacWrite(ArduinoVentunoQCompanion.Dac0LogicalPin, 1234);
        companion.DacWriteVoltage(ArduinoVentunoQCompanion.Dac1LogicalPin, 0.0);

        Assert.Equal(4, requests.Count);
        Assert.Equal(2048, requests[0].Parameters[1].AsInt32());
        Assert.Equal(2048, requests[1].Parameters[1].AsInt32());
        Assert.Equal(1234, requests[2].Parameters[1].AsInt32());
        Assert.Equal(0, requests[3].Parameters[1].AsInt32());
    }

    [Fact]
    public async Task DacWriteAsync_Validates_Pin_And_Raw_Value_Locally_Without_Connecting()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        var badPinLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteAsync(13, 0));
        Assert.Equal("pin", badPinLow.ParamName);
        var badPinHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteAsync(16, 0));
        Assert.Equal("pin", badPinHigh.ParamName);

        var badRawLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteAsync(14, -1));
        Assert.Equal("rawValue", badRawLow.ParamName);
        var badRawHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteAsync(15, 4096));
        Assert.Equal("rawValue", badRawHigh.ParamName);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteVoltageAsync(13, 1.0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DacWriteVoltageAsync(14, -0.1));
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task DacWriteAsync_Propagates_Rpc_Error_Timeout_And_Disconnect()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.DacErrorCode, "dac write failed")));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.DacWriteAsync(14, 100));
            Assert.Equal(ArduinoVentunoQCompanion.DacErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.DacWriteMethod, error.Method);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) => never.Task);
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);

            var timeout = await Assert.ThrowsAsync<BridgeTimeoutException>(() => companion.DacWriteAsync(14, 100));
            Assert.Contains("dac/write", timeout.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var call = companion.DacWriteAsync(14, 100);
            await WaitForDisconnectRequestAsync(endpoint, ArduinoVentunoQCompanion.DacWriteMethod);
            await endpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }
    }

    [Fact]
    public async Task UartConfigureAsync_Maps_Framing_And_Validates_Locally()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.UartConfigureAsync(115200, 8, Parity.Even, StopBits.Two);
        await companion.UartConfigureAsync(9600, 7, Parity.Odd, StopBits.One);
        companion.UartConfigure(4_000_000, 5, Parity.None, StopBits.Two);

        Assert.Equal(3, requests.Count);
        Assert.All(requests, request => Assert.Equal(ArduinoVentunoQCompanion.UartConfigureMethod, request.Method));
        Assert.Equal(new[] { 115200, 8, (int)Parity.Even, (int)StopBits.Two }, requests[0].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 9600, 7, (int)Parity.Odd, (int)StopBits.One }, requests[1].Parameters.Select(p => p.AsInt32()).ToArray());
        Assert.Equal(new[] { 4_000_000, 5, (int)Parity.None, (int)StopBits.Two }, requests[2].Parameters.Select(p => p.AsInt32()).ToArray());

        await using var emptyEndpoint = new MockBridgeEndpoint();
        await using var emptyClient = CreateClient(emptyEndpoint);
        var validating = new ArduinoVentunoQCompanion(emptyClient);
        var invalid = new (int Baud, int DataBits, Parity Parity, StopBits StopBits, string Param)[]
        {
            (0, 8, Parity.None, StopBits.One, "baudRate"),
            (4_000_001, 8, Parity.None, StopBits.One, "baudRate"),
            (9600, 4, Parity.None, StopBits.One, "dataBits"),
            (9600, 9, Parity.None, StopBits.One, "dataBits"),
            (9600, 8, (Parity)99, StopBits.One, "parity"),
            (9600, 8, Parity.None, StopBits.None, "stopBits"),
            (9600, 8, Parity.None, StopBits.OnePointFive, "stopBits"),
        };

        foreach (var item in invalid)
        {
            var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                validating.UartConfigureAsync(item.Baud, item.DataBits, item.Parity, item.StopBits));
            Assert.Equal(item.Param, exception.ParamName);
        }

        Assert.False(emptyClient.IsConnected);
    }

    [Fact]
    public async Task UartWriteAsync_Empty_Payload_Issues_One_Empty_Call()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(0);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        var written = await companion.UartWriteAsync(ReadOnlyMemory<byte>.Empty);

        Assert.Equal(0, written);
        var request = Assert.Single(requests);
        Assert.Equal(ArduinoVentunoQCompanion.UartWriteMethod, request.Method);
        Assert.Empty(Assert.IsType<byte[]>(request.Parameters[0]));
    }

    [Fact]
    public async Task UartWriteAsync_Chunks_Payloads_Into_64_Byte_Requests_And_Returns_Total()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var chunks = new List<byte[]>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            var chunk = Assert.IsType<byte[]>(parameters[0]);
            lock (chunks)
            {
                chunks.Add(chunk);
            }

            return Task.FromResult<object?>(chunk.Length);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var payload = Enumerable.Range(0, 130).Select(i => (byte)(i % 251)).ToArray();

        var written = await companion.UartWriteAsync(payload);

        Assert.Equal(130, written);
        Assert.Equal(new[] { 64, 64, 2 }, chunks.Select(c => c.Length).ToArray());
        Assert.Equal(payload, chunks.SelectMany(c => c).ToArray());
    }

    [Fact]
    public async Task UartWriteAsync_Rejects_Mismatched_Byte_Counts()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(1));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var emptyException = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
                companion.UartWriteAsync(ReadOnlyMemory<byte>.Empty));
            Assert.Contains(ArduinoVentunoQCompanion.UartWriteMethod, emptyException.Message);
            Assert.Contains("reported 1 bytes written", emptyException.Message);
            Assert.Contains("expected 0 bytes", emptyException.Message);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(9));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
                companion.UartWriteAsync(new byte[10]));
            Assert.Contains(ArduinoVentunoQCompanion.UartWriteMethod, exception.Message);
            Assert.Contains("reported 9 bytes", exception.Message);
            Assert.Contains("expected 10 bytes", exception.Message);
            Assert.Contains("offset 0", exception.Message);
        }
    }

    [Fact]
    public async Task UartWriteAsync_Propagates_Rpc_Error_Timeout_Disconnect_And_Sync_Returns_Count()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart write failed")));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.UartWriteAsync(new byte[] { 1 }));
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartWriteMethod, error.Method);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) => never.Task);
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);

            await Assert.ThrowsAsync<BridgeTimeoutException>(() =>
                companion.UartWriteAsync(new byte[] { 1, 2, 3 }));
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var call = companion.UartWriteAsync(new byte[] { 1 });
            await WaitForDisconnectRequestAsync(endpoint, ArduinoVentunoQCompanion.UartWriteMethod);
            await endpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromResult<object?>(Assert.IsType<byte[]>(parameters[0]).Length));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            Assert.Equal(3, companion.UartWrite(new byte[] { 1, 2, 3 }));
        }
    }

    [Fact]
    public async Task UartReadAsync_Chunks_Large_Requests_And_Stops_On_Short_Or_Empty()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            var requestedLengths = new List<int>();
            byte nextValue = 1;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                var requested = parameters[0].AsInt32();
                lock (requestedLengths)
                {
                    requestedLengths.Add(requested);
                }

                var response = new byte[requested];
                for (var i = 0; i < response.Length; i++)
                {
                    response[i] = nextValue++;
                }

                return Task.FromResult<object?>(response);
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var result = await companion.UartReadAsync(130);

            Assert.Equal(new[] { 64, 64, 2 }, requestedLengths);
            Assert.Equal(130, result.Length);
            Assert.Equal(Enumerable.Range(1, 130).Select(i => (byte)i).ToArray(), result);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var calls = 0;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                calls++;
                return Task.FromResult<object?>(new byte[10]);
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var result = await companion.UartReadAsync(130);
            Assert.Equal(10, result.Length);
            Assert.Equal(1, calls);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var calls = 0;
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                calls++;
                return Task.FromResult<object?>(Array.Empty<byte>());
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var result = await companion.UartReadAsync(10);
            Assert.Empty(result);
            Assert.Equal(1, calls);
        }
    }

    [Fact]
    public async Task UartReadAsync_Zero_Length_Reads_Once_And_Rejects_Invalid_Responses()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            var requests = new List<object?[]>();
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                requests.Add(parameters.ToArray());
                return Task.FromResult<object?>(Array.Empty<byte>());
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var result = await companion.UartReadAsync(0);
            Assert.Empty(result);
            var request = Assert.Single(requests);
            Assert.Equal(0, request[0].AsInt32());
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[] { 1 }));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.UartReadAsync(0));
            Assert.Contains("requested length of 0", exception.Message);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[11]));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.UartReadAsync(10));
            Assert.Contains("returned 11 bytes", exception.Message);
            Assert.Contains("requested chunk of 10 bytes", exception.Message);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.UartReadAsync(-1));
            Assert.Equal("length", exception.ParamName);
            Assert.False(client.IsConnected);
        }
    }

    [Fact]
    public async Task UartReadAsync_Propagates_Rpc_Timeout_And_Disconnect_And_Sync_Wrapper_Works()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart read failed")));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.UartReadAsync(1));
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartReadMethod, error.Method);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) => never.Task);
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);

            await Assert.ThrowsAsync<BridgeTimeoutException>(() => companion.UartReadAsync(1));
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var call = companion.UartReadAsync(1);
            await WaitForDisconnectRequestAsync(endpoint, ArduinoVentunoQCompanion.UartReadMethod);
            await endpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[] { 7, 8 }));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            Assert.Equal(new byte[] { 7, 8 }, companion.UartRead(2));
        }
    }

    [Fact]
    public async Task UartAvailableClearClose_Exchange_And_Validate_Results()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return method switch
            {
                ArduinoVentunoQCompanion.UartAvailableMethod => Task.FromResult<object?>(5),
                _ => Task.FromResult<object?>(true)
            };
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        Assert.Equal(5, await companion.UartAvailableAsync());
        await companion.UartClearAsync();
        await companion.UartCloseAsync();

        Assert.Equal(3, requests.Count);
        Assert.Equal(ArduinoVentunoQCompanion.UartAvailableMethod, requests[0].Method);
        Assert.Empty(requests[0].Parameters);
        Assert.Equal(ArduinoVentunoQCompanion.UartClearMethod, requests[1].Method);
        Assert.Empty(requests[1].Parameters);
        Assert.Equal(ArduinoVentunoQCompanion.UartCloseMethod, requests[2].Method);
        Assert.Empty(requests[2].Parameters);

        await using (var negativeEndpoint = new MockBridgeEndpoint())
        {
            negativeEndpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(-1));
            await using var negativeClient = CreateClient(negativeEndpoint);
            var negativeCompanion = new ArduinoVentunoQCompanion(negativeClient);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
                negativeCompanion.UartAvailableAsync());
            Assert.Contains("negative byte count -1", exception.Message);
        }

        await using (var falseEndpoint = new MockBridgeEndpoint())
        {
            falseEndpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(false));
            await using var falseClient = CreateClient(falseEndpoint);
            var falseCompanion = new ArduinoVentunoQCompanion(falseClient);

            await Assert.ThrowsAsync<BridgeProtocolException>(() => falseCompanion.UartClearAsync());
            await Assert.ThrowsAsync<BridgeProtocolException>(() => falseCompanion.UartCloseAsync());
        }

        await using (var errorEndpoint = new MockBridgeEndpoint())
        {
            errorEndpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.UartErrorCode, "uart unavailable")));
            await using var errorClient = CreateClient(errorEndpoint);
            var errorCompanion = new ArduinoVentunoQCompanion(errorClient);

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => errorCompanion.UartAvailableAsync());
            Assert.Equal(ArduinoVentunoQCompanion.UartErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.UartAvailableMethod, error.Method);
        }

        await using (var timeoutEndpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            timeoutEndpoint.StartAutoResponder((id, method, parameters) => never.Task);
            await using var timeoutClient = CreateClient(timeoutEndpoint, TimeSpan.FromMilliseconds(100));
            var timeoutCompanion = new ArduinoVentunoQCompanion(timeoutClient);

            await Assert.ThrowsAsync<BridgeTimeoutException>(() => timeoutCompanion.UartAvailableAsync());
        }

        await using (var disconnectEndpoint = new MockBridgeEndpoint())
        {
            await using var disconnectClient = CreateClient(disconnectEndpoint);
            var disconnectCompanion = new ArduinoVentunoQCompanion(disconnectClient);
            var call = disconnectCompanion.UartAvailableAsync();
            await WaitForDisconnectRequestAsync(disconnectEndpoint, ArduinoVentunoQCompanion.UartAvailableMethod);
            await disconnectEndpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }

        await using (var syncEndpoint = new MockBridgeEndpoint())
        {
            syncEndpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.UartAvailableMethod
                    ? Task.FromResult<object?>(3)
                    : Task.FromResult<object?>(true));
            await using var syncClient = CreateClient(syncEndpoint);
            var syncCompanion = new ArduinoVentunoQCompanion(syncClient);

            Assert.Equal(3, syncCompanion.UartAvailable());
            syncCompanion.UartClear();
            syncCompanion.UartClose();
        }
    }

    [Fact]
    public async Task McLedWriteAsync_Sends_Channel_State_And_Validates_Locally()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.McLedWriteAsync(0, 0, true);
        await companion.McLedWriteAsync(3, 2, false);
        companion.McLedWrite(1, 1, true);

        Assert.Equal(3, requests.Count);
        Assert.All(requests, request => Assert.Equal(ArduinoVentunoQCompanion.McLedWriteMethod, request.Method));
        Assert.Equal(0, requests[0].Parameters[0].AsInt32());
        Assert.Equal(0, requests[0].Parameters[1].AsInt32());
        Assert.True(requests[0].Parameters[2].AsBoolean());
        Assert.Equal(3, requests[1].Parameters[0].AsInt32());
        Assert.Equal(2, requests[1].Parameters[1].AsInt32());
        Assert.False(requests[1].Parameters[2].AsBoolean());
        Assert.Equal(1, requests[2].Parameters[0].AsInt32());
        Assert.Equal(1, requests[2].Parameters[1].AsInt32());
        Assert.True(requests[2].Parameters[2].AsBoolean());

        await using var emptyEndpoint = new MockBridgeEndpoint();
        await using var emptyClient = CreateClient(emptyEndpoint);
        var validating = new ArduinoVentunoQCompanion(emptyClient);

        var ledLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => validating.McLedWriteAsync(-1, 0, true));
        Assert.Equal("ledIndex", ledLow.ParamName);
        var ledHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => validating.McLedWriteAsync(4, 0, true));
        Assert.Equal("ledIndex", ledHigh.ParamName);
        var channelLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => validating.McLedWriteAsync(0, -1, true));
        Assert.Equal("channel", channelLow.ParamName);
        var channelHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => validating.McLedWriteAsync(0, 3, true));
        Assert.Equal("channel", channelHigh.ParamName);
        Assert.False(emptyClient.IsConnected);
    }

    [Fact]
    public async Task McLedWriteAsync_Propagates_Rpc_Error_Timeout_Disconnect_And_False_Result()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.McLedErrorCode, "mcled write failed")));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.McLedWriteAsync(0, 0, true));
            Assert.Equal(ArduinoVentunoQCompanion.McLedErrorCode, error.Code);
            Assert.Equal(ArduinoVentunoQCompanion.McLedWriteMethod, error.Method);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) => never.Task);
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);

            await Assert.ThrowsAsync<BridgeTimeoutException>(() => companion.McLedWriteAsync(0, 0, true));
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var call = companion.McLedWriteAsync(0, 0, true);
            await WaitForDisconnectRequestAsync(endpoint, ArduinoVentunoQCompanion.McLedWriteMethod);
            await endpoint.DisposeAsync();

            await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(false));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.McLedWriteAsync(0, 0, true));
            Assert.Contains(ArduinoVentunoQCompanion.McLedWriteMethod, exception.Message);
            Assert.Contains("false", exception.Message);
        }
    }

    [Fact]
    public async Task MatrixGrayscale_Requires_Begun_Matrix_And_Validates_Frames_And_Levels()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters.ToArray()));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);
        var frame = new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes];

        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleConfigureAsync(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleFrameAsync(frame));
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleClearAsync());
        Assert.Empty(requests);

        await companion.MatrixBeginAsync();

        var bitsLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.MatrixGrayscaleConfigureAsync(0));
        Assert.Equal("bits", bitsLow.ParamName);
        var bitsHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.MatrixGrayscaleConfigureAsync(4));
        Assert.Equal("bits", bitsHigh.ParamName);
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleFrameAsync(frame));
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleClearAsync());

        await companion.MatrixGrayscaleConfigureAsync(3);
        Assert.Equal(ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod, requests[1].Method);
        Assert.Equal(3, requests[1].Parameters[0].AsInt32());

        var wrongLength = new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes - 1];
        var lengthError = await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixGrayscaleFrameAsync(wrongLength));
        Assert.Contains("104", lengthError.Message);
        Assert.Contains("103", lengthError.Message);

        var wrongLengthLong = new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes + 1];
        await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixGrayscaleFrameAsync(wrongLengthLong));

        var tooBright = new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes];
        tooBright[17] = 8;
        var levelError = await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixGrayscaleFrameAsync(tooBright));
        Assert.Contains("index 17", levelError.Message);
        Assert.Contains("value 8", levelError.Message);
        Assert.Contains("maximum of 7", levelError.Message);

        var configuredBitsCalls = requests.Count(r => r.Method == ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod);
        Assert.Equal(1, configuredBitsCalls);

        for (var i = 0; i < frame.Length; i++)
        {
            frame[i] = (byte)(i % 8);
        }

        await companion.MatrixGrayscaleFrameAsync(frame);
        Assert.Equal(ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod, requests[^1].Method);
        Assert.Equal(frame, Assert.IsType<byte[]>(requests[^1].Parameters[0]));

        await companion.MatrixGrayscaleClearAsync();
        Assert.Equal(ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod, requests[^1].Method);
        Assert.Equal(new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes], Assert.IsType<byte[]>(requests[^1].Parameters[0]));

        await companion.MatrixEndAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleFrameAsync(frame));
        await companion.MatrixBeginAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleFrameAsync(frame));
        await companion.MatrixGrayscaleConfigureAsync(1);
        var oneBitTooBright = new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes];
        oneBitTooBright[0] = 2;
        await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixGrayscaleFrameAsync(oneBitTooBright));

        await companion.MatrixEndAsync();
        await companion.MatrixBeginAsync();
        await companion.MatrixGrayscaleConfigureAsync(2);
        companion.MatrixGrayscaleFrame(Enumerable.Repeat((byte)3, ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes).ToArray());
        companion.MatrixGrayscaleConfigure(1);
        companion.MatrixGrayscaleClear();
    }

    [Fact]
    public async Task MatrixGrayscale_Resets_Session_On_Error_Code_1006()
    {
        var operations = new (string Name, string ExpectedMethod, Func<ArduinoVentunoQCompanion, Task> Invoke)[]
        {
            ("configure", ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod, async c =>
            {
                await c.MatrixBeginAsync();
                await c.MatrixGrayscaleConfigureAsync(1);
            }),
            ("frame", ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod, async c =>
            {
                await c.MatrixBeginAsync();
                await c.MatrixGrayscaleConfigureAsync(1);
                await c.MatrixGrayscaleFrameAsync(new byte[ArduinoVentunoQCompanion.MatrixGrayscaleFrameBytes]);
            }),
            ("clear", ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod, async c =>
            {
                await c.MatrixBeginAsync();
                await c.MatrixGrayscaleConfigureAsync(1);
                await c.MatrixGrayscaleClearAsync();
            }),
        };

        foreach (var operation in operations)
        {
            await using var endpoint = new MockBridgeEndpoint();
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                if (method == ArduinoVentunoQCompanion.MatrixBeginMethod ||
                    (method == ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod && operation.Name != "configure"))
                {
                    return Task.FromResult<object?>(true);
                }

                if (method == ArduinoVentunoQCompanion.MatrixGrayscaleFrameMethod && operation.Name == "frame")
                {
                    return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.MatrixErrorCode, "matrix not begun"));
                }

                if (method == ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod && operation.Name == "configure")
                {
                    return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.MatrixErrorCode, "matrix not begun"));
                }

                return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.MatrixErrorCode, "matrix not begun"));
            });

            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeRpcException>(() => operation.Invoke(companion));
            Assert.Equal(ArduinoVentunoQCompanion.MatrixErrorCode, exception.Code);
            Assert.Equal(operation.ExpectedMethod, exception.Method);
            await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixGrayscaleConfigureAsync(1));
        }
    }

    [Fact]
    public async Task MatrixGrayscale_Propagates_Rpc_Error_Timeout_Disconnect_And_False_Result()
    {
        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
            {
                if (method == ArduinoVentunoQCompanion.MatrixBeginMethod)
                {
                    return Task.FromResult<object?>(true);
                }

                return Task.FromException<object?>(new BridgeRpcException(ArduinoVentunoQCompanion.DacErrorCode, "grayscale failed"));
            });
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            await companion.MatrixBeginAsync();

            var error = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.MatrixGrayscaleConfigureAsync(2));
            Assert.Equal(ArduinoVentunoQCompanion.DacErrorCode, error.Code);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod ? Task.FromResult<object?>(true) : never.Task);
            await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(100));
            var companion = new ArduinoVentunoQCompanion(client);
            await companion.MatrixBeginAsync();

            await Assert.ThrowsAsync<BridgeTimeoutException>(() => companion.MatrixGrayscaleConfigureAsync(2));
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            var begin = companion.MatrixBeginAsync();
            var beginRequest = await endpoint.ReadRequestAsync();
            Assert.Equal(ArduinoVentunoQCompanion.MatrixBeginMethod, beginRequest[2].AsString());
            await endpoint.DisposeAsync();
            await Assert.ThrowsAsync<BridgeTransportException>(() => begin);
        }

        await using (var endpoint = new MockBridgeEndpoint())
        {
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod
                    ? Task.FromResult<object?>(true)
                    : Task.FromResult<object?>(false));
            await using var client = CreateClient(endpoint);
            var companion = new ArduinoVentunoQCompanion(client);
            await companion.MatrixBeginAsync();

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.MatrixGrayscaleConfigureAsync(2));
            Assert.Contains(ArduinoVentunoQCompanion.MatrixGrayscaleBitsMethod, exception.Message);
            Assert.Contains("false", exception.Message);
        }
    }
}
