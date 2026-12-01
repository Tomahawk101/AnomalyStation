// Anomaly Station code, not a translation of tg: spilled powders and solids land as a powder pile (DV839).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.obj_effect_decal_cleanable_powder_pile))]

namespace Anomaly.Core.Tg;

/// <summary>
/// DV839: which reagents are powder, and where a floor landing goes. What lands joins the tile's puddle when the tile then holds at
/// least as much liquid as powder, and a powder pile there dissolves into it; otherwise all of it joins the tile's powder pile.
/// </summary>
public static class PowderPile
{
    // The census's powder and solid groups (research/reagent-forms/physical-forms.csv, sha256 b3d18522), each with its subtypes.
    private static readonly HashSet<Type> Powders =
    [
        typeof(datum_reagent_ash), typeof(datum_reagent_bluespace), typeof(datum_reagent_bone_dust), typeof(datum_reagent_brimdust),
        typeof(datum_reagent_cellulose), typeof(datum_reagent_cement), typeof(datum_reagent_cement_hexement), typeof(datum_reagent_cement_pavement),
        typeof(datum_reagent_colorful_reagent_powder),
        typeof(datum_reagent_colorful_reagent_powder_black), typeof(datum_reagent_colorful_reagent_powder_black_crayon),
        typeof(datum_reagent_colorful_reagent_powder_blue), typeof(datum_reagent_colorful_reagent_powder_blue_crayon),
        typeof(datum_reagent_colorful_reagent_powder_green), typeof(datum_reagent_colorful_reagent_powder_green_crayon),
        typeof(datum_reagent_colorful_reagent_powder_orange), typeof(datum_reagent_colorful_reagent_powder_orange_crayon),
        typeof(datum_reagent_colorful_reagent_powder_purple), typeof(datum_reagent_colorful_reagent_powder_purple_crayon),
        typeof(datum_reagent_colorful_reagent_powder_red), typeof(datum_reagent_colorful_reagent_powder_red_crayon),
        typeof(datum_reagent_colorful_reagent_powder_white), typeof(datum_reagent_colorful_reagent_powder_white_crayon),
        typeof(datum_reagent_colorful_reagent_powder_yellow), typeof(datum_reagent_colorful_reagent_powder_yellow_crayon),
        typeof(datum_reagent_colorful_reagent_powder_invisible),
        typeof(datum_reagent_consumable_beef_flavour), typeof(datum_reagent_consumable_blackpepper), typeof(datum_reagent_consumable_coco),
        typeof(datum_reagent_consumable_cornmeal), typeof(datum_reagent_consumable_creamer), typeof(datum_reagent_consumable_curry_powder),
        typeof(datum_reagent_consumable_dry_ramen), typeof(datum_reagent_consumable_korta_flour), typeof(datum_reagent_consumable_nutriment_cloth_fibers),
        typeof(datum_reagent_consumable_red_bay), typeof(datum_reagent_consumable_rice), typeof(datum_reagent_consumable_rice_flour),
        typeof(datum_reagent_consumable_sprinkles), typeof(datum_reagent_consumable_sugar), typeof(datum_reagent_consumable_vanilla),
        typeof(datum_reagent_drug_bath_salts), typeof(datum_reagent_drug_maint_powder), typeof(datum_reagent_flash_powder), typeof(datum_reagent_gunpowder),
        typeof(datum_reagent_inverse_bath_salts), typeof(datum_reagent_medicine_rezadone), typeof(datum_reagent_monkey_powder),
        typeof(datum_reagent_pentaerythritol), typeof(datum_reagent_phosphorus), typeof(datum_reagent_saltpetre), typeof(datum_reagent_smoke_powder),
        typeof(datum_reagent_sonic_powder), typeof(datum_reagent_toxin_coffeepowder), typeof(datum_reagent_toxin_ghoulpowder),
        typeof(datum_reagent_toxin_itching_powder), typeof(datum_reagent_toxin_mushroom_powder), typeof(datum_reagent_toxin_teapowder),
        typeof(datum_reagent_toxin_zombiepowder),
        // the solids
        typeof(datum_reagent_aluminium), typeof(datum_reagent_concrete), typeof(datum_reagent_concrete_hexacrete), typeof(datum_reagent_concrete_pavement),
        typeof(datum_reagent_concrete_mix), typeof(datum_reagent_copper), typeof(datum_reagent_gold), typeof(datum_reagent_gold_cursed),
        typeof(datum_reagent_iodine), typeof(datum_reagent_iron), typeof(datum_reagent_lead), typeof(datum_reagent_lithium),
        typeof(datum_reagent_plastic_polymers), typeof(datum_reagent_potassium), typeof(datum_reagent_silicon), typeof(datum_reagent_silver),
        typeof(datum_reagent_sodium), typeof(datum_reagent_sulfur), typeof(datum_reagent_wittel),
    ];

