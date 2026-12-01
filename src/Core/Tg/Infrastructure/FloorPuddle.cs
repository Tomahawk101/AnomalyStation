// Anomaly Station code, not a translation of tg: finite floor puddles (DV798).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.obj_effect_decal_cleanable_mixed_spill))]
[assembly: DmPortType(typeof(Anomaly.Core.Tg.obj_structure_fluff_shower_drain_custodial))]

namespace Anomaly.Core.Tg;

// DEVIATION(DV798): in tg a splash exposes the tile and then clears the reagents (reagent_containers.dm:146-176), and nothing
// holds liquid on a floor. Here the liquids the puddle admits stay on a solid floor after that exposure, in one finite reagent
// holder per tile (the puddle), so what was poured can be recovered. The exposure itself is tg's, once; the puddle never
// applies a tile effect again, except liquid carpet, which carpets the tiles it spreads to (DV836). A reagent is cleared from
// the landing only for the units tg's own tile effect actually turned into something else there (DV828).
public partial class datum_reagents
{
    /// <summary>
    /// While a thrown spill exposes the mob it hit, the units of each reagent tg's touch exposure put into the mob
    /// (<see cref="FloorPuddle.NoteSoaked"/>); null at any other time (DV798).
    /// </summary>
    public Dictionary<Type, float> dm_soaked;

    /// <summary>
    /// While an exposure that a floor landing follows runs, the units of each reagent tg's tile effect turned into something
    /// else (<see cref="FloorPuddle.NoteSpent"/>); null at any other time (DV828).
    /// </summary>
    public Dictionary<Type, float> dm_spent;

    /// <summary>An endless outside source (a reagent storm's holder): a floor home it fills takes what the exposure carries and removes nothing (DV845).</summary>
    public bool dm_endless;
}

public static class FloorPuddle
{
    /// <summary>The puddle's size, as a mop bucket's (janitor.dm:15): the default of <see cref="UrcTunables.PuddleCapacity"/>.</summary>
    public const float Capacity = 100;

    /// <summary>Units of a liquid in one mole of its gas: the inverse of tg's gas reagents' 1/20 mol a unit (other_reagents.dm:1002).</summary>
    public const float UnitsPerMole = 20;

    /// <summary>
    /// DV810: every rule of the world's <see cref="BoilTable"/> whose temperature <paramref name="holder"/> has reached leaves it at once, in
    /// the shape of tg's plasma boil (toxin_reagents.dm:130-140): its gas at the liquid's temperature joins the air of
    /// <paramref name="from"/>'s tile, then the reagent is deleted. A floor-only rule leaves only when <paramref name="onFloor"/>.
    /// With no open tile with air, nothing happens. <paramref name="thresholdsOnly"/> skips the rules that leave at any temperature.
    /// </summary>
    public static void Boil(datum_reagents holder, atom from, bool onFloor, bool thresholdsOnly = false)
    {
        // DEVIATION(DV846): below outside.vacuum_kpa only the pressure's share of what boils becomes gas and the rest vanishes,
        // except on a spaced station floor, where all of it becomes gas.
        float gasShare = get_turf(from) is turf_open { air: datum_gas_mixture } here ? UrcOutside.GasShare(here) : 1;
        foreach (var (reagent, gas, molesPerUnit, boils, floorOnly) in BoilTable.Current.Rules)
        {
            if ((boils is { } kelvin ? holder.chem_temp < kelvin : thresholdsOnly) || floorOnly && !onFloor)
                continue;
            float units = Dm.num(holder.get_reagent_amount(reagent));
            if (units <= 0 || get_turf(from) is not turf_open { air: datum_gas_mixture } floor)
                continue;
            if (gasShare > 0)
                floor.atmos_spawn_air(Dm.text("[]=[];[]", gas, units * molesPerUnit * gasShare, TURF_TEMPERATURE(holder.chem_temp)));
            Waiting.NoSleep(holder.del_reagent(reagent));
        }
        // DEVIATION(DV841): on a floor, saltwater boils by water's rule, leaving half its units as salt.
        if (onFloor && BoilTable.Current.Rules.FirstOrDefault(rule => rule.Reagent == typeof(datum_reagent_water)) is { } water
            && (water.Boils is { } waterBoils ? holder.chem_temp >= waterBoils : !thresholdsOnly) && get_turf(from) is turf_open { air: datum_gas_mixture } open)
            Waiting.NoSleep(SplitBrine(holder, Dm.num(holder.get_reagent_amount(typeof(datum_reagent_water_salt))), open, holder.chem_temp, gasShare));
    }

