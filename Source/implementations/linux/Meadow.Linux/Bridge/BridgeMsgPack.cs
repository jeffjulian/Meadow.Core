using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Meadow.Bridge;

/// <summary>
/// Minimal MessagePack encoder/decoder helpers used by the Arduino Router client.
/// Supports the MessagePack subset used by Arduino Router and Arduino_RPClite:
/// nil, bool, integers, floats, strings, binary, arrays, and maps.
/// </summary>
public static class BridgeMsgPack
{
    /// <summary>
    /// Serializes a value into MessagePack bytes.
    /// Supported CLR values: <c>null</c>, <see cref="bool"/>, integral numeric types,
    /// <see cref="float"/>, <see cref="double"/>, <see cref="string"/>, <see cref="byte"/>[],
    /// arrays/lists of values, and string-keyed dictionaries (<see cref="IDictionary"/>,
    /// generic <see cref="IDictionary{TKey, TValue}"/>/<see cref="IReadOnlyDictionary{TKey, TValue}"/>
    /// implementations, and sequences of string-keyed <see cref="KeyValuePair{TKey, TValue}"/> entries).
    /// Map keys must be strings; non-string keys throw <see cref="NotSupportedException"/>.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    /// <returns>The MessagePack-encoded bytes.</returns>
    /// <exception cref="NotSupportedException">Thrown when a value or map key type is not supported.</exception>
    public static byte[] Serialize(object? value)
    {
        using var stream = new MemoryStream();
        Write(stream, value);
        return stream.ToArray();
    }

