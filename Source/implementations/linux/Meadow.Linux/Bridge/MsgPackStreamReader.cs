using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Meadow.Bridge;

/// <summary>
/// Configurable safety limits for <see cref="MsgPackStreamReader"/>.
/// </summary>
internal sealed class MsgPackReaderLimits
{
    /// <summary>
    /// The default maximum nesting depth of MessagePack arrays and maps.
    /// </summary>
    public const int DefaultMaxDepth = 64;

    /// <summary>
    /// The default maximum number of elements in a single MessagePack array.
    /// </summary>
    public const int DefaultMaxArrayElements = 16 * 1024;

    /// <summary>
    /// The default maximum number of entries in a single MessagePack map.
    /// </summary>
    public const int DefaultMaxMapEntries = 16 * 1024;

    /// <summary>
    /// The default maximum byte length of a single MessagePack string.
    /// </summary>
    public const int DefaultMaxStringBytes = 64 * 1024;

    /// <summary>
    /// The default maximum byte length of a single MessagePack binary value.
    /// </summary>
    public const int DefaultMaxBinaryBytes = 64 * 1024;

    /// <summary>
    /// The default maximum number of decoded collection elements across one decoded top-level value.
    /// Each array item and each map key or value counts as one element.
    /// </summary>
    public const int DefaultMaxTotalElements = 64 * 1024;

    /// <summary>
    /// The default maximum number of string and binary bytes across one decoded top-level value.
    /// </summary>
    public const int DefaultMaxTotalBytes = 256 * 1024;

    /// <summary>
    /// Gets the shared default limits instance.
    /// </summary>
    public static MsgPackReaderLimits Default { get; } = new();

    /// <summary>
    /// Gets or sets the maximum nesting depth of MessagePack arrays and maps.
    /// </summary>
    public int MaxDepth { get; init; } = DefaultMaxDepth;

    /// <summary>
    /// Gets or sets the maximum number of elements in a single MessagePack array.
    /// </summary>
    public int MaxArrayElements { get; init; } = DefaultMaxArrayElements;

    /// <summary>
    /// Gets or sets the maximum number of entries in a single MessagePack map.
    /// </summary>
    public int MaxMapEntries { get; init; } = DefaultMaxMapEntries;

    /// <summary>
    /// Gets or sets the maximum byte length of a single MessagePack string.
    /// </summary>
    public int MaxStringBytes { get; init; } = DefaultMaxStringBytes;

    /// <summary>
    /// Gets or sets the maximum byte length of a single MessagePack binary value.
    /// </summary>
    public int MaxBinaryBytes { get; init; } = DefaultMaxBinaryBytes;

    /// <summary>
    /// Gets or sets the maximum number of decoded collection elements across one decoded top-level value.
    /// Each array item and each map key or value counts as one element (so each map entry counts as two).
    /// </summary>
    public int MaxTotalElements { get; init; } = DefaultMaxTotalElements;

    /// <summary>
    /// Gets or sets the maximum number of string and binary bytes across one decoded top-level value.
    /// </summary>
    public int MaxTotalBytes { get; init; } = DefaultMaxTotalBytes;

    /// <summary>
    /// Validates that all configured limits are positive.
    /// </summary>
    public void Validate()
    {
        ValidatePositive(MaxDepth, nameof(MaxDepth));
        ValidatePositive(MaxArrayElements, nameof(MaxArrayElements));
        ValidatePositive(MaxMapEntries, nameof(MaxMapEntries));
        ValidatePositive(MaxStringBytes, nameof(MaxStringBytes));
        ValidatePositive(MaxBinaryBytes, nameof(MaxBinaryBytes));
        ValidatePositive(MaxTotalElements, nameof(MaxTotalElements));
        ValidatePositive(MaxTotalBytes, nameof(MaxTotalBytes));
    }

    private static void ValidatePositive(int value, string paramName)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "MessagePack reader limits must be positive.");
        }
    }
}