    /// <summary>
    /// DV841: <paramref name="units"/> of <paramref name="holder"/>'s saltwater dry or boil off a floor as tg's recipe backwards
    /// (others.dm:910-912): half the units leave as water vapor at <paramref name="temperature"/> into <paramref name="floor"/>'s air,
    /// half stay as salt. DV846: only <paramref name="gasShare"/> of that vapor reaches the air; the rest vanishes.
    /// </summary>
    public static async DmTask SplitBrine(datum_reagents holder, float units, turf_open floor, float temperature, float gasShare = 1)
    {
        units = min(units, Dm.num(holder.get_reagent_amount(typeof(datum_reagent_water_salt))));
        if (units <= 0)
            return;
        await holder.remove_reagent(typeof(datum_reagent_water_salt), units);
        await holder.add_reagent(typeof(datum_reagent_consumable_salt), units / 2, reagtemp: temperature);
        if (gasShare > 0)
            floor.atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_WATER_VAPOR, units / 2 / UnitsPerMole * gasShare, temperature));
    }

    /// <summary>
    /// DV803: <paramref name="holder"/>, a floor puddle's or pile's, takes tg's conduction step with <paramref name="floor"/>'s air
    /// (temperature_share's formula, gas_mixture.dm:445): its temperature and its reagents' heat capacity (specific heat times volume,
    /// properties.dm:71), at tg's OPEN_HEAT_TRANSFER_COEFFICIENT, the air warming or cooling by what the holder loses or gains. Then its
    /// reactions run. temperature_share itself reads the archive LINDA takes as it processes a tile, which on a sleeping tile is stale
    /// (never taken: 2.7 K), so the step uses the air's live state.
    /// </summary>
    public static void ShareHeat(datum_reagents holder, turf_open floor)
    {
        if (floor.air is not datum_gas_mixture air)
            return;
        float heat_capacity = Dm.num(holder.heat_capacity());
        if (heat_capacity <= 0 || abs(Dm.num(air.temperature) - holder.chem_temp) <= MINIMUM_TEMPERATURE_DELTA_TO_CONSIDER)
            return;
        float air_heat_capacity = Dm.num(air.heat_capacity());
        if (air_heat_capacity <= MINIMUM_HEAT_CAPACITY)
            return;
        float heat = CALCULATE_CONDUCTION_ENERGY(OPEN_HEAT_TRANSFER_COEFFICIENT * (Dm.num(air.temperature) - holder.chem_temp), heat_capacity, air_heat_capacity);
        air.temperature = max(Dm.num(air.temperature) - heat / air_heat_capacity, TCMB);
        holder.set_temperature(max(holder.chem_temp + heat / heat_capacity, TCMB));
        floor.air_update_turf(FALSE, FALSE);
        Waiting.Detach(holder.handle_reactions());
    }

    /// <summary>
    /// What leaves a floor holder (<paramref name="owner"/>, a puddle or pile on <paramref name="floor"/>) after a change: a product
    /// that forms gas on a tile goes as that gas through its own expose_turf, as on a splash (DV801); a solid with its own decal goes to
    /// it (DV830; flour and salt stay while the holder has liquid, DV839); what boils off a floor goes as its gas (DV811).
    /// </summary>
    internal static async DmTask Settle(datum_reagents holder, turf floor, atom owner)
    {
        foreach (var product in Dm.each_cast<datum_reagent>(holder.reagent_list).Where(FormsGas).ToArray())
        {
            float volume = Dm.num(product.volume);
            await holder.expose(floor, TOUCH, r_to_expose: Dm.list(Dm.kv(product, volume)));
            await holder.remove_reagent(product.type, volume);
        }
        await ToSolidDecals(holder, floor, dissolving: PowderPile.Liquid(holder) > 0);
        Boil(holder, owner, onFloor: true);
    }

    /// <summary>
    /// DV808: lands water vapor that condenses on <paramref name="tile"/> as water in its floor puddle, made if there is none,
    /// at the air's <paramref name="temperature"/>: as much of <paramref name="moles"/> as the puddle has room for. Returns the
    /// moles that condensed; off a solid floor, all of <paramref name="moles"/>, so the vapor goes as in tg.
    /// </summary>
    public static async DmTask<float> Condense(turf tile, float temperature, float moles)
    {
        if (tile is not turf_open_floor floor || isgroundlessturf(floor))
            return moles;
        float units = min(Room(floor), moles * UnitsPerMole);
        if (units <= 0)
            return 0;
        var puddle = On(floor) ?? Dm.@new<obj_effect_decal_cleanable_mixed_spill>(floor);
        var pool = (datum_reagents)puddle.reagents;
        float before = pool.total_volume;
        await pool.add_reagent(typeof(datum_reagent_water), units, reagtemp: temperature);
        return (pool.total_volume - before) / UnitsPerMole;
    }

    /// <summary>DV808: whether vapor can condense on <paramref name="tile"/>: anywhere but a solid floor whose puddle is full.</summary>
    public static bool HasRoom(turf tile) => tile is not turf_open_floor floor || isgroundlessturf(floor) || Room(floor) > 0;

    /// <summary>The units the floor puddle on <paramref name="floor"/> can still take; a whole puddle's where there is none.</summary>
    private static float Room(turf floor) => On(floor)?.reagents is datum_reagents pool ? pool.maximum_volume - pool.total_volume : UrcTunables.PuddleCapacity.Value;

    /// <summary>DV808: marks the floor puddle on <paramref name="tile"/>, if any, so that the wash condensing vapor performs there spares it; <see cref="EndSparing"/> clears it.</summary>
    public static obj_effect_decal_cleanable_mixed_spill SpareFromWash(turf tile)
    {
        var puddle = tile == null ? null : On(tile);
        if (puddle != null)
            puddle.condensing = true;
        return puddle;
    }

    /// <summary>DV808: clears the mark <see cref="SpareFromWash"/> set on <paramref name="puddle"/>, if any.</summary>
    public static void EndSparing(obj_effect_decal_cleanable_mixed_spill puddle)
    {
        if (puddle != null)
            puddle.condensing = false;
    }

    /// <summary>The reagents whose own expose_turf turns them into gas on a tile (other_reagents.dm:999, 1031, 1680, 1697).</summary>
    public static bool FormsGas(datum_reagent reagent)
        => reagent is datum_reagent_oxygen or datum_reagent_nitrogen or datum_reagent_carbondioxide or datum_reagent_nitrous_oxide;

    /// <summary>The live puddle on <paramref name="floor"/>, or null.</summary>
    public static obj_effect_decal_cleanable_mixed_spill On(turf floor)
        => Dm.each<obj_effect_decal_cleanable_mixed_spill>(floor.contents).FirstOrDefault(puddle => !QDELETED(puddle));

    /// <summary>The working custodial floor drain (DV802) under <paramref name="thing"/>, or null.</summary>
    public static obj_structure_fluff_shower_drain_custodial DrainUnder(atom thing)
        => thing.loc is turf floor
            ? Dm.each<obj_structure_fluff_shower_drain_custodial>(floor.contents).FirstOrDefault(drain => !QDELETED(drain) && Dm.truthy(drain.anchored))
            : null;

    /// <summary>
    /// The floor a thrown or smashed container's spill (tg's splash_reagents) lands on: the floor it hit; under the person or
    /// thing it hit; or, off a wall, the floor the container fell onto.
    /// </summary>
    public static atom SpillFloor(atom container, atom target)
        => target is turf_open floor ? floor : get_turf(ismob(target) ? target : container);

    /// <summary>
    /// Adds to <paramref name="source"/>'s <see cref="datum_reagents.dm_soaked"/>, when a thrown spill is noting it, the
    /// <paramref name="added"/> units of <paramref name="type"/> that tg's touch exposure put into a mob (reagents.dm:137-140):
    /// what the mob's add_reagent returns, which counts the source's units even when tg turns a low-purity reagent into its
    /// inverse inside the mob, so a thrown spill keeps on the floor only the rest.
    /// </summary>
    public static void NoteSoaked(datum_reagents source, Type type, object added)
    {
        if (source.dm_soaked is { } soaked && Dm.num(added) > 0)
            soaked[type] = soaked.GetValueOrDefault(type) + Dm.num(added);
    }

    /// <summary>
    /// Adds to <paramref name="reagent"/>'s holder's <see cref="datum_reagents.dm_spent"/>, when a landing is noting it, the
    /// <paramref name="units"/> tg's tile effect turned into something else (gas, a decal, a coating, a changed floor, a wash),
    /// so that the landing keeps only the rest (DV828). A copy's exposure (smoke, a living foam) has no open ledger.
    /// </summary>
    public static void NoteSpent(datum_reagent reagent, float units)
    {
        if (reagent.holder?.dm_spent is { } spent && units > 0)
            spent[reagent.type] = spent.GetValueOrDefault(reagent.type) + units;
    }

    /// <summary>
    /// Runs <paramref name="source"/>'s exposure <paramref name="expose"/> with its spent ledger open and returns what it noted
    /// (DV828), for the <see cref="KeepOnFloor"/> that follows.
    /// </summary>
    public static async DmTask<Dictionary<Type, float>> NotingSpent(datum_reagents source, Func<DmTask<object>> expose)
    {
        source.dm_spent = [];
        try
        {
            await expose();
            return source.dm_spent;
        }
        finally
        {
            source.dm_spent = null;
        }
    }

    /// <summary>A cup's gulp (_cup.dm:19), the amount one drink from a floor puddle takes.</summary>
    public const float Gulp = 5;

    /// <summary>
    /// DV804: <paramref name="drinker"/> kneels by <paramref name="puddle"/> for two seconds and swallows one gulp, with a
    /// cup's checks (reagent_containers.dm:182 canconsume) and a cup's messages, transfer and sound (_cup.dm:114-170).
    /// </summary>
    public static async DmTask Drink(obj_effect_decal_cleanable_mixed_spill puddle, mob_living_carbon drinker)
    {
        var pool = (datum_reagents)puddle.reagents;
        if (!Dm.truthy(pool.total_volume))
        {
            to_chat(drinker, span_warning(I18n.T("[] is empty!", puddle)));
            return;
        }
        // DEVIATION(DV812): a frozen puddle cannot be drunk.
        if (pool.total_volume - Dm.num(pool.get_reagent_amount(typeof(datum_reagent_consumable_ice))) <= CHEMICAL_VOLUME_ROUNDING)
        {
            to_chat(drinker, span_warning(I18n.T("[] is frozen solid.", puddle)));
            return;
        }
        string covered = Dm.truthy(drinker.is_mouth_covered(ITEM_SLOT_HEAD)) ? "headgear" : Dm.truthy(drinker.is_mouth_covered(ITEM_SLOT_MASK)) ? "mask" : null;
        if (covered != null)
        {
            to_chat(drinker, span_warning(I18n.T("You have to remove your [] first!", covered)));
            return;
        }
        if (Dm.truthy(DOING_INTERACTION_WITH_TARGET(drinker, puddle)))
            return;
        drinker.visible_message(span_notice(I18n.T("[] kneels down to drink from [].", drinker, puddle)), ignored_mobs: Dm.list(drinker));
        to_chat(drinker, span_notice(I18n.T("You kneel down to drink from [].", puddle)));
        if (!Dm.truthy(await do_after(drinker, UrcTunables.PuddleDrinkSeconds.Value * SECONDS, puddle)))
            return;
        if (QDELETED(puddle) || !Dm.truthy(pool.total_volume))
            return;
        drinker.visible_message(span_notice(I18n.T("[] drinks from [].", drinker, puddle)), ignored_mobs: Dm.list(drinker));
        to_chat(drinker, span_notice(I18n.T("You swallow a gulp of [].", puddle)));
        await pool.trans_to(drinker, Gulp, transferred_by: drinker, methods: INGEST);
        playsound(drinker, Dm.resource("sound/items/drink.ogg"), rand(10, 50), TRUE);
    }

    /// <summary>
    /// DV833: <paramref name="user"/>'s Alt-click flick. A whole number of units between the flick tunables (no more than the
    /// puddle holds) leaves it: <see cref="UrcTunables.PuddleFlickSelfShare"/> of them back onto the user by touch, the rest split
    /// evenly over up to <see cref="UrcTunables.PuddleFlickTiles"/> random neighboring tiles that air reaches from the puddle (open
    /// floor or space). On each tile a person other than the user takes the share by touch, as a splash at them would; else it
    /// lands on that floor as a splash does, and onto space it is lost. With no tile to reach, the rest stays in the puddle.
    /// </summary>
    public static async DmTask Flick(obj_effect_decal_cleanable_mixed_spill puddle, mob_living_carbon user)
    {
        var pool = (datum_reagents)puddle.reagents;
        float least = round(UrcTunables.PuddleFlickMinUnits.Value);
        float units = min(rand(least, max(least, round(UrcTunables.PuddleFlickMaxUnits.Value))), pool.total_volume);
        user.changeNext_move(CLICK_CD_MELEE);
        user.visible_message(span_notice(I18n.T("[] flicks [] about.", user, puddle)));
        playsound(puddle, Dm.resource("sound/effects/slosh.ogg"), 25, TRUE);
        if (units <= 0)
            return;
        float self = units * UrcTunables.PuddleFlickSelfShare.Value;
        if (self > 0)
            await pool.trans_to(user, self, transferred_by: user, methods: TOUCH);
        var floor = (turf)puddle.loc;
        var open = Dm.each(GLOB.alldirs).Select(dir => get_step(floor, Dm.num(dir)) as turf)
            .Where(t => t != null && Passable(floor, t) && (isspaceturf(t) || t is turf_open_floor f && !isgroundlessturf(f))).ToList();
        var picked = new List<turf>();
        while (picked.Count < UrcTunables.PuddleFlickTiles.Value && open.Count > 0)
        {
            int at = (int)rand(0, open.Count - 1);
            picked.Add(open[at]);
            open.RemoveAt(at);
        }
        if (picked.Count == 0)
            return;
        float share = (units - self) / picked.Count;
        foreach (turf tile in picked)
        {
            if (share <= CHEMICAL_VOLUME_ROUNDING || QDELETED(puddle))
                return;
            var people = Dm.each<mob_living>(tile.contents).Where(m => m != user).ToList();
            if (people.Count > 0)
            {
                var target = people[(int)rand(0, people.Count - 1)];
                object flicked = pool.get_reagent_log_string();
                target.visible_message(span_danger(I18n.T("[] flicks some of [] at []!", user, puddle, target)));
                await pool.trans_to(target, share, transferred_by: user, methods: TOUCH);
                log_combat(user, target, "flicked", puddle, flicked);
                continue;
            }
            var landing = Dm.@new<datum_reagents>(share + CHEMICAL_VOLUME_ROUNDING);
            await pool.trans_to(landing, share, transferred_by: user);
            var spent = await NotingSpent(landing, () => landing.expose(tile, TOUCH));
            // onto space (no floor to keep it) the share is lost, as a spreading puddle's is; what a full floor has no room for goes back
            if (await KeepOnFloor(tile, landing, user, spent: spent) && landing.total_volume > 0 && !QDELETED(puddle))
                await landing.trans_to(pool, landing.total_volume, transferred_by: user);
            qdel(landing);
        }
    }

    /// <summary>A splash aimed at a puddle lands on its floor, as a splash on the floor would.</summary>
    public static atom SplashTarget(atom target) => target is obj_effect_decal_cleanable_mixed_spill { loc: turf floor } ? floor : target;

    /// <summary>
    /// After tg's exposure of <paramref name="target"/>, keeps what tg's tile effect has not spent of <paramref name="source"/>
    /// on that solid floor. The reagents tg's effect spent are removed, as the caller's clear_reagents would remove them, and so
    /// is <paramref name="absorbed"/>: what a person the spill hit soaked up of each reagent (<see cref="NoteSoaked"/>). The
    /// rest joins the tile's puddle first, so that it mixes and reacts there as one liquid. Whatever is then over the puddle's
    /// 100 units leaves as a proportional share of the mixture and spreads outward (see <see cref="Spread"/>). What no
    /// reachable tile has room for goes back into <paramref name="source"/>. Returns false when the target is not a solid
    /// floor, so the caller clears the container as in tg. <paramref name="spent"/> is the exposure's spent ledger
    /// (<see cref="NotingSpent"/>); without one (the liquid reached the floor without tg's exposure, DV813) nothing is removed
    /// as spent.
    /// </summary>
    public static async DmTask<bool> KeepOnFloor(atom target, datum_reagents source, mob user = null, Dictionary<Type, float> absorbed = null, Dictionary<Type, float> spent = null)
    {
        // TURF-IDENTITY: the exposure may have replaced the floor (liquid carpet, DV836); tg's target names the new turf.
        if (turf.dm_identity(target) is not turf_open_floor floor || isgroundlessturf(floor))
            return false;
        foreach (var (type, amount) in absorbed ?? [])
            await source.remove_reagent(type, amount);
        // DEVIATION(DV811): what boils off a floor leaves as it lands, before it can join the puddle.
        Boil(source, floor, onFloor: true);
        // DEVIATION(DV828): only the units tg's tile effect turned into something else leave the landing.
        foreach (var (type, units) in spent ?? [])
            await source.remove_reagent(type, min(units, Dm.num(source.get_reagent_amount(type))));
        // DEVIATION(DV847): space cleaner under tg's 1 u wash amount is used up in the cleaning
        var cleaner = Dm.each<datum_reagent_space_cleaner>(source.reagent_list).ToArray();
        if (cleaner.Sum(r => Dm.num(r.volume)) is > 0 and < 1)
            foreach (var r in cleaner)
                await source.remove_reagent(r.type, Dm.num(r.volume));
        // DEVIATION(DV827): fuel never joins a puddle; what is still in the landing goes to the tile's pool.
        foreach (var fuel in Dm.each<datum_reagent_fuel>(source.reagent_list).ToArray())
            await UrcFuelPool.Receive(floor, fuel, Dm.num(fuel.volume));
        var puddle = On(floor);
        var here = (datum_reagents)puddle?.reagents;
        await ToSolidDecals(source, floor, dissolving: PowderPile.Liquid(source) + PowderPile.Liquid(here) > 0);
        if (source.total_volume <= 0)
            return true;
        // DEVIATION(DV839): with at least as much liquid as powder on the tile, what lands joins the puddle and a pile there dissolves
        // into it; with less, all of it joins the tile's powder pile, one damp pile, and the puddle stays as it is.
        var pile = PowderPile.On(floor);
        var heap = (datum_reagents)pile?.reagents;
        if (PowderPile.Liquid(source) + PowderPile.Liquid(here) + PowderPile.Liquid(heap) < PowderPile.Powder(source) + PowderPile.Powder(here) + PowderPile.Powder(heap))
        {
            await PowderPile.Receive(floor, source, user);
            return true;
        }
        puddle ??= Dm.@new<obj_effect_decal_cleanable_mixed_spill>(floor);
        var pool = (datum_reagents)puddle.reagents;
        // DEVIATION(DV828): a hundredth's headroom over the rounded totals, so no exact share is clipped on the way in.
        pool.maximum_volume = pool.total_volume + source.total_volume + (heap?.total_volume ?? 0) + CHEMICAL_VOLUME_ROUNDING;
        await source.trans_to(pool, source.total_volume, transferred_by: user);
        if (heap != null && !QDELETED(puddle))
            await puddle.dissolve(pile);
        // DEVIATION(DV801): the pool reacts as the liquid arrives, and a reaction (an explosion) can end the puddle.
        if (QDELETED(puddle))
            return true;
        var reached = await Spread(puddle, source, user);
        // DEVIATION(DV836): liquid carpet carpets each tile it spread to, and the landing tile when no exposure did. Laid after the
        // spread, which keeps the tiles it walks (laying a carpet replaces the turf).
        foreach (var wet in (spent == null ? reached.Prepend(puddle) : reached).Distinct().ToArray())
            await UrcCarpet.FromPuddle(wet);
        if (!QDELETED(puddle))
        {
            pool.maximum_volume = max(UrcTunables.PuddleCapacity.Value, pool.total_volume);
            await puddle.update_puddle();
        }
        return true;
    }

    /// <summary>
    /// DV830: every solid of <paramref name="source"/> with a decal of its own (<see cref="UrcSolids.DecalFor"/>) leaves it for
    /// that decal on <paramref name="floor"/>, whole: what landed without tg's exposure (a vomit, a thrown spill's remainder, rot,
    /// foam) and what a puddle's reaction made. With <paramref name="dissolving"/> (liquid is there), flour and salt stay (DV839).
    /// </summary>
    internal static async DmTask ToSolidDecals(datum_reagents source, turf floor, bool dissolving)
    {
        // DEVIATION(DV830): a solid with its own decal lands in that decal, never in the puddle. DV839: flour and salt in liquid stay.
        foreach (var solid in Dm.each_cast<datum_reagent>(source.reagent_list).Where(r => UrcSolids.DecalFor(r) != null && !(dissolving && PowderPile.Dissolves(r))).ToArray())
            await UrcSolids.Receive(floor, solid, Dm.num(solid.volume));
    }

    /// <summary>
    /// DV815: a gibbed body's bloodstream lands where the body was, as a splash: tg's tile exposure once, then a puddle
    /// (<see cref="KeepOnFloor"/>). Anywhere but a solid floor it stays in the body and goes with the mob, as in tg.
    /// </summary>
    public static async DmTask DropBloodstream(mob_living_carbon body, atom where)
    {
        var holder = (datum_reagents)body.reagents;
        if (where is not turf_open_floor floor || isgroundlessturf(floor) || !(holder?.total_volume > 0))
            return;
        await KeepOnFloor(floor, holder, body, spent: await NotingSpent(holder, () => holder.expose(floor, TOUCH)));
    }

    /// <summary>
    /// Moves the excess of <paramref name="origin"/>'s puddle over 100 units outward, ring by ring (breadth-first), split
    /// evenly over each ring's tiles with room; a tile that fills passes its share on. It goes only where air could pass (no
    /// wall, closed door or window between the tiles). On a solid floor it joins or starts that tile's puddle; onto space it
    /// is lost. It does not fall to the level below. When no reachable tile within <see cref="UrcTunables.PuddleSpreadTiles"/> has room, the
    /// rest goes back into <paramref name="source"/>. Returns the puddles it reached.
    /// </summary>
    private static async DmTask<List<obj_effect_decal_cleanable_mixed_spill>> Spread(obj_effect_decal_cleanable_mixed_spill origin, datum_reagents source, mob user)
    {
        var reached = new List<obj_effect_decal_cleanable_mixed_spill>();
        var pool = (datum_reagents)origin.reagents;
        float excess = pool.total_volume - UrcTunables.PuddleCapacity.Value, tiles = UrcTunables.PuddleSpreadTiles.Value;
        var seen = new HashSet<turf> { (turf)origin.loc };
        var ring = new List<turf> { (turf)origin.loc };
        while (excess > CHEMICAL_VOLUME_ROUNDING && ring.Count > 0 && seen.Count < tiles)
        {
            var next = new List<turf>();
            foreach (turf from in ring)
            {
                foreach (float dir in new[] { NORTH, SOUTH, EAST, WEST })
                {
                    if (get_step(from, dir) is turf to && seen.Count < tiles && seen.Add(to) && Passable(from, to))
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
                    var puddle = On(tile) ?? Dm.@new<obj_effect_decal_cleanable_mixed_spill>(tile);
                    var into = (datum_reagents)puddle.reagents;
                    float room = min(share, into.maximum_volume - into.total_volume);
                    // DEVIATION(DV828): a hundredth's headroom while the share moves, so its exact units are not clipped.
                    into.maximum_volume += CHEMICAL_VOLUME_ROUNDING;
                    float moved = Dm.num(await pool.trans_to(into, room, transferred_by: user));
                    into.maximum_volume = max(UrcTunables.PuddleCapacity.Value, into.total_volume);
                    excess -= moved;
                    reached.Add(puddle);
                    if (!QDELETED(puddle))
                        await puddle.update_puddle();
                    // A tile that took less than its share is full (or its puddle reacted away): the others share the rest.
                    if (moved < share - CHEMICAL_VOLUME_ROUNDING || QDELETED(puddle))
                        open.Remove(tile);
                    if (QDELETED(origin))
                        return reached;
                }
            }
            ring = next.Where(t => t is turf_open_floor f && !isgroundlessturf(f)).ToList();
        }
        if (excess > CHEMICAL_VOLUME_ROUNDING)
            await pool.trans_to(source, excess, transferred_by: user);
        return reached;
    }

    /// <summary>
    /// Whether air could pass between two neighbouring tiles: tg's turf_open/can_atmos_pass (LINDA_system.dm:22) without its
    /// superconductivity bookkeeping. No closed turf, and no object on either tile (a closed door, a window) blocks the way.
    /// </summary>
    internal static bool Passable(turf from, turf to)
    {
        if (Dm.truthy(from.blocks_air) || Dm.truthy(to.blocks_air))
            return false;
        foreach (obj thing in Dm.each<obj>(Dm.add(from.contents, to.contents)))
        {
            if (!Dm.truthy(CANATMOSPASS(thing, thing.loc == from ? to : from, 0)))
                return false;
        }
        return true;
    }
}

