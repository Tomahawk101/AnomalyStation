using System.Linq;
using Anomaly.Protocol;

namespace Anomaly.Client.Shared;

/// <summary>
/// DEVIATION(DV809): the compact container view (<see cref="ContainerView.Compact"/>): one opened container's panel of the inventory's storage column
/// (<see cref="StorageColumn.Compact"/>), drawn and picked as the column's, over the hands' row with the world in view around it. Engine-free: no
/// Godot API here (it is compiled into tests/Anomaly.Server.Tests too).
/// </summary>
public static class CompactContainer
{
    /// <summary>
    /// Where the view may stand on <paramref name="metrics"/>: as wide as the hands' row <paramref name="hands"/> with both boxes at the active size
    /// and over it, a panel gap above the largest place its hint strip can take (<see cref="LiveHud.HintSpan"/>), up to a panel gap under the
    /// crosshair drawn now (<paramref name="crosshairReach"/> round the screen's middle, <see cref="KeyChips.SightReach"/>), and ending left of
    /// every alert chip shown now (<paramref name="chips"/>) beside it, as the prompts do (<see cref="LiveHud.LeftOfAlerts"/>). The panel stands on
    /// its bottom and is only as tall as it needs; HudLayer lays it out each frame, so a change of the crosshair, the chips or the window moves it.
    /// </summary>
    public static HudRect Bounds(in HudMetrics metrics, in HandsLayout hands, float crosshairReach, IReadOnlyList<HudRect> chips)
    {
        HudRect span = LiveHud.HintSpan(metrics, hands);
        float gap = MathF.Round(UiTokens.StoragePanelGap * UiTokens.Unit(metrics)), bottom = span.Top - gap;
        float top = MathF.Ceiling(metrics.Height / 2f + crosshairReach) + gap, right = span.Right;
        foreach (HudRect chip in chips)
            if (chip.Top < bottom && top < chip.Bottom)
                right = Math.Min(right, MathF.Floor(chip.Left - UiTokens.DollPanelGap * UiTokens.Unit(metrics)));
        return new HudRect(span.Left, top, Math.Max(0f, right - span.Left), Math.Max(0f, bottom - top));
    }

    /// <summary>
    /// Whether a container opened (<paramref name="storage"/>: held, worn or another) shows in the view: with the option <paramref name="view"/> on
    /// Compact, on the human HUD, while the inventory is not open, the screen has <paramref name="room"/> for it (<see cref="StorageColumn.CompactRoom"/>)
    /// and the storage has a panel (<paramref name="hasPanel"/>, <see cref="HasPanel"/>); otherwise the inventory opens on it as without the option.
    /// </summary>
    public static bool Opens(ContainerView view, long storage, bool inventoryShown, bool humanHud, bool room, bool hasPanel)
        => view == ContainerView.Compact && storage != 0 && !inventoryShown && humanHud && room && hasPanel;

    /// <summary>
    /// Whether the carried storage <paramref name="storage"/> has a panel among <paramref name="storages"/> with the bar <paramref name="bar"/>
    /// (<see cref="StorageColumn.Panels"/>): a worn belt of seven slots or fewer has none (the bar is it), nor has a storage whose contents tg hides.
    /// Read from the session's models as they are now, not from the HUD's last frame, so a container listed this frame counts.
    /// </summary>
    public static bool HasPanel(IReadOnlyList<CarriedStorage> storages, HotbarModel bar, long storage)
        => storage != 0 && StorageColumn.Panels(storages, StorageColumn.BeltOnBar(bar)).Exists(p => p.Storage == storage);

    /// <summary>
    /// The storage the view keeps open (<paramref name="storage"/>, 0 for none): while it has a panel among this frame's <paramref name="panels"/> on
    /// the human HUD, whatever the cursor and the inventory do; it closes when tg's listing drops it (no longer carried, the other container out of
    /// reach or closed by tg, its contents hidden), on Esc, or when another container replaces it.
    /// </summary>
    public static long Kept(long storage, IReadOnlyList<StoragePanel> panels, bool humanHud)
        => humanHud && storage != 0 && panels.Any(p => p.Storage == storage) ? storage : 0;

    /// <summary>Whether the kept view is drawn this frame: not under the open inventory, which shows the same panel in its column.</summary>
    public static bool Shown(long kept, bool inventoryOpen) => kept != 0 && !inventoryOpen;
}