/// <summary>
/// Reads consecutive MessagePack values directly from a stream without length framing.
/// Arduino Router and Arduino_RPClite concatenate MessagePack objects on the transport stream.
/// </summary>
internal sealed class MsgPackStreamReader
{
    private readonly Stream _stream;
    private readonly MsgPackReaderLimits _limits;
    private readonly byte[] _buffer = new byte[8192];
    private int _position;
    private int _length;

    /// <summary>
    /// Initializes a new instance of the <see cref="MsgPackStreamReader"/> class with default safety limits.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    public MsgPackStreamReader(Stream stream)
        : this(stream, MsgPackReaderLimits.Default)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MsgPackStreamReader"/> class with explicit safety limits.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="limits">The safety limits applied while decoding values.</param>
    public MsgPackStreamReader(Stream stream, MsgPackReaderLimits limits)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        _limits.Validate();
    }

    /// <summary>
    /// Reads the next MessagePack value from the stream.
    /// Returns <c>null</c> for MessagePack nil.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The decoded value.</returns>
    /// <exception cref="EndOfStreamException">Thrown when the stream ends before a complete value is read.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the MessagePack data is malformed, exceeds configured limits, or uses an unsupported extension type.</exception>
    public async ValueTask<object?> ReadValueAsync(CancellationToken cancellationToken = default)
    {
        var budget = new ReadBudget(_limits.MaxTotalElements, _limits.MaxTotalBytes);
        return await ReadValueCoreAsync(0, budget, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<object?> ReadValueCoreAsync(int depth, ReadBudget budget, CancellationToken cancellationToken)
    {
        var format = await ReadByteAsync(cancellationToken).ConfigureAwait(false);

        switch (format)
        {
            case 0x00:
                return 0;
            case >= 0x01 and <= 0x7F:
                return format;
            case >= 0x80 and <= 0x8F:
                return await ReadMapAsync(format & 0x0F, depth, budget, cancellationToken).ConfigureAwait(false);
            case >= 0x90 and <= 0x9F:
                return await ReadArrayAsync(format & 0x0F, depth, budget, cancellationToken).ConfigureAwait(false);
            case >= 0xA0 and <= 0xBF:
                return await ReadStringAsync(format & 0x1F, budget, cancellationToken).ConfigureAwait(false);
            case 0xC0:
                return null;
            case 0xC1:
                throw new BridgeProtocolException("Invalid MessagePack format byte 0xC1.");
            case 0xC2:
                return false;
            case 0xC3:
                return true;
            case 0xC4:
                return await ReadBinaryAsync(await ReadByteAsync(cancellationToken).ConfigureAwait(false), budget, cancellationToken).ConfigureAwait(false);
            case 0xC5:
                return await ReadBinaryAsync((int)await ReadUInt16Async(cancellationToken).ConfigureAwait(false), budget, cancellationToken).ConfigureAwait(false);
            case 0xC6:
                var binaryLength = await ReadUInt32Async(cancellationToken).ConfigureAwait(false);
                if (binaryLength > int.MaxValue)
                {
                    throw new BridgeProtocolException($"MessagePack binary length {binaryLength} exceeds supported size.");
                }
                return await ReadBinaryAsync((int)binaryLength, budget, cancellationToken).ConfigureAwait(false);
            case 0xCA:
                return await ReadSingleAsync(cancellationToken).ConfigureAwait(false);
            case 0xCB:
                return await ReadDoubleAsync(cancellationToken).ConfigureAwait(false);
            case 0xCC:
                return await ReadByteAsync(cancellationToken).ConfigureAwait(false);
            case 0xCD:
                return await ReadUInt16Async(cancellationToken).ConfigureAwait(false);
            case 0xCE:
                return await ReadUInt32Async(cancellationToken).ConfigureAwait(false);
            case 0xCF:
                return await ReadUInt64Async(cancellationToken).ConfigureAwait(false);
            case 0xD0:
                return unchecked((sbyte)await ReadByteAsync(cancellationToken).ConfigureAwait(false));
            case 0xD1:
                return await ReadInt16Async(cancellationToken).ConfigureAwait(false);
            case 0xD2:
                return await ReadInt32Async(cancellationToken).ConfigureAwait(false);
            case 0xD3:
                return await ReadInt64Async(cancellationToken).ConfigureAwait(false);
            case 0xD9:
                return await ReadStringAsync(await ReadByteAsync(cancellationToken).ConfigureAwait(false), budget, cancellationToken).ConfigureAwait(false);
            case 0xDA:
                return await ReadStringAsync(await ReadUInt16Async(cancellationToken).ConfigureAwait(false), budget, cancellationToken).ConfigureAwait(false);
            case 0xDB:
                var stringLength = await ReadUInt32Async(cancellationToken).ConfigureAwait(false);
                if (stringLength > int.MaxValue)
                {
                    throw new BridgeProtocolException($"MessagePack string length {stringLength} exceeds supported size.");
                }
                return await ReadStringAsync((int)stringLength, budget, cancellationToken).ConfigureAwait(false);
            case 0xDC:
                return await ReadArrayAsync(await ReadUInt16Async(cancellationToken).ConfigureAwait(false), depth, budget, cancellationToken).ConfigureAwait(false);
            case 0xDD:
                var arrayLength = await ReadUInt32Async(cancellationToken).ConfigureAwait(false);
                if (arrayLength > int.MaxValue)
                {
                    throw new BridgeProtocolException($"MessagePack array length {arrayLength} exceeds supported size.");
                }
                return await ReadArrayAsync((int)arrayLength, depth, budget, cancellationToken).ConfigureAwait(false);
            case 0xDE:
                return await ReadMapAsync(await ReadUInt16Async(cancellationToken).ConfigureAwait(false), depth, budget, cancellationToken).ConfigureAwait(false);
            case 0xDF:
                var mapLength = await ReadUInt32Async(cancellationToken).ConfigureAwait(false);
                if (mapLength > int.MaxValue)
                {
                    throw new BridgeProtocolException($"MessagePack map length {mapLength} exceeds supported size.");
                }
                return await ReadMapAsync((int)mapLength, depth, budget, cancellationToken).ConfigureAwait(false);
            case 0xD4:
            case 0xD5:
            case 0xD6:
            case 0xD7:
            case 0xD8:
            case 0xC7:
            case 0xC8:
            case 0xC9:
                throw new BridgeProtocolException("MessagePack extension values are not supported by the Arduino Bridge client.");
            case >= 0xE0:
                return unchecked((sbyte)(format - 0x100));
            default:
                throw new BridgeProtocolException($"Unsupported MessagePack format byte 0x{format:X2}.");
        }
    }

    private async ValueTask<object?[]> ReadArrayAsync(int length, int depth, ReadBudget budget, CancellationToken cancellationToken)
    {
        if (length < 0)
        {
            throw new BridgeProtocolException("MessagePack array length must not be negative.");
        }

        if (depth >= _limits.MaxDepth)
        {
            throw new BridgeProtocolException(
                $"MessagePack nesting depth exceeds the configured maximum of {_limits.MaxDepth}.");
        }

        if (length > _limits.MaxArrayElements)
        {
            throw new BridgeProtocolException(
                $"MessagePack array length {length} exceeds the configured maximum of {_limits.MaxArrayElements} elements.");
        }

        budget.ConsumeElements(length);

        var result = new object?[length];
        for (var i = 0; i < length; i++)
        {
            result[i] = await ReadValueCoreAsync(depth + 1, budget, cancellationToken).ConfigureAwait(false);
        }
        return result;
    }

    private async ValueTask<Dictionary<string, object?>> ReadMapAsync(int length, int depth, ReadBudget budget, CancellationToken cancellationToken)
    {
        if (length < 0)
        {
            throw new BridgeProtocolException("MessagePack map length must not be negative.");
        }

        if (depth >= _limits.MaxDepth)
        {
            throw new BridgeProtocolException(
                $"MessagePack nesting depth exceeds the configured maximum of {_limits.MaxDepth}.");
        }

        if (length > _limits.MaxMapEntries)
        {
            throw new BridgeProtocolException(
                $"MessagePack map length {length} exceeds the configured maximum of {_limits.MaxMapEntries} entries.");
        }

        budget.ConsumeElements((long)length * 2);

        var result = new Dictionary<string, object?>(length, StringComparer.Ordinal);
        for (var i = 0; i < length; i++)
        {
            var key = await ReadValueCoreAsync(depth + 1, budget, cancellationToken).ConfigureAwait(false);
            var value = await ReadValueCoreAsync(depth + 1, budget, cancellationToken).ConfigureAwait(false);
            result[key?.ToString() ?? string.Empty] = value;
        }
        return result;
    }

    private async ValueTask<string> ReadStringAsync(int length, ReadBudget budget, CancellationToken cancellationToken)
    {
        if (length < 0)
        {
            throw new BridgeProtocolException("MessagePack string length must not be negative.");
        }

        if (length > _limits.MaxStringBytes)
        {
            throw new BridgeProtocolException(
                $"MessagePack string length {length} bytes exceeds the configured maximum of {_limits.MaxStringBytes} bytes.");
        }

        budget.ConsumeBytes(length);

        var bytes = await ReadBytesAsync(length, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private async ValueTask<byte[]> ReadBinaryAsync(int length, ReadBudget budget, CancellationToken cancellationToken)
    {
        if (length < 0)
        {
            throw new BridgeProtocolException("MessagePack binary length must not be negative.");
        }

        if (length > _limits.MaxBinaryBytes)
        {
            throw new BridgeProtocolException(
                $"MessagePack binary length {length} bytes exceeds the configured maximum of {_limits.MaxBinaryBytes} bytes.");
        }

        budget.ConsumeBytes(length);

        return await ReadBytesAsync(length, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<byte[]> ReadBytesAsync(int length, CancellationToken cancellationToken)
    {
        if (length < 0)
        {
            throw new BridgeProtocolException("MessagePack byte length must not be negative.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var result = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            if (_position >= _length)
            {
                var read = await _stream.ReadAsync(_buffer.AsMemory(0, _buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The Arduino Router stream ended before a complete MessagePack value was received.");
                }
                _position = 0;
                _length = read;
            }

            var available = Math.Min(length - offset, _length - _position);
            Buffer.BlockCopy(_buffer, _position, result, offset, available);
            _position += available;
            offset += available;
        }

        return result;
    }

    private async ValueTask<byte> ReadByteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_position >= _length)
        {
            var read = await _stream.ReadAsync(_buffer.AsMemory(0, _buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("The Arduino Router stream ended while reading a MessagePack value.");
            }
            _position = 0;
            _length = read;
        }

        return _buffer[_position++];
    }

    private async ValueTask<ushort> ReadUInt16Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(2, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    private async ValueTask<uint> ReadUInt32Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(4, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    private async ValueTask<ulong> ReadUInt64Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(8, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt64BigEndian(bytes);
    }

    private async ValueTask<short> ReadInt16Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(2, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadInt16BigEndian(bytes);
    }

    private async ValueTask<int> ReadInt32Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(4, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    private async ValueTask<long> ReadInt64Async(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(8, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadInt64BigEndian(bytes);
    }

    private async ValueTask<float> ReadSingleAsync(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(4, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadSingleBigEndian(bytes);
    }

    private async ValueTask<double> ReadDoubleAsync(CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(8, cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadDoubleBigEndian(bytes);
    }

    private sealed class ReadBudget
    {
        private readonly long _maxElements;
        private readonly long _maxBytes;
        private long _elementsRemaining;
        private long _bytesRemaining;

        public ReadBudget(int maxElements, int maxBytes)
        {
            _maxElements = maxElements;
            _maxBytes = maxBytes;
            _elementsRemaining = maxElements;
            _bytesRemaining = maxBytes;
        }

        public void ConsumeElements(long count)
        {
            if (count < 0 || count > _elementsRemaining)
            {
                throw new BridgeProtocolException(
                    $"MessagePack value exceeds the configured total element budget of {_maxElements}.");
            }

            _elementsRemaining -= count;
        }

        public void ConsumeBytes(int count)
        {
            if (count < 0 || count > _bytesRemaining)
            {
                throw new BridgeProtocolException(
                    $"MessagePack value exceeds the configured total byte budget of {_maxBytes}.");
            }

            _bytesRemaining -= count;
        }
    }
}

/// <summary>
/// Conversion helpers for values decoded from MessagePack into CLR objects.
/// </summary>
public static class BridgeMsgPackValueExtensions
{
    /// <summary>
    /// Converts a decoded MessagePack numeric value to a 32-bit signed integer.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The converted integer.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not an integer or is out of range.</exception>
    public static int AsInt32(this object? value)
    {
        var result = value.AsInt64();
        if (result < int.MinValue || result > int.MaxValue)
        {
            throw new BridgeProtocolException($"Expected a 32-bit integer value, but received {result}.");
        }
        return (int)result;
    }

    /// <summary>
    /// Converts a decoded MessagePack numeric value to a 64-bit signed integer.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The converted integer.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not an integer or is out of range.</exception>
    public static long AsInt64(this object? value)
    {
        return value switch
        {
            sbyte v => v,
            byte v => v,
            short v => v,
            ushort v => v,
            int v => v,
            uint v => v,
            long v => v,
            ulong v when v <= long.MaxValue => (long)v,
            float v when float.IsFinite(v) && v == MathF.Truncate(v) && v >= (float)long.MinValue && v < (float)long.MaxValue => (long)v,
            double v when double.IsFinite(v) && v == Math.Truncate(v) && v >= (double)long.MinValue && v < (double)long.MaxValue => (long)v,
            _ => throw new BridgeProtocolException(
                $"Expected an integer value, but received {(value == null ? "nil" : $"'{value}' ({value.GetType().Name})")}.")
        };
    }

    /// <summary>
    /// Converts a decoded MessagePack value to a <see cref="bool"/>.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The converted boolean.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not a boolean.</exception>
    public static bool AsBoolean(this object? value)
    {
        return value switch
        {
            bool boolean => boolean,
            _ => throw new BridgeProtocolException(
                $"Expected a boolean value, but received {(value == null ? "nil" : $"'{value}' ({value.GetType().Name})")}.")
        };
    }

    /// <summary>
    /// Converts a decoded MessagePack value to a <see cref="string"/>.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The converted string.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not a string.</exception>
    public static string AsString(this object? value)
    {
        return value switch
        {
            string text => text,
            _ => throw new BridgeProtocolException(
                $"Expected a string value, but received {(value == null ? "nil" : $"'{value}' ({value.GetType().Name})")}.")
        };
    }

    /// <summary>
    /// Converts a decoded MessagePack value to a byte array.
    /// Accepts MessagePack binary values and arrays of integer byte values.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The byte array.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not a binary or byte array.</exception>
    public static byte[] AsBytes(this object? value)
    {
        if (value is byte[] bytes)
        {
            return bytes;
        }

        if (value is object?[] array)
        {
            var result = new byte[array.Length];
            for (var i = 0; i < array.Length; i++)
            {
                var item = array[i].AsInt64();
                if (item < byte.MinValue || item > byte.MaxValue)
                {
                    throw new BridgeProtocolException($"Expected byte value at index {i}, but received {item}.");
                }
                result[i] = (byte)item;
            }
            return result;
        }

        throw new BridgeProtocolException(
            $"Expected a binary value or byte array, but received {(value == null ? "nil" : $"'{value}' ({value.GetType().Name})")}.");
    }

    /// <summary>
    /// Converts a decoded MessagePack value to an array of values.
    /// </summary>
    /// <param name="value">The decoded value.</param>
    /// <returns>The array.</returns>
    /// <exception cref="BridgeProtocolException">Thrown when the value is not an array.</exception>
    public static object?[] AsArray(this object? value)
    {
        return value as object?[] ?? throw new BridgeProtocolException(
            $"Expected an array value, but received {(value == null ? "nil" : $"'{value}' ({value.GetType().Name})")}.");
    }
}
