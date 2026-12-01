// Anomaly Station code, not a translation of tg: a blood splatter holds units only of real blood (DV828).
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

public partial class obj_effect_decal_cleanable_blood
{
    /// <summary>The look-only part of <c>bloodiness</c>: what reagents that are not blood but carry tg's blood element added (DV828).</summary>
    public float dm_unbacked;
}

/// <summary>
/// DV828: real blood (<see cref="datum_reagent_blood"/>) in a splatter is a floor home under the source rule
/// (<see cref="UrcSource.GiveUp"/>). Every other reagent with tg's blood element (synthetic oil, xeno acid, slime jelly and the
/// rest) makes tg's splatter as look only, <see cref="obj_effect_decal_cleanable_blood.dm_unbacked"/>, and keeps its units in
/// its own form.
/// </summary>
public static class UrcSplatter
{
    public static bool IsReal(object reagentType) => ispath(reagentType, typeof(datum_reagent_blood));

    /// <summary>
    /// The units tg's blood element adds to a splatter of <paramref name="bloodiness"/>: of real blood, what its source gives up
    /// of <paramref name="reacVolume"/>, up to BLOOD_POOL_MAX; of any other reagent, tg's <paramref name="reacVolume"/>, look only.
    /// </summary>
    public static async DmTask<float> Take(datum_reagent source, float reacVolume, float bloodiness) => source is datum_reagent_blood
        ? await UrcSource.GiveUp(source, min(reacVolume, (BLOOD_POOL_MAX - bloodiness) * BLOOD_TO_UNITS_MULTIPLIER))
        : reacVolume;

    /// <summary>
    /// After <paramref name="splatter"/> grew from <paramref name="before"/> by <paramref name="units"/> of
    /// <paramref name="source"/>: real blood joins its holder when one was made; any other reagent's growth is look only.
    /// </summary>
    public static async DmTask Added(obj_effect_decal_cleanable_blood splatter, datum_reagent source, float before, float units)
    {
        if (source is not datum_reagent_blood)
        {
            splatter.dm_unbacked += splatter.bloodiness - before;
            return;
        }
        if (units <= 0 || splatter.reagents is not datum_reagents holder)
            return;
        holder.maximum_volume = holder.total_volume + units + CHEMICAL_VOLUME_ROUNDING;
        await holder.add_reagent(source.type, units, Dm.list(Dm.kv(BLOOD_DATA_DNA, (source.data as DmList)?[BLOOD_DATA_DNA])));
    }

    /// <summary>
    /// A mop stroke's share of real blood on <paramref name="tile"/>: into the splatter there, or a new one made as tg's blood
    /// element makes it (blood_reagent.dm:113), holding what the mop gives up.
    /// </summary>
    public static async DmTask Receive(turf tile, datum_reagent_blood blood, float units)
    {
        var data = blood.data as DmList;
        if (data?[BLOOD_DATA_TYPE] is not datum_blood_type type || !Dm.truthy(Dm.bitand(type.blood_flags, BLOOD_COVER_TURFS)))
            return;
        var splatter = Dm.locate<obj_effect_decal_cleanable_blood>(tile);
        float before = splatter?.bloodiness ?? 0;
        units = await Take(blood, units, before);
        if (units <= 0)
            return;
        DmList dna = Dm.list(Dm.kv(Dm.text("[]", data[BLOOD_DATA_DNA] is var d && Dm.truthy(d) ? d : type.dna_string), type));
        if (splatter == null)
        {
            splatter = Dm.@new<obj_effect_decal_cleanable_blood>(tile, Dm.truthy(Dm.bitand(type.blood_flags, BLOOD_TRANSFER_VIRAL_DATA)) ? data["viruses"] : null, dna);
            await splatter.adjust_bloodiness(-splatter.bloodiness + units / BLOOD_TO_UNITS_MULTIPLIER);
            return;
        }
        await splatter.add_blood_DNA(dna);
        await splatter.adjust_bloodiness(units / BLOOD_TO_UNITS_MULTIPLIER);
        await Added(splatter, blood, before, units);
    }
}
