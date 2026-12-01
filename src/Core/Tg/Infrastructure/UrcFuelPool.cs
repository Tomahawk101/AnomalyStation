// Anomaly Station code, not a translation of tg: tg's fuel pool keeps every unit of welding fuel or oil spilled on its turf (DV827).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

/// <summary>
/// DV827: welding fuel and oil on a turf live in that turf's fuel pool, in the pool's own reagent holder, as units. Any amount
/// makes or adds to the pool; over <c>puddle.capacity</c> the excess spreads to the nearest tiles' pools, as a puddle spreads,
/// and what no tile has room for stays in the origin pool. A pool made without fuel (a vent clog, a map) holds 5 u per tg
/// burn_amount. A lit pool burns by DV819's accounting (<see cref="datum_component_urc_burning"/>).
/// </summary>
public static class UrcFuelPool
{
    /// <summary>tg's round(units / 5) read backwards (other_reagents.dm:1423): the fuel one burn stack stood for.</summary>
    public const float UnitsPerBurnStack = 5;

    /// <summary>Set while <see cref="Receive"/> or <see cref="Spread"/> makes a pool that they fill themselves, so <see cref="Seed"/> adds nothing.</summary>
    [ThreadStatic] private static bool filling;

    /// <summary>
    /// Puts up to <paramref name="units"/> of <paramref name="reagent"/>'s type, at its holder's temperature, in the pool on
    /// <paramref name="tile"/>: what its source gives up (<see cref="UrcSource.GiveUp"/>). Nothing given, no pool.
    /// </summary>
    public static async DmTask Receive(turf tile, datum_reagent reagent, float units)
    {
        float temperature = reagent.holder?.chem_temp ?? T20C;
        units = await UrcSource.GiveUp(reagent, units);
        if (units <= 0)
            return;
        var pool = Make(tile);
        var holder = (datum_reagents)pool.reagents;
        holder.maximum_volume = holder.total_volume + units;
        await holder.add_reagent(reagent.type, units, reagtemp: temperature);
        await Spread(pool);
        holder.maximum_volume = max(UrcTunables.PuddleCapacity.Value, holder.total_volume);
    }

    /// <summary>Adds 5 u of welding fuel per burn stack to <paramref name="pool"/>, unless <see cref="Receive"/> is filling it.</summary>
    public static void Seed(obj_effect_decal_cleanable_fuel_pool pool, float burnStacks)
    {
        UrcOutside.Watch(pool); // DEVIATION(DV846): every pool passes here as it initializes; it fades on a floor open to space
        if (filling || burnStacks <= 0)
            return;
        var holder = (datum_reagents)pool.reagents;
        float units = UnitsPerBurnStack * burnStacks;
        holder.maximum_volume = max(holder.maximum_volume, holder.total_volume + units);
        Waiting.NoSleep(holder.add_reagent(typeof(datum_reagent_fuel), units));
    }

    /// <summary>Lights <paramref name="pool"/> with DV819's burn and runs its first tick at once, as tg's burn_process makes its first hotspot at once.</summary>
    public static void Ignite(obj_effect_decal_cleanable_fuel_pool pool)
        => (Waiting.NoSleep(pool.AddComponent(typeof(datum_component_urc_burning))) as datum_component_urc_burning)?.process();

    private static obj_effect_decal_cleanable_fuel_pool Make(turf tile)
    {
        filling = true;
        try
        {
            return (obj_effect_decal_cleanable_fuel_pool)tile.spawn_unique_cleanable(typeof(obj_effect_decal_cleanable_fuel_pool));
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>
    /// Moves <paramref name="origin"/>'s excess over <c>puddle.capacity</c> outward ring by ring, as <c>FloorPuddle.Spread</c>
    /// moves a puddle's: only where air could pass, into or as the pools of solid floors, lost onto space. What no tile within
    /// <c>puddle.spread_tiles</c> has room for stays in the origin pool.
    /// </summary>
    private static async DmTask Spread(obj_effect_decal_cleanable_fuel_pool origin)
    {
        var pool = (datum_reagents)origin.reagents;
        float capacity = UrcTunables.PuddleCapacity.Value, tiles = UrcTunables.PuddleSpreadTiles.Value;
        float excess = pool.total_volume - capacity;
        var seen = new HashSet<turf> { (turf)origin.loc };
        var ring = new List<turf> { (turf)origin.loc };
        while (excess > CHEMICAL_VOLUME_ROUNDING && ring.Count > 0 && seen.Count < tiles)
        {
            var next = new List<turf>();
            foreach (turf from in ring)
            {
                foreach (float dir in new[] { NORTH, SOUTH, EAST, WEST })
                {
                    if (get_step(from, dir) is turf to && seen.Count < tiles && seen.Add(to) && FloorPuddle.Passable(from, to))
                        next.Add(to);
                }
            }
            var open = next.Where(t => isspaceturf(t) || t is turf_open_floor f && !isgroundlessturf(f)).ToList();
            while (excess > CHEMICAL_VOLUME_ROUNDING && open.Count > 0)
            {
                float share = excess / open.Count;
                foreach (turf tile in open.ToArray())
                {
                    if (isspaceturf(tile))
                    {
                        await pool.remove_all(share);
                        excess -= share;
                        open.Remove(tile);
                        continue;
                    }
                    var into = (datum_reagents)Make(tile).reagents;
                    float moved = Dm.num(await pool.trans_to(into, min(share, max(0, capacity - into.total_volume))));
                    excess -= moved;
                    // A tile that took less than its share is full: the others share the rest.
                    if (moved < share - CHEMICAL_VOLUME_ROUNDING)
                        open.Remove(tile);
                }
            }
            ring = next.Where(t => t is turf_open_floor f && !isgroundlessturf(f)).ToList();
        }
    }
}

public partial class obj_effect_decal_cleanable_fuel_pool
{
    // DEVIATION(DV827): pools merge only through fuel.dm's own loop, which adds the new pool's fuel to the old one.
    public override object replace_decal(obj_effect_decal_cleanable other = null) => null;
}
