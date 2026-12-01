// Anomaly Station code, not a translation of tg: which cups are drinks, which boil their liquid off (DV810), and which can burn (DV819).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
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
    /// Whether <paramref name="cup"/>, while open, boils off what its world's <see cref="BoilTable"/> lists (DV810): it is one
    /// of the table's vessels or a subtype (by default the drinks and the open bucket, jerrycan and watering can,
    /// <see cref="BoilTable.DefaultVessels"/>). Every other cup is a heating vessel and keeps its liquid at any temperature.
    /// </summary>
    public static bool BoilsOpen(obj_item_reagent_containers_cup cup)
        => BoilTable.Current.Vessels.Any(vessel => vessel.IsInstanceOfType(cup));
}

public partial class obj_item_reagent_containers_cup
{
    /// <summary>DV810: a cup that boils open (<see cref="DrinkContainers.BoilsOpen"/>) listens to its own holder's temperature.</summary>
    public void dm_watch_boil()
    {
        if (DrinkContainers.BoilsOpen(this) && reagents is datum_reagents holder)
            RegisterSignal(holder, COMSIG_REAGENTS_TEMP_CHANGE, nameof(on_boil_temp_change));
        // DEVIATION(DV819): an open drink that can burn is lit by fire or a flame.
        if (DrinkContainers.IsDrink(this))
        {
            RegisterSignal(this, COMSIG_ATOM_FIRE_ACT, nameof(on_drink_fire));
            RegisterSignal(this, COMSIG_ATOM_ITEM_INTERACTION, nameof(on_drink_flame_used));
        }
    }

    [SignalHandler]
    public void on_drink_fire(atom source = null, object exposed_temperature = null, object exposed_volume = null)
        => Waiting.NoSleep(UrcBurn.TryLight(this, null, null));

    [SignalHandler]
    public object on_drink_flame_used(atom source = null, mob_living user = null, obj_item tool = null, DmList modifiers = null)
        => Waiting.NoSleep(UrcBurn.TryLight(this, user, tool)) ? ITEM_INTERACT_SUCCESS : NONE;

    // DEVIATION(DV810): open drinkware and vessels boil off as tg's plasma does (toxin_reagents.dm:130); capped or unopened ones stay shut.
    [SignalHandler]
    public void on_boil_temp_change(datum_reagents _holder = null, object old_temp = null)
    {
        var holder = (datum_reagents)reagents;
        if (Dm.truthy(is_open_container()) && !Dm.truthy(Dm.bitand(holder.flags, SEALED_CONTAINER)))
            FloorPuddle.Boil(holder, this, onFloor: false);
    }
}
