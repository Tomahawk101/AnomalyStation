// Anomaly Station code, not a translation of tg: flour paste, made in a floor puddle, makes an item sticky for a while (DV842).
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_reagent_flour_paste))]
[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_chemical_reaction_flour_paste))]
[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_component_urc_paste_coat))]

namespace Anomaly.Core.Tg;

// DEVIATION(DV842): the port's own reagent. A touch exposure of paste.units_per_item on an item coats it as tg's sticky tape
// does (tape.dm:58-93) for paste.sticky_seconds; an item already taped is left alone, as tape leaves it.
[DmPath("/datum/reagent/flour_paste")]
public partial class datum_reagent_flour_paste : datum_reagent
{
    public datum_reagent_flour_paste()
    {
        name = "Flour Paste";
        description = "A sticky mush of flour and water. Smear it on something and it will cling for a while.";
        color = "#E9E2CF";
        taste_description = "wet flour";
        chemical_flags = 0;
    }

    public override async DmTask<object> expose_obj(obj exposed_obj = null, object reac_volume = null, float? methods = null, float? show_message = null)
    {
        methods ??= TOUCH;
        show_message ??= TRUE;
        object dot = await base.expose_obj(exposed_obj, reac_volume, methods, show_message);
        float units = UrcTunables.PasteUnitsPerItem.Value;
        if (exposed_obj is not obj_item item || !Dm.truthy(Dm.bitand(methods, TOUCH)) || Dm.num(reac_volume) < units)
            return dot;
        if (item.GetComponent(typeof(datum_component_urc_paste_coat)) is datum_component_urc_paste_coat coat)
            coat.start_timer();
        else if (Dm.eq((item.get_embed() as datum)?.type, typeof(datum_embedding_sticky_tape)))
            return dot;
        else
            await item.AddComponent(typeof(datum_component_urc_paste_coat));
        FloorPuddle.NoteSpent(this, units);
        item.visible_message(span_notice(I18n.T("[] is smeared with flour paste.", item)));
        return dot;
    }
}

// DEVIATION(DV842): flour and water make flour paste, only in a floor puddle (tg's required_container, reactions.cs:97-105). An
// ordinary reaction over ticks, as tg's saltwater: an instant one scales its yield by the reagents' purity (reactions.cs:318), and
// flour's is 0.5, so units would be lost.
[DmPath("/datum/chemical_reaction/flour_paste")]
public partial class datum_chemical_reaction_flour_paste : datum_chemical_reaction
{
    public datum_chemical_reaction_flour_paste()
    {
        required_container = typeof(obj_effect_decal_cleanable_mixed_spill);
        reaction_tags = Dm.bitor(REACTION_TAG_EASY, REACTION_TAG_OTHER);
    }

    protected internal override void dm_init_vars()
    {
        base.dm_init_vars();
        results = Dm.list(Dm.kv(typeof(datum_reagent_flour_paste), 2));
        required_reagents = Dm.list(Dm.kv(typeof(datum_reagent_water), 1), Dm.kv(typeof(datum_reagent_consumable_flour), 1));
    }
}

// DEVIATION(DV842): a flour-paste coat on an item. It gives the item tg's sticky-tape embed, name prefix and grenade flag, and
// remembers what they were; when its timer ends it puts them back, unless something else has changed the embed meanwhile.
[DmPath("/datum/component/urc_paste_coat")]
public partial class datum_component_urc_paste_coat : datum_component
{
    /// <summary>The type of the embed the item had (tg's set_embed deletes the datum itself), or null.</summary>
    public Type old_embed;
    public string old_name;
    public float old_sticky;
    /// <summary>The sticky-tape embed this coat set.</summary>
    public datum_embedding coat_embed;
    public object timer;

    public datum_component_urc_paste_coat() => dupe_mode = COMPONENT_DUPE_UNIQUE;

    public override async DmTask<object> Initialize(params object[] __extra)
    {
        if (parent is not obj_item item)
            return COMPONENT_INCOMPATIBLE;
        old_embed = (item.get_embed() as datum)?.type;
        old_name = item.name;
        item.set_embed(typeof(datum_embedding_sticky_tape));
        coat_embed = item.embed_data;
        item.name = I18n.T("sticky []", item.name);
        if (item is obj_item_grenade grenade)
        {
            old_sticky = grenade.sticky;
            grenade.sticky = TRUE;
        }
        start_timer();
        return null;
    }

    public void start_timer()
    {
        if (timer != null)
            deltimer(timer);
        timer = _addtimer(Dm.@new<datum_callback>(this, nameof(wear_off)), UrcTunables.PasteStickySeconds.Value * SECONDS, TIMER_STOPPABLE);
    }

    public void wear_off()
    {
        var item = (obj_item)parent;
        // DV842: tg's set_embed deletes the current embed without taking the item out of the limb, so a coat on an embedded
        // item lasts until a timer ends after it has come out
        if (coat_embed?.owner != null && item.embed_data == coat_embed)
        {
            timer = null;
            start_timer();
            return;
        }
        if (item.embed_data == coat_embed)
        {
            item.set_embed(old_embed);
            item.name = old_name;
            if (item is obj_item_grenade grenade)
                grenade.sticky = old_sticky;
        }
        qdel(this);
    }
}
