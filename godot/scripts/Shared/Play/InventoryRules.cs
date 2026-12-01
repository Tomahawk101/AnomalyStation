using Anomaly.Protocol;

namespace Anomaly.Client.Shared;

// ui-overhaul.md section 12, slice 4B-2: what the Tab inventory sends for a drag, a click and the quick transfer. Engine-free: no Godot API here (it
// is compiled into tests/Anomaly.Server.Tests too). The client decides nothing about whether a move is allowed: it names the item and the target in
// one InventoryMove (protocol 100, DV696) and shows what the server answers.
// DEVIATION(DV694): drags between the inventory's places are moves, not tg's MouseDrop of its screen objects; the quick transfer takes Ctrl+click.

/// <summary>What a place under the pointer is (<see cref="InvPlace"/>).</summary>
public enum InvKind : byte
{
    /// <summary>Nothing of the inventory (a tg entry that is no hand or slot, an open container's window, a part of the HUD of ours that holds nothing).</summary>
    None = 0,

    /// <summary>A hand box (<see cref="InvPlace.Index"/>: tg's held index).</summary>
    Hand,

    /// <summary>A belt cell of the bar (<see cref="InvPlace.Index"/>: 1 to 7; <see cref="InvPlace.Storage"/>: the worn belt, 0 for none).</summary>
    Belt,

    /// <summary>A pocket or ID cell of the bar or a worn slot's cell of the character panel (<see cref="InvPlace.Index"/>: tg's slot id).</summary>
    Slot,

    /// <summary>A storage panel's cell (<see cref="InvPlace.Storage"/>, <see cref="InvPlace.Index"/>: the panel's cell from 0).</summary>
    Cell,

    /// <summary>A storage panel's header or backing (<see cref="InvPlace.Storage"/>).</summary>
    Panel,

    /// <summary>The own sprite of the character panel.</summary>
    Sprite,

    /// <summary>The floor in the view: a turf, or nothing at all.</summary>
    Floor,

    /// <summary>A thing in the view (an entity).</summary>
    Thing,

    /// <summary>A HUD entry of tg's that is none of the above (the health doll, an open container's window, an action button).</summary>
    Hud,

    /// <summary>Slice 4C-2: the Nearby strip: a cell (<see cref="InvPlace.Index"/>: from 0; <see cref="InvPlace.Item"/>: the item lying there, 0 for the empty cell) or its backing and title (index -1).</summary>
    Nearby,

    /// <summary>
    /// Slice 4D-1: a slot of the strip panel (<see cref="InvPlace.Index"/>: its index in <see cref="StripView.Keys"/>; <see cref="InvPlace.Item"/>:
    /// <see cref="StripView.FullMark"/> while something is in it, else 0) or the panel's backing and title (index -1).
    /// </summary>
    Strip,

    /// <summary>Slice 4D-1: the strip target's sprite.</summary>
    StripSprite,

    /// <summary>Slice 4D-1: the strip panel's X.</summary>
    StripClose,
}

/// <summary>
/// A place of the inventory and the item it shows (<see cref="Item"/>, 0 for none): a hand, a bar cell, a worn slot, a panel's cell or header, the own
/// sprite, or where a drag ended in the view. <see cref="Wish"/> is the cell a move onto it wishes for in its storage (a panel's or belt cell's item's
/// place in tg's contents from 1, 0 for none).
/// </summary>
public readonly record struct InvPlace(InvKind Kind, long Item = 0, int Index = 0, long Storage = 0, int Wish = 0)
{
    /// <summary>The same place (not the same item): a drag released here is released where it started.</summary>
    public bool SamePlace(in InvPlace other) => Kind == other.Kind && Index == other.Index && Storage == other.Storage;
}

