using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace M4L.Unit.Tests;

public class ArduinoVentunoQCompanionTests
{
    private static ArduinoRouterClient CreateClient(MockBridgeEndpoint endpoint, TimeSpan? timeout = null)
    {
        return new ArduinoRouterClient(
            _ => ValueTask.FromResult<IBridgeTransport>(endpoint.CreateClientTransport()),
            timeout);
    }

    [Fact]
    public async Task Constructor_Rejects_Null_Client_And_Exposes_Client()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ArduinoVentunoQCompanion(null!));
        Assert.Equal("client", exception.ParamName);

        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint);
        var companion = new ArduinoVentunoQCompanion(client);

        Assert.Same(client, companion.Client);
    }

    [Fact]
    public async Task InfoAsync_Returns_ProtocolVersion_And_Sends_Expected_Request()
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        object?[]? receivedParameters = null;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedParameters = parameters;
            return Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.InfoAsync();

        Assert.Equal(ArduinoVentunoQCompanion.ProtocolVersion, result);
        Assert.Equal(ArduinoVentunoQCompanion.InfoMethod, receivedMethod);
        Assert.Equal("meadow/ventunoq/v1/info", receivedMethod);
        Assert.NotNull(receivedParameters);
        Assert.Empty(receivedParameters!);
    }

    [Fact]
    public async Task InfoAsync_Throws_BridgeProtocolException_When_Protocol_Version_Differs()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>("meadow/ventunoq/v2"));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.InfoAsync());

        Assert.Contains(ArduinoVentunoQCompanion.ProtocolVersion, exception.Message);
        Assert.Contains("meadow/ventunoq/v2", exception.Message);
    }

    [Fact]
    public async Task Digital_Configure_Write_Read_RoundTrip()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            if (method == ArduinoVentunoQCompanion.DigitalReadMethod)
            {
                return Task.FromResult<object?>(parameters[0].AsInt32() == 13);
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.DigitalConfigureAsync(13, ArduinoVentunoQPinMode.Output);
        await companion.DigitalWriteAsync(13, true);
        var high = await companion.DigitalReadAsync(13);
        var low = await companion.DigitalReadAsync(12);

        Assert.True(high);
        Assert.False(low);
        Assert.Equal(4, requests.Count);

        Assert.Equal(ArduinoVentunoQCompanion.DigitalConfigureMethod, requests[0].Method);
        Assert.Equal(2, requests[0].Parameters.Length);
        Assert.Equal(13, requests[0].Parameters[0].AsInt32());
        Assert.Equal((int)ArduinoVentunoQPinMode.Output, requests[0].Parameters[1].AsInt32());

        Assert.Equal(ArduinoVentunoQCompanion.DigitalWriteMethod, requests[1].Method);
        Assert.Equal(2, requests[1].Parameters.Length);
        Assert.Equal(13, requests[1].Parameters[0].AsInt32());
        Assert.True(requests[1].Parameters[1].AsBoolean());

        Assert.Equal(ArduinoVentunoQCompanion.DigitalReadMethod, requests[2].Method);
        Assert.Single(requests[2].Parameters);
        Assert.Equal(13, requests[2].Parameters[0].AsInt32());

        Assert.Equal(ArduinoVentunoQCompanion.DigitalReadMethod, requests[3].Method);
        Assert.Single(requests[3].Parameters);
        Assert.Equal(12, requests[3].Parameters[0].AsInt32());
    }

    [Fact]
    public async Task DigitalConfigureAsync_Maps_All_Pin_Mode_Values()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var receivedModes = new List<int>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedModes.Add(parameters[1].AsInt32());
            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.DigitalConfigureAsync(2, ArduinoVentunoQPinMode.Input);
        await companion.DigitalConfigureAsync(2, ArduinoVentunoQPinMode.Output);
        await companion.DigitalConfigureAsync(2, ArduinoVentunoQPinMode.InputPullUp);
        await companion.DigitalConfigureAsync(2, ArduinoVentunoQPinMode.InputPullDown);

        Assert.Equal(new[] { 0, 1, 2, 3 }, receivedModes);
    }

    [Theory]
    [InlineData(14, 0)]
    [InlineData(16, 2047)]
    [InlineData(19, 4095)]
    public async Task AnalogReadAsync_Returns_Raw_12Bit_Value(int pin, int rawValue)
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        int receivedPin = -1;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedPin = parameters[0].AsInt32();
            return Task.FromResult<object?>(rawValue);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.AnalogReadAsync(pin);

        Assert.Equal(rawValue, result);
        Assert.Equal(ArduinoVentunoQCompanion.AnalogReadMethod, receivedMethod);
        Assert.Equal(pin, receivedPin);
    }

    [Fact]
    public async Task Analog_And_Digital_Range_Validation_Happens_Locally()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var analogLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.AnalogReadAsync(13));
        var analogHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.AnalogReadAsync(20));
        Assert.Equal("pin", analogLow.ParamName);
        Assert.Equal("pin", analogHigh.ParamName);

        var digitalLow = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalReadAsync(-1));
        var digitalHigh = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalWriteAsync(22, true));
        Assert.Equal("pin", digitalLow.ParamName);
        Assert.Equal("pin", digitalHigh.ParamName);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task PwmWriteAsync_Sends_Pin_And_Duty()
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        object?[]? receivedParameters = null;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedParameters = parameters;
            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.PwmWriteAsync(6, 128);

        Assert.Equal(ArduinoVentunoQCompanion.PwmWriteMethod, receivedMethod);
        Assert.NotNull(receivedParameters);
        Assert.Equal(2, receivedParameters!.Length);
        Assert.Equal(6, receivedParameters[0].AsInt32());
        Assert.Equal(128, receivedParameters[1].AsInt32());
    }

    [Fact]
    public async Task Sketch_Application_Errors_Propagate_As_BridgeRpcException()
    {
        var cases = new (int Code, string ExpectedMethod, Func<ArduinoVentunoQCompanion, Task> Invoke)[]
        {
            (ArduinoVentunoQCompanion.InvalidPinErrorCode, ArduinoVentunoQCompanion.DigitalConfigureMethod,
                async c => await c.DigitalConfigureAsync(4, ArduinoVentunoQPinMode.Input)),
            (ArduinoVentunoQCompanion.NotPwmCapableErrorCode, ArduinoVentunoQCompanion.PwmWriteMethod,
                async c => await c.PwmWriteAsync(4, 128)),
            (ArduinoVentunoQCompanion.UnsupportedBusErrorCode, ArduinoVentunoQCompanion.SpiConfigureMethod,
                async c => await c.SpiConfigureAsync(1, SpiClockConfiguration.Mode.Mode0, 1000000)),
            (ArduinoVentunoQCompanion.BridgeNotReadyErrorCode, ArduinoVentunoQCompanion.InfoMethod,
                async c => await c.InfoAsync()),
            (ArduinoVentunoQCompanion.MatrixErrorCode, ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
                }),
            (ArduinoVentunoQCompanion.AnalogErrorCode, ArduinoVentunoQCompanion.AnalogReadMethod,
                async c => await c.AnalogReadAsync(14)),
        };

        foreach (var testCase in cases)
        {
            await using var endpoint = new MockBridgeEndpoint();
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod
                    && testCase.ExpectedMethod != ArduinoVentunoQCompanion.MatrixBeginMethod
                    ? Task.FromResult<object?>(true)
                    : Task.FromException<object?>(new BridgeRpcException(testCase.Code, $"sketch failure {testCase.Code}")));

            await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeRpcException>(() => testCase.Invoke(companion));

            Assert.Equal(testCase.Code, exception.Code);
            Assert.Equal(testCase.ExpectedMethod, exception.Method);
            Assert.False(exception.IsMethodNotAvailable);
            Assert.Contains(testCase.ExpectedMethod, exception.Message);
            Assert.Contains(testCase.Code.ToString(CultureInfo.InvariantCulture), exception.Message);
            Assert.Contains($"sketch failure {testCase.Code}", exception.Message);
        }
    }

    [Fact]
    public async Task Missing_Method_Error_Code_2_Reports_IsMethodNotAvailable()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
            Task.FromException<object?>(new BridgeRpcException(
                BridgeRpcException.MethodNotAvailableCode,
                $"method {method} not available")));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeRpcException>(() => companion.DigitalReadAsync(2));

        Assert.Equal(BridgeRpcException.MethodNotAvailableCode, exception.Code);
        Assert.Equal(ArduinoVentunoQCompanion.DigitalReadMethod, exception.Method);
        Assert.True(exception.IsMethodNotAvailable);
        Assert.Contains(ArduinoVentunoQCompanion.DigitalReadMethod, exception.Message);
        Assert.Contains("not available", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Call_Throws_BridgeTimeoutException_When_No_Response_Arrives()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        endpoint.StartAutoResponder((id, method, parameters) => never.Task);

        await using var client = CreateClient(endpoint, timeout: TimeSpan.FromMilliseconds(100));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeTimeoutException>(() => companion.InfoAsync());

        Assert.Contains("info", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Call_Throws_BridgeTransportException_When_Router_Disconnects()
    {
        await using var endpoint = new MockBridgeEndpoint();
        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var call = companion.InfoAsync();
        var request = await endpoint.ReadRequestAsync();
        Assert.Equal(ArduinoVentunoQCompanion.InfoMethod, request[2].AsString());

        await endpoint.DisposeAsync();

        var exception = await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        Assert.Contains("closed", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Call_Throws_BridgeTransportException_When_Transport_Connect_Fails()
    {
        await using var client = new ArduinoRouterClient(
            _ => ValueTask.FromException<IBridgeTransport>(new IOException("connect failed")),
            TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeTransportException>(() => companion.InfoAsync());

        Assert.Contains("Arduino Router", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Boolean_Returning_Methods_Throw_BridgeProtocolException_When_Sketch_Returns_False()
    {
        var cases = new (string ExpectedMethod, Func<ArduinoVentunoQCompanion, Task> Invoke)[]
        {
            (ArduinoVentunoQCompanion.DigitalConfigureMethod,
                async c => await c.DigitalConfigureAsync(2, ArduinoVentunoQPinMode.Output)),
            (ArduinoVentunoQCompanion.DigitalWriteMethod,
                async c => await c.DigitalWriteAsync(2, true)),
            (ArduinoVentunoQCompanion.PwmWriteMethod,
                async c => await c.PwmWriteAsync(2, 128)),
            (ArduinoVentunoQCompanion.SpiConfigureMethod,
                async c => await c.SpiConfigureAsync(0, SpiClockConfiguration.Mode.Mode0, 1000000)),
            (ArduinoVentunoQCompanion.I2cConfigureMethod,
                async c => await c.I2cConfigureAsync(0, 400000)),
            (ArduinoVentunoQCompanion.MatrixBeginMethod,
                async c => await c.MatrixBeginAsync()),
            (ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
                }),
            (ArduinoVentunoQCompanion.MatrixClearMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixClearAsync();
                }),
            (ArduinoVentunoQCompanion.MatrixEndMethod,
                async c => await c.MatrixEndAsync()),
        };

        foreach (var testCase in cases)
        {
            await using var endpoint = new MockBridgeEndpoint();
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod
                    && testCase.ExpectedMethod != ArduinoVentunoQCompanion.MatrixBeginMethod
                    ? Task.FromResult<object?>(true)
                    : Task.FromResult<object?>(false));

            await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() => testCase.Invoke(companion));

            Assert.Contains(testCase.ExpectedMethod, exception.Message);
            Assert.Contains("false", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Wrong_Result_Types_Surface_As_BridgeProtocolException()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            return method switch
            {
                ArduinoVentunoQCompanion.InfoMethod => Task.FromResult<object?>(42),
                ArduinoVentunoQCompanion.DigitalReadMethod => Task.FromResult<object?>("not-a-bool"),
                ArduinoVentunoQCompanion.AnalogReadMethod => Task.FromResult<object?>(true),
                _ => Task.FromResult<object?>(null),
            };
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.InfoAsync());
        await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.DigitalReadAsync(2));
        await Assert.ThrowsAsync<BridgeProtocolException>(() => companion.AnalogReadAsync(14));
    }

    [Fact]
    public async Task SpiConfigureAsync_Sends_Bus_Mode_And_Speed_And_Defers_Bus_Validation()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.SpiConfigureAsync(0, SpiClockConfiguration.Mode.Mode3, 8000000);
        await companion.SpiConfigureAsync(2, SpiClockConfiguration.Mode.Mode1, 1000000);

        Assert.Equal(2, requests.Count);
        Assert.All(requests, r => Assert.Equal(ArduinoVentunoQCompanion.SpiConfigureMethod, r.Method));

        Assert.Equal(3, requests[0].Parameters.Length);
        Assert.Equal(0, requests[0].Parameters[0].AsInt32());
        Assert.Equal(3, requests[0].Parameters[1].AsInt32());
        Assert.Equal(8000000, requests[0].Parameters[2].AsInt32());

        Assert.Equal(3, requests[1].Parameters.Length);
        Assert.Equal(2, requests[1].Parameters[0].AsInt32());
        Assert.Equal(1, requests[1].Parameters[1].AsInt32());
        Assert.Equal(1000000, requests[1].Parameters[2].AsInt32());
    }

    [Fact]
    public async Task SpiTransferAsync_Single_Chunk_Sends_One_Call_And_Returns_Rx()
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        object?[]? receivedParameters = null;
        byte[] tx = Enumerable.Range(1, 64).Select(i => (byte)i).ToArray();
        byte[] expectedRx = tx.Select(b => (byte)(b ^ 0x55)).ToArray();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedParameters = parameters;
            var chunk = (byte[])parameters[1]!;
            return Task.FromResult<object?>(chunk.Select(b => (byte)(b ^ 0x55)).ToArray());
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.SpiTransferAsync(0, tx);

        Assert.Equal(ArduinoVentunoQCompanion.SpiTransferMethod, receivedMethod);
        Assert.NotNull(receivedParameters);
        Assert.Equal(2, receivedParameters!.Length);
        Assert.Equal(0, receivedParameters[0].AsInt32());
        Assert.Equal(tx, Assert.IsType<byte[]>(receivedParameters[1]));
        Assert.Equal(expectedRx, result);
    }

    [Fact]
    public async Task SpiTransferAsync_Chunks_Payloads_Over_64_Bytes_And_Concatenates_Rx()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var chunks = new List<byte[]>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            var chunk = (byte[])parameters[1]!;
            lock (chunks)
            {
                chunks.Add(chunk);
            }

            return Task.FromResult<object?>(chunk.Select(b => (byte)(b ^ 0xFF)).ToArray());
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        byte[] tx = Enumerable.Range(0, 130).Select(i => (byte)(i % 251)).ToArray();
        var result = await companion.SpiTransferAsync(0, tx);

        Assert.Equal(3, chunks.Count);
        Assert.Equal(new[] { 64, 64, 2 }, chunks.Select(c => c.Length));
        Assert.All(chunks, c => Assert.True(c.Length <= ArduinoVentunoQCompanion.MaxTransferBytes));
        Assert.Equal(tx, chunks.SelectMany(c => c).ToArray());
        Assert.Equal(tx.Select(b => (byte)(b ^ 0xFF)).ToArray(), result);
    }

    [Fact]
    public async Task SpiTransferAsync_Throws_BridgeProtocolException_For_Wrong_Returned_Chunk_Length()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[9]));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.SpiTransferAsync(0, new byte[10]));

        Assert.Contains(ArduinoVentunoQCompanion.SpiTransferMethod, exception.Message);
        Assert.Contains("9", exception.Message);
        Assert.Contains("10", exception.Message);
    }

    [Fact]
    public async Task SpiTransferAsync_Empty_Tx_Issues_Single_Empty_Call()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(Array.Empty<byte>());
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.SpiTransferAsync(0, ReadOnlyMemory<byte>.Empty);

        Assert.Empty(result);
        var request = Assert.Single(requests);
        Assert.Equal(ArduinoVentunoQCompanion.SpiTransferMethod, request.Method);
        Assert.Equal(2, request.Parameters.Length);
        Assert.Equal(0, request.Parameters[0].AsInt32());
        Assert.Empty(Assert.IsType<byte[]>(request.Parameters[1]));
    }

    [Fact]
    public async Task SpiTransferAsync_Empty_Tx_Throws_BridgeProtocolException_For_NonEmpty_Response()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var callCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult<object?>(new byte[1]);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.SpiTransferAsync(0, ReadOnlyMemory<byte>.Empty));

        Assert.Equal(1, callCount);
        Assert.Contains(ArduinoVentunoQCompanion.SpiTransferMethod, exception.Message);
        Assert.Contains("returned 1 bytes", exception.Message);
        Assert.Contains("expected 0 bytes", exception.Message);
        Assert.Contains("offset 0", exception.Message);
    }

    [Fact]
    public async Task I2cConfigureAsync_Sends_Bus_And_Speed_And_Defers_Bus_Validation()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        await companion.I2cConfigureAsync(1, 400000);
        await companion.I2cConfigureAsync(99, 100000);

        Assert.Equal(2, requests.Count);
        Assert.All(requests, r => Assert.Equal(ArduinoVentunoQCompanion.I2cConfigureMethod, r.Method));

        Assert.Equal(2, requests[0].Parameters.Length);
        Assert.Equal(1, requests[0].Parameters[0].AsInt32());
        Assert.Equal(400000, requests[0].Parameters[1].AsInt32());

        Assert.Equal(2, requests[1].Parameters.Length);
        Assert.Equal(99, requests[1].Parameters[0].AsInt32());
        Assert.Equal(100000, requests[1].Parameters[1].AsInt32());
    }

    [Fact]
    public async Task I2cWriteAsync_Empty_Data_Performs_Single_Empty_Call()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(0);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var written = await companion.I2cWriteAsync(0, 0x42, ReadOnlyMemory<byte>.Empty);

        Assert.Equal(0, written);
        var request = Assert.Single(requests);
        Assert.Equal(ArduinoVentunoQCompanion.I2cWriteMethod, request.Method);
        Assert.Equal(3, request.Parameters.Length);
        Assert.Equal(0, request.Parameters[0].AsInt32());
        Assert.Equal(0x42, request.Parameters[1].AsInt32());
        Assert.Empty(Assert.IsType<byte[]>(request.Parameters[2]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task I2cWriteAsync_Empty_Data_Throws_BridgeProtocolException_When_Result_Is_Not_Zero(int reported)
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(reported));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cWriteAsync(0, 0x42, ReadOnlyMemory<byte>.Empty));

        Assert.Contains(ArduinoVentunoQCompanion.I2cWriteMethod, exception.Message);
        Assert.Contains($"reported {reported} bytes written", exception.Message);
        Assert.Contains("expected 0 bytes", exception.Message);
        Assert.Contains("offset 0", exception.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    public async Task I2cWriteAsync_Chunk_Count_Mismatch_Throws_BridgeProtocolException(int reported)
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(reported));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cWriteAsync(0, 0x42, new byte[10]));

        Assert.Contains(ArduinoVentunoQCompanion.I2cWriteMethod, exception.Message);
        Assert.Contains($"reported {reported} bytes written", exception.Message);
        Assert.Contains("expected 10 bytes", exception.Message);
        Assert.Contains("offset 0", exception.Message);
    }

    [Fact]
    public async Task I2cWriteAsync_Second_Chunk_Count_Mismatch_Reports_Chunk_Offset()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var callCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref callCount);
            var chunkLength = ((byte[])parameters[2]!).Length;
            return Task.FromResult<object?>(chunkLength == 64 ? chunkLength : chunkLength - 1);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cWriteAsync(0, 0x42, new byte[70]));

        Assert.Equal(2, callCount);
        Assert.Contains(ArduinoVentunoQCompanion.I2cWriteMethod, exception.Message);
        Assert.Contains("reported 5 bytes written", exception.Message);
        Assert.Contains("expected 6 bytes", exception.Message);
        Assert.Contains("offset 64", exception.Message);
    }

    [Fact]
    public async Task I2cWriteAsync_Chunks_Large_Payloads_And_Sums_Results()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            var chunk = (byte[])parameters[2]!;
            return Task.FromResult<object?>(chunk.Length);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        byte[] data = Enumerable.Range(0, 130).Select(i => (byte)(i % 251)).ToArray();
        var totalWritten = await companion.I2cWriteAsync(0, 0x42, data);

        Assert.Equal(130, totalWritten);
        Assert.Equal(3, requests.Count);
        Assert.All(requests, r => Assert.Equal(ArduinoVentunoQCompanion.I2cWriteMethod, r.Method));

        var chunks = requests.Select(r => Assert.IsType<byte[]>(r.Parameters[2])).ToArray();
        Assert.Equal(new[] { 64, 64, 2 }, chunks.Select(c => c.Length));
        Assert.All(requests, r =>
        {
            Assert.Equal(0, r.Parameters[0].AsInt32());
            Assert.Equal(0x42, r.Parameters[1].AsInt32());
        });
        Assert.Equal(data, chunks.SelectMany(c => c).ToArray());
    }

    [Fact]
    public async Task I2cReadAsync_Zero_Length_Performs_Single_Read_Call()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(Array.Empty<byte>());
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.I2cReadAsync(0, 0x42, 0);

        Assert.Empty(result);
        var request = Assert.Single(requests);
        Assert.Equal(ArduinoVentunoQCompanion.I2cReadMethod, request.Method);
        Assert.Equal(3, request.Parameters.Length);
        Assert.Equal(0, request.Parameters[0].AsInt32());
        Assert.Equal(0x42, request.Parameters[1].AsInt32());
        Assert.Equal(0, request.Parameters[2].AsInt32());
    }

    [Fact]
    public async Task I2cReadAsync_Chunks_Large_Lengths_And_Concatenates_Results()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requestedLengths = new List<int>();
        var callIndex = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            var length = parameters[2].AsInt32();
            int index;
            lock (requestedLengths)
            {
                requestedLengths.Add(length);
                callIndex++;
                index = callIndex;
            }

            return Task.FromResult<object?>(Enumerable.Repeat((byte)index, length).ToArray());
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.I2cReadAsync(0, 0x42, 130);

        Assert.Equal(new[] { 64, 64, 2 }, requestedLengths);
        Assert.Equal(130, result.Length);
        Assert.All(result.Take(64), b => Assert.Equal((byte)1, b));
        Assert.All(result.Skip(64).Take(64), b => Assert.Equal((byte)2, b));
        Assert.All(result.Skip(128), b => Assert.Equal((byte)3, b));
    }

    [Fact]
    public async Task I2cReadAsync_Throws_BridgeProtocolException_For_Wrong_Returned_Length()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[9]));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cReadAsync(0, 0x42, 10));

        Assert.Contains(ArduinoVentunoQCompanion.I2cReadMethod, exception.Message);
        Assert.Contains("9", exception.Message);
        Assert.Contains("10", exception.Message);
    }

    [Fact]
    public async Task I2cExchangeAsync_Uses_Single_Request_When_Both_Payloads_Are_Within_Limits()
    {
        await using var endpoint = new MockBridgeEndpoint();
        string? receivedMethod = null;
        object?[]? receivedParameters = null;
        byte[] writeData = new byte[] { 1, 2, 3, 4, 5 };
        byte[] expectedRead = new byte[] { 9, 8, 7, 6 };
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            receivedMethod = method;
            receivedParameters = parameters;
            return Task.FromResult<object?>(expectedRead);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.I2cExchangeAsync(0, 0x3A, writeData, 4);

        Assert.Equal(expectedRead, result);
        Assert.Equal(ArduinoVentunoQCompanion.I2cExchangeMethod, receivedMethod);
        Assert.NotNull(receivedParameters);
        Assert.Equal(4, receivedParameters!.Length);
        Assert.Equal(0, receivedParameters[0].AsInt32());
        Assert.Equal(0x3A, receivedParameters[1].AsInt32());
        Assert.Equal(writeData, Assert.IsType<byte[]>(receivedParameters[2]));
        Assert.Equal(4, receivedParameters[3].AsInt32());
    }

    [Fact]
    public async Task I2cExchangeAsync_Throws_BridgeProtocolException_For_Wrong_Read_Length()
    {
        await using var endpoint = new MockBridgeEndpoint();
        endpoint.StartAutoResponder((id, method, parameters) => Task.FromResult<object?>(new byte[3]));

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cExchangeAsync(0, 0x3A, new byte[2], 4));

        Assert.Contains(ArduinoVentunoQCompanion.I2cExchangeMethod, exception.Message);
        Assert.Contains("3", exception.Message);
        Assert.Contains("4", exception.Message);
    }

    [Fact]
    public async Task I2cExchangeAsync_Falls_Back_To_Chunked_Write_Then_Read_When_Payloads_Exceed_64()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        var readCallIndex = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            if (method == ArduinoVentunoQCompanion.I2cWriteMethod)
            {
                return Task.FromResult<object?>(((byte[])parameters[2]!).Length);
            }

            if (method == ArduinoVentunoQCompanion.I2cReadMethod)
            {
                var length = parameters[2].AsInt32();
                readCallIndex++;
                return Task.FromResult<object?>(Enumerable.Repeat((byte)readCallIndex, length).ToArray());
            }

            throw new InvalidOperationException($"Unexpected method '{method}'.");
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        byte[] writeData = Enumerable.Range(1, 70).Select(i => (byte)i).ToArray();
        var result = await companion.I2cExchangeAsync(0, 0x40, writeData, 65);

        Assert.Equal(
            new[]
            {
                ArduinoVentunoQCompanion.I2cWriteMethod,
                ArduinoVentunoQCompanion.I2cWriteMethod,
                ArduinoVentunoQCompanion.I2cReadMethod,
                ArduinoVentunoQCompanion.I2cReadMethod,
            },
            requests.Select(r => r.Method));

        Assert.Equal(new[] { 64, 6 }, new[]
        {
            Assert.IsType<byte[]>(requests[0].Parameters[2]).Length,
            Assert.IsType<byte[]>(requests[1].Parameters[2]).Length,
        });
        Assert.Equal(writeData, requests.Take(2).SelectMany(r => Assert.IsType<byte[]>(r.Parameters[2])).ToArray());

        Assert.Equal(new[] { 64, 1 }, new[]
        {
            requests[2].Parameters[2].AsInt32(),
            requests[3].Parameters[2].AsInt32(),
        });
        Assert.All(requests, r =>
        {
            Assert.Equal(0, r.Parameters[0].AsInt32());
            Assert.Equal(0x40, r.Parameters[1].AsInt32());
        });

        Assert.Equal(65, result.Length);
        Assert.All(result.Take(64), b => Assert.Equal((byte)1, b));
        Assert.Equal((byte)2, result[64]);
    }

    [Fact]
    public async Task I2cExchangeAsync_Split_Path_Throws_BridgeProtocolException_For_Write_Count_Mismatch()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            if (method == ArduinoVentunoQCompanion.I2cWriteMethod)
            {
                var chunkLength = ((byte[])parameters[2]!).Length;
                return Task.FromResult<object?>(chunkLength == 64 ? chunkLength : chunkLength - 1);
            }

            if (method == ArduinoVentunoQCompanion.I2cReadMethod)
            {
                return Task.FromResult<object?>(new byte[parameters[2].AsInt32()]);
            }

            throw new InvalidOperationException($"Unexpected method '{method}'.");
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<BridgeProtocolException>(() =>
            companion.I2cExchangeAsync(0, 0x40, new byte[70], 65));

        Assert.Contains(ArduinoVentunoQCompanion.I2cWriteMethod, exception.Message);
        Assert.Contains("reported 5 bytes written", exception.Message);
        Assert.Contains("expected 6 bytes", exception.Message);
        Assert.Contains("offset 64", exception.Message);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, r => Assert.Equal(ArduinoVentunoQCompanion.I2cWriteMethod, r.Method));
    }

    [Fact]
    public async Task I2cExchangeAsync_Zero_Read_Length_In_Split_Path_Skips_Read_Rpc()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            if (method == ArduinoVentunoQCompanion.I2cWriteMethod)
            {
                return Task.FromResult<object?>(((byte[])parameters[2]!).Length);
            }

            throw new InvalidOperationException($"Unexpected method '{method}'.");
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.I2cExchangeAsync(0, 0x40, new byte[65], 0);

        Assert.Empty(result);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, r => Assert.Equal(ArduinoVentunoQCompanion.I2cWriteMethod, r.Method));
        Assert.Equal(new[] { 64, 1 }, requests.Select(r => Assert.IsType<byte[]>(r.Parameters[2]).Length).ToArray());
    }

    [Fact]
    public async Task I2cExchangeAsync_Falls_Back_To_Chunked_Read_When_Only_Read_Exceeds_64()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var methods = new List<string>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (methods)
            {
                methods.Add(method);
            }

            if (method == ArduinoVentunoQCompanion.I2cWriteMethod)
            {
                return Task.FromResult<object?>(((byte[])parameters[2]!).Length);
            }

            if (method == ArduinoVentunoQCompanion.I2cReadMethod)
            {
                var length = parameters[2].AsInt32();
                return Task.FromResult<object?>(new byte[length]);
            }

            throw new InvalidOperationException($"Unexpected method '{method}'.");
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var result = await companion.I2cExchangeAsync(0, 0x40, new byte[] { 1, 2, 3, 4 }, 65);

        Assert.Equal(
            new[]
            {
                ArduinoVentunoQCompanion.I2cWriteMethod,
                ArduinoVentunoQCompanion.I2cReadMethod,
                ArduinoVentunoQCompanion.I2cReadMethod,
            },
            methods);
        Assert.Equal(65, result.Length);
    }

    [Fact]
    public async Task Matrix_Operations_Send_Expected_Methods_And_Frame_Bytes()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var requests = new List<(string Method, object?[] Parameters)>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (requests)
            {
                requests.Add((method, parameters));
            }

            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        byte[] frame = Enumerable.Range(1, ArduinoVentunoQCompanion.LedMatrixFrameBytes).Select(i => (byte)i).ToArray();

        await companion.MatrixBeginAsync();
        await companion.MatrixFrameAsync(frame);
        await companion.MatrixClearAsync();
        await companion.MatrixEndAsync();

        Assert.Equal(4, requests.Count);
        Assert.Equal(ArduinoVentunoQCompanion.MatrixBeginMethod, requests[0].Method);
        Assert.Empty(requests[0].Parameters);

        Assert.Equal(ArduinoVentunoQCompanion.MatrixFrameMethod, requests[1].Method);
        Assert.Single(requests[1].Parameters);
        Assert.Equal(frame, Assert.IsType<byte[]>(requests[1].Parameters[0]));

        Assert.Equal(ArduinoVentunoQCompanion.MatrixClearMethod, requests[2].Method);
        Assert.Empty(requests[2].Parameters);

        Assert.Equal(ArduinoVentunoQCompanion.MatrixEndMethod, requests[3].Method);
        Assert.Empty(requests[3].Parameters);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(14)]
    public async Task MatrixFrameAsync_Rejects_Wrong_Frame_Length_Locally(int length)
    {
        await using var endpoint = new MockBridgeEndpoint();
        var callCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixFrameAsync(new byte[length]));

        Assert.Equal("frame", exception.ParamName);
        Assert.Equal(0, callCount);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Matrix_Sketch_Errors_Propagate_As_BridgeRpcException()
    {
        var cases = new (int Code, string ExpectedMethod, Func<ArduinoVentunoQCompanion, Task> Invoke)[]
        {
            (ArduinoVentunoQCompanion.BridgeNotReadyErrorCode, ArduinoVentunoQCompanion.MatrixBeginMethod,
                async c => await c.MatrixBeginAsync()),
            (ArduinoVentunoQCompanion.BridgeNotReadyErrorCode, ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
                }),
            (ArduinoVentunoQCompanion.BridgeNotReadyErrorCode, ArduinoVentunoQCompanion.MatrixClearMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixClearAsync();
                }),
            (ArduinoVentunoQCompanion.BridgeNotReadyErrorCode, ArduinoVentunoQCompanion.MatrixEndMethod,
                async c => await c.MatrixEndAsync()),
            (ArduinoVentunoQCompanion.MatrixErrorCode, ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
                }),
            (ArduinoVentunoQCompanion.MatrixErrorCode, ArduinoVentunoQCompanion.MatrixClearMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixClearAsync();
                }),
            (ArduinoVentunoQCompanion.InvalidParameterErrorCode, ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c => await c.Client.CallAsync(
                    ArduinoVentunoQCompanion.MatrixFrameMethod,
                    new object?[] { new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes - 1] })),
        };

        foreach (var testCase in cases)
        {
            await using var endpoint = new MockBridgeEndpoint();
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod
                    && testCase.ExpectedMethod != ArduinoVentunoQCompanion.MatrixBeginMethod
                    ? Task.FromResult<object?>(true)
                    : Task.FromException<object?>(new BridgeRpcException(testCase.Code, $"matrix sketch failure {testCase.Code}")));

            await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeRpcException>(() => testCase.Invoke(companion));

            Assert.Equal(testCase.Code, exception.Code);
            Assert.Equal(testCase.ExpectedMethod, exception.Method);
            Assert.False(exception.IsMethodNotAvailable);
            Assert.Contains(testCase.ExpectedMethod, exception.Message);
            Assert.Contains(testCase.Code.ToString(CultureInfo.InvariantCulture), exception.Message);
            Assert.Contains($"matrix sketch failure {testCase.Code}", exception.Message);
        }
    }

    [Fact]
    public async Task Matrix_Operations_Report_Missing_Method_Timeout_And_Disconnect()
    {
        var missingMethodCases = new (string ExpectedMethod, Func<ArduinoVentunoQCompanion, Task> Invoke)[]
        {
            (ArduinoVentunoQCompanion.MatrixBeginMethod, async c => await c.MatrixBeginAsync()),
            (ArduinoVentunoQCompanion.MatrixFrameMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
                }),
            (ArduinoVentunoQCompanion.MatrixClearMethod,
                async c =>
                {
                    await c.MatrixBeginAsync();
                    await c.MatrixClearAsync();
                }),
            (ArduinoVentunoQCompanion.MatrixEndMethod, async c => await c.MatrixEndAsync()),
        };

        foreach (var testCase in missingMethodCases)
        {
            await using var endpoint = new MockBridgeEndpoint();
            endpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod
                    && testCase.ExpectedMethod != ArduinoVentunoQCompanion.MatrixBeginMethod
                    ? Task.FromResult<object?>(true)
                    : Task.FromException<object?>(new BridgeRpcException(
                        BridgeRpcException.MethodNotAvailableCode,
                        $"method {method} not available")));

            await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
            var companion = new ArduinoVentunoQCompanion(client);

            var exception = await Assert.ThrowsAsync<BridgeRpcException>(() => testCase.Invoke(companion));

            Assert.Equal(BridgeRpcException.MethodNotAvailableCode, exception.Code);
            Assert.Equal(testCase.ExpectedMethod, exception.Method);
            Assert.True(exception.IsMethodNotAvailable);
        }

        await using (var timeoutEndpoint = new MockBridgeEndpoint())
        {
            var never = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            timeoutEndpoint.StartAutoResponder((id, method, parameters) =>
                method == ArduinoVentunoQCompanion.MatrixBeginMethod ? Task.FromResult<object?>(true) : never.Task);

            await using var timeoutClient = CreateClient(timeoutEndpoint, timeout: TimeSpan.FromMilliseconds(100));
            var timeoutCompanion = new ArduinoVentunoQCompanion(timeoutClient);
            await timeoutCompanion.MatrixBeginAsync();

            var exception = await Assert.ThrowsAsync<BridgeTimeoutException>(
                () => timeoutCompanion.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]));

            Assert.Contains(ArduinoVentunoQCompanion.MatrixFrameMethod, exception.Message);
            Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using var disconnectEndpoint = new MockBridgeEndpoint();
        await using var disconnectClient = CreateClient(disconnectEndpoint, TimeSpan.FromSeconds(5));
        var disconnectCompanion = new ArduinoVentunoQCompanion(disconnectClient);

        var beginCall = disconnectCompanion.MatrixBeginAsync();
        var beginRequest = await disconnectEndpoint.ReadRequestAsync();
        Assert.Equal(ArduinoVentunoQCompanion.MatrixBeginMethod, beginRequest[2].AsString());
        await disconnectEndpoint.WriteResponseAsync((uint)beginRequest[1].AsInt64(), true);
        await beginCall;

        var call = disconnectCompanion.MatrixFrameAsync(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
        var request = await disconnectEndpoint.ReadRequestAsync();
        Assert.Equal(ArduinoVentunoQCompanion.MatrixFrameMethod, request[2].AsString());

        await disconnectEndpoint.DisposeAsync();

        var transportException = await Assert.ThrowsAsync<BridgeTransportException>(() => call);
        Assert.Contains("closed", transportException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Matrix_Frame_And_Clear_Require_Local_Begin_And_Reset_After_End()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var callCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);
        var frame = new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes];

        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixFrameAsync(frame));
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixClearAsync());
        Assert.Equal(0, callCount);
        Assert.False(client.IsConnected);

        await companion.MatrixBeginAsync();
        await companion.MatrixFrameAsync(frame);
        await companion.MatrixClearAsync();
        await companion.MatrixEndAsync();
        Assert.Equal(4, callCount);

        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixFrameAsync(frame));
        await Assert.ThrowsAsync<InvalidOperationException>(() => companion.MatrixClearAsync());
        Assert.Equal(4, callCount);
    }

    [Fact]
    public async Task Local_Validation_Rejects_Invalid_Arguments_Without_Sending_Requests()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var callCount = 0;
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult<object?>(true);
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromMilliseconds(200));
        var companion = new ArduinoVentunoQCompanion(client);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalConfigureAsync(-1, ArduinoVentunoQPinMode.Input));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalConfigureAsync(22, ArduinoVentunoQPinMode.Input));
        await Assert.ThrowsAsync<ArgumentException>(() => companion.DigitalConfigureAsync(2, (ArduinoVentunoQPinMode)99));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalWriteAsync(22, true));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.DigitalReadAsync(-1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.AnalogReadAsync(13));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.AnalogReadAsync(20));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.PwmWriteAsync(-1, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.PwmWriteAsync(22, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.PwmWriteAsync(2, -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.PwmWriteAsync(2, 256));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.SpiConfigureAsync(0, (SpiClockConfiguration.Mode)(-1), 1000000));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.SpiConfigureAsync(0, (SpiClockConfiguration.Mode)4, 1000000));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.SpiConfigureAsync(0, SpiClockConfiguration.Mode.Mode0, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.SpiConfigureAsync(0, SpiClockConfiguration.Mode.Mode0, -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cConfigureAsync(0, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cConfigureAsync(0, -1000));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cWriteAsync(0, 128, ReadOnlyMemory<byte>.Empty));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cWriteAsync(0, 255, new byte[] { 1 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cReadAsync(0, 128, 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cReadAsync(0, 0x42, -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cExchangeAsync(0, 128, ReadOnlyMemory<byte>.Empty, 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => companion.I2cExchangeAsync(0, 0x42, ReadOnlyMemory<byte>.Empty, -1));
        await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixFrameAsync(new byte[12]));
        await Assert.ThrowsAsync<ArgumentException>(() => companion.MatrixFrameAsync(new byte[14]));

        Assert.Equal(0, callCount);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Synchronous_Convenience_Methods_Work_For_All_Operations()
    {
        await using var endpoint = new MockBridgeEndpoint();
        var methods = new List<string>();
        endpoint.StartAutoResponder((id, method, parameters) =>
        {
            lock (methods)
            {
                methods.Add(method);
            }

            return method switch
            {
                ArduinoVentunoQCompanion.InfoMethod => Task.FromResult<object?>(ArduinoVentunoQCompanion.ProtocolVersion),
                ArduinoVentunoQCompanion.DigitalReadMethod => Task.FromResult<object?>(true),
                ArduinoVentunoQCompanion.AnalogReadMethod => Task.FromResult<object?>(1234),
                ArduinoVentunoQCompanion.SpiTransferMethod => Task.FromResult<object?>(parameters[1]),
                ArduinoVentunoQCompanion.I2cReadMethod => Task.FromResult<object?>(new byte[parameters[2].AsInt32()]),
                ArduinoVentunoQCompanion.I2cExchangeMethod => Task.FromResult<object?>(new byte[parameters[3].AsInt32()]),
                ArduinoVentunoQCompanion.I2cWriteMethod => Task.FromResult<object?>(((byte[])parameters[2]!).Length),
                _ => Task.FromResult<object?>(true),
            };
        });

        await using var client = CreateClient(endpoint, TimeSpan.FromSeconds(5));
        var companion = new ArduinoVentunoQCompanion(client);

        Assert.Equal(ArduinoVentunoQCompanion.ProtocolVersion, companion.Info());
        companion.DigitalConfigure(2, ArduinoVentunoQPinMode.Output);
        companion.DigitalWrite(2, true);
        Assert.True(companion.DigitalRead(2));
        Assert.Equal(1234, companion.AnalogRead(14));
        companion.PwmWrite(2, 64);
        companion.SpiConfigure(0, SpiClockConfiguration.Mode.Mode2, 2000000);
        Assert.Equal(new byte[] { 4, 5 }, companion.SpiTransfer(0, new byte[] { 4, 5 }));
        companion.I2cConfigure(0, 400000);
        Assert.Equal(2, companion.I2cWrite(0, 0x10, new byte[] { 7, 8 }));
        Assert.Equal(2, companion.I2cRead(0, 0x10, 2).Length);
        Assert.Equal(3, companion.I2cExchange(0, 0x10, new byte[] { 1 }, 3).Length);
        companion.MatrixBegin();
        companion.MatrixFrame(new byte[ArduinoVentunoQCompanion.LedMatrixFrameBytes]);
        companion.MatrixClear();
        companion.MatrixEnd();

        Assert.Equal(
            new[]
            {
                ArduinoVentunoQCompanion.InfoMethod,
                ArduinoVentunoQCompanion.DigitalConfigureMethod,
                ArduinoVentunoQCompanion.DigitalWriteMethod,
                ArduinoVentunoQCompanion.DigitalReadMethod,
                ArduinoVentunoQCompanion.AnalogReadMethod,
                ArduinoVentunoQCompanion.PwmWriteMethod,
                ArduinoVentunoQCompanion.SpiConfigureMethod,
                ArduinoVentunoQCompanion.SpiTransferMethod,
                ArduinoVentunoQCompanion.I2cConfigureMethod,
                ArduinoVentunoQCompanion.I2cWriteMethod,
                ArduinoVentunoQCompanion.I2cReadMethod,
                ArduinoVentunoQCompanion.I2cExchangeMethod,
                ArduinoVentunoQCompanion.MatrixBeginMethod,
                ArduinoVentunoQCompanion.MatrixFrameMethod,
                ArduinoVentunoQCompanion.MatrixClearMethod,
                ArduinoVentunoQCompanion.MatrixEndMethod,
            },
            methods);
    }
}