    /// <summary>The census types <see cref="IsPowder"/> lists.</summary>
    public static IReadOnlyCollection<Type> CensusTypes => Powders;

    /// <summary>True for the census's powders and solids and their subtypes.</summary>
    public static bool IsPowder(datum_reagent reagent)
    {
        for (Type type = reagent.GetType(); type != typeof(datum_reagent); type = type.BaseType)
        {
            if (Powders.Contains(type))
                return true;
        }
        return false;
    }

    /// <summary>Flour and salt: solids with a decal of their own that count as powder where there is liquid.</summary>
    public static bool Dissolves(datum_reagent reagent) => reagent is datum_reagent_consumable_flour or datum_reagent_consumable_salt;

    /// <summary>
    /// A liquid: no powder and no solid with a decal of its own. Fuel (its pool's, DV827) and tg's gas reagents never stay in a floor
    /// holder, so they are not counted.
    /// </summary>
    public static bool IsLiquid(datum_reagent reagent)
        => !IsPowder(reagent) && UrcSolids.DecalFor(reagent) == null && reagent is not datum_reagent_fuel && !FloorPuddle.FormsGas(reagent);

    /// <summary>The units of liquid in <paramref name="holder"/>; 0 for none.</summary>
    public static float Liquid(datum_reagents holder) => Sum(holder, IsLiquid);

    /// <summary>The units of powder in <paramref name="holder"/>, flour and salt included; 0 for none.</summary>
    public static float Powder(datum_reagents holder) => Sum(holder, r => IsPowder(r) || Dissolves(r));

    private static float Sum(datum_reagents holder, Func<datum_reagent, bool> which)
        => holder == null ? 0 : Dm.each_cast<datum_reagent>(holder.reagent_list).Where(which).Sum(r => Dm.num(r.volume));

    /// <summary>
    /// Whether flour or salt exposed on <paramref name="tile"/> by <paramref name="reagent"/>'s holder stays in the landing: when the
    /// landing or the tile's puddle holds liquid, it is powder there and dissolves or joins the pile (<see cref="FloorPuddle.KeepOnFloor"/>).
    /// </summary>
    public static bool StaysWet(datum_reagent reagent, turf tile)
        => Liquid(reagent.holder) > 0 || tile != null && Liquid(FloorPuddle.On(tile)?.reagents as datum_reagents) > 0;

    /// <summary>The live powder pile on <paramref name="floor"/>, or null.</summary>
    public static obj_effect_decal_cleanable_powder_pile On(turf floor)
        => Dm.each<obj_effect_decal_cleanable_powder_pile>(floor.contents).FirstOrDefault(pile => !QDELETED(pile));

    /// <summary>Moves all of <paramref name="source"/> into the powder pile on <paramref name="floor"/>, made if there is none (no cap).</summary>
    public static async DmTask Receive(turf floor, datum_reagents source, mob user)
    {
        if (source.total_volume <= 0)
            return;
        var pile = On(floor) ?? Dm.@new<obj_effect_decal_cleanable_powder_pile>(floor);
        var heap = (datum_reagents)pile.reagents;
        heap.maximum_volume = heap.total_volume + source.total_volume + CHEMICAL_VOLUME_ROUNDING;
        await source.trans_to(heap, source.total_volume, transferred_by: user);
        if (!QDELETED(pile))
            await pile.update_pile();
    }
}

// DEVIATION(DV839): the powder pile, the port's own cleanable with no tg counterpart: an ordinary reacting holder that takes heat from
// its tile's air, runs tg's recipes, boils and burns as a puddle does, but never spreads, dries or gets drunk. Cups scoop it and
// cleaning washes it, as any cleanable. It is drawn with tg's own heap sprites (food.dm:34, 69-72), tinted by what it holds as tg's
// stabilized plasma tints the flour sprite (mess.dm:317-322), and grows in stages with its units.
[DmPath("/obj/effect/decal/cleanable/powder_pile")]
public partial class obj_effect_decal_cleanable_powder_pile : obj_effect_decal_cleanable
{
    public obj_effect_decal_cleanable_powder_pile()
    {
        name = "pile of powder";
        desc = "A little heap of spilled powder.";
        icon = Dm.resource("icons/effects/tomatodecal.dmi");
        icon_state = "salt_pile";
        mouse_opacity = MOUSE_OPACITY_ICON;
    }

