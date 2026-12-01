// Anomaly Station code, not a translation of tg: what a foam did not dose into people lands as floor puddles (DV816).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

public partial class datum_fluid_group
{
    /// <summary>The units of the foam's load still to land as puddles: tg's scaled load less every mob dose, floored at zero (DV816).</summary>
    public float dm_residue;

    /// <summary>How many of the group's tiles have ended and landed their share (DV816).</summary>
    public int dm_tiles_ended;

    /// <summary>The units of every mob dose so far, tg's whole dose whatever the residue (DV816's record).</summary>
    public float dm_dosed;

    /// <summary>
    /// Per reagent, the units a foam or chemical smoke still carries for floor homes: its load, less a foam's doses and less
    /// what homes took (<see cref="UrcSource.GiveUp"/>); null for a group that carries nothing (DV816, DV827).
    /// </summary>
    public Dictionary<Type, float> dm_budget;
}

// DEVIATION(DV816): what a foam did not dose into people lands as floor puddles when it ends.
/// <summary>
/// In tg a foam's reagents vanish with it (effects_foam.dm:63-69). Here each group keeps a floor residue, the load tg put in
/// the foam less what it dosed into mobs, and each tile lands its share as a puddle when it ends; the landing never holds more
/// of a reagent than the group's budget has left. tg's dosing, object and floor exposures and remnants are unchanged.
/// </summary>
public static class FoamResidue
{
    /// <summary>
    /// The group's residue starts at <see cref="UrcTunables.FoamResidueShare"/> of the first tile's holder volume (tg's load times
    /// reagent_scale), and so does its budget.
    /// </summary>
    public static void Start(obj_effect_particle_effect_fluid_foam first)
    {
        float share = UrcTunables.FoamResidueShare.Value;
        first.group.dm_residue = ((datum_reagents)first.reagents).total_volume * share;
        UrcSource.StartBudget(first);
        foreach (var type in first.group.dm_budget.Keys.ToArray())
            first.group.dm_budget[type] *= share;
    }

    /// <summary>
    /// Subtracts a mob's dose, the tile holder's volume times tg's <paramref name="fraction"/>, from the group's residue, and
    /// each reagent's part of it from the group's budget.
    /// </summary>
    public static void Dose(obj_effect_particle_effect_fluid_foam tile, float fraction)
    {
        var holder = (datum_reagents)tile.reagents;
        float dose = holder.total_volume * fraction;
        tile.group.dm_dosed += dose;
        tile.group.dm_residue = max(0, tile.group.dm_residue - dose);
        if (tile.group.dm_budget is { } budget)
        {
            foreach (var reagent in Dm.each_cast<datum_reagent>(holder.reagent_list))
                budget[reagent.type] = max(0, budget.GetValueOrDefault(reagent.type) - Dm.num(reagent.volume) * fraction);
        }
    }

    /// <summary>
    /// Lands the ending <paramref name="tile"/>'s share of its group's residue, residue ÷ the group's tiles not yet ended, as a
    /// floor puddle in the tile holder's proportions, the way a splash lands (tg's tile exposure once, then
    /// <see cref="FloorPuddle.KeepOnFloor"/>); firefighting foam lands unexposed. Off a
    /// solid floor the share is lost, as in tg. A foam no foam system started (a lone foam tg spawns) has no residue and lands
    /// nothing.
    /// </summary>
    public static async DmTask Land(obj_effect_particle_effect_fluid_foam tile)
    {
        var holder = (datum_reagents)tile.reagents;
        var group = tile.group;
        float share = group.dm_residue / max(1, group.total_size - group.dm_tiles_ended);
        group.dm_residue -= share;
        group.dm_tiles_ended++;
        if (share <= 0 || tile.loc is not turf_open_floor floor || isgroundlessturf(floor))
            return;
        // DEVIATION(DV828): a hundredth's headroom in both holders, so the exact share is not clipped.
        var landing = Dm.@new<datum_reagents>(share + CHEMICAL_VOLUME_ROUNDING, NO_REACT);
        await holder.trans_to(landing, min(share, holder.total_volume), copy_only: TRUE);
        // homes filled while the foam lived drew on the budget too: the landing is cut to what it has left, and spends it
        if (group.dm_budget is { } budget)
        {
            foreach (var reagent in Dm.each_cast<datum_reagent>(landing.reagent_list).ToArray())
            {
                float left = budget.GetValueOrDefault(reagent.type), units = Dm.num(reagent.volume);
                if (units > left)
                    await landing.remove_reagent(reagent.type, units - left);
                budget[reagent.type] = max(0, left - units);
            }
        }
        // firefighting foam's tile effect makes foam, which would end and land again: it lands unexposed, kept whole as liquid
        var foam = Dm.@new<datum_reagents>(share + CHEMICAL_VOLUME_ROUNDING, NO_REACT);
        await landing.trans_to(foam, share, target_id: typeof(datum_reagent_firefighting_foam));
        // the rest lands as a splash does: tg's tile exposure once, so what KeepOnFloor removes as spent has had its effect
        await FloorPuddle.KeepOnFloor(floor, landing, spent: await FloorPuddle.NotingSpent(landing, () => landing.expose(floor, TOUCH)));
        await FloorPuddle.KeepOnFloor(floor, foam);
        qdel(landing);
        qdel(foam);
    }
}
