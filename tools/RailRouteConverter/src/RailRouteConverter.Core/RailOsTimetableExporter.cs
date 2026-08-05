using System.Globalization;
using System.Text;

namespace RailRouteConverter;

public sealed record TrainPerformanceProfile
{
    public required int EntrySpeedKph { get; init; }
    public required int MaximumSpeedKph { get; init; }
    public required int MassTonnes { get; init; }
    public required int MaximumBrakeRate { get; init; }
    public required int PowerAtRailKw { get; init; }
}

public sealed record TrainProfileFile
{
    public string? FixtureLicense { get; init; }
    public required Dictionary<string, TrainPerformanceProfile> Profiles { get; init; }
}

public sealed record RailOsTimetableExportResult(string OutputPath, int ServicesWritten, IReadOnlyList<Diagnostic> Diagnostics);

public sealed class RailOsTimetableExporter
{
    public RailOsTimetableExportResult Export(
        ConversionDocument document,
        string outputPath,
        IReadOnlyDictionary<string, TrainPerformanceProfile> profiles,
        RailOsExportOptions? gridOptions = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(profiles);
        gridOptions ??= new();
        if (gridOptions.Scale is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(gridOptions));
        var diagnostics = new List<Diagnostic>();
        var byId = document.Topology.Nodes.ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (document.Topology.Edges.Count == 0)
            throw new InvalidOperationException("A simple timetable draft requires at least one connected pair of RailOS grid elements.");

        var services = new List<string>();
        foreach (var service in document.Topology.Services)
        {
            var profileKey = service.TrainType ?? "";
            if (!profiles.TryGetValue(profileKey, out var profile))
            {
                diagnostics.Add(new(DiagnosticSeverity.Error, "RAILOS_TT_PROFILE_MISSING",
                    $"Service {service.Id} requires an explicit train-performance profile for type '{profileKey}'.",
                    service.Evidence.SourcePath, service.Id));
                continue;
            }
            var firstTime = service.Stops.Select(x => x.Departure ?? x.Arrival).FirstOrDefault(x => x is not null);
            if (firstTime is null)
            {
                diagnostics.Add(new(DiagnosticSeverity.Error, "RAILOS_TT_TIME_MISSING",
                    $"Service {service.Id} has no usable start time.", service.Evidence.SourcePath, service.Id));
                continue;
            }
            var header = string.Join(';', Sanitize(service.Id), $"Imported {Sanitize(service.Id)}", profile.EntrySpeedKph,
                profile.MaximumSpeedKph, profile.MassTonnes, profile.MaximumBrakeRate, profile.PowerAtRailKw);
            var (entryA, entryB) = FindStartPair(document, service, byId);
            entryA = Transform(entryA, gridOptions);
            entryB = Transform(entryB, gridOptions);
            var events = new List<string>
            {
                $"{Time(firstTime.Value)};Snt;{entryA.X}-{entryA.Y} {entryB.X}-{entryB.Y}"
            };
            foreach (var stop in service.Stops)
            {
                var time = stop.Departure ?? stop.Arrival;
                if (time is null) continue;
                var location = Sanitize(
                    string.IsNullOrWhiteSpace(stop.Platform)
                        ? stop.Location
                        : $"{stop.Location} {stop.Platform}");
                if (!RailOsTextEncoding.CanEncode(
                        string.IsNullOrWhiteSpace(stop.Platform)
                            ? stop.Location
                            : $"{stop.Location} {stop.Platform}"))
                    diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_TT_ANSI_NAME_LOSS",
                        $"Service {service.Id} location '{stop.Location}' was reduced to ASCII for the current RailOS loader.",
                        stop.Evidence.SourcePath, service.Id));
                var eventTime = stop.Arrival is not null && stop.Departure is not null && stop.Arrival != stop.Departure
                    ? $"{Time(stop.Arrival.Value)}/{Time(stop.Departure.Value)}"
                    : Time(time.Value);
                events.Add($"{eventTime};{location}");
            }
            events.Add("Frh");
            services.Add(header + "," + string.Join(',', events));
        }
        if (diagnostics.Any(x => x.Severity == DiagnosticSeverity.Error))
            return new(outputPath, 0, diagnostics);

        var start = document.Topology.Services.SelectMany(x => x.Stops)
            .Select(x => x.Departure ?? x.Arrival).Where(x => x is not null).Min()!.Value;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using (var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            WriteEntry(stream, Time(start));
            WriteEntry(stream, "*Generated RailOS timetable draft; review and validate before operation.");
            foreach (var service in services) WriteEntry(stream, service);
        }
        var validation = new RailOsTimetableValidator().Validate(outputPath);
        if (!validation.IsValid)
            throw new InvalidDataException($"Generated RailOS timetable draft failed structural validation: {string.Join("; ", validation.Errors)}");
        return new(outputPath, services.Count, diagnostics);
    }

    private static (GridPoint First, GridPoint Second) FindStartPair(
        ConversionDocument document,
        TrainService service,
        IReadOnlyDictionary<string, TrackNode> byId)
    {
        var firstStop = service.Stops.FirstOrDefault();
        TrackNode? start = null;
        if (firstStop is not null)
        {
            start = document.Topology.Nodes.FirstOrDefault(node =>
                !string.IsNullOrWhiteSpace(node.Platform) &&
                string.Equals(node.Name, firstStop.Location, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(firstStop.Platform) ||
                 string.Equals(node.Platform, firstStop.Platform, StringComparison.OrdinalIgnoreCase)));
        }

        if (start is not null)
        {
            var neighbour = document.Topology.Edges
                .Where(edge => string.Equals(edge.FromNodeId, start.Id, StringComparison.Ordinal) ||
                               string.Equals(edge.ToNodeId, start.Id, StringComparison.Ordinal))
                .Select(edge => string.Equals(edge.FromNodeId, start.Id, StringComparison.Ordinal)
                    ? edge.ToNodeId
                    : edge.FromNodeId)
                .Where(byId.ContainsKey)
                .Select(id => byId[id])
                .OrderBy(node => node.Position.X > start.Position.X ? 0 : 1)
                .ThenBy(node => node.Position.Y > start.Position.Y ? 0 : 1)
                .ThenBy(node => node.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (neighbour is not null)
            {
                var dx = Math.Sign(neighbour.Position.X - start.Position.X);
                var dy = Math.Sign(neighbour.Position.Y - start.Position.Y);
                if (dx != 0 || dy != 0)
                    return (start.Position, new GridPoint(start.Position.X + dx, start.Position.Y + dy));
            }
        }

        var fallback = document.Topology.Edges.First();
        if (!byId.TryGetValue(fallback.FromNodeId, out var first) ||
            !byId.TryGetValue(fallback.ToNodeId, out var second))
            throw new InvalidOperationException("A timetable start edge references an unavailable node.");
        var fallbackDx = Math.Sign(second.Position.X - first.Position.X);
        var fallbackDy = Math.Sign(second.Position.Y - first.Position.Y);
        return (first.Position, new GridPoint(first.Position.X + fallbackDx, first.Position.Y + fallbackDy));
    }

    private static GridPoint Transform(GridPoint point, RailOsExportOptions options)
    {
        checked
        {
            return new(point.X * options.Scale + options.OffsetX, point.Y * options.Scale + options.OffsetY);
        }
    }

    private static string Time(TimeOnly value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static string Sanitize(string value) => RailOsTextEncoding.Sanitize(value, rejectComma: true);
    private static void WriteEntry(Stream stream, string value)
    {
        var bytes = RailOsTextEncoding.Value.GetBytes(value);
        stream.Write(bytes);
        stream.WriteByte(0);
    }
}

public sealed record RailOsTimetableValidation(bool IsValid, int Services, IReadOnlyList<string> Errors);

public sealed class RailOsTimetableValidator
{
    public RailOsTimetableValidation Validate(string path)
    {
        var errors = new List<string>();
        try
        {
            var data = File.ReadAllBytes(path);
            if (data.Length == 0 || data[^1] != 0) throw new InvalidDataException("timetable must end with a NUL delimiter");
            var entries = Encoding.ASCII.GetString(data).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length < 3) throw new InvalidDataException("timetable needs a start time, comment and at least one service");
            if (!TimeOnly.TryParseExact(entries[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException("first timetable entry is not HH:mm");
            var services = 0;
            foreach (var entry in entries.Skip(1).Where(x => !x.StartsWith('*')))
            {
                var comma = entry.IndexOf(',');
                var header = (comma < 0 ? entry : entry[..comma]).Split(';');
                if (header.Length != 7) throw new InvalidDataException($"service header '{header[0]}' does not have seven fields");
                if (!entry.Contains(";Snt;", StringComparison.Ordinal) || !entry.EndsWith(",Frh", StringComparison.Ordinal))
                    throw new InvalidDataException($"service '{header[0]}' needs Snt and Frh events");
                services++;
            }
            return new(true, services, errors);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            errors.Add(ex.Message);
            return new(false, 0, errors);
        }
    }
}
