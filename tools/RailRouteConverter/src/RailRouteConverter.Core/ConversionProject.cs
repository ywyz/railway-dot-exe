using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RailRouteConverter;

public sealed record ConversionProject
{
    public int SchemaVersion { get; init; } = 1;
    public required ProjectInput Input { get; init; }
    public ProjectGrid Grid { get; init; } = new();
    public IReadOnlyDictionary<string, string> NameOverrides { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> PlatformOverrides { get; init; } = new Dictionary<string, string>();
    public ProjectIgnoreRules Ignore { get; init; } = new();
    public string? PerformanceProfilesPath { get; init; }
    public ProjectAuthorization Authorization { get; init; } = new();
}

public sealed record ProjectInput
{
    public required string Path { get; init; }
    public required string Sha256 { get; init; }
}

public sealed record ProjectGrid
{
    public int Scale { get; init; } = 1;
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
    public int RotationDegrees { get; init; }
    public int Padding { get; init; }
}

public sealed record ProjectIgnoreRules
{
    public IReadOnlyList<string> NodeIds { get; init; } = [];
    public IReadOnlyList<string> SourceObjectIds { get; init; } = [];
    public IReadOnlyList<string> DiagnosticCodes { get; init; } = [];
}

public sealed record ProjectAuthorization
{
    public bool AuthorizedForRedistribution { get; init; }
    public string? LicenseExpression { get; init; }
    public string? Evidence { get; init; }
}

public sealed record LoadedConversionProject(
    string ProjectPath,
    string ProjectDirectory,
    ConversionProject Project,
    string InputPath,
    string? PerformanceProfilesPath);

public sealed record ProjectApplicationResult(
    ConversionDocument Document,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<string> ManualSteps);

public static class ConversionProjectFile
{
    private const int MaxProjectBytes = 1024 * 1024;
    private const int MaxRules = 10_000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static ConversionProject Create(string inputPath, string projectPath, ProjectGrid? grid = null,
        string? performanceProfilesPath = null, ProjectAuthorization? authorization = null)
    {
        var absoluteInput = Path.GetFullPath(inputPath);
        if (!File.Exists(absoluteInput)) throw new FileNotFoundException("Map input was not found.", absoluteInput);
        var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var inputReference = MakePortableReference(projectDirectory, absoluteInput);
        string? profileReference = null;
        if (!string.IsNullOrWhiteSpace(performanceProfilesPath))
        {
            var profilePath = ResolveReference(projectDirectory, performanceProfilesPath, allowAbsolute: false, "performanceProfilesPath");
            if (!File.Exists(profilePath)) throw new FileNotFoundException("Performance profile file was not found.", profilePath);
            profileReference = Path.GetRelativePath(projectDirectory, profilePath).Replace('\\', '/');
        }
        return new()
        {
            Input = new()
            {
                Path = inputReference,
                Sha256 = ComputeSha256(absoluteInput)
            },
            Grid = grid ?? new(),
            PerformanceProfilesPath = profileReference,
            Authorization = authorization ?? new()
        };
    }

    public static void WriteNew(ConversionProject project, string projectPath)
    {
        ValidateModel(project);
        var fullPath = Path.GetFullPath(projectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, project, JsonOptions);
    }

