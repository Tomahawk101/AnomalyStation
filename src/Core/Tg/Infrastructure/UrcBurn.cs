// Anomaly Station code, not a translation of tg: floor puddles and open drinks that burn, releasing the energy of their fuel (DV819).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_component_urc_burning))]

namespace Anomaly.Core.Tg;

public static class UrcBurn
{
    /// <summary>tg's hotspot's default volume (LINDA_fire.dm:85): the most a burning puddle's flame samples.</summary>
    public const float HotspotVolume = 125;

    /// <summary>The oxygen tg's hotspot needs on its tile (LINDA_fire.dm, INSUFFICIENT); a burn never leaves less.</summary>
    public const float MinimumOxygen = 0.5f;

    /// <summary>
    /// DV819: whether <paramref name="holder"/> can burn. Each reagent's tg <c>burn</c> runs first, as tg's burner does
    /// (chemistry/items.dm:274), and may set its <c>burning_temperature</c>. A reagent can burn when that is at least
    /// FIRE_MINIMUM_TEMPERATURE_TO_EXIST, it is not a soup, it has an energy class, and, for an alcohol, the holder's strength
    /// (the sum of max(0, boozepwr) times units, over all units) is at least <c>burn.alcohol_threshold</c>. Fills <paramref name="burning"/>
    /// and returns their mean burning temperature in <paramref name="heat"/>.
    /// </summary>
    public static bool CanBurn(datum_reagents holder, out float heat, List<datum_reagent> burning)
    {
        burning.Clear();
        heat = 0;
        var reagents = Dm.each_cast<datum_reagent>(holder.reagent_list).ToArray();
        // DEVIATION(DV838): firefighting foam dilutes a mix as more water than its units.
        float foam = Dm.num(holder.get_reagent_amount(typeof(datum_reagent_firefighting_foam)));
        float strength = holder.total_volume > 0
            ? reagents.OfType<datum_reagent_consumable_ethanol>().Sum(r => Math.Max(0, r.boozepwr) * Dm.num(r.volume))
                / (holder.total_volume + foam * (UrcTunables.FoamWaterEquivalent.Value - 1))
            : 0;
        foreach (var reagent in reagents)
        {
            Waiting.NoSleep(reagent.burn(holder));
            if (reagent.burning_temperature == null || Dm.num(reagent.burning_temperature) < FIRE_MINIMUM_TEMPERATURE_TO_EXIST
                || reagent is datum_reagent_consumable_nutriment_soup
                || reagent is datum_reagent_consumable_ethanol && strength < UrcTunables.BurnAlcoholThreshold.Value
                || Energy.Of(reagent) == null)
                continue;
            burning.Add(reagent);
            heat += Dm.num(reagent.burning_temperature);
        }
        heat = burning.Count > 0 ? heat / burning.Count : 0;
        return burning.Count > 0;
    }

    /// <summary>What one unit of a burning reagent releases (J) and uses or makes (mol).</summary>
    public readonly record struct Yield(float Joules, float Oxygen, float CarbonDioxide, float WaterVapor);

    /// <summary>
    /// DV819: the energy class table. Real-world lower heating values per unit (1 u = 0.901 mL, URC's 1/20 mol of water), times
    /// <c>burn.energy_multiplier</c>; liquid plasma burns as tg's own plasma fire and is not multiplied. The products are
    /// stoichiometry, the matter ledger, so they are fixed.
    /// </summary>
    public static class Energy
    {
        /// <summary>Water's heat of vaporization, 40.7 kJ/mol (CRC Handbook), spent boiling a drink's water share away.</summary>
        private const float WaterVaporizationKjPerMole = 40.7f;

        /// <summary>Ethanol per unit of strength 100 (NIST WebBook, 1235 kJ/mol LHV at 0.789 g/mL): O2 used, CO2 and water made.</summary>
        private const float EthanolO2 = 0.0463f, EthanolCo2 = 0.0309f, EthanolH2O = 0.0463f;