    /// <summary>
    /// Writes a value in MessagePack format to a stream.
    /// </summary>
    /// <param name="stream">The destination stream.</param>
    /// <param name="value">The value to write.</param>
    /// <exception cref="NotSupportedException">Thrown when a value or map key type is not supported.</exception>
    public static void Write(Stream stream, object? value)
    {
        if (stream == null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        switch (value)
        {
            case null:
                stream.WriteByte(0xC0);
                return;
            case bool boolean:
                stream.WriteByte(boolean ? (byte)0xC3 : (byte)0xC2);
                return;
            case string text:
                WriteString(stream, text);
                return;
            case byte[] bytes:
                WriteBinary(stream, bytes);
                return;
            case sbyte signedByte:
                WriteInteger(stream, signedByte);
                return;
            case byte unsignedByte:
                WriteInteger(stream, unsignedByte);
                return;
            case short shortValue:
                WriteInteger(stream, shortValue);
                return;
            case ushort unsignedShort:
                WriteInteger(stream, unsignedShort);
                return;
            case int intValue:
                WriteInteger(stream, intValue);
                return;
            case uint unsignedInt:
                WriteInteger(stream, unsignedInt);
                return;
            case long longValue:
                WriteInteger(stream, longValue);
                return;
            case ulong unsignedLong:
                WriteInteger(stream, unsignedLong);
                return;
            case float single:
                stream.WriteByte(0xCA);
                Span<byte> singleBytes = stackalloc byte[4];
                BinaryPrimitives.WriteSingleBigEndian(singleBytes, single);
                stream.Write(singleBytes);
                return;
            case double number:
                stream.WriteByte(0xCB);
                Span<byte> doubleBytes = stackalloc byte[8];
                BinaryPrimitives.WriteDoubleBigEndian(doubleBytes, number);
                stream.Write(doubleBytes);
                return;
            case IEnumerable enumerable:
                if (TryWriteMap(stream, enumerable))
                {
                    return;
                }
                WriteArray(stream, enumerable);
                return;
            default:
                throw new NotSupportedException(
                    $"MessagePack serialization does not support values of type '{value.GetType().FullName}'.");
        }
    }

    private static void WriteString(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var length = bytes.Length;

        if (length <= 31)
        {
            stream.WriteByte((byte)(0xA0 | length));
        }
        else if (length <= byte.MaxValue)
        {
            stream.WriteByte(0xD9);
            stream.WriteByte((byte)length);
        }
        else if (length <= ushort.MaxValue)
        {
            stream.WriteByte(0xDA);
            Span<byte> lengthBytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lengthBytes, (ushort)length);
            stream.Write(lengthBytes);
        }
        else
        {
            stream.WriteByte(0xDB);
            Span<byte> lengthBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)length);
            stream.Write(lengthBytes);
        }

        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteBinary(Stream stream, byte[] value)
    {
        var length = value.Length;

        if (length <= byte.MaxValue)
        {
            stream.WriteByte(0xC4);
            stream.WriteByte((byte)length);
        }
        else if (length <= ushort.MaxValue)
        {
            stream.WriteByte(0xC5);
            Span<byte> lengthBytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lengthBytes, (ushort)length);
            stream.Write(lengthBytes);
        }
        else
        {
            stream.WriteByte(0xC6);
            Span<byte> lengthBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)length);
            stream.Write(lengthBytes);
        }

        stream.Write(value, 0, value.Length);
    }

    private static void WriteArray(Stream stream, IEnumerable enumerable)
    {
        var items = new List<object?>();
        foreach (var item in enumerable)
        {
            items.Add(item);
        }

        var count = items.Count;
        if (count <= 15)
        {
            stream.WriteByte((byte)(0x90 | count));
        }
        else if (count <= ushort.MaxValue)
        {
            stream.WriteByte(0xDC);
            Span<byte> lengthBytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lengthBytes, (ushort)count);
            stream.Write(lengthBytes);
        }
        else
        {
            stream.WriteByte(0xDD);
            Span<byte> lengthBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)count);
            stream.Write(lengthBytes);
        }

        foreach (var item in items)
        {
            Write(stream, item);
        }
    }

    private static bool TryWriteMap(Stream stream, IEnumerable enumerable)
    {
        if (enumerable is IDictionary dictionary)
        {
            WriteMap(stream, dictionary);
            return true;
        }

        if (!TryGetDictionaryKeyType(enumerable.GetType(), out var keyType))
        {
            return false;
        }

        if (keyType != typeof(string))
        {
            throw new NotSupportedException(
                $"MessagePack map keys must be strings, but received a dictionary with key type '{keyType.FullName}'.");
        }

        WriteMapFromKeyValuePairs(stream, enumerable);
        return true;
    }

    private static bool TryGetDictionaryKeyType(Type type, out Type keyType)
    {
        Type? keyValuePairEnumerableElementType = null;
        foreach (var iface in type.GetInterfaces())
        {
            if (!iface.IsGenericType)
            {
                continue;
            }

            var definition = iface.GetGenericTypeDefinition();
            if (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
            {
                keyType = iface.GetGenericArguments()[0];
                return true;
            }

            if (definition == typeof(IEnumerable<>))
            {
                var elementType = iface.GetGenericArguments()[0];
                if (elementType.IsGenericType && elementType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
                {
                    keyValuePairEnumerableElementType ??= elementType;
                }
            }
        }

        if (keyValuePairEnumerableElementType != null)
        {
            keyType = keyValuePairEnumerableElementType.GetGenericArguments()[0];
            return true;
        }

        keyType = typeof(object);
        return false;
    }

    private static void WriteMap(Stream stream, IDictionary dictionary)
    {
        var entries = new List<KeyValuePair<string, object?>>(dictionary.Count);
        var enumerator = dictionary.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                AddMapEntry(entries, enumerator.Key, enumerator.Value);
            }
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }

        WriteMapEntries(stream, entries);
    }

    private static void WriteMapFromKeyValuePairs(Stream stream, IEnumerable enumerable)
    {
        var entries = new List<KeyValuePair<string, object?>>();
        foreach (var item in enumerable)
        {
            if (item == null)
            {
                throw new NotSupportedException("MessagePack map entries must not be null.");
            }

            if (item is DictionaryEntry entry)
            {
                AddMapEntry(entries, entry.Key, entry.Value);
                continue;
            }

            var itemType = item.GetType();
            if (!itemType.IsGenericType || itemType.GetGenericTypeDefinition() != typeof(KeyValuePair<,>))
            {
                throw new NotSupportedException(
                    $"MessagePack map entry of type '{itemType.FullName}' is not a key/value pair.");
            }

            var arguments = itemType.GetGenericArguments();
            if (arguments[0] != typeof(string))
            {
                throw new NotSupportedException(
                    $"MessagePack map keys must be strings, but received key type '{arguments[0].FullName}'.");
            }

            var key = itemType.GetProperty("Key")?.GetValue(item);
            var value = itemType.GetProperty("Value")?.GetValue(item);
            AddMapEntry(entries, key, value);
        }

        WriteMapEntries(stream, entries);
    }

    private static void AddMapEntry(List<KeyValuePair<string, object?>> entries, object? key, object? value)
    {
        if (key is not string stringKey)
        {
            throw new NotSupportedException(
                $"MessagePack map keys must be strings, but received key of type '{key?.GetType().FullName ?? "null"}'.");
        }

        entries.Add(new KeyValuePair<string, object?>(stringKey, value));
    }

    private static void WriteMapEntries(Stream stream, IReadOnlyList<KeyValuePair<string, object?>> items)
    {
        var count = items.Count;

        if (count <= 15)
        {
            stream.WriteByte((byte)(0x80 | count));
        }
        else if (count <= ushort.MaxValue)
        {
            stream.WriteByte(0xDE);
            Span<byte> lengthBytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(lengthBytes, (ushort)count);
            stream.Write(lengthBytes);
        }
        else
        {
            stream.WriteByte(0xDF);
            Span<byte> lengthBytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)count);
            stream.Write(lengthBytes);
        }

        foreach (var entry in items)
        {
            WriteString(stream, entry.Key);
            Write(stream, entry.Value);
        }
    }

    private static void WriteInteger(Stream stream, long value)
    {
        if (value >= 0)
        {
            if (value <= 0x7F)
            {
                stream.WriteByte((byte)value);
            }
            else if (value <= byte.MaxValue)
            {
                stream.WriteByte(0xCC);
                stream.WriteByte((byte)value);
            }
            else if (value <= ushort.MaxValue)
            {
                stream.WriteByte(0xCD);
                Span<byte> bytes = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
                stream.Write(bytes);
            }
            else if (value <= uint.MaxValue)
            {
                stream.WriteByte(0xCE);
                Span<byte> bytes = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
                stream.Write(bytes);
            }
            else
            {
                stream.WriteByte(0xCF);
                Span<byte> bytes = stackalloc byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(bytes, (ulong)value);
                stream.Write(bytes);
            }
            return;
        }

        if (value >= -32)
        {
            stream.WriteByte(unchecked((byte)(sbyte)value));
        }
        else if (value >= sbyte.MinValue)
        {
            stream.WriteByte(0xD0);
            stream.WriteByte(unchecked((byte)(sbyte)value));
        }
        else if (value >= short.MinValue)
        {
            stream.WriteByte(0xD1);
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(bytes, (short)value);
            stream.Write(bytes);
        }
        else if (value >= int.MinValue)
        {
            stream.WriteByte(0xD2);
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, (int)value);
            stream.Write(bytes);
        }
        else
        {
            stream.WriteByte(0xD3);
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            stream.Write(bytes);
        }
    }

    private static void WriteInteger(Stream stream, ulong value)
    {
        if (value <= long.MaxValue)
        {
            WriteInteger(stream, (long)value);
            return;
        }

        stream.WriteByte(0xCF);
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