    public static LoadedConversionProject Load(string projectPath, bool verifyInputHash = true)
    {
        var fullPath = Path.GetFullPath(projectPath);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new FileNotFoundException("Conversion project was not found.", fullPath);
        if (info.Length > MaxProjectBytes) throw new InvalidDataException($"Project exceeds the {MaxProjectBytes} byte limit.");

        ConversionProject project;
        try
        {
            var bytes = File.ReadAllBytes(fullPath);
            var json = StrictUtf8.GetString(bytes);
            project = JsonSerializer.Deserialize<ConversionProject>(json, JsonOptions)
                ?? throw new InvalidDataException("Conversion project is empty.");
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            throw new InvalidDataException("Conversion project must be strict UTF-8 JSON matching schema version 1.", ex);
        }

        ValidateModel(project);
        var directory = Path.GetDirectoryName(fullPath)!;
        var input = ResolveReference(directory, project.Input.Path, allowAbsolute: true, "input.path");
        if (!File.Exists(input)) throw new FileNotFoundException("Project map input was not found.", input);
        if (verifyInputHash)
        {
            var actualHash = ComputeSha256(input);
            if (!actualHash.Equals(project.Input.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Input SHA-256 mismatch: project has {project.Input.Sha256}; actual input is {actualHash}.");
        }

        var profiles = string.IsNullOrWhiteSpace(project.PerformanceProfilesPath)
            ? null
            : ResolveReference(directory, project.PerformanceProfilesPath, allowAbsolute: false, "performanceProfilesPath");
        if (profiles is not null && !File.Exists(profiles))
            throw new FileNotFoundException("Project performance profile file was not found.", profiles);
        return new(fullPath, directory, project, input, profiles);
    }

    public static string ResolveOutput(string projectDirectory, string path, string fieldName)
    {
        if (Path.IsPathFullyQualified(path))
            throw new InvalidDataException($"{fieldName} must be relative to the project directory.");
        return ResolveReference(projectDirectory, path, allowAbsolute: false, fieldName);
    }

    public static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void ValidateModel(ConversionProject project)
    {
        if (project.SchemaVersion != 1) throw new InvalidDataException("Only conversion project schemaVersion 1 is supported.");
        ValidateString(project.Input.Path, "input.path", 1024);
        if (project.Input.Sha256.Length != 64 || project.Input.Sha256.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("input.sha256 must contain exactly 64 hexadecimal characters.");
        if (project.Grid.Scale is < 1 or > 100) throw new InvalidDataException("grid.scale must be between 1 and 100.");
        if (project.Grid.RotationDegrees is not (0 or 90 or 180 or 270))
            throw new InvalidDataException("grid.rotationDegrees must be 0, 90, 180 or 270.");
        if (project.Grid.Padding is < 0 or > 10_000) throw new InvalidDataException("grid.padding must be between 0 and 10000.");
        if (Math.Abs((long)project.Grid.OffsetX) > 1_000_000 || Math.Abs((long)project.Grid.OffsetY) > 1_000_000)
            throw new InvalidDataException("grid offsets must be within +/-1000000.");
        ValidateDictionary(project.NameOverrides, "nameOverrides");
        ValidateDictionary(project.PlatformOverrides, "platformOverrides");
        ValidateList(project.Ignore.NodeIds, "ignore.nodeIds");
        ValidateList(project.Ignore.SourceObjectIds, "ignore.sourceObjectIds");
        ValidateList(project.Ignore.DiagnosticCodes, "ignore.diagnosticCodes");
        if (project.PerformanceProfilesPath is not null) ValidateString(project.PerformanceProfilesPath, "performanceProfilesPath", 1024);
        if (project.Authorization.AuthorizedForRedistribution &&
            (string.IsNullOrWhiteSpace(project.Authorization.LicenseExpression) || string.IsNullOrWhiteSpace(project.Authorization.Evidence)))
            throw new InvalidDataException("Authorized redistribution requires both a license expression and evidence.");
        if (project.Authorization.LicenseExpression is not null) ValidateString(project.Authorization.LicenseExpression, "authorization.licenseExpression", 256);
        if (project.Authorization.Evidence is not null) ValidateString(project.Authorization.Evidence, "authorization.evidence", 2048);
    }

    private static void ValidateDictionary(IReadOnlyDictionary<string, string> values, string field)
    {
        if (values.Count > MaxRules) throw new InvalidDataException($"{field} exceeds {MaxRules} entries.");
        foreach (var pair in values)
        {
            ValidateString(pair.Key, $"{field}.key", 512);
            ValidateString(pair.Value, $"{field}[{pair.Key}]", 512);
        }
    }

    private static void ValidateList(IReadOnlyList<string> values, string field)
    {
        if (values.Count > MaxRules) throw new InvalidDataException($"{field} exceeds {MaxRules} entries.");
        foreach (var value in values) ValidateString(value, field, 512);
    }

    private static void ValidateString(string value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Contains('\0'))
            throw new InvalidDataException($"{field} is empty, too long, or contains a NUL character.");
    }

    private static string ResolveReference(string projectDirectory, string reference, bool allowAbsolute, string fieldName)
    {
        ValidateString(reference, fieldName, 1024);
        if (Path.IsPathFullyQualified(reference))
        {
            if (!allowAbsolute) throw new InvalidDataException($"{fieldName} must be relative to the project directory.");
            return Path.GetFullPath(reference);
        }
        var root = Path.GetFullPath(projectDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(Path.Combine(root, reference));
        if (!resolved.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{fieldName} escapes the conversion project directory.");
        RejectReparsePointTraversal(projectDirectory, resolved, fieldName);
        return resolved;
    }

    private static void RejectReparsePointTraversal(string projectDirectory, string resolved, string fieldName)
    {
        var current = Path.GetFullPath(projectDirectory);
        var relative = Path.GetRelativePath(current, resolved);
        foreach (var segment in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"{fieldName} traverses a symbolic link or junction, which is not allowed for a project-relative path.");
        }
    }

    private static string MakePortableReference(string projectDirectory, string absolutePath)
    {
        var root = Path.GetFullPath(projectDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!absolutePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return absolutePath;
        return Path.GetRelativePath(projectDirectory, absolutePath).Replace('\\', '/');
    }
}

public static class ConversionProjectApplier
{
    public static ProjectApplicationResult Apply(ConversionDocument document, ConversionProject project)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(project);
        var ignoredNodes = new HashSet<string>(project.Ignore.NodeIds, StringComparer.Ordinal);
        var ignoredObjects = new HashSet<string>(project.Ignore.SourceObjectIds, StringComparer.Ordinal);
        var ignoredCodes = new HashSet<string>(project.Ignore.DiagnosticCodes, StringComparer.Ordinal);
        var diagnostics = new List<Diagnostic>();
        var manualSteps = new List<string>();
        var retained = document.Topology.Nodes
            .Where(n => !ignoredNodes.Contains(n.Id) &&
                        (n.Evidence.SourceObjectId is null || !ignoredObjects.Contains(n.Evidence.SourceObjectId)))
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToList();

        var transformed = retained.Select(node =>
        {
            var point = Rotate(node.Position, project.Grid.RotationDegrees);
            checked
            {
                point = new(point.X * project.Grid.Scale + project.Grid.OffsetX,
                    point.Y * project.Grid.Scale + project.Grid.OffsetY);
            }
            return node with
            {
                Position = point,
                SignalTravel = node.SignalTravel is null ? null : Rotate(node.SignalTravel, project.Grid.RotationDegrees),
                Name = project.NameOverrides.TryGetValue(node.Id, out var name) ? name : node.Name,
                Platform = project.PlatformOverrides.TryGetValue(node.Id, out var platform) ? platform : node.Platform
            };
        }).ToList();

        if (transformed.Count > 0 && project.Grid.Padding > 0)
        {
            var shiftX = Math.Max(0, project.Grid.Padding - transformed.Min(n => n.Position.X));
            var shiftY = Math.Max(0, project.Grid.Padding - transformed.Min(n => n.Position.Y));
            if (shiftX != 0 || shiftY != 0)
                transformed = transformed.Select(n => n with { Position = new(n.Position.X + shiftX, n.Position.Y + shiftY) }).ToList();
        }

        var ids = transformed.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var edges = document.Topology.Edges
            .Where(e => ids.Contains(e.FromNodeId) && ids.Contains(e.ToNodeId) &&
                        (e.Evidence.SourceObjectId is null || !ignoredObjects.Contains(e.Evidence.SourceObjectId)))
            .OrderBy(e => e.Id, StringComparer.Ordinal)
            .ToList();
        var positionById = transformed.ToDictionary(n => n.Id, n => n.Position, StringComparer.Ordinal);
        edges = edges.Select(e => e with { Geometry = Geometry(positionById[e.FromNodeId], positionById[e.ToNodeId]) }).ToList();
        var originalById = retained.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var replacements = transformed.Where(n => originalById.TryGetValue(n.Id, out var oldNode) &&
                                                    (!string.Equals(n.Name, oldNode.Name, StringComparison.Ordinal) ||
                                                     !string.Equals(n.Platform, oldNode.Platform, StringComparison.Ordinal)))
            .Select(n => (Old: originalById[n.Id], New: n)).ToList();
        var services = document.Topology.Services
            .Where(service => !ignoredObjects.Contains(service.Id) &&
                              (service.Evidence.SourceObjectId is null || !ignoredObjects.Contains(service.Evidence.SourceObjectId)))
            .Select(service => service with
            {
                Stops = service.Stops.Select(stop => ApplyStopOverride(stop, replacements, diagnostics)).ToList()
            }).ToList();

        foreach (var key in project.NameOverrides.Keys.Concat(project.PlatformOverrides.Keys).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            if (!retained.Any(n => n.Id.Equals(key, StringComparison.Ordinal)))
                diagnostics.Add(new(DiagnosticSeverity.Warning, "PROJECT_OVERRIDE_TARGET_MISSING", $"Manual override target '{key}' is absent or ignored.", "conversion-project.json", key));
        if (ignoredNodes.Count > 0 || ignoredObjects.Count > 0)
            manualSteps.Add("Review the topology around ignored nodes and source objects for newly disconnected track.");
        foreach (var error in document.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error && ignoredCodes.Contains(d.Code)))
            diagnostics.Add(new(DiagnosticSeverity.Error, "PROJECT_ERROR_IGNORE_REFUSED",
                $"Ignore rule for error diagnostic '{error.Code}' was refused.", error.SourcePath, error.SourceObjectId));
        if (transformed.Any(n => n.Kind == TrackNodeKind.Unknown))
            manualSteps.Add("Resolve or explicitly ignore every Unknown topology node before production use.");
        if (transformed.GroupBy(n => n.Position).Any(g => g.Count() > 1))
            manualSteps.Add("Resolve grid conflicts highlighted by the preview before opening the draft in RailOS.");
        manualSteps.Add("Open the generated .dev in RailOS, run Track Build, inspect approximate elements, then save a native .rly.");

        var applied = document with
        {
            Topology = new() { Nodes = transformed, Edges = edges, Services = services },
            Diagnostics = document.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || !ignoredCodes.Contains(d.Code)).ToList()
        };
        return new(applied, diagnostics, manualSteps.Distinct(StringComparer.Ordinal).ToList());
    }

    private static GridPoint Rotate(GridPoint point, int degrees) => degrees switch
    {
        0 => point,
        90 => new(-point.Y, point.X),
        180 => new(-point.X, -point.Y),
        270 => new(point.Y, -point.X),
        _ => throw new InvalidDataException("Unsupported rotation.")
    };

    private static GridVector Rotate(GridVector vector, int degrees) => degrees switch
    {
        0 => vector,
        90 => new(-vector.Y, vector.X),
        180 => new(-vector.X, -vector.Y),
        270 => new(vector.Y, -vector.X),
        _ => throw new InvalidDataException("Unsupported rotation.")
    };

    private static ScheduledStop ApplyStopOverride(ScheduledStop stop,
        IReadOnlyList<(TrackNode Old, TrackNode New)> replacements, List<Diagnostic> diagnostics)
    {
        var matches = replacements.Where(pair =>
            string.Equals(pair.Old.Name, stop.Location, StringComparison.Ordinal) &&
            (string.IsNullOrWhiteSpace(stop.Platform) || string.Equals(pair.Old.Platform, stop.Platform, StringComparison.Ordinal)))
            .ToList();
        if (matches.Count == 0) return stop;
        var results = matches.Select(pair => (Name: pair.New.Name ?? stop.Location, Platform: pair.New.Platform ?? stop.Platform))
            .Distinct().ToList();
        if (results.Count > 1)
        {
            diagnostics.Add(new(DiagnosticSeverity.Warning, "PROJECT_STOP_OVERRIDE_AMBIGUOUS",
                $"Timetable stop '{stop.Location} {stop.Platform}' matches multiple different manual overrides and was not changed.",
                stop.Evidence.SourcePath, stop.Evidence.SourceObjectId));
            return stop;
        }
        return stop with { Location = results[0].Name, Platform = results[0].Platform };
    }

    private static TrackGeometry Geometry(GridPoint from, GridPoint to) => (to.X - from.X, to.Y - from.Y) switch
    {
        (_, 0) => TrackGeometry.Horizontal,
        (0, _) => TrackGeometry.Vertical,
        var (x, y) when Math.Sign(x) == Math.Sign(y) => TrackGeometry.DiagonalDown,
        _ => TrackGeometry.DiagonalUp
    };
}
