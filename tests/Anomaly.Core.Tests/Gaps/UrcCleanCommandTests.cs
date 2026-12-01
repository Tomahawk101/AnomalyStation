using System.Diagnostics;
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
/// DV848: the dev command <c>clean</c> washes every tile of an area or a whole level with tg's mop wash (<c>CLEAN_SCRUB</c>, acid
/// coats included) and deletes any URC puddle, powder pile or fuel pool left, <c>dev.clean_tiles_per_tick</c> tiles a tick
/// through the scheduler, one clean at a time. The replies after the first go to the world log from the console.
/// </summary>
public class UrcCleanCommandTests
{
    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice);

    private readonly ITestOutputHelper _output;

    public UrcCleanCommandTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static turf_open_floor Floor(int x, int y) => (turf_open_floor)locate(x, y, 1);

    /// <summary>A room of iron floor whose world log lines from the clean land in <paramref name="log"/>.</summary>
    private static AudioRoom Room(int width, int height, ulong seed, List<string> log)
    {
        var r = new AudioRoom(width, height, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= width; x++)
                for (int y = 1; y <= height; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
            DmWorldState.Current.WorldLog = line => { if (line.Contains("clean", StringComparison.Ordinal)) log.Add(line); };
        });
        r.Step(Second);
        return r;
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle(int x, int y, float units = 10)
    {
        var puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(x, y));
        Waiting.NoSleep(Holder(puddle).add_reagent(Juice, units));
        return puddle;
    }

    /// <summary>A beaker of <paramref name="units"/> of <paramref name="reagent"/> splashed on (x, y), then taken away.</summary>
    private static void Splash(int x, int y, Type reagent, float units)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(x, y));
        Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        Waiting.NoSleep(beaker.splash_reagents(Floor(x, y)));
        qdel(beaker);
    }

    private static IEnumerable<turf> Square(int cx, int cy, int r) =>
        Enumerable.Range(cx - r, 2 * r + 1).SelectMany(x => Enumerable.Range(cy - r, 2 * r + 1).Select(y => locate(x, y, 1))).Where(t => t != null);

    private static int Mess(IEnumerable<turf> tiles) => tiles.Sum(t => Dm.each<obj_effect_decal_cleanable>(t.contents).Count()
        + (t.GetComponent(typeof(datum_component_acid)) is datum_component_acid coat && !QDELETED(coat) ? 1 : 0));

    private static int Puddles(IEnumerable<turf> tiles) => tiles.Count(t => FloorPuddle.On(t) != null);

    [Fact]
    public void K1_a_radius_two_clean_takes_every_kind_of_mess_and_counts_it()
    {
        var log = new List<string>();
        var r = Room(13, 9, 8481, log);
        string first = r.In(() =>
        {
            Puddle(5, 5);
            Splash(6, 5, typeof(datum_reagent_consumable_sugar), 10);
            Splash(4, 5, typeof(datum_reagent_fuel), 10);
            Splash(5, 6, typeof(datum_reagent_ants), 5);
            Dm.@new<obj_effect_decal_cleanable_blood>(Floor(5, 4));
            Waiting.NoSleep(Floor(6, 6).acid_act(10, 20));
            Assert.NotNull(PowderPile.On(Floor(6, 5)));
            Assert.NotNull(Dm.locate<obj_effect_decal_cleanable_fuel_pool>(Floor(4, 5)));
            Assert.NotNull(Dm.locate<obj_effect_decal_cleanable_ants>(Floor(5, 6)));
            _output.WriteLine($"K1: before, {Mess(Square(5, 5, 2))} messes within 2 tiles");
            return DevCommands.Clean(locate(5, 5, 1), 2);
        });
        r.Step(2);
        r.In(() =>
        {
            _output.WriteLine($"K1: {first}");
            _output.WriteLine($"K1: {string.Join(" / ", log)}; after, {Mess(Square(5, 5, 2))} messes");
            Assert.StartsWith("cleaning 25 tiles in about ", first);
            Assert.EndsWith(" s (200 a tick)", first);
            Assert.Equal(0, Mess(Square(5, 5, 2)));
            string done = Assert.Single(log, l => l.StartsWith("cleaned ", StringComparison.Ordinal));
            Assert.StartsWith("cleaned 25 tiles: 1 puddles (10 u), 1 piles (", done);
            Assert.Contains("), 1 fuel pools (", done);
            Assert.EndsWith(" u), 1 decals, 1 splatters, 1 acid coats", done);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K2_a_puddle_three_tiles_away_stays_with_radius_two()
    {
        var log = new List<string>();
        var r = Room(13, 9, 8482, log);
        var (near, far) = r.In(() => (Puddle(6, 5), Puddle(8, 5)));
        r.In(() => DevCommands.Clean(locate(5, 5, 1), 2));
        r.Step(2);
        r.In(() =>
        {
            _output.WriteLine($"K2: {string.Join(" / ", log)}");
            Assert.True(QDELETED(near));
            Assert.False(QDELETED(far));
            Assert.Equal(10, Holder(far).total_volume, 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K3_radius_zero_cleans_only_the_centre_tile()
    {
        var log = new List<string>();
        var r = Room(13, 9, 8483, log);
        var (centre, beside) = r.In(() => (Puddle(5, 5), Puddle(6, 5)));
        string first = r.In(() => DevCommands.Clean(locate(5, 5, 1), 0));
        r.Step(2);
        r.In(() =>
        {
            _output.WriteLine($"K3: {first} / {string.Join(" / ", log)}");
            Assert.StartsWith("cleaning 1 tiles", first);
            Assert.True(QDELETED(centre));
            Assert.False(QDELETED(beside));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K4_items_on_a_cleaned_tile_are_untouched()
    {
        var log = new List<string>();
        var r = Room(13, 9, 8484, log);
        var beaker = r.In(() =>
        {
            Puddle(5, 5);
            var b = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(5, 5));
            Waiting.NoSleep(Holder(b).add_reagent(Juice, 10));
            DevCommands.Clean(locate(5, 5, 1), 1);
            return b;
        });
        r.Step(2);
        r.In(() =>
        {
            _output.WriteLine($"K4: {string.Join(" / ", log)}; beaker {Holder(beaker).total_volume} u at ({beaker.x},{beaker.y})");
            Assert.Null(FloorPuddle.On(Floor(5, 5)));
            Assert.False(QDELETED(beaker));
            Assert.Same(Floor(5, 5), beaker.loc);
            Assert.Equal(10, Holder(beaker).total_volume, 4);
        });
        r.AssertNoRuntimes();
    }

    private const int Big = 45, Cx = 22, Cy = 22, Radius = 20, Area = 41 * 41, EveryFifth = (Area + 4) / 5;

    /// <summary>The 45 x 45 room with a puddle on every fifth tile of the 41 x 41 area round (22, 22), in the clean's own order.</summary>
    private static AudioRoom Field(ulong seed, List<string> log)
    {
        var r = Room(Big, Big, seed, log);
        r.In(() =>
        {
            for (int i = 0; i < Area; i += 5)
                Puddle(Cx - Radius + i % 41, Cy - Radius + i / 41, 5);
            Assert.True(UrcTunables.Set(r.World, UrcTunables.DevCleanTilesPerTick, 200));
        });
        return r;
    }

    [Fact]
    public void K6_a_radius_twenty_clean_runs_two_hundred_tiles_a_batch_in_nine_batches()
    {
        var log = new List<string>();
        var r = Field(8486, log);
        string first = r.In(() =>
        {
            Assert.Equal(EveryFifth, Puddles(Square(Cx, Cy, Radius)));
            return DevCommands.Clean(locate(Cx, Cy, 1), Radius);
        });
        var costs = new List<double>();
        var remaining = new List<int>();
        for (int tick = 0; tick < 20 && !log.Any(l => l.StartsWith("cleaned ", StringComparison.Ordinal)); tick++)
        {
            var watch = Stopwatch.StartNew();
            r.Step();
            costs.Add(watch.Elapsed.TotalMilliseconds);
            remaining.Add(r.In(() => Puddles(Square(Cx, Cy, Radius))));
        }
        _output.WriteLine($"K6: {first}");
        _output.WriteLine($"K6: puddles left after each tick {string.Join(", ", remaining)}");
        _output.WriteLine($"K6: tick costs (ms) {string.Join(", ", costs.Select(c => c.ToString("0.00")))}; largest {costs.Max():0.00}");
        _output.WriteLine($"K6: {string.Join(" / ", log)}");
        // a batch is a tick whose puddles dropped; tg's stoplag waits longer while the MC runs behind, so some ticks hold none
        var drops = remaining.Prepend(EveryFifth).Zip(remaining, (was, now) => was - now).Where(d => d > 0).ToList();
        _output.WriteLine($"K6: {drops.Count} batches in {remaining.Count} ticks, puddles each {string.Join(", ", drops)}");
        Assert.Equal(EveryFifth - 40, remaining[0]); // the first 200 tiles hold every fifth: 40 puddles
        Assert.Equal((Area + 199) / 200, drops.Count);
        Assert.All(drops.SkipLast(1), d => Assert.Equal(40, d));
        Assert.Equal(0, remaining[^1]);
        Assert.StartsWith(Inv($"cleaned {Area} tiles: {EveryFifth} puddles ({EveryFifth * 5} u)"), Assert.Single(log));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K7_a_second_clean_is_refused_while_one_runs_and_stop_ends_it_after_its_batch()
    {
        var log = new List<string>();
        var r = Field(8487, log);
        r.In(() => DevCommands.Clean(locate(Cx, Cy, 1), Radius));
        r.Step();
        string refused = r.In(() => DevCommands.Clean(locate(Cx, Cy, 1), 3));
        string stopped = r.In(DevCommands.CleanStop);
        r.Step(5);
        r.In(() =>
        {
            _output.WriteLine($"K7: {refused}");
            _output.WriteLine($"K7: {stopped}; puddles left 5 ticks later {Puddles(Square(Cx, Cy, Radius))}; log {string.Join(" / ", log)}");
            Assert.Equal(Inv($"a clean is running: 200 of {Area} tiles; clean stop ends it"), refused);
            Assert.StartsWith("clean stopped: 200 tiles: 40 puddles (200 u)", stopped);
            Assert.Equal(EveryFifth - 40, Puddles(Square(Cx, Cy, Radius)));
            Assert.Empty(log);
            Assert.Equal("no clean is running", DevCommands.CleanStop());
            Assert.StartsWith("cleaning 49 tiles", DevCommands.Clean(locate(Cx, Cy, 1), 3));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K8_clean_all_cleans_every_tile_of_the_level()
    {
        var log = new List<string>();
        var r = Field(8488, log);
        var (tiles, first) = r.In(() =>
        {
            Puddle(1 + 1, Big - 1); // outside the field, in the room's corner
            int count = (int)Dm.num(Dm.world.maxx) * (int)Dm.num(Dm.world.maxy);
            return (count, DevCommands.CleanAll(1));
        });
        int ticks = 0;
        while (ticks < 40 && log.Count == 0)
        {
            r.Step();
            ticks++;
        }
        r.In(() =>
        {
            var level = Enumerable.Range(1, (int)Dm.num(Dm.world.maxx)).SelectMany(x => Enumerable.Range(1, (int)Dm.num(Dm.world.maxy)).Select(y => locate(x, y, 1)));
            _output.WriteLine($"K8: {first}; {tiles} tiles in {ticks} ticks (expected {(tiles + 199) / 200}); {string.Join(" / ", log)}");
            Assert.InRange(ticks, (tiles + 199) / 200, 2 * ((tiles + 199) / 200));
            Assert.Equal(0, Puddles(level));
            Assert.StartsWith(Inv($"cleaned {tiles} tiles: {EveryFifth + 1} puddles"), Assert.Single(log));
        });
        r.AssertNoRuntimes();
    }

    private static string Inv(FormattableString s) => s.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
