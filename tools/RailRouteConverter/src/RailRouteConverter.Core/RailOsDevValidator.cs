using System.Globalization;
using System.Text;

namespace RailRouteConverter;

public sealed record RailOsDevValidation(
    bool IsValid,
    int ActiveElements,
    int InactiveElements,
    int NamedPlatforms,
    int TextElements,
    IReadOnlyList<string> Errors);

/// <summary>
/// Independent, bounds-checked mirror of RailOS FileIntegrityCheck and LinkTrack
/// adjacency rules for draft .dev files.
/// </summary>
public sealed class RailOsDevValidator
{
    private const int MaxTopologyErrors = 10_000;

    public RailOsDevValidation Validate(string path)
    {
        var errors = new List<string>();
        var activeCount = 0;
        var inactiveCount = 0;
        var namedPlatformCount = 0;
        var textCount = 0;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new BinaryReader(stream, RailOsTextEncoding.Value, leaveOpen: false);
            ReadNulLine(reader, "version");
            ReadIntLine(reader, "horizontal display offset", -1_000_000, 1_000_000);
            ReadIntLine(reader, "vertical display offset", -1_000_000, 1_000_000);
            activeCount = ReadIntLine(reader, "active element count", 0, 1_000_000);
            var marker = ReadNulLine(reader, "active marker");
            if (marker is not "**Active elements**" and not "**Active elements**1")
                throw new InvalidDataException("active marker is invalid");
            var activeElements = new List<ActiveElement>(activeCount);
            var activeCoordinates = new HashSet<(int X, int Y)>();
            for (var index = 0; index < activeCount; index++)
            {
                var element = ReadActive(reader, index);
                if (!activeCoordinates.Add((element.X, element.Y)))
                    throw new InvalidDataException($"active[{index}] duplicates active coordinate ({element.X},{element.Y})");
                activeElements.Add(element);
            }
            inactiveCount = ReadIntLine(reader, "inactive element count", 0, 1_000_000);
            if (ReadNulLine(reader, "inactive marker") != "**Inactive elements**")
                throw new InvalidDataException("inactive marker is invalid");
            var inactiveElements = new List<InactiveElement>(inactiveCount);
            var inactiveKeys = new HashSet<(int X, int Y, int SpeedTag)>();
            for (var index = 0; index < inactiveCount; index++)
            {
                Expect(reader, index, $"inactive[{index}].index");
                var speedTag = ReadIntLine(reader, $"inactive[{index}].speedTag", 0, 146);
                if (speedTag == 17) throw new InvalidDataException($"inactive[{index}] uses reserved speed tag 17");
                var x = ReadIntLine(reader, $"inactive[{index}].x", -1_000_001, 999_999);
                var y = ReadIntLine(reader, $"inactive[{index}].y", -1_000_001, 999_999);
                var name = ReadNulLine(reader, $"inactive[{index}].name");
                var inactiveMarker = ReadNulLine(reader, $"inactive[{index}].marker");
                if (inactiveMarker != "******") throw new InvalidDataException($"inactive[{index}] marker is invalid");
                if (!inactiveKeys.Add((x, y, speedTag)))
                    throw new InvalidDataException($"inactive[{index}] duplicates speed tag {speedTag} at ({x},{y})");
                inactiveElements.Add(new(index, speedTag, x, y, name));
            }
            namedPlatformCount = ValidatePlatformPairs(activeElements, inactiveElements);
            textCount = ReadIntLine(reader, "text element count", 0, 1_000_000);
            for (var index = 0; index < textCount; index++)
            {
                ReadIntLine(reader, $"text[{index}].hPos", -16_000_000, 16_000_000);
                ReadIntLine(reader, $"text[{index}].vPos", -16_000_000, 16_000_000);
                var text = ReadNulLine(reader, $"text[{index}].text");
                if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException($"text[{index}] is empty");
                ReadNulLine(reader, $"text[{index}].fontName");
                ReadIntLine(reader, $"text[{index}].fontSize", 1, 1_000);
                ReadIntLine(reader, $"text[{index}].fontColour", int.MinValue, int.MaxValue);
                ReadIntLine(reader, $"text[{index}].fontCharset", 0, 255);
                ReadIntLine(reader, $"text[{index}].fontStyle", 0, 15);
            }
            var preferred = ReadIntLine(reader, "preferred direction count", 0, 1_000_000);
            if (preferred != 0) throw new InvalidDataException("draft validator currently permits zero preferred directions only");
            while (stream.Position < stream.Length && char.IsWhiteSpace((char)reader.ReadByte())) { }
            if (stream.Position < stream.Length) throw new InvalidDataException("unexpected trailing data");
            ValidateTopology(activeElements, errors);
            return new(errors.Count == 0, activeCount, inactiveCount, namedPlatformCount, textCount, errors);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException or FormatException)
        {
            errors.Add(ex.Message);
            return new(false, activeCount, inactiveCount, namedPlatformCount, textCount, errors);
        }
    }

    private static ActiveElement ReadActive(BinaryReader reader, int index)
    {
        Expect(reader, index, $"active[{index}].index");
        var tag = ReadIntLine(reader, $"active[{index}].speedTag", 0, 159);
        if (tag == 17) throw new InvalidDataException($"active[{index}] uses reserved speed tag 17");
        if (!RailOsTrackCatalog.TryGetDefinition(tag, out _))
            throw new InvalidDataException($"active[{index}] uses unknown or non-track speed tag {tag}");
        var x = ReadIntLine(reader, $"active[{index}].x", -1_000_001, 999_999);
        var y = ReadIntLine(reader, $"active[{index}].y", -1_000_001, 999_999);
        if (tag is >= 88 and <= 95)
        {
            ReadIntLine(reader, $"active[{index}].connectionLink", -1, 3);
            ReadIntLine(reader, $"active[{index}].connection", -1, 999_999);
        }
        if (RailOsTrackCatalog.RequiresAttribute(tag))
            ReadIntLine(reader, $"active[{index}].attribute", -1, 5);
        if (RailOsTrackCatalog.IsSignal(tag)) ReadIntLine(reader, $"active[{index}].callingOn", 0, 1);
        ReadIntLine(reader, $"active[{index}].length01", -1, 999_999);
        ReadIntLine(reader, $"active[{index}].length23", -1, 999_999);
        ReadIntLine(reader, $"active[{index}].speed01", -1, 999_999);
        ReadIntLine(reader, $"active[{index}].speed23", -1, 999_999);
        var location = ReadNulLine(reader, $"active[{index}].location");
        var activeName = ReadNulLine(reader, $"active[{index}].activeName");
        var marker = ReadNulLine(reader, $"active[{index}].marker");
        if (marker.Length < 6) throw new InvalidDataException($"active[{index}] marker is too short");
        var platformMarker = marker.IndexOf("|P=", StringComparison.Ordinal);
        string? platform = null;
        if (platformMarker >= 0)
        {
            platform = marker[(platformMarker + 3)..];
            if (platform.Length == 0 || platform.Contains('|', StringComparison.Ordinal))
                throw new InvalidDataException($"active[{index}] platform marker is invalid");
            if (activeName.Length == 0)
                throw new InvalidDataException($"active[{index}] has a platform marker but no operational location name");
        }
        return new(index, tag, x, y, location, activeName, platform);
    }

    private static void ValidateTopology(IReadOnlyList<ActiveElement> elements, List<string> errors)
    {
        var byCoordinate = elements.ToDictionary(element => (element.X, element.Y));
        foreach (var element in elements)
        {
            if (!RailOsTrackCatalog.TryGetDefinition(element.SpeedTag, out var definition))
            {
                AddTopologyError(errors, $"active[{element.Index}] uses unknown speed tag {element.SpeedTag}");
                continue;
            }

            foreach (var direction in RailOsTrackCatalog.EachDirection(definition.AdjacentDirections))
            {
                var offset = RailOsTrackCatalog.Offset(direction);
                var neighbourCoordinate = (X: element.X + offset.X, Y: element.Y + offset.Y);
                if (!byCoordinate.TryGetValue(neighbourCoordinate, out var neighbour))
                {
                    AddTopologyError(errors,
                        $"active[{element.Index}] tag {element.SpeedTag} link {direction} points to missing active coordinate " +
                        $"({neighbourCoordinate.X},{neighbourCoordinate.Y})");
                    continue;
                }

                if (!RailOsTrackCatalog.TryGetDefinition(neighbour.SpeedTag, out var neighbourDefinition))
                {
                    AddTopologyError(errors,
                        $"active[{element.Index}] tag {element.SpeedTag} link {direction} reaches active[{neighbour.Index}] " +
                        $"with unknown speed tag {neighbour.SpeedTag}");
                    continue;
                }

                var reciprocal = RailOsTrackCatalog.Reciprocal(direction);
                if (!neighbourDefinition.AdjacentDirections.HasFlag(reciprocal))
                    AddTopologyError(errors,
                        $"active[{element.Index}] tag {element.SpeedTag} link {direction} reaches active[{neighbour.Index}] " +
                        $"tag {neighbour.SpeedTag}, which has no reciprocal {reciprocal} link");
            }
        }
    }

    private static void AddTopologyError(List<string> errors, string message)
    {
        if (errors.Count < MaxTopologyErrors)
        {
            errors.Add(message);
            return;
        }
        if (errors.Count == MaxTopologyErrors)
            errors.Add($"topology validation stopped after {MaxTopologyErrors} errors");
    }

    private static int ValidatePlatformPairs(
        IReadOnlyList<ActiveElement> activeElements,
        IReadOnlyList<InactiveElement> inactiveElements)
    {
        var namedPlatforms = activeElements.Where(element => element.Platform is not null).ToList();
        foreach (var platform in namedPlatforms)
        {
            var matches = inactiveElements.Where(inactive =>
                inactive.X == platform.X && inactive.Y == platform.Y && inactive.SpeedTag is >= 76 and <= 79).ToList();
            if (matches.Count != 1)
                throw new InvalidDataException($"active[{platform.Index}] platform requires exactly one inactive platform at ({platform.X},{platform.Y}); found {matches.Count}");
            var inactive = matches[0];
            if (!IsPlatformAllowed(platform.SpeedTag, inactive.SpeedTag))
                throw new InvalidDataException($"inactive[{inactive.Index}] platform tag {inactive.SpeedTag} is incompatible with active speed tag {platform.SpeedTag}");
            if (!string.Equals(platform.Location, inactive.Name, StringComparison.Ordinal) ||
                !string.Equals(platform.ActiveName, inactive.Name, StringComparison.Ordinal))
                throw new InvalidDataException($"inactive[{inactive.Index}] platform name does not match active[{platform.Index}] location names");
        }

        foreach (var inactive in inactiveElements.Where(element => element.SpeedTag is >= 76 and <= 79))
        {
            var matches = namedPlatforms.Count(active => active.X == inactive.X && active.Y == inactive.Y);
            if (matches != 1)
                throw new InvalidDataException($"inactive[{inactive.Index}] platform has no unique named active platform at ({inactive.X},{inactive.Y})");
        }
        return namedPlatforms.Count;
    }

    private static bool IsPlatformAllowed(int activeSpeedTag, int platformSpeedTag) => platformSpeedTag switch
    {
        76 => activeSpeedTag is 1 or 9 or 10 or 30 or 31 or 60 or 61 or 68 or 69 or 77 or 125 or 126 or 129 or 145,
        77 => activeSpeedTag is 1 or 7 or 8 or 28 or 29 or 60 or 61 or 68 or 69 or 76 or 125 or 126 or 129 or 145,
        78 => activeSpeedTag is 2 or 12 or 14 or 33 or 35 or 62 or 63 or 70 or 71 or 79 or 127 or 128 or 130 or 146,
        79 => activeSpeedTag is 2 or 11 or 13 or 32 or 34 or 62 or 63 or 70 or 71 or 78 or 127 or 128 or 130 or 146,
        _ => false
    };

    private sealed record ActiveElement(
        int Index, int SpeedTag, int X, int Y, string Location, string ActiveName, string? Platform);
    private sealed record InactiveElement(int Index, int SpeedTag, int X, int Y, string Name);

    private static int ReadIntLine(BinaryReader reader, string field, int min, int max)
    {
        var text = ReadLine(reader, field).Trim();
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
            throw new InvalidDataException($"{field} is outside {min}..{max}");
        return value;
    }

    private static void Expect(BinaryReader reader, int expected, string field)
    {
        var actual = ReadIntLine(reader, field, expected, expected);
        if (actual != expected) throw new InvalidDataException($"{field} expected {expected}, got {actual}");
    }

    private static string ReadNulLine(BinaryReader reader, string field)
    {
        var bytes = new List<byte>();
        while (true)
        {
            var value = reader.ReadByte();
            if (value == 0) break;
            if (value is 10 or 13) throw new InvalidDataException($"{field} is missing its NUL delimiter");
            bytes.Add(value);
        }
        ConsumeNewline(reader, field);
        return RailOsTextEncoding.Value.GetString(bytes.ToArray());
    }

    private static string ReadLine(BinaryReader reader, string field)
    {
        var bytes = new List<byte>();
        while (true)
        {
            var value = reader.ReadByte();
            if (value == 10) break;
            if (value != 13) bytes.Add(value);
        }
        if (bytes.Count == 0) throw new InvalidDataException($"{field} is empty");
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static void ConsumeNewline(BinaryReader reader, string field)
    {
        var value = reader.ReadByte();
        if (value == 13) value = reader.ReadByte();
        if (value != 10) throw new InvalidDataException($"{field} is not followed by a newline");
    }
}
