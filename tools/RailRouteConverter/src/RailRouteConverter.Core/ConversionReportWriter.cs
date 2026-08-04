using System.Text.Json;
using System.Text.Json.Serialization;

namespace RailRouteConverter;

public static class ConversionReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static void Write(ConversionDocument document, string outputPath,
        IEnumerable<Diagnostic>? exportDiagnostics = null, object? outputs = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var diagnostics = document.Diagnostics.Concat(exportDiagnostics ?? []).ToList();
        var report = new
        {
            schemaVersion = 1,
            converterVersion = typeof(ConversionReportWriter).Assembly.GetName().Version?.ToString() ?? "unknown",
            convertedAtUtc = DateTimeOffset.UtcNow,
            document.Source,
            summary = new
            {
                nodeCount = document.Topology.Nodes.Count,
                edgeCount = document.Topology.Edges.Count,
                serviceCount = document.Topology.Services.Count,
                warningCount = diagnostics.Count(x => x.Severity == DiagnosticSeverity.Warning),
                errorCount = diagnostics.Count(x => x.Severity == DiagnosticSeverity.Error),
                unknownNodeCount = document.Topology.Nodes.Count(x => x.Kind == TrackNodeKind.Unknown)
            },
            document.Topology,
            diagnostics,
            outputs,
            release = new
            {
                permitted = document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution,
                classification = document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution
                    ? "authorized-for-redistribution" : "local-use-only",
                notice = document.Source.LicenseStatus == LicenseStatus.AuthorizedForRedistribution
                    ? "Verify authorization evidence before publication."
                    : "Do not redistribute the source map or converted output."
            }
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(report, JsonOptions));
    }
}