/// <summary>What the Tab inventory sends (<see cref="InventoryRules"/>).</summary>
public enum InvSendKind : byte
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>One InventoryMove: <see cref="InvSend.Item"/> to <see cref="InvSend.To"/> (<see cref="InvSend.Storage"/>, <see cref="InvSend.Index"/>).</summary>
    Move,

    /// <summary>tg's drop of the drag (its MouseDrop), as cursor mode's drags were before the Tab inventory: a held item onto a thing in the view.</summary>
    TgDrop,

    /// <summary>A click on the own sprite where the drag ended (the item in the active hand used on oneself at that part).</summary>
    SelfUse,

    /// <summary>Nothing to send it to (a quick transfer into a backpack with none worn): the item's cell blinks red as for a refused move.</summary>
    Refused,

    /// <summary>tg's Shift+click on the item (its examine): a click with Shift on the item's entity as a screen target (the server takes it for an item its own carried storages show).</summary>
    Examine,

    /// <summary>Slice 4C-2: tg's click on an item lying nearby (<see cref="InvSend.Item"/>, with <see cref="InvSend.Modifiers"/>), the click the world sends when it is clicked where it lies.</summary>
    WorldClick,

    /// <summary>Slice 4D-1: tg's <c>use</c> act on the strip window for the slot of <see cref="StripView.Keys"/>' index <see cref="InvSend.Index"/> (strip it, or put the held item on).</summary>
    StripUse,

    /// <summary>Slice 4D-1: tg's close of the strip window (the close its own X sends).</summary>
    StripClose,

    /// <summary>Slice 4D-1: the world's Shift+click on the strip target (its examine).</summary>
    StripExamine,

    /// <summary>tg's plain click on a stored item with an item in the active hand (the held item used on it): a click on the item's entity as a screen target.</summary>
    StoredClick,
}

/// <summary>What one drag, click or quick transfer sends.</summary>
public readonly record struct InvSend(InvSendKind Kind, long Item = 0, InventoryTarget To = InventoryTarget.None, long Storage = 0, int Index = 0,
    ClickModifiers Modifiers = ClickModifiers.None)
{
    public static readonly InvSend Nothing = default;

    public static InvSend Move(long item, InventoryTarget to, long storage = 0, int index = 0) => new(InvSendKind.Move, item, to, storage, index);

    /// <summary>Slice 4D-1: tg's <c>use</c> on the strip slot of <see cref="StripView.Keys"/>' index <paramref name="index"/>.</summary>
    public static InvSend StripUse(int index) => new(InvSendKind.StripUse, Index: index);
}

/// <summary>The Tab inventory's places and the rules that map a drag, a click and the quick transfer to what is sent (ui-overhaul.md section 12, slice 4B-2).</summary>
public static class InventoryRules
{
    /// <summary>
    /// The inventory place a HUD pick's <paramref name="target"/> names: the own sprite, a belt cell (its item: <paramref name="beltItems"/>, the worn
    /// belt <paramref name="belt"/>), a panel's cell or header (<paramref name="panels"/>), tg's hand box or worn, pocket or ID slot (the entry, or
    /// the item drawn in it, whose holder it is; <paramref name="screen"/>); <see cref="InvKind.Hud"/> for any other screen entry; a world thing is
    /// <see cref="InvKind.Thing"/>, a turf or nothing <see cref="InvKind.Floor"/>. Slice 4C-2: a cell of the Nearby strip, with the item
    /// <paramref name="nearby"/> lists there (<see cref="NearbyItems"/>; null: no strip shown, so none of its ids is a place). Slice 4D-1: a part of
    /// the strip panel, against the strip window shown (<paramref name="strip"/>; null: no strip view, so none of its ids is a place).
    /// </summary>
    public static InvPlace Resolve(in ClickTarget target, IReadOnlyDictionary<long, ScreenEntry> screen, IReadOnlyList<StoragePanel> panels, long belt, IReadOnlyList<long> beltItems,
        bool humanHud = true, IReadOnlyList<StorageItem> nearby = null, StripModel strip = null)
    {
        // the Tab inventory is the human HUD's (the server takes a move from a human only): on any other HUD nothing is an inventory place, so its
        // drags, clicks and Ctrl+clicks keep exactly the paths they had (tg's drop, tg's clicks)
        if (!humanHud)
            return new InvPlace(InvKind.None);
        switch (target.Kind)
        {
            case TargetKind.Entity:
                return new InvPlace(InvKind.Thing, Index: 0, Storage: 0, Item: target.Id);
            case TargetKind.Screen:
                break;
            default:
                return new InvPlace(InvKind.Floor);
        }
        long id = target.Id;
        if (id == TabInventory.SpriteId)
            return new InvPlace(InvKind.Sprite);
        if (LiveHud.BeltCellOf(target) is int cell and > 0)
        {
            long item = beltItems != null && cell <= beltItems.Count ? beltItems[cell - 1] : 0;
            // DV693, DV696: into the worn belt the wish is the bar's cell (the server gives the item that cell)
            return new InvPlace(InvKind.Belt, item, cell, belt, belt == 0 ? 0 : cell);
        }
        if (StorageColumn.Decode(id, out int panel, out int at))
        {
            if (panels == null || panel >= panels.Count)
                return new InvPlace(InvKind.None);
            StoragePanel p = panels[panel];
            if (at < 0)
                return new InvPlace(InvKind.Panel, Storage: p.Storage);
            if (at >= p.Cells.Length)
                return new InvPlace(InvKind.None);
            return new InvPlace(InvKind.Cell, p.Cells[at].Entity, at, p.Storage, p.Wishes[at]);
        }
        if (StorageColumn.DecodeStrip(id, out int near))
        {
            if (nearby == null)
                return new InvPlace(InvKind.None);
            return new InvPlace(InvKind.Nearby, near >= 0 && near < nearby.Count ? nearby[near].Entity : 0, near);
        }
        if (StripView.Decode(id, out StripPart part, out int slot))
        {
            if (strip == null)
                return new InvPlace(InvKind.None);
            return part switch
            {
                StripPart.Close => new InvPlace(InvKind.StripClose),
                StripPart.Sprite => new InvPlace(InvKind.StripSprite),
                StripPart.Slot when strip.At(slot) is StripSlot s => new InvPlace(InvKind.Strip, s.Full ? StripView.FullMark : 0, slot),
                StripPart.Slot => new InvPlace(InvKind.None),
                _ => new InvPlace(InvKind.Strip, Index: -1),
            };
        }
        if (id < 0 || screen == null)
            return new InvPlace(InvKind.None);
        if (screen.TryGetValue(id, out ScreenEntry entry))
            return OfEntry(entry, ItemIn(entry));
        foreach (ScreenEntry holder in screen.Values)
        {
            if (holder.VisChildren != null && holder.VisChildren.Contains(id))
                return OfEntry(holder, id);
        }
        return new InvPlace(InvKind.None);
    }

