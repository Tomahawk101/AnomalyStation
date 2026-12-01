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
/// DV816 in a sealed toy room of iron floor: a foam group's floor residue starts at tg's scaled load, loses every mob dose
/// (tg's dose, unchanged), and lands as puddles divided across the group's tiles as they end. Firefighting foam lands whole
/// as liquid; off a solid floor nothing lands.
/// </summary>
public class FoamResidueTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public FoamResidueTests(ITestOutputHelper output) => _output = output;

    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice);

    private static AudioRoom Room(ulong seed)
    {
        var r = new AudioRoom(Width, Height, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        return r;
    }

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

    private static float Puddled(Type reagent) => Tiles().Select(FloorPuddle.On).Where(p => p != null)
        .Sum(p => Dm.num(((datum_reagents)p.reagents).get_reagent_amount(reagent)));

    /// <summary>Water in every puddle plus the room's water vapor in units: landed water dries into the air (DV805).</summary>
    private static float WaterLanded() => Puddled(typeof(datum_reagent_water))
        + FloorPuddle.UnitsPerMole * Tiles().Sum(t => t is turf_open { air: datum_gas_mixture air } ? Dm.num(air.moles[typeof(datum_gas_water_vapor)]) : 0);

    private static int Puddles() => Tiles().Count(t => FloorPuddle.On(t) != null);

    private static int Foams() => Dm.each<obj_effect_particle_effect_fluid_foam>().Count();

    private static datum_reagents Carry(params (Type Reagent, float Units)[] contents)
    {
        var carry = Dm.@new<datum_reagents>(contents.Sum(c => c.Units));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(carry.add_reagent(reagent, units, no_react: TRUE));
        return carry;
    }

    /// <summary>A foam started at (X, Y); returns its group, with the starting residue.</summary>
    private static (datum_fluid_group Group, float Start) Foam(AudioRoom r, datum_reagents carry, float range = 2, float? scale = null, Type foamType = null) => r.In(() =>
    {
        Waiting.NoSleep(do_foam(range, null, locate(X, Y, 1), carry: carry, foam_type: foamType, reagent_scale: scale));
        var group = locate<obj_effect_particle_effect_fluid_foam>(locate(X, Y, 1)).group;
        return (group, group.dm_residue);
    });

    /// <summary>Steps until no foam is left (cap 30 s), calling <paramref name="each"/> after every tick.</summary>
    private static void RunOut(AudioRoom r, Action each = null)
    {
        for (int tick = 0; tick < 30 * Second && r.In(Foams) > 0; tick++)
        {
            r.Step();
            if (each != null)
                r.In(each);
        }
        r.Step(Second);
        Assert.Equal(0, r.In(Foams));
    }

    [Fact]
    public void O1_a_foam_with_no_one_in_it_lands_its_whole_scaled_load()
    {
        var r = Room(8601);
        var (group, start) = Foam(r, r.In(() => Carry((Juice, 50))));
        RunOut(r);
        r.In(() =>
        {
            _output.WriteLine($"O1: start {start}, total_size {group.total_size}, share {start / group.total_size} per tile; puddles {Puddles()} holding {Puddled(Juice)} u");
            Assert.Equal(50 * FOAM_REAGENT_SCALE, start, 0.05f);
            Assert.Equal(start, Puddled(Juice), 0.05f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O2_with_no_scale_it_lands_the_load_itself()
    {
        var r = Room(8602);
        var (_, start) = Foam(r, r.In(() => Carry((Juice, 50))), scale: 1);
        RunOut(r);
        r.In(() =>
        {
            Assert.Equal(50, start, 0.05f);
            Assert.Equal(50, Puddled(Juice), 0.05f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O3_what_a_person_standing_in_it_is_dosed_does_not_land()
    {
        var r = Room(8603);
        var bob = r.Dummy(X, Y);
        var (group, start) = Foam(r, r.In(() => Carry((Juice, 50))));
        int foamTicks = 0;
        RunOut(r, () => foamTicks += locate<obj_effect_particle_effect_fluid_foam>(bob.loc) != null ? 1 : 0);
        r.In(() =>
        {
            _output.WriteLine($"O3: start {start}, doses {group.dm_dosed} over {foamTicks} ticks in foam, puddles {Puddled(Juice)}");
            Assert.True(group.dm_dosed > 0, "tg dosed the dummy");
            Assert.Equal(max(0, start - group.dm_dosed), Puddled(Juice), 0.05f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O4_a_crowd_can_soak_up_the_whole_foam_and_is_still_dosed_after()
    {
        const int crowd = 40;
        var r = Room(8604);
        var (group, start) = Foam(r, r.In(() =>
        {
            for (int i = 0; i < crowd; i++)
                Dm.@new<mob_living_carbon_human>(locate(X + i % 3 - 1, Y + i / 3 % 3 - 1, 1));
            return Carry((Juice, 50));
        }));
        int tick = 0, zeroAt = -1;
        float dosedAtZero = 0;
        RunOut(r, () =>
        {
            tick++;
            if (zeroAt < 0 && group.dm_residue <= 0)
                (zeroAt, dosedAtZero) = (tick, group.dm_dosed);
        });
        r.In(() =>
        {
            _output.WriteLine($"O4: {crowd} dummies on the 9 middle tiles; start {start}; residue zero at tick {zeroAt}; doses {dosedAtZero} then, {group.dm_dosed} in all");
            Assert.True(zeroAt > 0, "the residue reached zero");
            Assert.True(group.dm_dosed - dosedAtZero > 0, "the dummies were still dosed after the residue ran out");
            Assert.Equal(0, Puddles());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O5_space_cleaner_washes_as_it_lands_and_the_water_stays()
    {
        var r = Room(8605);
        var (_, start) = Foam(r, r.In(() => Carry((typeof(datum_reagent_space_cleaner), 50), (typeof(datum_reagent_water), 50))));
        RunOut(r);
        r.In(() =>
        {
            _output.WriteLine($"O5: start {start}; water in puddles {Puddled(typeof(datum_reagent_water))}, with the vapor it dried into {WaterLanded()}; space cleaner {Puddled(typeof(datum_reagent_space_cleaner))}");
            Assert.Equal(50 * FOAM_REAGENT_SCALE, WaterLanded(), 0.05f);
            Assert.Equal(0, Puddled(typeof(datum_reagent_space_cleaner)), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O6_over_space_nothing_lands()
    {
        var r = Room(8606);
        r.In(() =>
        {
            // space around a lattice: tg's icon smoothing of a patch of new lattices crashes in a toy room, so only the origin has one
            foreach (var t in Tiles().Where(t => Math.Abs(t.x - X) <= 2 && Math.Abs(t.y - Y) <= 2))
                Waiting.NoSleep(t.ChangeTurf(typeof(turf_open_space)));
            Dm.@new<obj_structure_lattice>(locate(X, Y, 1));
        });
        Foam(r, r.In(() => Carry((Juice, 50))), range: 1);
        RunOut(r);
        r.In(() => Assert.Equal(0, Puddles()));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void O7_a_metal_foam_leaves_its_walls_and_its_residue_under_them()
    {
        var r = Room(8607);
        var (group, start) = Foam(r, r.In(() => Carry((Juice, 20))), range: 1, foamType: typeof(datum_effect_system_fluid_spread_foam_metal));
        RunOut(r);
        r.In(() =>
        {
            int walls = Dm.each<obj_structure_foamedmetal>().Count();
            _output.WriteLine($"O7: {walls} walls for total_size {group.total_size}; start {start}, puddles {Puddled(Juice)}");
            Assert.Equal(group.total_size, walls);
            Assert.Equal(start, Puddled(Juice), 0.05f);
        });
        r.AssertNoRuntimes();
    }

    /// <summary>
    /// SHA-256 of the dummy's bloodstream juice at every tick until the first foam ends (167 ticks), recorded with this test on
    /// 60f0fc79, before DV816 (outputs\urc-atmos\batch-build\s6-O8-baseline-trace.txt).
    /// </summary>
    private const string O8Baseline = "50F3DD4598939CCB495ACD3EA39119FA3F1ED5DEA7234673BF854BB17D1D4244";

    [Fact]
    public void O8_tgs_dosing_is_unchanged()
    {
        var r = Room(8608);
        var bob = r.Dummy(X, Y);
        r.In(() => Waiting.NoSleep(do_foam(2, null, locate(X, Y, 1), carry: Carry((Juice, 50)))));
        int size = r.In(Foams);
        var trace = new List<string>();
        for (int tick = 0; tick < 30 * Second && r.In(Foams) >= size; tick++)
        {
            r.Step();
            trace.Add(r.In(() => Dm.num(((datum_reagents)bob.reagents).get_reagent_amount(Juice))).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            size = Math.Max(size, r.In(Foams));
        }
        string joined = string.Join(" ", trace);
        _output.WriteLine($"O8: {trace.Count} ticks: {joined}");
        Assert.True(trace.Count > 10 && trace.Any(t => t != "0"), "the dummy was dosed");
        Assert.Equal(O8Baseline, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(joined))));
    }

    [Fact]
    public void O9_firefighting_foam_lands_as_liquid_and_makes_no_new_foam()
    {
        var r = Room(8609);
        var (group, start) = Foam(r, r.In(() => Carry((typeof(datum_reagent_firefighting_foam), 20))), range: 1);
        RunOut(r);
        r.Step(10 * Second);
        r.In(() =>
        {
            _output.WriteLine($"O9: start {start}, total_size {group.total_size}; puddles hold {Puddled(typeof(datum_reagent_firefighting_foam))} u; foams after {Foams()}");
            Assert.Equal(0, Foams());
            Assert.Equal(start, Puddled(typeof(datum_reagent_firefighting_foam)), 0.05f);
        });
        r.AssertNoRuntimes();
    }
}
