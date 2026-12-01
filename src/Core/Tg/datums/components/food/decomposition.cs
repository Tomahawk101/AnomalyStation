// Translated from tgstation (snapshot 1d99bd7f): code/datums/components/food/decomposition.dm
// Original copyright and license: tgstation, AGPL-3.0 (code). See ../tgstation/LICENSE.
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tg;

// The whole file: food left on the floor goes stale and, once its time is up, is overtaken by mold (and ants). The stink lines are
// particles, which the client does not draw yet. The var block is generated.

//"Don't leave food on the floor, that's how we get ants"

///Makes things decompose when exposed to germs. Requires /datum/component/germ_sensitive to detect exposure.
// tg: code/datums/components/food/decomposition.dm:8
public partial class datum_component_decomposition : datum_component
{
    // tg: code/datums/components/food/decomposition.dm:4
    private const float DECOMPOSITION_TIME_RAW = 5 * MINUTES;
    // tg: code/datums/components/food/decomposition.dm:5
    private const float DECOMPOSITION_TIME_GROSS = 7 * MINUTES;

    // tg: code/datums/components/food/decomposition.dm:31
    [DmParams("mapload", "decomp_req_handle", "decomp_flags", "decomp_result", "ant_attracting", "custom_time", "stink_particles")]
    public override async DmTask<object> Initialize(params object[] __extra)
    {
        object mapload = Dm.arg(__extra, 0);
        object decomp_req_handle = Dm.arg(__extra, 1);
        object decomp_flags = Dm.arg(__extra, 2) ?? NONE;
        Type decomp_result = Dm.arg(__extra, 3) as Type;
        object ant_attracting = Dm.arg(__extra, 4) ?? FALSE;
        object custom_time = Dm.arg(__extra, 5) ?? 0;
        Type stink_particles = Dm.arg(__extra, 6) as Type ?? typeof(particles_stink);
        if (!ismovable(parent) || !HAS_TRAIT(parent, TRAIT_GERM_SENSITIVE))
            return COMPONENT_INCOMPATIBLE;

        this.decomp_flags = decomp_flags;
        this.decomp_result = decomp_result;
        if (Dm.truthy(mapload) || Dm.truthy(decomp_req_handle))
            handled = FALSE;
        produce_ants = Dm.num(ant_attracting);

        if (Dm.truthy(custom_time)) // We have a custom decomposition time, set it to that
            original_time = Dm.num(custom_time);
        else if (Dm.truthy(Dm.bitand(decomp_flags, RAW))) // Raw food overrides gross
            original_time = DECOMPOSITION_TIME_RAW;
        else if (Dm.truthy(Dm.bitand(decomp_flags, GROSS)))
            original_time = DECOMPOSITION_TIME_GROSS;

        time_remaining = original_time;

        this.stink_particles = stink_particles;
        return null;
    }

    // tg: code/datums/components/food/decomposition.dm:52
    public override object Destroy(float? force = null)
    {
        remove_timer();
        if (stink_particles != null)
        {
            // movable_parent.remove_shared_particles("[stink_particles]_[isitem(parent)]"): see stink_up's deferred leaf.
        }
        return base.Destroy(force);
    }

    // tg: code/datums/components/food/decomposition.dm:59
    public override async DmTask RegisterWithParent()
    {
        await DmTask.CompletedTask;
        RegisterSignal(parent, COMSIG_ATOM_GERM_EXPOSED, nameof(start_timer));
        RegisterSignal(parent, COMSIG_ATOM_GERM_UNEXPOSED, nameof(remove_timer));
        RegisterSignal(parent, COMSIG_ATOM_EXAMINE, nameof(examine));
    }

    // tg: code/datums/components/food/decomposition.dm:64
    public override async DmTask UnregisterFromParent(params object[] __extra)
    {
        await DmTask.CompletedTask;
        UnregisterSignal(parent, Dm.list(
            COMSIG_ATOM_GERM_EXPOSED,
            COMSIG_ATOM_GERM_UNEXPOSED,
            COMSIG_ATOM_EXAMINE
        ));
    }