    // a hand box or a worn slot of the inventory (the pockets and the ID slot are bar cells, the other worn slots the character panel's), any other
    // entry of tg's not one of them
    private static InvPlace OfEntry(in ScreenEntry entry, long item)
    {
        if (entry.Group == HudGroup.Storage)
            return new InvPlace(InvKind.Hud);
        if (entry.HandIndex > 0)
            return new InvPlace(InvKind.Hand, item, entry.HandIndex);
        if (entry.SlotId != 0 && (TabInventory.CellOf(entry.SlotId) >= 0 || LiveHud.BarCellOfSlot(entry.SlotId) > 0))
            return new InvPlace(InvKind.Slot, item, (int)entry.SlotId);
        return new InvPlace(InvKind.Hud);
    }

    /// <summary>The item a hand box or slot holds: the first item drawn in it (its vis_contents), 0 for none.</summary>
    public static long ItemIn(in ScreenEntry entry)
    {
        if (entry.VisChildren == null)
            return 0;
        foreach (ScreenChild c in entry.VisChildren.Items)
        {
            if (c.IsItem)
                return c.Id;
        }
        return 0;
    }

    /// <summary>
    /// What a drag of the item at <paramref name="from"/> released over <paramref name="over"/> sends, with the active hand <paramref name="activeHand"/>:
    /// <list type="bullet">
    /// <item><description>onto a hand box: to that hand; onto a belt cell: into the worn belt, wishing for that bar cell (the server gives the item that cell; no belt: nothing); onto a pocket, ID or
    /// worn slot's cell: onto that slot; onto a panel's cell: into that storage at that cell's item (an empty cell: simply in); onto a panel's header
    /// or backing: into that storage; each one move;</description></item>
    /// <item><description>onto the own sprite: an item from the active hand is used on oneself there (a click on the sprite); any other: nothing;</description></item>
    /// <item><description>onto the floor in the view: the move to the floor; onto a thing in the view, or onto a HUD entry of tg's that is no inventory
    /// place (the health doll, an open container's window): from one of tg's own entries (a hand box, a worn slot's, a pocket's or the ID slot's cell)
    /// tg's drop, as before this slice (D224, D225: a worn backpack dragged onto a table empties onto it); from one of our cells (a storage panel's, a
    /// belt cell of the bar), which never had a tg drag, nothing;</description></item>
    /// <item><description>slice 4C-2: onto the Nearby strip: the move to the floor (a drop); from a cell of the strip onto a hand box: tg's click on
    /// that item where it lies (its pick-up), onto anything else: nothing;</description></item>
    /// <item><description>released where it was pressed, from a place with no item, or anywhere else: nothing.</description></item>
    /// <item><description>slice 4D-1, the strip view (<paramref name="strip"/>, while tg's window is interactive): the active hand's item onto an
    /// empty slot of theirs that tg lets be used: tg's <c>use</c> on it (put on); a worn item of theirs (a full slot tg lets be used) onto a hand box,
    /// a bar cell, a storage panel or its cell, the Nearby strip or the floor: tg's <c>use</c> on its slot (stripped, as tg's strip; it falls to the
    /// floor); any other drag onto or from their panel: nothing.</description></item>
    /// </list>
    /// </summary>
    public static InvSend Drop(in InvPlace from, in InvPlace over, int activeHand, StripModel strip = null)
    {
        if (from.Kind == InvKind.Strip)
            return from.Item != 0 && strip is { Interactive: true } && strip.At(from.Index) is { Full: true, Usable: true }
                && over.Kind is InvKind.Hand or InvKind.Belt or InvKind.Slot or InvKind.Cell or InvKind.Panel or InvKind.Nearby or InvKind.Floor
                ? InvSend.StripUse(from.Index) : InvSend.Nothing;
        if (over.Kind is InvKind.Strip or InvKind.StripSprite or InvKind.StripClose)
            return over.Kind == InvKind.Strip && from.Kind == InvKind.Hand && from.Item != 0 && from.Index == activeHand && strip is { Interactive: true }
                && strip.At(over.Index) is { Full: false, Usable: true }
                ? InvSend.StripUse(over.Index) : InvSend.Nothing;
        if (from.Item == 0 || from.Kind is not (InvKind.Hand or InvKind.Belt or InvKind.Slot or InvKind.Cell or InvKind.Nearby) || from.SamePlace(over))
            return InvSend.Nothing;
        if (from.Kind == InvKind.Nearby)
            return over.Kind == InvKind.Hand ? new InvSend(InvSendKind.WorldClick, from.Item) : InvSend.Nothing;
        // a storage onto its own panel, header, cell or bar cell (the other container lying in the own backpack, the worn belt onto the bar): tg
        // never puts a storage into itself, so nothing is sent and nothing blinks
        if (over.Kind is InvKind.Belt or InvKind.Cell or InvKind.Panel && over.Storage == from.Item)
            return InvSend.Nothing;
        switch (over.Kind)
        {
            case InvKind.Hand:
                return InvSend.Move(from.Item, InventoryTarget.Hand, 0, over.Index);
            case InvKind.Belt:
                return over.Storage == 0 ? InvSend.Nothing : InvSend.Move(from.Item, InventoryTarget.Storage, over.Storage, over.Wish);
            case InvKind.Slot:
                return InvSend.Move(from.Item, InventoryTarget.Slot, 0, over.Index);
            case InvKind.Cell:
                return InvSend.Move(from.Item, InventoryTarget.Storage, over.Storage, over.Wish);
            case InvKind.Panel:
                return InvSend.Move(from.Item, InventoryTarget.Storage, over.Storage, 0);
            case InvKind.Sprite:
                return from.Kind == InvKind.Hand && from.Index == activeHand ? new InvSend(InvSendKind.SelfUse, from.Item) : InvSend.Nothing;
            case InvKind.Floor:
            case InvKind.Nearby:
                return InvSend.Move(from.Item, InventoryTarget.Floor);
            case InvKind.Thing:
            case InvKind.Hud:
                return from.Kind is InvKind.Hand or InvKind.Slot ? new InvSend(InvSendKind.TgDrop, from.Item) : InvSend.Nothing;
            default:
                return InvSend.Nothing;
        }
    }

