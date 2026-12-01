// Anomaly Station code, not a translation of tg: tg's own floor decals of a solid hold exactly the units spilled (DV830).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

/// <summary>
/// DV830: the solids tg leaves on a floor as their own decal (ants, uranium goo, flour, salt, carbon dirt, confetti, glitter,
/// industrial waste) land in a decal of exactly their type, which holds every unit spilled, at any amount and with no cap. One
/// decal per type a tile: plain ants never join a fire-ant pile, uranium never joins industrial-waste goo.
/// </summary>
public static class UrcSolids
{
    /// <summary>The decal <paramref name="reagent"/> lands as, or null when it is no solid with a decal of its own.</summary>
    public static Type DecalFor(datum_reagent reagent) => reagent switch
    {
        datum_reagent_ants ants => ants.ants_decal,
        datum_reagent_uranium => typeof(obj_effect_decal_cleanable_greenglow),
        datum_reagent_consumable_flour => typeof(obj_effect_decal_cleanable_food_flour),
        datum_reagent_consumable_salt => typeof(obj_effect_decal_cleanable_food_salt),
        datum_reagent_carbon => typeof(obj_effect_decal_cleanable_dirt),
        datum_reagent_confetti => typeof(obj_effect_decal_cleanable_confetti),
        datum_reagent_glitter => typeof(obj_effect_decal_cleanable_glitter),
        datum_reagent_toxin_acid_industrial_waste => typeof(obj_effect_decal_cleanable_greenglow_waste),
        _ => null,
    };

    /// <summary>
    /// From an exposure: puts up to <paramref name="units"/> of <paramref name="reagent"/> in its decal on <paramref name="tile"/>,
    /// what its source gives up (<see cref="UrcSource.GiveUp"/>). The decal is tg's look even when nothing is given.
    /// </summary>
    public static async DmTask<obj_effect_decal_cleanable> Receive(turf tile, datum_reagent reagent, float units)
    {
        object data = reagent.holder != null ? await reagent.holder.copy_data(reagent) : reagent.data;
        float? temperature = reagent.holder?.chem_temp;
        return await Receive(tile, DecalFor(reagent), reagent.type, await UrcSource.GiveUp(reagent, units), data, temperature);
    }

    /// <summary>
    /// Puts <paramref name="units"/> of <paramref name="reagentType"/> in the decal of exactly <paramref name="decalType"/> on
    /// <paramref name="tile"/> (below it, as tg's spawn_unique_cleanable, when the tile is groundless), making the decal and its
    /// holder when needed, and returns the decal.
    /// </summary>
    public static async DmTask<obj_effect_decal_cleanable> Receive(turf tile, Type decalType, Type reagentType, float units, object data = null, float? temperature = null)
    {
        tile = Ground(tile);
        var decal = Dm.each<obj_effect_decal_cleanable>(tile.contents).FirstOrDefault(d => d.GetType() == decalType && !QDELETED(d));
        bool fresh = decal == null;
        if (fresh)
        {
            decal = (obj_effect_decal_cleanable)Dm.@new(decalType, tile);
            decal.reagent_amount = 0;
        }
        if (decal.reagents == null)
        {
            // A mapped decal keeps tg's map amount (cleanable.dm:81); a new one starts empty.
            if (decal.reagent_amount > 0 && decal.decal_reagent != null)
                await decal.lazy_init_reagents();
            else
                decal.create_reagents(units);
            decal.decal_reagent = reagentType;
            decal.reagent_amount = 0;
        }
        var holder = (datum_reagents)decal.reagents;
        UrcOutside.Watch(decal); // DEVIATION(DV846): a decal holding units fades on a floor open to space
        holder.maximum_volume = holder.total_volume + units + CHEMICAL_VOLUME_ROUNDING;
        await holder.add_reagent(reagentType, units, data as DmList, reagtemp: temperature ?? T20C);
        switch (decal)
        {
            case obj_effect_decal_cleanable_ants ants:
                await ants.update_ant_damage();
                break;
            case obj_effect_decal_cleanable_glitter when fresh && data is DmList list && list["colors"] is DmList colors:
                decal.color = Dm.str(pick_weight(colors)); // tg's spawn_glitter (cleanable.dm:151)
                break;
            case obj_effect_decal_cleanable_greenglow_waste goo when Dm.truthy(holder.has_reagent(typeof(datum_reagent_toxin_acid_industrial_waste), WASTE_REACTION_THRESHOLD)):
                goo.pre_dissolve(); // toxin_reagents.dm:1709
                break;
        }
        return decal;
    }

    /// <summary>tg's spawn_unique_cleanable descent (cleanable.dm:140-146): through groundless turfs to the floor below.</summary>
    private static turf Ground(turf tile)
    {
        while (isgroundlessturf(tile) && Dm.truthy(tile.zPassOut(DOWN)))
        {
            if (GET_TURF_BELOW(tile) is not turf below || !Dm.truthy(below.zPassIn(DOWN)))
                break;
            tile = below;
        }
        return tile;
    }
}
