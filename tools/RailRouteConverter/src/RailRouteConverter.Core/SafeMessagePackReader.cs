using System.Buffers;
using MessagePack;
using MessagePack.Formatters;

namespace RailRouteConverter;

internal sealed record OpaqueMessagePackExtension(sbyte TypeCode, byte[] Data);
internal sealed record DynamicMapEntry(object? Key, object? Value);
internal sealed class DynamicMap : List<DynamicMapEntry>;

internal static class SafeMessagePackReader
{
    public static object? Read(byte[] bytes, ReaderLimits limits)
    {
        var reader = new MessagePackReader(new ReadOnlySequence<byte>(bytes));
        var count = 0;
        var result = ReadValue(ref reader, limits, 0, ref count, "$", out _);
        if (!reader.End) throw new MapReadException("Trailing MessagePack data is not permitted.", "$<trailing>");
        return result;
    }

    public static object? Read(ref MessagePackReader reader, ReaderLimits limits)
    {
        var count = 0;
        return ReadValue(ref reader, limits, 0, ref count, "$", out _);
    }

    private static object? ReadValue(
        ref MessagePackReader reader, ReaderLimits limits, int depth, ref int total, string path, out bool isMapKey)
    {
        isMapKey = false;
        if (depth > limits.MaxDepth) throw new MapReadException($"MessagePack nesting exceeds {limits.MaxDepth}.", path);
        if (++total > limits.MaxTotalValues) throw new MapReadException($"MessagePack total value count exceeds {limits.MaxTotalValues}.", path);
        switch (reader.NextMessagePackType)
        {
            case MessagePackType.Nil:
                reader.ReadNil();
                return null;
            case MessagePackType.Boolean:
                return reader.ReadBoolean();
            case MessagePackType.Integer:
                var code = reader.NextCode;
                return code >= MessagePackCode.MinNegativeFixInt || code is >= 0xD0 and <= 0xD3
                    ? reader.ReadInt64() : reader.ReadUInt64();
            case MessagePackType.Float:
                return reader.ReadDouble();
            case MessagePackType.String:
                var text = reader.ReadString();
                if (text?.Length > limits.MaxStringCharacters) throw new MapReadException("MessagePack string exceeds the configured limit.", path);
                return text;
            case MessagePackType.Binary:
                var binary = reader.ReadBytes();
                if (binary is null) return null;
                if (binary.Value.Length > limits.MaxFileBytes) throw new MapReadException("MessagePack binary value exceeds the configured file limit.", path);
                return binary.Value.ToArray();
            case MessagePackType.Array:
                var arrayCount = reader.ReadArrayHeader();
                CheckCollection(arrayCount, limits, path);
                var array = new object?[arrayCount];
                for (var i = 0; i < arrayCount; i++) array[i] = ReadValue(ref reader, limits, depth + 1, ref total, $"{path}[{i}]", out _);
                return array;
            case MessagePackType.Map:
                var mapCount = reader.ReadMapHeader();
                CheckCollection(mapCount, limits, path);
                var map = new DynamicMap();
                for (var i = 0; i < mapCount; i++)
                {
                    var key = ReadValue(ref reader, limits, depth + 1, ref total, $"{path}.<key:{i}>", out _);
                    var value = ReadValue(ref reader, limits, depth + 1, ref total, $"{path}.{KeySegment(key, i)}", out _);
                    map.Add(new(key, value));
                }
                return map;
            case MessagePackType.Extension:
                var extension = reader.ReadExtensionFormat();
                if (extension.Data.Length > limits.MaxFileBytes) throw new MapReadException("MessagePack extension exceeds the configured file limit.", path);
                return new OpaqueMessagePackExtension(extension.TypeCode, extension.Data.ToArray());
            default:
                throw new MapReadException($"Unsupported MessagePack token {reader.NextMessagePackType}.", path);
        }
    }

    private static void CheckCollection(int count, ReaderLimits limits, string path)
    {
        if (count > limits.MaxCollectionItems) throw new MapReadException($"Collection has {count} items; maximum is {limits.MaxCollectionItems}.", path);
    }

    private static string KeySegment(object? key, int index)
    {
        var value = key?.ToString() ?? $"null:{index}";
        return value.Length <= 80 ? value : value[..80];
    }
}

/// <summary>
/// Materializes arbitrary MessagePack without constructing hash tables. Rail Route contracts
/// may use arrays/maps as keys, which the stock object formatter cannot safely represent as a
/// Dictionary. MessagePackSerializer still unwraps LZ4 before invoking this formatter.
/// </summary>
#pragma warning disable MsgPack013 // Per-read limits intentionally require a constructed formatter.
internal sealed class SafeDynamicObjectFormatter(ReaderLimits limits) : IMessagePackFormatter<object?>
{
    public void Serialize(ref MessagePackWriter writer, object? value, MessagePackSerializerOptions options) =>
        throw new NotSupportedException("The safe dynamic formatter is read-only.");

    public object? Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) =>
        SafeMessagePackReader.Read(ref reader, limits);
}
#pragma warning restore MsgPack013
