namespace RailRouteConverter;

/// <summary>
/// Compatibility table for the compact track alphabet used by Rail Route
/// level.txt maps.  The values describe external grid links only; display
/// glyphs and game implementation details are intentionally not reproduced.
/// </summary>
internal static class LegacyTrackGlyphCatalog
{
    private static readonly IReadOnlyDictionary<char, RailOsTrackDirection> Directions =
        new Dictionary<char, RailOsTrackDirection>
        {
            ['-'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['_'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['<'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['>'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['['] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            [']'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['('] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            [')'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['|'] = RailOsTrackDirection.Up | RailOsTrackDirection.Down,
            ['/'] = RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft,
            ['\\'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight,
            ['+'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right |
                    RailOsTrackDirection.Up | RailOsTrackDirection.Down,
            ['~'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right |
                    RailOsTrackDirection.Up | RailOsTrackDirection.Down |
                    RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight |
                    RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight,

            ['Ϗ'] = RailOsTrackDirection.Right,
            ['ϐ'] = RailOsTrackDirection.UpRight,
            ['ϑ'] = RailOsTrackDirection.Up,
            ['ϒ'] = RailOsTrackDirection.UpLeft,
            ['ϓ'] = RailOsTrackDirection.Left,
            ['ϔ'] = RailOsTrackDirection.DownLeft,
            ['ϕ'] = RailOsTrackDirection.Down,
            ['ϖ'] = RailOsTrackDirection.DownRight,

            ['ξ'] = RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft,
            ['ο'] = RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft,
            ['ς'] = RailOsTrackDirection.Left | RailOsTrackDirection.UpRight,
            ['ν'] = RailOsTrackDirection.Left | RailOsTrackDirection.DownRight,
            ['σ'] = RailOsTrackDirection.Up | RailOsTrackDirection.DownRight,
            ['π'] = RailOsTrackDirection.Up | RailOsTrackDirection.DownLeft,
            ['ρ'] = RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft,
            ['τ'] = RailOsTrackDirection.Down | RailOsTrackDirection.UpRight,

            ['β'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft,
            ['γ'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight,
            ['δ'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownRight,
            ['α'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft,
            ['η'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Right,
            ['ζ'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left,
            ['ι'] = RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right,
            ['κ'] = RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Left,
            ['θ'] = RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft |
                    RailOsTrackDirection.Left | RailOsTrackDirection.Right,
            ['ε'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight |
                    RailOsTrackDirection.Left | RailOsTrackDirection.Right,

            ['↢'] = RailOsTrackDirection.UpRight | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left,
            ['↣'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right,
            ['λ'] = RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight,
            ['μ'] = RailOsTrackDirection.Up | RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight,
            ['υ'] = RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft,
            ['φ'] = RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownRight,
            ['χ'] = RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft,
            ['ψ'] = RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight,
            ['ω'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Down,
            ['ϊ'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.Up | RailOsTrackDirection.DownRight,
            ['ϋ'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.Up |
                    RailOsTrackDirection.DownRight | RailOsTrackDirection.Down,
            ['ό'] = RailOsTrackDirection.Up | RailOsTrackDirection.UpRight |
                    RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft,
            ['ύ'] = RailOsTrackDirection.Up | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft,
            ['ώ'] = RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft | RailOsTrackDirection.UpRight,
            ['Γ'] = RailOsTrackDirection.Left | RailOsTrackDirection.UpRight | RailOsTrackDirection.Down,
            ['Δ'] = RailOsTrackDirection.Left | RailOsTrackDirection.Up | RailOsTrackDirection.DownRight,
            ['Ε'] = RailOsTrackDirection.Up | RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft,
            ['Ζ'] = RailOsTrackDirection.Right | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft,

            ['┼'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right |
                    RailOsTrackDirection.Up | RailOsTrackDirection.Down,
            ['├'] = RailOsTrackDirection.Up | RailOsTrackDirection.Right | RailOsTrackDirection.Down,
            ['┬'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Down,
            ['┤'] = RailOsTrackDirection.Left | RailOsTrackDirection.Up | RailOsTrackDirection.Down,
            ['┴'] = RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up,
            ['╳'] = RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight |
                    RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight
        };

    internal static bool TryGetDirections(char glyph, out RailOsTrackDirection directions) =>
        Directions.TryGetValue(glyph, out directions);

    internal static bool HasSignalOverlay(string cell) =>
        cell.Skip(1).Any(character => character is >= '\u0300' and <= '\u0305');

    internal static GridVector? SignalTravel(string cell, RailOsTrackDirection connections)
    {
        var glyph = cell[0];
        if (glyph is '>' or ']' or ')') return new(1, 0);
        if (glyph is '<' or '[' or '(') return new(-1, 0);

        // The legacy combining alphabet stores the east/west signal direction:
        // 0300/2/4 are west and 0301/3/5 are east (auto, shunting and
        // manual respectively).  For diagonals east/west selects the branch
        // with positive/negative X.  A vertical signal cannot be established
        // from this east/west-only legacy marker without guessing.
        var marker = cell.Skip(1).FirstOrDefault(character => character is >= '\u0300' and <= '\u0305');
        if (marker == default) return null;
        var eastSide = marker is '\u0301' or '\u0303' or '\u0305';
        return connections switch
        {
            RailOsTrackDirection.Left | RailOsTrackDirection.Right => eastSide ? new(1, 0) : new(-1, 0),
            RailOsTrackDirection.Up | RailOsTrackDirection.Down => null,
            RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight => eastSide ? new(1, 1) : new(-1, -1),
            RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft => eastSide ? new(1, -1) : new(-1, 1),
            _ => null
        };
    }

    internal static bool HasTunnelPortalOverlay(string cell) =>
        cell.Skip(1).Any(character => character is >= '\u0310' and <= '\u035F');

    internal static bool IsProprietaryTrackGlyph(char glyph) => glyph > 127 && Directions.ContainsKey(glyph);
}