        public static Yield? Of(datum_reagent reagent)
        {
            float multiplier = UrcTunables.BurnEnergyMultiplier.Value;
            return reagent switch
            {
                // tg's plasma fire: FIRE_PLASMA_ENERGY_RELEASED a mole (__DEFINES/reactions.dm:57), 1 mol a unit as it boils
                // (toxin_reagents.dm:139); 1.4 O2 per mole and its CO2 and water share (reactions.dm:49, 233-234).
                datum_reagent_toxin_plasma => new(FIRE_PLASMA_ENERGY_RELEASED, 1.4f, 0.75f, 0.25f),
                // Mineral oil as CH2, about 42 MJ/kg at 0.88 g/mL (Engineering ToolBox).
                datum_reagent_fuel_oil => new(UrcTunables.BurnEnergyOil.Value * multiplier * 1000, 0.0848f, 0.0565f, 0.0565f),
                // Welding fuel as kerosene, CH2, about 43 MJ/kg at 0.80 g/mL (Engineering ToolBox).
                datum_reagent_fuel => new(UrcTunables.BurnEnergyFuel.Value * multiplier * 1000, 0.0771f, 0.0514f, 0.0514f),
                // No real-world analogue: ethanol's numbers.
                datum_reagent_pyrosium => new(UrcTunables.BurnEnergyPyrosium.Value * multiplier * 1000, EthanolO2, EthanolCo2, EthanolH2O),
                // An alcohol is its strength's share of ethanol; the rest is water that boils away (1/20 mol a unit).
                datum_reagent_consumable_ethanol alcohol => Alcohol(clamp(alcohol.boozepwr / 100, 0, 1), multiplier),
                _ => null,
            };
        }

        private static Yield Alcohol(float share, float multiplier)
        {
            float water = 1 / FloorPuddle.UnitsPerMole;
            float joules = (share * UrcTunables.BurnEnergyAlcohol.Value - (1 - share) * WaterVaporizationKjPerMole * water) * multiplier * 1000;
            return new(joules, share * EthanolO2, share * EthanolCo2, share * EthanolH2O + (1 - share) * water);
        }
    }

    /// <summary>
    /// DV819: <paramref name="units"/> of liquid at <paramref name="liquidTemperature"/> share their heat (tg's 200 J/K a unit)
    /// fully with <paramref name="air"/> before they burn, so the heat the liquid stored goes to the air.
    /// </summary>
    public static void ReleaseStoredHeat(datum_gas_mixture air, float units, float liquidTemperature)
    {
        float liquid = SPECIFIC_HEAT_DEFAULT * units, gas = Dm.num(air.heat_capacity());
        if (liquid + gas > 0)
            air.temperature = (liquid * liquidTemperature + gas * air.temperature) / (liquid + gas);
    }

    /// <summary>
    /// DV819: the volume of a hotspot at <paramref name="flame"/> whose active-mode sample (its share of <paramref name="air"/>
    /// set to its temperature, LINDA_fire.dm:193-198) injects exactly <paramref name="energy"/>, at most tg's 125 L.
    /// </summary>
    public static float FlameVolume(float energy, datum_gas_mixture air, float flame)
        => clamp(Dm.num(air.volume) * energy / (Dm.num(air.heat_capacity()) * (flame - air.temperature)), 0, HotspotVolume);

    /// <summary>
    /// DV819: lights <paramref name="container"/>, a floor puddle or an open drink, when it can burn and is not burning. With a
    /// <paramref name="tool"/>, only one whose <c>ignition_effect</c> gives a message lights it, and that message shows as tg's
    /// fireplace shows it (fireplace.dm:55-57). Returns whether it lit.
    /// </summary>
    public static async DmTask<bool> TryLight(atom container, mob user, obj_item tool)
    {
        if (container.GetComponent(typeof(datum_component_urc_burning)) != null || container.reagents is not datum_reagents holder
            || container is obj_item_reagent_containers_cup cup && !IsOpenDrink(cup) || !CanBurn(holder, out _, []))
            return false;
        if (tool != null)
        {
            object message = await tool.ignition_effect(container, user);
            if (!Dm.truthy(message))
                return false;
            container.visible_message(message);
            log_combat(user, container, Dm.text("used [] to ignite", tool));
        }
        await container.AddComponent(typeof(datum_component_urc_burning));
        return true;
    }

