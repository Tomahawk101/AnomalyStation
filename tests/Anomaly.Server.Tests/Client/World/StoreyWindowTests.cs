using Anomaly.Client.Shared;
using Anomaly.Client.Shared.World;

namespace Anomaly.Server.Tests.Client.World;

/// <summary>
/// DV825, DV826: windows stacked across the deck's height read as one pane. A window joined to the one above it is drawn from its floor to the floor above;
/// under a storey option a window joins the one above it across a floor too, the floor's layers then drawn inside the glass.
/// </summary>
public sealed class StoreyWindowTests
{
    [Theory]
    [InlineData(2.25f, 3f)]
    [InlineData(2.25f, 3.75f)]
    [InlineData(2.5f, 4f)]
    public void OfTwoWindowsStackedOverOpenSpaceTheLowerIsTheLevelSpacingTallAndTheUpperTheRoomHeight(float room, float spacing)
    {
        bool lowerJoined = BlockFaces.JoinsAbove(TurfKind.Void, deck: true), upperJoined = false; // nothing above the upper
        Assert.Equal(spacing, BlockFaces.BlockHeight(lowerJoined, room, spacing));
        Assert.Equal(room, BlockFaces.BlockHeight(upperJoined, room, spacing));
    }

    [Fact]
    public void WithAStoreyOptionWindowsJoinAcrossAFloorAndWithOffTheyKeepTheirFrames()
    {
        Assert.True(BlockFaces.JoinsAbove(TurfKind.Open, deck: true));
        Assert.False(BlockFaces.JoinsAbove(TurfKind.Open, deck: false)); // the base: a floor between keeps both frames
        Assert.True(BlockFaces.JoinsAbove(TurfKind.Void, deck: false)); // the base: over open space they join
        Assert.False(BlockFaces.JoinsAbove(TurfKind.Closed, deck: true));
        Assert.Equal(DeckLook.Glass, DeckBands.LookOf(wall: false, windowJoinedAcrossFloor: true));
        Assert.True(DeckBands.GlassInset > 0f && DeckBands.GlassInset < TileSpace.TileSize / 2f); // inside the glass, in its own tile
    }

    [Fact]
    public void AJoinedLowerWindowHasNoFrameAlongTheSharedEdge()
    {
        // the middle of a row joined above: its side face's top edge is open, as over open space (BlockFaces.Stacked)
        Assert.Equal("window-157", BlockFaces.FaceState("window-12", ByondDirConst.South, stack: Smoothing.Above | BlockFaces.UpLeft | BlockFaces.UpRight));
    }

    [Fact]
    public void RemovingTheUpperReturnsTheLowerToTheRoomHeight()
    {
        Assert.Equal(2.25f, BlockFaces.BlockHeight(joinedAbove: false, 2.25f, 3f));
        Assert.Equal(2f, BlockFaces.BlockHeight(joinedAbove: true, 2f, 2f)); // off: the same height either way
    }
}
