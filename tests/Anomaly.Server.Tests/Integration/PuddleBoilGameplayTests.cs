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
/// DV810 through a real server, in MetaStation's janitor closet: a lit welder held to a water puddle or a glass of water boils
/// the water off as vapor once the liquid passes 100 C, and a beaker keeps its water however hot. With DV808 the steam comes
/// back as water, so the closet loses none. DV811: hydrogen splashed on the floor leaves as hydrogen gas.
/// </summary>
public class PuddleBoilGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleBoilGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Water(atom a) => Amount(a, typeof(datum_reagent_water));

    private static ClickTarget On(atom a) => new(TargetKind.Entity, a.dm_id, 0, 0, 0, 16, 16);

    private sealed class Closet : IDisposable
    {
        public RealHeadlessWorld World;
        public RealHeadlessWorld.Player Player;
        public mob_living_carbon_human Me;
        public List<string> Balloons = [];
        private int _runtimes;

        public Closet(ulong seed, float air)
        {
            World = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 40000 },
                MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
            Player = World.Join("Janitor");
            Player.Client.ServerTextReceived += t => { if (t.Type == "balloon") Balloons.Add(t.Html); };
            using (World.World.Enter())
            {
                Me = (mob_living_carbon_human)World.MobOf(Player);
                Waiting.NoSleep(Me.forceMove(locate(149, 107, 1)));
                Me.set_combat_mode(Dm.TRUE);
                for (int x = 145; x <= 151; x++)
                    for (int y = 103; y <= 109; y++)
                        if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                        {
                            gas.temperature = air;
                            gas.temperature_archived = air;
                        }
                _runtimes = World.World.RuntimeErrorCount;
            }
        }

        public T Hold<T>(Func<atom, T> make) where T : obj_item
        {
            using (World.World.Enter())
            {
                T item = make(Me.loc);
                Waiting.NoSleep(Me.drop_all_held_items());
                Waiting.NoSleep(Me.put_in_active_hand(item));
                return item;
            }
        }

        /// <summary>The existing splash: a right click on the floor in combat mode with a 30 u beaker of <paramref name="reagent"/>.</summary>
        public obj_effect_decal_cleanable_mixed_spill Splash(Type reagent, int x, int y)
        {
            Hold(loc =>
            {
                var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(loc);
                Waiting.NoSleep(Holder(beaker).add_reagent(reagent, 30));
                return beaker;
            });
            using (World.World.Enter())
                Me.set_combat_mode(Dm.TRUE);
            World.Run(Second);
            Assert.True(Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, x, y, 1), ClickButton.Right, ClickModifiers.None));
            World.Run(Second);
            using (World.World.Enter())
                return Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(locate(x, y, 1)));
        }

        /// <summary>A welder in the active hand, lit with the use-in-hand key, combat mode off.</summary>
        public void LitWelder()
        {
            var welder = Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
            using (World.World.Enter())
                Me.set_combat_mode(Dm.FALSE);
            World.Run(Second);
            Player.Session.Keybinding(KeybindingCode.ActivateInhand);
            World.Run(Second);
            using (World.World.Enter())
                Assert.True(Dm.truthy(welder.get_temperature()), "the welder is lit");
        }

        public void Use(atom on)
        {
            Assert.True(Player.Session.Click(On(on), ClickButton.Left, ClickModifiers.None));
            World.Run(Second);
        }

        public int NewRuntimes => World.World.RuntimeErrorCount - _runtimes;

        public void Dispose() => World.Dispose();
    }

    private static float Vapour()
    {
        float total = 0;
        for (int x = 145; x <= 151; x++)
            for (int y = 103; y <= 109; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    /// <summary>The closet's plain water: every puddle's, plus 20 times its vapor.</summary>
    private static float ClosetWater()
    {
        float total = FloorPuddle.UnitsPerMole * Vapour();
        for (int x = 145; x <= 151; x++)
            for (int y = 103; y <= 109; y++)
                total += Water(FloorPuddle.On(locate(x, y, 1)));
        return total;
    }

    private static string Tiles()
        => string.Join("; ", Enumerable.Range(145, 7).SelectMany(x => Enumerable.Range(103, 7).Select(y => (x, y)))
            .Where(p => locate(p.x, p.y, 1) is turf_open { air: datum_gas_mixture })
            .Select(p => $"({p.x},{p.y}) {Water(FloorPuddle.On(locate(p.x, p.y, 1))):0.##} u {Dm.num(((turf_open)locate(p.x, p.y, 1)).air.moles[typeof(datum_gas_water_vapor)]):0.###} mol"));

    /// <summary>Uses the held welder on <paramref name="target"/> until its water is gone, at most 3 times; returns the uses.</summary>
    private int BoilAway(Closet c, atom target)
    {
        int uses = 0;
        for (; uses < 3; uses++)
        {
            using (c.World.World.Enter())
                if (Water(target) <= 0)
                    break;
            c.Use(target);
            using (c.World.World.Enter())
                _output.WriteLine($"use {uses + 1}: {(QDELETED(target) ? "gone" : $"{Holder(target).chem_temp:0.#} K, {Water(target):0.##} u water")}");
        }
        return uses;
    }

    [MetaServerFact]
    public void G1_a_lit_welder_boils_a_water_puddle_away_and_the_closet_keeps_its_water()
    {
        using var c = new Closet(810, 310);
        var puddle = c.Splash(typeof(datum_reagent_water), 148, 107);
        float total;
        using (c.World.World.Enter())
        {
            total = ClosetWater();
            Assert.True(Water(puddle) > 20, $"{Water(puddle)} u before the first use");
        }
        c.LitWelder();
        int uses = BoilAway(c, puddle);
        c.World.Run(Second);
        using (c.World.World.Enter())
        {
            _output.WriteLine($"G1: {uses} uses; closet water {total} -> {ClosetWater()} u; balloons: {string.Join(" | ", c.Balloons)}");
            Assert.True(QDELETED(puddle), "the puddle is deleted");
            Assert.Equal(total, ClosetWater(), 0.5f);
        }
        Assert.Contains(c.Balloons, t => t.Contains("heated"));
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G2_a_lit_welder_boils_the_water_off_a_glass_and_a_beaker_keeps_its_water()
    {
        using var c = new Closet(811, 310);
        obj_item_reagent_containers_cup_glass_drinkingglass glass;
        obj_item_reagent_containers_cup_beaker beaker;
        float vapour;
        using (c.World.World.Enter())
        {
            // DV819 would light the neat vodka the boil leaves; this test is about the boil, so the vodka is kept from lighting
            Assert.True(UrcTunables.Set(c.World.World, UrcTunables.BurnAlcoholThreshold, 100));
            glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(Assert.IsAssignableFrom<turf_open_floor>(locate(148, 107, 1)));
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_water), 15));
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_consumable_ethanol_vodka), 15));
            beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Assert.IsAssignableFrom<turf_open_floor>(locate(148, 106, 1)));
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_water), 30));
        }
        c.LitWelder();
        using (c.World.World.Enter())
            vapour = Vapour();
        int uses = BoilAway(c, glass);
        float afterGlass;
        using (c.World.World.Enter())
        {
            afterGlass = Vapour();
            _output.WriteLine($"G2: glass {uses} uses; {Water(glass)} u water, {Amount(glass, typeof(datum_reagent_consumable_ethanol_vodka))} u vodka; vapour {vapour} -> {afterGlass} mol");
            Assert.Equal(0, Water(glass), 0.1f);
            Assert.Equal(15, Amount(glass, typeof(datum_reagent_consumable_ethanol_vodka)), 0.1f);
            Assert.Equal(vapour + 0.75f, afterGlass, 0.05f);
        }
        Assert.Contains(c.Balloons, t => t.Contains("heated") && t.Contains("glass"));
        for (int use = 1; use <= 3; use++)
        {
            c.Use(beaker);
            using (c.World.World.Enter())
                _output.WriteLine($"beaker use {use}: {Holder(beaker).chem_temp:0.#} K, {Water(beaker):0.##} u water; vapour {Vapour():0.####} mol");
        }
        using (c.World.World.Enter())
        {
            Assert.Equal(30, Water(beaker), 0.1f);
            Assert.True(Holder(beaker).chem_temp > WATER_BOILING_POINT, $"the beaker is at {Holder(beaker).chem_temp} K");
            Assert.Equal(afterGlass, Vapour(), 0.001f);
        }
        _output.WriteLine("balloons: " + string.Join(" | ", c.Balloons));
        Assert.Contains(c.Balloons, t => t.Contains("heated") && t.Contains("beaker"));
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G3_steam_from_a_boiled_puddle_condenses_without_washing_away_the_juice_beside_it()
    {
        using var c = new Closet(812, T20C);
        var juice = c.Splash(typeof(datum_reagent_consumable_orangejuice), 148, 107);
        var water = c.Splash(typeof(datum_reagent_water), 148, 106);
        float total;
        using (c.World.World.Enter())
            total = ClosetWater();
        c.LitWelder();
        int uses = BoilAway(c, water);
        _output.WriteLine($"G3: {uses} uses");
        for (int s = 10; s <= 60; s += 10)
        {
            c.World.Run(10 * Second);
            using (c.World.World.Enter())
            {
                _output.WriteLine($"t={s} s: total {ClosetWater():0.###} u; {Tiles()}");
                Assert.Same(juice, FloorPuddle.On(locate(148, 107, 1)));
                Assert.Equal(30, Amount(juice, typeof(datum_reagent_consumable_orangejuice)), 0.1f);
                Assert.Equal(total, ClosetWater(), 0.5f);
            }
        }
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G4_hydrogen_splashed_on_the_floor_leaves_as_gas()
    {
        using var c = new Closet(813, T20C);
        float before;
        using (c.World.World.Enter())
            before = Hydrogen();
        c.Hold(loc =>
        {
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(loc);
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_hydrogen), 30));
            return beaker;
        });
        c.World.Run(Second);
        Assert.True(c.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        c.World.Run(Second);
        using (c.World.World.Enter())
        {
            var puddle = FloorPuddle.On(locate(148, 107, 1));
            _output.WriteLine($"G4: puddle {(puddle == null ? "none" : Amount(puddle, typeof(datum_reagent_hydrogen)) + " u hydrogen")}; hydrogen {before} -> {Hydrogen()} mol");
            Assert.Equal(0, Amount(puddle, typeof(datum_reagent_hydrogen)));
            Assert.Equal(before + 1.5f, Hydrogen(), 0.05f);
        }
        Assert.Equal(0, c.NewRuntimes);

        static float Hydrogen()
        {
            float total = 0;
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                        total += Dm.num(air.moles[typeof(datum_gas_hydrogen)]);
            return total;
        }
    }
}
