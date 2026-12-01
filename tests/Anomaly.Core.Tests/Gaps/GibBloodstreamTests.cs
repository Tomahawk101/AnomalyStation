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
/// DV815 in a sealed toy room at 293.15 K: a gibbed carbon's bloodstream lands on its tile as a splash does (tg's tile exposure
/// once, then a floor puddle); inside a locker or over space it goes with the mob as in tg; basic mobs and dusting are unchanged.
/// </summary>
public class GibBloodstreamTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public GibBloodstreamTests(ITestOutputHelper output) => _output = output;

    private static readonly Type OrangeJuice = typeof(datum_reagent_consumable_orangejuice);

    private static AudioRoom Room()
    {
        var r = new AudioRoom(Width, Height, seed: 8500);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                    {
                        gas.temperature = T20C;
                        gas.temperature_archived = T20C;
                    }
                }
        });
        r.Step(Second);
        return r;
    }

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

    /// <summary>Units of <paramref name="reagent"/> in every puddle in the room.</summary>
    private static float Puddled(Type reagent) => Tiles().SelectMany(t => Dm.each<obj_effect_decal_cleanable_mixed_spill>(t.contents))
        .Sum(p => Dm.num(((datum_reagents)p.reagents).get_reagent_amount(reagent)));

    private static int Puddles() => Tiles().Sum(t => Dm.each<obj_effect_decal_cleanable_mixed_spill>(t.contents).Count());

    /// <summary>Moles of <paramref name="gas"/> in the whole room's air.</summary>
    private static float Gas(Type gas) => Tiles().Sum(t => t is turf_open { air: datum_gas_mixture air } ? Dm.num(air.moles[gas]) : 0);

    private static void Dose(mob_living body, Type reagent, float units, float temperature = 310) =>
        Waiting.NoSleep(((datum_reagents)body.reagents).add_reagent(reagent, units, reagtemp: temperature));

    private static void Gib(AudioRoom r, mob_living body)
    {
        r.In(() => Waiting.Detach(body.gib()));
        r.Step(2);
        Assert.True(r.In(() => QDELETED(body)), "the body was gibbed");
    }

    [Fact]
    public void B1_the_bloodstream_lands_as_a_puddle()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        r.In(() => Dose(body, OrangeJuice, 20));
        Gib(r, body);
        r.In(() => Assert.Equal(20, Puddled(OrangeJuice), 0.01f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B2_hot_liquid_plasma_has_already_boiled_out_of_the_body_as_in_tg()
    {
        // tg's liquid plasma boils out of any holder at LIQUID_PLASMA_BP (toxin_reagents.dm:129-136, on_temp_change), a bloodstream too,
        // so the spec's "20 u at 340 K in the bloodstream" leaves as 20 mol when dosed and the gib has none left to land
        var r = Room();
        var body = r.Dummy(X, Y);
        float before = r.In(() => Gas(typeof(datum_gas_plasma)));
        float dosed = r.In(() =>
        {
            Dose(body, typeof(datum_reagent_toxin_plasma), 20, 340);
            _output.WriteLine($"B2: plasma in the bloodstream after the dose {Dm.num(((datum_reagents)body.reagents).get_reagent_amount(typeof(datum_reagent_toxin_plasma)))} u");
            return Gas(typeof(datum_gas_plasma));
        });
        Gib(r, body);
        r.In(() =>
        {
            _output.WriteLine($"B2: plasma gas {before} -> {dosed} after the dose -> {Gas(typeof(datum_gas_plasma))} after the gib");
            Assert.Equal(0, Puddled(typeof(datum_reagent_toxin_plasma)), 0.0001f);
            Assert.Equal(before + 20, Gas(typeof(datum_gas_plasma)), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B2b_liquid_plasma_at_body_temperature_lands_as_a_puddle()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        float before = r.In(() =>
        {
            Dose(body, typeof(datum_reagent_toxin_plasma), 20);
            return Gas(typeof(datum_gas_plasma));
        });
        Gib(r, body);
        r.In(() =>
        {
            Assert.Equal(20, Puddled(typeof(datum_reagent_toxin_plasma)), 0.01f);
            Assert.Equal(before, Gas(typeof(datum_gas_plasma)), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B3_nitrogen_leaves_as_gas_and_the_juice_stays()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        float before = r.In(() =>
        {
            Dose(body, typeof(datum_reagent_nitrogen), 10);
            Dose(body, OrangeJuice, 10);
            return Gas(typeof(datum_gas_nitrogen));
        });
        Gib(r, body);
        r.In(() =>
        {
            Assert.Equal(10, Puddled(OrangeJuice), 0.01f);
            Assert.Equal(0, Puddled(typeof(datum_reagent_nitrogen)), 0.0001f);
            Assert.Equal(before + 0.5f, Gas(typeof(datum_gas_nitrogen)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B4_a_large_bloodstream_spreads_past_one_tile()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        r.In(() => Dose(body, OrangeJuice, 150));
        Gib(r, body);
        r.In(() =>
        {
            Assert.Equal(150, Puddled(OrangeJuice), 0.05f);
            Assert.True(Puddles() > 1, "it spread past one tile");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B5_inside_a_closed_locker_nothing_lands()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        r.In(() =>
        {
            var locker = Dm.@new<obj_structure_closet>(locate(X, Y, 1));
            Assert.False(Dm.truthy(locker.opened));
            Waiting.NoSleep(body.forceMove(locker));
            Dose(body, OrangeJuice, 20);
        });
        Gib(r, body);
        r.In(() => Assert.Equal(0, Puddles()));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B6_over_space_nothing_lands()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        r.In(() =>
        {
            Waiting.NoSleep(locate(X, Y, 1).ChangeTurf(typeof(turf_open_space)));
            Dm.@new<obj_structure_lattice>(locate(X, Y, 1));
            Dose(body, OrangeJuice, 20);
        });
        Gib(r, body);
        r.In(() => Assert.Equal(0, Puddles()));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B7_a_basic_mob_is_unchanged()
    {
        var r = Room();
        var mouse = r.In(() => Dm.@new<mob_living_basic_mouse>(locate(X, Y, 1)));
        if (r.In(() => mouse.reagents) is not datum_reagents)
        {
            _output.WriteLine("B7: a mouse has no reagent holder; skipped.");
            return;
        }
        r.In(() => Dose(mouse, OrangeJuice, 5));
        Gib(r, mouse);
        r.In(() => Assert.Equal(0, Puddles()));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B8_dusting_is_unchanged()
    {
        var r = Room();
        var body = r.Dummy(X, Y);
        r.In(() =>
        {
            Dose(body, OrangeJuice, 20);
            Waiting.Detach(body.dust());
        });
        r.Step(2);
        r.In(() => Assert.Equal(0, Puddles()));
        r.AssertNoRuntimes();
    }
}
