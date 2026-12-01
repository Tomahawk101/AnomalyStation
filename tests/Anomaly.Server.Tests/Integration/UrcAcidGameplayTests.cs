using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV844 through a real server, on <see cref="FloorPuddleGameplayTests.Bench"/>: the Chemist splashes a beaker of sulfuric acid on
/// the floor (combat-mode right-click). The acid stays in a puddle that keeps tg's acid coat on the tile, which no longer fades
/// by itself; scooped back with an empty beaker, the acid returns whole and the coat goes.
/// </summary>
public class UrcAcidGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public UrcAcidGameplayTests(ITestOutputHelper output) => _output = output;

    private static float Acid(atom a) => a == null || QDELETED(a) ? 0 : Dm.num(((datum_reagents)a.reagents).get_reagent_amount(typeof(datum_reagent_toxin_acid)));

    private static bool Left(RealHeadlessWorld w, atom puddle)
    {
        using (w.World.Enter())
            return Acid(puddle) > 0;
    }

    private static datum_component_acid Coat(turf t) => t.GetComponent(typeof(datum_component_acid)) is datum_component_acid coat && !QDELETED(coat) ? coat : null;

    [Fact]
    public void G1_splashed_acid_stays_as_a_puddle_that_keeps_its_floor_coated_until_scooped_back()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(8441);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_toxin_acid), 20));
        b.Splash();
        w.Run(30 * Second);
        obj_effect_decal_cleanable_mixed_spill puddle = b.Puddle();
        using (w.World.Enter())
        {
            var coat = Coat(b.Floor);
            _output.WriteLine($"G1: after 30 s: puddle {Acid(puddle):0.00} u acid; coat {(coat == null ? "none" : $"{Dm.num(coat.acid_volume):0.00} u, fed {UrcAcid.Fed(coat)}")}");
            Assert.Equal(20, Acid(puddle), 1);
            Assert.NotNull(coat);
            Assert.True(UrcAcid.Fed(coat));
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var scoop = b.Beaker();
        int clicks = 0;
        // a beaker takes its transfer amount a click, so the puddle may need more than one
        while (clicks < 4 && Left(w, puddle))
        {
            Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
            w.Run(Second);
            clicks++;
        }
        w.Run(2 * Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"G1: {clicks} scoops: beaker {Acid(scoop):0.00} u acid; puddle {(QDELETED(puddle) ? "gone" : $"{Acid(puddle):0.00} u")}; coat {(Coat(b.Floor) == null ? "gone" : "left")}");
            Assert.Equal(20, Acid(scoop), 1);
            Assert.Null(Coat(b.Floor));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
