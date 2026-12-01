using System.Diagnostics;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;
using Pen = Anomaly.Server.Tests.Integration.FloorPuddleGameplayTests.Pen;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV843 through a real server, in the closed pen of <see cref="FloorPuddleGameplayTests.Bench"/>: the Chemist splashes a
/// beaker of chlorine on the floor beside them. It boils into chlorine gas at once; the Chemist breathes it and takes it
/// through bare skin as the reagent, which burns them as tg's chlorine does. Every unit stays in the pen's air or the body.
/// </summary>
public class UrcGasesGameplayTests
{
    private const int Second = 20, Run = 20 * Second;

    private readonly ITestOutputHelper _output;

    public UrcGasesGameplayTests(ITestOutputHelper output) => _output = output;

    private static float PenGas(Type gas) => Pen.Tiles.Sum(t => locate(t.X, t.Y, 1) is turf_open { air: datum_gas_mixture air } ? Dm.num(air.moles[gas]) : 0);

    /// <summary>Splashes 20 u of <paramref name="reagent"/>, runs 20 s; the bench, the counter and the run's server time per tick (ms).</summary>
    private static (FloorPuddleGameplayTests.Bench Bench, datum_test_urc_metabolized_server Counter, double TickMs) SplashAndRun(Type reagent, ulong seed)
    {
        var b = FloorPuddleGameplayTests.Bench.Start(seed);
        datum_test_urc_metabolized_server counter;
        using (b.World.World.Enter())
        {
            counter = Dm.@new<datum_test_urc_metabolized_server>();
            counter.RegisterSignal(b.Me, COMSIG_MOB_REAGENT_TICK, nameof(datum_test_urc_metabolized_server.on_tick));
        }
        b.Beaker((reagent, 20));
        b.Splash();
        var clock = Stopwatch.StartNew();
        b.World.Run(Run);
        return (b, counter, clock.Elapsed.TotalMilliseconds / Run);
    }

    [Fact]
    public void G1_splashed_chlorine_boils_and_burns_the_chemist_who_breathes_it_and_none_is_lost()
    {
        var (b, counter, chlorineMs) = SplashAndRun(typeof(datum_reagent_chlorine), 8431);
        using (var w = b.World)
        using (w.World.Enter())
        {
            float gas = PenGas(typeof(datum_gas_chlorine));
            float body = Dm.num(((datum_reagents)b.Me.reagents).get_reagent_amount(typeof(datum_reagent_chlorine)));
            float taken = body + counter.Chlorine;
            float brute = Dm.num(b.Me.get_brute_loss());
            _output.WriteLine($"G1: pen air {gas:0.#####} mol chlorine (1.0 less {taken / FloorPuddle.UnitsPerMole:0.#####} taken in); body {body:0.####} u, metabolized {counter.Chlorine:0.####} u; brute {brute:0.##}; bio armor {Dm.num(b.Me.getarmor(null, BIO))}");
            Assert.Null(FloorPuddle.On(b.Floor));
            Assert.True(taken > 0, "the Chemist took chlorine in");
            Assert.True(brute > 0, "the chlorine burned the Chemist");
            Assert.Equal(1.0f - taken / FloorPuddle.UnitsPerMole, gas, 0.005f);
            Assert.Equal(0, w.World.RuntimeErrorCount);
        }

        var (water, _, waterMs) = SplashAndRun(typeof(datum_reagent_water), 8431);
        water.World.Dispose();
        _output.WriteLine($"G1 tick time over {Run} ticks: {chlorineMs:0.###} ms with chlorine, {waterMs:0.###} ms with water");
    }
}

/// <summary>Counts the chlorine a mob metabolizes: each reagent tick's volume (<c>metabolization_ratio</c> over REM), never more than it held.</summary>
[DmPath("/datum/test_urc_metabolized_server")]
public class datum_test_urc_metabolized_server : datum
{
    public float Chlorine;

    public override DmTask New(params object[] __extra) => DmTask.CompletedTask;

    public virtual void on_tick(datum source = null, datum_reagent chem = null, object seconds_per_tick = null, object metabolization_ratio = null)
    {
        if (chem?.type == typeof(datum_reagent_chlorine))
            Chlorine += Math.Min(Dm.num(metabolization_ratio) / REM(), Dm.num(chem.volume));
    }
}
