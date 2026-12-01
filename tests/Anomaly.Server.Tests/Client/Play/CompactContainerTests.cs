using System.Collections.Generic;
using System.Linq;
using Anomaly.Client.Shared;
using Anomaly.Protocol;

namespace Anomaly.Server.Tests.Client.Play;

/// <summary>DV809: the compact container view (<see cref="CompactContainer"/>, <see cref="StorageColumn.Compact"/>) and its option.</summary>
public class CompactContainerTests
{
    private static bool Overlaps(HudRect a, HudRect b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static bool Inside(HudRect inner, HudRect outer) =>
        inner.Left >= outer.Left - 0.01f && inner.Right <= outer.Right + 0.01f && inner.Top >= outer.Top - 0.01f && inner.Bottom <= outer.Bottom + 0.01f;

    public static IEnumerable<object[]> Screens()
    {
        foreach ((int w, int h) in new[] { (1024, 600), (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160) })
            foreach (float scale in new[] { 0.75f, 1f, 1.25f, 2f, 3f })
                foreach (float bar in new[] { 0.5f, 1f, 1.25f, 2f })
                    yield return new object[] { w, h, scale, bar };
    }

    // at every size, with the crosshair at 100 %, the default 200 % and the largest 400 % and with no chips or the whole stack: where the screen has
    // room (a header and one row), the view stands over the hands' row and under that crosshair, clear of the row (each arrangement, with and without
    // the worn storage slots), the hint strip's largest place, the vitals, the chips shown and the worn tab's open block, as tall as it needs up to
    // its bounds and scrolling past that; where it has none, nothing is laid out and an opened container goes to the inventory
    [Theory]
    [MemberData(nameof(Screens))]
    public void TheCompactViewStandsOverTheHandsClearOfEverythingElseOrGivesWayToTheInventory(int width, int height, float scale, float bar)
    {
        var metrics = new HudMetrics(width, height, scale) { BarScale = bar };
        LiveHudLayout column = LiveHud.Layout(metrics, human: true);
        (HudRect wornTab, HudRect wornBlock, _, _, _) = WornBlock.Places(metrics, open: true);
        foreach (float crosshairScale in new[] { 1f, 2f, 4f })
            foreach (int chipCount in new[] { 0, LiveHud.MaxChips })
                foreach (HandsArrangement arrangement in Enum.GetValues<HandsArrangement>())
                    foreach (bool ends in new[] { false, true })
                    {
                        float sight = KeyChips.SightReach(false, 0f, 70f, height, crosshairScale);
                        var crosshair = new HudRect(width / 2f - sight, height / 2f - sight, 2 * sight, 2 * sight);
                        List<HudRect> chips = LiveHud.AlertStack(metrics, chipCount, column);
                        HandsLayout hands = LiveHud.Hands(metrics, true, false, column, tab: true, arrangement: arrangement, storageEnds: ends);
                        HudRect bounds = CompactContainer.Bounds(metrics, hands, sight, chips);
                        float cellSide = LiveHud.BarCell(hands, 1).Width;
                        bool room = StorageColumn.CompactRoom(bounds, cellSide, hands.Unit);
                        var others = new List<HudRect> { hands.Left, hands.Right, hands.Hotbar, LiveHud.HintSpan(metrics, hands), crosshair, column.Doll, column.Health, column.Mood, wornTab, wornBlock };
                        others.AddRange(chips);
                        foreach (int cells in new[] { 1, 7, 21, UiTokens.StorageMaxCells })
                        {
                            string at = $"{width}x{height} at {scale}, bar {bar}, crosshair {crosshairScale}, {chipCount} chips, {arrangement}{(ends ? " with the slots" : "")}, {cells} cells";
                            var panel = new StoragePanel(500, StoragePlace.Back, "backpack", "0 / 21", false, new StorageItem[cells], new int[cells]);
                            StorageColumnLayout layout = StorageColumn.Compact(bounds, cellSide, hands.Unit, panel, 0f);
                            if (!room)
                            {
                                Assert.True(layout.Panels.Length == 0, $"{at}: no room in {bounds}, yet laid out");
                                Assert.False(CompactContainer.Opens(ContainerView.Compact, 500, inventoryShown: false, humanHud: true, room, hasPanel: true), at);
                                continue;
                            }
                            Assert.True(layout.Panels.Length == 1 && layout.Pinned == -1 && layout.Panels[0].Cells.Length == cells, $"{at}: bounds {bounds}");
                            HudRect backing = layout.Panels[0].Backing;
                            Assert.True(Inside(layout.Column, bounds) && layout.Column.Bottom == bounds.Bottom, $"{at}: {layout.Column} in {bounds}");
                            // the header and the first row are always in view
                            Assert.True(Inside(layout.Panels[0].Header, layout.Column) && Inside(layout.Panels[0].Cells[0], layout.Column), $"{at}: the first row cut");
                            foreach (HudRect other in others)
                                Assert.False(Overlaps(layout.Column, other), $"{at}: the view {layout.Column} over {other}");
                            bool fits = layout.MaxScroll == 0f;
                            Assert.Equal(fits, layout.Thumb.Width == 0f);
                            foreach (HudRect cell in layout.Panels[0].Cells)
                                Assert.True(!fits || Inside(cell, backing) && Inside(backing, layout.Column), $"{at}: cell {cell} in {backing}");
                        }
                    }
    }

    // the view is measured from what is drawn now: at the default size it has room, and the chips and a larger crosshair take room from it; at the
    // tightest sizes with the largest crosshair there is none, so the container opens in the inventory as without the option
    [Fact]
    public void TheViewFollowsTheCrosshairAndTheChipsAndGivesWayWhereThereIsNoRoom()
    {
        static (HudRect Bounds, bool Room) At(int width, int height, float scale, float bar, float crosshairScale, int chipCount)
        {
            var metrics = new HudMetrics(width, height, scale) { BarScale = bar };
            LiveHudLayout column = LiveHud.Layout(metrics, human: true);
            HandsLayout hands = LiveHud.Hands(metrics, true, false, column, tab: true);
            HudRect bounds = CompactContainer.Bounds(metrics, hands, KeyChips.SightReach(false, 0f, 70f, height, crosshairScale), LiveHud.AlertStack(metrics, chipCount, column));
            return (bounds, StorageColumn.CompactRoom(bounds, LiveHud.BarCell(hands, 1).Width, hands.Unit));
        }
        float defaultScale = PlayOptions.DefaultUiScale / 100f, defaultCrosshair = new PlayOptions().CrosshairScalePercent / 100f;
        (HudRect plain, bool room) = At(1920, 1080, defaultScale, 1.25f, defaultCrosshair, 0);
        Assert.True(room);
        Assert.True(At(1920, 1080, defaultScale, 1.25f, 4f, 0).Bounds.Top > plain.Top, "a larger crosshair pushes the view's top down");
        Assert.True(At(1920, 1080, 2f, 1.25f, defaultCrosshair, LiveHud.MaxChips).Bounds.Right < At(1920, 1080, 2f, 1.25f, defaultCrosshair, 0).Bounds.Right,
            "the chips beside it take room from its right");
        foreach ((int w, int h, float scale, float bar) in new[] { (1024, 600, 3f, 2f), (1280, 720, 3f, 2f) })
        {
            Assert.False(At(w, h, scale, bar, 4f, 0).Room, $"{w}x{h} at {scale}, bar {bar}");
            Assert.False(CompactContainer.Opens(ContainerView.Compact, 500, inventoryShown: false, humanHud: true, room: false, hasPanel: true));
        }
    }

    // the view's panel is the column's: the HUD pick names its cells under the one panel's ids and a drag onto one moves the item into that storage,
    // the other container's (from a click in the world) as a carried one's
    [Fact]
    public void ACompactlyOpenedContainerTakesADragFromAHandIntoTheAimedCell()
    {
        CarriedStorage box = StorageColumnTests.Storage(900, StoragePlace.Other, "box", 7, 2, 14, new[] { StorageColumnTests.Item(901), StorageColumnTests.Item(902) });
        List<StoragePanel> panels = StorageColumn.Panels(new[] { box }, new long[HotbarMessage.BeltCells]);
        var metrics = new HudMetrics(1920, 1080, 1.25f);
        HandsLayout hands = LiveHud.Hands(metrics, true, false, LiveHud.Layout(metrics, human: true), tab: true);
        StorageColumnLayout layout = StorageColumn.Compact(CompactContainer.Bounds(metrics, hands, KeyChips.SightReach(false, 0f, 70f, 1080, 2f), new List<HudRect>()), LiveHud.BarCell(hands, 1).Width, hands.Unit, panels[0], 0f);
        var drawn = new List<HudDrawn>();
        StorageColumn.Drawn(layout, drawn);
        HudRect aimed = layout.Panels[0].Cells[4];
        // the topmost drawn thing under the middle of the fifth cell is that cell
        HudDrawn hit = drawn.Last(d => d.Rect.Left <= aimed.Left + aimed.Width / 2f && aimed.Left + aimed.Width / 2f < d.Rect.Right
            && d.Rect.Top <= aimed.Top + aimed.Height / 2f && aimed.Top + aimed.Height / 2f < d.Rect.Bottom);
        Assert.Equal(StorageColumn.CellId(0, 4), hit.EntryId);
        InvPlace over = InventoryRules.Resolve(new ClickTarget(TargetKind.Screen, hit.EntryId, 0, 0, 0, 16, 16), new Dictionary<long, ScreenEntry>(), panels, 0, new long[HotbarMessage.BeltCells]);
        Assert.Equal(new InvPlace(InvKind.Cell, 0, 4, 900, 0), over);
        Assert.Equal(InvSend.Move(11, InventoryTarget.Storage, 900, 0), InventoryRules.Drop(new InvPlace(InvKind.Hand, 11, 1), over, 1));
    }

    // the view stays open whatever the cursor does and through the inventory (hidden while it is open, shown again after); it closes when tg's
    // listing drops its storage or off the human HUD
    [Fact]
    public void TheCompactViewStaysOpenThroughTheInventoryAndClosesWhenItsStorageGoes()
    {
        CarriedStorage box = StorageColumnTests.Storage(900, StoragePlace.Other, "box", 7, 2, 14, new[] { StorageColumnTests.Item(901) });
        List<StoragePanel> listed = StorageColumn.Panels(new[] { box }, new long[HotbarMessage.BeltCells]);
        List<StoragePanel> gone = StorageColumn.Panels(Array.Empty<CarriedStorage>(), new long[HotbarMessage.BeltCells]);
        long kept = CompactContainer.Kept(900, listed, humanHud: true);
        Assert.Equal(900, kept);
        Assert.True(CompactContainer.Shown(kept, inventoryOpen: false));
        // the inventory opens over it: kept, not drawn; the inventory closes: drawn again
        kept = CompactContainer.Kept(kept, listed, humanHud: true);
        Assert.Equal(900, kept);
        Assert.False(CompactContainer.Shown(kept, inventoryOpen: true));
        Assert.True(CompactContainer.Shown(CompactContainer.Kept(kept, listed, humanHud: true), inventoryOpen: false));
        // tg closes the other container (out of reach): no longer listed, closed; another HUD: closed
        Assert.Equal(0, CompactContainer.Kept(kept, gone, humanHud: true));
        Assert.Equal(0, CompactContainer.Kept(kept, listed, humanHud: false));
        Assert.False(CompactContainer.Shown(0, inventoryOpen: false));
    }

    // a worn belt of seven slots or fewer has no panel (the bar is its cells): opened by tg with Compact on, it goes to the inventory as without the
    // option, never to a view that would show nothing; a longer belt, the backpack and a box have one and open in the view
    [Fact]
    public void AStorageWithoutAPanelOpensTheInventoryInstead()
    {
        (List<CarriedStorage> storages, HotbarModel bar) = StorageColumnTests.Carried(beltSlots: 7);
        Assert.False(CompactContainer.HasPanel(storages, bar, 200));
        Assert.False(CompactContainer.Opens(ContainerView.Compact, 200, inventoryShown: false, humanHud: true, room: true, CompactContainer.HasPanel(storages, bar, 200)));
        foreach (long opened in new long[] { 100, 300 })
            Assert.True(CompactContainer.Opens(ContainerView.Compact, opened, inventoryShown: false, humanHud: true, room: true, CompactContainer.HasPanel(storages, bar, opened)));
        Assert.False(CompactContainer.HasPanel(storages, bar, 400)); // its contents hidden by tg
        (storages, bar) = StorageColumnTests.Carried(beltSlots: 10);
        Assert.True(CompactContainer.HasPanel(storages, bar, 200));
    }

    // tg's storage window showing a listed storage names that storage, so the compact view opens on it (InventoryRules.ListedWindow's own rule)
    [Fact]
    public void TheListedStorageIsTheOneTgsWindowShows()
    {
        (List<CarriedStorage> storages, _) = StorageColumnTests.Carried();
        Assert.Equal(100, InventoryRules.ListedStorage(new long[] { 103 }, storages, 0));
        // a window holding nothing: the storage last acted on, when it is listed and empty
        var empty = new List<CarriedStorage> { StorageColumnTests.Storage(300, StoragePlace.LeftPocket, "box", 7, 0, 14) };
        Assert.Equal(300, InventoryRules.ListedStorage(Array.Empty<long>(), empty, 300));
        Assert.Equal(0, InventoryRules.ListedStorage(new long[] { 999 }, storages, 100));
    }

    // upstream's default writes no line; compact is saved and read back; a wrong value is reported and leaves the default
    [Fact]
    public void TheContainersOptionDefaultsToTheInventoryAndRoundTrips()
    {
        Assert.Equal(ContainerView.Inventory, new PlayOptions().Hud.Containers);
        Assert.DoesNotContain("hud.containers", new PlayOptions().ToText());
        var errors = new List<string>();
        PlayOptions read = PlayOptions.Parse("hud.containers=compact\n", errors);
        Assert.Empty(errors);
        Assert.Equal(ContainerView.Compact, read.Hud.Containers);
        Assert.Contains("hud.containers=compact\n", read.ToText());
        Assert.Equal(ContainerView.Compact, PlayOptions.Parse(read.ToText(), errors).Hud.Containers);
        PlayOptions wrong = PlayOptions.Parse("hud.containers=window\n", errors);
        Assert.Single(errors);
        Assert.Equal(ContainerView.Inventory, wrong.Hud.Containers);
        Assert.Equal(ContainerView.Inventory, PlayOptions.Parse("hud.containers=compact\nhud.containers=inventory\n", errors).Hud.Containers);
    }
}
