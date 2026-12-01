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
/// DV817 through a real server, in MetaStation's janitor closet: the console's <c>urc puddle.capacity 40</c> during a round
/// makes a player's 50 u splash fill one tile to 40 and spread the rest (no stock container holds 60 u), and <c>urc boil /datum/reagent/water 350</c> changes the water rule live (T11). Every
/// change to the world is a console command or the player's own action, so the recorded round replays to the same hash.
/// </summary>
public class UrcTunablesGameplayTests(ITestOutputHelper output)
{
    private const int X = 150, Y = 107;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    [MetaServerFact]
    public void A_capacity_set_from_the_console_spreads_a_players_splash_and_the_round_replays_to_the_same_hash()
    {
        CommandLog log;
        ulong hash;
        long end;
        using (var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 817, TimeoutSteps = 12000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false))
        {
            RealHeadlessWorld.Player chemist = w.Join("Chemist");
            w.Run(10);
            int runtimes = w.World.RuntimeErrorCount; // MetaStation's own, before the test (PuddleVomitGameplayTests)
            // The player stands at (149,107) in the closet and splashes the floor east of them, (150,107).
            foreach (string line in new[]
            {
                "teleport Chemist 149 107",
                "give Chemist /obj/item/reagent_containers/cup/beaker/large/epinephrine",
                "urc puddle.capacity 40", "urc boil /datum/reagent/water 350",
            })
                w.Host.EnqueueConsoleLine(line);
            w.Run(20);
            chemist.Session.ToggleCombatMode();
            w.Run(20);
            Assert.True(chemist.Session.Click(new ClickTarget(TargetKind.Turf, 0, X, Y, 1), ClickButton.Right, ClickModifiers.None));
            w.Run(40);
            output.WriteLine(w.Out.ToString());
            Assert.Contains("puddle.capacity = 40 u", w.Out.ToString());
            Assert.Contains("/datum/reagent/water now boils at 350 K", w.Out.ToString());
            using (w.World.Enter())
            {
                var mine = FloorPuddle.On(locate(X, Y, 1));
                Assert.NotNull(mine);
                var around = new[] { (X - 1, Y), (X + 1, Y), (X, Y - 1), (X, Y + 1) }
                    .Select(t => FloorPuddle.On(locate(t.Item1, t.Item2, 1))).Where(p => p != null).ToList();
                output.WriteLine($"puddles: {Holder(mine).total_volume} u at ({X},{Y}); beside it {string.Join(", ", around.Select(p => $"{Holder(p).total_volume} u at ({p.x},{p.y})"))}");
                Assert.Equal(40, Holder(mine).total_volume, 0.01f);
                Assert.NotEmpty(around);
                Assert.Equal(10, around.Sum(p => Holder(p).total_volume), 0.05f); // three shares, each rounded by the holder
                Assert.Equal(350, BoilTable.Current.Rules.Single(r => r.Reagent == typeof(datum_reagent_water)).Boils);
            }
            w.Host.RequestStop();
            for (int i = 0; i < 10 && !w.Host.Finished; i++)
                w.Run(1);
            Assert.True(w.Host.Finished);
            (hash, end) = (w.Host.FinalHash, w.Host.Tick);
            log = CommandLog.Parse(w.Host.Log.ToText(), out string error);
            Assert.Null(error);
            output.WriteLine(w.Err.ToString());
            Assert.Equal(0, w.World.RuntimeErrorCount - runtimes);
        }

        using var replay = new ServerHost(log.ReplayConfig(), replay: log, strictNotTranslated: false);
        SoundLengths.Install(replay.World, RigSoundLengths.Lengths); // the live world's table (RealHeadlessWorld)
        RunResult result = replay.Run(FastForwardPacer.Instance);
        output.WriteLine($"live {hash:X16} at {end}, replay {result.FinalHash:X16} at {result.Tick}");
        Assert.Equal(end, result.Tick);
        Assert.Equal(hash, result.FinalHash);
        using (replay.World.Enter())
            Assert.Equal(40, UrcTunables.PuddleCapacity.Value);
    }
}
