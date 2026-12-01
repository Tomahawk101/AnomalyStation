using Anomaly.Client.Shared;
using Anomaly.Core.Tg;
using Anomaly.Server;

namespace Anomaly.Server.Tests.StoreyPrototype;

/// <summary>DV820: the storey option sets a room height and a larger level spacing in place of the wall height; off leaves the one wall height.</summary>
public class StoreyOptionTests
{
    private static ServerConfig Parse(string[] args, string file, out string error)
        => ServerConfig.Parse(args, path => path == "config/server.txt" ? file : null, out error);

    [Theory]
    [InlineData("A", 2.25f, 3f)]
    [InlineData("C", 2.25f, 3.75f)]
    [InlineData("B", 2.5f, 4f)]
    [InlineData("c", 2.25f, 3.75f)]
    public void EachStoreySetsItsRoomAndLevelSpacingAndOverridesTheWallHeight(string storey, float room, float spacing)
    {
        ServerConfig c = Parse(new[] { "--ticks", "1", "--storey", storey, "--wall-height", "3" }, null, out string error);
        Assert.Null(error);
        Assert.Equal((storey.ToUpperInvariant(), room, (float?)spacing), (c.Storey, c.WallHeight, c.LevelSpacing));
        c = Parse(new[] { "--ticks", "1" }, $"STOREY {storey}\nWALL_HEIGHT 3\n", out _);
        Assert.Equal((room, (float?)spacing), (c.WallHeight, c.LevelSpacing));
    }

    [Fact]
    public void OffKeepsTheWallHeightAndNoSpacing()
    {
        foreach (string[] args in new[] { new[] { "--ticks", "1" }, new[] { "--ticks", "1", "--storey", "off", "--wall-height", "3" } })
        {
            ServerConfig c = Parse(args, null, out string error);
            Assert.Null(error);
            Assert.Equal("off", c.Storey);
            Assert.Null(c.LevelSpacing);
        }
        Assert.Equal(3f, Parse(new[] { "--ticks", "1", "--storey", "off", "--wall-height", "3" }, null, out _).WallHeight);
    }

    [Fact]
    public void AnUnknownStoreyIsAStartupError()
    {
        Assert.Null(Parse(new[] { "--ticks", "1", "--storey", "D" }, null, out string error));
        Assert.Contains("--storey expects off, A, C or B, got 'D'", error);
    }

    [Fact]
    public void ARecordedRoundReplaysAtTheSameHeights()
    {
        ServerConfig c = Parse(new[] { "--ticks", "1", "--storey", "C" }, null, out _);
        string text = CommandLog.For(c).ToText();
        Assert.Contains("wallheight 2.25\n", text);
        Assert.Contains("levelspacing 3.75\n", text);
        ServerConfig replay = CommandLog.Parse(text, out string error).ReplayConfig();
        Assert.Null(error);
        Assert.Equal(("C", 2.25f, (float?)3.75f), (replay.Storey, replay.WallHeight, replay.LevelSpacing));
        // a log from before the option replays with no deck
        Assert.Null(CommandLog.Parse(CommandLog.For(new ServerConfig()).ToText(), out _).ReplayConfig().LevelSpacing);
    }

    [Fact]
    public void TheWorldHoldsBothHeightsAndRefusesASpacingUnderTheRoom()
    {
        var heights = new LevelHeight();
        heights.Set(2.25f, 3f);
        Assert.Equal((2.25f, 3f), (heights.Metres, heights.SpacingMetres));
        heights.Set(2.5f);
        Assert.Equal((2.5f, 2.5f), (heights.Metres, heights.SpacingMetres)); // no deck: the spacing is the room
        Assert.Throws<ArgumentOutOfRangeException>(() => heights.Set(2.5f, 2.25f));
        Assert.Throws<ArgumentOutOfRangeException>(() => heights.Set(2.5f, 4.5f));
        Assert.Equal(LevelHeight.DefaultMetres * LevelHeight.PixelsPerMetre, LevelHeight.SpacingPixels(null));
    }

    [Fact]
    public void TheClientsLevelHeightIsTheSpacingAndTheWallTheRoom()
    {
        // read only: WorldScale is process-wide (WorldScaleTests)
        Assert.Equal(WorldScale.LevelSpacing, TileSpace.LevelHeight);
        Assert.Equal(TileSpace.LevelHeight, TileSpace.WorldY(2) - TileSpace.WorldY(1));
        Assert.False(WorldScale.HasDeck);
    }
}