    /// <summary>DV819: a cup that burns: a drink (<see cref="DrinkContainers.IsDrink"/>), open and not sealed.</summary>
    public static bool IsOpenDrink(obj_item_reagent_containers_cup cup)
        => DrinkContainers.IsDrink(cup) && Dm.truthy(cup.is_open_container()) && !Dm.truthy(Dm.bitand(((datum_reagents)cup.reagents).flags, SEALED_CONTAINER));
}

// DEVIATION(DV819): a burning puddle, open drink or fuel pool burns its fuel by its energy (DV827 for the pool).
/// <summary>
/// A burning puddle or open drink. Each SSobj tick it burns tg's burner amount times burn.rate_multiplier, releases that fuel's
/// energy into its tile's air with oxygen used and CO2 and water vapor made, and a puddle keeps a hotspot sized to carry that
/// energy and lights the puddles beside it. Water or foam on a puddle's tile, or an extinguisher, puts it out. DV827: tg's fuel
/// pool burns the same way, as a floor liquid; going out clears its burning flag, and an empty pool is deleted.
/// </summary>
[DmPath("/datum/component/urc_burning")]
public partial class datum_component_urc_burning : datum_component
{
    private readonly List<datum_reagent> _burning = [];

    public override async DmTask<object> Initialize(params object[] __extra)
    {
        // DV839: a powder pile burns as a puddle does.
        if (parent is not (obj_effect_decal_cleanable_mixed_spill or obj_effect_decal_cleanable_powder_pile or obj_effect_decal_cleanable_fuel_pool or obj_item_reagent_containers_cup))
            return COMPONENT_INCOMPATIBLE;
        START_PROCESSING(SSobj, this);
        return null;
    }

    public override object Destroy(float? force = null)
    {
        STOP_PROCESSING(SSobj, this);
        var pool = parent as obj_effect_decal_cleanable_fuel_pool;
        if (pool != null)
            pool.burning = FALSE;
        object dot = base.Destroy(force);
        // after the component has left the pool, so the pool's own Destroy does not delete it again
        if (pool != null && !QDELETED(pool) && !(((datum_reagents)pool.reagents).total_volume > 0))
            qdel(pool);
        return dot;
    }

    public override async DmTask RegisterWithParent()
    {
        RegisterSignal(parent, COMSIG_ATOM_ITEM_INTERACTION, nameof(on_item_interaction));
        if (parent is obj_effect_decal_cleanable { loc: turf floor })
            RegisterSignal(floor, COMSIG_ATOM_EXPOSE_REAGENTS, nameof(on_tile_exposed));
        else
            ((atom)parent).add_overlay(GLOB.fire_overlay);
    }

    public override async DmTask UnregisterFromParent(params object[] __extra)
    {
        UnregisterSignal(parent, COMSIG_ATOM_ITEM_INTERACTION);
        if (parent is obj_effect_decal_cleanable { loc: turf floor })
            UnregisterSignal(floor, COMSIG_ATOM_EXPOSE_REAGENTS);
        else
            ((atom)parent).cut_overlay(GLOB.fire_overlay);
    }

    /// <summary>Water (or a subtype) or firefighting foam reaching the puddle's tile puts it out.</summary>
    [SignalHandler]
    public void on_tile_exposed(atom source = null, DmList reagents = null, datum_reagents source_reagents = null, object methods = null, object show_message = null)
    {
        if (Dm.each<object>(reagents).Any(r => r is datum_reagent_water or datum_reagent_firefighting_foam))
            qdel(this);
    }

    /// <summary>An extinguisher with its safety off, used on it, puts it out; tg's held-flame element still cools it.</summary>
    [SignalHandler]
    public object on_item_interaction(atom source = null, mob_living user = null, obj_item tool = null, DmList modifiers = null)
    {
        if (tool is obj_item_extinguisher extinguisher && !Dm.truthy(extinguisher.safety))
            qdel(this);
        return NONE;
    }

