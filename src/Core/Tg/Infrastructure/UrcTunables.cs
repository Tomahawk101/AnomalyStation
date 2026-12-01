// Anomaly Station code, not a translation of tg: the numbers URC itself invents, tunable during a round (DV817).
using System.Globalization;
using System.Linq;
using Anomaly.Core.Kernel;

namespace Anomaly.Core.Tg;

// DEVIATION(DV817): every number URC invents is one entry here, per world, hashed off its default and set live by the dev command urc.
/// <summary>
/// The numbers URC itself invents, each with its default, range and unit. Code reads <see cref="Entry.Value"/>, the current
/// world's value (the default outside a world), where it uses the number, so a change takes effect at the next use. A value
/// off its default is part of the world's state hash; values are not kept across a restart. tg's own numbers are not here.
/// </summary>
public static class UrcTunables
{
    /// <summary>One named number. <see cref="Value"/> is the current world's.</summary>
    public sealed class Entry(int index, string name, float @default, float min, float max, string unit, string doc)
    {
        internal readonly int Index = index;
        public string Name { get; } = name;
        public float Default { get; } = @default;
        public float Min { get; } = min;
        public float Max { get; } = max;
        public string Unit { get; } = unit;
        public string Doc { get; } = doc;

        public float Value => World.CurrentOrNull is { } world ? Values.Of(world).Current[Index] : Default;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Name} = {Value:0.###} {Unit} (default {Default:0.###}, {Min:0.###} to {Max:0.###}): {Doc}");
    }

    private static readonly List<Entry> Entries = [];

    public static IReadOnlyList<Entry> All => Entries;

    private static Entry Add(string name, float @default, float min, float max, string unit, string doc)
    {
        var entry = new Entry(Entries.Count, name, @default, min, max, unit, doc);
        Entries.Add(entry);
        return entry;
    }

