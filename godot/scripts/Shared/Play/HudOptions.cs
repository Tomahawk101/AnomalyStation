using System.Text;

namespace Anomaly.Client.Shared;

/// <summary>Where the two hand boxes stand on the hands' row (<see cref="LiveHud.Hands"/>).</summary>
public enum HandsArrangement : byte
{
    /// <summary>The left hand's box left of the bar and the right hand's right of it (upstream's).</summary>
    Split,

    /// <summary>DEVIATION(DV780): both boxes side by side in the middle, the bar split round them.</summary>
    Together,
}

/// <summary>Where a container the player opens shows its cells.</summary>
public enum ContainerView : byte
{
    /// <summary>In the inventory overlay's storage column (upstream's).</summary>
    Inventory,

    /// <summary>DEVIATION(DV809): in a compact panel over the hands' row, the world still in view (<see cref="CompactContainer"/>).</summary>
    Compact,
}

/// <summary>
/// The HUD's own options, in the options file as <c>hud.NAME=VALUE</c> lines (<see cref="PlayOptions"/>). Every default draws the HUD as it is
/// without them and writes no line, so a file that never set one saves as before; each is read every frame, so a change shows at once.
/// </summary>
public sealed class HudOptions
{
    /// <summary>DV780: where the hand boxes stand (<c>hud.hands</c>), split by default.</summary>
    public HandsArrangement Hands { get; set; } = HandsArrangement.Split;

    /// <summary>DV780: tg's worn backpack, belt and suit storage slots at the hands' row's ends (<c>hud.storage_slots</c>), off by default.</summary>
    public bool StorageSlots { get; set; }

    /// <summary>DV789: tg's inventory button at the bottom left, opening the worn clothing slots above it (<c>hud.worn_tab</c>), off by default.</summary>
    public bool WornTab { get; set; }

    /// <summary>DV789: the worn tab's block is open (<c>hud.worn_open</c>, saved only while <see cref="WornTab"/> is on), kept across rounds.</summary>
    public bool WornOpen { get; set; }

    /// <summary>DV795: the top-left action row shows all nine slots, the empty ones too (<c>hud.action_row=all</c>); off, only the slots holding an action.</summary>
    public bool ActionRow { get; set; }

    /// <summary>DV809: where an opened container shows (<c>hud.containers</c>), in the inventory by default.</summary>
    public ContainerView Containers { get; set; } = ContainerView.Inventory;

    public void AppendTo(StringBuilder sb)
    {
        if (Hands == HandsArrangement.Together)
            sb.Append("hud.hands=together\n");
        if (StorageSlots)
            sb.Append("hud.storage_slots=on\n");
        if (WornTab)
            sb.Append("hud.worn_tab=on\n");
        if (WornTab && WornOpen) // the block's state means nothing without the tab, so the tab off writes no line
            sb.Append("hud.worn_open=on\n");
        if (ActionRow)
            sb.Append("hud.action_row=all\n");
        if (Containers == ContainerView.Compact)
            sb.Append("hud.containers=compact\n");
    }

    /// <summary>Sets one option by its name after <c>hud.</c>; false with the problem when the name or value is wrong.</summary>
    public bool TrySet(string name, string value, out string problem)
    {
        problem = null;
        switch (name)
        {
            case "hands" when value is "split" or "together":
                Hands = value == "together" ? HandsArrangement.Together : HandsArrangement.Split;
                return true;
            case "hands":
                problem = "expected split or together";
                return false;
            case "storage_slots" when value is "on" or "off":
                StorageSlots = value == "on";
                return true;
            case "storage_slots":
                problem = "expected on or off";
                return false;
            case "worn_tab" when value is "on" or "off":
                WornTab = value == "on";
                return true;
            case "worn_open" when value is "on" or "off":
                WornOpen = value == "on";
                return true;
            case "worn_tab" or "worn_open":
                problem = "expected on or off";
                return false;
            case "action_row" when value is "all" or "filled":
                ActionRow = value == "all";
                return true;
            case "action_row":
                problem = "expected all or filled";
                return false;
            case "containers" when value is "inventory" or "compact":
                Containers = value == "compact" ? ContainerView.Compact : ContainerView.Inventory;
                return true;
            case "containers":
                problem = "expected inventory or compact";
                return false;
            default:
                problem = "unknown HUD option";
                return false;
        }
    }
}
