using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV843: chlorine and fluorine have gases of their own. Their reagents boil into them (20 u a mole) on floors and from open
/// drinks, never from chemistry containers; breathed in or on bare skin the gas becomes the reagent in the body, taken from the
/// air, and nothing is made or lost.
/// </summary>
public class UrcGasesTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4, Second = 20;

    private readonly ITestOutputHelper _output;

    public UrcGasesTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Chlorine(atom a) => Amount(a, typeof(datum_reagent_chlorine));

    private static AudioRoom Room(float air = T20C)
    {
        var r = new AudioRoom(Width, Height, seed: 8430);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                    {
                        gas.temperature = air;
                        gas.temperature_archived = air;
                    }
                }
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static datum_gas_mixture Air() => Floor().air;

    private static float Moles(Type gas, datum_gas_mixture air = null) => Dm.num((air ?? Air()).moles[gas]);

    /// <summary>Moles of <paramref name="gas"/> in the whole room's air.</summary>
    private static float RoomGas(Type gas)
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Moles(gas, air);
        return total;
    }

    /// <summary>Sets the tile's <paramref name="gas"/> to <paramref name="kpa"/> of partial pressure (n = P V / R T).</summary>
    private static float SetKpa(Type gas, float kpa)
    {
        datum_gas_mixture air = Air();
        float moles = kpa * Dm.num(air.volume) / (R_IDEAL_GAS_EQUATION * air.temperature);
        air.set_gas(gas, moles);
        return moles;
    }

    private static T Cup<T>(Type reagent, float units, float kelvin, atom loc = null) where T : obj_item_reagent_containers_cup
    {
        var cup = Dm.@new<T>(loc ?? Floor(X - 1));
        Waiting.NoSleep(Holder(cup).clear_reagents());
        Waiting.NoSleep(Holder(cup).add_reagent(reagent, units, reagtemp: kelvin));
        return cup;
    }

    private static mob_living_carbon_human Human() => Dm.@new<mob_living_carbon_human_consistent>(Floor());

    private static void Breathe(mob_living_carbon_human h) => Waiting.NoSleep(h.breathe(2));

    [Fact]
    public void C1_the_gas_list_has_both_gases()
    {
        var r = Room();
        r.In(() =>
        {
            foreach (var (gas, id, name, heat) in new[] { (typeof(datum_gas_chlorine), "chlorine", "Chlorine", 23f), (typeof(datum_gas_fluorine), "fluorine", "Fluorine", 21f) })
            {
                Assert.Equal(id, ((DmList)GLOB.meta_gas_info[META_GAS_ID])[gas]);
                Assert.Equal(name, ((DmList)GLOB.meta_gas_info[META_GAS_NAME])[gas]);
                Assert.Equal(heat, Dm.num(((DmList)GLOB.meta_gas_info[META_GAS_SPECIFIC_HEAT])[gas]));
                Assert.Same(gas, gas_id2path(id));
            }
            Assert.Equal(GAS_TYPE_COUNT + 2, ((DmList)GLOB.meta_gas_info[META_GAS_ID]).len);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C2_spawned_chlorine_is_on_the_tile_and_the_analyzer_names_it()
    {
        var r = Room();
        mob_living_carbon_human bob = r.Join(X, Y, "Bob");
        var chat = new ChatCapture();
        PresentationSinks.Of(r.World).Messages = chat;
        r.In(() =>
        {
            Floor().atmos_spawn_air("chlorine=1;TEMP=293.15");
            Assert.Equal(1, Moles(typeof(datum_gas_chlorine)), 0.0001f);
            var analyzer = Dm.@new<obj_item_analyzer>(Floor());
            Assert.True(Dm.truthy(Waiting.NoSleep(bob.put_in_hands(analyzer))));
            Waiting.NoSleep(analyzer.attack_self(bob));
        });
        string text = string.Join("\n", chat.Html);
        _output.WriteLine(text);
        Assert.Contains("Chlorine: 1 mol", text);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C3_chlorine_splashed_on_a_floor_boils_into_a_mole_and_leaves_no_puddle()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Cup<obj_item_reagent_containers_cup_beaker>(typeof(datum_reagent_chlorine), 20, T20C);
            float before = Moles(typeof(datum_gas_chlorine));
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            Assert.Null(FloorPuddle.On(Floor()));
            Assert.Equal(before + 1, Moles(typeof(datum_gas_chlorine)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C4_a_beaker_keeps_its_chlorine()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Cup<obj_item_reagent_containers_cup_beaker>(typeof(datum_reagent_chlorine), 20, T20C);
            Holder(beaker).set_temperature(T20C);
            Assert.Equal(20, Chlorine(beaker), 0.01f);
            Assert.Equal(0, RoomGas(typeof(datum_gas_chlorine)), 4);
        });
        r.Step(4 * Second);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C5_an_open_drinking_glass_boils_its_chlorine()
    {
        var r = Room();
        r.In(() =>
        {
            float before = RoomGas(typeof(datum_gas_chlorine));
            var glass = Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(typeof(datum_reagent_chlorine), 20, T20C, Floor());
            Holder(glass).set_temperature(T20C);
            Assert.Equal(0, Chlorine(glass), 4);
            Assert.Equal(before + 1, Moles(typeof(datum_gas_chlorine)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C6_a_cold_glass_keeps_its_chlorine_until_it_warms_past_the_boiling_point()
    {
        var r = Room();
        r.In(() =>
        {
            var glass = Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(typeof(datum_reagent_chlorine), 20, 230, Floor());
            Assert.Equal(20, Chlorine(glass), 0.01f);
            Assert.Equal(0, Moles(typeof(datum_gas_chlorine)), 4);
            Holder(glass).set_temperature(239);
            Assert.Equal(20, Chlorine(glass), 0.01f);
            Holder(glass).set_temperature(239.2f);
            Assert.Equal(0, Chlorine(glass), 4);
            Assert.Equal(1, Moles(typeof(datum_gas_chlorine)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C7_fluorine_splashed_in_90_K_air_boils_at_once()
    {
        var r = Room(90);
        r.In(() =>
        {
            var beaker = Cup<obj_item_reagent_containers_cup_beaker>(typeof(datum_reagent_fluorine), 5, 90);
            Assert.Equal(5, Amount(beaker, typeof(datum_reagent_fluorine)), 0.01f);
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            Assert.Null(FloorPuddle.On(Floor()));
            Assert.Equal(0.25f, Moles(typeof(datum_gas_fluorine)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C8_a_breath_of_half_a_kPa_takes_half_a_unit_from_the_air()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            float before = Moles(typeof(datum_gas_chlorine));
            Breathe(h);
            _output.WriteLine($"C8: {Chlorine(h)} u in the body, tile {before} -> {Moles(typeof(datum_gas_chlorine))} mol");
            Assert.Equal(0.5f, Chlorine(h), 0.05f);
            Assert.Equal(0.025f, before - Moles(typeof(datum_gas_chlorine)), 0.003f);
            Assert.Equal(Chlorine(h) / FloorPuddle.UnitsPerMole, before - Moles(typeof(datum_gas_chlorine)), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C9_internals_breathe_no_chlorine()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            Assert.True(Dm.truthy(Waiting.NoSleep(h.equip_to_slot_or_del(Dm.@new<obj_item_clothing_mask_breath>(h.loc), ITEM_SLOT_MASK))));
            var tank = Dm.@new<obj_item_tank_internals_oxygen>(h.loc);
            Assert.True(Dm.truthy(Waiting.NoSleep(h.put_in_hands(tank))));
            Waiting.NoSleep(h.toggle_internals(tank));
            Assert.Same(tank, h.@internal);
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            float before = Moles(typeof(datum_gas_chlorine));
            Breathe(h);
            Assert.Equal(0, Chlorine(h), 4);
            Assert.Equal(before, Moles(typeof(datum_gas_chlorine)), 0.00001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C10_bare_skin_takes_an_eighth_of_a_unit_in_one_life_tick_without_breathing()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            ADD_TRAIT(h, TRAIT_NOBREATH, "test");
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            float before = Moles(typeof(datum_gas_chlorine));
            h.Life(2);
            _output.WriteLine($"C10: {Chlorine(h)} u in the body, tile {before} -> {Moles(typeof(datum_gas_chlorine))} mol");
            Assert.Equal(0.125f, Chlorine(h), 0.02f);
            Assert.Equal(Chlorine(h) / FloorPuddle.UnitsPerMole, before - Moles(typeof(datum_gas_chlorine)), 0.00001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C11_a_sealed_bio_suit_keeps_it_off_the_skin()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            ADD_TRAIT(h, TRAIT_NOBREATH, "test");
            Assert.True(Dm.truthy(Waiting.NoSleep(h.equip_to_slot_or_del(Dm.@new<obj_item_clothing_suit_bio_suit>(h.loc), ITEM_SLOT_OCLOTHING))));
            Assert.True(Dm.truthy(Waiting.NoSleep(h.equip_to_slot_or_del(Dm.@new<obj_item_clothing_head_bio_hood>(h.loc), ITEM_SLOT_HEAD))));
            Assert.Equal(100, Dm.num(h.getarmor(null, BIO)));
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            float before = Moles(typeof(datum_gas_chlorine));
            h.Life(2);
            Assert.Equal(0, Chlorine(h), 4);
            Assert.Equal(before, Moles(typeof(datum_gas_chlorine)), 0.00001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C15_a_corpse_in_chlorine_absorbs_none()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            Waiting.NoSleep(h.death());
            Assert.Equal(DEAD, h.stat);
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            float before = Moles(typeof(datum_gas_chlorine));
            h.Life(2);
            Assert.Equal(0, Chlorine(h), 4);
            Assert.Equal(before, Moles(typeof(datum_gas_chlorine)), 0.00001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C12_under_the_threshold_neither_breath_nor_skin_takes_any()
    {
        var r = Room();
        r.In(() =>
        {
            var h = Human();
            SetKpa(typeof(datum_gas_chlorine), 0.03f);
            SetKpa(typeof(datum_gas_fluorine), 0.03f);
            Breathe(h);
            h.Life(2);
            Assert.Equal(0, Chlorine(h), 4);
            Assert.Equal(0, Amount(h, typeof(datum_reagent_fluorine)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C13_the_breath_rate_set_to_zero_takes_none()
    {
        var r = Room();
        r.In(() =>
        {
            Assert.Contains("halogen.breath_units_per_kpa = 0 u/kPa", DevCommands.Urc("halogen.breath_units_per_kpa", "0"));
            var h = Human();
            SetKpa(typeof(datum_gas_chlorine), 0.5f);
            Breathe(h);
            Assert.Equal(0, Chlorine(h), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C14_a_sealed_room_with_a_bare_human_keeps_every_unit_of_chlorine_for_a_minute()
    {
        var r = Room();
        var (h, counter) = r.In(() =>
        {
            foreach (var (x, y) in new[] { (X - 1, Y), (X + 1, Y), (X, Y - 1), (X, Y + 1) })
                Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_closed_wall)));
            var h = Human();
            var counter = Dm.@new<datum_test_urc_metabolized>();
            counter.RegisterSignal(h, COMSIG_MOB_REAGENT_TICK, nameof(datum_test_urc_metabolized.on_tick));
            return (h, counter);
        });
        r.Step(Second);
        r.In(() => Air().set_gas(typeof(datum_gas_chlorine), 1));
        for (int s = 10; s <= 60; s += 10)
        {
            r.Step(10 * Second);
            r.In(() =>
            {
                float total = Moles(typeof(datum_gas_chlorine)) * FloorPuddle.UnitsPerMole + Chlorine(h) + counter.Chlorine;
                _output.WriteLine($"C14 t={s} s: tile {Moles(typeof(datum_gas_chlorine)):0.#####} mol, body {Chlorine(h):0.####} u, metabolized {counter.Chlorine:0.####} u, brute {Dm.num(h.get_brute_loss()):0.##}; total {total:0.####} u");
                Assert.Equal(20, total, 0.1f);
            });
        }
        r.In(() => Assert.True(counter.Chlorine > 0, "some chlorine was metabolized"));
        r.AssertNoRuntimes();
    }
}

/// <summary>Counts the chlorine a mob metabolizes: each reagent tick's volume (<c>metabolization_ratio</c> over REM), never more than it held.</summary>
[DmPath("/datum/test_urc_metabolized")]
public class datum_test_urc_metabolized : datum
{
    public float Chlorine;

    public override DmTask New(params object[] __extra) => DmTask.CompletedTask;

    public virtual void on_tick(datum source = null, datum_reagent chem = null, object seconds_per_tick = null, object metabolization_ratio = null)
    {
        if (chem?.type == typeof(datum_reagent_chlorine))
            Chlorine += min(Dm.num(metabolization_ratio) / REM(), Dm.num(chem.volume));
    }
}
