using System.Globalization;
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
/// Every live tg reaction (DV801), started in a floor puddle in a booted toy room. A reaction gets its required reagents and
/// catalysts at ten times the recipe, at its required temperature, on a fresh floor tile, then half a second of ticks. The test
/// checks nothing throws, no runtime is logged, and the puddle's holder stays consistent (its total is the sum of its reagents,
/// none negative). Reactions that need a container of their own are skipped and counted. The report lists every reaction that
/// misbehaves, and the deferred tg leaves reached (Dm.Deferred: benign, but a floor reaches them).
/// </summary>
public class FloorPuddleReactionsTests
{
    private const int X = 6, Y = 4, Scale = 10;

    private readonly ITestOutputHelper _output;

    public FloorPuddleReactionsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Every_live_reaction_runs_in_a_floor_puddle_without_a_runtime()
    {
        var r = new AudioRoom(13, 9, seed: 7701);
        r.In(() => (get_area(locate(X, Y, 1)) as area).requires_power = FALSE);
        r.Step(Second);
        var types = r.In(() => Dm.each<Type>(subtypesof(typeof(datum_chemical_reaction))).Where(t => !InertSeam.IsInertType(t)).ToList());
        var bad = new List<string>();
        var deferred = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        int ran = 0, needContainer = 0, noRecipe = 0;
        foreach (Type type in types)
        {
            var reaction = r.In(() => GLOB.chemical_reactions_list[type] as datum_chemical_reaction);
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
            int runtimes = r.Room.Runtimes.Count;
            var sitesBefore = DmWorldState.Of(r.World).DeferredSites.ToHashSet();
            obj_effect_decal_cleanable_mixed_spill puddle = null;
            string fault = null;
            try
            {
                r.In(() =>
                {
                    var tile = (turf)Waiting.NoSleep(locate(X, Y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    foreach (var old in Dm.each<obj_effect_decal_cleanable_mixed_spill>(tile.contents).ToArray())
                        qdel(old);
                    puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(tile);
                    var pool = (datum_reagents)puddle.reagents;
                    pool.maximum_volume = 10000;
                    float temp = Dm.truthy(reaction.is_cold_recipe) ? max(reaction.required_temp - 1, 3) : max(reaction.required_temp + 1, T20C);
                    pool.chem_temp = temp;
                    foreach (DmList list in new[] { reaction.required_reagents, reaction.required_catalysts })
                    {
                        foreach (object reagent in Dm.each(list))
                            Waiting.NoSleep(pool.add_reagent(reagent, Dm.num(list[reagent]) * Scale, reagtemp: temp, no_react: TRUE));
                    }
                    Waiting.NoSleep(pool.handle_reactions());
                });
                r.Step(10);
                fault = r.In(() =>
                {
                    if (QDELETED(puddle))
                        return null;
                    var pool = (datum_reagents)puddle.reagents;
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
            if (r.Room.Runtimes.Count > runtimes)
                fault = (fault == null ? "" : fault + "; ") + "runtime: " + string.Join(" | ", r.Room.RuntimeText.Skip(runtimes).Take(2)).Replace('\n', ' ');
            if (fault != null)
                bad.Add($"{type.Name}: {fault}");
            foreach (string site in DmWorldState.Of(r.World).DeferredSites.Where(s => !sitesBefore.Contains(s)))
            {
                if (!deferred.TryGetValue(site, out var by))
                    deferred[site] = by = new List<string>();
                by.Add(type.Name);
            }
        }
        _output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} live reactions: {1} ran on a floor, {2} need their own container (skipped), {3} have no recipe",
            types.Count, ran, needContainer, noRecipe));
        _output.WriteLine($"{bad.Count} misbehaved:");
        foreach (string line in bad)
            _output.WriteLine("  " + line);
        _output.WriteLine($"{deferred.Count} deferred tg leaves first reached:");
        foreach (var (site, by) in deferred)
            _output.WriteLine($"  {site} <- {string.Join(", ", by.Take(3))}{(by.Count > 3 ? $" (+{by.Count - 3})" : "")}");
        Assert.True(ran > 400, $"{ran} reactions ran");
        var unknown = bad.Where(line => !KnownOnAFloor.Any(name => line.StartsWith(name + ":", StringComparison.Ordinal))).ToList();
        Assert.True(unknown.Count == 0, $"{unknown.Count} reactions newly misbehave on a floor:\n" + string.Join("\n", unknown));
    }

    // Known, not caused by the puddle. The prefactor overheat shockwave (recipes.dm explode_shockwave) lists the movables in
    // range once and throws each; an earlier throw destroys a later one (debris from earlier reactions in this shared room),
    // and tg's loop has no QDELETED check. Mimesbane and bone hurting juice ran while the air
    // subsystem's superconduction hit a null on this reused tile (LINDA_turf_tile.dm super_conduct), likely left by an earlier
    // reaction's heat.
    private static readonly string[] KnownOnAFloor =
    [
        nameof(datum_chemical_reaction_prefactor_a), nameof(datum_chemical_reaction_prefactor_a_competitive),
        nameof(datum_chemical_reaction_mimesbane), nameof(datum_chemical_reaction_bonehurtingjuice),
    ];
}