    /// <summary>
    /// What a click (no drag) at <paramref name="at"/> sends, null where the click stays what it was before this slice (tg's click on a hand box or a
    /// slot, a belt cell's press): on a panel's item, with the active hand empty the move to that hand (as tg's click on it in tg's storage window),
    /// with an item held tg's click on it with that item (<see cref="InvSendKind.StoredClick"/>); on an empty cell, or
    /// a header or backing, with an item <paramref name="held"/> in the active hand, that item into the storage there (an empty cell: simply in);
    /// Shift alone on a panel's item tg's Shift+click on it (its examine); any other click on a panel (another modifier held, an empty hand on an
    /// empty cell) nothing. Slice 4C-2: on an item of the Nearby strip a plain click or Shift+click is tg's click on that item where it lies (picked up
    /// by the active hand when tg allows, or the held item used on it; with Shift its examine); any other click on the strip nothing. Slice 4D-1, the
    /// strip view (<paramref name="strip"/>): a plain click on a slot tg lets be used, while tg's window is interactive, is tg's <c>use</c> on it,
    /// empty-looking or not, as tg's window sends it (tg's data shows some worn items as an empty slot); a plain click on the X closes tg's window (whatever its status); Shift+click on the
    /// target's sprite is the world's examine of the target; any other click on the panel nothing.
    /// </summary>
    public static InvSend? Click(in InvPlace at, ClickModifiers modifiers, int activeHand, long held, StripModel strip = null)
    {
        switch (at.Kind)
        {
            case InvKind.StripClose:
                return modifiers == ClickModifiers.None ? new InvSend(InvSendKind.StripClose) : InvSend.Nothing;
            case InvKind.StripSprite:
                return modifiers == ClickModifiers.Shift ? new InvSend(InvSendKind.StripExamine) : InvSend.Nothing;
            case InvKind.Strip:
                // always tg's `use`, as tg's window sends it: tg's data shows a worn item with TRAIT_NO_STRIP or TRAIT_EXAMINE_SKIP (a wig) as an
                // empty slot, and tg decides (a truly empty slot with an empty hand does nothing there)
                return modifiers == ClickModifiers.None && strip is { Interactive: true } && strip.At(at.Index) is { Usable: true }
                    ? InvSend.StripUse(at.Index) : InvSend.Nothing;
        }
        if (at.Kind == InvKind.Nearby)
            return at.Item != 0 && modifiers is ClickModifiers.None or ClickModifiers.Shift ? new InvSend(InvSendKind.WorldClick, at.Item, Modifiers: modifiers) : InvSend.Nothing;
        if (at.Kind is not (InvKind.Cell or InvKind.Panel))
            return null;
        if (modifiers == ClickModifiers.Shift && at.Kind == InvKind.Cell && at.Item != 0)
            return new InvSend(InvSendKind.Examine, at.Item);
        if (modifiers != ClickModifiers.None)
            return InvSend.Nothing;
        // tg's click on a stored item (ClickOn reaching inside a storage: code/_onclick/click.dm:170-177): with an empty active hand it is taken into the
        // hand, with an item there that item is used on it (melee_attack_chain: a lighter lights a stored cigarette, a stack merges into its kind)
        if (at.Kind == InvKind.Cell && at.Item != 0)
            return held != 0 ? new InvSend(InvSendKind.StoredClick, at.Item)
                : activeHand > 0 ? InvSend.Move(at.Item, InventoryTarget.Hand, 0, activeHand) : InvSend.Nothing;
        // a held storage clicked on its own panel's empty cell or header: never into itself
        return held != 0 && held != at.Storage ? InvSend.Move(held, InventoryTarget.Storage, at.Storage, 0) : InvSend.Nothing;
    }