// DEVIATION(DV798): the puddle, the port's own cleanable with no tg counterpart. It is washed away like any cleanable.
[DmPath("/obj/effect/decal/cleanable/mixed_spill")]
public partial class obj_effect_decal_cleanable_mixed_spill : obj_effect_decal_cleanable
{
    public obj_effect_decal_cleanable_mixed_spill()
    {
        name = "puddle";
        desc = "A shallow patch of spilled liquid.";
        icon = Dm.resource("icons/effects/blood.dmi"); // tg has no liquid puddle sprite; the splatter is tinted by its contents
        icon_state = "hitsplatter1";
        mouse_opacity = MOUSE_OPACITY_ICON;
    }

    public override object Initialize(object mapload = null, params object[] __extra)
    {
        object dot = base.Initialize(mapload, __extra);
        if (Dm.eq(dot, INITIALIZE_HINT_QDEL))
            return dot;
        // DEVIATION(DV799): DRAWABLE, so tg's syringe draws a sample from the puddle as from any container (syringes.dm:96).
        // DEVIATION(DV801): an ordinary reacting holder, so liquids that meet on the floor react there with tg's recipes.
        create_reagents(UrcTunables.PuddleCapacity.Value, DRAWABLE);
        UrcOutside.Watch(this); // DEVIATION(DV846): it fades on a floor open to space or outdoors
        // DEVIATION(DV807): a hot held item heats the puddle's liquid as it heats a cup's (_cup.dm:46, reagents_item_heatable.dm:14).
        Waiting.NoSleep(AddElement(typeof(datum_element_reagents_item_heatable)));
        RegisterSignal((datum)reagents, COMSIG_REAGENTS_HOLDER_UPDATED, nameof(on_puddle_changed));
        // DEVIATION(DV810): water boils off a puddle at 100 C, as tg's plasma boils off on its holder's temperature signal.
        RegisterSignal((datum)reagents, COMSIG_REAGENTS_TEMP_CHANGE, nameof(on_puddle_temp_change));
        // DEVIATION(DV819): a flame used on a puddle that can burn lights it; the held-flame element above still heats it.
        RegisterSignal(this, COMSIG_ATOM_ITEM_INTERACTION, nameof(on_flame_used));
        START_PROCESSING(SSobj, this);
        if (loc is turf floor)
            RegisterSignal(floor, COMSIG_ATOM_ENTERED, nameof(on_entered));
        return dot;
    }

