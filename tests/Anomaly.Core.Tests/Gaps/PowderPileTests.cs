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
/// PF6 in a sealed toy room of 320 K air (above the condensation point, so dried water stays vapor): powders and solids land as a
/// powder pile, a mostly-liquid landing dissolves them into the puddle (DV839), puddles and piles make no food items (DV840), and
/// saltwater dries and boils leaving half its units as salt (DV841). Every row's Total (every reagent unit in the room's floor holders,
/// the splashing beakers and the water vapor as 20 u a mole) is conserved.
/// </summary>
public class PowderPileTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PowderPileTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Units(atom a) => a == null || QDELETED(a) ? 0 : Holder(a).total_volume;

    private static AudioRoom Room(ulong seed, float air = 320, int width = Width, int height = Height)
    {
        var r = new AudioRoom(width, height, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= width; x++)
                for (int y = 1; y <= height; y++)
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

    private static turf Tile(int x = X, int y = Y) => locate(x, y, 1);

    private static obj_effect_decal_cleanable_mixed_spill PuddleOn(int x = X, int y = Y) => FloorPuddle.On(Tile(x, y));

    private static obj_effect_decal_cleanable_powder_pile PileOn(int x = X, int y = Y) => PowderPile.On(Tile(x, y));

    private static T DecalOn<T>(int x = X, int y = Y) where T : obj_effect_decal_cleanable
        => Dm.each<T>(Tile(x, y).contents).FirstOrDefault(d => !QDELETED(d));

    private static float Vapor(int width = Width, int height = Height)
    {
        float total = 0;
        for (int x = 1; x <= width; x++)
            for (int y = 1; y <= height; y++)
                if (Tile(x, y) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    /// <summary>Every reagent unit in the room's floor holders and cups, by each reagent's volume, plus the water vapor as 20 u a mole.</summary>
    private static float Total()
    {
        float total = FloorPuddle.UnitsPerMole * Vapor();
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                foreach (atom thing in Dm.each<atom>(Tile(x, y).contents).Where(a => !QDELETED(a) && (a is obj_effect_decal_cleanable || a is obj_item_reagent_containers_cup)))
                    if (thing.reagents is datum_reagents held)
                        total += Dm.each_cast<datum_reagent>(held.reagent_list).Sum(re => Dm.num(re.volume));
        return total;
    }

    /// <summary>Splashes a beaker of <paramref name="contents"/> onto the floor at (<paramref name="x"/>, <paramref name="y"/>), the splash path a player's throw takes.</summary>
    private static void Splash(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Tile(2, 2));
        Holder(beaker).maximum_volume = max(Holder(beaker).maximum_volume, contents.Sum(c => c.Units));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        Waiting.NoSleep(beaker.splash_reagents(Tile(x, y)));
    }

    private static void Splash(params (Type Reagent, float Units)[] contents) => Splash(X, Y, contents);

    private static obj_effect_decal_cleanable_mixed_spill Puddle(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Tile(x, y));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    private static obj_effect_decal_cleanable_powder_pile Pile(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_powder_pile>(Tile(x, y));
        Holder(p).maximum_volume = contents.Sum(c => c.Units) + 1;
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        Waiting.NoSleep(p.update_pile());
        return p;
    }

    private static readonly Type Sugar = typeof(datum_reagent_consumable_sugar), Water = typeof(datum_reagent_water), Iron = typeof(datum_reagent_iron),
        Salt = typeof(datum_reagent_consumable_salt), Brine = typeof(datum_reagent_water_salt), Flour = typeof(datum_reagent_consumable_flour),
        Paste = typeof(datum_reagent_flour_paste);

    // DV839: where a landing goes

    [Fact]
    public void W1_W2_a_sugar_splash_lands_as_a_pile_of_its_colour_that_an_empty_beaker_scoops_whole()
    {
        var r = Room(83901);
        var who = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            Splash((Sugar, 20));
            var pile = PileOn();
            string sugar = Dm.str(Dm.@new<datum_reagent_consumable_sugar>().color);
            _output.WriteLine($"W1: pile {Units(pile):0.00} u, colour {pile?.color} (sugar {sugar}); puddle {PuddleOn() != null}; Total {Total()} of 20 poured");
            Assert.Equal(20, Units(pile), 0.001f);
            Assert.Null(PuddleOn());
            Assert.Equal(sugar, Dm.str(pile.color), ignoreCase: true);
            Assert.Equal(20, Total(), 0.001f);

            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(who.loc);
            Waiting.NoSleep(who.put_in_active_hand(beaker));
            Waiting.NoSleep(pile.item_interaction(who, beaker, Dm.list()));
            _output.WriteLine($"W2: beaker {Units(beaker):0.00} u; pile gone {QDELETED(pile)}");
            Assert.Equal(20, Amount(beaker, Sugar), 0.001f);
            Assert.True(QDELETED(pile));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W3_an_even_water_and_sugar_splash_is_one_puddle()
    {
        var r = Room(83903);
        r.In(() =>
        {
            Splash((Water, 10), (Sugar, 10));
            _output.WriteLine($"W3: puddle {Units(PuddleOn()):0.00} u; pile {PileOn() != null}");
            Assert.Equal(20, Units(PuddleOn()), 0.001f);
            Assert.Null(PileOn());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W4_W5_a_mostly_iron_splash_is_one_damp_pile_that_more_water_dissolves_into_a_puddle()
    {
        var r = Room(83904);
        r.In(() =>
        {
            Splash((Water, 5), (Iron, 15));
            var pile = PileOn();
            _output.WriteLine($"W4: pile {Units(pile):0.00} u ({Amount(pile, Water):0.00} water, {Amount(pile, Iron):0.00} iron); puddle {PuddleOn() != null}");
            Assert.Equal(5, Amount(pile, Water), 0.001f);
            Assert.Equal(15, Amount(pile, Iron), 0.001f);
            Assert.Null(PuddleOn());

            Splash((Water, 20));
            var puddle = PuddleOn();
            _output.WriteLine($"W5: puddle {Units(puddle):0.00} u ({Amount(puddle, Water):0.00} water, {Amount(puddle, Iron):0.00} iron); pile {PileOn() != null}; Total {Total()} of 40 poured");
            Assert.Equal(25, Amount(puddle, Water), 0.001f);
            Assert.Equal(15, Amount(puddle, Iron), 0.001f);
            Assert.Null(PileOn());
            Assert.True(QDELETED(pile));
            Assert.Equal(40, Total(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W6_sugar_splashed_on_a_bigger_water_puddle_dissolves_in_it()
    {
        var r = Room(83906);
        r.In(() =>
        {
            var puddle = Puddle(X, Y, (Water, 20));
            Splash((Sugar, 5));
            _output.WriteLine($"W6: puddle {Units(puddle):0.00} u; pile {PileOn() != null}");
            Assert.Equal(25, Units(puddle), 0.001f);
            Assert.Null(PileOn());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W7_a_little_water_on_a_sugar_pile_joins_the_pile()
    {
        var r = Room(83907);
        r.In(() =>
        {
            Splash((Sugar, 20));
            Splash((Water, 5));
            _output.WriteLine($"W7: pile {Units(PileOn()):0.00} u; puddle {PuddleOn() != null}");
            Assert.Equal(25, Units(PileOn()), 0.001f);
            Assert.Null(PuddleOn());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W8_W9_a_flour_patch_dissolves_into_more_water_and_makes_no_dough_and_dry_flour_keeps_its_patch()
    {
        var r = Room(83908);
        r.In(() =>
        {
            // tg's dough forms in any holder of flour and water at once (food_mixtures.dm:213-217), so the two are splashed one
            // after the other: the dry flour lands as its patch (W9), and the water then dissolves the patch into the puddle.
            Splash((Flour, 15));
            var patch = DecalOn<obj_effect_decal_cleanable_food_flour>();
            _output.WriteLine($"W9: flour patch {Units(patch):0.00} u; pile {PileOn() != null}");
            Assert.Equal(15, Amount(patch, Flour), 0.001f);
            Assert.Null(PileOn());

            Splash((Water, 20));
        });
        int ticks = UntilPasteMade(r, X, Y); // DV842: the flour and water react into flour paste over ticks
        r.In(() =>
        {
            var puddle = PuddleOn();
            int food = Dm.each<obj_item_food>(Tile().contents).Count();
            float water = Amount(puddle, Water) + FloorPuddle.UnitsPerMole * Vapor();
            _output.WriteLine($"W8: after {ticks} ticks puddle {Amount(puddle, Flour):0.00} flour, {Amount(puddle, Paste):0.00} flour paste, {Amount(puddle, Water):0.00} water (+ vapor: {water:0.00}); food items {food}; flour patch {DecalOn<obj_effect_decal_cleanable_food_flour>() != null}; Total {Total()} of 35 poured");
            Assert.Equal(0, Amount(puddle, Flour), 0.001f);
            Assert.Equal(30, Amount(puddle, Paste), 0.001f);
            Assert.Equal(5, water, 0.01f);
            Assert.Equal(0, food);
            Assert.Null(DecalOn<obj_effect_decal_cleanable_food_flour>());
            Assert.Equal(35, Total(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    // DV841: salt and saltwater

    [Fact]
    public void W10_salt_on_a_water_puddle_makes_saltwater_and_no_salt_pile()
    {
        var r = Room(83910);
        float vapor = 0;
        obj_effect_decal_cleanable_mixed_spill puddle = null;
        r.In(() =>
        {
            vapor = Vapor();
            puddle = Puddle(X, Y, (Water, 20));
            Splash((Salt, 10));
        });
        r.Step(5 * Second); // tg's recipe reacts over ticks
        r.In(() =>
        {
            float water = Amount(puddle, Water) + FloorPuddle.UnitsPerMole * (Vapor() - vapor);
            _output.WriteLine($"W10: puddle {Amount(puddle, Brine):0.00} saltwater, {Amount(puddle, Water):0.00} water (+ dried: {water:0.00}), {Amount(puddle, Salt):0.00} salt; salt pile {DecalOn<obj_effect_decal_cleanable_food_salt>() != null}");
            Assert.Equal(20, Amount(puddle, Brine), 0.01f);
            Assert.Equal(0, Amount(puddle, Salt), 0.01f);
            Assert.Equal(10, water, 0.01f);
            Assert.Null(DecalOn<obj_effect_decal_cleanable_food_salt>());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W11_a_drying_saltwater_puddle_leaves_half_its_units_as_a_salt_pile_and_half_as_vapor()
    {
        var r = Room(83911);
        float vapor = 0, before = 0;
        var puddle = r.In(() =>
        {
            vapor = Vapor();
            var p = Puddle(X, Y, (Brine, 10));
            before = Total();
            return p;
        });
        r.Step(40 * Second);
        r.In(() =>
        {
            var salt = DecalOn<obj_effect_decal_cleanable_food_salt>();
            _output.WriteLine($"W11: puddle gone {QDELETED(puddle)}; salt pile {Amount(salt, Salt):0.000} u; vapor +{Vapor() - vapor:0.0000} mol; Total {before} -> {Total()}");
            Assert.True(QDELETED(puddle));
            Assert.Equal(5, Amount(salt, Salt), 0.01f);
            Assert.Equal(0.25f, Vapor() - vapor, 0.001f);
            Assert.Equal(before, Total(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W12_a_saltwater_puddle_boiled_at_380_K_leaves_half_as_salt_and_half_as_vapor()
    {
        var r = Room(83912);
        float vapor = 0;
        var puddle = r.In(() =>
        {
            var p = Puddle(X, Y, (Brine, 10));
            vapor = Vapor();
            Holder(p).set_temperature(380);
            return p;
        });
        r.Step(2);
        r.In(() =>
        {
            var salt = DecalOn<obj_effect_decal_cleanable_food_salt>();
            _output.WriteLine($"W12: saltwater {Amount(puddle, Brine):0.000}; puddle gone {QDELETED(puddle)}; salt pile {Amount(salt, Salt):0.000} u; vapor +{Vapor() - vapor:0.0000} mol");
            Assert.Equal(0, Amount(puddle, Brine), 0.001f);
            Assert.Equal(5, Amount(salt, Salt), 0.01f);
            Assert.Equal(0.25f, Vapor() - vapor, 0.001f);
        });
        r.AssertNoRuntimes();
    }

    // DV839: the pile reacts

    [Fact]
    public void W13_a_sugar_pile_takes_heat_from_its_tiles_air_and_the_air_loses_the_same_energy()
    {
        var r = Room(83913, air: 300, width: 7, height: 5);
        const int cx = 4, cy = 3;
        r.In(() =>
        {
            foreach (var (x, y) in new[] { (cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1) })
                Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_closed_wall)));
            ((turf_open_floor)Tile(cx, cy)).thermal_conductivity = 0;
        });
        r.Step(Second);
        float airBefore = 0, pileBefore = 0, startTemp = 0;
        var pile = r.In(() =>
        {
            var p = Pile(cx, cy, (Sugar, 20));
            Holder(p).set_temperature(300);
            var air = ((turf_open)Tile(cx, cy)).air;
            air.temperature = 400;
            air.temperature_archived = 400;
            airBefore = air.temperature * Dm.num(air.heat_capacity());
            pileBefore = Holder(p).chem_temp * Dm.num(Holder(p).heat_capacity());
            startTemp = Holder(p).chem_temp;
            return p;
        });
        r.Step(60 * Second);
        r.In(() =>
        {
            var air = ((turf_open)Tile(cx, cy)).air;
            float airGain = air.temperature * Dm.num(air.heat_capacity()) - airBefore;
            float pileGain = Holder(pile).chem_temp * Dm.num(Holder(pile).heat_capacity()) - pileBefore;
            _output.WriteLine($"W13: pile {startTemp:0.0} -> {Holder(pile).chem_temp:0.00} K; air 400 -> {air.temperature:0.00} K; pile +{pileGain:0.0} J, air {airGain:0.0} J");
            Assert.True(Holder(pile).chem_temp > startTemp + 1);
            Assert.Equal(-pileGain, airGain, Math.Abs(pileGain) * 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W14_tgs_flash_reaction_runs_in_a_heated_flash_powder_pile()
    {
        var r = Room(83914);
        var bob = r.Dummy(X + 1, Y);
        r.In(() =>
        {
            var pile = Pile(X, Y, (typeof(datum_reagent_flash_powder), 10));
            Waiting.NoSleep(Holder(pile).expose_temperature(400, 1));
            // tg's flash_powder_flash (pyrotechnics.dm:371): a flashed mob within 3 tiles is paralyzed
            bool paralyzed = bob.has_status_effect(typeof(datum_status_effect_incapacitating_paralyzed)) != null;
            _output.WriteLine($"W14: flash powder left {Amount(pile, typeof(datum_reagent_flash_powder)):0.00} u; pile {Holder(pile).chem_temp:0} K; neighbour paralyzed {paralyzed}");
            Assert.Equal(0, Amount(pile, typeof(datum_reagent_flash_powder)), 0.001f);
            Assert.True(paralyzed);
        });
    }

    [Fact]
    public void W15_a_damp_pile_that_can_burn_lights_with_a_welder_and_burns_at_step_7s_rate()
    {
        var r = Room(83915, air: T20C);
        var who = r.Dummy(2, 2);
        var welder = r.In(() =>
        {
            var w = Dm.@new<obj_item_weldingtool>(who.loc);
            Waiting.NoSleep(who.put_in_active_hand(w));
            Waiting.NoSleep(w.attack_self(who));
            return w;
        });
        var plasma = typeof(datum_reagent_toxin_plasma);
        var pile = r.In(() =>
        {
            Splash((Iron, 30), (plasma, 10));
            var p = PileOn();
            var burning = new List<datum_reagent>();
            Assert.True(UrcBurn.CanBurn(Holder(p), out float flame, burning));
            _output.WriteLine($"W15: damp pile {Amount(p, Iron):0.00} iron, {Amount(p, plasma):0.00} plasma; CanBurn {string.Join(", ", burning.Select(b => b.type.Name))} at {flame} K");
            Assert.True(Waiting.NoSleep(UrcBurn.TryLight(p, who, welder)));
            return p;
        });
        float rate = r.In(() => ((datum_reagent)Holder(pile).has_reagent(plasma)).burning_volume * UrcTunables.BurnRateMultiplier.Value);
        float gas() => Dm.num(((turf_open)Tile()).air.moles[typeof(datum_gas_plasma)]);
        float last = r.In(() => Amount(pile, plasma)), gasBefore = r.In(gas);
        bool lit = r.In(() => pile.GetComponent(typeof(datum_component_urc_burning)) != null);
        for (int step = 0; step < 10 * Second && r.In(() => Amount(pile, plasma)) >= last - 0.001f; step++)
            r.Step();
        r.In(() =>
        {
            // As a plasma puddle's (UrcBurnTests.F7): the first tick burns its share, and the fire's heat boils the rest off the
            // tile as plasma gas (1 mol a unit).
            float lost = last - Amount(pile, plasma), boiled = gas() - gasBefore;
            _output.WriteLine($"W15 tick 1: {lost:0.###} u gone, {boiled:0.###} mol boiled off, burnt {lost - boiled:0.###} u (rate {rate:0.###}); air {((turf_open)Tile()).air.temperature:0.#} K");
            Assert.True(lit);
            Assert.Equal(rate, lost - boiled, 0.01f);
        });
    }

    [Fact]
    public void W16_a_water_and_sugar_puddle_that_dries_completely_leaves_a_sugar_pile()
    {
        var r = Room(83916);
        var puddle = r.In(() => Puddle(X, Y, (Water, 20), (Sugar, 10)));
        float before = r.In(Total);
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"W16: puddle gone {QDELETED(puddle)}; pile {Amount(PileOn(), Sugar):0.00} sugar; Total {before} -> {Total()}");
            Assert.True(QDELETED(puddle));
            Assert.Null(PuddleOn());
            Assert.Equal(10, Amount(PileOn(), Sugar), 0.001f);
            Assert.Equal(before, Total(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W17_the_censuss_78_powders_and_solids_are_powder_and_liquids_and_decal_solids_are_not()
    {
        var r = Room(83917);
        r.In(() =>
        {
            Assert.Equal(78, PowderPile.CensusTypes.Count);
            foreach (Type type in PowderPile.CensusTypes)
                Assert.True(PowderPile.IsPowder((datum_reagent)Dm.@new(type)), type.Name);
            foreach (Type type in new[] { Water, typeof(datum_reagent_consumable_ethanol), Flour, Salt, typeof(datum_reagent_ants), typeof(datum_reagent_uranium) })
                Assert.False(PowderPile.IsPowder((datum_reagent)Dm.@new(type)), type.Name);
        });
    }

    // DV840

    [Fact]
    public void W18_milk_and_enzyme_make_a_cheese_wheel_in_a_beaker_but_not_in_a_puddle()
    {
        var r = Room(83918);
        r.In(() =>
        {
            var puddle = Puddle(X, Y, (typeof(datum_reagent_consumable_milk), 40), (typeof(datum_reagent_consumable_enzyme), 5));
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Tile(X + 3, Y));
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_consumable_milk), 40));
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_consumable_enzyme), 5));
            int inPuddle = Dm.each<obj_item_food_cheese_wheel>(Tile().contents).Count(), inBeaker = Dm.each<obj_item_food_cheese_wheel>(Tile(X + 3, Y).contents).Count();
            _output.WriteLine($"W18: cheese wheels by the puddle {inPuddle} (milk {Amount(puddle, typeof(datum_reagent_consumable_milk)):0.00}), by the beaker {inBeaker}");
            Assert.Equal(0, inPuddle);
            Assert.Equal(40, Amount(puddle, typeof(datum_reagent_consumable_milk)), 0.001f);
            Assert.Equal(1, inBeaker);
        });
        r.AssertNoRuntimes();
    }

    // the stages and the clicks

    [Fact]
    public void W19_a_pile_grows_through_four_stages_and_the_last_covers_the_floor()
    {
        var r = Room(83919);
        var who = r.Dummy(2, 2);
        r.In(() =>
        {
            var expected = new (float Units, string State, float Scale, bool Covers)[] { (5, "salt_pile", 1, false), (10, "flour", 1, false), (30, "flour", 1.5f, false), (100, "flour", 2, true) };
            int x = 3;
            foreach (var (units, state, scale, covers) in expected)
            {
                var pile = Pile(x++, Y, (Sugar, units));
                var text = Dm.each<object>((DmList)Waiting.NoSleep(pile.examine(who))).Select(Dm.str).ToList();
                bool coversText = text.Any(t => t.Contains("covers the floor completely"));
                _output.WriteLine($"W19: {units} u -> {pile.icon_state}, scale {((matrix)pile.transform).a}, covers {coversText}");
                Assert.Equal(state, pile.icon_state);
                Assert.Equal(scale, ((matrix)pile.transform).a);
                Assert.Equal(covers, coversText);
            }
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W20_a_pile_at_the_tuned_full_units_keeps_a_crowbars_click_and_a_smaller_one_passes_it()
    {
        var r = Room(83920);
        var who = r.Dummy(2, 2);
        string reply = r.In(() => DevCommands.Urc("pile.full_units", "20"));
        _output.WriteLine($"W20: urc pile.full_units 20: {reply}");
        r.In(() =>
        {
            Assert.Equal(20, UrcTunables.PileFullUnits.Value);
            Waiting.NoSleep(who.put_in_active_hand(Dm.@new<obj_item_crowbar>(who.loc)));
            var full = Pile(X, Y, (Sugar, 25));
            var small = Pile(X + 2, Y, (Sugar, 15));
            bool fullPasses = PuddleClicks.PassesThrough(full, who, Dm.list()), smallPasses = PuddleClicks.PassesThrough(small, who, Dm.list());
            _output.WriteLine($"W20: 25 u pile passes the crowbar {fullPasses}; 15 u pile {smallPasses}");
            Assert.False(fullPasses);
            Assert.True(smallPasses);
        });
        r.AssertNoRuntimes();
    }
}