    /// <summary>
    /// Slice 4C-2: whether a world click the client sends is one of tg's ways of opening the storage <paramref name="target"/> that is already the
    /// listed other container (<paramref name="other"/>), so the Tab inventory turns on at once (tg shows its window again; the Storages message does
    /// not change): on the human HUD (<paramref name="humanHud"/>) with Tab off (<paramref name="tabOn"/>). tg's ways a click is (storage.dm): the right
    /// click with no modifier (<c>COMSIG_ATOM_ATTACK_HAND_SECONDARY</c>, and with an item in hand <c>base_item_interaction</c>'s secondary fallback,
    /// <c>open_storage</c>) and Alt+click (<c>on_click_alt</c>, <c>click_alt_open</c>). A plain left click is not: tg's <c>on_attack</c> opens only a
    /// storage the user holds (<c>parent.loc == user</c>), never one lying elsewhere; Shift (examine) and Ctrl (pull) are not either.
    /// </summary>
    public static bool ReopensOther(ClickButton button, ClickModifiers modifiers, long target, long other, bool tabOn, bool humanHud)
        => humanHud && !tabOn && other != 0 && target == other
            && (button == ClickButton.Right && modifiers == ClickModifiers.None || button == ClickButton.Left && modifiers == ClickModifiers.Alt);