    // tg: code/datums/components/food/decomposition.dm:71
    [SignalHandler]
    public virtual void start_timer()
    {
        // SIGNAL_HANDLER

        if (!Dm.truthy(handled)) // If maploaded, has someone touched this previously?
        {
            handled = TRUE; // First germ exposure is ignored
            return;
        }

        // If all other checks fail, then begin decomposition.
        decomp_timerid = _addtimer(Dm.@new<datum_callback>(this, nameof(decompose)), time_remaining, Dm.bitor(TIMER_STOPPABLE, TIMER_UNIQUE), file: "code/datums/components/food/decomposition.dm", line: 79);

        // Also start the stinking timer, if have stink particles
        if (stink_particles == null)
            return;

        float stink_time = max(0, time_remaining - (original_time * 0.5f));
        stink_timerid = _addtimer(Dm.@new<datum_callback>(this, nameof(stink_up)), stink_time, Dm.bitor(TIMER_STOPPABLE, TIMER_UNIQUE), file: "code/datums/components/food/decomposition.dm", line: 86);
    }

    /// Returns the time remaining in decomp, either from our potential timer or our own value, whichever is more useful
    // tg: code/datums/components/food/decomposition.dm:89
    public virtual object get_time()
    {
        if (!Dm.truthy(decomp_timerid))
            return time_remaining;
        return timeleft(decomp_timerid);
    }

    // tg: code/datums/components/food/decomposition.dm:94
    [SignalHandler]
    public virtual void remove_timer()
    {
        if (!Dm.truthy(decomp_timerid))
            return;
        time_remaining = Dm.num(timeleft(decomp_timerid));
        deltimer(decomp_timerid);
        decomp_timerid = null;
        if (!Dm.truthy(stink_timerid))
            return;
        deltimer(stink_timerid);
        stink_timerid = null;
    }

    // tg: code/datums/components/food/decomposition.dm:105
    public virtual void stink_up()
    {
        stink_timerid = null;
        // Shouldn't happen, but to be sure
        if (stink_particles == null)
            return;
        // we don't want stink lines on mobs (even though it'd be quite funny)
        // movable_parent.add_shared_particles(stink_particles, "[stink_particles]_[isitem(parent)]", isitem(parent) ? NONE :
        // PARTICLE_ATTACH_MOB): particles (a client visual) are not drawn yet.
        Dm.Deferred("code/datums/components/food/decomposition.dm:112", "stink_up: the stink lines (add_shared_particles, a client visual) (M10+)");
    }

    // tg: code/datums/components/food/decomposition.dm:114
    public virtual async DmTask decompose()
    {
        decomp_timerid = null;
        obj decomp = parent as obj; //Lets us spawn things at decomp
        if (Dm.truthy(produce_ants))
            Dm.@new<obj_effect_decal_cleanable_ants>(decomp.loc);
        if (decomp_result != null)
        {
            atom_movable result = Dm.@new(decomp_result, decomp.loc) as atom_movable;
            //make space and tranfer reagents if it has any, also let any bad result handle removing or converting the transferred reagents on its own terms
            if (Dm.truthy(result.reagents) && Dm.truthy(decomp.reagents))
            {
                await ((datum_reagents)result.reagents).clear_reagents();
                await ((datum_reagents)decomp.reagents).trans_to(result, ((datum_reagents)decomp.reagents).total_volume);
            }
            if (Dm.truthy(result._listen_lookup?[COMSIG_OBJ_DECOMPOSITION_RESULT]))
                result._SendSignal(COMSIG_OBJ_DECOMPOSITION_RESULT, Dm.list(result, decomp));
            await UrcRot.StartFood(result); // DEVIATION(DV818): moldy food gives up its contents as miasma and slurry.
        }
        decomp.visible_message(span_warning(I18n.T("[] gets overtaken by mold[]! Gross!", decomp, Dm.truthy(produce_ants) ? I18n.T(" and ants") : "")));
        qdel(decomp);
        return;
    }

    // tg: code/datums/components/food/decomposition.dm:130
    [SignalHandler]
    public virtual void examine(datum source = null, mob user = null, DmList examine_list = null)
    {
        // SIGNAL_HANDLER
        object time_d = get_time();
        float sw__1 = Dm.num(Dm.div(time_d, original_time));
        if (sw__1 >= 0.5f && sw__1 <= 0.75f) // 25% rotten
            Dm.append(examine_list, span_notice(I18n.T("[] looks kinda stale.", parent)));
        else if (sw__1 >= 0.25f && sw__1 <= 0.5f) // 50% rotten
            Dm.append(examine_list, span_notice(I18n.T("[] is starting to look pretty gross.", parent)));
        else if (sw__1 >= 0 && sw__1 <= 0.25f) // 75% rotten
            Dm.append(examine_list, span_danger(I18n.T("[] barely looks edible.", parent)));
    }
}
