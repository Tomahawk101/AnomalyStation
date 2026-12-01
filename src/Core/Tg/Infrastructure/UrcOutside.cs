// Anomaly Station code, not a translation of tg: reagents fade off floors open to space or outdoors (DV846).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_urc_outside))]

namespace Anomaly.Core.Tg;

/// <summary>
/// DV846: floor holders (puddles, powder piles, fuel pools, solids' decals, blood splatters) fade by a half-life where their floor
/// is open to space or outdoors. At or below <c>outside.vacuum_kpa</c> every reagent fades at <c>outside.fade_half_life</c> and
/// vanishes with no gas. On an outdoor area's floor with air, only gas-capable reagents fade, at <c>outside.planet_half_life</c>,
/// into the tile's air; the rest stay until cleaned, as tg. On a station area's floor at or below the threshold (spaced), gas-capable
/// reagents leave into the tile's air at <c>outside.spaced_half_life</c> and the rest fade as in vacuum. Nothing fades while reagent
/// weather falls on the area.
/// </summary>
public static class UrcOutside
{
    public enum Exposure { None, Vacuum, Spaced, Outdoors }

    private static datum_urc_outside Controller => World.Current.GetExtension(static _ => Dm.@new<datum_urc_outside>());

    /// <summary>Adds <paramref name="decal"/> to the holders the fade walks; it leaves when it is deleted.</summary>
    public static void Watch(obj_effect_decal_cleanable decal) => Controller.watch(decal);

    /// <summary>One fade tick of <paramref name="seconds"/> over every watched holder.</summary>
    public static async DmTask FadeAll(float seconds) => await Controller.fade_all(seconds);

    /// <summary>The watched holders' count.</summary>
    public static int Watched => Controller.Count;

    /// <summary>How <paramref name="tile"/> fades: a solid floor with no reagent weather over it, spaced in a station area, at or below the vacuum threshold elsewhere, or outdoors.</summary>
    public static Exposure Fades(turf tile)
    {
        // Cheapest checks first: an indoor pressurised floor, the common case, costs one pressure read and one area lookup.
        if (tile is not turf_open floor || isgroundlessturf(floor))
            return Exposure.None;
        bool vacuum = Pressure(floor) <= UrcTunables.OutsideVacuumKpa.Value;
        if (get_area(floor) is not area here || !vacuum && !Dm.truthy(here.outdoors) || IsRainingOn(here))
            return Exposure.None;
        return !vacuum ? Exposure.Outdoors : here is area_station ? Exposure.Spaced : Exposure.Vacuum;
    }

    /// <summary>A station area's floor at or below <c>outside.vacuum_kpa</c>: what leaves it as gas goes into its air, which a breach carries off.</summary>
    public static bool IsSpacedStation(turf_open floor) => Pressure(floor) <= UrcTunables.OutsideVacuumKpa.Value && get_area(floor) is area_station;

    /// <summary>Whether a weather with a reagent is past its start-up and before its end over <paramref name="where"/>.</summary>
    public static bool IsRainingOn(area where)
        => SSweather?.processing is DmList active && Dm.each_cast<datum_weather>(active).Any(weather =>
            weather.weather_reagent != null && weather.stage >= MAIN_STAGE && weather.stage < END_STAGE && Dm.@in(where, weather.impacted_areas));

    public static float Pressure(turf_open floor) => floor.air is datum_gas_mixture air ? Dm.num(air.return_pressure()) : 0;

    /// <summary>The share of what boils or dries on <paramref name="floor"/> that becomes gas: its pressure's share of <c>outside.vacuum_kpa</c>, at most 1; all of it on a spaced station floor.</summary>
    public static float GasShare(turf_open floor)
    {
        float pressure = Pressure(floor), vacuum = UrcTunables.OutsideVacuumKpa.Value;
        return pressure >= vacuum || IsSpacedStation(floor) ? 1 : pressure / vacuum;
    }

    /// <summary>The gas <paramref name="reagent"/> leaves a floor as: its boil rule's, or tg's own gas reagents' at 1/20 mol a unit; null for none.</summary>
    public static (string Gas, float MolesPerUnit)? GasOf(datum_reagent reagent)
    {
        if (BoilTable.Current.Rules.FirstOrDefault(rule => rule.Reagent == reagent.GetType()) is { } boils)
            return (boils.Gas, boils.MolesPerUnit);
        string gas = reagent switch
        {
            datum_reagent_oxygen => GAS_O2,
            datum_reagent_nitrogen => GAS_N2,
            datum_reagent_carbondioxide => GAS_CO2,
            datum_reagent_nitrous_oxide => GAS_N2O,
            _ => null,
        };
        return gas == null ? null : (gas, 1 / FloorPuddle.UnitsPerMole);
    }

