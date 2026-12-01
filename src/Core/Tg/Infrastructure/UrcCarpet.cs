// Anomaly Station code, not a translation of tg: liquid carpet uses a unit a tile (DV836).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

// DEVIATION(DV836): in tg any amount of liquid carpet carpets the tile it touches and all of it is used (other_reagents.dm:2022).
// Here a tile uses carpet.units_per_tile; a share under carpet.round_up_from on a bare tile vanishes without carpeting it;
// the rest stays liquid and carpets the tiles it spreads to.
public static class UrcCarpet
{
    /// <summary>tg's condition for carpeting <paramref name="tile"/> (other_reagents.dm:2023): open, solid and not carpet already.</summary>
    public static bool CanTake(turf tile)
        => isopenturf(tile) && Dm.truthy(Dm.bitand(tile.turf_flags, IS_SOLID)) && !istype(tile, typeof(turf_open_floor_carpet));

    /// <summary>The carpet in <paramref name="holder"/> with the most units (the first on a tie): it lays its own carpet and pays alone.</summary>
    public static datum_reagent_carpet Leading(datum_reagents holder) => Dm.each<datum_reagent_carpet>(holder.reagent_list).MaxBy(c => Dm.num(c.volume));

    /// <summary>
    /// Carpets <paramref name="tile"/> with <paramref name="carpet"/>'s carpet from <paramref name="units"/> of it and returns the
    /// units used: up to <see cref="UrcTunables.CarpetUnitsPerTile"/>, all of a share under <see cref="UrcTunables.CarpetRoundUpFrom"/>
    /// (it vanishes), none where tg would not carpet.
    /// </summary>
    public static async DmTask<float> Lay(turf tile, datum_reagent_carpet carpet, float units)
    {
        // TURF-IDENTITY: a second carpet in the same exposure is handed the turf the first one replaced; tg's src is the new turf.
        tile = (turf)turf.dm_identity(tile);
        if (!CanTake(tile))
            return 0;
        if (units < UrcTunables.CarpetRoundUpFrom.Value)
            return units;
        await tile.place_on_top(carpet.carpet_type, flags: CHANGETURF_INHERIT_AIR);
        return min(units, UrcTunables.CarpetUnitsPerTile.Value);
    }

    /// <summary>Carpets <paramref name="puddle"/>'s tile from its leading carpet where it can, and takes the units used from the puddle.</summary>
    public static async DmTask FromPuddle(obj_effect_decal_cleanable_mixed_spill puddle)
    {
        if (QDELETED(puddle) || puddle.loc is not turf tile || Leading((datum_reagents)puddle.reagents) is not { } carpet)
            return;
        float used = await Lay(tile, carpet, Dm.num(carpet.volume));
        if (used > 0)
            await ((datum_reagents)puddle.reagents).remove_reagent(carpet.type, used);
    }
}
