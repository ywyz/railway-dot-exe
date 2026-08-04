using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RailRouteConverter;

public sealed record ConversionSummary(
    int NodeCount,
    int EdgeCount,
    int ServiceCount,
    int WarningCount,
    int ErrorCount,
    int ApproximateNodeCount,
    int ApproximateEdgeCount,
    int UnknownNodeCount,
    int EndpointCandidateCount,
    int GridConflictCount);

public sealed record SourceMapping(string SourceObjectId, IReadOnlyList<string> NodeIds, IReadOnlyList<string> EdgeIds, bool Truncated);
public sealed record DiagnosticCountDelta(string Code, int Previous, int Current, int Change);
public sealed record ConversionDifference(
    string? BaselineSourceSha256,
    bool SourceChanged,
    int NodeCountChange,
    int EdgeCountChange,
    int ServiceCountChange,
    int WarningCountChange,
    int ErrorCountChange,
    IReadOnlyList<DiagnosticCountDelta> Diagnostics);

public sealed record ConversionReport
{
    public int SchemaVersion { get; init; } = 2;
    public required string ConverterVersion { get; init; }
    public required SourceMetadata Source { get; init; }
    public required ConversionSummary Summary { get; init; }
    public required IReadOnlyList<Diagnostic> Diagnostics { get; init; }
    public required IReadOnlyList<SourceMapping> SourceMappings { get; init; }
    public bool SourceMappingsTruncated { get; init; }
    public required IReadOnlyList<string> EndpointCandidates { get; init; }
    public required IReadOnlyList<string> GridConflicts { get; init; }
    public required IReadOnlyList<string> ApproximateElements { get; init; }
    public required IReadOnlyList<string> SkippedItems { get; init; }
    public required IReadOnlyList<string> ManualSteps { get; init; }
    public object? Outputs { get; init; }
    public ConversionDifference? DifferenceFromBaseline { get; init; }
    public required ReleaseClassification Release { get; init; }
}

public sealed record ReleaseClassification(bool Permitted, string Classification, string Notice);

public static class ConversionReportWriter
{
    private const int MaxMappings = 10_000;
    private const int MaxIdsPerMapping = 100;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static void Write(ConversionDocument document, string outputPath,
        IEnumerable<Diagnostic>? exportDiagnostics = null, object? outputs = null,
        IEnumerable<string>? manualSteps = null, string? baselineReportPath = null)
    {
        var report = Build(document, exportDiagnostics, outputs, manualSteps, baselineReportPath);
        WriteJsonNew(report, outputPath);
    }

