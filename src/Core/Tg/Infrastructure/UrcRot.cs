// Anomaly Station code, not a translation of tg: rot gives off miasma and organic slurry from what the rotting thing holds (DV818).
using System.Linq;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.datum_component_urc_rot))]

namespace Anomaly.Core.Tg;

public partial class obj_effect_decal_cleanable_blood_gibs
{
    /// <summary>The units of its body's blood this gib still holds, its share noted by the spawner that made it; 0 from no body (DV818).</summary>
    public float dm_rot_stock;
}

public partial class mob_living
{
    /// <summary>Set by <c>gib</c>, the path that deletes the body, before it spawns the gibs: only then do they hold its blood (DV818).</summary>
    public bool dm_gibbing;
}

// DEVIATION(DV818): rot gives off miasma again, from the rotting thing's own stock, with organic slurry as the rest.
/// <summary>
/// In tg at the snapshot rot makes no gas (and when it did, the gas came from nothing). Here a rotting body, a dried gib from a
/// body and a moldy food item give up what they hold in bursts: part as miasma into their tile's air, at tg's
/// MIASMA_CORPSE_MOLES and MIASMA_GIBS_MOLES on average, water as vapor, the rest as organic slurry.
/// </summary>
public static class UrcRot
{
    public enum Kind { Body, Gib, Food }

    public static async DmTask StartBody(mob_living_carbon body) => await body.AddComponent(typeof(datum_component_urc_rot));

    /// <summary>A gib that came from no body holds nothing and never starts.</summary>
    public static async DmTask StartGib(obj_effect_decal_cleanable_blood_gibs gib)
    {
        if (gib.dm_rot_stock >= CHEMICAL_VOLUME_ROUNDING)
            await gib.AddComponent(typeof(datum_component_urc_rot));
    }

    public static async DmTask StartFood(atom_movable result)
    {
        if (result.reagents is datum_reagents)
            await result.AddComponent(typeof(datum_component_urc_rot));
    }

    /// <summary>
    /// Notes in <paramref name="gib"/> its share of <paramref name="source"/>'s blood: the blood volume over the gibs
    /// <paramref name="spawner"/> makes, counted as its own loop counts them. Only while the body is being gibbed away: gibs
    /// tg spawns from a mob that lives on (a vendor crush, HARS) hold nothing.
    /// </summary>
    public static void NoteGibShare(obj_effect_gibspawner spawner, mob_living source, obj_effect_decal_cleanable_blood_gibs gib)
    {
        if (source is not { dm_gibbing: true })
            return;
        float count = 0;
        for (int i = 1; i <= Dm.num(length(spawner.gibtypes)); i++)
            count += Dm.num(spawner.gibtypes[spawner.gibtypes[i]]);
        gib.dm_rot_stock = Dm.num(source.get_blood_volume()) / count;
    }

    /// <summary>What of a moldy item rots: tg's food reagents, its bad food and plain water.</summary>
    public static bool Rots(datum_reagent reagent)
        => reagent is datum_reagent_consumable or datum_reagent_toxin_bad_food || reagent.GetType() == typeof(datum_reagent_water);

    /// <summary>
    /// Whether <paramref name="source"/> lies directly on a solid floor: on its tile and not on a table there (tg's
    /// check_on_table, objs.dm:323), so its slurry pools on the floor.
    /// </summary>
    public static bool OnFloor(atom_movable source)
        => source.loc is turf_open_floor floor && !isgroundlessturf(floor) && Dm.locate<obj_structure_table>(floor) == null;
}

// DEVIATION(DV818): the port's own component behind UrcRot, one per source; its timer goes with it.
[DmPath("/datum/component/urc_rot")]
public partial class datum_component_urc_rot : datum_component
{
    public UrcRot.Kind kind;

    /// <summary>world.time of the last burp.</summary>
    public float last_burp;

    /// <summary>The units used so far and the burps fired (rotting or not): the source's ledger.</summary>
    public float dm_used;
    public int dm_burps;

    /// <summary>
    /// Slurry made but not yet placed: tg's holders count whole hundredths of a unit (CHEMICAL_VOLUME_ROUNDING), so each burp
    /// places its slurry in hundredths and the remainder joins the next burp's.
    /// </summary>
    public float dm_slurry_owed;

    public datum_component_urc_rot() => dupe_mode = COMPONENT_DUPE_UNIQUE;

    public override async DmTask<object> Initialize(params object[] __extra)
    {
        object dot = await base.Initialize();
        switch (parent)
        {
            case mob_living_carbon:
                kind = UrcRot.Kind.Body;
                break;
            case obj_effect_decal_cleanable_blood_gibs:
                kind = UrcRot.Kind.Gib;
                break;
            case atom_movable { reagents: datum_reagents }:
                kind = UrcRot.Kind.Food;
                break;
            default:
                return COMPONENT_INCOMPATIBLE;
        }
        last_burp = world.time;
        schedule();
        return dot;
    }

