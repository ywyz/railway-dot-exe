using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace RailRouteConverter;

public sealed record PreviewLimits(
    int MaxNodes = 25_000,
    int MaxEdges = 50_000,
    int MaxLabels = 2_000,
    int MaxSvgWidth = 1600,
    int MaxSvgHeight = 1000);

public sealed record PreviewNode(string Id, int X, int Y, TrackNodeKind Kind, string? Name, string? Platform,
    KnowledgeState State, string? SourceObjectId, bool Conflict, bool EndpointCandidate);
public sealed record PreviewEdge(string Id, string FromNodeId, string ToNodeId, KnowledgeState State, string? SourceObjectId);
public sealed record TopologyPreview(
    int SchemaVersion,
    string SourceSha256,
    int TotalNodes,
    int TotalEdges,
    bool NodesTruncated,
    bool EdgesTruncated,
    IReadOnlyList<PreviewNode> Nodes,
    IReadOnlyList<PreviewEdge> Edges);

public static class TopologyPreviewWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static TopologyPreview Write(ConversionDocument document, string jsonPath, string svgPath, PreviewLimits? limits = null)
    {
        limits ??= new();
        ValidateLimits(limits);
        var jsonFullPath = Path.GetFullPath(jsonPath);
        var svgFullPath = Path.GetFullPath(svgPath);
        if (jsonFullPath.Equals(svgFullPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("JSON and SVG preview paths must be distinct.");
        if (File.Exists(jsonFullPath)) throw new IOException($"Output already exists; refusing to overwrite it: {jsonFullPath}");
        if (File.Exists(svgFullPath)) throw new IOException($"Output already exists; refusing to overwrite it: {svgFullPath}");
        var preview = Build(document, limits);
        WriteJsonNew(preview, jsonPath);
        WriteSvgNew(preview, svgPath, limits);
        return preview;
    }

    public static TopologyPreview Build(ConversionDocument document, PreviewLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        limits ??= new();
        ValidateLimits(limits);
        var degree = document.Topology.Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        foreach (var edge in document.Topology.Edges)
        {
            if (degree.ContainsKey(edge.FromNodeId)) degree[edge.FromNodeId]++;
            if (degree.ContainsKey(edge.ToNodeId)) degree[edge.ToNodeId]++;
        }
        var conflicts = document.Topology.Nodes.GroupBy(n => n.Position).Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(n => n.Id)).ToHashSet(StringComparer.Ordinal);
        var sourceNodes = document.Topology.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Take(limits.MaxNodes).ToList();
        var previewIdBySourceId = sourceNodes.ToDictionary(n => n.Id, n => BoundedIdentifier(n.Id), StringComparer.Ordinal);
        var nodes = sourceNodes.Select(n => new PreviewNode(previewIdBySourceId[n.Id], n.Position.X, n.Position.Y, n.Kind,
                Clip(n.Name, 512), Clip(n.Platform, 128), n.Evidence.State, Clip(n.Evidence.SourceObjectId, 512),
                conflicts.Contains(n.Id), degree.GetValueOrDefault(n.Id) <= 1)).ToList();
        var visibleIds = sourceNodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var edges = document.Topology.Edges.Where(e => visibleIds.Contains(e.FromNodeId) && visibleIds.Contains(e.ToNodeId))
            .OrderBy(e => e.Id, StringComparer.Ordinal).Take(limits.MaxEdges)
            .Select(e => new PreviewEdge(BoundedIdentifier(e.Id), previewIdBySourceId[e.FromNodeId], previewIdBySourceId[e.ToNodeId],
                e.Evidence.State, Clip(e.Evidence.SourceObjectId, 512))).ToList();
        return new(1, document.Source.Sha256, document.Topology.Nodes.Count, document.Topology.Edges.Count,
            document.Topology.Nodes.Count > nodes.Count, document.Topology.Edges.Count > edges.Count, nodes, edges);
    }

    private static void WriteJsonNew(TopologyPreview preview, string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, preview, JsonOptions);
    }

    private static void WriteSvgNew(TopologyPreview preview, string path, PreviewLimits limits)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
        var minX = preview.Nodes.Count == 0 ? 0 : preview.Nodes.Min(n => n.X);
        var maxX = preview.Nodes.Count == 0 ? 1 : preview.Nodes.Max(n => n.X);
        var minY = preview.Nodes.Count == 0 ? 0 : preview.Nodes.Min(n => n.Y);
        var maxY = preview.Nodes.Count == 0 ? 1 : preview.Nodes.Max(n => n.Y);
        const double margin = 20;
        var width = limits.MaxSvgWidth;
        var height = limits.MaxSvgHeight;
        var scale = Math.Min((width - 2 * margin) / Math.Max(1, maxX - minX), (height - 2 * margin) / Math.Max(1, maxY - minY));
        double X(int x) => margin + (x - minX) * scale;
        double Y(int y) => margin + (y - minY) * scale;
        var nodes = preview.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);

        writer.WriteStartDocument();
        writer.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        writer.WriteAttributeString("width", width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteAttributeString("height", height.ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteAttributeString("viewBox", $"0 0 {width} {height}");
        writer.WriteStartElement("rect"); writer.WriteAttributeString("width", "100%"); writer.WriteAttributeString("height", "100%"); writer.WriteAttributeString("fill", "white"); writer.WriteEndElement();
        foreach (var edge in preview.Edges)
        {
            if (!nodes.TryGetValue(edge.FromNodeId, out var from) || !nodes.TryGetValue(edge.ToNodeId, out var to)) continue;
            writer.WriteStartElement("line");
            writer.WriteAttributeString("x1", X(from.X).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("y1", Y(from.Y).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("x2", X(to.X).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("y2", Y(to.Y).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("stroke", edge.State == KnowledgeState.Known ? "#506070" : "#d08000");
            writer.WriteAttributeString("stroke-width", "1"); writer.WriteEndElement();
        }
        foreach (var node in preview.Nodes)
        {
            writer.WriteStartElement("circle");
            writer.WriteAttributeString("cx", X(node.X).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("cy", Y(node.Y).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("r", node.Conflict ? "4" : node.Kind == TrackNodeKind.Unknown ? "3" : "2");
            writer.WriteAttributeString("fill", node.Conflict ? "#d00020" : node.Kind == TrackNodeKind.Unknown ? "#7c3aed" : node.EndpointCandidate ? "#e09000" : "#1261a0");
            writer.WriteStartElement("title"); writer.WriteString($"{node.Id} | {node.Kind} | {node.Name} {node.Platform}".Trim()); writer.WriteEndElement();
            writer.WriteEndElement();
        }
        foreach (var node in preview.Nodes.Where(n => !string.IsNullOrWhiteSpace(n.Name)).Take(limits.MaxLabels))
        {
            writer.WriteStartElement("text");
            writer.WriteAttributeString("x", (X(node.X) + 4).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("y", (Y(node.Y) - 4).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("font-size", "10"); writer.WriteAttributeString("fill", "#111827");
            writer.WriteString($"{node.Name} {node.Platform}".Trim()); writer.WriteEndElement();
        }
        writer.WriteEndElement(); writer.WriteEndDocument();
    }

    private static void ValidateLimits(PreviewLimits limits)
    {
        if (limits.MaxNodes is < 1 or > 100_000 || limits.MaxEdges is < 1 or > 200_000 || limits.MaxLabels is < 0 or > 10_000)
            throw new ArgumentOutOfRangeException(nameof(limits), "Preview item limits are outside safe bounds.");
        if (limits.MaxSvgWidth is < 200 or > 4096 || limits.MaxSvgHeight is < 200 or > 4096)
            throw new ArgumentOutOfRangeException(nameof(limits), "SVG dimensions must be between 200 and 4096 pixels.");
    }

    private static string BoundedIdentifier(string value)
    {
        if (value.Length <= 512) return value;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        return value[..400] + "…#" + hash;
    }

    private static string? Clip(string? value, int maxLength) => value is null || value.Length <= maxLength
        ? value : value[..maxLength] + "…";
}