    public static readonly Entry PuddleCapacity = Add("puddle.capacity", FloorPuddle.Capacity, 10, 1000, "u", "units of liquid one floor tile holds");
    public static readonly Entry PuddleSpreadTiles = Add("puddle.spread_tiles", 64, 1, 256, "tiles", "the most tiles one pour may look at while it spreads");
    public static readonly Entry PuddleDryingSeconds = Add("puddle.drying_seconds", 1.5f, 0.1f, 60, "s per u", "how long a unit of a puddle's water takes to dry (tg's wet time a unit)");
    public static readonly Entry PuddleTouchUnits = Add("puddle.touch_units", obj_effect_decal_cleanable_mixed_spill.Touch, 0, 10, "u", "what a barefoot or crawling step onto a puddle takes of its mix");
    public static readonly Entry PuddleDrinkSeconds = Add("puddle.drink_seconds", 2, 0, 10, "s", "how long a drinker kneels for a gulp from a puddle");
    public static readonly Entry PuddleWetFloorSeconds = Add("puddle.wet_floor_seconds", 3, 1, 30, "s", "the wet time a water or frozen puddle keeps on its floor");
    public static readonly Entry PuddleBigIconUnits = Add("puddle.big_icon_units", 25, 1, 100, "u", "the units from which a puddle shows its big sprite");
    public static readonly Entry MiasmaUnitsPerMole = Add("miasma.units_per_mole", 20, 1, 1000, "u/mol", "rotting matter used per mole of miasma");
    public static readonly Entry MiasmaShare = Add("miasma.share", 0.5f, 0.05f, 1, "fraction", "part of what rots in food and gibs that becomes miasma; the rest is slurry");
    public static readonly Entry MiasmaBodyShare = Add("miasma.body_share", 0.69f, 0.05f, 1, "fraction", "part of what rots in a body that becomes miasma; the rest is slurry");
    public static readonly Entry MiasmaBurpMinSeconds = Add("miasma.burp_min_seconds", 20, 1, 600, "s", "shortest wait between a rotting source's burps");
    public static readonly Entry MiasmaBurpMaxSeconds = Add("miasma.burp_max_seconds", 40, 1, 600, "s", "longest wait between burps; below the shortest, the shortest is used");
    public static readonly Entry BurnAlcoholThreshold = Add("burn.alcohol_threshold", 50, 0, 100, "strength", "the mix strength (boozepwr by units) at which alcohol lights");
    public static readonly Entry BurnRateMultiplier = Add("burn.rate_multiplier", 5, 0.1f, 20, "times", "each burn tick uses burning_volume times this; 1 is tg's burner");
    public static readonly Entry BurnEnergyMultiplier = Add("burn.energy_multiplier", 10, 0, 30, "times", "the energy a burning liquid releases per unit times this (not plasma); 1 is real-world");
    public static readonly Entry BurnEnergyAlcohol = Add("burn.energy.alcohol", 19.1f, 0, 100, "kJ/u", "ethanol's energy per unit at strength 100, scaled by strength");
    public static readonly Entry BurnEnergyFuel = Add("burn.energy.fuel", 31.0f, 0, 100, "kJ/u", "welding fuel's energy per unit");
    public static readonly Entry BurnEnergyOil = Add("burn.energy.oil", 33.3f, 0, 100, "kJ/u", "oil's energy per unit");
    public static readonly Entry BurnEnergyPyrosium = Add("burn.energy.pyrosium", 19.1f, 0, 100, "kJ/u", "pyrosium's energy per unit (ethanol's, a placeholder)");
    public static readonly Entry BloodDryUnitsPerSecond = Add("blood.dry_units_per_second", 0.017f, 0, 1, "u/s", "units a blood splatter loses each second as it dries");
    public static readonly Entry SaltTrampleUnits = Add("salt.trample_units", 0.34f, 0, 10, "u", "salt one running step removes from a salt pile");
    public static readonly Entry PuddleFlickMinUnits = Add("puddle.flick_min_units", 1, 0, 10, "u", "least an Alt-click flick throws from a puddle");
    public static readonly Entry PuddleFlickMaxUnits = Add("puddle.flick_max_units", 5, 0, 20, "u", "most it throws; below the least, the least is used");
    public static readonly Entry PuddleFlickSelfShare = Add("puddle.flick_self_share", 0.25f, 0, 1, "fraction", "part of a flick that splashes back onto the one flicking");
    public static readonly Entry PuddleFlickTiles = Add("puddle.flick_tiles", 2, 1, 8, "tiles", "surrounding tiles the rest of a flick lands on, at random");
    public static readonly Entry PuddleLubeMinUnits = Add("puddle.lube_min_units", 1, 0, 100, "u", "lube in a puddle from which it keeps its floor lubed");
    public static readonly Entry DryingWaterPerUnit = Add("drying.water_per_unit", 6.7f, 0, 100, "u/u", "puddle water one unit of drying agent turns to vapor (tg: 10 s of dryness against water's 1.5 s a unit)");
    public static readonly Entry CarpetUnitsPerTile = Add("carpet.units_per_tile", 1, 0.1f, 100, "u", "liquid carpet one tile uses");
    public static readonly Entry CarpetRoundUpFrom = Add("carpet.round_up_from", 0.5f, 0, 100, "u", "a smaller share of liquid carpet on a bare tile vanishes without carpeting it");
    public static readonly Entry ThermiteUnitsPerLayer = Add("thermite.units_per_layer", 30, 1, 1000, "u", "thermite that melts one layer (tg's burn_require)");
    public static readonly Entry ThermiteReinforcedUnits = Add("thermite.reinforced_units", 50, 1, 1000, "u", "thermite that melts one layer of a turf on tg's resist list");
    public static readonly Entry ThermiteMaxLayers = Add("thermite.max_layers", 3, 1, 10, "layers", "the most layers one thermite burn melts");
    public static readonly Entry FoamWaterEquivalent = Add("foam.water_equivalent", 10, 1, 100, "u/u", "water one unit of firefighting foam counts as when a mix's strength to burn is worked out");
    public static readonly Entry FoamSolutionMinShare = Add("foam.solution_min_share", 0.01f, 0, 1, "fraction", "foam, as a share of a puddle's water, from which that water no longer dries");
    public static readonly Entry PileStage2Units = Add("pile.stage2_units", 10, 0.1f, 1000, "u", "units from which a powder pile shows its patch sprite");
    public static readonly Entry PileStage3Units = Add("pile.stage3_units", 30, 0.1f, 1000, "u", "units from which it shows its larger heap");
    public static readonly Entry PileFullUnits = Add("pile.full_units", 100, 1, 10000, "u", "units from which a pile covers its tile: tools no longer reach past it");
    public static readonly Entry PasteStickySeconds = Add("paste.sticky_seconds", 60, 1, 3600, "s", "how long a flour-paste coat keeps an item sticky (tape lasts until removed)");
    public static readonly Entry PasteUnitsPerItem = Add("paste.units_per_item", 5, 0, 50, "u", "flour paste one item's coat needs and uses");
    public static readonly Entry AcidCoatMinUnits = Add("acid.coat_min_units", 1, 0.01f, 100, "u", "acid in a puddle from which it keeps its floor coated");
    public static readonly Entry FoamResidueShare = Add("foam.residue_share", 1, 0, 1, "fraction", "share of tg's scaled foam load that a foam carries to its floor (residue and floor budget); 1 is tg's load, 0.3125 an ordinary foam's source");
    public static readonly Entry WeatherHitScale = Add("weather.hit_scale", 1, 0, 10, "times", "each reagent-storm hit on a tile, a thing or an open container carries the storm's 5 u times this; 3 is tg's x3 on tiles");
    public static readonly Entry OutsideFadeHalfLife = Add("outside.fade_half_life", 600, 0, 86400, "s", "half-life of reagents left on a floor exposed to space; 0 = off");
    public static readonly Entry OutsideVacuumKpa = Add("outside.vacuum_kpa", 10, 0, 101.325f, "kPa", "a floor's air at or below this counts as exposed to space");
    public static readonly Entry OutsidePlanetHalfLife = Add("outside.planet_half_life", 3600, 0, 86400, "s", "half-life of gas-capable reagents on an outdoor floor with air, which evaporate into it, slower than vacuum's fade; 0 = off");
    public static readonly Entry OutsideFadeTickSeconds = Add("outside.fade_tick_seconds", 10, 1, 60, "s", "how often fading is applied");
    public static readonly Entry DevCleanTilesPerTick = Add("dev.clean_tiles_per_tick", 200, 10, 5000, "tiles", "tiles the dev command clean washes each tick (DV848)");
    public static readonly Entry OutsideSpacedHalfLife = Add("outside.spaced_half_life", 600, 0, 86400, "s", "half-life of gas-capable reagents on a station floor exposed to space, which leave into its air; 0 = off");
    public static readonly Entry HalogenBreathUnitsPerKpa = Add("halogen.breath_units_per_kpa", 1, 0, 20, "u/kPa", "chlorine or fluorine taken in per breath for each kPa of it in the air");
    public static readonly Entry HalogenSkinUnitsPerKpa = Add("halogen.skin_units_per_kpa", 0.25f, 0, 10, "u/kPa", "taken in through bare skin every 2 s for each kPa");
    public static readonly Entry HalogenMinKpa = Add("halogen.min_kpa", 0.05f, 0, 10, "kPa", "partial pressure under which neither applies (tg's plasma threshold)");

