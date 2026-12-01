namespace Anomaly.Core.Tg;

/// <summary>
/// DEVIATION(DV822): the server's copy of the client's stair flight (<c>Anomaly.Client.Shared.StairFlight</c>, kept equal by ShotGeometryMirrorTests):
/// a stair tile rises the level spacing over its flight's slopes. A piece is 1 for a slope (tg's stairs, up its dir) and 2 for a flat (a landing, its dir
/// the way the flight goes on), 0 for none. The piece ahead of a slope goes on with it if it is a slope of the same dir or any flat; the piece ahead of a flat
/// if it is a slope of the flat's dir or any flat. A chain is followed at most <see cref="MaxPieces"/> pieces each way.
/// </summary>
public static class FlightChain
{
    public const int MaxPieces = 16;
    public const int None = 0, Slope = 1, Flat = 2;

    public static (int X, int Y) Step(int x, int y, int dir) => dir switch
    {
        1 => (x, y + 1),
        2 => (x, y - 1),
        4 => (x + 1, y),
        8 => (x - 1, y),
        _ => (x, y),
    };

    public static bool Continues((int Piece, int Dir) piece, (int Piece, int Dir) next) => next.Piece == Flat || next.Piece == Slope && next.Dir == piece.Dir;

    /// <summary>The slopes before the piece on (x, y) and the slopes of its whole flight.</summary>
    public static (int Before, int Slopes) Measure(int x, int y, Func<int, int, (int Piece, int Dir)> at)
    {
        var here = at(x, y);
        if (here.Piece == None)
            return (0, 0);
        int before = 0, after = 0;
        (int cx, int cy) = (x, y);
        for (int n = 0; n < MaxPieces; n++)
        {
            (int lx, int ly, bool found) = Leading(cx, cy, at);
            if (!found || (lx, ly) == (x, y))
                break;
            if (at(lx, ly).Piece == Slope)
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
            if (next.Piece == Slope)
                after++;
            (cx, cy, piece) = (nx, ny, next);
        }
        return (before, before + after + (here.Piece == Slope ? 1 : 0));
    }

    private static (int X, int Y, bool Found) Leading(int x, int y, Func<int, int, (int Piece, int Dir)> at)
    {
        var here = at(x, y);
        foreach ((int dx, int dy) in Around)
        {
            var near = at(x + dx, y + dy);
            if (near.Piece != None && Step(x + dx, y + dy, near.Dir) == (x, y) && Continues(near, here))
                return (x + dx, y + dy, true);
        }
        return (0, 0, false);
    }

    private static readonly (int Dx, int Dy)[] Around = { (0, -1), (0, 1), (-1, 0), (1, 0) };

    /// <summary>
    /// The flight's height over the floor (in the units of <paramref name="levelSpacing"/>) at <paramref name="east"/>, <paramref name="north"/> tiles from the
    /// centre of the piece on (x, y); false when no piece stands there.
    /// </summary>
    public static bool TryHeight(int x, int y, double east, double north, double levelSpacing, Func<int, int, (int Piece, int Dir)> at, out double height)
    {
        height = 0;
        var here = at(x, y);
        if (here.Piece == None)
            return false;
        (int before, int slopes) = Measure(x, y, at);
        if (slopes == 0)
            return true;
        double rise = levelSpacing / slopes, progress = here.Piece == Slope ? ShotGeometry.FlightProgress(here.Dir, east, north) : 0;
        height = rise * before + (double.IsNaN(progress) ? 0 : rise * progress);
        return true;
    }
}
