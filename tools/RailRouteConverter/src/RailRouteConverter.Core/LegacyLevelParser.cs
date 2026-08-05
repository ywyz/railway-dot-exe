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
        var cellRows = rows.Select(TokenizeGridRow).ToArray();
        var logicalRows = cellRows.Select(row => string.Concat(row.Select(cell => cell[0]))).ToArray();
        var platformCells = new Dictionary<(int X, int Y), (string Name, string Platform, bool IsCentre, string Token)>();
        foreach (var (row, y) in logicalRows.Select((value, index) => (value, index)))
        foreach (Match match in PlatformToken().Matches(row))
        {
            var stationId = match.Groups["id"].Value;
            if (!stations.TryGetValue(stationId, out var station)) continue;
            var platform = match.Groups["platform"].Value;
            var centre = match.Index + match.Length / 2;
            for (var x = match.Index; x < match.Index + match.Length; x++)
                platformCells[(x, y)] = (station.Name, platform, x == centre, match.Value);
        }

        var nodes = new List<TrackNode>();
        var byPosition = new Dictionary<(int X, int Y), TrackNode>();
        var connectionsByPosition = new Dictionary<(int X, int Y), RailOsTrackDirection>();
        var unknownGlyphCount = 0;
        var mappedProprietaryGlyphs = 0;
        var signalOverlays = 0;
        for (var y = 0; y < cellRows.Length; y++)
        {
            if (rows[y].Length > limits.MaxStringCharacters)
                throw new MapReadException("Legacy grid row exceeds the configured string limit.", $"$.grid[{y}]");
            for (var x = 0; x < cellRows[y].Length; x++)
            {
                var cell = cellRows[y][x];
                var glyph = cell[0];
                var isPlatformCell = platformCells.TryGetValue((x, y), out var platformCell);
                var connections = isPlatformCell
                    ? RailOsTrackDirection.Left | RailOsTrackDirection.Right
                    : RailOsTrackDirection.None;
                if (!isPlatformCell && !LegacyTrackGlyphCatalog.TryGetDirections(glyph, out connections))
                {
                    if (!char.IsWhiteSpace(glyph) && !char.IsAsciiLetterOrDigit(glyph) && glyph is not '_' and not '~')
                        unknownGlyphCount++;
                    continue;
                }

                if (!isPlatformCell && LegacyTrackGlyphCatalog.IsProprietaryTrackGlyph(glyph))
                    mappedProprietaryGlyphs++;
                var hasSignal = LegacyTrackGlyphCatalog.HasSignalOverlay(cell) || glyph is '<' or '>' or '[' or ']' or '(' or ')';
                if (hasSignal)
                    signalOverlays++;
                var hasPortal = LegacyTrackGlyphCatalog.HasTunnelPortalOverlay(cell) || glyph == '~';
                var connectionCount = RailOsTrackCatalog.EachDirection(connections).Count();

                var id = $"legacy:{x},{y}";
                var node = new TrackNode
                {
                    Id = id,
                    Position = new(x, y),
                    Kind = isPlatformCell && platformCell.IsCentre ? TrackNodeKind.Platform :
                           hasPortal ? TrackNodeKind.Portal :
                           hasSignal ? TrackNodeKind.Signal :
                           connectionCount >= 4 ? TrackNodeKind.Crossing :
                           connectionCount == 3 ? TrackNodeKind.Switch : TrackNodeKind.Plain,
                    Name = isPlatformCell && platformCell.IsCentre ? platformCell.Name : null,
                    Platform = isPlatformCell && platformCell.IsCentre ? platformCell.Platform : null,
                    Direction = glyph switch { '>' => TravelDirection.Forward, '<' => TravelDirection.Reverse, _ => TravelDirection.Both },
                    SignalTravel = hasSignal ? LegacyTrackGlyphCatalog.SignalTravel(cell, connections) : null,
                    Evidence = new("level.txt", $"$.grid[{y}][{x}]", cell, KnowledgeState.Approximate)
                };
                nodes.Add(node);
                byPosition[(x, y)] = node;
                connectionsByPosition[(x, y)] = connections;
            }
        }

        var edges = new List<TrackEdge>();
        var offsets = new[] { (1, 0), (0, 1), (1, 1), (-1, 1) };
        foreach (var node in nodes)
        foreach (var (dx, dy) in offsets)
        {
            if (!byPosition.TryGetValue((node.Position.X + dx, node.Position.Y + dy), out var other)) continue;
            var sourceConnections = connectionsByPosition[(node.Position.X, node.Position.Y)];
            var targetConnections = connectionsByPosition[(other.Position.X, other.Position.Y)];
            if (!Allows(sourceConnections, dx, dy) || !Allows(targetConnections, -dx, -dy)) continue;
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

        if (unknownGlyphCount > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_LEGACY_UNKNOWN_GLYPHS",
                $"{unknownGlyphCount} non-ASCII legacy grid glyphs were left Unknown; no connectivity was guessed.", "$.grid"));
        if (mappedProprietaryGlyphs > 0 || signalOverlays > 0)
            diagnostics.Add(new(DiagnosticSeverity.Info, "RR_LEGACY_TRACK_ALPHABET_MAPPED",
                $"Mapped {mappedProprietaryGlyphs} proprietary track cells and {signalOverlays} signal overlays " +
                "using the legacy level.txt connection alphabet.", "$.grid"));
        if (stations.Count > 0)
            diagnostics.Add(new(DiagnosticSeverity.Info, "RR_LEGACY_STATIONS_READ",
                $"Read {stations.Count} station definitions and mapped inline platform tokens to timing-point candidates.", "$.stations"));
        return (nodes, edges);
    }

    private static string[] TokenizeGridRow(string row)
    {
        var starts = StringInfo.ParseCombiningCharacters(row);
        var cells = new string[starts.Length];
        for (var index = 0; index < starts.Length; index++)
        {
            var start = starts[index];
            var length = (index + 1 < starts.Length ? starts[index + 1] : row.Length) - start;
            cells[index] = row.Substring(start, length);
        }
        return cells;
    }

    private static bool Allows(RailOsTrackDirection connections, int dx, int dy) =>
        connections.HasFlag(ToDirection(dx, dy));

    private static RailOsTrackDirection ToDirection(int dx, int dy) => (dx, dy) switch
    {
        (-1, 0) => RailOsTrackDirection.Left,
        (1, 0) => RailOsTrackDirection.Right,
        (0, -1) => RailOsTrackDirection.Up,
        (0, 1) => RailOsTrackDirection.Down,
        (-1, -1) => RailOsTrackDirection.UpLeft,
        (1, -1) => RailOsTrackDirection.UpRight,
        (-1, 1) => RailOsTrackDirection.DownLeft,
        (1, 1) => RailOsTrackDirection.DownRight,
        _ => RailOsTrackDirection.None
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
                TimeOnly? arrival = TimeOnly.TryParse(fields.ElementAtOrDefault(2), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed : null;
                var dwellMinutes = double.TryParse(fields.ElementAtOrDefault(3), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var dwell) ? dwell : 0;
                var departure = arrival?.Add(TimeSpan.FromMinutes(dwellMinutes));
                var stationId = fields[0];
                var location = stations.TryGetValue(stationId, out var station) ? station.Name : stationId;
                var platformField = fields.ElementAtOrDefault(1);
                var platform = int.TryParse(platformField, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number != 0
                    ? number.ToString(CultureInfo.InvariantCulture) : null;
                stops.Add(new(location, platform, arrival, departure, KnowledgeState.Known,
                    new("level.txt", $"$.timetable[{i - start}]", token)));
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
                $"Read {result.Count} legacy services with platform, arrival and dwell-derived departure times; " +
                "terminus/reversal flags still require RailOS review.", "$.timetable"));
        return result;
    }

    [GeneratedRegex(@"^\s*(?<id>[^=\s]+)\s*=\s*(?<name>[^|]+)\|")]
    private static partial Regex StationLine();

    [GeneratedRegex(@"_(?<id>[A-Za-z]+)(?<platform>\d+)_")]
    private static partial Regex PlatformToken();
}
