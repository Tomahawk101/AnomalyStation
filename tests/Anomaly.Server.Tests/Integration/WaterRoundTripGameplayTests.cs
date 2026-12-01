using Anomaly.Client.Shared;
using Anomaly.Client.Shared.Tgui;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Motion;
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
/// Water's round trip through tg's own machines on MetaStation (DV808, DV810): in the janitor closet, warmed to 310 K, a player
/// splashes water and boils it to vapor with a lit welder, switches on a portable scrubber that takes the vapor, pulls it onto
/// a connector port and wrenches it down, which joins its tank through a pipe to a portable air pump already on the other
/// port; then frees the pump, pulls it out of the closet into the corridor and pumps it into the area at its maximum pressure,
/// where the vapor condenses into puddles. The water (puddles, 20 u a mole of vapor in the air, the scrubber, the pipe and the
/// pump) stays what it was right after the boil until the steam has condensed in the corridor.
/// </summary>
public class WaterRoundTripGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;
    private const int ClosetX0 = 147, ClosetX1 = 150, ClosetY0 = 106, ClosetY1 = 109; // the Custodial Closet's floor
    private const int DoorY = 108; // the closet's airlock is at (146, 108); the corridor runs north-south at x 144-145
    // two 100 u splashes: 200 u boiled is 10 mol, of which the pump ends up with about a third; tg condenses vapor only where a
    // tile holds at least MOLES_GAS_VISIBLE (0.25 mol), so 60 u would leave the pump too little to condense anywhere
    private const float Splashed = 100;
    private const int CountX0 = 138, CountX1 = 151, CountY0 = 101, CountY1 = 115; // the closet and the corridor within 7 of the pump

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Water(atom a) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(typeof(datum_reagent_water)));

    private static float Vapor(datum_gas_mixture air) => Dm.num(air.moles[typeof(datum_gas_water_vapor)]);

    private static UiNode ByKey(UiNode tree, string key) => tree.Walk().First(n => n.Key == key);

    private sealed class Rig : IDisposable
    {
        public RealHeadlessWorld W;
        public RealHeadlessWorld.Player P;
        public mob_living_carbon_human Me;
        public TguiWindows Windows;
        public obj_machinery_portable_atmospherics_scrubber Scrubber;
        public obj_machinery_portable_atmospherics_pump Pump;
        public obj_machinery_atmospherics_components_unary_portables_connector Port1, Port2;
        private readonly int _runtimes;

        public Rig(ulong seed)
        {
            W = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 60000 },
                MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
            P = W.Join("Janitor");
            Windows = new TguiWindows
            {
                SendAct = (window, action, parameters) => P.Session.UiAct(window, action, parameters),
                SendClose = window => P.Session.UiClose(window),
            };
            using (W.World.Enter())
            {
                Me = (mob_living_carbon_human)W.MobOf(P);
                // free floor for the fixture: the stool, the closet's lizard and the beartraps go
                foreach (var (x, y) in new[] { (149, 108), (149, 107), (147, 107) })
                    foreach (atom thing in Dm.each_cast<atom>(locate(x, y, 1).contents).ToList())
                        if (thing is obj_structure_chair or mob_living_basic or obj_item_restraints_legcuffs_beartrap)
                            qdel(thing);
                Port1 = Dm.@new<obj_machinery_atmospherics_components_unary_portables_connector_visible>(locate(149, 107, 1), Dm.TRUE, Dm.WEST);
                var pipe = Dm.@new<obj_machinery_atmospherics_pipe_smart>(locate(148, 107, 1));
                Port2 = Dm.@new<obj_machinery_atmospherics_components_unary_portables_connector_visible>(locate(147, 107, 1), Dm.TRUE, Dm.EAST);
                SSair.setup_template_machinery(Dm.list(Port1, pipe, Port2));
                Scrubber = Dm.@new<obj_machinery_portable_atmospherics_scrubber>(locate(149, 108, 1));
                Pump = Dm.@new<obj_machinery_portable_atmospherics_pump>(locate(147, 107, 1));
                Assert.True(Dm.truthy(Waiting.NoSleep(Pump.connect(Port2))), "the pump is wrenched onto the second port");
                Waiting.NoSleep(Me.forceMove(locate(149, 107, 1)));
                for (int x = ClosetX0; x <= ClosetX1; x++)
                    for (int y = ClosetY0; y <= ClosetY1; y++)
                        if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                            gas.temperature = gas.temperature_archived = 310;
                _runtimes = W.World.RuntimeErrorCount;
            }
            W.Run(Second);
        }

        public T In<T>(Func<T> f)
        {
            using (W.World.Enter())
                return f();
        }

        public void Do(Action a)
        {
            using (W.World.Enter())
                a();
        }

        public T Hold<T>(Func<atom, T> make) where T : obj_item => In(() =>
        {
            T item = make(Me.loc);
            Waiting.NoSleep(Me.drop_all_held_items());
            Waiting.NoSleep(Me.put_in_active_hand(item));
            return item;
        });

        public void Click(atom a, ClickButton button = ClickButton.Left, ClickModifiers modifiers = ClickModifiers.None)
        {
            Assert.True(P.Session.Click(new ClickTarget(TargetKind.Entity, a.dm_id, 0, 0, 0, 16, 16), button, modifiers));
            W.Run(Second);
        }

        /// <summary>An empty-hand click on a machine; returns the content of the window it opened.</summary>
        public (UiWindowState Window, UiNode Content) Open(atom machine, string @interface)
        {
            Do(() => Waiting.NoSleep(Me.drop_all_held_items()));
            Click(machine);
            UiWindowState window = Assert.Single(P.Session.Replica.UiWindows.Tgui(), v => v.Interface == @interface);
            return (window, Content(window));
        }

        public UiNode Content(UiWindowState window)
        {
            Windows.Sync(P.Session.Replica.UiWindows, 1280, 720, 1);
            return Windows.Get(window.Window).Content;
        }

        public void Press(UiWindowState window, string key)
        {
            ByKey(Content(window), key).OnClick();
            W.Run(Second);
        }

        public void WalkTo(double x, double y)
        {
            for (int ticks = 0; ticks < 20 * Second; ticks++)
            {
                MotionState predicted = P.Session.Prediction.Predicted;
                double dx = x - predicted.X / 256.0, dy = y - predicted.Y / 256.0;
                if (Math.Sqrt(dx * dx + dy * dy) < 0.15)
                    break;
                P.Keys = MoveKeys.Forward;
                P.Yaw = Math.Atan2(-dx, dy);
                W.Run(1);
            }
            P.Keys = MoveKeys.None;
            W.Run(10);
        }

        public (int X, int Y) Tile(atom a) => In(() => ((int)Dm.num(a.x), (int)Dm.num(a.y)));

        public int NewRuntimes => W.World.RuntimeErrorCount - _runtimes;

        public void Dispose() => W.Dispose();
    }

    private static float AirVapor(int x0, int x1, int y0, int y1)
    {
        float total = 0;
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Vapor(air);
        return total;
    }

    private static float ClosetVapor() => AirVapor(ClosetX0, ClosetX1, ClosetY0, ClosetY1);

    private static float PipeVapor(Rig g) => g.Port1.parents[1] is datum_pipeline net ? Vapor(net.air) : 0;

    /// <summary>Puddle water and 20 u a mole of air vapor over the closet and the corridor around it, plus the machines' vapor.</summary>
    private static float TotalWater(Rig g)
    {
        float total = FloorPuddle.UnitsPerMole * (AirVapor(CountX0, CountX1, CountY0, CountY1) + Vapor(g.Scrubber.air_contents) + Vapor(g.Pump.air_contents) + PipeVapor(g));
        for (int x = CountX0; x <= CountX1; x++)
            for (int y = CountY0; y <= CountY1; y++)
                total += Water(FloorPuddle.On(locate(x, y, 1)));
        return total;
    }

    private static string Machines(Rig g)
        => $"scrubber {Vapor(g.Scrubber.air_contents):0.####}, pipe {PipeVapor(g):0.####}, pump {Vapor(g.Pump.air_contents):0.####} mol";

    [MetaServerFact]
    public void G1_to_G4_boiled_water_goes_through_the_scrubber_pipe_and_pump_and_lands_as_puddles_in_the_corridor()
    {
        using var g = new Rig(840);

        // G1: two 100 u splashes on the floor, boiled away with a lit welder
        float vaporBefore = g.In(ClosetVapor);
        var puddles = new List<obj_effect_decal_cleanable_mixed_spill>();
        foreach (var (x, y) in new[] { (148, 108), (149, 108) })
        {
            g.Hold(loc =>
            {
                var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(loc);
                Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_water), Splashed));
                return beaker;
            });
            g.Do(() => g.Me.set_combat_mode(Dm.TRUE));
            g.W.Run(Second);
            Assert.True(g.P.Session.Click(new ClickTarget(TargetKind.Turf, 0, x, y, 1), ClickButton.Right, ClickModifiers.None));
            g.W.Run(Second);
            puddles.Add(g.In(() => Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(locate(x, y, 1)))));
        }
        output.WriteLine($"G1: the splashes left {string.Join(", ", puddles.Select(p => g.In(() => Water(p))))} u");
        var welder = g.Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
        g.Do(() => g.Me.set_combat_mode(Dm.FALSE));
        g.W.Run(Second);
        g.P.Session.Keybinding(KeybindingCode.ActivateInhand);
        g.W.Run(Second);
        Assert.True(g.In(() => Dm.truthy(welder.get_temperature())), "the welder is lit");
        foreach (var puddle in puddles)
            for (int use = 1; use <= 5 && g.In(() => Water(puddle)) > 0; use++)
                g.Click(puddle);
        g.W.Run(Second);
        float t0 = g.In(() =>
        {
            output.WriteLine($"G1: closet vapor {vaporBefore:0.####} -> {ClosetVapor():0.####} mol");
            Assert.All(puddles, p => Assert.True(QDELETED(p), "the puddle boiled away"));
            Assert.True(ClosetVapor() - vaporBefore >= 9.5f, "the closet's air holds the boiled water");
            return TotalWater(g);
        });
        output.WriteLine($"T0 = {t0:0.###} u");

        // G2: the scrubber's window, switched on
        var (scrubberWindow, _) = g.Open(g.Scrubber, "PortableScrubber");
        g.Press(scrubberWindow, "power");
        Assert.Equal(1f, g.In(() => g.Scrubber.on));
        g.W.Run(120 * Second);
        g.Do(() =>
        {
            output.WriteLine($"G2: 120 s; closet {ClosetVapor():0.####} mol; {Machines(g)}; total {TotalWater(g):0.###} u");
            Assert.True(Vapor(g.Scrubber.air_contents) >= 0.9f * t0 / FloorPuddle.UnitsPerMole, "the scrubber took the closet's vapor");
            Assert.Equal(t0, TotalWater(g), 0.5f);
        });

        // G3: the scrubber pulled onto the first port and wrenched down
        g.Click(g.Scrubber, modifiers: ClickModifiers.Ctrl);
        Assert.Same(g.Scrubber, g.In(() => g.Me.pulling));
        g.WalkTo(148, 107);
        output.WriteLine($"G3: me at {g.Tile(g.Me)}, scrubber at {g.Tile(g.Scrubber)}");
        Assert.Equal((149, 107), g.Tile(g.Scrubber));
        g.Hold(loc => Dm.@new<obj_item_wrench>(loc));
        g.Click(g.Scrubber);
        g.W.Run(10 * Second);
        g.Do(() =>
        {
            output.WriteLine($"G3: {Machines(g)}; total {TotalWater(g):0.###} u");
            Assert.Same(g.Port1, g.Scrubber.connected_port);
            Assert.True(Vapor(g.Pump.air_contents) > 0.01f, "the pump's tank holds vapor");
            Assert.Equal(t0, TotalWater(g), 0.5f);
        });

        // G4: the pump freed, pulled out into the corridor, pumping into the area at its maximum pressure
        g.Click(g.Pump);
        Assert.Null(g.In(() => g.Pump.connected_port));
        g.WalkTo(148, DoorY);
        g.WalkTo(147, DoorY);
        g.Click(g.Pump, modifiers: ClickModifiers.Ctrl);
        Assert.Same(g.Pump, g.In(() => g.Me.pulling));
        var door = g.In(() => Dm.each<obj_machinery_door_airlock>(locate(146, DoorY, 1).contents).Single());
        g.Hold(loc => Dm.@new<obj_item_card_id_advanced_gold_captains_spare>(loc)); // the closet's airlock needs janitorial access
        g.Click(door);
        Assert.False(g.In(() => Dm.truthy(door.density)), "the closet's airlock opened");
        g.WalkTo(144, DoorY);
        var (px, py) = g.Tile(g.Pump);
        output.WriteLine($"G4: me at {g.Tile(g.Me)}, pump at ({px},{py})");
        Assert.True(px <= 145, "the pump is out in the corridor");
        float corridor = g.In(() => Dm.num(((turf_open)locate(px, py, 1)).air.temperature));
        output.WriteLine($"G4: corridor air at the pump {corridor:0.##} K");
        Assert.True(corridor <= 303.15f, "the corridor is below the condensation point");
        var (pumpWindow, pumpContent) = g.Open(g.Pump, "PortablePump");
        if (ByKey(pumpContent, "direction").Text != "Pump → Area")
            g.Press(pumpWindow, "direction");
        Assert.Equal(PUMP_OUT, g.In(() => Dm.num(g.Pump.direction)));
        g.Press(pumpWindow, "max");
        Assert.Equal(PUMP_MAX_PRESSURE, g.In(() => g.Pump.target_pressure));
        g.Press(pumpWindow, "power");
        Assert.Equal(1f, g.In(() => g.Pump.on));
        // The steam condenses in the corridor within the first 10 s, and the count holds then. Later the corridor's small puddles
        // dry back to vapor in the open corridor and the count over these tiles no longer holds; where that vapor goes is not
        // followed here, so the later samples are only printed.
        for (int s = 10; s <= 120; s += 10)
        {
            g.W.Run(10 * Second);
            g.Do(() =>
            {
                string tiles = string.Join(" ", Enumerable.Range(CountX0, CountX1 - CountX0 + 1)
                    .SelectMany(x => Enumerable.Range(CountY0, CountY1 - CountY0 + 1).Select(y => (x, y)))
                    .Where(t => Water(FloorPuddle.On(locate(t.x, t.y, 1))) > 0)
                    .Select(t => $"({t.x},{t.y}) {Water(FloorPuddle.On(locate(t.x, t.y, 1))):0.##}"));
                output.WriteLine($"t={s} s: total {TotalWater(g):0.###} u; air vapor {AirVapor(CountX0, CountX1, CountY0, CountY1):0.####} mol; {Machines(g)}; puddles {tiles}");
                if (s > 10)
                    return;
                float corridorWater = 0;
                for (int x = CountX0; x < 146; x++)
                    for (int y = CountY0; y <= CountY1; y++)
                        corridorWater += Water(FloorPuddle.On(locate(x, y, 1)));
                Assert.True(corridorWater > 0, "a corridor puddle holds water");
                Assert.Equal(t0, TotalWater(g), 0.5f);
            });
        }
        Assert.Equal(0, g.NewRuntimes);
    }
}
