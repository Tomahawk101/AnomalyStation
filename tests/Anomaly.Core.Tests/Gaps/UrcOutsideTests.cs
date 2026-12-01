using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tests.Gaps.GapsHarness;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV846 in a toy room of iron floor at 320 K (above water's condensation point, so no vapor condenses back): floor holders fade by
/// a half-life where their floor's air is at or below <c>outside.vacuum_kpa</c> (every reagent, vanishing with no gas) or on an
/// outdoor area's floor with air (only gas-capable reagents, into the tile's air); nothing fades under reagent weather. Boiling
/// makes gas only in the pressure's share of the threshold. A vacuum tile is one walled in on four sides with its air removed; a
/// low-pressure tile is the same with nitrogen put back. A run of 600 s is stepped as 605 s, so exactly 60 fade ticks of 10 s land.
/// </summary>
public class UrcOutsideTests(ITestOutputHelper output)
{
    private const int X = 6, Y = 4;
    private const float Tick = 10;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static AudioRoom Room(ulong seed, float air = 320)
    {
        var r = new AudioRoom(13, 9, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= 13; x++)
                for (int y = 1; y <= 9; y++)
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

    private static void Tune(AudioRoom r, string name, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find(name), value));

    /// <summary>Walls in (<paramref name="x"/>, <paramref name="y"/>) and leaves <paramref name="kpa"/> of nitrogen at 293.15 K in its air (none at 0).</summary>
    private static void Seal(AudioRoom r, float kpa = 0, int x = X, int y = Y)
    {
        r.In(() =>
        {
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                Waiting.NoSleep(locate(x + dx, y + dy, 1).ChangeTurf(typeof(turf_closed_wall)));
            var air = (datum_gas_mixture)Floor(x, y).air;
            air.remove_ratio(1);
            air.temperature = T20C;
            if (kpa > 0)
                Floor(x, y).atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_N2, kpa * CELL_VOLUME / (R_IDEAL_GAS_EQUATION * T20C), T20C));
        });
        r.Step(Second);
    }

    private static float Pressure(int x = X, int y = Y) => UrcOutside.Pressure(Floor(x, y));

    private static float Moles(Type gas, int x = X, int y = Y) => Dm.num(((datum_gas_mixture)Floor(x, y).air).moles[gas]);

    private static float AllMoles(int x = X, int y = Y) => Dm.num(((datum_gas_mixture)Floor(x, y).air).total_moles());

    /// <summary>Moles of <paramref name="gas"/> in the whole room's air.</summary>
    private static float RoomMoles(Type gas)
    {
        float total = 0;
        for (int x = 1; x <= 13; x++)
            for (int y = 1; y <= 9; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[gas]);
        return total;
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle(AudioRoom r, params (Type Reagent, float Units)[] contents) => r.In(() =>
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units, reagtemp: ((datum_gas_mixture)Floor().air).temperature));
        return p;
    });

    private static float Juice(AudioRoom r, atom p) => r.In(() => Amount(p, typeof(datum_reagent_consumable_orangejuice)));

    private static void Run(AudioRoom r, float seconds) => r.Step((int)((seconds + Tick / 2) * Second));

    private static void Outdoors(AudioRoom r) => r.In(() => ((area)get_area(Floor())).outdoors = TRUE);

    /// <summary>A storm of <paramref name="weather"/> over the room's area, past its start-up: tg's constructor, then its main stage set directly, with no subsystem tasks, so the storm acts on nothing.</summary>
    private static datum_weather Storm(AudioRoom r, Type weather, Type reagent = null) => r.In(() =>
    {
        var storm = (datum_weather)Dm.@new(weather, Dm.list(1), reagent == null ? null : Dm.list(Dm.kv(WEATHER_FORCED_REAGENT, reagent)));
        storm.impacted_areas = Dm.list(get_area(Floor()));
        storm.subsystem_tasks = Dm.list();
        storm.stage = MAIN_STAGE;
        Dm.append(ref SSweather.processing, storm);
        return storm;
    });

    [Fact]
    public void F1_F3_juice_on_a_vacuum_tile_halves_in_600_s_and_adds_no_gas_and_a_half_life_of_0_keeps_it()
    {
        var r = Room(8461);
        Seal(r);
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 600);
        float left = Juice(r, p), gas = r.In(() => AllMoles());
        output.WriteLine($"F1: {left:0.000} u after 600 s; tile gas {gas:0.0000} mol, {r.In(() => Pressure()):0.000} kPa");
        Assert.Equal(10, left, 0.1f);
        Assert.Equal(0, gas, 0.0001f);

        var r3 = Room(8463);
        Seal(r3);
        Tune(r3, "outside.fade_half_life", 0);
        var p3 = Puddle(r3, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r3, 600);
        output.WriteLine($"F3: {Juice(r3, p3):0.000} u with the half-life at 0");
        Assert.Equal(20, Juice(r3, p3), 0.001f);
        r.AssertNoRuntimes();
        r3.AssertNoRuntimes();
    }

    [Fact]
    public void F2_a_60_s_half_life_halves_it_each_minute()
    {
        var r = Room(8462);
        Seal(r);
        Tune(r, "outside.fade_half_life", 60);
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 60);
        float first = Juice(r, p);
        r.Step(60 * Second);
        float second = Juice(r, p);
        output.WriteLine($"F2: {first:0.000} u, then {second:0.000} u");
        Assert.Equal(10, first, 0.05f);
        Assert.Equal(5, second, 0.05f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F4_F4b_water_on_a_vacuum_tile_fades_and_dries_with_no_vapor_and_dries_as_before_at_101_kPa()
    {
        var r = Room(8464);
        Seal(r);
        Tune(r, "outside.fade_half_life", 60);
        var p = Puddle(r, (typeof(datum_reagent_water), 20));
        float faded = r.In(() =>
        {
            Waiting.NoSleep(UrcOutside.Fade(p, Tick)); // one fade tick
            return 20 - Amount(p, typeof(datum_reagent_water));
        });
        Tune(r, "outside.fade_half_life", 0);
        float before = r.In(() => Amount(p, typeof(datum_reagent_water)));
        r.Step(10 * Second);
        float dried = before - r.In(() => Amount(p, typeof(datum_reagent_water)));
        float vapor = r.In(() => Moles(typeof(datum_gas_water_vapor)));
        output.WriteLine($"F4: the fade tick removed {faded:0.000} u (expected {20 * (1 - MathF.Pow(0.5f, 10f / 60)):0.000}); DV805's drying then {dried:0.000} u in 10 s; vapor {vapor:0.0000} mol");
        Assert.Equal(20 * (1 - MathF.Pow(0.5f, 10f / 60)), faded, 0.05f);
        Assert.InRange(dried, 5, 8.5f);
        Assert.Equal(0, vapor, 0.0001f);

        var b = Room(8465);
        var q = Puddle(b, (typeof(datum_reagent_water), 20));
        float kpa = b.In(() => Pressure());
        b.Step(10 * Second);
        float water = b.In(() => Amount(q, typeof(datum_reagent_water))), air = b.In(() => RoomMoles(typeof(datum_gas_water_vapor)));
        output.WriteLine($"F4b: at {kpa:0.0} kPa, {water:0.000} u left, {air * FloorPuddle.UnitsPerMole:0.000} u as vapor");
        Assert.True(water < 15, "the puddle dried");
        Assert.Equal(20, water + air * FloorPuddle.UnitsPerMole, 0.01f);
        r.AssertNoRuntimes();
        b.AssertNoRuntimes();
    }

    [Fact]
    public void F5_indoors_at_101_kPa_nothing_fades()
    {
        var r = Room(8466);
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 600);
        output.WriteLine($"F5: {Juice(r, p):0.000} u at {r.In(() => Pressure()):0.0} kPa, outdoors {r.In(() => ((area)get_area(Floor())).outdoors)}");
        Assert.Equal(20, Juice(r, p), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F6_a_15_kPa_tile_fades_only_once_the_threshold_is_raised_above_it()
    {
        var r = Room(8467);
        Seal(r, 15);
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 600);
        float kept = Juice(r, p);
        Tune(r, "outside.vacuum_kpa", 20);
        r.Step(600 * Second);
        float faded = Juice(r, p);
        output.WriteLine($"F6: at {r.In(() => Pressure()):0.00} kPa, {kept:0.000} u with the threshold at 10; {faded:0.000} u 600 s after raising it to 20");
        Assert.Equal(20, kept, 0.001f);
        Assert.Equal(10, faded, 0.1f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F7_outdoors_with_air_the_water_goes_to_the_air_and_the_juice_stays()
    {
        var r = Room(8468);
        Outdoors(r);
        Tune(r, "outside.planet_half_life", 60);
        Tune(r, "puddle.drying_seconds", 60); // DV805's slowest drying, so the fade shows
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 10), (typeof(datum_reagent_water), 10));
        Run(r, 60);
        float juice = Juice(r, p), water = r.In(() => Amount(p, typeof(datum_reagent_water))), vapor = r.In(() => RoomMoles(typeof(datum_gas_water_vapor)));
        output.WriteLine($"F7: juice {juice:0.000}; water {water:0.000} + vapor {vapor * FloorPuddle.UnitsPerMole:0.000} u = {water + vapor * FloorPuddle.UnitsPerMole:0.000}");
        Assert.Equal(10, juice, 0.001f);
        Assert.True(water < 5.5f, "the water faded as well as dried");
        Assert.Equal(10, water + vapor * FloorPuddle.UnitsPerMole, 0.05f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F7b_outdoors_with_air_non_gas_reagents_stay_an_hour()
    {
        var r = Room(8469);
        Outdoors(r);
        Tune(r, "blood.dry_units_per_second", 0);
        var (pool, ants, pile, splatter) = Holders(r, 10, 5);
        Run(r, 3600);
        var left = Left(r, pool, ants, pile, splatter);
        output.WriteLine($"F7b: fuel {left.Pool:0.000}, ants {left.Ants:0.000}, sugar {left.Pile:0.000}, blood {left.Blood:0.000}");
        Assert.Equal((10f, 10f, 10f, 5f), (Round(left.Pool), Round(left.Ants), Round(left.Pile), Round(left.Blood)));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F7c_liquid_halon_outdoors_at_200_K_evaporates_into_the_air()
    {
        var r = Room(8470, air: 200);
        Outdoors(r);
        Tune(r, "outside.planet_half_life", 600);
        var p = Puddle(r, (typeof(datum_reagent_halon), 10));
        Run(r, 600);
        float halon = r.In(() => Amount(p, typeof(datum_reagent_halon))), gas = r.In(() => RoomMoles(typeof(datum_gas_halon)));
        output.WriteLine($"F7c: {halon:0.000} u halon left at {r.In(() => Holder(p).chem_temp):0.0} K; {gas:0.0000} mol halon in the air");
        Assert.Equal(5, halon, 0.05f);
        Assert.Equal(0.25f, gas, 0.01f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F8_rain_over_the_area_pauses_the_fade_until_it_ends()
    {
        var r = Room(8471);
        Seal(r);
        var storm = Storm(r, typeof(datum_weather_particle_rain_storm), typeof(datum_reagent_consumable_orangejuice));
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 600);
        float during = Juice(r, p);
        r.In(() => storm.stage = END_STAGE);
        r.Step(600 * Second);
        float after = Juice(r, p);
        output.WriteLine($"F8: {during:0.000} u after 600 s of rain; {after:0.000} u 600 s after it ended");
        Assert.Equal(20, during, 0.001f);
        Assert.Equal(10, after, 0.1f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F9_on_a_vacuum_tile_a_fuel_pool_an_ant_pile_a_powder_pile_and_a_splatter_each_halve()
    {
        var r = Room(8472);
        Seal(r);
        Tune(r, "blood.dry_units_per_second", 0);
        var (pool, ants, pile, splatter) = Holders(r, 20, 10);
        Run(r, 600);
        var left = Left(r, pool, ants, pile, splatter);
        output.WriteLine($"F9: fuel {left.Pool:0.000}, ants {left.Ants:0.000}, sugar {left.Pile:0.000}, blood {left.Blood:0.000} backed units; tile gas {r.In(() => AllMoles()):0.0000} mol");
        Assert.Equal(10, left.Pool, 0.1f);
        Assert.Equal(10, left.Ants, 0.1f);
        Assert.Equal(10, left.Pile, 0.1f);
        Assert.Equal(5, left.Blood, 0.05f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void F10_an_ash_storm_does_not_pause_the_fade()
    {
        var r = Room(8473);
        Outdoors(r);
        Tune(r, "outside.planet_half_life", 60);
        Tune(r, "puddle.drying_seconds", 60);
        Storm(r, typeof(datum_weather_particle_ash_storm));
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 10), (typeof(datum_reagent_water), 10));
        Run(r, 60);
        float water = r.In(() => Amount(p, typeof(datum_reagent_water)));
        output.WriteLine($"F10: water {water:0.000} u after 60 s under an ash storm; juice {Juice(r, p):0.000}");
        Assert.True(water < 5.5f, "the water kept fading");
        Assert.Equal(10, Juice(r, p), 0.001f);
        r.AssertNoRuntimes();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 0.5f)]
    [InlineData(20, 1)]
    public void B1_B3_water_boiling_on_a_sealed_tile_makes_vapor_in_the_pressure_share_of_the_threshold(float kpa, float vaporMoles)
    {
        var r = Room(8474);
        Seal(r, kpa);
        var p = Puddle(r, (typeof(datum_reagent_water), 20));
        float before = r.In(() => Moles(typeof(datum_gas_water_vapor)));
        r.In(() => Holder(p).set_temperature(380));
        float water = r.In(() => Amount(p, typeof(datum_reagent_water))), vapor = r.In(() => Moles(typeof(datum_gas_water_vapor))) - before;
        output.WriteLine($"B at {r.In(() => Pressure()):0.00} kPa: water {water:0.000} u, vapor {vapor:0.0000} mol");
        Assert.Equal(0, water, 0.001f);
        Assert.Equal(vaporMoles, vapor, 0.01f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B4_an_open_glass_boiling_on_a_5_kPa_tile_makes_half_the_vapor()
    {
        var r = Room(8475);
        Seal(r, 5);
        var glass = r.In(() =>
        {
            var g = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor());
            Waiting.NoSleep(Holder(g).add_reagent(typeof(datum_reagent_water), 20));
            return g;
        });
        float before = r.In(() => Moles(typeof(datum_gas_water_vapor)));
        r.In(() => Holder(glass).set_temperature(380));
        float water = r.In(() => Amount(glass, typeof(datum_reagent_water))), vapor = r.In(() => Moles(typeof(datum_gas_water_vapor))) - before;
        output.WriteLine($"B4: water {water:0.000} u, vapor {vapor:0.0000} mol");
        Assert.Equal(0, water, 0.001f);
        Assert.Equal(0.5f, vapor, 0.01f);
        r.AssertNoRuntimes();
    }

    /// <summary>
    /// <see cref="Seal"/>s the tile at 0 kPa and moves it into a station area (a science lab): a spaced station floor (VF). The empty
    /// air is set to <paramref name="kelvin"/>, which the next puddle takes; 320 K keeps its vapor from condensing back (DV808).
    /// </summary>
    private static void Spaced(AudioRoom r, float kelvin = 320)
    {
        Seal(r);
        r.In(() =>
        {
            Floor().change_area((area)Floor().loc, Dm.@new<area_station_science_lab>());
            ((datum_gas_mixture)Floor().air).temperature = kelvin;
        });
    }

    private static float Vapor(AudioRoom r, int x = X, int y = Y) => r.In(() => Moles(typeof(datum_gas_water_vapor), x, y));

    [Fact]
    public void V1_water_on_a_spaced_station_floor_fades_into_its_air()
    {
        var r = Room(8480);
        Spaced(r);
        Tune(r, "puddle.drying_seconds", 60);
        Tune(r, "outside.spaced_half_life", 60);
        var p = Puddle(r, (typeof(datum_reagent_water), 20));
        Run(r, 60);
        float water = r.In(() => Amount(p, typeof(datum_reagent_water))), vapor = Vapor(r);
        output.WriteLine($"V1: water {water:0.000} u, vapor {vapor:0.0000} mol; water + 20 x vapor = {water + vapor * FloorPuddle.UnitsPerMole:0.000} u");
        Assert.Equal(20, water + vapor * FloorPuddle.UnitsPerMole, 0.05f);
        Assert.True(water < 10, "the water faded");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V2_water_on_a_spaced_station_floor_dries_at_the_default_into_its_air()
    {
        var r = Room(8481);
        Spaced(r);
        var p = Puddle(r, (typeof(datum_reagent_water), 20));
        Run(r, 30);
        float water = r.In(() => Amount(p, typeof(datum_reagent_water))), vapor = Vapor(r);
        output.WriteLine($"V2: water {water:0.000} u after 30 s; the tile gained {vapor:0.0000} mol vapor, {r.In(() => Pressure()):0.000} kPa");
        Assert.Equal(0, water, 0.01f);
        Assert.Equal(1, vapor, 0.02f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V3_V8_juice_and_liquid_plasma_on_a_spaced_station_floor_fade_as_in_vacuum_with_no_gas()
    {
        var r = Room(8482);
        Spaced(r);
        Tune(r, "outside.fade_half_life", 60);
        var p = Puddle(r, (typeof(datum_reagent_consumable_orangejuice), 20));
        Run(r, 60);
        float juice = Juice(r, p), gas = r.In(() => AllMoles());
        output.WriteLine($"V3: juice {juice:0.000} u after 60 s; tile gas {gas:0.0000} mol");
        Assert.Equal(10, juice, 0.01f);
        Assert.Equal(0, gas, 0.0001f);

        var r8 = Room(8488);
        Spaced(r8, T20C);
        Tune(r8, "outside.fade_half_life", 60);
        var q = Puddle(r8, (typeof(datum_reagent_toxin_plasma), 20));
        Run(r8, 60);
        float plasma = r8.In(() => Amount(q, typeof(datum_reagent_toxin_plasma))), plasmaGas = r8.In(() => Moles(typeof(datum_gas_plasma)));
        output.WriteLine($"V8: liquid plasma {plasma:0.000} u after 60 s at {r8.In(() => Holder(q).chem_temp):0.0} K; plasma gas {plasmaGas:0.0000} mol");
        Assert.Equal(10, plasma, 0.01f);
        Assert.Equal(0, plasmaGas, 0.0001f);
        r.AssertNoRuntimes();
        r8.AssertNoRuntimes();
    }

    [Fact]
    public void V4_V5_water_boiling_at_0_kPa_makes_all_its_vapor_on_a_station_floor_and_none_off_station()
    {
        float Boiled(AudioRoom r)
        {
            var p = Puddle(r, (typeof(datum_reagent_water), 20));
            r.In(() => Holder(p).set_temperature(380));
            Assert.Equal(0, r.In(() => Amount(p, typeof(datum_reagent_water))), 0.001f);
            return Vapor(r);
        }
        var station = Room(8484);
        Spaced(station);
        var testroom = Room(8485);
        Seal(testroom);
        float onStation = Boiled(station), offStation = Boiled(testroom);
        output.WriteLine($"V4: {onStation:0.0000} mol vapor on the spaced station floor; V5: {offStation:0.0000} mol in the test room's area");
        Assert.Equal(1, onStation, 0.01f);
        Assert.Equal(0, offStation, 0.0001f);
        station.AssertNoRuntimes();
        testroom.AssertNoRuntimes();
    }

    [Fact]
    public void V6_liquid_halon_on_a_spaced_station_floor_at_200_K_halves_into_its_air_in_600_s()
    {
        var r = Room(8486);
        Spaced(r, 200);
        Tune(r, "outside.spaced_half_life", 600);
        var p = Puddle(r, (typeof(datum_reagent_halon), 10));
        Run(r, 600);
        float halon = r.In(() => Amount(p, typeof(datum_reagent_halon))), gas = r.In(() => Moles(typeof(datum_gas_halon)));
        output.WriteLine($"V6: {halon:0.000} u halon left; {gas:0.0000} mol halon in the air");
        Assert.Equal(5, halon, 0.05f);
        Assert.Equal(0.25f, gas, 0.01f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V7_beside_open_space_the_vapor_vents_away()
    {
        var r = Room(8487);
        Spaced(r);
        r.In(() => Waiting.NoSleep(locate(X + 1, Y, 1).ChangeTurf(typeof(turf_open_space))));
        r.Step(Second);
        var p = Puddle(r, (typeof(datum_reagent_water), 20));
        var seen = new List<float>();
        for (int s = 0; s < 40; s++)
        {
            r.Step(Second);
            seen.Add(Vapor(r));
        }
        float water = r.In(() => Amount(p, typeof(datum_reagent_water)));
        output.WriteLine($"V7: water {water:0.000} u; the tile's vapor each second: {string.Join(", ", seen.Select(m => m.ToString("0.0000")))} mol");
        Assert.Equal(0, water, 0.01f);
        Assert.True(seen[^1] < 0.05f, "the vapor vented");
        r.AssertNoRuntimes();
    }

    /// <summary>A backed 5 u splatter on (<paramref name="x"/>, <paramref name="y"/>); blood drying is off so only the fade can change it.</summary>
    private static obj_effect_decal_cleanable_blood Splatter(AudioRoom r, int x = X, int y = Y)
    {
        Tune(r, "blood.dry_units_per_second", 0);
        return r.In(() =>
        {
            var splatter = Dm.@new<obj_effect_decal_cleanable_blood>(Floor(x, y));
            Waiting.NoSleep(splatter.adjust_bloodiness(5 / BLOOD_TO_UNITS_MULTIPLIER - splatter.bloodiness));
            return splatter;
        });
    }

    private static float Backed(obj_effect_decal_cleanable_blood splatter) => (splatter.bloodiness - splatter.dm_unbacked) * BLOOD_TO_UNITS_MULTIPLIER;

    [Fact]
    public void W2_one_walk_over_20000_outdoor_splatters_and_2000_indoor_puddles_changes_nothing()
    {
        const int Splatters = 20000, Puddles = 2000;
        var r = Room(8490);
        Outdoors(r);
        // a reagent storm over another area, so the rain check has an active weather to look at
        r.In(() =>
        {
            var storm = (datum_weather)Dm.@new(typeof(datum_weather_particle_rain_storm), Dm.list(1), Dm.list(Dm.kv(WEATHER_FORCED_REAGENT, typeof(datum_reagent_water))));
            storm.impacted_areas = Dm.list(Dm.@new<area_station_maintenance_aft>());
            storm.subsystem_tasks = Dm.list();
            storm.stage = MAIN_STAGE;
            Dm.append(ref SSweather.processing, storm);
            Floor(X + 2, Y).change_area((area)Floor(X + 2, Y).loc, Dm.@new<area_station_science_lab>());
        });
        var splatter = Splatter(r);
        var puddle = r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(X + 2, Y));
            Waiting.NoSleep(Holder(p).add_reagent(typeof(datum_reagent_consumable_orangejuice), 20));
            return p;
        });
        var (blood, juice, kpa, ms) = r.In(() =>
        {
            float backed = Backed(splatter), held = Amount(puddle, typeof(datum_reagent_consumable_orangejuice));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < Splatters; i++)
                Waiting.NoSleep(UrcOutside.Fade(splatter, Tick));
            for (int i = 0; i < Puddles; i++)
                Waiting.NoSleep(UrcOutside.Fade(puddle, Tick));
            double elapsed = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(backed, Backed(splatter));
            Assert.Equal(held, Amount(puddle, typeof(datum_reagent_consumable_orangejuice)));
            return (backed, held, Pressure(), elapsed);
        });
        output.WriteLine($"W2: {Splatters} fades of an outdoor splatter ({blood:0.000} u, {kpa:0.0} kPa) and {Puddles} of an indoor puddle ({juice:0.000} u): {ms:0.0} ms, nothing changed");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void W3_a_splatter_on_a_vacuum_tile_still_fades_in_one_walk()
    {
        var r = Room(8491);
        Seal(r);
        var splatter = Splatter(r);
        float before = r.In(() => Backed(splatter));
        r.In(() => Waiting.NoSleep(UrcOutside.FadeAll(Tick)));
        float after = r.In(() => Backed(splatter));
        output.WriteLine($"W3: {before:0.0000} -> {after:0.0000} backed units after one 10 s walk (expected {5 * MathF.Pow(0.5f, Tick / 600):0.0000})");
        Assert.Equal(5 * MathF.Pow(0.5f, Tick / 600), after, 0.001f);
        r.AssertNoRuntimes();
    }

    private static float Round(float units) => MathF.Round(units, 2);

    /// <summary>A fuel pool, an ant pile and a sugar pile of <paramref name="units"/> each and a real-blood splatter of <paramref name="blood"/> backed units on the tile.</summary>
    private static (obj_effect_decal_cleanable_fuel_pool, obj_effect_decal_cleanable, obj_effect_decal_cleanable_powder_pile, obj_effect_decal_cleanable_blood) Holders(AudioRoom r, float units, float blood) => r.In(() =>
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Floor());
        Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_fuel), units));
        Waiting.NoSleep(UrcFuelPool.Receive(Floor(), Dm.each_cast<datum_reagent>(Holder(beaker).reagent_list).Single(), units));
        qdel(beaker);
        var ants = Waiting.NoSleep(UrcSolids.Receive(Floor(), typeof(obj_effect_decal_cleanable_ants), typeof(datum_reagent_ants), units));
        var pile = Dm.@new<obj_effect_decal_cleanable_powder_pile>(Floor());
        Waiting.NoSleep(Holder(pile).add_reagent(typeof(datum_reagent_consumable_sugar), units));
        var splatter = Dm.@new<obj_effect_decal_cleanable_blood>(Floor());
        Waiting.NoSleep(splatter.adjust_bloodiness(blood / BLOOD_TO_UNITS_MULTIPLIER - splatter.bloodiness));
        return (Dm.locate<obj_effect_decal_cleanable_fuel_pool>(Floor()), ants, pile, splatter);
    });

    private static (float Pool, float Ants, float Pile, float Blood) Left(AudioRoom r, atom pool, atom ants, atom pile, obj_effect_decal_cleanable_blood splatter) => r.In(() => (
        Amount(pool, typeof(datum_reagent_fuel)),
        Amount(ants, typeof(datum_reagent_ants)),
        Amount(pile, typeof(datum_reagent_consumable_sugar)),
        QDELETED(splatter) ? 0 : (splatter.bloodiness - splatter.dm_unbacked) * BLOOD_TO_UNITS_MULTIPLIER));
}