    /// <summary>
    /// Slice 4C-2: the same for a drag the client sends: the other container (<paramref name="dragged"/>) dropped onto the own mob
    /// (<paramref name="over"/> is <paramref name="own"/>: tg's <c>on_mousedrop_onto</c> with <c>over_object == user</c> opens it).
    /// </summary>
    public static bool ReopensOtherByDrag(long dragged, long over, long own, long other, bool tabOn, bool humanHud)
        => humanHud && !tabOn && other != 0 && dragged == other && own != 0 && over == own;

    /// <summary>
    /// Slice 4C-2: whether the Tab inventory turns on because a Storages message brought the other container (<see cref="StoragesModel.TakeOtherOpened"/>):
    /// only on the human HUD, and the model's flag is taken only then, so a container already open at join (tg's <c>show_hud</c> shows it again on
    /// login) turns Tab on once the human HUD is up; one that went meanwhile cleared the flag in the model.
    /// </summary>
    public static bool TabOnForOther(bool humanHud, StoragesModel model) => humanHud && model != null && model.TakeOtherOpened();

    /// <summary>What the client's balloon says when a quick transfer from a hand has no backpack to go into (nothing is sent).</summary>
    public const string NoBackpack = "no backpack!";

    /// <summary>
    /// Whether a left press counts as the quick transfer: its binding (<paramref name="pressName"/>, the press with the modifiers held, as
    /// <see cref="KeyBindings.NameOf"/> writes it) is one of the action's keys and no other modifier is held (<paramref name="alt"/>: Alt, which a
    /// binding name cannot carry); Ctrl+Alt+click and any other press go their old way.
    /// </summary>
    public static bool IsQuickTransfer(KeyBindings bindings, string pressName, bool alt) => !alt && bindings != null && bindings.Has(PlayAction.QuickTransfer, pressName);

    /// <summary>
    /// The quick transfer on <paramref name="at"/> (ui-overhaul.md section 12: its own action, Ctrl+left click by default), null where it is no item of
    /// the inventory (the click stays tg's Ctrl-click): an item in a panel (the other container's included), a bar cell or a worn slot goes to the active
    /// hand; an item in a hand box into the other container while one is open (<paramref name="other"/>, slice 4C-2: the transfer between two
    /// inventories), else into the backpack (<paramref name="back"/>: the storage worn on the back), or, with neither, is refused; on a panel's header
    /// or empty cell, or on the Nearby strip, nothing.
    /// </summary>
    public static InvSend? QuickTransfer(in InvPlace at, int activeHand, long back, long other = 0)
    {
        switch (at.Kind)
        {
            case InvKind.Cell or InvKind.Belt or InvKind.Slot when at.Item != 0:
                return activeHand > 0 ? InvSend.Move(at.Item, InventoryTarget.Hand, 0, activeHand) : InvSend.Nothing;
            case InvKind.Hand when at.Item != 0:
                long into = other != 0 ? other : back;
                return into != 0 ? InvSend.Move(at.Item, InventoryTarget.Storage, into, 0) : new InvSend(InvSendKind.Refused, at.Item);
            case InvKind.Cell or InvKind.Panel or InvKind.Nearby or InvKind.Strip or InvKind.StripSprite or InvKind.StripClose:
                return InvSend.Nothing;
            default:
                return null;
        }
    }

    /// <summary>
    /// DV694, the inventory's right-click wheel: the item a right click (a tap) with no modifier held at <paramref name="at"/> opens the wheel for:
    /// the item in a hand box, a belt, pocket or ID cell of the bar, a worn slot's cell or a storage panel's cell (the pinned other container's
    /// included); 0 where the right click stays what it was: an empty place (tg's own right click on an empty hand box or slot; nothing on a panel's
    /// empty cell or header, nor on a belt cell), a modifier held, and anything else (another HUD entry, the Nearby strip, the strip view, another HUD).
    /// </summary>
    public static long MenuItem(in InvPlace at, ClickModifiers modifiers)
        => modifiers == ClickModifiers.None && at.Kind is InvKind.Hand or InvKind.Belt or InvKind.Slot or InvKind.Cell ? at.Item : 0;

