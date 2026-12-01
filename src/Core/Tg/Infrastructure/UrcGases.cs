// Anomaly Station code, not a translation of tg: the chlorine and fluorine gases of DV843, breathed in or taken through bare skin as their reagents.
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_gas_chlorine))]
[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_gas_fluorine))]

namespace Anomaly.Core.Tg;

// DEVIATION(DV843): chlorine gas, which tg does not have. Its specific heat is the real Cl2's (about 34 J/mol K) scaled by tg's oxygen ratio (20 against 29).
[DmPath("/datum/gas/chlorine")]
public partial class datum_gas_chlorine : datum_gas
{
    public datum_gas_chlorine()
    {
        id = UrcGases.GAS_URC_CHLORINE;
        specific_heat = 23;
        name = "Chlorine";
        rarity = 1;
        desc = "A pale yellow, choking gas. It burns the skin and the lungs.";
        primary_color = "#FFFB89";
    }
}

// DEVIATION(DV843): fluorine gas, which tg does not have. Its specific heat is the real F2's (about 31 J/mol K) scaled as chlorine's.
[DmPath("/datum/gas/fluorine")]
public partial class datum_gas_fluorine : datum_gas
{
    public datum_gas_fluorine()
    {
        id = UrcGases.GAS_URC_FLUORINE;
        specific_heat = 21;
        name = "Fluorine";
        rarity = 1;
        desc = "A pale, violently reactive gas. Poisonous to breathe or touch.";
        primary_color = COLOR_GRAY;
    }
}

public partial class obj_item_organ_lungs
{
    // DEVIATION(DV843): breathed chlorine or fluorine becomes its reagent in the body, as tg's lungs turn freon and healium into theirs.
    public virtual async DmTask urc_breathe_chlorine(mob_living_carbon breather = null, datum_gas_mixture breath = null, object pp = null, object old_pp = null) =>
        await urc_breathe_halogen(breather, breath, pp, typeof(datum_gas_chlorine), typeof(datum_reagent_chlorine));

    public virtual async DmTask urc_breathe_fluorine(mob_living_carbon breather = null, datum_gas_mixture breath = null, object pp = null, object old_pp = null) =>
        await urc_breathe_halogen(breather, breath, pp, typeof(datum_gas_fluorine), typeof(datum_reagent_fluorine));

    /// <summary>
    /// <c>halogen.breath_units_per_kpa</c> units a breath for each kPa, taken first from the breath (inhale it, exhale nothing,
    /// as freon) and the rest from the breather's air, never more than both hold.
    /// </summary>
    private async DmTask urc_breathe_halogen(mob_living_carbon breather, datum_gas_mixture breath, object pp, Type gas, Type reagent)
    {
        if (Dm.num(pp) < UrcTunables.HalogenMinKpa.Value)
            return;
        datum_gas_mixture air = breather.loc == null ? null : await breather.loc.return_air() as datum_gas_mixture;
        float held = Dm.num(breath.moles[gas]) + (air == null ? 0 : Dm.num(air.moles[gas]));
        float units = await UrcGases.AddReagent(breather, reagent, min(Dm.num(pp) * UrcTunables.HalogenBreathUnitsPerKpa.Value, held * FloorPuddle.UnitsPerMole));
        float rest = units / FloorPuddle.UnitsPerMole - Dm.num(breathe_gas_volume(breath, gas, volume: units / FloorPuddle.UnitsPerMole));
        if (rest > 0)
            UrcGases.Take(breather, air, gas, rest);
    }
}

/// <summary>
/// DV843: chlorine and fluorine as gases. Their reagents boil into them (<see cref="BoilTable.DefaultRules"/>); breathed in
/// (the lungs' <c>urc_breathe_*</c>) or on uncovered skin (<see cref="Contact"/>) the gas becomes the reagent in the body, at
/// 1/20 mol a unit, which then acts as tg's does there.
/// </summary>
public static class UrcGases
{
    public const string GAS_URC_CHLORINE = "chlorine";
    public const string GAS_URC_FLUORINE = "fluorine";

    /// <summary>The port's gas types, which tg's count of its own (<c>GAS_TYPE_COUNT</c>) leaves out.</summary>
    public const int GasTypeCount = 2;

    private static readonly (Type Gas, Type Reagent)[] Halogens =
    [
        (typeof(datum_gas_chlorine), typeof(datum_reagent_chlorine)),
        (typeof(datum_gas_fluorine), typeof(datum_reagent_fluorine)),
    ];

    /// <summary>
    /// Each 2 s <c>Life</c> tick: every halogen at <c>halogen.min_kpa</c> or more in <paramref name="environment"/> enters
    /// through uncovered skin, <c>halogen.skin_units_per_kpa</c> units for each kPa, less tg's whole-body touch protection (the
    /// bio armor that <c>expose_reagents</c> reads, living_defense.dm:701). Breathing does not matter.
    /// </summary>
    public static async DmTask Contact(mob_living_carbon mob, datum_gas_mixture environment, object seconds_per_tick)
    {
        foreach ((Type gas, Type reagent) in Halogens)
        {
            float moles = Dm.num(environment.moles[gas]);
            float pp = moles * R_IDEAL_GAS_EQUATION * Dm.num(environment.temperature) / Dm.num(environment.volume);
            if (moles <= 0 || pp < UrcTunables.HalogenMinKpa.Value)
                continue;
            float protection = Dm.num(mob.getarmor(null, BIO)) * 0.01f;
            float units = pp * UrcTunables.HalogenSkinUnitsPerKpa.Value * max(1 - protection, 0) * Dm.num(seconds_per_tick) / 2;
            Take(mob, environment, gas, await AddReagent(mob, reagent, min(units, moles * FloorPuddle.UnitsPerMole)) / FloorPuddle.UnitsPerMole);
        }
    }

    /// <summary>Adds up to <paramref name="units"/> of <paramref name="reagent"/> to the mob; the units it took.</summary>
    internal static async DmTask<float> AddReagent(mob_living_carbon mob, Type reagent, float units) =>
        units >= CHEMICAL_QUANTISATION_LEVEL ? max(Dm.num(await ((datum_reagents)mob.reagents).add_reagent(reagent, units)), 0) : 0;

    /// <summary>Takes <paramref name="moles"/> of <paramref name="gas"/> (never more than it holds) from the mob's air.</summary>
    internal static void Take(mob_living_carbon mob, datum_gas_mixture air, Type gas, float moles)
    {
        if (air == null || moles <= 0)
            return;
        Dm.remove_at(air.moles, gas, min(moles, Dm.num(air.moles[gas])));
        mob.loc.air_update_turf(FALSE, FALSE);
    }
}
