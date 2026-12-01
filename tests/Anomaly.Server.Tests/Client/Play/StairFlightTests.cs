using Anomaly.Client.Shared;
using Anomaly.Core.Tg;

namespace Anomaly.Server.Tests.Client.Play;

/// <summary>DV822, DV823: a stair tile rises the level spacing over its flight's slopes; a landing lies flat at its height and carries the flight on.</summary>
public sealed class StairFlightTests
{
    private const byte N = 1, S = 2, E = 4, W = 8;

    // A level's pieces by tile: 's' + dir for a slope, 'f' + dir for a flat.
    internal static StairFlight.PieceAt Pieces(params (int X, int Y, StairPiece Piece, byte Dir)[] pieces)
        => (x, y) => pieces.FirstOrDefault(p => p.X == x && p.Y == y) is var p && p.Piece != StairPiece.None ? (p.Piece, p.Dir) : (StairPiece.None, (byte)0);

    internal static float HeightAt(StairFlight.PieceAt at, int x, int y, float spacing, float east = 0f, float north = 0f)
    {
        Assert.True(StairFlight.TryHeight(x + east, y + north, x, y, spacing, at, out float h));
        return h;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AStraightFlightRisesTheSpacingOverItsSlopes(int slopes)
    {
        var at = Pieces(Enumerable.Range(0, slopes).Select(i => (5, 5 + i, StairPiece.Slope, N)).ToArray());
        for (int i = 0; i < slopes; i++)
        {
            Assert.Equal((i, slopes), StairFlight.Measure(5, 5 + i, at));
            Assert.Equal(3f * i / slopes, HeightAt(at, 5, 5 + i, 3f, north: -0.5f), 4); // the low edge: the base
            Assert.Equal(3f * (i + 1) / slopes, HeightAt(at, 5, 5 + i, 3f, north: 0.5f), 4); // the high edge
        }
    }

    [Theory]
    [InlineData(2f)]
    [InlineData(3f)]
    [InlineData(3.75f)]
    [InlineData(4f)]
    public void AFlatInAStraightFlightLiesAtTheHeightOfTheSlopesBeforeIt(float spacing)
    {
        // S6: slope, slope, flat, slope
        var at = Pieces((23, 7, StairPiece.Slope, N), (23, 8, StairPiece.Slope, N), (23, 9, StairPiece.Flat, N), (23, 10, StairPiece.Slope, N));
        float rise = spacing / 3;
        Assert.Equal(rise, HeightAt(at, 23, 8, spacing, north: -0.5f), 4);
        Assert.Equal(2 * rise, HeightAt(at, 23, 9, spacing, north: -0.3f), 4);
        Assert.Equal(2 * rise, HeightAt(at, 23, 9, spacing, north: 0.4f), 4); // flat all across
        Assert.Equal(spacing, HeightAt(at, 23, 10, spacing, north: 0.5f), 4);
    }

    [Fact]
    public void ATurningFlatCarriesTheFlightOn()
    {
        // S4: slope north, flat turning east, slope east
        var at = Pieces((15, 7, StairPiece.Slope, N), (15, 8, StairPiece.Flat, E), (16, 8, StairPiece.Slope, E));
        Assert.Equal((0, 2), StairFlight.Measure(15, 7, at));
        Assert.Equal((1, 2), StairFlight.Measure(15, 8, at));
        Assert.Equal((1, 2), StairFlight.Measure(16, 8, at));
        Assert.Equal(1.5f, HeightAt(at, 15, 8, 3f), 4);
        Assert.Equal(3f, HeightAt(at, 16, 8, 3f, east: 0.5f), 4);
    }

    [Fact]
    public void ATwoFlatTurnIsASwitchback()
    {
        // S3: north, flat east, flat south, south: it ends beside where it began
        var at = Pieces((11, 7, StairPiece.Slope, N), (11, 8, StairPiece.Flat, E), (12, 8, StairPiece.Flat, S), (12, 7, StairPiece.Slope, S));
        Assert.Equal((1, 2), StairFlight.Measure(12, 8, at));
        Assert.Equal((1, 2), StairFlight.Measure(12, 7, at));
        Assert.Equal(3.75f, HeightAt(at, 12, 7, 3.75f, north: -0.5f), 4); // south is up for a south slope
        // S10: two slopes, two flats, two slopes
        var s10 = Pieces((36, 7, StairPiece.Slope, N), (36, 8, StairPiece.Slope, N), (36, 9, StairPiece.Flat, E), (37, 9, StairPiece.Flat, S),
            (37, 8, StairPiece.Slope, S), (37, 7, StairPiece.Slope, S));
        Assert.Equal((3, 4), StairFlight.Measure(37, 7, s10));
        Assert.Equal(2f, HeightAt(s10, 37, 9, 4f), 4);
    }

    [Fact]
    public void ALoneLandingLiesOnTheFloorAndALoopStopsAtSixteen()
    {
        Assert.Equal(0f, HeightAt(Pieces((3, 3, StairPiece.Flat, N)), 3, 3, 3f));
        // four flats turning in a ring: each leads to the next for ever
        var ring = Pieces((1, 1, StairPiece.Flat, N), (1, 2, StairPiece.Flat, E), (2, 2, StairPiece.Flat, S), (2, 1, StairPiece.Flat, W));
        Assert.Equal((0, 0), StairFlight.Measure(1, 1, ring));
        // a ring of slopes and flats: each walk stops at the start or after 16 pieces
        var slopes = Pieces((1, 1, StairPiece.Slope, N), (1, 2, StairPiece.Flat, E), (2, 2, StairPiece.Flat, S), (2, 1, StairPiece.Flat, W));
        (int before, int total) = StairFlight.Measure(1, 1, slopes);
        Assert.True(before <= StairFlight.MaxPieces && total <= 2 * StairFlight.MaxPieces + 1);
    }

    [Fact]
    public void WithOffAOneTileStairRisesAWholeLevel()
    {
        var at = Pieces((5, 5, StairPiece.Slope, N));
        Assert.Equal(2f, HeightAt(at, 5, 5, 2f, north: 0.5f), 4);
        Assert.Equal(StairRamp.Progress(N, 5, 5.2f, 5, 5) * 2f, HeightAt(at, 5, 5, 2f, north: 0.2f), 4); // the base's flight, DV370
    }
}