    /// <summary>
    /// What the wheel's entries act on: the item itself named as a screen target, as tg's screen shows it (an item in a hand or a worn slot is drawn
    /// in tg's slot; a stored one the server takes for an item the player's own listed storages show, DV696).
    /// </summary>
    public static ClickTarget MenuTarget(long item) => new(TargetKind.Screen, item, 0, 0, 0, 16, 16);

    /// <summary>
    /// The wheel's entries for an item, from the server's answer to the hover of it (<paramref name="hints"/>, null until it comes), in this order:
    /// the item's action buttons by their names (the server's entries that are no click, <see cref="ContextHintAction.Extra"/>: tg grants them while
    /// the item is held or worn), tg's context entries for it (each its click with its modifiers), "Use in hand" when it is in the active hand
    /// (<paramref name="inActiveHand"/>), and Examine. Never empty: with nothing else, Examine.
    /// </summary>
    public static List<RadialEntry> MenuEntries(ContextHintsMessage hints, bool inActiveHand, ActionsMessage actions = null, IReadOnlyDictionary<long, ScreenEntry> screen = null)
    {
        var entries = new List<RadialEntry>();
        if (hints != null)
        {
            foreach (ContextHint hint in hints.Hints)
                if (hint.Action == ContextHintAction.Extra)
                    entries.Add(new RadialEntry(RadialKind.Extra, hint.Label, Icon: ActionPicture(actions, screen, hint.Label)));
            foreach (ContextHint hint in hints.Hints)
                if (hint.Action == ContextHintAction.Click)
                    entries.Add(new RadialEntry(RadialKind.Hint, hint.Label, hint.Button, hint.Modifiers));
        }
        if (inActiveHand)
            entries.Add(new RadialEntry(RadialKind.UseInHand, "Use in hand"));
        entries.Add(new RadialEntry(RadialKind.Examine, "Examine", ClickButton.Left, ClickModifiers.Shift));
        return entries;
    }

    /// <summary>
    /// The picture of the own action button named <paramref name="name"/> (its screen object's appearance), drawn on the wheel's entry for that
    /// action; none when no button has that name or its screen object is not known.
    /// </summary>
    public static TableRef ActionPicture(ActionsMessage actions, IReadOnlyDictionary<long, ScreenEntry> screen, string name)
    {
        if (actions == null || screen == null || string.IsNullOrEmpty(name))
            return default;
        foreach (ActionButtonState b in actions.Buttons)
            if (b.Name == name && screen.TryGetValue(b.Button, out ScreenEntry entry))
                return entry.Appearance;
        return default;
    }

    /// <summary>
    /// Slice 4D-1: tg's alternate actions a right click on <paramref name="at"/> offers, as (tg's action, tg's label): those of a strip slot showing an
    /// item that tg lets be used, while tg's window is interactive (<paramref name="strip"/>), that tg's window draws (StripMenu.tsx's
    /// <c>ALTERNATE_ACTIONS</c>); none for anything else.
    /// </summary>
    public static IReadOnlyList<(string Action, string Label)> StripAlternates(in InvPlace at, StripModel strip)
    {
        var offered = new List<(string Action, string Label)>();
        if (at.Kind != InvKind.Strip || strip is not { Interactive: true } || strip.At(at.Index) is not { Look: StripLook.Item, Inaccessible: false } slot)
            return offered;
        foreach (string action in slot.Alternates)
        {
            if (Tgui.Interfaces.StripMenu.AlternateLabel(action) is string label)
                offered.Add((action, label));
        }
        return offered;
    }

    /// <summary>
    /// Whether a drag pressed on the item at <paramref name="pressed"/> goes on, its place now being <paramref name="now"/> (the same pick resolved
    /// against the newest message): only while that place still shows that item; a message that took it away, moved it, or removed its storage
    /// ends the drag with nothing sent.
    /// </summary>
    public static bool DragHolds(in InvPlace pressed, in InvPlace now) => pressed.Item != 0 && now.Item == pressed.Item && pressed.SamePlace(now);

    /// <summary>
    /// The item whose cell blinks red now (0: none): the last refused move's item (<see cref="StoragesModel.RefusedItem"/>) for
    /// <see cref="UiTokens.HotbarRefusedSeconds"/> from when it came, wherever it is drawn.
    /// </summary>
    public static long Blinking(StoragesModel model, double now)
        => model != null && model.RefusedItem != 0 && now >= model.RefusedAt && now - model.RefusedAt < UiTokens.HotbarRefusedSeconds ? model.RefusedItem : 0;

