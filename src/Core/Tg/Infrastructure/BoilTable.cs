// Anomaly Station code, not a translation of tg: the boil table of DV810 and DV811, which a server may set from its config.
using System.Globalization;
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.Tg.Defines;

namespace Anomaly.Core.Tg;

/// <summary>
/// One liquid that leaves a floor puddle, or an open drink or vessel, as gas: the reagent (its own type, not its subtypes), the
/// gas it becomes, the moles of gas a unit makes, the temperature at or above which all of it leaves at once (null: at any
/// temperature), and whether it leaves a floor only (from a container it never does).
/// </summary>
public sealed record BoilRule(Type Reagent, string Gas, float MolesPerUnit, float? Boils, bool FloorOnly)
{
    /// <summary>The rule as a config or command log line takes it: <c>REAGENT_PATH GAS_ID MOL_PER_UNIT KELVIN|ANY [FLOOR]</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{DmTypes.PathOf(Reagent)} {Gas} {MolesPerUnit:R} {(Boils is { } kelvin ? kelvin.ToString("R", CultureInfo.InvariantCulture) : "ANY")}{(FloorOnly ? " FLOOR" : "")}");

    /// <summary>Reads <see cref="ToString"/>'s form; null with <paramref name="error"/> when the text is not a rule this table may hold.</summary>
    public static BoilRule Parse(string text, out string error)
    {
        string[] f = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        error = f.Length is 4 or 5 ? null : "expects REAGENT_PATH GAS_ID MOL_PER_UNIT KELVIN|ANY [FLOOR]";
        if (error != null) return null;
        Type reagent = DmTypes.FromPath(f[0]);
        if (reagent == null || !DmTypes.IsSubtypeOrSame(reagent, typeof(datum_reagent)))
            error = $"'{f[0]}' is not a reagent type";
        else if (TgsOwn.Any(own => DmTypes.IsSubtypeOrSame(reagent, own)))
            error = $"'{f[0]}' keeps tg's own rule and is not configurable";
        else if (!GasIds.Value.Contains(f[1]))
            error = $"'{f[1]}' is not a gas id";
        else if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float moles) || !(moles > 0) || !float.IsFinite(moles))
            error = $"'{f[2]}' is not a number of moles above 0";
        else if (!TryKelvin(f[3], out float? boils))
            error = $"'{f[3]}' is neither a temperature in kelvin nor ANY";
        else if (f.Length == 5 && !f[4].Equals("FLOOR", StringComparison.OrdinalIgnoreCase))
            error = $"'{f[4]}' is not FLOOR";
        else
            return new BoilRule(reagent, f[1], moles, boils, f.Length == 5);
        return null;
    }

    /// <summary>Reads a boiling point: kelvin (finite, not negative) or <c>ANY</c> (null).</summary>
    public static bool TryKelvin(string text, out float? kelvin)
    {
        kelvin = null;
        if (text.Equals("ANY", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || value < 0 || !float.IsFinite(value))
            return false;
        kelvin = value;
        return true;
    }

    // tg's own gas reagents (FloorPuddle.FormsGas) and liquid plasma keep tg's rules.
    private static readonly Type[] TgsOwn =
    [
        typeof(datum_reagent_oxygen), typeof(datum_reagent_nitrogen), typeof(datum_reagent_carbondioxide), typeof(datum_reagent_nitrous_oxide),
        typeof(datum_reagent_toxin_plasma),
    ];

    private static readonly Lazy<HashSet<string>> GasIds = new(() =>
        DmTypes.Subtypes(typeof(datum_gas), false).Select(gas => Dm.initial(gas, (datum_gas g) => g.id) as string).Where(id => id != null).ToHashSet(StringComparer.Ordinal));
}

