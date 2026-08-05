using System.Text.Json.Serialization;

namespace RailRouteConverter;

public enum RailRouteInputKind { Unknown, LegacyLevelText, SavedMapMessagePack }
public enum KnowledgeState { Known, Approximate, Unknown }
public enum DiagnosticSeverity { Info, Warning, Error }
public enum LicenseStatus { LocalUseOnly, AuthorizedForRedistribution }
public enum TrackNodeKind { Plain, Switch, Crossing, Signal, Platform, Portal, Depot, BufferStop, Unknown }
public enum TrackGeometry { Horizontal, Vertical, DiagonalDown, DiagonalUp, Curve, Unknown }
public enum TravelDirection { Both, Forward, Reverse, Unknown }

public sealed record Diagnostic(
    DiagnosticSeverity Severity,
    string Code,
    string Message,
    string? SourcePath = null,
    string? SourceObjectId = null);

public sealed record SourceMetadata
{
    public required string InputFileName { get; init; }
    public required RailRouteInputKind InputKind { get; init; }
    public required long FileSize { get; init; }
    public required string Sha256 { get; init; }
    public string? WorkshopId { get; init; }
    public string? MapName { get; init; }
    public string? MapUuid { get; init; }
    public string? Author { get; init; }
    public string? GameVersion { get; init; }
    public LicenseStatus LicenseStatus { get; init; } = LicenseStatus.LocalUseOnly;
    public string? LicenseExpression { get; init; }
    public string? AuthorizationEvidence { get; init; }
}

public sealed record SourceEvidence(
    string InputKind,
    string SourcePath,
    string? SourceObjectId,
    KnowledgeState State = KnowledgeState.Known);

public sealed record GridPoint(int X, int Y);
public sealed record GridVector(int X, int Y);

public sealed record TrackNode
{
    public required string Id { get; init; }
    public required GridPoint Position { get; init; }
    public TrackNodeKind Kind { get; init; } = TrackNodeKind.Unknown;
    public string? Name { get; init; }
    public string? Platform { get; init; }
    public TravelDirection Direction { get; init; } = TravelDirection.Unknown;
    /// <summary>
    /// Unit vector for the movement governed by a signal.  This is kept in
    /// source-grid coordinates so rotations can be applied before RailOS tag
    /// selection without coupling the source model to a RailOS speed tag.
    /// </summary>
    public GridVector? SignalTravel { get; init; }
    public required SourceEvidence Evidence { get; init; }
}

public sealed record TrackEdge
{
    public required string Id { get; init; }
    public required string FromNodeId { get; init; }
    public required string ToNodeId { get; init; }
    public TrackGeometry Geometry { get; init; } = TrackGeometry.Unknown;
    public double? DistanceMetres { get; init; }
    public double? SpeedLimitKph { get; init; }
    public TravelDirection Direction { get; init; } = TravelDirection.Unknown;
    public required SourceEvidence Evidence { get; init; }
}

public sealed record ScheduledStop(
    string Location,
    string? Platform,
    TimeOnly? Arrival,
    TimeOnly? Departure,
    KnowledgeState State,
    SourceEvidence Evidence);

public sealed record TrainService
{
    public required string Id { get; init; }
    public string? TrainType { get; init; }
    public double? MaximumSpeedKph { get; init; }
    public IReadOnlyList<ScheduledStop> Stops { get; init; } = [];
    public required SourceEvidence Evidence { get; init; }
}

public sealed record RailTopology
{
    public IReadOnlyList<TrackNode> Nodes { get; init; } = [];
    public IReadOnlyList<TrackEdge> Edges { get; init; } = [];
    public IReadOnlyList<TrainService> Services { get; init; } = [];
}

public sealed record ConversionDocument
{
    public required SourceMetadata Source { get; init; }
    public required RailTopology Topology { get; init; }
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    [JsonIgnore]
    internal object? ParsedPayload { get; init; }
}

public sealed record ReaderLimits(
    long MaxFileBytes = 64L * 1024 * 1024,
    int MaxCollectionItems = 1_000_000,
    int MaxTotalValues = 10_000_000,
    int MaxStringCharacters = 1_000_000,
    int MaxDepth = 64);

public sealed record ReadOptions
{
    public ReaderLimits Limits { get; init; } = new();
    public LicenseStatus LicenseStatus { get; init; } = LicenseStatus.LocalUseOnly;
    public string? LicenseExpression { get; init; }
    public string? AuthorizationEvidence { get; init; }
}

public sealed class MapReadException(string message, string? fieldPath = null, Exception? innerException = null)
    : Exception(fieldPath is null ? message : $"{message} (field: {fieldPath})", innerException)
{
    public string? FieldPath { get; } = fieldPath;
}
