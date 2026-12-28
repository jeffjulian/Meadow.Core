using Meadow.Bridge;
using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace M4L.Unit.Tests;

/// <summary>
/// A duplex in-memory stream used by mock Bridge transports.
/// Reads come from one channel and writes go to another channel.
/// </summary>
internal sealed class ChannelDuplexStream : Stream
{
    private readonly ChannelReader<byte[]> _readChannel;
    private readonly ChannelWriter<byte[]> _writeChannel;
    private byte[]? _current;
    private int _currentOffset;

    public ChannelDuplexStream(ChannelReader<byte[]> readChannel, ChannelWriter<byte[]> writeChannel)
    {
        _readChannel = readChannel;
        _writeChannel = writeChannel;
    }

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

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0)
        {
            return 0;
        }

        while (true)
        {
            if (_current != null && _currentOffset < _current.Length)
            {
                var count = Math.Min(buffer.Length, _current.Length - _currentOffset);
                _current.AsSpan(_currentOffset, count).CopyTo(buffer.Span);
                _currentOffset += count;
                if (_currentOffset >= _current.Length)
                {
                    _current = null;
                    _currentOffset = 0;
                }
                return count;
            }

            if (!await _readChannel.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            while (_readChannel.TryRead(out var chunk))
            {
                if (chunk.Length == 0)
                {
                    continue;
                }

                _current = chunk;
                _currentOffset = 0;
                break;
            }
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0)
        {
            return default;
        }

        if (!_writeChannel.TryWrite(buffer.ToArray()))
        {
            throw new IOException("The mock Bridge peer has closed the connection.");
        }

        return default;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public void CompleteWriting()
    {
        _writeChannel.TryComplete();
    }
}

/// <summary>
/// Implements <see cref="IBridgeTransport"/> over a <see cref="MockBridgeEndpoint"/>.
/// </summary>
internal sealed class MockBridgeTransport : IBridgeTransport
{
    private readonly ChannelDuplexStream _stream;

    public MockBridgeTransport(ChannelDuplexStream stream, MockBridgeEndpoint endpoint)
    {
        _stream = stream;
        Endpoint = endpoint;
    }

    public MockBridgeEndpoint Endpoint { get; }

    public Stream Stream => _stream;

    public ValueTask DisposeAsync()
    {
        _stream.CompleteWriting();
        Endpoint.DisposeFromClient();
        return default;
    }
}

/// <summary>
/// The router side of an in-memory Bridge connection.
/// Tests can either read/write MessagePack values manually or install an auto-responder.
/// </summary>
internal sealed class MockBridgeEndpoint : IAsyncDisposable
{
    private readonly Channel<byte[]> _clientToRouter = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<byte[]> _routerToClient = Channel.CreateUnbounded<byte[]>();
    private readonly ChannelDuplexStream _clientStream;
    private readonly ChannelDuplexStream _routerStream;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _routerWriteLock = new(1, 1);
    private readonly MsgPackStreamReader _reader;
    private int _disposed;

    public MockBridgeEndpoint()
    {
        _clientStream = new ChannelDuplexStream(_routerToClient.Reader, _clientToRouter.Writer);
        _routerStream = new ChannelDuplexStream(_clientToRouter.Reader, _routerToClient.Writer);
        _reader = new MsgPackStreamReader(_routerStream);
    }

    public Stream RouterStream => _routerStream;

    public MsgPackStreamReader Reader => _reader;

    public MockBridgeTransport CreateClientTransport()
    {
        return new MockBridgeTransport(_clientStream, this);
    }

    public void StartAutoResponder(Func<uint, string, object?[], Task<object?>> handler)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var value = await _reader.ReadValueAsync(_cts.Token).ConfigureAwait(false);
                    if (value is not object?[] request || request.Length < 4)
                    {
                        throw new InvalidOperationException("Mock router received an invalid request.");
                    }

                    var messageId = (uint)request[1].AsInt64();
                    var method = request[2].AsString();
                    var parameters = request[3].AsArray();

                    _ = Task.Run(async () =>
                    {
                        object? error = null;
                        object? result = null;
                        try
                        {
                            result = await handler(messageId, method, parameters).ConfigureAwait(false);
                        }
                        catch (BridgeRpcException ex)
                        {
                            error = new object?[] { ex.Code, ex.Message };
                        }

                        try
                        {
                            await WriteResponseAsync(messageId, result, error).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                        catch (ChannelClosedException)
                        {
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (EndOfStreamException)
            {
            }
            catch (ChannelClosedException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        });
    }

    public async Task WriteRawAsync(byte[] bytes)
    {
        await _routerWriteLock.WaitAsync(_cts.Token).ConfigureAwait(false);
        try
        {
            await _routerStream.WriteAsync(bytes, _cts.Token).ConfigureAwait(false);
        }
        finally
        {
            _routerWriteLock.Release();
        }
    }

    public async Task WriteResponseAsync(uint messageId, object? result, object? error = null)
    {
        var response = BridgeMsgPack.Serialize(new object?[]
        {
            (byte)1,
            messageId,
            error,
            result
        });
        await WriteRawAsync(response).ConfigureAwait(false);
    }

    public async Task<object?[]> ReadRequestAsync()
    {
        var value = await _reader.ReadValueAsync(_cts.Token).ConfigureAwait(false);
        return value.AsArray();
    }

    public void DisposeFromClient()
    {
        _clientStream.CompleteWriting();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _routerStream.CompleteWriting();
        _cts.Cancel();
        _routerWriteLock.Dispose();
        _cts.Dispose();
        await Task.CompletedTask;
    }
}