    private void schedule()
    {
        float low = UrcTunables.MiasmaBurpMinSeconds.Value;
        _addtimer(Dm.@new<datum_callback>(this, nameof(burp)), rand(low, max(low, UrcTunables.MiasmaBurpMaxSeconds.Value)) * SECONDS);
    }

    public async DmTask burp()
    {
        schedule();
        dm_burps++;
        float elapsed = (world.time - last_burp) / SECONDS;
        last_burp = world.time;
        var source = (atom_movable)parent;
        var holder = source.reagents as datum_reagents;
        if (kind != UrcRot.Kind.Food)
        {
            // a revived body has lost tg's rot: the source ends
            if (source.GetComponent(typeof(datum_component_rot)) is not datum_component_rot rot)
            {
                qdel(this);
                return;
            }
            if (!Dm.truthy(rot.active) || world.time - Dm.num(rot.start_time) < rot.start_delay)
                return;
        }
        if (get_turf(source) is not turf_open { air: datum_gas_mixture air } tile
            || (kind == UrcRot.Kind.Body ? HAS_TRAIT(source, TRAIT_STASIS) : Dm.num(air.temperature) <= T0C - 10)
            || holder != null && Dm.truthy(Dm.bitand(holder.flags, NO_REACT)))
            return;

        float unitsPerMole = UrcTunables.MiasmaUnitsPerMole.Value;
        var (rate, share) = kind == UrcRot.Kind.Body
            ? (MIASMA_CORPSE_MOLES, UrcTunables.MiasmaBodyShare.Value)
            : (MIASMA_GIBS_MOLES, UrcTunables.MiasmaShare.Value);
        var rotting = kind == UrcRot.Kind.Food ? Dm.each_cast<datum_reagent>(holder.reagent_list).Where(UrcRot.Rots).ToArray() : null;
        var body = source as mob_living_carbon;
        var gib = source as obj_effect_decal_cleanable_blood_gibs;
        float stock = kind switch
        {
            UrcRot.Kind.Body => Dm.num(body.get_blood_volume()),
            UrcRot.Kind.Gib => gib.dm_rot_stock,
            _ => rotting.Sum(r => Dm.num(r.volume)),
        };
        float used = min(stock, rate * unitsPerMole / share * elapsed);
        bool onFloor = UrcRot.OnFloor(source);
        // a body's slurry stays in its bloodstream off the floor: use no more than the slurry that fits
        if (kind == UrcRot.Kind.Body && !onFloor && share < 1)
            used = max(0, min(used, (holder.maximum_volume - holder.total_volume) / (1 - share)));

        float water = 0;
        switch (kind)
        {
            case UrcRot.Kind.Body:
                body.set_blood_volume(stock - used);
                break;
            case UrcRot.Kind.Gib:
                gib.dm_rot_stock -= used;
                break;
            default:
                foreach (var (type, amount) in rotting.Select(r => (r.GetType(), Dm.num(r.volume) * used / stock)).ToArray())
                {
                    if (type == typeof(datum_reagent_water))
                        water = amount;
                    await holder.remove_reagent(type, amount);
                }
                break;
        }
        dm_used += used;

        float left = stock - used, rest = used - water, made = rest * (1 - share) + dm_slurry_owed;
        float slurry = MathF.Floor(made / CHEMICAL_VOLUME_ROUNDING) * CHEMICAL_VOLUME_ROUNDING;
        dm_slurry_owed = made - slurry;
        if (slurry > 0)
        {
            float back = slurry;
            if (onFloor)
            {
                var landing = Dm.@new<datum_reagents>(slurry, NO_REACT);
                await landing.add_reagent(typeof(datum_reagent_yuck), slurry, reagtemp: Dm.num(air.temperature));
                await FloorPuddle.KeepOnFloor(source.loc, landing);
                back = Dm.num(landing.total_volume);
                qdel(landing);
            }
            else if (holder != null)
            {
                await holder.add_reagent(typeof(datum_reagent_yuck), slurry, reagtemp: holder.chem_temp);
                back = 0;
            }
            // what no tile had room for goes back where it came from
            if (back > 0)
            {
                float room = holder == null ? 0 : min(back, holder.maximum_volume - holder.total_volume);
                if (room > 0)
                    await holder.add_reagent(typeof(datum_reagent_yuck), room, reagtemp: holder.chem_temp);
                left += back - room;
                dm_used -= back - room;
                if (kind == UrcRot.Kind.Body)
                    body.set_blood_volume(left);
                else if (kind == UrcRot.Kind.Gib)
                    gib.dm_rot_stock = left;
            }
        }
        var gases = new List<string>();
        if (rest > 0)
            gases.Add(Dm.text("[]=[]", GAS_MIASMA, rest * share / unitsPerMole));
        if (water > 0)
            gases.Add(Dm.text("[]=[]", GAS_WATER_VAPOR, water / FloorPuddle.UnitsPerMole));
        if (gases.Count > 0)
            tile.atmos_spawn_air(Dm.text("[];TEMP=[]", string.Join(";", gases), air.temperature));
        if (left < CHEMICAL_VOLUME_ROUNDING)
            qdel(this);
    }
}