    /// <summary>
    /// The rim of the inventory place <paramref name="place"/> showing <paramref name="item"/> (a hand box, a bar cell, a worn slot's cell, a panel's
    /// cell): red while that item's refused move blinks (<paramref name="blinking"/>, <see cref="Blinking"/>), else the light rim while a drag is over
    /// that place (<paramref name="over"/>), else none.
    /// </summary>
    public static uint Rim(long item, in InvPlace place, long blinking, in InvPlace over)
        => item != 0 && item == blinking ? UiTokens.HotbarRefusedRim
            : over.Kind is InvKind.Hand or InvKind.Belt or InvKind.Slot or InvKind.Cell or InvKind.Nearby or InvKind.Strip && over.SamePlace(place) ? UiTokens.InventoryDragRim : 0u;

    /// <summary>
    /// How long after the player clicked a thing or used the held one, seconds, an empty storage window that opens counts as opened by it
    /// (<see cref="ListedWindow"/>'s <c>actedOn</c>): long enough for the server's answer to arrive, short enough that a later, unrelated window (a
    /// crate's) is not taken for it.
    /// </summary>
    public const double ActedOnSeconds = 2.0;

    /// <summary>
    /// Whether tg's storage window now open shows a storage the column lists (each thing is shown once, so it is not drawn and the Tab inventory comes
    /// on instead): one of its items (<paramref name="windowItems"/>) is in a listed storage, or, holding none, the thing the player last acted on
    /// (<paramref name="actedOn"/>: clicked, or used in hand) is a listed storage holding none. The other container (slice 4C-2) is none of them: the
    /// server lists it only while tg keeps it open, so the client never closes it unseen (on the human HUD its window is withheld instead).
    /// </summary>
    public static bool ListedWindow(IEnumerable<long> windowItems, IReadOnlyList<CarriedStorage> storages, long actedOn)
        => ListedStorage(windowItems, storages, actedOn) != 0;

    /// <summary>The listed storage (its entity) tg's storage window shows (<see cref="ListedWindow"/>), 0 for none: DV809's compact view opens on it.</summary>
    public static long ListedStorage(IEnumerable<long> windowItems, IReadOnlyList<CarriedStorage> storages, long actedOn)
    {
        if (storages == null || storages.Count == 0)
            return 0;
        bool any = false;
        foreach (long item in windowItems ?? Array.Empty<long>())
        {
            any = true;
            foreach (CarriedStorage s in storages)
            {
                if (s.Place == StoragePlace.Other)
                    continue; // the other container stays open in tg: the server lists it only while it is
                foreach (StorageItem i in s.Items)
                {
                    if (i.Entity == item)
                        return s.Entity;
                }
            }
        }
        if (any || actedOn == 0)
            return 0;
        foreach (CarriedStorage s in storages)
        {
            if (s.Entity == actedOn && s.Items.Count == 0 && s.Place != StoragePlace.Other)
                return s.Entity;
        }
        return 0;
    }
}

/// <summary>
/// The "inventory opened" notice (protocol 100's InventoryOpen): sent once per opening of the inventory overlay with the inventory key, and no more
/// often than the server takes it (<see cref="Seconds"/>: the server's own limit, once a second, DV696).
/// </summary>
public sealed class InventoryNotice
{
    /// <summary>The least time between two notices, seconds: the server opens the storages at most once a second.</summary>
    public const double Seconds = 1.0;

    private double _last = double.NegativeInfinity;

    /// <summary>
    /// The inventory key was pressed at <paramref name="now"/>, opening the inventory overlay (<paramref name="turnedOn"/>) or closing it
    /// (<see cref="TabInventory.InventoryPressed"/>, DV694): whether the notice goes out: only when it opened, on the human HUD (<paramref name="humanHud"/>:
    /// the inventory overlay), and a second after the last one at the soonest. Tab (cursor mode only), cursor mode that comes on by itself (the chat
    /// typed in, a machine's window) and the inventory opened by what tg opened (a container, a strip window) are no press of the key and never ask.
    /// </summary>
    public bool Opened(bool turnedOn, bool humanHud, double now)
    {
        if (!turnedOn || !humanHud || now - _last < Seconds)
            return false;
        _last = now;
        return true;
    }
}
