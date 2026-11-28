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
// applies a tile effect again. Reagents outside the admitted list are cleared as in tg.
public static class FloorPuddle
{
    /// <summary>The puddle's size, as a mop bucket's (janitor.dm:15).</summary>
    public const float Capacity = 100;

    /// <summary>
    /// The reagent types a puddle keeps, each checked so that keeping it does not apply its tile effect twice: orange and lime
    /// juice, vodka (ethanol has only expose_obj and expose_mob) and potassium have no expose_turf; water's is contact only
    /// (slimes, a hotspot quench, the wet floor: other_reagents.dm:138) and has already run once in the splash.
    /// </summary>
    public static bool Admits(datum_reagent reagent) => reagent.GetType() is var type
        && (type == typeof(datum_reagent_consumable_orangejuice) || type == typeof(datum_reagent_consumable_limejuice)
            || type == typeof(datum_reagent_consumable_ethanol_vodka) || type == typeof(datum_reagent_water) || type == typeof(datum_reagent_potassium));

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
    /// After tg's exposure of <paramref name="target"/>, moves the admitted reagents of <paramref name="source"/> into the
    /// puddle on that solid floor, as far as it has room. The caller's clear_reagents removes the rest, as in tg.
    /// </summary>
    public static async DmTask KeepOnFloor(atom target, datum_reagents source, mob user = null)
    {
        if (target is not turf_open_floor floor || isgroundlessturf(floor))
            return;
        var kept = Dm.each_cast<datum_reagent>(source.reagent_list).Where(Admits).Select(r => (object)r.GetType()).ToArray();
        if (kept.Length == 0)
            return;
        var puddle = On(floor) ?? Dm.@new<obj_effect_decal_cleanable_mixed_spill>(floor);
        var pool = (datum_reagents)puddle.reagents;
        foreach (object type in kept)
        {
            // DEVIATION(DV801): the pool reacts as each liquid arrives, and a reaction (an explosion) can end the puddle.
            if (QDELETED(puddle))
                return;
            float room = pool.maximum_volume - pool.total_volume;
            if (room <= 0)
                break;
            await source.trans_to(pool, min(Dm.num(source.get_reagent_amount(type)), room), target_id: type, transferred_by: user);
        }
        if (!QDELETED(puddle))
            await puddle.update_puddle();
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
