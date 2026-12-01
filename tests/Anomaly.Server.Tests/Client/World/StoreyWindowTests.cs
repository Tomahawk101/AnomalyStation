using Anomaly.Client.Shared;
using Anomaly.Client.Shared.Icons;
using Anomaly.Client.Shared.World;
using Anomaly.Protocol;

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

    [Fact]
    public void AWindowStandingOnAFloorKeepsItsBaseAndOneOnOpenSpaceDoesNot()
    {
        Assert.True(BlockFaces.KeepsBase(joinedBelow: true, TurfKind.Open)); // joined across a floor: the plate still hides the plating
        Assert.False(BlockFaces.KeepsBase(joinedBelow: true, TurfKind.Void)); // over open space: nothing to hide, no foot to frame
        Assert.True(BlockFaces.KeepsBase(joinedBelow: false, TurfKind.Open));
    }

    // The appearances of two stacked windows: the lower one hit below 75 % of its integrity (tg's damage50 overlay, window.dm:436), the upper whole.
    private sealed class Tables : IAppearanceSource
    {
        private readonly Dictionary<TableRef, AppearanceEntry> _entries = new();
        private readonly Dictionary<TableRef, string> _text = new();

        public Tables()
        {
            TableRef icon = Text(10, "icons/obj/structures.dmi"), crack = Text(11, "damage50"), pane = Text(12, "rwindow-12");
            _entries[Lower] = new AppearanceEntry { Icon = icon, IconState = pane };
            _entries[Lower].Overlays.Add(TableRef.Public(3));
            _entries[TableRef.Public(3)] = new AppearanceEntry { Icon = icon, IconState = crack };
            _entries[Upper] = new AppearanceEntry { Icon = icon, IconState = pane };
        }

        public static readonly TableRef Lower = TableRef.Public(1), Upper = TableRef.Public(2);

        private TableRef Text(uint index, string text)
        {
            var reference = TableRef.Public(index);
            _text[reference] = text;
            return reference;
        }

        public bool TryGetAppearance(TableRef reference, out AppearanceEntry entry) => _entries.TryGetValue(reference, out entry);
        public string ResolveString(TableRef reference) => _text.GetValueOrDefault(reference);
        public string ResolveResource(TableRef reference) => _text.GetValueOrDefault(reference);
    }

    // a block's faces take its own appearance's cracks (MapRenderer.FacePicture: WindowCracks on the record's own look); joining the window above
    // changes only the junction of the face's picture, so the pane stays one while the damage shows on the window that took it
    [Fact]
    public void WithTheLowerWindowDamagedOnlyItsFacesTakeTheCrackedPictures()
    {
        var tables = new Tables();
        Assert.True(WindowCracks.TryFind(tables, Tables.Lower, out _, out string state));
        Assert.Equal("damage50", state);
        Assert.False(WindowCracks.TryFind(tables, Tables.Upper, out _, out _));
        // the shared edge: the lower face open at its top, the upper at its bottom, both from their own junction
        Assert.Equal("rwindow-157", BlockFaces.FaceState("rwindow-12", ByondDirConst.South, stack: Smoothing.Above | BlockFaces.UpLeft | BlockFaces.UpRight));
        Assert.NotEqual("rwindow-12", BlockFaces.FaceState("rwindow-12", ByondDirConst.South, stack: Smoothing.Below | BlockFaces.DownLeft | BlockFaces.DownRight));
    }
}
