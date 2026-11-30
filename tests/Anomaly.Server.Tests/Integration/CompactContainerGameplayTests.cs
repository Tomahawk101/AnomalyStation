using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>DV809 against a real server and a headless client: the compact container view, used as a player uses it.</summary>
public class CompactContainerGameplayTests
{
    private const int Second = 20;

    private static T In<T>(RealHeadlessWorld w, Func<T> f)
    {
        using (w.World.Enter())
            return f();
    }

    // Alice wears a backpack and holds a wrench. A click on her worn backpack's slot opens it in tg; the client reads tg's storage window as
    // GameScene does (ContainerLayout, InventoryRules.ListedStorage) and, with the option on Compact, shows the backpack's panel alone over the hands
    // (CompactContainer, StorageColumn.Compact) after closing tg's window unseen. The wrench dragged from the hand onto a cell of that panel goes into
    // the backpack, and dragged from that cell back onto the hand box comes out again. With the option on the inventory, the same opening opens the
    // inventory as upstream does and the compact view takes nothing.
    [Fact]
    public void A_worn_backpack_opens_in_the_compact_panel_and_takes_an_item_in_and_out()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 8090, TimeoutSteps = 9000 });
        RealHeadlessWorld.Player alice = w.Join("Alice");
        var body = (mob_living_carbon_human)w.MobOf(alice);
        obj_item backpack = null, wrench = null;
        In(w, () =>
        {
            foreach (obj_item item in new[] { body.back, body.get_item_for_held_index(1) as obj_item, body.get_item_for_held_index(2) as obj_item })
                if (item != null)
                    qdel(item);
            if (body.w_uniform == null)
                Assert.True(Dm.truthy(Waiting.NoSleep(body.equip_to_slot_if_possible(Dm.@new<obj_item_clothing_under_color_grey>(body), ITEM_SLOT_ICLOTHING))));
            backpack = Dm.@new<obj_item_storage_backpack>(get_turf(body));
            Assert.True(Dm.truthy(Waiting.NoSleep(body.equip_to_slot_if_possible(backpack, ITEM_SLOT_BACK))));
            Dm.@new<obj_item_screwdriver>(backpack); // something listed in tg's window
            return 0;
        });
        w.Run(Second);
        int runtimes = w.World.RuntimeErrorCount;
        PlaySession session = alice.Session;
        int active = In(w, () => (int)Dm.num(body.active_hand_index));

        // a click on the worn backpack's slot with the empty active hand: tg opens it, and its window lists the backpack the client carries
        ScreenEntry slot = session.Replica.Screen.Values.Single(e => e.SlotId == ITEM_SLOT_BACK);
        Assert.True(session.Click(new ClickTarget(TargetKind.Screen, slot.Id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(10);
        Assert.True(In(w, () => Dm.truthy(Dm.@in(body, backpack.atom_storage.is_using))), "tg opened the backpack");
        var window = new ContainerLayout(HudGroup.Storage);
        window.Rebuild(session.Replica.ScreenGroup(HudGroup.Storage), session.Replica);
        Assert.True(window.IsOpen, "tg's storage window is on the screen");
        long listed = InventoryRules.ListedStorage(window.Cells.Where(c => c.Role == ContainerCellRole.Item).Select(c => c.EntryId), session.Storages.Storages, 0);
        Assert.Equal(backpack.dm_id, listed);

        // the view's place as HudLayer measures it at 1920x1080, the default scales and crosshair, no alert chips: room for it
        var metrics = new HudMetrics(1920, 1080, PlayOptions.DefaultUiScale / 100f) { BarScale = 1.25f };
        HandsLayout hands = LiveHud.Hands(metrics, active == 1, active == 2, LiveHud.Layout(metrics, human: true), tab: true);
        HudRect bounds = CompactContainer.Bounds(metrics, hands, KeyChips.SightReach(false, 0f, 70f, 1080, new PlayOptions().CrosshairScalePercent / 100f), new List<HudRect>());
        bool room = StorageColumn.CompactRoom(bounds, LiveHud.BarCell(hands, 1).Width, hands.Unit);
        Assert.True(room);

        // the option on the inventory: upstream's way, the inventory opens on it; on Compact: the compact view takes it
        Assert.False(CompactContainer.Opens(new PlayOptions().Hud.Containers, listed, inventoryShown: false, humanHud: true, room, CompactContainer.HasPanel(session.Storages.Storages, session.Hotbar, listed)));
        Assert.Equal((true, true), TabInventory.InventoryEvent(false, false, true));
        PlayOptions options = PlayOptions.Parse("hud.containers=compact\n", new List<string>());
        Assert.True(CompactContainer.Opens(options.Hud.Containers, listed, inventoryShown: false, humanHud: true, room, CompactContainer.HasPanel(session.Storages.Storages, session.Hotbar, listed)));
        Assert.False(CompactContainer.Opens(options.Hud.Containers, listed, inventoryShown: true, humanHud: true, room, CompactContainer.HasPanel(session.Storages.Storages, session.Hotbar, listed)));

        // GameScene closes tg's window unseen (the backpack stays carried and listed); the view keeps it while it is listed
        long close = window.Cells.First(c => c.Role == ContainerCellRole.Close).EntryId;
        Assert.True(session.Click(new ClickTarget(TargetKind.Screen, close, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        In(w, () =>
        {
            Assert.True(Dm.truthy(Waiting.NoSleep(body.put_in_active_hand(wrench = Dm.@new<obj_item_wrench>(get_turf(body))))));
            return 0;
        });
        w.Run(10);
        Assert.False(In(w, () => Dm.truthy(Dm.@in(body, backpack.atom_storage.is_using))), "tg's window closed");
        long[] beltItems = StorageColumn.BeltOnBar(session.Hotbar);
        List<StoragePanel> all = StorageColumn.Panels(session.Storages.Storages, beltItems);
        long kept = CompactContainer.Kept(listed, all, humanHud: true);
        Assert.Equal(backpack.dm_id, kept);
        Assert.True(CompactContainer.Shown(kept, inventoryOpen: false));

        // the view as HudLayer lays it out at 1920x1080 and the default scales: the backpack's panel alone, its cells picked under its ids
        var panels = new List<StoragePanel> { all.Single(p => p.Storage == kept) };
        StorageColumnLayout layout = StorageColumn.Compact(bounds, LiveHud.BarCell(hands, 1).Width, hands.Unit, panels[0], 0f);
        Assert.Single(layout.Panels);
        var drawn = new List<HudDrawn>();
        StorageColumn.Drawn(layout, drawn);
        long CellUnder(HudRect cell) => drawn.Last(d => d.Rect.Left <= cell.Left + cell.Width / 2f && cell.Left + cell.Width / 2f < d.Rect.Right
            && d.Rect.Top <= cell.Top + cell.Height / 2f && cell.Top + cell.Height / 2f < d.Rect.Bottom).EntryId;
        InvPlace PlaceOf(long id) => InventoryRules.Resolve(new ClickTarget(TargetKind.Screen, id, 0, 0, 0, 16, 16), session.Replica.Screen, panels, 0, beltItems);

        // the wrench dragged from the active hand onto the panel's second cell: into the backpack
        long handBox = session.Replica.Screen.Values.Single(e => e.HandIndex == active).Id;
        InvPlace fromHand = PlaceOf(handBox), cellPlace = PlaceOf(CellUnder(layout.Panels[0].Cells[1]));
        Assert.Equal(InvKind.Cell, cellPlace.Kind);
        Assert.Equal(backpack.dm_id, cellPlace.Storage);
        InvSend into = InventoryRules.Drop(fromHand, cellPlace, active);
        Assert.Equal((InvSendKind.Move, wrench.dm_id, InventoryTarget.Storage, backpack.dm_id), (into.Kind, into.Item, into.To, into.Storage));
        Assert.True(session.InventoryMove(into.Item, into.To, into.Storage, into.Index));
        w.Run(10);
        Assert.True(In(w, () => wrench.loc == backpack && body.get_item_for_held_index(active) == null), "the wrench went into the backpack");

        // the panel shows it; dragged from its cell onto the hand box: back in the hand
        all = StorageColumn.Panels(session.Storages.Storages, beltItems);
        panels = new List<StoragePanel> { all.Single(p => p.Storage == CompactContainer.Kept(kept, all, humanHud: true)) };
        layout = StorageColumn.Compact(bounds, LiveHud.BarCell(hands, 1).Width, hands.Unit, panels[0], 0f);
        drawn.Clear();
        StorageColumn.Drawn(layout, drawn);
        int at = Array.FindIndex(panels[0].Cells, c => c.Entity == wrench.dm_id);
        Assert.True(at >= 0, "the compact panel shows the wrench");
        InvPlace fromCell = PlaceOf(CellUnder(layout.Panels[0].Cells[at]));
        Assert.Equal((InvKind.Cell, wrench.dm_id, at, backpack.dm_id), (fromCell.Kind, fromCell.Item, fromCell.Index, fromCell.Storage));
        InvSend outOf = InventoryRules.Drop(fromCell, PlaceOf(handBox), active);
        Assert.Equal(InvSend.Move(wrench.dm_id, InventoryTarget.Hand, 0, active), outOf);
        Assert.True(session.InventoryMove(outOf.Item, outOf.To, outOf.Storage, outOf.Index));
        w.Run(10);
        Assert.True(In(w, () => body.get_item_for_held_index(active) == wrench), "the wrench came back to the hand");

        // the backpack taken off: tg's listing drops it, and the view closes
        In(w, () =>
        {
            Assert.True(Dm.truthy(Waiting.NoSleep(body.dropItemToGround(backpack))));
            return 0;
        });
        w.Run(10);
        Assert.Equal(0, CompactContainer.Kept(kept, StorageColumn.Panels(session.Storages.Storages, beltItems), humanHud: true));
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }
}
