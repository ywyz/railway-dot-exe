using RailRouteConverter;
using System.Text.Json;

return Run(args);

static int Run(string[] args)
{
    try
    {
        if (args.Length >= 2 && args[0] == "project")
            return args[1] switch
            {
                "init" => ProjectInit(args[2..]),
                "validate" => ProjectValidate(args[2..]),
                "convert" => ProjectConvert(args[2..]),
                _ => Usage()
            };
        if (args.Length >= 2 && args[0] is "analyze" or "convert")
            return LegacyCommand(args);
        return Usage();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

static int Usage()
{
    Console.Error.WriteLine("""
Usage:
  railroute-converter project init <level.txt|savedMap.bytes> --project conversion-project.json [--scale N --offset-x N --offset-y N --rotation 0|90|180|270 --padding N] [--profiles profiles.json] [--allow-redistribution --license TEXT --authorization-evidence TEXT]
  railroute-converter project validate <conversion-project.json>
  railroute-converter project convert <conversion-project.json> [--output converted.dev] [--timetable converted.ttb] [--report-json conversion-report.json] [--report-html conversion-report.html] [--preview-json topology-preview.json] [--preview-svg topology-preview.svg] [--baseline-report previous-report.json]
  railroute-converter analyze <level.txt|savedMap.bytes> [--report report.json]
  railroute-converter convert <input> --output map.dev [--report report.json] [--scale N --offset-x N --offset-y N] [--timetable draft.ttb --profiles train-profiles.json]
""");
    return 2;
}

static int ProjectInit(string[] args)
{
    if (args.Length < 1) return Usage();
    var input = args[0];
    var projectPath = Value(args, "--project") ?? throw new ArgumentException("project init requires --project <conversion-project.json>.");
    var authorization = new ProjectAuthorization
    {
        AuthorizedForRedistribution = Has(args, "--allow-redistribution"),
        LicenseExpression = Value(args, "--license"),
        Evidence = Value(args, "--authorization-evidence")
    };
    var project = ConversionProjectFile.Create(input, projectPath, new()
    {
        Scale = IntValue(args, "--scale", 1),
        OffsetX = IntValue(args, "--offset-x", 0),
        OffsetY = IntValue(args, "--offset-y", 0),
        RotationDegrees = IntValue(args, "--rotation", 0),
        Padding = IntValue(args, "--padding", 0)
    }, Value(args, "--profiles"), authorization);
    ConversionProjectFile.WriteNew(project, projectPath);
    Console.WriteLine($"Project: {Path.GetFullPath(projectPath)}");
    Console.WriteLine($"Input SHA-256: {project.Input.Sha256}");
    return 0;
}

static int ProjectValidate(string[] args)
{
    if (args.Length != 1) return Usage();
    var loaded = ConversionProjectFile.Load(args[0]);
    var document = ReadProjectInput(loaded);
    var applied = ConversionProjectApplier.Apply(document, loaded.Project);
    if (loaded.PerformanceProfilesPath is not null) ReadProfiles(loaded.PerformanceProfilesPath);
    Console.WriteLine($"VALID: {loaded.ProjectPath}");
    Console.WriteLine($"Input: {loaded.InputPath}");
    Console.WriteLine($"SHA-256: {document.Source.Sha256}");
    Console.WriteLine($"Topology after project rules: {applied.Document.Topology.Nodes.Count} nodes, {applied.Document.Topology.Edges.Count} edges, {applied.Document.Topology.Services.Count} services");
    return applied.Document.Diagnostics.Concat(applied.Diagnostics).Any(d => d.Severity == DiagnosticSeverity.Error) ? 1 : 0;
}

static int ProjectConvert(string[] args)
{
    if (args.Length < 1) return Usage();
    var loaded = ConversionProjectFile.Load(args[0]);
    var output = Output(loaded, Value(args, "--output") ?? "converted.dev", "--output");
    var reportJson = Output(loaded, Value(args, "--report-json") ?? "conversion-report.json", "--report-json");
    var reportHtml = Output(loaded, Value(args, "--report-html") ?? "conversion-report.html", "--report-html");
    var previewJson = Output(loaded, Value(args, "--preview-json") ?? "topology-preview.json", "--preview-json");
    var previewSvg = Output(loaded, Value(args, "--preview-svg") ?? "topology-preview.svg", "--preview-svg");
    string? timetable = null;
    if (loaded.PerformanceProfilesPath is not null)
        timetable = Output(loaded, Value(args, "--timetable") ?? "converted.ttb", "--timetable");
    else if (Value(args, "--timetable") is not null)
        throw new ArgumentException("A timetable output requires performanceProfilesPath in the project.");
    string? baseline = null;
    if (Value(args, "--baseline-report") is { } baselineValue)
        baseline = ConversionProjectFile.ResolveOutput(loaded.ProjectDirectory, baselineValue, "--baseline-report");

    var outputs = new[] { output, reportJson, reportHtml, previewJson, previewSvg, timetable }.Where(x => x is not null).Cast<string>().ToList();
    if (outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Count)
        throw new IOException("Project output paths must be distinct.");
    var existing = outputs.FirstOrDefault(File.Exists);
    if (existing is not null) throw new IOException($"Output already exists; refusing to overwrite it: {existing}");

    var source = ReadProjectInput(loaded);
    var applied = ConversionProjectApplier.Apply(source, loaded.Project);
    var diagnostics = new List<Diagnostic>(applied.Diagnostics);
    var dev = new RailOsDevExporter().Export(applied.Document, output);
    diagnostics.AddRange(dev.Diagnostics);
    RailOsTimetableExportResult? timetableResult = null;
    if (timetable is not null)
    {
        timetableResult = new RailOsTimetableExporter().Export(applied.Document, timetable, ReadProfiles(loaded.PerformanceProfilesPath!));
        diagnostics.AddRange(timetableResult.Diagnostics);
    }
    TopologyPreviewWriter.Write(applied.Document, previewJson, previewSvg);
    ConversionReportWriter.WriteArtifacts(applied.Document, reportJson, reportHtml, diagnostics, new
    {
        dev = new { path = Path.GetRelativePath(loaded.ProjectDirectory, dev.OutputPath), dev.ElementsWritten },
        timetable = timetableResult is null ? null : new { path = Path.GetRelativePath(loaded.ProjectDirectory, timetableResult.OutputPath), timetableResult.ServicesWritten },
        previewJson = Path.GetRelativePath(loaded.ProjectDirectory, previewJson),
        previewSvg = Path.GetRelativePath(loaded.ProjectDirectory, previewSvg)
    }, applied.ManualSteps, baseline);
    Console.WriteLine($"RailOS draft: {output} ({dev.ElementsWritten} elements)");
    if (timetableResult is not null) Console.WriteLine($"Timetable draft: {timetableResult.OutputPath} ({timetableResult.ServicesWritten} services)");
    Console.WriteLine($"Reports: {reportJson}; {reportHtml}");
    Console.WriteLine($"Topology previews: {previewJson}; {previewSvg}");
    foreach (var diagnostic in applied.Document.Diagnostics.Concat(diagnostics))
        Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Code}: {diagnostic.Message}");
    return applied.Document.Diagnostics.Concat(diagnostics).Any(d => d.Severity == DiagnosticSeverity.Error) ? 1 : 0;
}

static ConversionDocument ReadProjectInput(LoadedConversionProject loaded)
{
    var authorization = loaded.Project.Authorization;
    var document = new MapInputReader().Read(loaded.InputPath, new()
    {
        LicenseStatus = authorization.AuthorizedForRedistribution ? LicenseStatus.AuthorizedForRedistribution : LicenseStatus.LocalUseOnly,
        LicenseExpression = authorization.LicenseExpression,
        AuthorizationEvidence = authorization.Evidence
    });
    if (!document.Source.Sha256.Equals(loaded.Project.Input.Sha256, StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Input changed after project validation; refusing conversion.");
    return document;
}

static Dictionary<string, TrainPerformanceProfile> ReadProfiles(string path)
{
    var info = new FileInfo(path);
    if (info.Length > 1024 * 1024) throw new InvalidDataException("Train profile file exceeds 1 MiB.");
    var file = JsonSerializer.Deserialize<TrainProfileFile>(File.ReadAllText(path), new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    }) ?? throw new InvalidDataException("Train profile JSON is empty.");
    if (file.Profiles.Count > 10_000) throw new InvalidDataException("Train profile file has too many entries.");
    return new(file.Profiles, StringComparer.OrdinalIgnoreCase);
}

static string Output(LoadedConversionProject loaded, string value, string field) =>
    ConversionProjectFile.ResolveOutput(loaded.ProjectDirectory, value, field);

static int LegacyCommand(string[] args)
{
    var command = args[0];
    var input = args[1];
    var report = Value(args, "--report") ?? Path.Combine(Environment.CurrentDirectory, "conversion-report.json");
    var requestedOutput = command == "convert"
        ? Value(args, "--output") ?? throw new ArgumentException("convert requires --output <map.dev>.")
        : null;
    var requestedTimetable = Value(args, "--timetable");
    var plannedOutputs = new[] { report, requestedOutput, requestedTimetable }.Where(path => path is not null)
        .Select(path => Path.GetFullPath(path!)).ToList();
    if (plannedOutputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != plannedOutputs.Count)
        throw new IOException("Report, DEV and timetable output paths must be distinct.");
    var existing = plannedOutputs.FirstOrDefault(File.Exists);
    if (existing is not null) throw new IOException($"Output already exists; refusing to overwrite it: {existing}");
    var document = new MapInputReader().Read(input, new ReadOptions
    {
        LicenseStatus = Has(args, "--allow-redistribution") ? LicenseStatus.AuthorizedForRedistribution : LicenseStatus.LocalUseOnly,
        LicenseExpression = Value(args, "--license"),
        AuthorizationEvidence = Value(args, "--authorization-evidence")
    });
    Console.WriteLine($"{document.Source.InputKind}: {document.Source.MapName ?? "(unnamed)"}");
    Console.WriteLine($"SHA-256: {document.Source.Sha256}");
    Console.WriteLine($"Topology: {document.Topology.Nodes.Count} nodes, {document.Topology.Edges.Count} edges, {document.Topology.Services.Count} services");
    var diagnostics = new List<Diagnostic>();
    RailOsExportResult? dev = null;
    RailOsTimetableExportResult? timetable = null;
    if (command == "convert")
    {
        var gridOptions = new RailOsExportOptions
        {
            Scale = IntValue(args, "--scale", 1),
            OffsetX = IntValue(args, "--offset-x", 0),
            OffsetY = IntValue(args, "--offset-y", 0)
        };
        dev = new RailOsDevExporter().Export(document, requestedOutput!, gridOptions);
        diagnostics.AddRange(dev.Diagnostics);
        if (requestedTimetable is { } timetablePath)
        {
            var profiles = Value(args, "--profiles") ?? throw new ArgumentException("--timetable requires --profiles <train-profiles.json>.");
            timetable = new RailOsTimetableExporter().Export(document, timetablePath, ReadProfiles(profiles), gridOptions);
            diagnostics.AddRange(timetable.Diagnostics);
        }
    }
    ConversionReportWriter.Write(document, report, diagnostics, new
    {
        dev = dev is null ? null : new { path = Path.GetFullPath(dev.OutputPath), dev.ElementsWritten },
        timetable = timetable is null ? null : new { path = Path.GetFullPath(timetable.OutputPath), timetable.ServicesWritten }
    });
    Console.WriteLine($"Report: {Path.GetFullPath(report)}");
    return document.Diagnostics.Concat(diagnostics).Any(d => d.Severity == DiagnosticSeverity.Error) ? 1 : 0;
}

static bool Has(string[] args, string option) => args.Contains(option, StringComparer.Ordinal);
static string? Value(string[] args, string option)
{
    var index = Array.IndexOf(args, option);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
static int IntValue(string[] args, string option, int fallback)
{
    var raw = Value(args, option);
    if (raw is null) return fallback;
    return int.TryParse(raw, out var value) ? value : throw new ArgumentException($"{option} requires an integer.");
}
