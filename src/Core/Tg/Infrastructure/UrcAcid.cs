// Anomaly Station code, not a translation of tg: tg's acid coating on a floor fed by the floor's own liquid (DV844).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

public partial class datum_component_acid
{
    /// <summary>Whether this coat has read acid from its tile's feed (DV844); from then on an empty feed ends it.</summary>
    public bool dm_fed;
}

// DEVIATION(DV844): on a floor, acid stays as liquid in the puddle, a damp powder pile or the industrial-waste goo, and tg's
// coating on that tile reads its volume and power from them and spends from them what it uses; it does not decay by itself.
/// <summary>
/// In tg a splashed acid becomes a coating on the turf that decays by 1 + √volume a second (acid.dm:136-145). Here the tile's
/// puddle, powder pile and waste goo (its feed) keep the acid, and a coating on the tile is fed by them: its volume is their
/// acid units, its power their units-weighted acidpwr (tg's merge rule, acid.dm:123-127), and what it uses on items, mobs and
/// feet leaves them. A coating on a wall, on a tile with no acid in its feed, or on an item or mob is tg's.
/// </summary>
public static class UrcAcid
{
    public static bool IsAcid(datum_reagent reagent) => reagent is datum_reagent_toxin_acid;

    /// <summary>The holders on <paramref name="tile"/> that hold acid: its puddle, its powder pile and its industrial-waste goo.</summary>
    public static IEnumerable<datum_reagents> Feed(turf tile) =>
        new atom[] { FloorPuddle.On(tile), PowderPile.On(tile), Dm.each<obj_effect_decal_cleanable_greenglow_waste>(tile.contents).FirstOrDefault(goo => !QDELETED(goo)) }
            .Select(home => home?.reagents as datum_reagents)
            .Where(holder => holder != null && Acids(holder).Any());

    private static IEnumerable<datum_reagent_toxin_acid> Acids(datum_reagents holder) => Dm.each<datum_reagent_toxin_acid>(holder.reagent_list);

    /// <summary>The acid units in <paramref name="holder"/>.</summary>
    public static float Units(datum_reagents holder) => Acids(holder).Sum(acid => Dm.num(acid.volume));

    /// <summary>The acid units in <paramref name="tile"/>'s feed.</summary>
    public static float Units(turf tile) => Feed(tile).Sum(Units);

    /// <summary>
    /// The units-weighted mean acidpwr of the feed's acids, times (acid + water) ÷ acid over the feed's water and its subtypes:
    /// tg's water rule (acid.dm:235-240, the power divided by the acid's share) kept as a state of the feed; 0 with no acid.
    /// </summary>
    public static float Power(turf tile)
    {
        var feed = Feed(tile).ToArray();
        var acids = feed.SelectMany(Acids).ToArray();
        float units = acids.Sum(acid => Dm.num(acid.volume));
        float water = feed.SelectMany(holder => Dm.each<datum_reagent_water>(holder.reagent_list)).Sum(w => Dm.num(w.volume));
        return units > 0 ? acids.Sum(acid => acid.acidpwr * Dm.num(acid.volume)) / units * (units + water) / units : 0;
    }

    /// <summary>Removes <paramref name="units"/> from the feed's acids, in proportion to each.</summary>
    public static void Take(turf tile, float units)
    {
        float total = Units(tile);
        if (total <= 0 || units <= 0)
            return;
        float share = min(1, units / total);
        foreach (var holder in Feed(tile).ToArray())
            foreach (var acid in Acids(holder).ToArray())
                Waiting.NoSleep(holder.remove_reagent(acid.type, Dm.num(acid.volume) * share));
    }

    /// <summary>
    /// Whether <paramref name="coat"/> is fed: on a floor that holds puddles (<see cref="StaysLiquid"/>) whose feed holds acid, or
    /// has held it since the coat read it. Elsewhere (a misc turf with waste goo on it) the coat is tg's.
    /// </summary>
    public static bool Fed(datum_component_acid coat) => coat.parent is turf tile && StaysLiquid(tile) && (coat.dm_fed || Units(tile) > 0);

    /// <summary>
    /// For a fed <paramref name="coat"/>'s set_volume: a decrease to <paramref name="newVolume"/> is taken from the feed; then the
    /// coat's power is the feed's and the volume to set is the feed's units (0 once the feed is empty, which ends the coat).
    /// </summary>
    public static float Read(datum_component_acid coat, object newVolume)
    {
        var tile = (turf)coat.parent;
        Take(tile, Dm.num(coat.acid_volume) - Dm.num(newVolume));
        float units = Units(tile);
        if (units > 0)
        {
            coat.dm_fed = true;
            coat.acid_power = Power(tile);
        }
        return units;
    }

    /// <summary>Whether acid splashed on <paramref name="tile"/> stays as liquid there (a floor that holds a puddle) rather than in an unfed coat.</summary>
    public static bool StaysLiquid(turf tile) => tile is turf_open_floor && !isgroundlessturf(tile);
}