    public override object Destroy(float? force = null)
    {
        STOP_PROCESSING(SSobj, this);
        if (loc is turf floor)
            UnregisterSignal(floor, COMSIG_ATOM_ENTERED);
        return base.Destroy(force);
    }

    /// <summary>How much of the mix a barefoot or crawling step onto a puddle takes (DV806), a fifth of a gulp: the default of <see cref="UrcTunables.PuddleTouchUnits"/>.</summary>
    public const float Touch = 1;

    // DEVIATION(DV806): a barefoot or crawling step onto a puddle gets some of the mix on the skin, through tg's own touch
    // exposure (trans_to with TOUCH: each reagent's expose_mob and its touch protection decide what that does). Anyone
    // standing in shoes is not touched. tg has no floor liquid to step in; this is how a salt pile (food.dm:44) reacts to
    // someone entering its tile.
    [SignalHandler]
    public void on_entered(datum source = null, atom_movable arrived = null, atom old_loc = null, DmList old_locs = null)
    {
        if (arrived is not mob_living_carbon walker || QDELETED(this))
            return;
        bool barefoot = walker is not mob_living_carbon_human human || human.shoes == null;
        if (!barefoot && !Dm.eq(walker.body_position, LYING_DOWN))
            return;
        Waiting.Detach(touch_hand(walker));
    }

