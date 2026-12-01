// Anomaly Station code, not a translation of tg: which clicks a floor puddle keeps, and which pass to what lies under it (DV832).

using Anomaly.Core.DmShim;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

/// <summary>
/// DEVIATION(DV832): a click on a URC floor puddle keeps the puddle as its target only for the puddle's own uses; any other tool acts on
/// what lies under it (<see cref="ClientSeam.Click"/>). tg's cleanables take every click (cleanable.dm:97-132) and do nothing with a tool.
/// </summary>
public static class PuddleClicks
{
    /// <summary>True when <paramref name="user"/>'s click with <paramref name="tool"/> (null: an empty hand) stays on the puddle.</summary>
    public static bool Takes(mob user, obj_item tool, DmList modifiers)
        => tool == null // drinking (DV804) and the bare hand's touches
        || Dm.truthy(LAZYACCESS(modifiers, SHIFT_CLICK)) || Dm.truthy(LAZYACCESS(modifiers, CTRL_CLICK))
        || Dm.truthy(LAZYACCESS(modifiers, ALT_CLICK)) || Dm.truthy(LAZYACCESS(modifiers, MIDDLE_CLICK))
        || Dm.truthy(user.throw_mode)
        || tool is obj_item_reagent_containers_cup // the cup's scoop (cleanable.dm:97; tg's rag is no cup in this snapshot, rag.dm:2)
        || tool is obj_item_reagent_containers_syringe or obj_item_reagent_containers_dropper // the draw (DV799)
        || Dm.num(tool.get_temperature()) > 0 // the held flame's heat (DV807) and lighting (DV819)
        || tool is obj_item_extinguisher extinguisher && !Dm.truthy(extinguisher.safety) // cooling and putting out
        || tool.GetComponent(typeof(datum_component_cleaner)) != null; // the mop, the soap, the rag
}
