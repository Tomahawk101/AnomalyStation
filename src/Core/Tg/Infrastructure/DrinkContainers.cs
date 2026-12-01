// Anomaly Station code, not a translation of tg: which cups are drinks, and which boil their liquid off (DV810).
using System.Linq;
using Anomaly.Core.DmShim;
using static Anomaly.Core.Tg.Defines;

namespace Anomaly.Core.Tg;

public static class DrinkContainers
{
    /// <summary>
    /// Whether <paramref name="cup"/> is a drink: <c>/obj/item/reagent_containers/cup/glass</c> or
    /// <c>/obj/item/reagent_containers/cup/soda_cans</c>, or a subtype. Every other cup is not a drink (beaker, test tube, chem
    /// bottle, mortar, bucket, coffee pot). The same line as DV723's <c>DrinksFrom</c>, which is to call this method once both
    /// are in one tree.
    /// </summary>
    public static bool IsDrink(obj_item_reagent_containers_cup cup)
        => cup is obj_item_reagent_containers_cup_glass or obj_item_reagent_containers_cup_soda_cans;

    /// <summary>
    /// The open vessels that boil like drinks, each with its subtypes: nothing needs them hot. The bucket (_cup.dm:585), the
    /// jerrycan (jerrycan.dm:42) and the watering can (watering_can.dm:1). Not drinks: nobody drinks from a bucket.
    /// </summary>
    public static readonly Type[] OpenVessels =
        [typeof(obj_item_reagent_containers_cup_bucket), typeof(obj_item_reagent_containers_cup_jerrycan), typeof(obj_item_reagent_containers_cup_watering_can)];

    /// <summary>
    /// Whether <paramref name="cup"/>, while open, boils off what <see cref="FloorPuddle.Boils"/> lists (DV810): the drinks
    /// (<see cref="IsDrink"/>) and the <see cref="OpenVessels"/>. Every other cup is a heating vessel (beaker, test tube, chem
    /// bottle, mortar, soup pot, coffee pot, bowl, Mauna mug) and keeps its liquid at any temperature.
    /// </summary>
    public static bool BoilsOpen(obj_item_reagent_containers_cup cup)
        => IsDrink(cup) || OpenVessels.Any(vessel => vessel.IsInstanceOfType(cup));
}

public partial class obj_item_reagent_containers_cup
{
    /// <summary>DV810: a cup that boils open (<see cref="DrinkContainers.BoilsOpen"/>) listens to its own holder's temperature.</summary>
    public void dm_watch_boil()
    {
        if (DrinkContainers.BoilsOpen(this) && reagents is datum_reagents holder)
            RegisterSignal(holder, COMSIG_REAGENTS_TEMP_CHANGE, nameof(on_boil_temp_change));
    }

    // DEVIATION(DV810): open drinkware and open vessels boil off as tg's plasma boils (toxin_reagents.dm:130); tg's own
    // SEALED_CONTAINER flag and is_open_container keep a capped or unopened one shut.
    [SignalHandler]
    public void on_boil_temp_change(datum_reagents _holder = null, object old_temp = null)
    {
        var holder = (datum_reagents)reagents;
        if (Dm.truthy(is_open_container()) && !Dm.truthy(Dm.bitand(holder.flags, SEALED_CONTAINER)))
            FloorPuddle.Boil(holder, this, onFloor: false);
    }
}
