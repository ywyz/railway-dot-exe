using System.Collections;
using System.Globalization;

namespace RailRouteConverter;

internal sealed record SavedMapResult(
    string? MapName,
    string? MapUuid,
    string? Author,
    string? GameVersion,
    RailTopology Topology,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Registered mapper for Rail Route SavedGame contracts observed in 2.0.x-2.2.x.</summary>
internal sealed class SavedMapMapper
{
    private const int CoordinateScale = 2; // Rail Route uses half-grid platform/accessory positions.

    public SavedMapResult Map(object? payload)
    {
        var diagnostics = new List<Diagnostic>();
        var version = DynamicFields.String(payload, "gameVersion");
        var repository = DynamicFields.Value(payload, "savedNodeRepository");
        var sourceNodes = DynamicFields.Items(DynamicFields.Value(repository, "nodes")).ToList();
        if (sourceNodes.Count == 0)
        {
            var keyed = MapPortableKeyedSchema(payload, diagnostics);
            return new(DynamicFields.String(payload, "mapName"), DynamicFields.String(payload, "mapUuid"),
                DynamicFields.String(payload, "author"), version, keyed, diagnostics);
        }

        var nodes = new Dictionary<GridPoint, TrackNode>();
        var edges = new Dictionary<string, TrackEdge>(StringComparer.Ordinal);
        var recognized = 0;
        var skipped = new Dictionary<string, int>(StringComparer.Ordinal);
        var skippedShapes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sourceNode in sourceNodes)
        {
            var sourceName = DynamicFields.String(sourceNode, "Name");
            var type = SourceType(sourceName);
            var union = DynamicFields.Items(DynamicFields.Value(sourceNode, "RailNetworkData")).ToList();
            if (union.Count < 2)
                union = DynamicFields.Items(DynamicFields.Value(sourceNode, "modelObjectData")).ToList();
            var data = union.Count > 1 ? union[1] : null;
            var evidence = new SourceEvidence("savedMap.bytes", "$.savedNodeRepository.nodes", sourceName,
                KnowledgeState.Known);

            if (type is "Track" or "AutoBlock" or "Tunnel" or "Maintenance Depot")
            {
                var bends = DynamicFields.Points(DynamicFields.Value(data, "bendingGridPoints"), CoordinateScale);
                if (bends.Count < 2)
                    bends = DynamicFields.Points(DynamicFields.Value(data, "endPointGridPoints"), CoordinateScale);
                if (bends.Count >= 2)
                {
                    AddPolyline(bends, sourceName ?? $"saved-segment:{recognized}", evidence, nodes, edges, diagnostics);
                    if (type == "Maintenance Depot")
                        AddOrMerge(bends[0], TrackNodeKind.Depot, null, null, evidence, nodes);
                    recognized++;
                    continue;
                }
            }
            else if (type is "Switch" or "Semaphore" or "Platform" or "SinkEntry" or "TunnelPortal" or "TrackEnd" or "Maintenance Depot Entry")
            {
                var point = DynamicFields.Point(DynamicFields.Value(data, "gridPoint"), CoordinateScale);
                if (point is not null && IsLocal(point))
                {
                    var kind = type switch
                    {
                        "Switch" => TrackNodeKind.Switch,
                        "Semaphore" => TrackNodeKind.Signal,
                        "Platform" => TrackNodeKind.Platform,
                        "SinkEntry" or "TunnelPortal" => TrackNodeKind.Portal,
                        "Maintenance Depot Entry" => TrackNodeKind.Depot,
                        "TrackEnd" => TrackNodeKind.BufferStop,
                        _ => TrackNodeKind.Unknown
                    };
                    var station = DynamicFields.Reference(DynamicFields.Value(data, "station"))
                        ?? DynamicFields.Reference(DynamicFields.Value(data, "belongsTo"));
                    var platform = DynamicFields.ScalarString(DynamicFields.Value(data, "stationNumber"));
                    AddOrMerge(point, kind, station, platform, evidence, nodes);
                    recognized++;
                    continue;
                }
            }
            else if (type == "Sink")
            {
                var points = DynamicFields.Points(DynamicFields.Value(data, "endPointGridPoints"), CoordinateScale);
                var point = points.FirstOrDefault(IsLocal);
                if (point is not null)
                {
                    AddOrMerge(point, TrackNodeKind.Portal, null, null, evidence, nodes);
                    recognized++;
                    continue;
                }
            }

            skipped[type] = skipped.GetValueOrDefault(type) + 1;
            skippedShapes.TryAdd(type, DynamicFields.Shape(data ?? sourceNode));
        }

        diagnostics.Add(new(DiagnosticSeverity.Info, "RR_SAVEDMAP_REGISTERED_SCHEMA",
            $"Mapped registered SavedGame {version ?? "unknown"} schema: {recognized} source rail objects, {nodes.Count} grid elements and {edges.Count} links.",
            "$.savedNodeRepository.nodes"));
        diagnostics.Add(new(DiagnosticSeverity.Info, "RR_COORDINATE_SCALE",
            "Rail Route coordinates were multiplied by 2 to preserve half-grid positions.", "$.savedNodeRepository.nodes"));
        var mergedCoordinates = nodes.Values.Count(x => x.Evidence.State == KnowledgeState.Approximate);
        if (mergedCoordinates > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_SHARED_GRID_APPROXIMATE",
                $"{mergedCoordinates} grid positions are shared by multiple source objects; crossing/bridge connectivity requires RailOS inspection.",
                "$.savedNodeRepository.nodes"));
        foreach (var item in skipped.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_NODE_TYPE_SKIPPED",
                $"Skipped {item.Value} {item.Key} objects because they have no direct RailOS track-element equivalent.",
                "$.savedNodeRepository.nodes"));
            diagnostics.Add(new(DiagnosticSeverity.Info, "RR_NODE_SCHEMA_SHAPE",
                $"Observed {item.Key} data fields: {skippedShapes[item.Key]}.", "$.savedNodeRepository.nodes"));
        }

        return new(null, null, null, version,
            new() { Nodes = nodes.Values.ToList(), Edges = edges.Values.ToList() }, diagnostics);
    }

    private static RailTopology MapPortableKeyedSchema(object? payload, List<Diagnostic> diagnostics)
    {
        var mapped = new List<TrackNode>();
        var index = 0;
        foreach (var candidate in DynamicFields.Items(DynamicFields.Value(payload, "nodes")))
        {
            var x = DynamicFields.Number(DynamicFields.Value(candidate, "x"));
            var y = DynamicFields.Number(DynamicFields.Value(candidate, "y"));
            if (x is null || y is null) { index++; continue; }
            var type = DynamicFields.String(candidate, "type");
            mapped.Add(new()
            {
                Id = DynamicFields.String(candidate, "id") ?? $"saved-node:{index}",
                Position = new((int)Math.Round(x.Value), (int)Math.Round(y.Value)),
                Kind = type?.ToLowerInvariant() switch
                {
                    "switch" or "point" => TrackNodeKind.Switch,
                    "signal" or "semaphore" => TrackNodeKind.Signal,
                    "platform" or "station" => TrackNodeKind.Platform,
                    "portal" or "sink" => TrackNodeKind.Portal,
                    "depot" or "maintenance depot" => TrackNodeKind.Depot,
                    "crossing" or "cross" => TrackNodeKind.Crossing,
                    "track" => TrackNodeKind.Plain,
                    _ => TrackNodeKind.Unknown
                },
                Name = DynamicFields.String(candidate, "name"),
                Platform = DynamicFields.String(candidate, "platform"),
                Evidence = new("savedMap.bytes", $"$.nodes[{index}]", DynamicFields.String(candidate, "id"))
            });
            index++;
        }
        diagnostics.Add(mapped.Count > 0
            ? new(DiagnosticSeverity.Info, "RR_SAVEDMAP_KEYED_NODES", $"Mapped {mapped.Count} nodes from the portable keyed schema.", "$.nodes")
            : new(DiagnosticSeverity.Warning, "RR_SAVEDMAP_SCHEMA_UNKNOWN", "MessagePack was decoded safely, but no registered SavedGame node repository matched.", "$"));
        return new() { Nodes = mapped };
    }

    private static void AddPolyline(
        IReadOnlyList<GridPoint> bends,
        string sourceName,
        SourceEvidence evidence,
        Dictionary<GridPoint, TrackNode> nodes,
        Dictionary<string, TrackEdge> edges,
        List<Diagnostic> diagnostics)
    {
        var path = new List<GridPoint>();
        for (var i = 1; i < bends.Count; i++)
        {
            if (!IsLocal(bends[i - 1]) || !IsLocal(bends[i])) continue;
            var segment = Rasterize(bends[i - 1], bends[i]).ToList();
            if (path.Count > 0 && segment.Count > 0) segment.RemoveAt(0);
            path.AddRange(segment);
        }
        for (var i = 0; i < path.Count; i++)
            AddOrMerge(path[i], TrackNodeKind.Plain, null, null, evidence, nodes);
        for (var i = 1; i < path.Count; i++)
        {
            var from = NodeId(path[i - 1]);
            var to = NodeId(path[i]);
            if (from == to) continue;
            var id = string.CompareOrdinal(from, to) < 0 ? $"{from}|{to}" : $"{to}|{from}";
            edges.TryAdd(id, new()
            {
                Id = id,
                FromNodeId = from,
                ToNodeId = to,
                Geometry = Geometry(path[i - 1], path[i]),
                Direction = TravelDirection.Both,
                Evidence = evidence with { SourceObjectId = sourceName }
            });
        }
        if (path.Count == 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RR_SEGMENT_OUT_OF_RANGE",
                $"Skipped segment {sourceName} because its coordinates are outside the local map range.", evidence.SourcePath, sourceName));
    }

    private static IEnumerable<GridPoint> Rasterize(GridPoint start, GridPoint end)
    {
        var x = start.X;
        var y = start.Y;
        var dx = Math.Abs(end.X - x);
        var sx = x < end.X ? 1 : -1;
        var dy = -Math.Abs(end.Y - y);
        var sy = y < end.Y ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            yield return new(x, y);
            if (x == end.X && y == end.Y) yield break;
            var twice = error * 2;
            if (twice >= dy) { error += dy; x += sx; }
            if (twice <= dx) { error += dx; y += sy; }
        }
    }

    private static void AddOrMerge(
        GridPoint point, TrackNodeKind kind, string? name, string? platform, SourceEvidence evidence,
        Dictionary<GridPoint, TrackNode> nodes)
    {
        if (!nodes.TryGetValue(point, out var existing))
        {
            nodes.Add(point, new()
            {
                Id = NodeId(point), Position = point, Kind = kind, Name = name, Platform = platform, Evidence = evidence
            });
            return;
        }
        var mergedEvidence = existing.Evidence;
        if (!string.Equals(existing.Evidence.SourceObjectId, evidence.SourceObjectId, StringComparison.Ordinal))
            mergedEvidence = evidence with { State = KnowledgeState.Approximate };
        if (Priority(kind) > Priority(existing.Kind) || (!string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(existing.Name)))
            nodes[point] = existing with
            {
                Kind = Priority(kind) > Priority(existing.Kind) ? kind : existing.Kind,
                Name = name ?? existing.Name,
                Platform = platform ?? existing.Platform,
                Evidence = mergedEvidence
            };
        else if (mergedEvidence.State == KnowledgeState.Approximate)
            nodes[point] = existing with { Evidence = mergedEvidence };
    }

    private static int Priority(TrackNodeKind kind) => kind switch
    {
        TrackNodeKind.Portal or TrackNodeKind.Depot => 6, TrackNodeKind.Signal => 5, TrackNodeKind.Switch => 4,
        TrackNodeKind.Platform => 3, TrackNodeKind.BufferStop => 2, TrackNodeKind.Plain => 1, _ => 0
    };

    private static TrackGeometry Geometry(GridPoint from, GridPoint to) => (to.X - from.X, to.Y - from.Y) switch
    {
        (_, 0) => TrackGeometry.Horizontal,
        (0, _) => TrackGeometry.Vertical,
        var (x, y) when Math.Sign(x) == Math.Sign(y) => TrackGeometry.DiagonalDown,
        _ => TrackGeometry.DiagonalUp
    };

    private static bool IsLocal(GridPoint point) => Math.Abs(point.X) <= 20_000 && Math.Abs(point.Y) <= 20_000;
    private static string NodeId(GridPoint point) => $"rr:{point.X}:{point.Y}";
    private static string SourceType(string? name)
    {
        var parts = name?.Split(':');
        return parts is { Length: > 1 } ? parts[1] : "Unknown";
    }
}

