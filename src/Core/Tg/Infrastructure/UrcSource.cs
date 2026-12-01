// Anomaly Station code, not a translation of tg: a floor home receives only the units its source gives up (DV827, DV828, DV830).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

/// <summary>
/// The one rule for the port's floor homes that an exposure fills (a fuel pool, a solid's own decal, a real blood splatter):
/// the home receives only what the exposing source gives up. A real holder loses the units it gives; a living foam or chemical
/// smoke draws on its group's carried load (<see cref="datum_fluid_group.dm_budget"/>) and its tile keeps tg's dosing copy;
/// an exposure inside <see cref="Hold"/> gives nothing.
/// </summary>
public static class UrcSource
{
    [ThreadStatic] private static int held;

    /// <summary>While the returned scope is open, <see cref="GiveUp"/> gives nothing: an exposure that only wets the floor.</summary>
    public static IDisposable Hold()
    {
        held++;
        return new Release();
    }

    private sealed class Release : IDisposable
    {
        public void Dispose() => held--;
    }

    /// <summary>
    /// Takes up to <paramref name="units"/> of <paramref name="reagent"/> from its source for a floor home and returns the units
    /// taken: 0 while held or with no holder; from a living foam or smoke tile, what its group still carries of the type; from
    /// any other holder, what it holds, removed from it. Read the reagent's data and temperature before calling.
    /// </summary>
    public static async DmTask<float> GiveUp(datum_reagent reagent, float units)
    {
        if (held > 0 || units <= 0 || reagent.holder is not datum_reagents holder)
            return 0;
        if (holder.my_atom is obj_effect_particle_effect_fluid { group: { } group })
        {
            float carried = group.dm_budget?.GetValueOrDefault(reagent.type) ?? 0, take = min(units, carried);
            if (take > 0)
                group.dm_budget[reagent.type] = carried - take;
            return take;
        }
        return Dm.num(await holder.remove_reagent(reagent.type, min(units, Dm.num(reagent.volume))));
    }

    /// <summary>Starts <paramref name="first"/>'s group budget at its holder's load, per reagent: what the foam or smoke carries.</summary>
    public static void StartBudget(obj_effect_particle_effect_fluid first) =>
        first.group.dm_budget = Dm.each_cast<datum_reagent>(((datum_reagents)first.reagents).reagent_list).ToDictionary(r => r.type, r => Dm.num(r.volume));

    /// <summary>
    /// A mop stroke of <paramref name="units"/> on <paramref name="tile"/>: each reagent of <paramref name="mop"/> with a floor home
    /// gives its proportional share of the stroke to that home (fuel to the pool, a solid to its decal, real blood to the
    /// splatter). Returns the units that left the mop.
    /// </summary>
    public static async DmTask<float> Stroke(datum_reagents mop, turf tile, float units)
    {
        float before = mop.total_volume;
        if (before <= 0 || isspaceturf(tile))
            return 0;
        units = min(units, before);
        foreach (var reagent in Dm.each_cast<datum_reagent>(mop.reagent_list).ToArray())
        {
            float share = Dm.num(reagent.volume) * units / before;
            if (reagent is datum_reagent_fuel)
                await UrcFuelPool.Receive(tile, reagent, share);
            else if (UrcSolids.DecalFor(reagent) != null)
                await UrcSolids.Receive(tile, reagent, share);
            else if (reagent is datum_reagent_blood blood)
                await UrcSplatter.Receive(tile, blood, share);
        }
        return before - mop.total_volume;
    }
}
