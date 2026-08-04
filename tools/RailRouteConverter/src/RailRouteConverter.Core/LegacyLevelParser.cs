using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RailRouteConverter;

internal sealed record LegacyParseResult(
    string? MapName,
    string? MapUuid,
    RailTopology Topology,
    IReadOnlyList<Diagnostic> Diagnostics);

internal sealed partial class LegacyLevelParser(ReaderLimits limits)
{
    private static readonly HashSet<char> SupportedTrackGlyphs = ['-', '|', '/', '\\', '+', '<', '>', '^', 'v', '~'];

    public LegacyParseResult Parse(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
            throw new MapReadException("level.txt has no metadata header.", "$[0]");

        string? mapName;
        string? mapUuid;
        if (lines[0].TrimStart().StartsWith('{'))
        {
            try
            {
                using var metadata = JsonDocument.Parse(lines[0]);
                var root = metadata.RootElement;
                mapName = root.TryGetProperty("Name", out var name) ? name.GetString() : null;
                mapUuid = root.TryGetProperty("Uuid", out var uuid) ? uuid.GetString() : null;
            }
            catch (JsonException error)
            {
                throw new MapReadException($"Legacy JSON metadata is invalid: {error.Message}", "$[0]");
            }
        }
        else
        {
            var header = lines[0].Split('|', StringSplitOptions.TrimEntries);
            mapName = header.ElementAtOrDefault(0);
            mapUuid = header.ElementAtOrDefault(1);
        }
        if (!string.IsNullOrWhiteSpace(mapUuid) && !Guid.TryParse(mapUuid, out _))
            throw new MapReadException("Legacy map UUID is not a valid GUID.", "$[0].uuid");

        var diagnostics = new List<Diagnostic>();
        var sectionStarts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
            if (lines[i].StartsWith("+++", StringComparison.Ordinal))
                sectionStarts[lines[i].Trim()] = i;

        if (!sectionStarts.TryGetValue("+++stations", out var stationsStart))
            throw new MapReadException("Legacy map is missing the +++stations section.", "$.sections");

        var gridRows = lines.Skip(1).Take(stationsStart - 1).ToArray();
        var stations = ParseStations(lines, stationsStart + 1, NextSection(sectionStarts, stationsStart, lines.Length), diagnostics);
        var (nodes, edges) = ParseGrid(gridRows, stations, diagnostics);
        var timetableStart = sectionStarts.GetValueOrDefault("+++timetable", -1);
        var services = timetableStart < 0 ? [] : ParseTimetable(lines, timetableStart + 1, stations, diagnostics);

        if (nodes.Count == 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_LEGACY_NO_SUPPORTED_TRACK",
                "No unambiguous ASCII track glyphs were mapped. Legacy proprietary glyphs remain Unknown.", "$.grid"));

