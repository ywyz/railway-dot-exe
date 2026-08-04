using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;

namespace RailRouteConverter;

public sealed class MapInputReader
{
    public ConversionDocument Read(string inputPath, ReadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        options ??= new ReadOptions();
        if (options.LicenseStatus == LicenseStatus.AuthorizedForRedistribution &&
            (string.IsNullOrWhiteSpace(options.LicenseExpression) || string.IsNullOrWhiteSpace(options.AuthorizationEvidence)))
            throw new ArgumentException("Redistribution authorization requires both a license expression and authorization evidence.", nameof(options));
        var fullPath = Path.GetFullPath(inputPath);
        var file = new FileInfo(fullPath);
        if (!file.Exists)
            throw new FileNotFoundException("Rail Route map input was not found.", fullPath);
        if (file.Length > options.Limits.MaxFileBytes)
            throw new MapReadException($"Input is {file.Length} bytes; maximum is {options.Limits.MaxFileBytes} bytes.", "$");

        var bytes = File.ReadAllBytes(fullPath);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var workshopId = InferWorkshopId(file.Directory);
        var kind = DetectKind(file.Name, bytes);

        return kind switch
        {
            RailRouteInputKind.LegacyLevelText => ReadLegacy(file, bytes, sha256, workshopId, options),
            RailRouteInputKind.SavedMapMessagePack => ReadSavedMap(file, bytes, sha256, workshopId, options),
            _ => throw new MapReadException("Input is neither a recognized level.txt nor savedMap.bytes map.", "$")
        };
    }

    public static RailRouteInputKind DetectKind(string fileName, ReadOnlySpan<byte> bytes)
    {
        if (fileName.Equals("level.txt", StringComparison.OrdinalIgnoreCase))
            return RailRouteInputKind.LegacyLevelText;
        if (fileName.Equals("savedMap.bytes", StringComparison.OrdinalIgnoreCase))
            return RailRouteInputKind.SavedMapMessagePack;
        if (bytes.IndexOf("+++stations"u8) >= 0)
            return RailRouteInputKind.LegacyLevelText;
        if (bytes.Length > 0 && IsMessagePackPrefix(bytes[0]))
            return RailRouteInputKind.SavedMapMessagePack;
        return RailRouteInputKind.Unknown;
    }

    private static bool IsMessagePackPrefix(byte value) =>
        value is >= 0x80 and <= 0x9F // fixed map / array
            or 0xC7 or 0xC8 or 0xC9 // extension envelopes, including MessagePack-CSharp LZ4
            or 0xD4 or 0xD5 or 0xD6 or 0xD7 or 0xD8
            or 0xDC or 0xDD or 0xDE or 0xDF;

