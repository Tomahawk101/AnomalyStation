namespace Anomaly.Client.Shared;

// Engine-free: compiled into the client and, linked, into tests/Anomaly.Server.Tests (Client/). The server's copy is Anomaly.Core.Tg.FlightChain,
// kept equal by ShotGeometryMirrorTests.

/// <summary>A piece of a stair flight: tg's stairs (a slope, up its dir) or a landing (a flat, its dir the way the flight goes on).</summary>
public enum StairPiece : byte
{
    None = 0,
    Slope = 1,
    Flat = 2,
}

/// <summary>
/// DEVIATION(DV822): a stair tile rises the level spacing over its flight's slopes, not a whole level. The chain: the piece ahead of a slope is on the
/// next tile in its dir and goes on with it if it is a slope of the same dir or any flat; the piece ahead of a flat goes on with it if it is a slope of the
/// flat's dir or any flat. A piece's base is the rise per slope times the slopes before it; on a slope the height is its base plus the rise times how far up
/// the tile it is (<see cref="StairRamp.Progress"/>), on a flat its base. A chain is followed at most <see cref="MaxPieces"/> pieces each way.
/// </summary>
public static class StairFlight
{
    public const int MaxPieces = 16;

    /// <summary>What stands on tile (x, y) of the level: <see cref="StairPiece.None"/> or a piece and its dir.</summary>
    public delegate (StairPiece Piece, byte Dir) PieceAt(int x, int y);

    /// <summary>The tile next to (x, y) in <paramref name="dir"/>.</summary>
    public static (int X, int Y) Step(int x, int y, byte dir) => dir switch
    {
        1 => (x, y + 1),
        2 => (x, y - 1),
        4 => (x + 1, y),
        8 => (x - 1, y),
        _ => (x, y),
    };

    /// <summary>Whether the piece <paramref name="next"/> ahead of <paramref name="piece"/> goes on with its flight.</summary>
    public static bool Continues((StairPiece Piece, byte Dir) piece, (StairPiece Piece, byte Dir) next)
        => next.Piece == StairPiece.Flat || next.Piece == StairPiece.Slope && next.Dir == piece.Dir;

    /// <summary>The slopes before the piece on (x, y) and the slopes of its whole flight (0 when it is no piece or its flight has none).</summary>
    public static (int Before, int Slopes) Measure(int x, int y, PieceAt at)
    {
        var here = at(x, y);
        if (here.Piece == StairPiece.None)
            return (0, 0);
        int before = 0, after = 0;
        (int cx, int cy) = (x, y);
        for (int n = 0; n < MaxPieces; n++)
        {
            (int lx, int ly, bool found) = Leading(cx, cy, at);
            if (!found || (lx, ly) == (x, y))
                break;
            if (at(lx, ly).Piece == StairPiece.Slope)
                before++;
            (cx, cy) = (lx, ly);
        }
        (cx, cy) = (x, y);
        var piece = here;
        for (int n = 0; n < MaxPieces; n++)
        {
            (int nx, int ny) = Step(cx, cy, piece.Dir);
            var next = at(nx, ny);
            if (!Continues(piece, next) || (nx, ny) == (x, y))
                break;
            if (next.Piece == StairPiece.Slope)
                after++;
            (cx, cy, piece) = (nx, ny, next);
        }
        return (before, before + after + (here.Piece == StairPiece.Slope ? 1 : 0));
    }

    // The piece whose "ahead" is (x, y) and goes on with it, among its four neighbours.
    private static (int X, int Y, bool Found) Leading(int x, int y, PieceAt at)
    {
        var here = at(x, y);
        foreach ((int dx, int dy) in Around)
        {
            var near = at(x + dx, y + dy);
            if (near.Piece != StairPiece.None && Step(x + dx, y + dy, near.Dir) == (x, y) && Continues(near, here))
                return (x + dx, y + dy, true);
        }
        return (0, 0, false);
    }

    private static readonly (int Dx, int Dy)[] Around = { (0, -1), (0, 1), (-1, 0), (1, 0) };

    /// <summary>
    /// How high over the floor the flight is at (<paramref name="x"/>, <paramref name="y"/>) (tile coordinates, the tile's centre its whole number) on the
    /// piece of tile (<paramref name="tileX"/>, <paramref name="tileY"/>), for floors <paramref name="levelSpacing"/> apart; false when no piece stands there.
    /// </summary>
    public static bool TryHeight(float x, float y, int tileX, int tileY, float levelSpacing, PieceAt at, out float height)
    {
        height = 0f;
        var here = at(tileX, tileY);
        if (here.Piece == StairPiece.None)
            return false;
        (int before, int slopes) = Measure(tileX, tileY, at);
        if (slopes == 0)
            return true; // a lone landing lies on the floor
        float rise = levelSpacing / slopes;
        height = rise * before + (here.Piece == StairPiece.Slope ? rise * StairRamp.Progress(here.Dir, x, y, tileX, tileY) : 0f);
        return true;
    }
}
