using RailRouteConverter;
using System.Text.Json;

return Run(args);

static int Run(string[] args)
{
    if (args.Length < 2 || args[0] is not ("analyze" or "convert"))
    {
        Console.Error.WriteLine("Usage:\n  railroute-converter analyze <level.txt|savedMap.bytes> [--report report.json]\n  railroute-converter convert <input> --output map.dev [--report report.json] [--scale N --offset-x N --offset-y N] [--timetable draft.ttb --profiles train-profiles.json]");
        return 2;
    }
    try
    {
        var command = args[0];
        var input = args[1];
        var report = Value(args, "--report") ?? Path.Combine(Environment.CurrentDirectory, "conversion-report.json");
        var allowRedistribution = args.Contains("--allow-redistribution", StringComparer.Ordinal);
        var document = new MapInputReader().Read(input, new ReadOptions
        {
            LicenseStatus = allowRedistribution ? LicenseStatus.AuthorizedForRedistribution : LicenseStatus.LocalUseOnly,
            LicenseExpression = Value(args, "--license"),
            AuthorizationEvidence = Value(args, "--authorization-evidence")
        });
        Console.WriteLine($"{document.Source.InputKind}: {document.Source.MapName ?? "(unnamed)"}");
        Console.WriteLine($"SHA-256: {document.Source.Sha256}");
        Console.WriteLine($"Topology: {document.Topology.Nodes.Count} nodes, {document.Topology.Edges.Count} edges, {document.Topology.Services.Count} services");
        var exportDiagnostics = new List<Diagnostic>();
        RailOsExportResult? devResult = null;
        RailOsTimetableExportResult? timetableResult = null;
        if (command == "convert")
        {
            var output = Value(args, "--output") ?? throw new ArgumentException("convert requires --output <map.dev>.");
            if (File.Exists(output)) throw new IOException("Output already exists; refusing to overwrite it.");
            devResult = new RailOsDevExporter().Export(document, output, new()
            {
                Scale = IntValue(args, "--scale", 1),
                OffsetX = IntValue(args, "--offset-x", 0),
                OffsetY = IntValue(args, "--offset-y", 0)
            });
            exportDiagnostics.AddRange(devResult.Diagnostics);
            Console.WriteLine($"RailOS draft: {Path.GetFullPath(devResult.OutputPath)} ({devResult.ElementsWritten} elements)");
            var timetable = Value(args, "--timetable");
            if (timetable is not null)
            {
                var profilePath = Value(args, "--profiles") ?? throw new ArgumentException("--timetable requires --profiles <train-profiles.json>.");
                var profileFile = JsonSerializer.Deserialize<TrainProfileFile>(
                    File.ReadAllText(profilePath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidDataException("Train profile JSON is empty.");
                timetableResult = new RailOsTimetableExporter().Export(document, timetable,
                    new Dictionary<string, TrainPerformanceProfile>(profileFile.Profiles, StringComparer.OrdinalIgnoreCase));
                exportDiagnostics.AddRange(timetableResult.Diagnostics);
                Console.WriteLine($"Timetable draft: {Path.GetFullPath(timetableResult.OutputPath)} ({timetableResult.ServicesWritten} services)");
            }
        }
        ConversionReportWriter.Write(document, report, exportDiagnostics, new
        {
            dev = devResult is null ? null : new { path = Path.GetFullPath(devResult.OutputPath), devResult.ElementsWritten },
            timetable = timetableResult is null ? null : new { path = Path.GetFullPath(timetableResult.OutputPath), timetableResult.ServicesWritten }
        });
        Console.WriteLine($"Report: {Path.GetFullPath(report)}");
        foreach (var diagnostic in exportDiagnostics) Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Code}: {diagnostic.Message}");
        foreach (var diagnostic in document.Diagnostics) Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Code}: {diagnostic.Message}");
        return document.Diagnostics.Concat(exportDiagnostics).Any(x => x.Severity == DiagnosticSeverity.Error) ? 1 : 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

static string? Value(string[] args, string option)
{
    var index = Array.IndexOf(args, option);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static int IntValue(string[] args, string option, int fallback) =>
    int.TryParse(Value(args, option), out var value) ? value : fallback;
