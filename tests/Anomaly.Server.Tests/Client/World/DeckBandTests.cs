using Anomaly.Client.Shared;
using Anomaly.Client.Shared.World;
using Anomaly.Protocol;

namespace Anomaly.Server.Tests.Client.World;

/// <summary>DV821: under a storey option the deck is drawn as a band on every edge between a covered cell and an uncovered one, facing the uncovered side.</summary>
public sealed class DeckBandTests
{
    private const string Floor = "/turf/open/floor/iron", Wall = "/turf/closed/wall", Open = "/turf/open/openspace", Space = "/turf/open/space/basic",
        Glass = "/turf/open/floor/glass", Plating = "/turf/open/floor/plating";
    private const string WindowType = "/obj/structure/window/reinforced/fulltile";

    // A map of stacked levels, each given as rows from north to south (F floor, W wall, O open space, S space, G glass floor, P plating), all linked;
    // storey A's heights unless told otherwise.
    private static MapGrid Map(int wall, int spacing, params string[][] levels)
    {
        int height = levels[0].Length, width = levels[0][0].Length;
        var grid = new MapGrid { Width = width, Height = height, Levels = levels.Length, WallHeightMillimetres = wall, LevelSpacingMillimetres = spacing };
        grid.TurfTypes.AddRange(new[] { Floor, Wall, Open, Space, Glass, Plating });
        foreach (string[] rows in levels)
            for (int y = 1; y <= height; y++)
                foreach (char c in rows[height - y])
                    grid.Runs.Add(new TurfRun(1, "FWOSGP".IndexOf(c)));
        for (int z = 2; z <= levels.Length; z++)
            grid.LinkedBelowLevels.Add(z);
        return grid;
    }

    private static MapGrid StoreyA(params string[][] levels) => Map(2250, 3000, levels);

    private static PlanEntity WindowAt(long id, int x, int y, int z) => new(id, WindowType, x, y, z, 2, TableRef.None, 0, 0, default, null);

    private static HashSet<(int X, int Y, int Z, byte Face, DeckLook Look)> Bands(MapGrid map, params PlanEntity[] entities)
        => ChunkPlanner.Plan(map, null, entities).Chunks.SelectMany(c => c.Decks).Select(b => (b.X, b.Y, b.Z, b.Face, b.Look)).ToHashSet();

    private const byte N = ByondDirConst.North, S = ByondDirConst.South, E = ByondDirConst.East, W = ByondDirConst.West;

    [Fact]
    public void ACoveredCellBesideAnUncoveredOneGetsABandOnThatEdgeOnly()
    {
        // a 3 x 3 hall under a floor with one well in its middle
        var bands = Bands(StoreyA(new[] { "FFF", "FFF", "FFF" }, new[] { "FFF", "FOF", "FFF" }));
        Assert.Contains((2, 3, 1, S, DeckLook.Plating), bands);
        Assert.Contains((2, 1, 1, N, DeckLook.Plating), bands);
        Assert.Contains((1, 2, 1, E, DeckLook.Plating), bands);
        Assert.Contains((3, 2, 1, W, DeckLook.Plating), bands);
        Assert.DoesNotContain(bands, b => b.X == 2 && b.Y == 2); // the well's own cell is uncovered
        Assert.DoesNotContain((1, 1, 1, E, DeckLook.Plating), bands); // between two covered cells
        Assert.DoesNotContain((1, 1, 1, N, DeckLook.Plating), bands);
        Assert.Equal(4 + 12, bands.Count(b => b.Z == 1)); // the well's four, and the hall's outer edges (off the map is uncovered)
        Assert.DoesNotContain(bands, b => b.Z == 2); // the top level has none
    }

    [Fact]
    public void AWallBesideAWellGetsABandInTheWallLook()
    {
        var bands = Bands(StoreyA(new[] { "WFF" }, new[] { "WOF" }));
        Assert.Contains((1, 1, 1, E, DeckLook.Wall), bands);
        Assert.Contains((3, 1, 1, W, DeckLook.Plating), bands);
    }

    [Fact]
    public void TheHullsOuterFaceGetsABandTowardSpace()
    {
        var bands = Bands(StoreyA(new[] { "FWS" }, new[] { "FWS" }));
        Assert.Contains((2, 1, 1, E, DeckLook.Wall), bands);
        Assert.DoesNotContain(bands, b => b.X == 3); // space above space is uncovered
        Assert.DoesNotContain((1, 1, 1, E, DeckLook.Plating), bands);
    }

    [Fact]
    public void AGlassFloorsNeighboursGetABandFacingIt()
    {
        var bands = Bands(StoreyA(new[] { "FFF" }, new[] { "FGF" }));
        Assert.Contains((1, 1, 1, E, DeckLook.Plating), bands);
        Assert.Contains((3, 1, 1, W, DeckLook.Plating), bands);
        Assert.DoesNotContain(bands, b => b.X == 2);
    }

    [Fact]
    public void AWindowOnAFloorWithNoWindowAboveItGetsPlatingAndOneJoinedAcrossAFloorTheFloorsLayers()
    {
        // two windows on the hull's line, one with a window straight above it standing on plating
        MapGrid map = StoreyA(new[] { "PPS" }, new[] { "PPS" });
        var bands = Bands(map, WindowAt(1, 1, 1, 1), WindowAt(2, 2, 1, 1), WindowAt(3, 2, 1, 2));
        Assert.Contains((1, 1, 1, W, DeckLook.Plating), bands);
        Assert.Contains((2, 1, 1, E, DeckLook.Glass), bands);
    }

    [Fact]
    public void WithNoStoreyThereIsNoBandAndThePlanIsTheBases()
    {
        string[] level1 = { "FFF", "FWF", "FFF" }, level2 = { "FFF", "FOF", "FFF" };
        Assert.Empty(Bands(Map(2000, 2000, level1, level2)));
        WorldPlan off = ChunkPlanner.Plan(Map(2000, 2000, level1, level2), null, Array.Empty<PlanEntity>());
        WorldPlan storey = ChunkPlanner.Plan(StoreyA(level1, level2), null, Array.Empty<PlanEntity>());
        Assert.Equal(off.Chunks.SelectMany(c => c.Tiles), storey.Chunks.SelectMany(c => c.Tiles)); // the deck adds bands only
    }

    [Theory]
    [InlineData(2250, 3000, false)]
    [InlineData(2250, 3750, true)]
    [InlineData(2500, 4000, true)]
    public void CAndBDrawTheirDeckAsTwoBands(int wall, int spacing, bool two)
    {
        Assert.True(DeckBands.HasDeck(wall / 1000f, spacing / 1000f));
        Assert.Equal(two, DeckBands.TwoBands(wall / 1000f, spacing / 1000f));
    }
}
