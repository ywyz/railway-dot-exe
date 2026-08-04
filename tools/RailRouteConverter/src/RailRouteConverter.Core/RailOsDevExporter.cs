using System.Text;

namespace RailRouteConverter;

public sealed record RailOsExportOptions
{
    public int Scale { get; init; } = 1;
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
    public int DefaultLengthMetres { get; init; } = 100;
    public int DefaultSpeedLimitKph { get; init; } = 80;
}

public sealed record RailOsExportResult(string OutputPath, int ElementsWritten, IReadOnlyList<Diagnostic> Diagnostics);

public sealed class RailOsDevExporter
{
    [Flags]
    private enum ConnectionDirection
    {
        None = 0,
        Left = 1,
        Right = 2,
        Up = 4,
        Down = 8,
        UpLeft = 16,
        UpRight = 32,
        DownLeft = 64,
        DownRight = 128
    }

    private sealed class ExportCell
    {
        public required GridPoint Position { get; init; }
        public TrackNode? SourceNode { get; set; }
        public ConnectionDirection Connections { get; set; }
        public KnowledgeState State { get; set; } = KnowledgeState.Known;
    }

    public RailOsExportResult Export(ConversionDocument document, string outputPath, RailOsExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new();
        if (options.Scale is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(options.Scale));
        var diagnostics = new List<Diagnostic>();
        var cells = BuildExportGrid(document, options, diagnostics);
        var elements = new List<(ExportCell Cell, int SpeedTag, KnowledgeState State)>();
        var ansiNameLosses = 0;
        var approximateElements = 0;

        foreach (var cell in cells.Values.OrderBy(c => c.Position.Y).ThenBy(c => c.Position.X))
        {
            var node = cell.SourceNode;
            if (!string.IsNullOrEmpty(node?.Name) && !RailOsTextEncoding.CanEncode(node.Name))
                ansiNameLosses++;
            var (tag, state) = SelectSpeedTag(cell);
            if (state != KnowledgeState.Known)
                approximateElements++;
            elements.Add((cell, tag, state));
        }
        if (approximateElements > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_ELEMENTS_APPROXIMATE",
                $"{approximateElements} elements use approximate RailOS speed tags and require Track Build inspection.", "$"));
        if (ansiNameLosses > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_ANSI_NAMES_LOST",
                $"{ansiNameLosses} non-ASCII location names were replaced with '?' for the current RailOS ANSI loader.", "$"));

        var platformCandidates = elements
            .Where(element => !string.IsNullOrWhiteSpace(element.Cell.SourceNode?.Name) &&
                              !string.IsNullOrWhiteSpace(element.Cell.SourceNode?.Platform))
            .Select(element => new
            {
                element.Cell,
                PlatformSpeedTag = SelectPlatformSpeedTag(element.SpeedTag),
                Name = SanitizeAnsi(
                    $"{element.Cell.SourceNode!.Name} {element.Cell.SourceNode.Platform}".Trim())
            })
            .ToList();
        foreach (var platform in platformCandidates.Where(platform => platform.PlatformSpeedTag is null))
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_PLATFORM_ORIENTATION_UNSUPPORTED",
                $"Named platform at ({platform.Cell.Position.X},{platform.Cell.Position.Y}) cannot be paired with its active RailOS track tag and was left for manual placement.",
                platform.Cell.SourceNode!.Evidence.SourcePath, platform.Cell.SourceNode.Id));
        var inactivePlatforms = platformCandidates
            .Where(platform => platform.PlatformSpeedTag is not null)
            .ToList();
        var supportedPlatformCells = inactivePlatforms
            .Select(platform => platform.Cell)
            .ToHashSet();
        var platformNameByCell = inactivePlatforms
            .ToDictionary(platform => platform.Cell, platform => platform.Name);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, RailOsTextEncoding.Value) { NewLine = "\n" };
        WriteNulString(writer, "RailOS64-v3.0.0_alpha");
        writer.WriteLine("0");
        writer.WriteLine("0");
        writer.WriteLine(elements.Count);
        WriteNulString(writer, "**Active elements**");
        for (var i = 0; i < elements.Count; i++)
        {
            var (cell, speedTag, _) = elements[i];
            var node = cell.SourceNode;
            writer.WriteLine(i);
            writer.WriteLine(speedTag);
            writer.WriteLine(cell.Position.X);
            writer.WriteLine(cell.Position.Y);
            if (RequiresAttribute(speedTag)) writer.WriteLine("0");
            if (IsSignalTag(speedTag)) writer.WriteLine("0");
            writer.WriteLine(options.DefaultLengthMetres);
            writer.WriteLine(options.DefaultLengthMetres);
            writer.WriteLine(options.DefaultSpeedLimitKph);
            writer.WriteLine(options.DefaultSpeedLimitKph);
            var exportedLocationName = supportedPlatformCells.Contains(cell)
                ? platformNameByCell[cell]
                : SanitizeAnsi(node?.Name);
            WriteNulString(writer, exportedLocationName);
            // The timetable editor reads operational location names from
            // ActiveTrackElementName rather than LocationName.  A platform is
            // an operational timing point; portals and plain labels are not.
            var activeLocationName = supportedPlatformCells.Contains(cell)
                ? platformNameByCell[cell]
                : "";
            WriteNulString(writer, activeLocationName);
            var marker = node?.Kind is TrackNodeKind.Portal or TrackNodeKind.Depot ? "B*****" : node?.Kind == TrackNodeKind.Signal ? "3*****" : "******";
            if (supportedPlatformCells.Contains(cell)) marker += $"|P={SanitizeAnsi(node!.Platform).ToUpperInvariant()}";
            WriteNulString(writer, marker);
        }
        writer.WriteLine(inactivePlatforms.Count);
        WriteNulString(writer, "**Inactive elements**");
        for (var index = 0; index < inactivePlatforms.Count; index++)
        {
            var platform = inactivePlatforms[index];
            writer.WriteLine(index);
            writer.WriteLine(platform.PlatformSpeedTag!.Value);
            writer.WriteLine(platform.Cell.Position.X);
            writer.WriteLine(platform.Cell.Position.Y);
            WriteNulString(writer, platform.Name);
            WriteNulString(writer, "******");
        }
        writer.WriteLine("0"); // text elements
        writer.WriteLine("0"); // preferred-direction elements
        writer.Flush();
        writer.Close();
        var validation = new RailOsDevValidator().Validate(outputPath);
        if (!validation.IsValid)
            throw new InvalidDataException($"Generated RailOS draft failed structural validation: {string.Join("; ", validation.Errors)}");
        return new(outputPath, elements.Count, diagnostics);
    }

    private static Dictionary<(int X, int Y), ExportCell> BuildExportGrid(
        ConversionDocument document, RailOsExportOptions options, List<Diagnostic> diagnostics)
    {
        var cells = new Dictionary<(int X, int Y), ExportCell>();
        var nodeCells = new Dictionary<string, ExportCell>(StringComparer.Ordinal);
        foreach (var node in document.Topology.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var point = new GridPoint(node.Position.X * options.Scale + options.OffsetX,
                                      node.Position.Y * options.Scale + options.OffsetY);
            var key = (point.X, point.Y);
            if (cells.TryGetValue(key, out var existing) && existing.SourceNode is not null)
            {
                diagnostics.Add(new(DiagnosticSeverity.Error, "RAILOS_GRID_CONFLICT",
                    $"Multiple source nodes map to RailOS grid {key}.", node.Evidence.SourcePath, node.Id));
                continue;
            }
            var cell = existing ?? new ExportCell { Position = point };
            cell.SourceNode = node;
            cell.State = node.Evidence.State;
            cells[key] = cell;
            nodeCells[node.Id] = cell;
        }

        foreach (var edge in document.Topology.Edges.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            if (!nodeCells.TryGetValue(edge.FromNodeId, out var from) ||
                !nodeCells.TryGetValue(edge.ToNodeId, out var to))
            {
                diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_EDGE_ENDPOINT_MISSING",
                    "An edge endpoint was not exported because its source node was unavailable.",
                    edge.Evidence.SourcePath, edge.Id));
                continue;
            }
            var dx = to.Position.X - from.Position.X;
            var dy = to.Position.Y - from.Position.Y;
            var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (steps == 0) continue;
            if (dx != 0 && dy != 0 && Math.Abs(dx) != Math.Abs(dy))
            {
                diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_EDGE_NOT_GRID_ALIGNED",
                    "A non-axis/45-degree edge could not be rasterized without guessing.",
                    edge.Evidence.SourcePath, edge.Id));
                from.State = to.State = KnowledgeState.Approximate;
                continue;
            }

            var stepX = Math.Sign(dx);
            var stepY = Math.Sign(dy);
            var previous = from;
            for (var index = 1; index <= steps; index++)
            {
                var key = (from.Position.X + stepX * index, from.Position.Y + stepY * index);
                if (!cells.TryGetValue(key, out var current))
                {
                    current = new ExportCell
                    {
                        Position = new GridPoint(key.Item1, key.Item2),
                        State = edge.Evidence.State
                    };
                    cells[key] = current;
                }
                Connect(previous, current, stepX, stepY);
                if (edge.Evidence.State != KnowledgeState.Known)
                    previous.State = current.State = edge.Evidence.State;
                previous = current;
            }
        }
        return cells;
    }

    private static void Connect(ExportCell from, ExportCell to, int dx, int dy)
    {
        var forward = ToDirection(dx, dy);
        var reverse = ToDirection(-dx, -dy);
        from.Connections |= forward;
        to.Connections |= reverse;
    }

    private static ConnectionDirection ToDirection(int dx, int dy) => (dx, dy) switch
    {
        (-1, 0) => ConnectionDirection.Left,
        (1, 0) => ConnectionDirection.Right,
        (0, -1) => ConnectionDirection.Up,
        (0, 1) => ConnectionDirection.Down,
        (-1, -1) => ConnectionDirection.UpLeft,
        (1, -1) => ConnectionDirection.UpRight,
        (-1, 1) => ConnectionDirection.DownLeft,
        (1, 1) => ConnectionDirection.DownRight,
        _ => ConnectionDirection.None
    };

    private static (int Tag, KnowledgeState State) SelectSpeedTag(ExportCell cell)
    {
        var node = cell.SourceNode;
        var directions = cell.Connections;
        var state = cell.State;
        if (node?.Kind == TrackNodeKind.Signal)
            return directions switch
            {
                ConnectionDirection.Left | ConnectionDirection.Right => (68, KnowledgeState.Approximate),
                ConnectionDirection.Up | ConnectionDirection.Down => (70, KnowledgeState.Approximate),
                ConnectionDirection.UpLeft | ConnectionDirection.DownRight => (72, KnowledgeState.Approximate),
                ConnectionDirection.UpRight | ConnectionDirection.DownLeft => (74, KnowledgeState.Approximate),
                _ => (SelectConnectedTag(directions), KnowledgeState.Approximate)
            };
        if (node?.Kind is TrackNodeKind.Portal or TrackNodeKind.Depot)
            return (SelectTerminalTag(directions, 80), KnowledgeState.Approximate);
        if (node?.Kind == TrackNodeKind.BufferStop)
            return (SelectTerminalTag(directions, 60), KnowledgeState.Approximate);

        var tag = SelectConnectedTag(directions);
        if (tag == 1 && directions != (ConnectionDirection.Left | ConnectionDirection.Right))
            state = KnowledgeState.Approximate;
        return (tag, state);
    }

    private static int SelectConnectedTag(ConnectionDirection directions) => directions switch
    {
        ConnectionDirection.Left | ConnectionDirection.Right => 1,
        ConnectionDirection.Up | ConnectionDirection.Down => 2,
        ConnectionDirection.Right | ConnectionDirection.Up => 3,
        ConnectionDirection.Left | ConnectionDirection.Up => 4,
        ConnectionDirection.Right | ConnectionDirection.Down => 5,
        ConnectionDirection.Left | ConnectionDirection.Down => 6,
        ConnectionDirection.UpLeft | ConnectionDirection.DownRight => 18,
        ConnectionDirection.UpRight | ConnectionDirection.DownLeft => 19,
        ConnectionDirection.Left | ConnectionDirection.Right | ConnectionDirection.Down => 7,
        ConnectionDirection.Left | ConnectionDirection.Right | ConnectionDirection.Up => 9,
        ConnectionDirection.Up | ConnectionDirection.Down | ConnectionDirection.Left => 11,
        ConnectionDirection.Up | ConnectionDirection.Down | ConnectionDirection.Right => 12,
        ConnectionDirection.Left | ConnectionDirection.Right | ConnectionDirection.Up | ConnectionDirection.Down => 15,
        ConnectionDirection.Right => 60,
        ConnectionDirection.Left => 61,
        ConnectionDirection.Down => 62,
        ConnectionDirection.Up => 63,
        ConnectionDirection.UpRight => 64,
        ConnectionDirection.UpLeft => 65,
        ConnectionDirection.DownRight => 66,
        ConnectionDirection.DownLeft => 67,
        _ => 1
    };

    private static int SelectTerminalTag(ConnectionDirection directions, int baseTag) => directions switch
    {
        ConnectionDirection.Right => baseTag,
        ConnectionDirection.Left => baseTag + 1,
        ConnectionDirection.Down => baseTag + 2,
        ConnectionDirection.Up => baseTag + 3,
        ConnectionDirection.UpRight => baseTag + 4,
        ConnectionDirection.UpLeft => baseTag + 5,
        ConnectionDirection.DownRight => baseTag + 6,
        ConnectionDirection.DownLeft => baseTag + 7,
        _ => baseTag
    };

    private static bool RequiresAttribute(int speedTag) =>
        speedTag is >= 7 and <= 14 or >= 28 and <= 43 or >= 68 and <= 75 or >= 132 and <= 139;

    private static bool IsSignalTag(int speedTag) => speedTag is >= 68 and <= 75;

    // Mirrors TopPlatAllowed/BotPlatAllowed/LeftPlatAllowed/RightPlatAllowed
    // initialized by TTrack in TrackUnit.cpp. Prefer top, bottom, left, right in
    // that order so identical source data always produces identical output.
    private static int? SelectPlatformSpeedTag(int activeSpeedTag)
    {
        if (activeSpeedTag is 1 or 9 or 10 or 30 or 31 or 60 or 61 or 68 or 69 or 77 or 125 or 126 or 129 or 145)
            return 76;
        if (activeSpeedTag is 1 or 7 or 8 or 28 or 29 or 60 or 61 or 68 or 69 or 76 or 125 or 126 or 129 or 145)
            return 77;
        if (activeSpeedTag is 2 or 12 or 14 or 33 or 35 or 62 or 63 or 70 or 71 or 79 or 127 or 128 or 130 or 146)
            return 78;
        if (activeSpeedTag is 2 or 11 or 13 or 32 or 34 or 62 or 63 or 70 or 71 or 78 or 127 or 128 or 130 or 146)
            return 79;
        return null;
    }

    private static string SanitizeAnsi(string? value) => RailOsTextEncoding.Sanitize(value);

    private static void WriteNulString(TextWriter writer, string value)
    {
        writer.Write(value);
        writer.Write('\0');
        writer.WriteLine();
    }
}