    public override object Initialize(object mapload = null, params object[] __extra)
    {
        object dot = base.Initialize(mapload, __extra);
        if (Dm.eq(dot, INITIALIZE_HINT_QDEL))
            return dot;
        create_reagents(UrcTunables.PileFullUnits.Value, DRAWABLE);
        UrcOutside.Watch(this); // DEVIATION(DV846): it fades on a floor open to space or outdoors
        // DEVIATION(DV807): a hot held item heats the pile as it heats a cup's (_cup.dm:46, reagents_item_heatable.dm:14).
        Waiting.NoSleep(AddElement(typeof(datum_element_reagents_item_heatable)));
        RegisterSignal((datum)reagents, COMSIG_REAGENTS_HOLDER_UPDATED, nameof(on_pile_changed));
        // DEVIATION(DV810): a damp pile's water boils off at 100 C, as a puddle's does.
        RegisterSignal((datum)reagents, COMSIG_REAGENTS_TEMP_CHANGE, nameof(on_pile_temp_change));
        // DEVIATION(DV819): a flame used on a pile that can burn lights it; the held-flame element above still heats it.
        RegisterSignal(this, COMSIG_ATOM_ITEM_INTERACTION, nameof(on_flame_used));
        START_PROCESSING(SSobj, this);
        return dot;
    }

    public override object Destroy(float? force = null)
    {
        STOP_PROCESSING(SSobj, this);
        return base.Destroy(force);
    }

    /// <summary>Whether the pile covers its tile (<see cref="UrcTunables.PileFullUnits"/>): tools no longer reach past it.</summary>
    public bool Covers => ((datum_reagents)reagents).total_volume >= UrcTunables.PileFullUnits.Value;

    // DEVIATION(DV803): the pile shares heat with its tile's air as a puddle does, then its recipes run.
    public override object process(object seconds_per_tick = null, params object[] __extra)
    {
        if (loc is not turf_open floor)
            return null;
        var heap = (datum_reagents)reagents;
        FloorPuddle.Boil(heap, this, onFloor: true, thresholdsOnly: true);
        FloorPuddle.ShareHeat(heap, floor);
        return null;
    }

    [SignalHandler]
    public void on_pile_temp_change(datum_reagents _holder = null, object old_temp = null) => FloorPuddle.Boil((datum_reagents)reagents, this, onFloor: true);

    private object update_timer;

    /// <summary>Whatever changed the holder (a landing, a scoop, a reaction), the pile settles once afterwards.</summary>
    [SignalHandler]
    public void on_pile_changed(datum_reagents heap)
    {
        if (update_timer == null && !QDELETED(this))
            update_timer = _addtimer(Dm.@new<datum_callback>(this, nameof(update_pile)), 0);
    }

    public async DmTask update_pile()
    {
        if (QDELETED(this))
            return;
        var heap = (datum_reagents)reagents;
        if (loc is turf floor)
            await FloorPuddle.Settle(heap, floor, this);
        update_timer = null;
        if (QDELETED(this))
            return;
        float units = heap.total_volume;
        if (units <= 0)
        {
            qdel(this);
            return;
        }
        float scale = units >= UrcTunables.PileFullUnits.Value ? 2 : units >= UrcTunables.PileStage3Units.Value ? 1.5f : 1;
        icon_state = units >= UrcTunables.PileStage2Units.Value ? "flour" : "salt_pile";
        transform = new matrix().Scale(scale);
        color = mix_color_from_reagents(heap.reagent_list);
        update_appearance();
    }

    // DEVIATION(DV819): fire heats the pile as it heats a puddle (DV798) and lights a pile that can burn.
    public override async DmTask<object> fire_act(object exposed_temperature = null, object exposed_volume = null)
    {
        if (GetComponent(typeof(datum_component_urc_burning)) != null)
            return null;
        await ((datum_reagents)reagents).expose_temperature(exposed_temperature);
        await UrcBurn.TryLight(this, null, null);
        return null;
    }

    [SignalHandler]
    public object on_flame_used(atom source = null, mob_living user = null, obj_item tool = null, DmList modifiers = null)
        => Waiting.NoSleep(UrcBurn.TryLight(this, user, tool)) ? ITEM_INTERACT_SUCCESS : NONE;

    public override async DmTask<object> examine(mob user = null, params object[] __extra)
    {
        object dot = await base.examine(user, __extra);
        Dm.append(ref dot, span_notice(I18n.T("It holds [] units.", ((datum_reagents)reagents).total_volume)));
        if (Covers)
            Dm.append(ref dot, span_notice(I18n.T("It covers the floor completely.")));
        return dot;
    }
}