/// <summary>
/// DV810, DV811: what boils off, and which cups boil theirs off while open, in one world. A server sets both from its config
/// (<c>BOIL_RULE</c>, <c>BOIL_VESSEL</c>); without a setting, and outside a world, they are <see cref="DefaultRules"/> and
/// <see cref="DefaultVessels"/>.
/// </summary>
public sealed class BoilTable
{
    /// <summary>The built-in rules. tg's own gas reagents (<see cref="FloorPuddle.FormsGas"/>) and liquid plasma keep tg's rules and are not listed.</summary>
    public static readonly IReadOnlyList<BoilRule> DefaultRules =
    [
        new(typeof(datum_reagent_water), GAS_WATER_VAPOR, 1 / FloorPuddle.UnitsPerMole, WATER_BOILING_POINT, false),
        // DV811: the reagents of tg's other gases leave a floor as their gas. Hydrogen boils at 20.28 K and Halon 1301 at
        // 215.4 K (-57.75 C), their real boiling points at one atmosphere; freon at tg's FREON_TERMINAL_TEMPERATURE.
        new(typeof(datum_reagent_hydrogen), GAS_HYDROGEN, 1 / FloorPuddle.UnitsPerMole, 20.28f, true),
        new(typeof(datum_reagent_halon), GAS_HALON, 1 / FloorPuddle.UnitsPerMole, 215.4f, true),
        new(typeof(datum_reagent_freon), GAS_FREON, 1 / FloorPuddle.UnitsPerMole, FREON_TERMINAL_TEMPERATURE, true),
        new(typeof(datum_reagent_healium), GAS_HEALIUM, 1 / FloorPuddle.UnitsPerMole, null, true),
        new(typeof(datum_reagent_hypernoblium), GAS_HYPER_NOBLIUM, 1 / FloorPuddle.UnitsPerMole, null, true),
        new(typeof(datum_reagent_pluoxium), GAS_PLUOXIUM, 1 / FloorPuddle.UnitsPerMole, null, true),
        new(typeof(datum_reagent_zauker), GAS_ZAUKER, 1 / FloorPuddle.UnitsPerMole, null, true),
        new(typeof(datum_reagent_nitrium_low_metabolization), GAS_NITRIUM, 1 / FloorPuddle.UnitsPerMole, null, true),
        // DEVIATION(DV843): chlorine and fluorine boil at their real boiling points into the port's own gases, from floors and open drinks.
        new(typeof(datum_reagent_chlorine), UrcGases.GAS_URC_CHLORINE, 1 / FloorPuddle.UnitsPerMole, 239.11f, false),
        new(typeof(datum_reagent_fluorine), UrcGases.GAS_URC_FLUORINE, 1 / FloorPuddle.UnitsPerMole, 85.03f, false),
    ];

    /// <summary>
    /// The built-in cups that boil open, each with its subtypes: the drinks (<see cref="DrinkContainers.IsDrink"/>) and three
    /// open vessels that nothing needs hot, the bucket (_cup.dm:585), the jerrycan (jerrycan.dm:42) and the watering can
    /// (watering_can.dm:1). Every other cup is a heating vessel and keeps its liquid at any temperature.
    /// </summary>
    public static readonly IReadOnlyList<Type> DefaultVessels =
    [
        typeof(obj_item_reagent_containers_cup_glass), typeof(obj_item_reagent_containers_cup_soda_cans),
        typeof(obj_item_reagent_containers_cup_bucket), typeof(obj_item_reagent_containers_cup_jerrycan), typeof(obj_item_reagent_containers_cup_watering_can),
    ];

    private static readonly BoilTable Defaults = new();

    public IReadOnlyList<BoilRule> Rules { get; private set; } = DefaultRules;

    /// <summary>The rules as <see cref="Set"/> set them, before any live change (<see cref="SetBoils"/>).</summary>
    public IReadOnlyList<BoilRule> StartingRules { get; private set; } = DefaultRules;

    public IReadOnlyList<Type> Vessels { get; private set; } = DefaultVessels;

    public static BoilTable Of(World world) => world.GetExtension(static _ => new BoilTable());

    /// <summary>The current world's table, or the defaults outside a world.</summary>
    public static BoilTable Current => World.CurrentOrNull is { } world ? Of(world) : Defaults;

    /// <summary>Sets the rules and the vessels; null keeps the built-in ones. Set before the world's atoms initialize: a cup reads the vessels when it does.</summary>
    public void Set(IReadOnlyList<BoilRule> rules, IReadOnlyList<Type> vessels)
    {
        Rules = StartingRules = rules ?? DefaultRules;
        Vessels = vessels ?? DefaultVessels;
    }

    /// <summary>
    /// DV817: during a round, sets the temperature at which <paramref name="reagent"/>'s rule boils (null: at any temperature);
    /// false when it has no rule. A puddle or cup checks it at its next boil check.
    /// </summary>
    public bool SetBoils(Type reagent, float? kelvin)
    {
        BoilRule[] rules = Rules.ToArray();
        int i = Array.FindIndex(rules, rule => rule.Reagent == reagent);
        if (i < 0)
            return false;
        rules[i] = rules[i] with { Boils = kelvin };
        Rules = rules;
        return true;
    }

    /// <summary>DV817: every rule back at its starting temperature.</summary>
    public void ResetBoils() => Rules = StartingRules;

    /// <summary>DV817: adds the temperatures changed since <see cref="Set"/> (UrcTunables' hash contributor); nothing at the starting ones.</summary>
    internal void HashLive(ref StateHasher h)
    {
        for (int i = 0; i < Rules.Count; i++)
        {
            if (Rules[i].Boils != StartingRules[i].Boils)
            {
                h.Add(i);
                h.Add(Rules[i].Boils ?? -1f);
            }
        }
    }

    /// <summary>A <c>BOIL_VESSEL</c> path: a cup type (its subtypes included); null with <paramref name="error"/> otherwise.</summary>
    public static Type ParseVessel(string path, out string error)
    {
        Type type = DmTypes.FromPath((path ?? "").Trim());
        error = type != null && DmTypes.IsSubtypeOrSame(type, typeof(obj_item_reagent_containers_cup)) ? null : $"'{path}' is not a cup type (/obj/item/reagent_containers/cup or below)";
        return error == null ? type : null;
    }
}