internal static class DynamicFields
{
    public static string Shape(object? value)
    {
        if (value is not DynamicMap map) return value?.GetType().Name ?? "null";
        return string.Join(", ", map
            .Where(entry => entry.Key is string)
            .Select(entry => $"{entry.Key}:{NestedShape(entry.Value)}")
            .OrderBy(entry => entry, StringComparer.Ordinal));
    }

    private static string NestedShape(object? value)
    {
        if (value is DynamicMap map)
            return "{" + string.Join("|", map.Where(entry => entry.Key is string).Select(entry => (string)entry.Key!).OrderBy(key => key, StringComparer.Ordinal)) + "}";
        if (value is object?[] array) return $"array[{array.Length}]";
        return value?.GetType().Name ?? "null";
    }

    public static object? Value(object? mapValue, string name)
    {
        if (mapValue is DynamicMap map)
            return map.FirstOrDefault(x => x.Key is string key && key.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        if (mapValue is IDictionary dictionary)
            foreach (DictionaryEntry entry in dictionary)
                if (entry.Key is string key && key.Equals(name, StringComparison.OrdinalIgnoreCase)) return entry.Value;
        return null;
    }

    public static IEnumerable<object?> Items(object? value) => value switch
    {
        object?[] array => array,
        IEnumerable enumerable when value is not string and not byte[] => enumerable.Cast<object?>(),
        _ => []
    };

    public static string? String(object? map, string name) => ScalarString(Value(map, name));

    public static string? ScalarString(object? value) => value switch
    {
        string text => text,
        byte or sbyte or short or ushort or int or uint or long or ulong => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => null
    };

    public static string? Reference(object? value) => value as string
        ?? String(value, "NameReference")
        ?? String(value, "Name");

    public static GridPoint? Point(object? value, int scale)
    {
        var numbers = Items(value).Select(Number).ToList();
        return numbers.Count >= 2 && numbers[0] is not null && numbers[1] is not null
            ? new((int)Math.Round(numbers[0]!.Value * scale), (int)Math.Round(numbers[1]!.Value * scale))
            : null;
    }

    public static List<GridPoint> Points(object? value, int scale) => Items(value)
        .Select(x => Point(x, scale)).Where(x => x is not null).Cast<GridPoint>().ToList();

    public static double? Number(object? value) => value switch
    {
        byte x => x, sbyte x => x, short x => x, ushort x => x, int x => x, uint x => x,
        long x => x, ulong x => x, float x => x, double x => x, decimal x => (double)x,
        _ => null
    };
}
