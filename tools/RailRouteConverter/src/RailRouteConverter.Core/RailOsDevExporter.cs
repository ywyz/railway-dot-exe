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
    private enum SemanticFallback
    {
        None,
        SignalAsTrack,
        TerminalAsTrack
    }

    private sealed class ExportCell
    {
        public required GridPoint Position { get; init; }
        public TrackNode? SourceNode { get; set; }
        public RailOsTrackDirection Connections { get; set; }
        public KnowledgeState State { get; set; } = KnowledgeState.Known;
    }

    private sealed record ExportText(int HPos, int VPos, string Text);

    public RailOsExportResult Export(ConversionDocument document, string outputPath, RailOsExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new();
        if (options.Scale is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(options.Scale));
        var diagnostics = new List<Diagnostic>();
        var cells = BuildExportGrid(document, options, diagnostics);
        NormalizeUnsupportedJunctions(cells, diagnostics);
        var elements = new List<(ExportCell Cell, int SpeedTag, KnowledgeState State)>();
        var ansiNameLosses = 0;
        var approximateElements = 0;
        var signalTrackFallbacks = 0;
        var signalDirectionFallbacks = 0;
        var terminalTrackFallbacks = 0;

        foreach (var cell in cells.Values.OrderBy(c => c.Position.Y).ThenBy(c => c.Position.X))
        {
            var node = cell.SourceNode;
            if (!string.IsNullOrEmpty(node?.Name) && !RailOsTextEncoding.CanEncode(node.Name))
                ansiNameLosses++;
            if (!TrySelectSpeedTag(cell, out var tag, out var state, out var semanticFallback))
            {
                diagnostics.Add(new(DiagnosticSeverity.Error, "RAILOS_CONNECTION_MASK_UNSUPPORTED",
                    $"RailOS has no unambiguous DEV tag for {cell.SourceNode?.Kind ?? TrackNodeKind.Plain} " +
                    $"at ({cell.Position.X},{cell.Position.Y}) with connection mask 0x{(int)cell.Connections:X2} " +
                    $"({RailOsTrackCatalog.FormatDirections(cell.Connections)}). Split or annotate this junction before export.",
                    cell.SourceNode?.Evidence.SourcePath, cell.SourceNode?.Id));
                continue;
            }
            if (state != KnowledgeState.Known)
                approximateElements++;
            if (semanticFallback == SemanticFallback.SignalAsTrack)
                signalTrackFallbacks++;
            else if (semanticFallback == SemanticFallback.TerminalAsTrack)
                terminalTrackFallbacks++;
            elements.Add((cell, tag, state));
            if (node?.Kind == TrackNodeKind.Signal && IsSignalTag(tag) &&
                (node.SignalTravel is null || !SignalTagMatchesTravel(tag, node.SignalTravel)))
                signalDirectionFallbacks++;
        }
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new(outputPath, 0, diagnostics);
        if (approximateElements > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_ELEMENTS_APPROXIMATE",
                $"{approximateElements} elements use approximate RailOS speed tags and require Track Build inspection.", "$"));
        if (signalTrackFallbacks > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_SIGNAL_GEOMETRY_APPROXIMATE",
                $"{signalTrackFallbacks} Rail Route signals are on curves, points or endpoints that RailOS cannot represent as signal tags; " +
                "their track connectivity was preserved and signal placement was left for manual Track Build review.", "$"));
        if (signalDirectionFallbacks > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_SIGNAL_DIRECTION_APPROXIMATE",
                $"{signalDirectionFallbacks} signals had no source-evidenced direction compatible with their exported straight track; " +
                "the deterministic fallback direction requires manual review.", "$"));
        if (terminalTrackFallbacks > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_TERMINAL_GEOMETRY_APPROXIMATE",
                $"{terminalTrackFallbacks} portals, depots or buffer markers have multiple track links; their connectivity was preserved " +
                "as ordinary track and terminal placement was left for manual Track Build review.", "$"));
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
        // Text remains useful even when RailOS cannot place an operational
        // inactive platform on a diagonal/complex active tag.  This guarantees
        // the source platform identity stays visible while the warning keeps
        // the missing operational platform semantics explicit.
        var textElements = platformCandidates
            .OrderBy(platform => platform.Cell.Position.Y).ThenBy(platform => platform.Cell.Position.X)
            .Select(platform => new ExportText(
                checked(platform.Cell.Position.X * 16),
                checked(platform.Cell.Position.Y * 16 - 20),
                platform.Name))
            .ToList();
        if (textElements.Count > 0)
            diagnostics.Add(new(DiagnosticSeverity.Info, "RAILOS_PLATFORM_LABELS_WRITTEN",
                $"Wrote {textElements.Count} visible platform labels as RailOS text elements ({inactivePlatforms.Count} also have operational platform elements).",
                "$"));
        var signalTagCounts = elements.Where(element => IsSignalTag(element.SpeedTag))
            .GroupBy(element => element.SpeedTag).OrderBy(group => group.Key)
            .Select(group => $"{group.Key}:{group.Count()}").ToList();
        if (signalTagCounts.Count > 0)
            diagnostics.Add(new(DiagnosticSeverity.Info, "RAILOS_SIGNAL_DIRECTION_SUMMARY",
                $"Exported directional RailOS signal tags {string.Join(", ", signalTagCounts)}.", "$"));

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
        writer.WriteLine(textElements.Count);
        foreach (var textElement in textElements)
        {
            writer.WriteLine(textElement.HPos);
            writer.WriteLine(textElement.VPos);
            WriteNulString(writer, textElement.Text);
            WriteNulString(writer, "Microsoft YaHei");
            writer.WriteLine("10"); // point size
            writer.WriteLine("0");  // black; RailOS changes it to white on a dark background
            writer.WriteLine("134"); // GB2312_CHARSET
            writer.WriteLine("0");  // regular
        }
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

    private static void NormalizeUnsupportedJunctions(
        Dictionary<(int X, int Y), ExportCell> cells,
        List<Diagnostic> diagnostics)
    {
        var splitCount = 0;
        while (true)
        {
            var candidate = cells.Values
                .Where(cell => DirectionCount(cell.Connections) >= 3 &&
                               !RailOsTrackCatalog.TrySelectConnectedTag(cell.Connections, out _))
                .OrderBy(cell => cell.Position.Y)
                .ThenBy(cell => cell.Position.X)
                .FirstOrDefault(cell => TrySplitUnsupportedJunction(cells, cell));
            if (candidate is null)
                break;
            splitCount++;
        }

        if (splitCount > 0)
            diagnostics.Add(new(DiagnosticSeverity.Warning, "RAILOS_JUNCTION_SPLIT_APPROXIMATE",
                $"{splitCount} high-degree Rail Route junctions were expanded into adjacent RailOS track cells " +
                "to preserve reciprocal connectivity. Inspect their route geometry in Track Build.", "$"));
    }

    private static bool TrySplitUnsupportedJunction(
        Dictionary<(int X, int Y), ExportCell> cells,
        ExportCell center)
    {
        var originalDirections = RailOsTrackCatalog.EachDirection(center.Connections).ToArray();
        if (originalDirections.Length < 3)
            return false;

        var extensionDirections = RailOsTrackCatalog.EachDirection(
            RailOsTrackDirection.Left | RailOsTrackDirection.Right |
            RailOsTrackDirection.Up | RailOsTrackDirection.Down |
            RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight |
            RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight)
            .Select(direction =>
            {
                var offset = RailOsTrackCatalog.Offset(direction);
                cells.TryGetValue((center.Position.X + offset.X, center.Position.Y + offset.Y), out var cell);
                var connected = center.Connections.HasFlag(direction);
                return (Direction: direction, Cell: cell, Connected: connected);
            })
            .Where(candidate => candidate.Cell is null && !candidate.Connected ||
                                candidate.Cell is not null && candidate.Connected &&
                                candidate.Cell.Connections.HasFlag(RailOsTrackCatalog.Reciprocal(candidate.Direction)))
            .OrderBy(candidate => candidate.Cell is null ? 0 : 1)
            .ThenBy(candidate => (int)candidate.Direction)
            .ToArray();

        foreach (var extensionCandidate in extensionDirections)
        {
            var extensionDirection = extensionCandidate.Direction;
            var extensionOffset = RailOsTrackCatalog.Offset(extensionDirection);
            var extensionKey = (center.Position.X + extensionOffset.X, center.Position.Y + extensionOffset.Y);
            var existingExtension = extensionCandidate.Cell;

            var subsetLimit = 1 << originalDirections.Length;
            for (var subset = 1; subset < subsetLimit - 1; subset++)
            {
                var movedDirections = originalDirections
                    .Where((direction, index) => direction != extensionDirection && (subset & (1 << index)) != 0)
                    .ToArray();
                if (movedDirections.Length == 0)
                    continue;
                var retainedDirections = originalDirections.Except(movedDirections).ToArray();
                var centerMask = retainedDirections.Aggregate(
                    extensionDirection, (mask, direction) => mask | direction);
                if (!CanRepresent(center, centerMask))
                    continue;

                var extensionMask = existingExtension?.Connections ?? RailOsTrackCatalog.Reciprocal(extensionDirection);
                var neighbourChanges = new List<(ExportCell Cell, RailOsTrackDirection Mask)>();
                var valid = true;
                foreach (var movedDirection in movedDirections)
                {
                    var neighbourOffset = RailOsTrackCatalog.Offset(movedDirection);
                    var neighbourKey = (center.Position.X + neighbourOffset.X, center.Position.Y + neighbourOffset.Y);
                    if (!cells.TryGetValue(neighbourKey, out var neighbour) ||
                        !neighbour.Connections.HasFlag(RailOsTrackCatalog.Reciprocal(movedDirection)))
                    {
                        valid = false;
                        break;
                    }

                    var deltaX = neighbourOffset.X - extensionOffset.X;
                    var deltaY = neighbourOffset.Y - extensionOffset.Y;
                    if (Math.Abs(deltaX) > 1 || Math.Abs(deltaY) > 1)
                    {
                        valid = false;
                        break;
                    }
                    var fromExtension = ToDirection(deltaX, deltaY);
                    if (fromExtension == RailOsTrackDirection.None || extensionMask.HasFlag(fromExtension))
                    {
                        valid = false;
                        break;
                    }

                    extensionMask |= fromExtension;
                    var neighbourMask = neighbour.Connections & ~RailOsTrackCatalog.Reciprocal(movedDirection);
                    neighbourMask |= RailOsTrackCatalog.Reciprocal(fromExtension);
                    if (!CanRepresent(neighbour, neighbourMask))
                    {
                        valid = false;
                        break;
                    }
                    neighbourChanges.Add((neighbour, neighbourMask));
                }

                var extension = existingExtension ?? new ExportCell
                    {
                        Position = new GridPoint(extensionKey.Item1, extensionKey.Item2),
                        State = KnowledgeState.Approximate
                    };
                if (!valid || !CanRepresent(extension, extensionMask))
                    continue;

                center.Connections = centerMask;
                center.State = KnowledgeState.Approximate;
                extension.Connections = extensionMask;
                extension.State = KnowledgeState.Approximate;
                foreach (var (neighbour, mask) in neighbourChanges)
                {
                    neighbour.Connections = mask;
                    neighbour.State = KnowledgeState.Approximate;
                }
                if (existingExtension is null)
                    cells.Add(extensionKey, extension);
                return true;
            }
        }
        return false;
    }

    private static bool CanRepresent(ExportCell cell, RailOsTrackDirection directions)
    {
        var previous = cell.Connections;
        cell.Connections = directions;
        var representable = TrySelectSpeedTag(cell, out _, out _, out _);
        cell.Connections = previous;
        return representable;
    }

    private static int DirectionCount(RailOsTrackDirection directions) =>
        RailOsTrackCatalog.EachDirection(directions).Count();

    private static bool TrySelectSpeedTag(
        ExportCell cell,
        out int tag,
        out KnowledgeState state,
        out SemanticFallback semanticFallback)
    {
        var node = cell.SourceNode;
        var directions = cell.Connections;
        state = cell.State;
        semanticFallback = SemanticFallback.None;
        if (node?.Kind == TrackNodeKind.Signal)
        {
            tag = SelectSignalTag(directions, node.SignalTravel);
            if (node.SignalTravel is null || !SignalTagMatchesTravel(tag, node.SignalTravel))
                state = KnowledgeState.Approximate;
            if (tag != 0)
                return true;
            if (RailOsTrackCatalog.TrySelectConnectedTag(directions, out tag))
            {
                semanticFallback = SemanticFallback.SignalAsTrack;
                return true;
            }
            return false;
        }
        if (node?.Kind is TrackNodeKind.Portal or TrackNodeKind.Depot)
        {
            state = KnowledgeState.Approximate;
            if (TrySelectTerminalTag(directions, 80, out tag))
                return true;
            if (RailOsTrackCatalog.TrySelectConnectedTag(directions, out tag))
            {
                semanticFallback = SemanticFallback.TerminalAsTrack;
                return true;
            }
            return false;
        }
        if (node?.Kind == TrackNodeKind.BufferStop)
        {
            state = KnowledgeState.Approximate;
            if (TrySelectTerminalTag(directions, 60, out tag))
                return true;
            if (RailOsTrackCatalog.TrySelectConnectedTag(directions, out tag))
            {
                semanticFallback = SemanticFallback.TerminalAsTrack;
                return true;
            }
            return false;
        }

        return RailOsTrackCatalog.TrySelectConnectedTag(directions, out tag);
    }

    private static int SelectSignalTag(RailOsTrackDirection directions, GridVector? travel) => directions switch
    {
        RailOsTrackDirection.Left | RailOsTrackDirection.Right => travel?.X < 0 ? 69 : 68,
        RailOsTrackDirection.Up | RailOsTrackDirection.Down => travel?.Y > 0 ? 71 : 70,
        RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight => travel is { X: > 0, Y: > 0 } ? 75 : 72,
        RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft => travel is { X: < 0, Y: > 0 } ? 74 : 73,
        _ => 0
    };

    private static bool SignalTagMatchesTravel(int tag, GridVector travel) => tag switch
    {
        68 => travel is { X: > 0, Y: 0 },
        69 => travel is { X: < 0, Y: 0 },
        70 => travel is { X: 0, Y: < 0 },
        71 => travel is { X: 0, Y: > 0 },
        72 => travel is { X: < 0, Y: < 0 },
        73 => travel is { X: > 0, Y: < 0 },
        74 => travel is { X: < 0, Y: > 0 },
        75 => travel is { X: > 0, Y: > 0 },
        _ => false
    };

    private static bool TrySelectTerminalTag(RailOsTrackDirection directions, int baseTag, out int tag)
    {
        var offset = directions switch
        {
            RailOsTrackDirection.Right => 0,
            RailOsTrackDirection.Left => 1,
            RailOsTrackDirection.Up => 2,
            RailOsTrackDirection.Down => 3,
            RailOsTrackDirection.DownRight => 4,
            RailOsTrackDirection.DownLeft => 5,
            RailOsTrackDirection.UpRight => 6,
            RailOsTrackDirection.UpLeft => 7,
            _ => -1
        };
        tag = offset < 0 ? 0 : baseTag + offset;
        return offset >= 0;
    }

    private static bool RequiresAttribute(int speedTag) => RailOsTrackCatalog.RequiresAttribute(speedTag);

    private static bool IsSignalTag(int speedTag) => RailOsTrackCatalog.IsSignal(speedTag);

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