    /// <summary>DV806, DV833: <paramref name="who"/> touches the puddle, a barefoot step or a bare hand: <see cref="UrcTunables.PuddleTouchUnits"/> of the mix by tg's touch exposure.</summary>
    public async DmTask touch_hand(mob_living_carbon who)
    {
        var pool = (datum_reagents)reagents;
        float touch = min(UrcTunables.PuddleTouchUnits.Value, pool.total_volume);
        if (touch > 0)
            await pool.trans_to(who, touch, transferred_by: who, methods: TOUCH);
    }

    // DEVIATION(DV803): a floor puddle shares heat with the air on its tile, as two touching gas mixtures do in tg. Each SSobj
    // tick, on the puddle's own tick, it takes tg's conduction step (temperature_share's formula, gas_mixture.dm:445) between
    // the air's live state and the puddle: its temperature and its reagents' heat capacity (specific heat times volume,
    // properties.dm:71), at tg's OPEN_HEAT_TRANSFER_COEFFICIENT. temperature_share itself is not called: it reads the archive
    // LINDA takes as it processes a tile, which outside that pass is stale (never taken on a sleeping tile). The
    // energy is conserved: the air warms or cools by what the liquid loses or gains. Then the liquid's own reactions run, so a
    // hot room boils a plasma puddle. In tg only fire, a heater or a held flame changes a container's temperature.
    public override object process(object seconds_per_tick = null, params object[] __extra)
    {
        if (loc is not turf_open { air: datum_gas_mixture air } floor)
            return null;
        var pool = (datum_reagents)reagents;
        // DEVIATION(DV810): a puddle made hot without a temperature signal boils here, before any of its water dries.
        // The rules for any temperature are skipped: every holder change already boils them in update_puddle.
        FloorPuddle.Boil(pool, this, onFloor: true, thresholdsOnly: true);
        // DEVIATION(DV841): saltwater dries with the water, after the plain water, each unit leaving half its units as salt.
        float water = Dm.num(pool.get_reagent_amount(typeof(datum_reagent_water))), brine = Dm.num(pool.get_reagent_amount(typeof(datum_reagent_water_salt)));
        if (water + brine > 0)
        {
            float dried = min(water + brine, Dm.num(seconds_per_tick ?? 2) / UrcTunables.PuddleDryingSeconds.Value);
            float vapor = min(water, dried) + max(0, dried - water) / 2;
            // DEVIATION(DV808): water does not dry into air that would condense it straight back (reactions.dm:124: 0.25 mol at 303.15 K or below).
            if (Dm.num(air.temperature) <= WATER_VAPOR_CONDENSATION_POINT && Dm.num(air.moles[typeof(datum_gas_water_vapor)]) + vapor / FloorPuddle.UnitsPerMole >= MOLES_GAS_VISIBLE)
                dried = 0;
            // DEVIATION(DV838): firefighting foam keeps up to its units over foam.solution_min_share of water from drying; the floor stays wet.
            float foam = Dm.num(pool.get_reagent_amount(typeof(datum_reagent_firefighting_foam)));
            if (foam > 0)
                dried = min(dried, max(0, water + brine - foam / UrcTunables.FoamSolutionMinShare.Value));
            Waiting.Detach(evaporate(floor, dried, water, brine));
        }
        // DEVIATION(DV812): a frozen puddle keeps its floor slippery as a water puddle keeps it wet (DV805): ice at or below 0 C, as tg's wet floor splits it (wet_floor.dm:129-138).
        if (Dm.num(pool.get_reagent_amount(typeof(datum_reagent_consumable_ice))) > CHEMICAL_VOLUME_ROUNDING)
            Waiting.Detach(floor.MakeSlippery(Dm.num(floor.GetTemperature()) <= T0C ? TURF_WET_ICE : TURF_WET_WATER, min_wet_time: UrcTunables.PuddleWetFloorSeconds.Value * SECONDS, wet_time_to_add: 0));
        // DEVIATION(DV834): lube, superlube or a cooking oil keeps its floor slippery with its own kind (food_reagents.dm:217 for
        // the oils) while the puddle holds puddle.lube_min_units of it, as water keeps it wet (DV805); slipping uses none of it.
        foreach (var slick in Dm.each_cast<datum_reagent>(pool.reagent_list))
        {
            float? kind = slick switch { datum_reagent_lube lube => lube.lube_kind, datum_reagent_consumable_nutriment_fat => TURF_WET_LUBE, _ => null };
            if (kind != null && Dm.num(slick.volume) >= UrcTunables.PuddleLubeMinUnits.Value)
                Waiting.Detach(floor.MakeSlippery(kind, min_wet_time: UrcTunables.PuddleWetFloorSeconds.Value * SECONDS, wet_time_to_add: 0));
        }
        // DEVIATION(DV844): acid.coat_min_units of acid keeps its floor coated with tg's acid coat, which the puddle then feeds; an
        // UNACIDABLE floor gets none (tg's coat deletes itself there and the component's New crashes).
        if (UrcAcid.Units(pool) >= UrcTunables.AcidCoatMinUnits.Value && floor.GetComponent(typeof(datum_component_acid)) == null
            && !Dm.truthy(Dm.bitand(floor.resistance_flags, UNACIDABLE)))
            Waiting.Detach(floor.acid_act(UrcAcid.Power(floor), UrcAcid.Units(floor)));
        FloorPuddle.ShareHeat(pool, floor);
        return null;
    }