    /// <summary>
    /// Fades <paramref name="decal"/> for <paramref name="seconds"/> by its tile's exposure. A reagent left under a hundredth goes
    /// whole. A fuel pool or solid decal faded empty is deleted, as tg deletes a decal scooped empty (cleanable.dm:116).
    /// </summary>
    public static async DmTask Fade(obj_effect_decal_cleanable decal, float seconds)
    {
        if (QDELETED(decal) || decal.loc is not turf_open floor)
            return;
        // Blood fades only at or below the vacuum threshold, so a splatter above it is done after one pressure read.
        if (decal is obj_effect_decal_cleanable_blood && Pressure(floor) > UrcTunables.OutsideVacuumKpa.Value)
            return;
        var exposure = Fades(floor);
        if (exposure == Exposure.None)
            return;
        float Share(float halfLife) => halfLife > 0 ? 1 - (float)Math.Pow(0.5, seconds / halfLife) : 0;
        // The share that vanishes (all reagents in vacuum; on a spaced station floor those that form no gas) and the share that leaves into the air.
        float vanish = exposure == Exposure.Outdoors ? 0 : Share(UrcTunables.OutsideFadeHalfLife.Value);
        float toAir = Share(exposure switch
        {
            Exposure.Spaced => UrcTunables.OutsideSpacedHalfLife.Value,
            Exposure.Outdoors => UrcTunables.OutsidePlanetHalfLife.Value,
            _ => 0,
        });
        if (decal is obj_effect_decal_cleanable_blood splatter)
        {
            // Blood forms no gas: it fades only in vacuum, a spaced station floor's included.
            if (vanish > 0)
                await FadeSplatter(splatter, vanish);
            return;
        }
        if (decal.reagents is not datum_reagents holder || holder.total_volume <= 0)
            return;
        float temperature = holder.chem_temp;
        foreach (var reagent in Dm.each_cast<datum_reagent>(holder.reagent_list).ToArray())
        {
            var gasOf = GasOf(reagent);
            bool toGas = exposure != Exposure.Vacuum && (reagent is datum_reagent_water_salt || gasOf != null);
            float share = toGas ? toAir : vanish, units = Dm.num(reagent.volume), gone = units * share;
            if (share <= 0)
                continue;
            if (units - gone < CHEMICAL_VOLUME_ROUNDING)
                gone = units;
            if (!toGas)
                await holder.remove_reagent(reagent.type, gone);
            else if (reagent is datum_reagent_water_salt)
                await FloorPuddle.SplitBrine(holder, gone, floor, temperature); // its water as vapor, half its units left as salt (DV841)
            else if (gasOf is var (gas, molesPerUnit))
            {
                await holder.remove_reagent(reagent.type, gone);
                floor.atmos_spawn_air(Dm.text("[]=[];[]", gas, gone * molesPerUnit, TURF_TEMPERATURE(temperature)));
            }
        }
        if (holder.total_volume <= 0 && decal is not (obj_effect_decal_cleanable_mixed_spill or obj_effect_decal_cleanable_powder_pile) && !QDELETED(decal))
            qdel(decal);
    }

    /// <summary>The real-blood part and the look-only part each lose <paramref name="share"/>, as DV829's drying takes both; the backed units leave its holder.</summary>
    private static async DmTask FadeSplatter(obj_effect_decal_cleanable_blood splatter, float share)
    {
        float unbacked = min(splatter.dm_unbacked, splatter.bloodiness), backed = splatter.bloodiness - unbacked;
        if (Dm.truthy(splatter.dried) || backed <= 0)
            return;
        float backedLoss = backed * share, lookLoss = unbacked * share;
        if ((backed - backedLoss) * BLOOD_TO_UNITS_MULTIPLIER < CHEMICAL_VOLUME_ROUNDING)
            (backedLoss, lookLoss) = (backed, unbacked);
        if (splatter.reagents is datum_reagents holder)
            await holder.remove_all(backedLoss * BLOOD_TO_UNITS_MULTIPLIER);
        splatter.dm_unbacked = unbacked - lookLoss;
        await splatter.adjust_bloodiness(-(backedLoss + lookLoss), ignore_timer: TRUE);
    }
}

/// <summary>DV846: the world's fade controller: the watched floor holders and the fade tick's timer, armed while any is watched.</summary>
[DmPath("/datum/urc_outside")]
public partial class datum_urc_outside : datum
{
    private readonly HashSet<obj_effect_decal_cleanable> watched = [];

    /// <summary>The seconds the pending fade tick waits; 0 while none is pending.</summary>
    private float armed;

    public int Count => watched.Count;

    public void watch(obj_effect_decal_cleanable decal)
    {
        if (QDELETED(decal) || !watched.Add(decal))
            return;
        RegisterSignal(decal, COMSIG_QDELETING, nameof(on_watched_deleted));
        if (armed == 0)
            arm();
    }

    [SignalHandler]
    public void on_watched_deleted(obj_effect_decal_cleanable decal = null) => watched.Remove(decal);

    private void arm()
    {
        armed = UrcTunables.OutsideFadeTickSeconds.Value;
        _addtimer(Dm.@new<datum_callback>(this, nameof(tick)), armed * SECONDS);
    }

    public async DmTask tick()
    {
        float seconds = armed;
        armed = 0;
        await fade_all(seconds);
        if (watched.Count > 0)
            arm();
    }

    public async DmTask fade_all(float seconds)
    {
        foreach (var decal in watched.ToArray())
        {
            // A dried splatter holds no units again; new blood lies beside it (blood.dm:146).
            if (decal is obj_effect_decal_cleanable_blood { dried: var dried } && Dm.truthy(dried))
            {
                UnregisterSignal(decal, COMSIG_QDELETING);
                watched.Remove(decal);
                continue;
            }
            await UrcOutside.Fade(decal, seconds);
        }
    }
}
