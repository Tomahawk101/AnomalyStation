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
/// DV819: a floor puddle or an open drink that holds something that can burn is lit by fire or a flame and burns at tg's burner
/// rate times burn.rate_multiplier, releasing its fuel's energy into its tile's air (times burn.energy_multiplier) with O2 used
/// and CO2 and water vapor made. "A tick" is one burn step: the component's process, called by hand where a test reads the
/// air before and after it, so no other SSobj step (DV803's conduction) falls between the two reads.
/// </summary>
public class UrcBurnTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public UrcBurnTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Vodka(atom a) => Amount(a, typeof(datum_reagent_consumable_ethanol_vodka));

    /// <summary>A sealed toy room of ordinary air at <paramref name="air"/>; the floor is (2, 2) to (width - 1, height - 1).</summary>
    private static AudioRoom Room(int width = Width, int height = Height, float air = T20C)
    {
        var r = new AudioRoom(width, height, seed: 8700);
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

    /// <summary>
    /// The one-tile room's floor, walled off by ordinary walls, which conduct no heat (tg: wall thermal_conductivity 0); the toy
    /// room's indestructible rim does conduct, so it stays a tile away. The floor itself is made non-conducting too: above
    /// 693 K tg's superconduction shares the air's heat with the floor's own heat capacity (LINDA_turf_tile.dm:642), which the
    /// study's sealed tile leaves out.
    /// </summary>
    private const int CellX = 4, CellY = 3;

    /// <summary>A toy room with a one-tile room at (<see cref="CellX"/>, <see cref="CellY"/>); the rest of its floor is outside it.</summary>
    private static AudioRoom OneTileRoom()
    {
        var r = Room(7, 5);
        r.In(() =>
        {
            foreach (var (x, y) in new[] { (CellX - 1, CellY), (CellX + 1, CellY), (CellX, CellY - 1), (CellX, CellY + 1) })
                Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_closed_wall)));
            Floor(CellX, CellY).thermal_conductivity = 0;
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static datum_gas_mixture Air(int x = X, int y = Y) => Floor(x, y).air;

    /// <summary>The tile's thermal energy, T times heat capacity (J).</summary>
    private static float Energy(datum_gas_mixture air) => air.temperature * Dm.num(air.heat_capacity());

    private static float Moles(datum_gas_mixture air, Type gas) => Dm.num(air.moles[gas]);

    private static obj_effect_decal_cleanable_mixed_spill Puddle(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(x, y));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle(params (Type Reagent, float Units)[] contents) => Puddle(X, Y, contents);

    private static T Cup<T>(atom loc, params (Type Reagent, float Units)[] contents) where T : obj_item_reagent_containers_cup
    {
        var cup = Dm.@new<T>(loc);
        Waiting.NoSleep(Holder(cup).clear_reagents());
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(cup).add_reagent(reagent, units));
        return cup;
    }

    /// <summary>A dummy holding a lit welder, standing at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static (mob_living_carbon_human Who, obj_item_weldingtool Welder) Welder(AudioRoom r, int x = 2, int y = 2)
    {
        var who = r.Dummy(x, y);
        var welder = r.In(() =>
        {
            var w = Dm.@new<obj_item_weldingtool>(who.loc);
            Waiting.NoSleep(who.put_in_active_hand(w));
            Waiting.NoSleep(w.attack_self(who));
            Assert.True(Dm.truthy(w.welding), "the welder is lit");
            return w;
        });
        return (who, welder);
    }

    private static bool Light(atom a, (mob_living_carbon_human Who, obj_item_weldingtool Welder) flame)
        => Waiting.NoSleep(UrcBurn.TryLight(a, flame.Who, flame.Welder));

    private static datum_component_urc_burning Fire(atom a) => QDELETED(a) ? null : a.GetComponent(typeof(datum_component_urc_burning)) as datum_component_urc_burning;

    private static bool Burning(atom a) => Fire(a) != null;

    /// <summary>Takes the fire off SSobj so a test runs each burn step itself with <see cref="Tick"/>.</summary>
    private static datum_component_urc_burning ByHand(atom a)
    {
        var fire = Fire(a);
        STOP_PROCESSING(SSobj, fire);
        return fire;
    }

    private static void Tick(datum_component_urc_burning fire) => fire.process(2);

    /// <summary>Runs the dev command <c>urc <paramref name="args"/></c>, which must not be refused.</summary>
    private static void Urc(AudioRoom r, string args)
    {
        string reply = r.In(() => DevCommands.Urc(args.Split(' ')));
        Assert.False(reply.StartsWith("no ", StringComparison.Ordinal) || reply.Contains("refused"), $"urc {args}: {reply}");
    }

    [Fact]
    public void F1_a_vodka_puddle_burns_half_a_unit_a_tick_under_a_hotspot_at_ethanols_temperature()
    {
        var r = Room();
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() => Assert.True(Light(p, flame)));
        var seen = new HashSet<long>();
        var temperatures = new HashSet<float>();
        int ticks = 0;
        float last = 30;
        for (int step = 0; step < 20 * Second; step++)
        {
            r.Step();
            r.In(() =>
            {
                if (Vodka(p) < last - 0.01f)
                {
                    ticks++;
                    last = Vodka(p);
                }
                if (Floor().active_hotspot is { } spot && !QDELETED(spot) && seen.Add(spot.dm_id))
                    temperatures.Add(spot.temperature);
            });
        }
        r.In(() =>
        {
            _output.WriteLine($"F1: {ticks} ticks, {30 - Vodka(p):0.###} u burnt, {seen.Count} hotspots at {string.Join(", ", temperatures)} K");
            Assert.True(Burning(p));
            Assert.Equal(ticks * 0.5f, 30 - Vodka(p), 0.01f);
            Assert.InRange(ticks, 9, 10);
            Assert.True(seen.Count >= ticks, $"{seen.Count} hotspots for {ticks} ticks");
            Assert.All(temperatures, t => Assert.Equal(2193, t, 0.5f));
        });
        Urc(r, "burn.rate_multiplier 1");
        var q = r.In(() => Puddle(X + 3, Y, (typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() => Assert.True(Light(q, flame)));
        var fire = r.In(() => ByHand(q));
        for (int t = 0; t < 10; t++)
            r.In(() => Tick(fire));
        r.In(() => Assert.Equal(1.0f, 30 - Vodka(q), 0.01f));
        Urc(r, "reset burn.rate_multiplier");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F2_water_does_not_light()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            Assert.False(Light(p, flame));
            Assert.False(Burning(p));
        });
        r.Step(2 * Second);
        r.In(() => Assert.Null(Floor().active_hotspot));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F3_vodka_half_and_half_with_orange_juice_does_not_light()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 15), (typeof(datum_reagent_consumable_orangejuice), 15));
            Assert.False(Light(p, flame));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F4_vodka_at_strength_50_lights_and_burns_until_the_vodka_is_gone_and_at_48_does_not()
    {
        var r = Room();
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 20), (typeof(datum_reagent_water), 6)));
        r.In(() => Assert.True(Light(p, flame), "strength 50.0 lights"));
        int steps = 0;
        while (r.In(() => Burning(p)) && steps < 600 * Second)
        {
            r.Step();
            steps++;
        }
        r.In(() =>
        {
            _output.WriteLine($"F4: out after {steps / (float)Second:0.#} s; vodka {Vodka(p):0.###} u; puddle {(QDELETED(p) ? "gone" : $"{Holder(p).total_volume:0.###} u")}");
            Assert.False(Burning(p), "it went out");
            Assert.Equal(0, Vodka(p), 0.01f);
            var q = Puddle(X + 3, Y, (typeof(datum_reagent_consumable_ethanol_vodka), 20), (typeof(datum_reagent_water), 7));
            Assert.False(Light(q, flame), "strength 48.1 does not light");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F5_heat_does_not_light_a_weak_mix_but_boiling_its_water_off_does()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            // The spec's orange juice reacts with the vodka into tg's screwdriver (drinks_alcoholic.dm), and the mix that is left
            // (15 u vodka at 65, 15 u screwdriver at 40: strength 52.5) lights. Apple juice has no recipe with vodka.
            var orange = Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 20), (typeof(datum_reagent_consumable_orangejuice), 10));
            _output.WriteLine("F5 vodka and orange juice: " + string.Join(", ", Dm.each_cast<datum_reagent>(Holder(orange).reagent_list).Select(x => $"{x.GetType().Name} {x.volume:0.##} u (boozepwr {(x as datum_reagent_consumable_ethanol)?.boozepwr})")));
            Assert.True(Light(orange, flame), "the screwdriver mix, strength 52.5, lights");
            var juice = Puddle(X - 3, Y, (typeof(datum_reagent_consumable_ethanol_vodka), 20), (typeof(datum_reagent_consumable_applejuice), 10));
            Holder(juice).set_temperature(400);
            Assert.Equal(10, Amount(juice, typeof(datum_reagent_consumable_applejuice)), 0.01f);
            Assert.False(Light(juice, flame), "apple juice does not boil away: strength 43.3");
            var water = Puddle(X + 3, Y, (typeof(datum_reagent_consumable_ethanol_vodka), 20), (typeof(datum_reagent_water), 10));
            Holder(water).set_temperature(380);
            Assert.Equal(0, Amount(water, typeof(datum_reagent_water)), 0.01f);
            Assert.True(Light(water, flame), "boiled down to neat vodka");
        });
        r.AssertNoRuntimes();
    }

    public static TheoryData<Type, bool> Drinks => new()
    {
        { typeof(datum_reagent_consumable_ethanol_beer), false },
        { typeof(datum_reagent_consumable_ethanol_wine), false },
        { typeof(datum_reagent_consumable_ethanol_gin), false },
        { typeof(datum_reagent_consumable_ethanol_whiskey), true },
        { typeof(datum_reagent_consumable_ethanol_absinthe), true },
        { typeof(datum_reagent_consumable_ethanol_hooch), true },
    };

    [Theory]
    [MemberData(nameof(Drinks))]
    public void F6_a_neat_drink_lights_exactly_when_its_boozepwr_is_50_or_more(Type drink, bool lights)
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            var p = Puddle((drink, 20));
            float boozepwr = ((datum_reagent_consumable_ethanol)Holder(p).has_reagent(drink)).boozepwr;
            _output.WriteLine($"F6: {drink.Name} boozepwr {boozepwr}");
            Assert.Equal(lights, boozepwr >= 50);
            Assert.Equal(lights, Light(p, flame));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F7_a_liquid_plasma_puddle_burns_with_tgs_plasma_fire_energy()
    {
        var r = Room();
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_toxin_plasma), 20)));
        r.In(() => Assert.True(Light(p, flame)));
        var fire = r.In(() => ByHand(p));
        r.In(() =>
        {
            var air = Air();
            float energy = Energy(air), oxygen = Moles(air, typeof(datum_gas_oxygen)), plasma = Amount(p, typeof(datum_reagent_toxin_plasma));
            Tick(fire);
            float burnt = plasma - Amount(p, typeof(datum_reagent_toxin_plasma));
            _output.WriteLine($"F7 tick 1: {burnt:0.###} u burnt; energy +{(Energy(air) - energy) / 1e6:0.####} MJ; O2 -{oxygen - Moles(air, typeof(datum_gas_oxygen)):0.###} mol; hotspot {Floor().active_hotspot?.temperature} K");
            Assert.Equal(1.5f, burnt, 0.01f);
            Assert.Equal(4.5e6f, Energy(air) - energy, 4.5e4f);
            Assert.Equal(2.1f, oxygen - Moles(air, typeof(datum_gas_oxygen)), 0.021f);
            Assert.Equal(4500, Floor().active_hotspot.temperature, 1f);
        });
        // Back on SSobj: the rest burns or boils to gas.
        r.In(() => START_PROCESSING(SSobj, fire));
        for (int s = 1; s <= 4; s++)
        {
            r.Step(Second);
            r.In(() => _output.WriteLine($"F7 t={s} s: puddle {Amount(p, typeof(datum_reagent_toxin_plasma)):0.###} u at {(QDELETED(p) ? 0 : Holder(p).chem_temp):0.#} K, burning {Burning(p)}; plasma gas {Moles(Air(), typeof(datum_gas_plasma)):0.###} mol; air {Air().temperature:0.#} K"));
        }
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F8_cold_burners_do_not_light()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            Assert.False(Light(Puddle((typeof(datum_reagent_medicine_cryoxadone), 20)), flame), "cryoxadone");
            var glass = Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor(X + 2, Y), (typeof(datum_reagent_cryostylane), 20), (typeof(datum_reagent_oxygen), 5));
            Assert.False(Light(glass, flame), "cryostylane with oxygen");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F9_soup_never_burns()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() => Assert.False(Light(Puddle((typeof(datum_reagent_consumable_nutriment_soup_tomato), 20)), flame)));
        r.AssertNoRuntimes();
    }

    private static bool HasFire(atom a) => Dm.each<object>(a.overlays).Any(o => o is IDmAppearance { icon_state: "fire" });

    [Fact]
    public void F10_a_glass_of_whiskey_burns_with_a_fire_overlay_and_a_bottle_capped_again_goes_out()
    {
        var r = Room();
        var flame = Welder(r);
        var glass = r.In(() => Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor(), (typeof(datum_reagent_consumable_ethanol_whiskey), 20)));
        r.In(() => Assert.True(Light(glass, flame)));
        r.Step(20 * Second + 1);
        r.In(() =>
        {
            float burnt = 20 - Amount(glass, typeof(datum_reagent_consumable_ethanol_whiskey));
            _output.WriteLine($"F10: {burnt:0.###} u burnt in 20 s; fire overlay {HasFire(glass)}");
            Assert.True(Burning(glass));
            Assert.InRange(burnt, 4.5f - 0.01f, 5.0f + 0.01f);
            Assert.True(HasFire(glass), "the fire overlay");
        });
        var bottle = r.In(() =>
        {
            var b = Cup<obj_item_reagent_containers_cup_glass_waterbottle>(Floor(X + 2, Y));
            Waiting.NoSleep(b.click_alt(flame.Who));
            Waiting.NoSleep(Holder(b).add_reagent(typeof(datum_reagent_consumable_ethanol_whiskey), 20));
            Assert.True(Light(b, flame), "the uncapped bottle lights");
            Waiting.NoSleep(b.click_alt(flame.Who));
            Assert.False(Dm.truthy(b.is_open_container()), "capped again");
            return b;
        });
        r.Step(2 * Second + 1);
        r.In(() =>
        {
            Assert.False(Burning(bottle), "out at the next tick");
            Assert.False(HasFire(bottle), "the overlay is gone");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F11_a_beaker_a_bucket_and_a_sealed_can_do_not_light()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            var whiskey = (typeof(datum_reagent_consumable_ethanol_whiskey), 20f);
            Assert.False(Light(Cup<obj_item_reagent_containers_cup_beaker>(Floor(), whiskey), flame), "beaker");
            Assert.False(Light(Cup<obj_item_reagent_containers_cup_bucket>(Floor(), whiskey), flame), "bucket");
            var can = Cup<obj_item_reagent_containers_cup_soda_cans_cola>(Floor(), whiskey);
            Assert.False(Dm.truthy(can.is_open_container()), "the can is unopened");
            Assert.False(Light(can, flame), "sealed can");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F12_water_on_its_tile_puts_a_puddle_out_at_once()
    {
        var r = Room();
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() => Assert.True(Light(p, flame)));
        r.Step(3 * Second);
        r.In(() =>
        {
            Assert.True(Burning(p));
            var splash = Dm.@new<datum_reagents>(5);
            Waiting.NoSleep(splash.add_reagent(typeof(datum_reagent_water), 5));
            Waiting.NoSleep(splash.expose(Floor(), TOUCH));
            Assert.False(Burning(p), "out at once");
        });
        r.Step(2 * Second + 1);
        r.In(() => Assert.Null(Floor().active_hotspot));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F13_without_oxygen_it_goes_out_at_the_next_tick()
    {
        var r = OneTileRoom();
        var flame = Welder(r);
        var p = r.In(() => Puddle(CellX, CellY, (typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() =>
        {
            Assert.True(Light(p, flame));
            var air = Air(CellX, CellY);
            foreach (object gas in Dm.each<object>(air.moles.Copy()))
                air.moles[gas] = 0;
            air.moles[typeof(datum_gas_nitrogen)] = 100f;
        });
        r.Step(2 * Second + 1);
        r.In(() => Assert.False(Burning(p)));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F14_a_burning_puddle_lights_the_one_beside_it()
    {
        var r = Room();
        var flame = Welder(r);
        var (a, b) = r.In(() => (Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 20)), Puddle(X + 1, Y, (typeof(datum_reagent_consumable_ethanol_vodka), 20))));
        r.In(() => Assert.True(Light(a, flame)));
        int steps = 0;
        while (!r.In(() => Burning(b)) && steps < 3 * Second)
        {
            r.Step();
            steps++;
        }
        _output.WriteLine($"F14: the neighbour lit after {steps / (float)Second:0.##} s");
        r.In(() => Assert.True(Burning(a) && Burning(b)));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F15_an_extinguisher_with_its_safety_off_puts_a_burning_glass_out()
    {
        var r = Room();
        var flame = Welder(r);
        var glass = r.In(() => Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor(), (typeof(datum_reagent_consumable_ethanol_whiskey), 20)));
        r.In(() => Assert.True(Light(glass, flame)));
        var user = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            var extinguisher = Dm.@new<obj_item_extinguisher>(user.loc);
            Waiting.NoSleep(user.put_in_active_hand(extinguisher));
            extinguisher.safety = 0;
            Waiting.NoSleep(glass.base_item_interaction(user, extinguisher, Dm.list()));
            Assert.False(Burning(glass));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F16_a_fruit_wine_burns_by_its_own_boozepwr()
    {
        var r = Room();
        var flame = Welder(r);
        r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            var data = Dm.list(Dm.kv("names", Dm.list(Dm.kv("apple", 1))), Dm.kv("tastes", Dm.list(Dm.kv("apple", 1))), Dm.kv("boozepwr", 80), Dm.kv("color", "#ff0000"));
            Waiting.NoSleep(Holder(p).add_reagent(typeof(datum_reagent_consumable_ethanol_fruit_wine), 20, data: data));
            var wine = (datum_reagent_consumable_ethanol)Holder(p).has_reagent(typeof(datum_reagent_consumable_ethanol_fruit_wine));
            _output.WriteLine($"F16: fruit wine boozepwr {wine.boozepwr} (type default {new datum_reagent_consumable_ethanol_fruit_wine().boozepwr})");
            Assert.Equal(80, wine.boozepwr);
            Assert.True(Light(p, flame));
            float multiplier = UrcTunables.BurnEnergyMultiplier.Value;
            Assert.Equal((0.8f * UrcTunables.BurnEnergyAlcohol.Value - 0.2f * 40.7f / 20) * multiplier * 1000, UrcBurn.Energy.Of(wine).Value.Joules, 1f);
        });
        r.AssertNoRuntimes();
    }

    /// <summary>F17 and F22: a drinking glass of 30 u welding fuel lit in a one-tile room, run by hand.</summary>
    private static (AudioRoom R, obj_item_reagent_containers_cup_glass_drinkingglass Glass, datum_component_urc_burning Fire) FuelGlass()
    {
        var r = OneTileRoom();
        var flame = Welder(r);
        var glass = r.In(() => Cup<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor(CellX, CellY), (typeof(datum_reagent_fuel), 30)));
        r.In(() => Assert.True(Light(glass, flame)));
        return (r, glass, r.In(() => ByHand(glass)));
    }

    /// <summary>One hand-run tick of <paramref name="fire"/>: the units burnt and the tile's energy gain (J), O2 used and CO2 and vapor made.</summary>
    private static (float Units, float Energy, float O2, float Co2, float H2O) Measure(atom container, Type reagent, datum_component_urc_burning fire, datum_gas_mixture air)
    {
        float units = Amount(container, reagent), energy = Energy(air);
        float o2 = Moles(air, typeof(datum_gas_oxygen)), co2 = Moles(air, typeof(datum_gas_carbon_dioxide)), h2o = Moles(air, typeof(datum_gas_water_vapor));
        Tick(fire);
        return (units - Amount(container, reagent), Energy(air) - energy, o2 - Moles(air, typeof(datum_gas_oxygen)),
            Moles(air, typeof(datum_gas_carbon_dioxide)) - co2, Moles(air, typeof(datum_gas_water_vapor)) - h2o);
    }

    [Theory]
    [InlineData("tg", 4627f)]
    [InlineData("real", 719f)]
    public void F17_a_welding_fuel_glass_puts_its_fuels_energy_and_products_into_a_one_tile_room(string preset, float end)
    {
        var (r, glass, fire) = FuelGlass();
        Urc(r, $"preset {preset}");
        float perUnit = r.In(() => UrcBurn.Energy.Of(new datum_reagent_fuel()).Value.Joules);
        int ticks = 0;
        while (r.In(() => Burning(glass)) && ticks < 40)
        {
            var m = r.In(() => Measure(glass, typeof(datum_reagent_fuel), fire, Air(CellX, CellY)));
            if (!r.In(() => Burning(glass)))
                break;
            ticks++;
            Assert.Equal(1.0f, m.Units, 0.001f);
            Assert.Equal(perUnit, m.Energy, perUnit * 0.01f);
            Assert.Equal(0.0771f, m.O2, 0.0771f * 0.01f);
            Assert.Equal(0.0514f, m.Co2, 0.0514f * 0.01f);
            Assert.Equal(0.0514f, m.H2O, 0.0514f * 0.01f);
            r.Step(2 * Second);
        }
        float temperature = r.In(() => Air(CellX, CellY).temperature);
        _output.WriteLine($"F17 {preset}: {perUnit / 1000:0.#} kJ/u; out after {ticks} ticks; air {temperature:0.#} K");
        Assert.InRange(ticks, 29, 31);
        Assert.Equal(end, temperature, end * 0.03f);
        Urc(r, "reset");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F18_the_heat_a_burnt_unit_stored_goes_to_the_air()
    {
        var r = Room();
        r.In(() =>
        {
            var air = (datum_gas_mixture)Air().copy(); // the room's standard air, off the map
            air.temperature = T20C;
            float capacity = Dm.num(air.heat_capacity()), before = Energy(air);
            UrcBurn.ReleaseStoredHeat(air, 0.5f, 600);
            float expected = (100 * 600 + capacity * T20C) / (100 + capacity);
            _output.WriteLine($"F18: T* {air.temperature:0.###} K (expected {expected:0.###})");
            Assert.Equal(expected, air.temperature, 0.01f);
            Assert.Equal(before + 100 * 600, Energy(air) + 100 * air.temperature, (before + 100 * 600) * 1e-4f);
        });
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() =>
        {
            Holder(p).chem_temp = 400;
            Assert.True(Light(p, flame));
            var fire = ByHand(p);
            var air = Air();
            float capacity = Dm.num(air.heat_capacity()), shared = (100 * 400 + capacity * air.temperature) / (100 + capacity);
            float release = 100 * (400 - shared), energy = 0.5f * UrcBurn.Energy.Of(Holder(p).has_reagent(typeof(datum_reagent_consumable_ethanol_vodka)) as datum_reagent).Value.Joules;
            float gain = Measure(p, typeof(datum_reagent_consumable_ethanol_vodka), fire, air).Energy;
            _output.WriteLine($"F18 room: gain {gain:0} J; release {release:0} J + E {energy:0} J");
            Assert.Equal(release + energy, gain, (release + energy) * 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Theory]
    [InlineData("tg", 37f, 1f)]
    [InlineData("real", 3.7f, 0.2f)]
    public void F19_the_flame_carries_the_fires_energy_and_does_not_heat_its_own_puddle(string preset, float volume, float tolerance)
    {
        var r = Room();
        Urc(r, $"preset {preset}");
        var flame = Welder(r);
        var p = r.In(() => Puddle((typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() =>
        {
            Holder(p).chem_temp = T20C;
            Assert.True(Light(p, flame));
            var fire = ByHand(p);
            var air = Air();
            float energy = 0.5f * UrcBurn.Energy.Of(Holder(p).has_reagent(typeof(datum_reagent_consumable_ethanol_vodka)) as datum_reagent).Value.Joules;
            float v = UrcBurn.FlameVolume(energy, air, 2193);
            float chem = Holder(p).chem_temp;
            float gain = Measure(p, typeof(datum_reagent_consumable_ethanol_vodka), fire, air).Energy;
            _output.WriteLine($"F19 {preset}: hotspot volume {v:0.###} L at {Floor().active_hotspot?.temperature} K; gain {gain:0} J of E {energy:0} J; puddle {chem} -> {Holder(p).chem_temp} K");
            Assert.Equal(volume, v, tolerance);
            Assert.Equal(2193, Floor().active_hotspot.temperature, 0.5f);
            Assert.Equal(energy, gain, energy * 0.01f);
            Assert.Equal(chem, Holder(p).chem_temp, 0.001f);
        });
        Urc(r, "reset");
        r.AssertNoRuntimes();
    }

    [Theory]
    [InlineData("tg")]
    [InlineData("real")]
    public void F20_its_own_steam_does_not_put_a_vodka_fire_out(string preset)
    {
        var r = Room(9, 9, air: 263.15f);
        Urc(r, $"preset {preset}");
        var flame = Welder(r, 2, 2);
        var p = r.In(() => Puddle(5, 5, (typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() => Assert.True(Light(p, flame)));
        int steps = 0;
        float vapor = 0, coldest = float.MaxValue, water = 0;
        while (r.In(() => Burning(p)) && steps < 200 * Second)
        {
            r.Step();
            steps++;
            r.In(() =>
            {
                vapor = max(vapor, Moles(Air(5, 5), typeof(datum_gas_water_vapor)));
                coldest = min(coldest, Air(5, 5).temperature);
                water = max(water, Amount(p, typeof(datum_reagent_water)));
            });
        }
        _output.WriteLine($"F20 {preset}: out after {steps / (float)Second:0.#} s; fire tile's vapor peak {vapor:0.####} mol, lowest {coldest:0.#} K; water in the puddle {water:0.###} u; vodka left {r.In(() => Vodka(p)):0.###} u");
        Assert.Equal(0, water);
        Assert.Equal(0, r.In(() => Vodka(p)), 0.01f);
        Assert.InRange(steps / (float)Second, 118, 122);
        Urc(r, "reset");
        r.AssertNoRuntimes();
    }

    [Theory]
    [InlineData("tg", 1058f)]
    [InlineData("real", 366f)]
    public void F21_a_vodka_puddle_burnt_out_in_a_one_tile_room(string preset, float end)
    {
        var r = OneTileRoom();
        Urc(r, $"preset {preset}");
        var flame = Welder(r);
        var p = r.In(() => Puddle(CellX, CellY, (typeof(datum_reagent_consumable_ethanol_vodka), 30)));
        r.In(() => Assert.True(Light(p, flame)));
        int steps = 0;
        while (r.In(() => Burning(p)) && steps < 200 * Second)
        {
            r.Step();
            steps++;
        }
        r.Step(30 * Second);
        float temperature = r.In(() => Air(CellX, CellY).temperature);
        _output.WriteLine($"F21 {preset}: out after {steps / (float)Second:0.#} s; air {temperature:0.#} K 30 s later");
        Assert.Equal(end, temperature, end * 0.05f);
        Urc(r, "reset");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F22_the_fire_values_change_at_the_next_tick()
    {
        var (r, glass, fire) = FuelGlass();
        (float Units, float Energy, float O2, float Co2, float H2O) Next() => r.In(() => Measure(glass, typeof(datum_reagent_fuel), fire, Air(CellX, CellY)));
        Next();
        var second = Next();
        Urc(r, "burn.energy_multiplier 1");
        var third = Next();
        _output.WriteLine($"F22: {second.Energy:0} J, then at x1 {third.Energy:0} J");
        Assert.Equal(second.Energy / 10, third.Energy, second.Energy / 10 * 0.01f);
        Urc(r, "preset tg");
        Assert.Equal(second.Energy, Next().Energy, second.Energy * 0.01f);
        r.In(() =>
        {
            Assert.StartsWith("no URC preset 'hot'", DevCommands.Urc("preset", "hot"), StringComparison.Ordinal);
            Assert.Equal(10, UrcTunables.BurnEnergyMultiplier.Value);
        });
        Urc(r, "burn.rate_multiplier 10");
        Assert.Equal(2.0f, Next().Units, 0.001f);
        Urc(r, "reset");
        r.AssertNoRuntimes();
    }
}