    [SignalHandler]
    public void on_puddle_temp_change(datum_reagents _holder = null, object old_temp = null) => FloorPuddle.Boil((datum_reagents)reagents, this, onFloor: true);

    private object update_timer;

    /// <summary>Whatever changed the holder (a pour, a draw, a reaction), the puddle settles once afterwards.</summary>
    [SignalHandler]
    public void on_puddle_changed(datum_reagents pool)
    {
        if (update_timer == null && !QDELETED(this))
            update_timer = _addtimer(Dm.@new<datum_callback>(this, nameof(update_puddle)), 0);
    }

    public async DmTask update_puddle()
    {
        if (QDELETED(this))
            return;
        var pool = (datum_reagents)reagents;
        // DEVIATION(DV801): a reaction product that forms gas on a tile leaves the puddle as that gas, through its own
        // expose_turf, as it would have on a splash; DV830, DV811: solids go to their decals, what boils off a floor goes as its gas.
        // update_timer stays set meanwhile, so these changes start no second pass.
        if (loc is turf floor)
        {
            await FloorPuddle.Settle(pool, floor, this);
            // DEVIATION(DV835): each unit of drying agent turns up to drying.water_per_unit of the puddle's water into vapor in the
            // tile's air, as evaporate does, and is used up.
            float rate = UrcTunables.DryingWaterPerUnit.Value;
            float take = min(Dm.num(pool.get_reagent_amount(typeof(datum_reagent_water))), Dm.num(pool.get_reagent_amount(typeof(datum_reagent_drying_agent))) * rate);
            if (take > 0 && floor is turf_open { air: datum_gas_mixture } open)
            {
                float temperature = pool.chem_temp;
                await pool.remove_reagent(typeof(datum_reagent_water), take);
                await pool.remove_reagent(typeof(datum_reagent_drying_agent), take / rate);
                open.atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_WATER_VAPOR, take / FloorPuddle.UnitsPerMole, temperature));
            }
            // DEVIATION(DV839): a pile on the tile (a powder pile, a flour patch, a salt pile) dissolves into the puddle while the puddle
            // has at least as much liquid as the powder of both; a puddle left with no liquid becomes piles: its solids go to their
            // decals and its powders to the tile's powder pile.
            if (PowderPile.Liquid(pool) > 0)
            {
                foreach (var heap in Dm.each<obj_effect_decal_cleanable>(floor.contents)
                    .Where(d => d is obj_effect_decal_cleanable_powder_pile or obj_effect_decal_cleanable_food_flour or obj_effect_decal_cleanable_food_salt).ToArray())
                {
                    if (!QDELETED(heap) && heap.reagents is datum_reagents held && held.total_volume > 0 && !QDELETED(this)
                        && PowderPile.Liquid(pool) >= PowderPile.Powder(pool) + PowderPile.Powder(held))
                        await dissolve(heap);
                }
            }
            else if (pool.total_volume > 0)
            {
                await FloorPuddle.ToSolidDecals(pool, floor, dissolving: false);
                await PowderPile.Receive(floor, pool, null);
            }
        }
        update_timer = null;
        if (QDELETED(this))
            return;
        if (pool.total_volume <= 0)
        {
            qdel(this);
            return;
        }
        icon_state = pool.total_volume >= UrcTunables.PuddleBigIconUnits.Value ? "floor1" : "hitsplatter1";
        color = mix_color_from_reagents(pool.reagent_list);
        update_appearance();
    }

    // DEVIATION(DV804): drinking from a floor puddle. tg has no way to drink off the floor. With an empty active hand and combat
    // mode off, a left click on a puddle kneels for two seconds and takes one gulp, shaped on a cup's self-drink
    // (_cup.dm:114-170): its canconsume checks and messages, one gulp_size of 5 u by INGEST, the swallow message, the drink sound.
    // DEVIATION(DV833): every empty-hand click on a puddle touches it first; with combat mode on the hand only touches.
    public override async DmTask<object> attack_hand(mob user = null, DmList modifiers = null, params object[] __extra)
    {
        object dot = await base.attack_hand(user, modifiers, __extra);
        if (Dm.truthy(dot) || user is not mob_living_carbon drinker || drinker.get_active_held_item() != null)
            return dot;
        await touch_hand(drinker);
        if (Dm.truthy(drinker.combat_mode))
            to_chat(drinker, span_notice(I18n.T("You dip your hand in [].", this)));
        else
            await FloorPuddle.Drink(this, drinker);
        return TRUE;
    }

    // DEVIATION(DV833): a right click with an empty hand touches the puddle. tg's cleanable does nothing on it.
    public override async DmTask<object> attack_hand_secondary(mob user = null, DmList modifiers = null)
    {
        object dot = await base.attack_hand_secondary(user, modifiers);
        if (Dm.eq(dot, SECONDARY_ATTACK_CANCEL_ATTACK_CHAIN) || user is not mob_living_carbon toucher || toucher.get_active_held_item() != null)
            return dot;
        await touch_hand(toucher);
        to_chat(toucher, span_notice(I18n.T("You dip your hand in [].", this)));
        return SECONDARY_ATTACK_CANCEL_ATTACK_CHAIN;
    }

    // DEVIATION(DV833): an Alt-click with an empty hand touches the puddle and flicks some of it about; holding an item, it is
    // refused. Either way tg's loot panel does not open from the puddle (it still opens from the floor beside it).
    public override async DmTask<object> click_alt(mob user = null, params object[] __extra)
    {
        if (user is not mob_living_carbon flicker)
            return await base.click_alt(user, __extra);
        if (flicker.get_active_held_item() != null)
        {
            balloon_alert(flicker, I18n.T("your hand is full"));
            return CLICK_ACTION_BLOCKING;
        }
        await touch_hand(flicker);
        await FloorPuddle.Flick(this, flicker);
        return CLICK_ACTION_SUCCESS;
    }

    // DEVIATION(DV798): fire does not burn a puddle away as it does a tg decal (decal.dm:36); like a reagent container's
    // reagents_exposed_on_fire (reagent_containers.dm:85) it heats the liquid, so a burning floor boils a plasma puddle.
    public override async DmTask<object> fire_act(object exposed_temperature = null, object exposed_volume = null)
    {
        // DEVIATION(DV819): fire lights a puddle that can burn; a burning puddle is not heated by its own hotspot.
        if (GetComponent(typeof(datum_component_urc_burning)) != null)
            return null;
        await ((datum_reagents)reagents).expose_temperature(exposed_temperature);
        await UrcBurn.TryLight(this, null, null);
        return null;
    }

    [SignalHandler]
    public object on_flame_used(atom source = null, mob_living user = null, obj_item tool = null, DmList modifiers = null)
        => Waiting.NoSleep(UrcBurn.TryLight(this, user, tool)) ? ITEM_INTERACT_SUCCESS : NONE;

    // DEVIATION(DV805): a water puddle keeps its floor wet while it lasts and dries away. Its water evaporates at the rate tg
    // lets a splash keep a floor wet (1.5 s a unit), into the tile's air as water vapour (1/20 mol a unit, as tg's gas
    // reagents convert), so nothing is lost; while water is left the floor stays wet through tg's own MakeSlippery, and after
    // it the wet floor dries on tg's own timer. Other liquids do not evaporate.
    // DV841: saltwater dries after the plain water, through FloorPuddle.SplitBrine.
    private async DmTask evaporate(turf_open floor, float dried, float water, float brine)
    {
        var pool = (datum_reagents)reagents;
        float temperature = pool.chem_temp, plain = min(water, dried);
        // DEVIATION(DV846): in vacuum the dried water leaves no vapor, except on a spaced station floor
        bool airborne = UrcOutside.Pressure(floor) > UrcTunables.OutsideVacuumKpa.Value || UrcOutside.IsSpacedStation(floor);
        if (plain > 0)
        {
            await pool.remove_reagent(typeof(datum_reagent_water), plain);
            if (airborne)
                floor.atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_WATER_VAPOR, plain / FloorPuddle.UnitsPerMole, temperature));
        }
        if (dried > plain)
            await FloorPuddle.SplitBrine(pool, dried - plain, floor, temperature, airborne ? 1 : 0);
        if (water + brine - dried > 0)
            await floor.MakeSlippery(TURF_WET_WATER, min_wet_time: UrcTunables.PuddleWetFloorSeconds.Value * SECONDS, wet_time_to_add: 0);
    }

    /// <summary>DV839: all of <paramref name="heap"/> (a powder pile, a flour patch or a salt pile on this tile) joins the puddle; the heap is deleted.</summary>
    public async DmTask dissolve(obj_effect_decal_cleanable heap)
    {
        var pool = (datum_reagents)reagents;
        var held = (datum_reagents)heap.reagents;
        pool.maximum_volume = max(pool.maximum_volume, pool.total_volume + held.total_volume + CHEMICAL_VOLUME_ROUNDING);
        await held.trans_to(pool, held.total_volume);
        qdel(heap);
    }

    /// <summary>DV808: set while condensing vapor washes this puddle's tile (<see cref="FloorPuddle.SpareFromWash"/>).</summary>
    public bool condensing;

    // DEVIATION(DV808): the wash condensing vapor performs on its tile (_open.dm:537) leaves the tile's puddle, which the water joins.
    public override async DmTask<object> wash(object clean_types = null, params object[] __extra)
        => condensing ? null : await base.wash(clean_types, __extra);

    public override async DmTask<object> examine(mob user = null, params object[] __extra)
    {
        object dot = await base.examine(user, __extra);
        Dm.append(ref dot, span_notice(I18n.T("It holds [] units.", ((datum_reagents)reagents).total_volume)));
        return dot;
    }
}

// DEVIATION(DV802): the custodial floor drain, the port's own fixture on tg's shower drain (its art and deconstruction): the one
// deliberate sink for a janitorial cart's load.
[DmPath("/obj/structure/fluff/shower_drain/custodial")]
public partial class obj_structure_fluff_shower_drain_custodial : obj_structure_fluff_shower_drain
{
    public obj_structure_fluff_shower_drain_custodial()
    {
        name = "custodial floor drain";
        desc = "Roll a janitorial cart onto the grate and crowbar its mop bucket empty here.";
    }
}