    private static ConversionDocument ReadLegacy(
        FileInfo file, byte[] bytes, string sha256, string? workshopId, ReadOptions options)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new MapReadException("level.txt must be valid UTF-8.", "$", ex);
        }

        if (text.Length > options.Limits.MaxStringCharacters)
            throw new MapReadException("Decoded level.txt exceeds the configured character limit.", "$");

        var parser = new LegacyLevelParser(options.Limits);
        var parsed = parser.Parse(text);
        return new ConversionDocument
        {
            Source = CreateMetadata(file, RailRouteInputKind.LegacyLevelText, sha256, workshopId, options) with
            {
                MapName = parsed.MapName,
                MapUuid = parsed.MapUuid
            },
            Topology = parsed.Topology,
            Diagnostics = parsed.Diagnostics,
            ParsedPayload = parsed
        };
    }

    private static ConversionDocument ReadSavedMap(
        FileInfo file, byte[] bytes, string sha256, string? workshopId, ReadOptions options)
    {
        object? payload;
        try
        {
            var resolver = CompositeResolver.Create(
                new IMessagePackFormatter[] { new SafeDynamicObjectFormatter(options.Limits) },
                new IFormatterResolver[] { ContractlessStandardResolver.Instance });
            var messagePackOptions = MessagePackSerializerOptions.Standard
                .WithResolver(resolver)
                .WithCompression(MessagePackCompression.Lz4BlockArray)
                .WithSecurity(MessagePackSecurity.UntrustedData);
            payload = MessagePackSerializer.Deserialize<object?>(bytes, messagePackOptions);
        }
        catch (Exception ex) when (ex is MessagePackSerializationException or InvalidOperationException or EndOfStreamException)
        {
            try
            {
                // Some Rail Route versions contain application-specific extension values that
                // the generic MessagePack object formatter cannot materialize. Read them as
                // opaque data instead of activating or interpreting their type code.
                payload = SafeMessagePackReader.Read(bytes, options.Limits);
            }
            catch (Exception fallback) when (fallback is MessagePackSerializationException or InvalidOperationException or EndOfStreamException or MapReadException)
            {
                throw new MapReadException($"savedMap.bytes is not valid supported MessagePack data: {fallback.Message}", "$", fallback);
            }
        }

        var validator = new DynamicPayloadValidator(options.Limits);
        validator.Validate(payload);
        var mapper = new SavedMapMapper();
        var mapped = mapper.Map(payload);
        return new ConversionDocument
        {
            Source = CreateMetadata(file, RailRouteInputKind.SavedMapMessagePack, sha256, workshopId, options) with
            {
                MapName = mapped.MapName,
                MapUuid = mapped.MapUuid,
                Author = mapped.Author,
                GameVersion = mapped.GameVersion
            },
            Topology = mapped.Topology,
            Diagnostics = mapped.Diagnostics,
            ParsedPayload = payload
        };
    }

    private static SourceMetadata CreateMetadata(
        FileInfo file, RailRouteInputKind kind, string sha256, string? workshopId, ReadOptions options) => new()
    {
        InputFileName = file.Name,
        InputKind = kind,
        FileSize = file.Length,
        Sha256 = sha256,
        WorkshopId = workshopId,
        LicenseStatus = options.LicenseStatus,
        LicenseExpression = options.LicenseExpression,
        AuthorizationEvidence = options.AuthorizationEvidence
    };

    private static string? InferWorkshopId(DirectoryInfo? directory)
    {
        for (var current = directory; current is not null; current = current.Parent)
            if (current.Name.Length is >= 6 and <= 20 && current.Name.All(char.IsAsciiDigit))
                return current.Name;
        return null;
    }
}

internal sealed class DynamicPayloadValidator(ReaderLimits limits)
{
    private int _items;

    public void Validate(object? value) => Visit(value, "$", 0);

    private void Visit(object? value, string path, int depth)
    {
        if (depth > limits.MaxDepth)
            throw new MapReadException($"MessagePack nesting exceeds {limits.MaxDepth}.", path);
        if (++_items > limits.MaxTotalValues)
            throw new MapReadException($"MessagePack total value count exceeds {limits.MaxTotalValues}.", path);

        switch (value)
        {
            case string text when text.Length > limits.MaxStringCharacters:
                throw new MapReadException($"String exceeds {limits.MaxStringCharacters} characters.", path);
            case IDictionary dictionary:
                if (dictionary.Count > limits.MaxCollectionItems)
                    throw new MapReadException("Map collection exceeds the configured item limit.", path);
                var index = 0;
                foreach (DictionaryEntry pair in dictionary)
                {
                    Visit(pair.Key, $"{path}.<key:{index}>", depth + 1);
                    Visit(pair.Value, $"{path}.{SafeSegment(pair.Key)}", depth + 1);
                    index++;
                }
                break;
            case DynamicMap map:
                if (map.Count > limits.MaxCollectionItems)
                    throw new MapReadException("Map collection exceeds the configured item limit.", path);
                for (var mapIndex = 0; mapIndex < map.Count; mapIndex++)
                {
                    Visit(map[mapIndex].Key, $"{path}.<key:{mapIndex}>", depth + 1);
                    Visit(map[mapIndex].Value, $"{path}.{SafeSegment(map[mapIndex].Key)}", depth + 1);
                }
                break;
            case IEnumerable enumerable when value is not byte[]:
                var itemIndex = 0;
                foreach (var item in enumerable)
                {
                    if (itemIndex >= limits.MaxCollectionItems)
                        throw new MapReadException("Array exceeds the configured item limit.", path);
                    Visit(item, $"{path}[{itemIndex++}]", depth + 1);
                }
                break;
        }
    }

    private static string SafeSegment(object? key)
    {
        var value = Convert.ToString(key, CultureInfo.InvariantCulture) ?? "null";
        return value.Length <= 80 ? value : value[..80];
    }
}