    /// <summary>The entry named <paramref name="name"/>, or null.</summary>
    public static Entry Find(string name) => Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sets <paramref name="entry"/> in <paramref name="world"/>; false, and nothing changes, when the value is outside its range.</summary>
    public static bool Set(World world, Entry entry, float value)
    {
        if (!(value >= entry.Min && value <= entry.Max))
            return false;
        Values.Of(world).Current[entry.Index] = value;
        return true;
    }

    /// <summary>Puts <paramref name="entry"/>, or every entry when null, back at its default in <paramref name="world"/>.</summary>
    public static void Reset(World world, Entry entry = null)
    {
        float[] current = Values.Of(world).Current;
        if (entry != null)
            current[entry.Index] = entry.Default;
        else
            foreach (Entry e in Entries)
                current[e.Index] = e.Default;
    }

    // The values of one world. Its hash contributor adds the entries off their defaults and the boil temperatures off their
    // starting ones (BoilTable.HashLive), so a world at its defaults hashes as before this table.
    private sealed class Values
    {
        internal readonly float[] Current = Entries.Select(e => e.Default).ToArray();

        private Values(World world) =>
            world.AddStateHasher(nameof(UrcTunables), static (World w, ref StateHasher h) => Of(w).Hash(w, ref h));

        internal static Values Of(World world) => world.GetExtension(static w => new Values(w));

        private void Hash(World world, ref StateHasher h)
        {
            for (int i = 0; i < Current.Length; i++)
            {
                if (Current[i] != Entries[i].Default)
                {
                    h.Add(i);
                    h.Add(Current[i]);
                }
            }
            BoilTable.Of(world).HashLive(ref h);
        }
    }

    /// <summary>Makes sure <paramref name="world"/>'s values exist, so that its hash contributor runs (a live boil change needs it).</summary>
    internal static void Install(World world) => Values.Of(world);
}