    public static ConversionReport WriteArtifacts(ConversionDocument document, string jsonPath, string htmlPath,
        IEnumerable<Diagnostic>? exportDiagnostics = null, object? outputs = null,
        IEnumerable<string>? manualSteps = null, string? baselineReportPath = null)
    {
        var jsonFullPath = Path.GetFullPath(jsonPath);
        var htmlFullPath = Path.GetFullPath(htmlPath);
        if (jsonFullPath.Equals(htmlFullPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("JSON and HTML report paths must be distinct.");
        RefuseExisting(jsonFullPath);
        RefuseExisting(htmlFullPath);
        var report = Build(document, exportDiagnostics, outputs, manualSteps, baselineReportPath);
        WriteJsonNew(report, jsonPath);
        WriteHtmlNew(report, htmlPath);
        return report;
    }

    public static ConversionReport Build(ConversionDocument document,
        IEnumerable<Diagnostic>? exportDiagnostics = null, object? outputs = null,
        IEnumerable<string>? manualSteps = null, string? baselineReportPath = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var diagnostics = document.Diagnostics.Concat(exportDiagnostics ?? [])
            .OrderBy(d => d.Severity).ThenBy(d => d.Code, StringComparer.Ordinal)
            .ThenBy(d => d.SourceObjectId, StringComparer.Ordinal).ThenBy(d => d.Message, StringComparer.Ordinal)
            .ToList();
        var degree = document.Topology.Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        foreach (var edge in document.Topology.Edges)
        {
            if (degree.ContainsKey(edge.FromNodeId)) degree[edge.FromNodeId]++;
            if (degree.ContainsKey(edge.ToNodeId)) degree[edge.ToNodeId]++;
        }
        var endpoints = degree.Where(x => x.Value <= 1).Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var conflicts = document.Topology.Nodes.GroupBy(n => n.Position)
            .Where(g => g.Count() > 1).SelectMany(g => g.Select(n => n.Id))
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
        var approximate = document.Topology.Nodes.Where(n => n.Evidence.State != KnowledgeState.Known).Select(n => $"node:{n.Id}")
            .Concat(document.Topology.Edges.Where(e => e.Evidence.State != KnowledgeState.Known).Select(e => $"edge:{e.Id}"))
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
        var mappings = BuildMappings(document);
        var summary = new ConversionSummary(
            document.Topology.Nodes.Count, document.Topology.Edges.Count, document.Topology.Services.Count,
            diagnostics.Count(x => x.Severity == DiagnosticSeverity.Warning),
            diagnostics.Count(x => x.Severity == DiagnosticSeverity.Error),
            document.Topology.Nodes.Count(x => x.Evidence.State != KnowledgeState.Known),
            document.Topology.Edges.Count(x => x.Evidence.State != KnowledgeState.Known),
            document.Topology.Nodes.Count(x => x.Kind == TrackNodeKind.Unknown), endpoints.Count, conflicts.Count);
        var report = new ConversionReport
        {
            ConverterVersion = typeof(ConversionReportWriter).Assembly.GetName().Version?.ToString() ?? "unknown",
            Source = document.Source,
            Summary = summary,
            Diagnostics = diagnostics,
            SourceMappings = mappings,
            SourceMappingsTruncated = document.Topology.Nodes.Select(n => n.Evidence.SourceObjectId)
                .Concat(document.Topology.Edges.Select(e => e.Evidence.SourceObjectId))
                .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Take(MaxMappings + 1).Count() > MaxMappings,
            EndpointCandidates = endpoints,
            GridConflicts = conflicts,
            ApproximateElements = approximate,
            SkippedItems = diagnostics.Where(d => d.Code.Contains("SKIPPED", StringComparison.OrdinalIgnoreCase))
                .Select(d => $"{d.Code}: {d.Message}").Distinct(StringComparer.Ordinal).ToList(),
            ManualSteps = (manualSteps ?? DefaultManualSteps(document)).Distinct(StringComparer.Ordinal).ToList(),
            Outputs = outputs,
            Release = new(document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution,
                document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution
                    ? "authorized-for-redistribution" : "local-use-only",
                document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution
                    ? "Verify authorization evidence before publication."
                    : "Do not redistribute the source map or converted output.")
        };
        return baselineReportPath is null ? report : report with { DifferenceFromBaseline = Compare(report, ReadBaseline(baselineReportPath)) };
    }

    private static IReadOnlyList<SourceMapping> BuildMappings(ConversionDocument document)
    {
        var nodes = document.Topology.Nodes.Where(n => !string.IsNullOrWhiteSpace(n.Evidence.SourceObjectId))
            .GroupBy(n => n.Evidence.SourceObjectId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(n => n.Id).OrderBy(x => x, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var edges = document.Topology.Edges.Where(e => !string.IsNullOrWhiteSpace(e.Evidence.SourceObjectId))
            .GroupBy(e => e.Evidence.SourceObjectId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Id).OrderBy(x => x, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        return nodes.Keys.Concat(edges.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
            .Take(MaxMappings).Select(id =>
            {
                var nodeIds = nodes.GetValueOrDefault(id) ?? [];
                var edgeIds = edges.GetValueOrDefault(id) ?? [];
                return new SourceMapping(id, nodeIds.Take(MaxIdsPerMapping).ToList(), edgeIds.Take(MaxIdsPerMapping).ToList(),
                    nodeIds.Count > MaxIdsPerMapping || edgeIds.Count > MaxIdsPerMapping);
            }).ToList();
    }

    private static ConversionReport ReadBaseline(string path)
    {
        var info = new FileInfo(Path.GetFullPath(path));
        if (!info.Exists) throw new FileNotFoundException("Baseline report was not found.", info.FullName);
        if (info.Length > 64 * 1024 * 1024) throw new InvalidDataException("Baseline report exceeds 64 MiB.");
        var report = JsonSerializer.Deserialize<ConversionReport>(File.ReadAllText(info.FullName), JsonOptions)
            ?? throw new InvalidDataException("Baseline report is empty.");
        if (report.SchemaVersion != 2) throw new InvalidDataException("Baseline must be a schema-version 2 conversion report.");
        return report;
    }

    private static ConversionDifference Compare(ConversionReport current, ConversionReport baseline)
    {
        var oldCounts = baseline.Diagnostics.GroupBy(d => d.Code).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var newCounts = current.Diagnostics.GroupBy(d => d.Code).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var deltas = oldCounts.Keys.Concat(newCounts.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
            .Select(code => new DiagnosticCountDelta(code, oldCounts.GetValueOrDefault(code), newCounts.GetValueOrDefault(code),
                newCounts.GetValueOrDefault(code) - oldCounts.GetValueOrDefault(code)))
            .Where(x => x.Change != 0).ToList();
        return new(baseline.Source.Sha256, !baseline.Source.Sha256.Equals(current.Source.Sha256, StringComparison.OrdinalIgnoreCase),
            current.Summary.NodeCount - baseline.Summary.NodeCount,
            current.Summary.EdgeCount - baseline.Summary.EdgeCount,
            current.Summary.ServiceCount - baseline.Summary.ServiceCount,
            current.Summary.WarningCount - baseline.Summary.WarningCount,
            current.Summary.ErrorCount - baseline.Summary.ErrorCount, deltas);
    }

    private static IEnumerable<string> DefaultManualSteps(ConversionDocument document)
    {
        if (document.Topology.Nodes.Any(n => n.Kind == TrackNodeKind.Unknown))
            yield return "Resolve Unknown nodes shown in the topology preview.";
        if (document.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Warning))
            yield return "Review every warning and document whether it was fixed, accepted, or explicitly ignored.";
        yield return "Open the .dev draft in RailOS, run Track Build, inspect the route, then save a native .rly.";
    }

    private static void WriteJsonNew(ConversionReport report, string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, report, JsonOptions);
    }

    private static void RefuseExisting(string path)
    {
        if (File.Exists(path)) throw new IOException($"Output already exists; refusing to overwrite it: {path}");
    }

    private static void WriteHtmlNew(ConversionReport report, string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        static string H(string? value) => WebUtility.HtmlEncode(value ?? "");
        writer.Write("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Rail Route 转换报告</title><style>body{font:14px system-ui;margin:2rem;max-width:1200px;color:#18212b}table{border-collapse:collapse;width:100%;margin:1rem 0}th,td{border:1px solid #ccd5df;padding:.45rem;text-align:left;vertical-align:top}th{background:#eef3f8}.warn{color:#8a4b00}.error{color:#b00020}code{overflow-wrap:anywhere}.cards{display:flex;gap:1rem;flex-wrap:wrap}.card{padding:1rem;background:#f4f7fa;border-radius:.5rem}</style></head><body>");
        writer.Write($"<h1>Rail Route → RailOS 转换报告</h1><p><strong>地图：</strong>{H(report.Source.MapName ?? report.Source.InputFileName)}<br><strong>SHA-256：</strong><code>{H(report.Source.Sha256)}</code><br><strong>发布分类：</strong>{H(report.Release.Classification)}</p>");
        writer.Write("<div class=\"cards\">");
        writer.Write($"<div class=\"card\">节点 {report.Summary.NodeCount}<br>边 {report.Summary.EdgeCount}<br>服务 {report.Summary.ServiceCount}</div>");
        writer.Write($"<div class=\"card\">警告 {report.Summary.WarningCount}<br>错误 {report.Summary.ErrorCount}<br>Unknown {report.Summary.UnknownNodeCount}</div>");
        writer.Write($"<div class=\"card\">近似节点 {report.Summary.ApproximateNodeCount}<br>近似边 {report.Summary.ApproximateEdgeCount}<br>断点候选 {report.Summary.EndpointCandidateCount}</div></div>");
        writer.Write("<h2>诊断</h2><table><thead><tr><th>级别</th><th>代码</th><th>消息</th><th>来源对象</th></tr></thead><tbody>");
        foreach (var d in report.Diagnostics)
            writer.Write($"<tr class=\"{(d.Severity == DiagnosticSeverity.Error ? "error" : d.Severity == DiagnosticSeverity.Warning ? "warn" : "")}\"><td>{H(d.Severity.ToString())}</td><td><code>{H(d.Code)}</code></td><td>{H(d.Message)}</td><td><code>{H(d.SourceObjectId)}</code></td></tr>");
        writer.Write("</tbody></table><h2>来源映射（不含源地图内容）</h2><table><thead><tr><th>来源对象</th><th>节点</th><th>边</th></tr></thead><tbody>");
        foreach (var mapping in report.SourceMappings)
            writer.Write($"<tr><td><code>{H(mapping.SourceObjectId)}</code></td><td>{H(string.Join(", ", mapping.NodeIds))}</td><td>{H(string.Join(", ", mapping.EdgeIds))}{(mapping.Truncated ? " …" : "")}</td></tr>");
        writer.Write("</tbody></table>");
        if (report.SourceMappingsTruncated) writer.Write("<p><strong>来源映射已达到 10,000 项上限。</strong></p>");
        WriteEncodedList(writer, "断点候选", report.EndpointCandidates);
        WriteEncodedList(writer, "坐标冲突", report.GridConflicts);
        WriteEncodedList(writer, "近似元素", report.ApproximateElements);
        WriteEncodedList(writer, "跳过项目", report.SkippedItems);
        writer.Write("<h2>人工步骤</h2><ol>");
        foreach (var step in report.ManualSteps) writer.Write($"<li>{H(step)}</li>");
        writer.Write("</ol>");
        if (report.DifferenceFromBaseline is { } diff)
        {
            writer.Write($"<h2>相对上次报告的变化</h2><p>输入变化：{(diff.SourceChanged ? "是" : "否")}；节点 {diff.NodeCountChange:+#;-#;0}；边 {diff.EdgeCountChange:+#;-#;0}；警告 {diff.WarningCountChange:+#;-#;0}；错误 {diff.ErrorCountChange:+#;-#;0}</p><ul>");
            foreach (var delta in diff.Diagnostics) writer.Write($"<li><code>{H(delta.Code)}</code>: {delta.Previous} → {delta.Current}</li>");
            writer.Write("</ul>");
        }
        writer.Write($"<p><strong>{H(report.Release.Notice)}</strong></p></body></html>");
    }

    private static void WriteEncodedList(StreamWriter writer, string title, IReadOnlyList<string> values)
    {
        const int htmlLimit = 2_000;
        writer.Write($"<h2>{WebUtility.HtmlEncode(title)}（{values.Count}）</h2><ul>");
        foreach (var value in values.Take(htmlLimit)) writer.Write($"<li><code>{WebUtility.HtmlEncode(value)}</code></li>");
        if (values.Count > htmlLimit) writer.Write($"<li>其余 {values.Count - htmlLimit} 项仅保留在 JSON 报告中。</li>");
        writer.Write("</ul>");
    }
}
