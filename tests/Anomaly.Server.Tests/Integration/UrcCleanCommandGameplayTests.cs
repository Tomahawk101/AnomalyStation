using System.Diagnostics;
using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV848 through a real server. G1: on the puddle bench, with dev commands on, the Chemist splashes orange juice and sugar on the
/// pen's two floor tiles and types <c>clean 2</c>: both are gone and the final reply counts them. G2: <c>clean all 1</c> from the
/// server console on MetaStation runs in batches of <c>dev.clean_tiles_per_tick</c>; the server keeps ticking at its pace.
/// </summary>
public class UrcCleanCommandGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice), Sugar = typeof(datum_reagent_consumable_sugar);

    [Fact]
    public void G1_a_player_splashes_juice_and_sugar_and_cleans_them_with_clean_2()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(848, config: new ServerConfig
        {
            Seed = 7, RoomWidth = 24, RoomHeight = 24, Console = false, StatusEveryTicks = 100000, MoveSpeedScale = 1f, DevCommands = true,
        });
        var texts = new List<string>();
        b.Player.Client.ServerTextReceived += t => texts.Add(System.Net.WebUtility.HtmlDecode(t.Html));
        int runtimes;
        using (b.World.World.Enter())
            runtimes = b.World.World.RuntimeErrorCount;
        b.Beaker((Juice, 20));
        b.Splash();
        // the Chemist steps onto the juice to reach the far tile
        using (b.World.World.Enter())
            Waiting.NoSleep(b.Me.forceMove(locate(11, 10, 1)));
        b.Beaker((Sugar, 20));
        b.Splash(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1));
        using (b.World.World.Enter())
        {
            output.WriteLine($"G1: before, puddle {Units(FloorPuddle.On(locate(11, 10, 1)))} u at (11,10), pile {Units(PowderPile.On(locate(12, 10, 1)))} u at (12,10)");
            Assert.Equal(20, Units(FloorPuddle.On(locate(11, 10, 1))), 0.01f);
            Assert.Equal(20, Units(PowderPile.On(locate(12, 10, 1))), 0.01f);
        }
        b.Player.Session.DevCommand("clean 2");
        b.World.Run(Second);
        using (b.World.World.Enter())
        {
            output.WriteLine("G1: replies: " + string.Join(" / ", texts));
            foreach (turf t in new[] { locate(10, 10, 1), locate(11, 10, 1), locate(12, 10, 1) })
            {
                Assert.Null(FloorPuddle.On(t));
                Assert.Null(PowderPile.On(t));
            }
            Assert.Contains(texts, t => t.StartsWith("cleaning 25 tiles in about ", StringComparison.Ordinal));
            Assert.Contains(texts, t => t.StartsWith("cleaned 25 tiles: 1 puddles (20 u), 1 piles (20 u), 0 fuel pools (0 u)", StringComparison.Ordinal));
            Assert.Equal(runtimes, b.World.World.RuntimeErrorCount);
        }
    }

    private static float Units(atom a) => a?.reagents is datum_reagents r ? r.total_volume : 0;

    [MetaServerFact]
    public void G2_clean_all_on_metastation_runs_in_batches_without_stalling_the_server()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 848, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        w.Join("Janitor");
        w.Run(10);
        int tiles, runtimes;
        using (w.World.Enter())
        {
            tiles = (int)Dm.num(Dm.world.maxx) * (int)Dm.num(Dm.world.maxy);
            runtimes = w.World.RuntimeErrorCount;
        }
        int batch = (int)UrcTunables.DevCleanTilesPerTick.Default, expected = (tiles + batch - 1) / batch;
        // the same number of ticks without a clean first: the server's own pace on this map
        var before = Ticks(w, expected);
        w.Host.EnqueueConsoleLine("clean all 1");
        var during = new List<double>();
        string done = Inv($"cleaned {tiles} tiles:");
        for (int tick = 0; tick < 2 * expected + 40 && !w.Out.ToString().Contains(done, StringComparison.Ordinal); tick++)
            during.AddRange(Ticks(w, 1));
        string console = w.Out.ToString();
        double median = Percentile(during, 0.5), p95 = Percentile(during, 0.95), largest = during.Max();
        double baseMedian = Percentile(before, 0.5), baseP95 = Percentile(before, 0.95), baseLargest = before.Max();
        output.WriteLine(string.Join("\n", console.Split('\n').Where(l => l.Contains("clean", StringComparison.Ordinal))));
        output.WriteLine(Inv($"G2: {tiles} tiles, {batch} a tick, {during.Count} ticks to the finish line (expected about {expected})"));
        output.WriteLine(Inv($"G2: tick ms without the clean: median {baseMedian:0.00}, p95 {baseP95:0.00}, largest {baseLargest:0.00}, {before.Count(t => t > 2 * baseMedian)} of {before.Count} over twice the median; during it: median {median:0.00}, p95 {p95:0.00}, largest {largest:0.00}, {during.Count(t => t > 2 * median)} of {during.Count} over twice the median"));
        Assert.Contains(done, console);
        Assert.Contains(Inv($"cleaning {tiles} tiles in about "), console);
        Assert.Contains(Inv($"of {tiles} tiles"), console); // a progress line
        Assert.InRange(during.Count, expected, 2 * expected); // a batch a tick, or fewer while tg's stoplag backs off
        // MetaStation's own ticks spike (GC, subsystems, a busy machine) without a clean, so the clean is held to the server's own
        // pace: the typical tick and the slow ticks (95th percentile) each stay within twice the ones without it. A single largest
        // tick is noise and is only printed.
        Assert.True(median <= 2 * baseMedian, Inv($"the median tick went from {baseMedian:0.00} to {median:0.00} ms"));
        Assert.True(p95 <= 2 * baseP95, Inv($"the 95th-percentile tick went from {baseP95:0.00} to {p95:0.00} ms"));
        using (w.World.Enter())
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }

    private static List<double> Ticks(RealHeadlessWorld w, int count)
    {
        var costs = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            var watch = Stopwatch.StartNew();
            w.Run(1);
            costs.Add(watch.Elapsed.TotalMilliseconds);
        }
        return costs;
    }

    /// <summary>The value at <paramref name="share"/> of the sorted ticks (nearest rank): 0.5 the median, 0.95 the 95th percentile.</summary>
    private static double Percentile(List<double> values, double share)
    {
        var sorted = values.Order().ToList();
        return sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * share))];
    }

    private static string Inv(FormattableString s) => s.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