        return new(mapName, mapUuid, new RailTopology { Nodes = nodes, Edges = edges, Services = services }, diagnostics);
    }

    private static int NextSection(Dictionary<string, int> sections, int after, int fallback) =>
        sections.Values.Where(value => value > after).DefaultIfEmpty(fallback).Min();

    private static Dictionary<string, (string Name, string? Platform)> ParseStations(
        string[] lines, int start, int end, List<Diagnostic> diagnostics)
    {
        var stations = new Dictionary<string, (string, string?)>(StringComparer.OrdinalIgnoreCase);
        for (var i = start; i < end; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var match = StationLine().Match(lines[i]);
            if (!match.Success)
            {
                diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_LEGACY_STATION_UNKNOWN",
                    "Station definition was retained as Unknown.", $"$.stations[{i - start}]"));
                continue;
            }
            stations[match.Groups["id"].Value] = (match.Groups["name"].Value.Trim(), null);
        }
        return stations;
    }

    private (List<TrackNode> Nodes, List<TrackEdge> Edges) ParseGrid(
        string[] rows,
        Dictionary<string, (string Name, string? Platform)> stations,
        List<Diagnostic> diagnostics)
    {
        var nodes = new List<TrackNode>();
        var byPosition = new Dictionary<(int X, int Y), TrackNode>();
        var unknownGlyphCount = 0;
        for (var y = 0; y < rows.Length; y++)
        {
            if (rows[y].Length > limits.MaxStringCharacters)
                throw new MapReadException("Legacy grid row exceeds the configured string limit.", $"$.grid[{y}]");
            for (var x = 0; x < rows[y].Length; x++)
            {
                var glyph = rows[y][x];
                if (!SupportedTrackGlyphs.Contains(glyph))
                {
                    if (!char.IsWhiteSpace(glyph) && !char.IsAsciiLetterOrDigit(glyph) && glyph is not '_' and not '~')
                        unknownGlyphCount++;
                    continue;
                }

                var id = $"legacy:{x},{y}";
                var node = new TrackNode
                {
                    Id = id,
                    Position = new(x, y),
                    Kind = glyph switch { '+' => TrackNodeKind.Crossing, '~' => TrackNodeKind.Portal, _ => TrackNodeKind.Plain },
                    Direction = glyph switch { '>' or 'v' => TravelDirection.Forward, '<' or '^' => TravelDirection.Reverse, _ => TravelDirection.Both },
                    Evidence = new("level.txt", $"$.grid[{y}][{x}]", glyph.ToString())
                };
                nodes.Add(node);
                byPosition[(x, y)] = node;
            }
        }

        // Inline legacy platform labels such as _a1_ occupy several display
        // cells. Preserve one explicit platform node at their centre; the
        // bridge to surrounding track is marked approximate below.
        var stationNodes = new List<TrackNode>();
        foreach (var (row, y) in rows.Select((value, index) => (value, index)))
        foreach (Match match in PlatformToken().Matches(row))
        {
            var stationId = match.Groups["id"].Value;
            if (!stations.TryGetValue(stationId, out var station)) continue;
            var platform = match.Groups["platform"].Value;
            var x = match.Index + match.Length / 2;
            if (byPosition.ContainsKey((x, y))) continue;
            var node = new TrackNode
            {
                Id = $"legacy-platform:{stationId}:{platform}:{x},{y}",
                Position = new(x, y),
                Kind = TrackNodeKind.Platform,
                Name = station.Name,
                Platform = platform,
                Direction = TravelDirection.Both,
                Evidence = new("level.txt", $"$.grid[{y}][{match.Index}]", match.Value,
                    KnowledgeState.Approximate)
            };
            nodes.Add(node);
            stationNodes.Add(node);
            byPosition[(x, y)] = node;
        }

        var edges = new List<TrackEdge>();
        var offsets = new[] { (1, 0), (0, 1), (1, 1), (-1, 1) };
        foreach (var node in nodes)
        foreach (var (dx, dy) in offsets)
        {
            if (!byPosition.TryGetValue((node.Position.X + dx, node.Position.Y + dy), out var other)) continue;
            var sourceGlyph = node.Evidence.SourceObjectId![0];
            var targetGlyph = other.Evidence.SourceObjectId![0];
            if (!Allows(sourceGlyph, dx, dy) || !Allows(targetGlyph, -dx, -dy)) continue;
            var geometry = (dx, dy) switch
            {
                (1, 0) => TrackGeometry.Horizontal,
                (0, 1) => TrackGeometry.Vertical,
                (1, 1) => TrackGeometry.DiagonalDown,
                _ => TrackGeometry.DiagonalUp
            };
            edges.Add(new()
            {
                Id = $"legacy-edge:{node.Position.X},{node.Position.Y}:{other.Position.X},{other.Position.Y}",
                FromNodeId = node.Id,
                ToNodeId = other.Id,
                Geometry = geometry,
                Direction = TravelDirection.Both,
                Evidence = new("level.txt", node.Evidence.SourcePath, null, KnowledgeState.Approximate)
            });
        }

        foreach (var stationNode in stationNodes)
        {
            var candidates = nodes.Where(node => node.Position.Y == stationNode.Position.Y &&
                    node.Id != stationNode.Id && node.Evidence.SourceObjectId is { Length: > 0 } source &&
                    SupportedTrackGlyphs.Contains(source[0]))
                .OrderBy(node => Math.Abs(node.Position.X - stationNode.Position.X))
                .ThenBy(node => node.Position.X)
                .Take(2);
            foreach (var neighbour in candidates)
            {
                if (Math.Abs(neighbour.Position.X - stationNode.Position.X) > 8) continue;
                edges.Add(new()
                {
                    Id = $"legacy-platform-edge:{stationNode.Id}:{neighbour.Id}",
                    FromNodeId = neighbour.Position.X < stationNode.Position.X ? neighbour.Id : stationNode.Id,
                    ToNodeId = neighbour.Position.X < stationNode.Position.X ? stationNode.Id : neighbour.Id,
                    Geometry = TrackGeometry.Horizontal,
                    Direction = TravelDirection.Both,
                    Evidence = new("level.txt", stationNode.Evidence.SourcePath,
                        stationNode.Evidence.SourceObjectId, KnowledgeState.Approximate)
                });
            }
        }

        if (unknownGlyphCount > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_LEGACY_UNKNOWN_GLYPHS",
                $"{unknownGlyphCount} non-ASCII legacy grid glyphs were left Unknown; no connectivity was guessed.", "$.grid"));
        if (stations.Count > 0)
            diagnostics.Add(new(DiagnosticSeverity.Info, "RR_LEGACY_STATIONS_READ",
                $"Read {stations.Count} station definitions and mapped inline platform tokens to timing-point candidates.", "$.stations"));
        return (nodes, edges);
    }

    private static bool Allows(char glyph, int dx, int dy) => glyph switch
    {
        '-' or '<' or '>' => dy == 0,
        '|' or '^' or 'v' => dx == 0,
        '~' => dx == 0 || dy == 0,
        '/' => dx == -dy,
        '\\' => dx == dy,
        '+' => dx == 0 || dy == 0,
        _ => false
    };

    private static List<TrainService> ParseTimetable(string[] lines, int start,
        Dictionary<string, (string Name, string? Platform)> stations, List<Diagnostic> diagnostics)
    {
        var result = new List<TrainService>();
        for (var i = start; i < lines.Length && !lines[i].StartsWith("+++", StringComparison.Ordinal); i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) continue;
            var stops = new List<ScheduledStop>();
            foreach (var token in tokens.Where(token => token.Count(c => c == '#') >= 3))
            {
                var fields = token.Split('#');
                TimeOnly? time = TimeOnly.TryParse(fields.ElementAtOrDefault(2), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed : null;
                var stationId = fields[0];
                var location = stations.TryGetValue(stationId, out var station) ? station.Name : stationId;
                stops.Add(new(location, fields.ElementAtOrDefault(1), time, time, KnowledgeState.Approximate,
                    new("level.txt", $"$.timetable[{i - start}]", token, KnowledgeState.Approximate)));
            }
            result.Add(new()
            {
                Id = tokens[0],
                TrainType = tokens[1],
                MaximumSpeedKph = double.TryParse(tokens.ElementAtOrDefault(2), CultureInfo.InvariantCulture, out var speed) ? speed : null,
                Stops = stops,
                Evidence = new("level.txt", $"$.timetable[{i - start}]", tokens[0])
            });
        }
        if (result.Count > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_LEGACY_TIMETABLE_APPROXIMATE",
                $"Read {result.Count} legacy services as drafts; arrival/departure semantics require RailOS validation.", "$.timetable"));
        return result;
    }

    [GeneratedRegex(@"^\s*(?<id>[^=\s]+)\s*=\s*(?<name>[^|]+)\|")]
    private static partial Regex StationLine();

    [GeneratedRegex(@"_(?<id>[A-Za-z]+)(?<platform>\d+)_")]
    private static partial Regex PlatformToken();
}
