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
// applies a tile effect again. A reagent tg's tile effect has already turned into something else (gas, its own decal or
// coating, a changed floor) is cleared as in tg, so nothing exists twice.
public partial class datum_reagent
{
    /// <summary>
    /// Whether tg's expose_turf of this reagent on <paramref name="floor"/> has already turned it into something else there
    /// (a gas, its own decal or coating, a changed floor) or would wash a puddle away, so that none of it stays as liquid
    /// (DV798). A reagent with no tile effect, or with a contact effect only (water's wet floor), is not spent.
    /// </summary>
    public virtual bool dm_spent_on_turf(turf floor) => false;
}

public static class FloorPuddle
{
    /// <summary>The puddle's size, as a mop bucket's (janitor.dm:15).</summary>
    public const float Capacity = 100;

    /// <summary>
    /// Whether the puddle on <paramref name="floor"/> keeps <paramref name="reagent"/> after tg's exposure: every reagent
    /// but those tg's own tile effect has already spent (<see cref="datum_reagent.dm_spent_on_turf"/>).
    /// </summary>
    public static bool Admits(datum_reagent reagent, turf floor) => !reagent.dm_spent_on_turf(floor);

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

    /// <summary>A splash aimed at a puddle lands on its floor, as a splash on the floor would.</summary>
    public static atom SplashTarget(atom target) => target is obj_effect_decal_cleanable_mixed_spill { loc: turf floor } ? floor : target;

    /// <summary>
    /// After tg's exposure of <paramref name="target"/>, moves what tg's tile effect has not spent of <paramref name="source"/>
    /// into the puddle on that solid floor. What its 100 units cannot take overflows, one step, onto the open floor tiles
    /// beside it that have room. The caller's clear_reagents removes whatever is left, as in tg.
    /// </summary>
    public static async DmTask KeepOnFloor(atom target, datum_reagents source, mob user = null)
    {
        if (target is not turf_open_floor floor || isgroundlessturf(floor))
            return;
        // The spent reagents go first, as the caller's clear_reagents would take them, so that the rest moves in proportion.
        foreach (var spent in Dm.each_cast<datum_reagent>(source.reagent_list).Where(r => !Admits(r, floor)).ToArray())
            await source.remove_reagent(spent.type, spent.volume);
        var tiles = new List<turf_open_floor> { floor };
        foreach (turf_open_floor beside in Dm.each<turf_open_floor>(get_adjacent_open_turfs(floor)))
        {
            if (!isgroundlessturf(beside) && !Dm.truthy(await beside.is_blocked_turf(TRUE)))
                tiles.Add(beside);
        }
        foreach (turf_open_floor tile in tiles)
        {
            if (source.total_volume <= 0)
                return;
            var puddle = On(tile) ?? Dm.@new<obj_effect_decal_cleanable_mixed_spill>(tile);
            var pool = (datum_reagents)puddle.reagents;
            float room = pool.maximum_volume - pool.total_volume;
            if (room > 0)
                await source.trans_to(pool, min(source.total_volume, room), transferred_by: user);
            // DEVIATION(DV801): the pool reacts as the liquid arrives, and a reaction (an explosion) can end the puddle;
            // nothing more is poured after that.
            if (QDELETED(puddle))
                return;
            await puddle.update_puddle();
        }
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
        create_reagents(FloorPuddle.Capacity, DRAWABLE);
        RegisterSignal((datum)reagents, COMSIG_REAGENTS_HOLDER_UPDATED, nameof(on_puddle_changed));
        return dot;
    }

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
        // expose_turf, as it would have on a splash. update_timer stays set meanwhile, so these changes start no second pass.
        if (loc is turf floor)
        {
            foreach (var product in Dm.each_cast<datum_reagent>(pool.reagent_list).Where(FloorPuddle.FormsGas).ToArray())
            {
                float volume = Dm.num(product.volume);
                await pool.expose(floor, TOUCH, r_to_expose: Dm.list(Dm.kv(product, volume)));
                await pool.remove_reagent(product.type, volume);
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
        icon_state = pool.total_volume >= 25 ? "floor1" : "hitsplatter1";
        color = mix_color_from_reagents(pool.reagent_list);
        update_appearance();
    }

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

// DEVIATION(DV798): the reagents tg's own tile effect spends. Subtypes follow their parent.
public partial class datum_reagent_oxygen { public override bool dm_spent_on_turf(turf floor) => true; } // gas (other_reagents.dm:999)
public partial class datum_reagent_nitrogen { public override bool dm_spent_on_turf(turf floor) => true; } // gas (other_reagents.dm:1031)
public partial class datum_reagent_carbondioxide { public override bool dm_spent_on_turf(turf floor) => true; } // gas (other_reagents.dm:1680)
public partial class datum_reagent_nitrous_oxide { public override bool dm_spent_on_turf(turf floor) => true; } // gas (other_reagents.dm:1697)
public partial class datum_reagent_consumable_flour { public override bool dm_spent_on_turf(turf floor) => true; } // its flour decal
public partial class datum_reagent_consumable_salt { public override bool dm_spent_on_turf(turf floor) => true; } // its salt pile
public partial class datum_reagent_carbon { public override bool dm_spent_on_turf(turf floor) => true; } // dirt
public partial class datum_reagent_ants { public override bool dm_spent_on_turf(turf floor) => true; } // its ants decal
public partial class datum_reagent_confetti { public override bool dm_spent_on_turf(turf floor) => true; } // its confetti decal
public partial class datum_reagent_glitter { public override bool dm_spent_on_turf(turf floor) => true; } // its glitter decal
public partial class datum_reagent_uranium { public override bool dm_spent_on_turf(turf floor) => true; } // its glowing goo
public partial class datum_reagent_toxin_acid { public override bool dm_spent_on_turf(turf floor) => true; } // the tile's acid coating (industrial waste: its own decal)
public partial class datum_reagent_fuel { public override bool dm_spent_on_turf(turf floor) => true; } // its fuel pool
public partial class datum_reagent_thermite { public override bool dm_spent_on_turf(turf floor) => true; } // the thermite coating
public partial class datum_reagent_carpet { public override bool dm_spent_on_turf(turf floor) => true; } // the carpet it lays
public partial class datum_reagent_metalgen { public override bool dm_spent_on_turf(turf floor) => true; } // the floor it transmutes
public partial class datum_reagent_blood { public override bool dm_spent_on_turf(turf floor) => true; } // its blood splatter (the blood_reagent element)
public partial class datum_reagent_firefighting_foam { public override bool dm_spent_on_turf(turf floor) => true; } // its foam
public partial class datum_reagent_clf3 { public override bool dm_spent_on_turf(turf floor) => true; } // the fire it starts and the floor it burns through
public partial class datum_reagent_space_cleaner { public override bool dm_spent_on_turf(turf floor) => true; } // it washes the tile, puddle included

// Liquid plasma boils off only at or above its boiling point (toxin_reagents.dm:142); below it, it stays.
public partial class datum_reagent_toxin_plasma
{
    public override bool dm_spent_on_turf(turf floor) => (holder != null ? holder.chem_temp : T20C) >= LIQUID_PLASMA_BP;
}
