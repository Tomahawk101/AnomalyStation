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
/// DV819 through a real server, in MetaStation's janitor closet: a player splashes vodka on the floor and lights it with a welder,
/// sprays it out with an extinguisher, and lights a glass of vodka only once its water is boiled off.
/// </summary>
public class UrcBurnGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public UrcBurnGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Vodka(atom a) => Amount(a, typeof(datum_reagent_consumable_ethanol_vodka));

    private static bool Burning(atom a) => !QDELETED(a) && a.GetComponent(typeof(datum_component_urc_burning)) != null;

    private static ClickTarget On(atom a) => new(TargetKind.Entity, a.dm_id, 0, 0, 0, 16, 16);

    private const int X = 148, Y = 107;

    internal sealed class Closet : IDisposable
    {
        public RealHeadlessWorld World;
        public RealHeadlessWorld.Player Player;
        public mob_living_carbon_human Me;
        public List<string> Texts = [];
        private int _runtimes;

        public Closet(ulong seed, string role = "Janitor")
        {
            World = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 40000 },
                MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
            Player = World.Join(role);
            Player.Client.ServerTextReceived += t => Texts.Add(t.Html);
            using (World.World.Enter())
            {
                Me = (mob_living_carbon_human)World.MobOf(Player);
                Waiting.NoSleep(Me.forceMove(locate(149, 107, 1)));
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

        public void Combat(bool on)
        {
            using (World.World.Enter())
                Me.set_combat_mode(on ? Dm.TRUE : Dm.FALSE);
            World.Run(Second);
        }

        public void UseInHand()
        {
            Player.Session.Keybinding(KeybindingCode.ActivateInhand);
            World.Run(Second);
        }

        public void Use(atom on)
        {
            Assert.True(Player.Session.Click(On(on), ClickButton.Left, ClickModifiers.None));
            World.Run(Second);
        }

        /// <summary>A welder in the active hand, lit with the use-in-hand key, combat mode off.</summary>
        public void LitWelder()
        {
            var welder = Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
            Combat(false);
            UseInHand();
            using (World.World.Enter())
                Assert.True(Dm.truthy(welder.get_temperature()), "the welder is lit");
        }

        /// <summary>The closet air's mean temperature, weighted by heat capacity.</summary>
        public float Air()
        {
            float energy = 0, capacity = 0;
            for (int x = 147; x <= 150; x++) // the closet's floor
                for (int y = 106; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    {
                        energy += air.temperature * Dm.num(air.heat_capacity());
                        capacity += Dm.num(air.heat_capacity());
                    }
            return energy / capacity;
        }

        public int NewRuntimes => World.World.RuntimeErrorCount - _runtimes;

        public void Dispose() => World.Dispose();
    }

    /// <summary>The player splashes a 30 u glass of vodka on the floor (a right click in combat mode).</summary>
    private static obj_effect_decal_cleanable_mixed_spill SplashVodka(Closet c)
    {
        c.Hold(loc =>
        {
            var glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(loc);
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_consumable_ethanol_vodka), 30));
            return glass;
        });
        c.Combat(true);
        Assert.True(c.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, X, Y, 1), ClickButton.Right, ClickModifiers.None));
        c.World.Run(Second);
        using (c.World.World.Enter())
            return Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(locate(X, Y, 1)));
    }

    [MetaServerFact]
    public void G1_a_player_lights_spilled_vodka_with_a_welder_and_it_burns()
    {
        using var c = new Closet(870);
        var puddle = SplashVodka(c);
        float start;
        using (c.World.World.Enter())
            start = c.Air();
        c.LitWelder();
        int texts = c.Texts.Count;
        c.Use(puddle);
        float vodka;
        using (c.World.World.Enter())
        {
            Assert.True(Burning(puddle), "lit");
            vodka = Vodka(puddle);
        }
        bool hotspot = false;
        for (int step = 0; step < 20 * Second; step++)
        {
            c.World.Run(1);
            using (c.World.World.Enter())
                hotspot |= ((turf_open)locate(X, Y, 1)).active_hotspot != null;
        }
        using (c.World.World.Enter())
        {
            var said = c.Texts.Skip(texts).ToList();
            _output.WriteLine($"G1: vodka {vodka:0.###} -> {Vodka(puddle):0.###} u; closet air {start:0.##} -> {c.Air():0.##} K; texts: {string.Join(" | ", said)}");
            Assert.True(Burning(puddle), "still burning");
            Assert.True(hotspot, "the tile showed a hotspot");
            Assert.Equal(5.0f, vodka - Vodka(puddle), 0.1f);
            Assert.Contains(said, t => t.Contains("lights") && t.Contains("badass"));
            Assert.True(c.Air() > start, "the closet warmed");
        }
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G2_a_player_sprays_a_burning_puddle_out_with_an_extinguisher()
    {
        using var c = new Closet(871);
        var puddle = SplashVodka(c);
        c.LitWelder();
        c.Use(puddle);
        using (c.World.World.Enter())
            Assert.True(Burning(puddle), "lit");
        var extinguisher = c.Hold(loc => Dm.@new<obj_item_extinguisher>(loc));
        c.Combat(false);
        c.UseInHand();
        using (c.World.World.Enter())
            Assert.False(Dm.truthy(extinguisher.safety), "the safety is off");
        c.Use(puddle);
        c.World.Run(4 * Second);
        using (c.World.World.Enter())
        {
            _output.WriteLine($"G2: burning {Burning(puddle)}; vodka {Vodka(puddle):0.###} u; hotspot {((turf_open)locate(X, Y, 1)).active_hotspot != null}");
            Assert.False(Burning(puddle), "out");
            Assert.Null(((turf_open)locate(X, Y, 1)).active_hotspot);
        }
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G3_a_glass_of_vodka_and_water_lights_only_once_its_water_is_boiled_off()
    {
        using var c = new Closet(872);
        obj_item_reagent_containers_cup_glass_drinkingglass glass;
        using (c.World.World.Enter())
        {
            glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(locate(X, Y - 1, 1));
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_consumable_ethanol_vodka), 15));
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_water), 15));
        }
        c.LitWelder();
        c.Use(glass);
        using (c.World.World.Enter())
            Assert.False(Burning(glass), "not lit at strength 32.5");
        int uses = 0;
        for (; uses < 5; uses++)
        {
            using (c.World.World.Enter())
                if (Amount(glass, typeof(datum_reagent_water)) <= 0)
                    break;
            c.Use(glass);
        }
        c.Use(glass);
        using (c.World.World.Enter())
        {
            _output.WriteLine($"G3: {uses} boiling uses; water {Amount(glass, typeof(datum_reagent_water)):0.###} u, vodka {Vodka(glass):0.###} u; burning {Burning(glass)}");
            Assert.Equal(0, Amount(glass, typeof(datum_reagent_water)), 0.01f);
            Assert.True(Burning(glass), "lit once the water is gone");
        }
        Assert.Equal(0, c.NewRuntimes);
    }
}
