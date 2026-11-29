using System.Globalization;
using System.Text;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;
using static Anomaly.Core.Tests.Gaps.GapsHarness;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// Every live tg reaction (DV801), started in a floor puddle, each in a freshly booted toy room of its own with one player in
/// a corner to hear it. A reaction gets its required reagents and catalysts at ten times the recipe, at its required
/// temperature, then half a second of ticks. The test checks nothing throws, no runtime is logged, and the puddle's holder
/// stays consistent (its total is the sum of its reagents, none negative). Reactions that need a container of their own are
/// skipped and counted. As a by-product it records, per reaction, what went in, what was left, the temperature and what the
/// room shows afterwards (explosion, smoke, foam, fire, gas, things spawned, turfs changed, sounds heard, deferred tg leaves
/// reached); set ANOMALY_REACTIONS_TABLE to a file path to have those rows written there as CSV.
/// </summary>
public class FloorPuddleReactionsTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4, Scale = 10;

    private readonly ITestOutputHelper _output;

    public FloorPuddleReactionsTests(ITestOutputHelper output) => _output = output;

    private sealed record RoomState(Dictionary<long, Type> Movables, Type[] Turfs, Dictionary<string, float> Gas, float Explosions);

    private static RoomState Snapshot()
    {
        var movables = new Dictionary<long, Type>();
        var turfs = new Type[Width * Height];
        var gas = new Dictionary<string, float>(StringComparer.Ordinal);
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
            {
                turf t = locate(x, y, 1);
                turfs[(x - 1) * Height + y - 1] = t.GetType();
                foreach (atom_movable m in Dm.each<atom_movable>(t.contents))
                    movables[m.dm_id] = m.GetType();
                if (t is turf_open { air: datum_gas_mixture air })
                    foreach (object g in Dm.each(air.moles))
                        gas[Short((Type)g)] = gas.GetValueOrDefault(Short((Type)g)) + Dm.num(air.moles[g]);
            }
        return new RoomState(movables, turfs, gas, SSexplosions?.explosion_index ?? 0);
    }

    private static string Short(Type type) => (DmTypes.PathOf(type) ?? type.Name).Replace("/datum/reagent/", "").Replace("/datum/gas/", "");

    private static string Csv(object value)
    {
        string s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        return s.IndexOfAny([',', '"', '\n']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    [Fact]
    public void Every_live_reaction_runs_in_a_floor_puddle_without_a_runtime()
    {
        var census = new AudioRoom(Width, Height, seed: 7701);
        var types = census.In(() => Dm.each<Type>(subtypesof(typeof(datum_chemical_reaction))).Where(t => !InertSeam.IsInertType(t)).ToList());
        var bad = new List<string>();
        var deferred = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var rows = new StringBuilder("reaction,path,in,left,temp_before,temp_after,explosion,smoke,foam,fire,gas,items,mobs,other_objects,removed,turfs_changed,sounds,deferred,fault\n");
        int ran = 0, needContainer = 0, noRecipe = 0;
        foreach (Type type in types)
        {
            var reaction = census.In(() => GLOB.chemical_reactions_list[type] as datum_chemical_reaction);
            if (reaction == null || !Dm.truthy(length(reaction.required_reagents)))
            {
                noRecipe++;
                continue;
            }
            if (reaction.required_container != null)
            {
                needContainer++;
                continue;
            }
            var r = new AudioRoom(Width, Height, seed: 7701);
            r.In(() => (get_area(locate(X, Y, 1)) as area).requires_power = FALSE);
            var listener = r.Join(1, 1, "listener");
            r.Step(Second);
            reaction = r.In(() => GLOB.chemical_reactions_list[type] as datum_chemical_reaction);
            var sitesBefore = DmWorldState.Of(r.World).DeferredSites.ToHashSet();
            int heardBefore = r.Sounds.Heard.Count;
            obj_effect_decal_cleanable_mixed_spill puddle = null;
            string fault = null, input = "", left = "";
            float tempBefore = 0, tempAfter = float.NaN;
            RoomState before = null, after = null;
            try
            {
                r.In(() =>
                {
                    var tile = locate(X, Y, 1) is turf_open_floor_iron iron ? iron : (turf)Waiting.NoSleep(locate(X, Y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    before = Snapshot();
                    puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(tile);
                    var pool = (datum_reagents)puddle.reagents;
                    pool.maximum_volume = 10000;
                    tempBefore = Dm.truthy(reaction.is_cold_recipe) ? max(reaction.required_temp - 1, 3) : max(reaction.required_temp + 1, T20C);
                    pool.chem_temp = tempBefore;
                    var added = new List<string>();
                    foreach (DmList list in new[] { reaction.required_reagents, reaction.required_catalysts })
                    {
                        foreach (object reagent in Dm.each(list))
                        {
                            float units = Dm.num(list[reagent]) * Scale;
                            added.Add($"{Short((Type)reagent)} {units.ToString(CultureInfo.InvariantCulture)}");
                            Waiting.NoSleep(pool.add_reagent(reagent, units, reagtemp: tempBefore, no_react: TRUE));
                        }
                    }
                    input = string.Join("; ", added);
                    Waiting.NoSleep(pool.handle_reactions());
                });
                r.Step(10);
                fault = r.In(() =>
                {
                    after = Snapshot();
                    if (QDELETED(puddle))
                    {
                        left = "(puddle gone)";
                        return null;
                    }
                    var pool = (datum_reagents)puddle.reagents;
                    tempAfter = pool.chem_temp;
                    left = string.Join("; ", Dm.each_cast<datum_reagent>(pool.reagent_list).Select(x => $"{Short(x.GetType())} {Math.Round(Dm.num(x.volume), 2).ToString(CultureInfo.InvariantCulture)}"));
                    float sum = 0;
                    foreach (datum_reagent reagent in Dm.each_cast<datum_reagent>(pool.reagent_list))
                    {
                        float volume = Dm.num(reagent.volume);
                        if (volume < 0 || float.IsNaN(volume))
                            return $"reagent {reagent.GetType().Name} has volume {volume}";
                        sum += volume;
                    }
                    return Math.Abs(sum - pool.total_volume) > 0.05f ? $"total {pool.total_volume} but its reagents sum to {sum}" : null;
                });
            }
            catch (Exception e)
            {
                fault = $"threw {e.GetType().Name}: {e.Message}";
            }
            ran++;
            if (r.Room.Runtimes.Count > 0)
                fault = (fault == null ? "" : fault + "; ") + "runtime: " + string.Join(" | ", r.Room.RuntimeText.Take(2)).Replace('\n', ' ');
            if (fault != null)
                bad.Add($"{type.Name}: {fault}");
            var sites = DmWorldState.Of(r.World).DeferredSites.Where(s => !sitesBefore.Contains(s)).ToList();
            foreach (string site in sites)
            {
                if (!deferred.TryGetValue(site, out var by))
                    deferred[site] = by = new List<string>();
                by.Add(type.Name);
            }

            // What the room shows afterwards, compared with just before the puddle was made.
            after ??= before;
            List<Type> born = after == null ? [] : after.Movables.Where(m => !before.Movables.ContainsKey(m.Key) && m.Key != puddle?.dm_id).Select(m => m.Value).ToList();
            string Names(IEnumerable<Type> of) => string.Join("; ", of.GroupBy(t => Short(t)).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key));
            bool Is(Type t, Type of) => of.IsAssignableFrom(t);
            List<string> gas = after == null ? [] : after.Gas.Where(g => g.Value - before.Gas.GetValueOrDefault(g.Key) > 0.01f)
                .Select(g => $"{g.Key} +{Math.Round(g.Value - before.Gas.GetValueOrDefault(g.Key), 2).ToString(CultureInfo.InvariantCulture)}").ToList();
            int removed = after == null ? 0 : before.Movables.Keys.Count(id => !after.Movables.ContainsKey(id) && id != listener.dm_id);
            int turfsChanged = after == null ? 0 : before.Turfs.Where((t, i) => t != after.Turfs[i]).Count();
            var heard = r.Sounds.Heard.Skip(heardBefore).Select(h => h.File).Where(f => f != null).Distinct().ToList();
            rows.Append(string.Join(",", new object[]
            {
                type.Name.Replace("datum_chemical_reaction_", ""), DmTypes.PathOf(type), input, left,
                tempBefore, float.IsNaN(tempAfter) ? "" : tempAfter,
                after != null && after.Explosions > before.Explosions ? "yes" : "",
                Names(born.Where(t => t.Name.StartsWith("obj_effect_particle_effect_fluid_smoke", StringComparison.Ordinal))),
                Names(born.Where(t => t.Name.StartsWith("obj_effect_particle_effect_fluid_foam", StringComparison.Ordinal))),
                Names(born.Where(t => Is(t, typeof(obj_effect_hotspot)))),
                string.Join("; ", gas),
                Names(born.Where(t => Is(t, typeof(obj_item)))),
                Names(born.Where(t => Is(t, typeof(mob)))),
                Names(born.Where(t => !Is(t, typeof(obj_item)) && !Is(t, typeof(mob)) && !Is(t, typeof(obj_effect_hotspot))
                    && !t.Name.StartsWith("obj_effect_particle_effect_fluid_smoke", StringComparison.Ordinal) && !t.Name.StartsWith("obj_effect_particle_effect_fluid_foam", StringComparison.Ordinal))),
                removed, turfsChanged, string.Join("; ", heard), string.Join("; ", sites), fault ?? "",
            }.Select(Csv))).Append('\n');
        }
        _output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} live reactions: {1} ran on a floor, {2} need their own container (skipped), {3} have no recipe",
            types.Count, ran, needContainer, noRecipe));
        _output.WriteLine($"{bad.Count} misbehaved:");
        foreach (string line in bad)
            _output.WriteLine("  " + line);
        _output.WriteLine($"{deferred.Count} deferred tg leaves reached:");
        foreach (var (site, by) in deferred)
            _output.WriteLine($"  {site} <- {string.Join(", ", by.Take(3))}{(by.Count > 3 ? $" (+{by.Count - 3})" : "")}");
        if (Environment.GetEnvironmentVariable("ANOMALY_REACTIONS_TABLE") is { Length: > 0 } table)
            System.IO.File.WriteAllText(table, rows.ToString(), new UTF8Encoding(false));
        Assert.True(ran > 400, $"{ran} reactions ran");
        var unknown = bad.Where(line => !KnownOnAFloor.Any(name => line.StartsWith(name + ":", StringComparison.Ordinal))).ToList();
        Assert.True(unknown.Count == 0, $"{unknown.Count} reactions newly misbehave on a floor:\n" + string.Join("\n", unknown));
    }

    // Known, not caused by the puddle, and seen only when reactions shared one room: none of them faults in a room of its own.
    // The prefactor overheat shockwave (recipes.dm explode_shockwave) lists the movables in range once and throws each, so an
    // earlier throw can destroy a later one (tg's loop has no QDELETED check); mimesbane and bone hurting juice ran while the
    // air subsystem's superconduction hit a null on a reused tile (LINDA_turf_tile.dm super_conduct). They stay listed so
    // that a shared room, if one returns, does not fail on them.
    private static readonly string[] KnownOnAFloor =
    [
        nameof(datum_chemical_reaction_prefactor_a), nameof(datum_chemical_reaction_prefactor_a_competitive),
        nameof(datum_chemical_reaction_mimesbane), nameof(datum_chemical_reaction_bonehurtingjuice),
    ];
}
