namespace RailRouteConverter;

/// <summary>
/// RailOS link directions.  Values intentionally match the converter's compact
/// connection mask rather than RailOS's numeric link identifiers.
/// </summary>
[Flags]
public enum RailOsTrackDirection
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

internal sealed record RailOsTrackDefinition(
    int SpeedTag,
    RailOsTrackDirection AdjacentDirections,
    bool RequiresAttribute = false,
    bool IsSignal = false);

/// <summary>
/// Central mirror of the active-track tags, links and relevant configuration
/// fields in RailOS TrackUnit.cpp.  End and gap links are deliberately excluded
/// from <see cref="RailOsTrackDefinition.AdjacentDirections"/> because they do
/// not require a reciprocal element in the neighbouring grid cell.
/// </summary>
public static class RailOsTrackCatalog
{
    private static readonly IReadOnlyDictionary<int, RailOsTrackDefinition> Definitions = BuildDefinitions();

    private static readonly IReadOnlyDictionary<RailOsTrackDirection, int> ConnectedTags =
        new Dictionary<RailOsTrackDirection, int>
        {
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right] = 1,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down] = 2,
            [RailOsTrackDirection.Right | RailOsTrackDirection.Down] = 3,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Down] = 4,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Right] = 5,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Left] = 6,

            [RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft] = 18,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight] = 19,
            [RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right] = 20,
            [RailOsTrackDirection.Left | RailOsTrackDirection.DownRight] = 21,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right] = 22,
            [RailOsTrackDirection.Left | RailOsTrackDirection.UpRight] = 23,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.Down] = 24,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.Down] = 25,
            [RailOsTrackDirection.Up | RailOsTrackDirection.DownRight] = 26,
            [RailOsTrackDirection.Up | RailOsTrackDirection.DownLeft] = 27,

            // Where RailOS has two point tags with the same external links, use
            // the lower tag deterministically; the attribute controls the route.
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up] = 7,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Down] = 9,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Left] = 11,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Right] = 12,

            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight] = 28,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft] = 29,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownRight] = 30,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft] = 31,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft] = 32,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight] = 33,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft] = 34,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownRight] = 35,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up] = 36,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up] = 37,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Down] = 38,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Down] = 39,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left] = 40,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right] = 41,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Left] = 42,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Right] = 43,

            [RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight] = 132,
            [RailOsTrackDirection.Left | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownRight] = 133,
            [RailOsTrackDirection.Up | RailOsTrackDirection.DownRight | RailOsTrackDirection.DownLeft] = 134,
            [RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft | RailOsTrackDirection.UpLeft] = 135,
            [RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Up] = 136,
            [RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up | RailOsTrackDirection.Right] = 137,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right | RailOsTrackDirection.Down] = 138,
            [RailOsTrackDirection.UpRight | RailOsTrackDirection.Down | RailOsTrackDirection.Left] = 139,

            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up | RailOsTrackDirection.Down] = 15,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight] = 16,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up | RailOsTrackDirection.Down] = 44,
            [RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft] = 45,
            [RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft] = 46,
            [RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Right] = 47,

            // A plain one-link source endpoint is represented as a buffer.  The
            // selected tag's Connection link, not its End link, faces the track.
            [RailOsTrackDirection.Right] = 60,
            [RailOsTrackDirection.Left] = 61,
            [RailOsTrackDirection.Up] = 62,
            [RailOsTrackDirection.Down] = 63,
            [RailOsTrackDirection.DownRight] = 64,
            [RailOsTrackDirection.DownLeft] = 65,
            [RailOsTrackDirection.UpRight] = 66,
            [RailOsTrackDirection.UpLeft] = 67
        };

    public static bool TrySelectConnectedTag(RailOsTrackDirection directions, out int speedTag) =>
        ConnectedTags.TryGetValue(directions, out speedTag);

    public static string FormatDirections(RailOsTrackDirection directions)
    {
        if (directions == RailOsTrackDirection.None) return "None";
        var values = Enum.GetValues<RailOsTrackDirection>()
            .Where(value => value != RailOsTrackDirection.None && directions.HasFlag(value));
        return string.Join('+', values);
    }

    internal static bool TryGetDefinition(int speedTag, out RailOsTrackDefinition definition) =>
        Definitions.TryGetValue(speedTag, out definition!);

    internal static bool RequiresAttribute(int speedTag) =>
        TryGetDefinition(speedTag, out var definition) && definition.RequiresAttribute;

    internal static bool IsSignal(int speedTag) =>
        TryGetDefinition(speedTag, out var definition) && definition.IsSignal;

    internal static (int X, int Y) Offset(RailOsTrackDirection direction) => direction switch
    {
        RailOsTrackDirection.UpLeft => (-1, -1),
        RailOsTrackDirection.Up => (0, -1),
        RailOsTrackDirection.UpRight => (1, -1),
        RailOsTrackDirection.Left => (-1, 0),
        RailOsTrackDirection.Right => (1, 0),
        RailOsTrackDirection.DownLeft => (-1, 1),
        RailOsTrackDirection.Down => (0, 1),
        RailOsTrackDirection.DownRight => (1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "A single RailOS direction is required.")
    };

    internal static RailOsTrackDirection Reciprocal(RailOsTrackDirection direction) => direction switch
    {
        RailOsTrackDirection.UpLeft => RailOsTrackDirection.DownRight,
        RailOsTrackDirection.Up => RailOsTrackDirection.Down,
        RailOsTrackDirection.UpRight => RailOsTrackDirection.DownLeft,
        RailOsTrackDirection.Left => RailOsTrackDirection.Right,
        RailOsTrackDirection.Right => RailOsTrackDirection.Left,
        RailOsTrackDirection.DownLeft => RailOsTrackDirection.UpRight,
        RailOsTrackDirection.Down => RailOsTrackDirection.Up,
        RailOsTrackDirection.DownRight => RailOsTrackDirection.UpLeft,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "A single RailOS direction is required.")
    };

    internal static IEnumerable<RailOsTrackDirection> EachDirection(RailOsTrackDirection directions)
    {
        foreach (var direction in Enum.GetValues<RailOsTrackDirection>())
            if (direction != RailOsTrackDirection.None && directions.HasFlag(direction))
                yield return direction;
    }

    private static IReadOnlyDictionary<int, RailOsTrackDefinition> BuildDefinitions()
    {
        var definitions = new Dictionary<int, RailOsTrackDefinition>();
        void Add(int tag, RailOsTrackDirection directions, bool attribute = false, bool signal = false) =>
            definitions.Add(tag, new(tag, directions, attribute, signal));
        void AddPair(int firstTag, int secondTag, RailOsTrackDirection directions, bool attribute = false, bool signal = false)
        {
            Add(firstTag, directions, attribute, signal);
            Add(secondTag, directions, attribute, signal);
        }

        Add(1, RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        Add(2, RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(3, RailOsTrackDirection.Right | RailOsTrackDirection.Down);
        Add(4, RailOsTrackDirection.Left | RailOsTrackDirection.Down);
        Add(5, RailOsTrackDirection.Up | RailOsTrackDirection.Right);
        Add(6, RailOsTrackDirection.Up | RailOsTrackDirection.Left);
        AddPair(7, 8, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up, attribute: true);
        AddPair(9, 10, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Down, attribute: true);
        Add(11, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Left, attribute: true);
        Add(12, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Right, attribute: true);
        Add(13, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Left, attribute: true);
        Add(14, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Right, attribute: true);
        Add(15, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(16, RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight);

        Add(18, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(19, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight);
        Add(20, RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right);
        Add(21, RailOsTrackDirection.Left | RailOsTrackDirection.DownRight);
        Add(22, RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right);
        Add(23, RailOsTrackDirection.Left | RailOsTrackDirection.UpRight);
        Add(24, RailOsTrackDirection.UpRight | RailOsTrackDirection.Down);
        Add(25, RailOsTrackDirection.UpLeft | RailOsTrackDirection.Down);
        Add(26, RailOsTrackDirection.Up | RailOsTrackDirection.DownRight);
        Add(27, RailOsTrackDirection.Up | RailOsTrackDirection.DownLeft);

        foreach (var (tag, directions) in new (int, RailOsTrackDirection)[]
        {
            (28, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight),
            (29, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft),
            (30, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownRight),
            (31, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft),
            (32, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft),
            (33, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight),
            (34, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft),
            (35, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownRight),
            (36, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up),
            (37, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up),
            (38, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Down),
            (39, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Down),
            (40, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left),
            (41, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right),
            (42, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Left),
            (43, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Right)
        }) Add(tag, directions, attribute: true);

        Add(44, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(45, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(46, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(47, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Right);

        // Bridge tags use the same neighbouring positions as their two tracks;
        // the distinction between over/under routes is internal to the tag.
        AddPair(48, 49, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        AddPair(50, 51, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(52, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight);
        Add(53, RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(54, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(55, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(56, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        Add(57, RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight);
        Add(58, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        Add(59, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Left | RailOsTrackDirection.Right);

        // Only the Connection (second) link is adjacent for buffers,
        // continuations and gaps.  Their first link is End/Gap respectively.
        var terminalConnections = new[]
        {
            RailOsTrackDirection.Right, RailOsTrackDirection.Left,
            RailOsTrackDirection.Up, RailOsTrackDirection.Down,
            RailOsTrackDirection.DownRight, RailOsTrackDirection.DownLeft,
            RailOsTrackDirection.UpRight, RailOsTrackDirection.UpLeft
        };
        for (var index = 0; index < terminalConnections.Length; index++)
        {
            Add(60 + index, terminalConnections[index]);
            Add(80 + index, terminalConnections[index]);
            Add(88 + index, terminalConnections[index]);
        }

        AddPair(68, 69, RailOsTrackDirection.Left | RailOsTrackDirection.Right, attribute: true, signal: true);
        AddPair(70, 71, RailOsTrackDirection.Up | RailOsTrackDirection.Down, attribute: true, signal: true);
        Add(72, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight, attribute: true, signal: true);
        Add(73, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft, attribute: true, signal: true);
        Add(74, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft, attribute: true, signal: true);
        Add(75, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight, attribute: true, signal: true);

        AddPair(125, 126, RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        AddPair(127, 128, RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        Add(129, RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        Add(130, RailOsTrackDirection.Up | RailOsTrackDirection.Down);

        foreach (var (tag, directions) in new (int, RailOsTrackDirection)[]
        {
            (132, RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight),
            (133, RailOsTrackDirection.Left | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownRight),
            (134, RailOsTrackDirection.Up | RailOsTrackDirection.DownRight | RailOsTrackDirection.DownLeft),
            (135, RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft | RailOsTrackDirection.UpLeft),
            (136, RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Up),
            (137, RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up | RailOsTrackDirection.Right),
            (138, RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right | RailOsTrackDirection.Down),
            (139, RailOsTrackDirection.UpRight | RailOsTrackDirection.Down | RailOsTrackDirection.Left)
        }) Add(tag, directions, attribute: true);

        AddPair(140, 141, RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft);
        AddPair(142, 143, RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight);
        Add(145, RailOsTrackDirection.Left | RailOsTrackDirection.Right);
        Add(146, RailOsTrackDirection.Up | RailOsTrackDirection.Down);
        return definitions;
    }
}