    public override object process(object seconds_per_tick = null, params object[] __extra)
    {
        var container = (atom)parent;
        var holder = (datum_reagents)container.reagents;
        bool puddle = container is obj_effect_decal_cleanable;
        if (container is obj_item_reagent_containers_cup cup && !UrcBurn.IsOpenDrink(cup)
            || get_turf(container) is not turf_open { air: datum_gas_mixture air } floor
            || Dm.num(air.moles[typeof(datum_gas_oxygen)]) < UrcBurn.MinimumOxygen
            || !UrcBurn.CanBurn(holder, out float flame, _burning))
        {
            qdel(this);
            return null;
        }
        float rate = UrcTunables.BurnRateMultiplier.Value;
        var burns = _burning.Select(r => (r.type, units: Math.Min(r.burning_volume * rate, Dm.num(r.volume)), yield: UrcBurn.Energy.Of(r).Value)).ToList();
        float oxygenUse = burns.Sum(b => b.units * b.yield.Oxygen);
        float oxygenLeft = Dm.num(air.moles[typeof(datum_gas_oxygen)]) - UrcBurn.MinimumOxygen;
        if (oxygenUse > oxygenLeft)
            burns = burns.Select(b => b with { units = b.units * oxygenLeft / oxygenUse }).ToList();
        // DV827: a fuel pool never takes heat from the air (no DV803), so it has no stored heat to give back; a puddle and a pile (DV839) do.
        if (container is obj_effect_decal_cleanable_mixed_spill or obj_effect_decal_cleanable_powder_pile)
            UrcBurn.ReleaseStoredHeat(air, burns.Sum(b => b.units), holder.chem_temp);
        foreach (var (type, units, _) in burns)
            Waiting.NoSleep(holder.remove_reagent(type, units));
        float energy = burns.Sum(b => b.units * b.yield.Joules), direct = energy;
        if (puddle)
        {
            float temperature = air.temperature, capacity = Dm.num(air.heat_capacity());
            if (floor.active_hotspot == null && temperature < flame)
            {
                float volume = UrcBurn.FlameVolume(energy, air, flame);
                Dm.@new(container is obj_effect_decal_cleanable_fuel_pool pool ? pool.hotspot_type : typeof(obj_effect_hotspot), floor, volume, flame);
                direct = energy - volume * capacity * (flame - temperature) / Dm.num(air.volume);
            }
            _addtimer(Dm.@new<datum_callback>(this, nameof(ignite_others)), 0.5f * SECONDS);
        }
        else
            ((obj_item)container).open_flame();
        float oldCapacity = Dm.num(air.heat_capacity()), before = air.temperature;
        Dm.remove_at(air.moles, typeof(datum_gas_oxygen), burns.Sum(b => b.units * b.yield.Oxygen));
        Dm.append_at(air.moles, typeof(datum_gas_carbon_dioxide), burns.Sum(b => b.units * b.yield.CarbonDioxide));
        Dm.append_at(air.moles, typeof(datum_gas_water_vapor), burns.Sum(b => b.units * b.yield.WaterVapor));
        float newCapacity = Dm.num(air.heat_capacity());
        if (newCapacity > MINIMUM_HEAT_CAPACITY)
            air.temperature = (before * oldCapacity + direct) / newCapacity;
        floor.air_update_turf(FALSE, FALSE);
        return null;
    }

    /// <summary>
    /// Lights the puddles, powder piles (DV839) and fuel pools beside a burning puddle, as tg's fuel pool lights its neighbours (fuel.dm:69-77); a
    /// burning pool runs that tg proc itself, which DV827 extends to puddles.
    /// </summary>
    public void ignite_others()
    {
        if (QDELETED(this) || get_turf((atom)parent) is not turf here)
            return;
        if (parent is obj_effect_decal_cleanable_fuel_pool burningPool)
        {
            burningPool.ignite_others();
            return;
        }
        foreach (var other in Dm.each<obj_effect_decal_cleanable_mixed_spill>(range(1, here)))
            Waiting.Detach(UrcBurn.TryLight(other, null, null));
        foreach (var pile in Dm.each<obj_effect_decal_cleanable_powder_pile>(range(1, here)))
            Waiting.Detach(UrcBurn.TryLight(pile, null, null));
        foreach (var pool in Dm.each<obj_effect_decal_cleanable_fuel_pool>(range(1, here)))
            pool.ignite();
    }
}
