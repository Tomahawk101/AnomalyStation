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
/// Water's round trip through tg's own machines (DV808, DV810): a puddle boiled to vapor in a warm sealed room A (310 K, above
/// the condensation point), a portable scrubber that takes the vapor, its tank joined to an empty portable air pump through two
/// connector ports and a pipe, and the pump carried to a cool sealed room B (293.15 K), where it pushes the vapor out and the
/// vapor condenses into puddles. Total water (every puddle's and container's water in both rooms, plus 20 u for each mole of
/// vapor in both rooms' air, the scrubber, the pipe network and the pump) stays what it was right after the boil.
/// </summary>
public class WaterRoundTripTests
{
    // floors x 2..8, y 2..4; a wall column at x 5 parts room A (x 2..4) from room B (x 6..8)
    private const int Width = 9, Height = 5, WallX = 5;
    private const float RoomA = 310, RoomB = T20C;
    // 200 u, not less: the pump ends up with about a third of the vapor, and tg condenses vapor only where a tile holds at
    // least MOLES_GAS_VISIBLE (0.25 mol), so 60 u (1 mol in the pump) spreads too thin in B to condense at all
    private const float Boiled = 200;

    private readonly ITestOutputHelper _output;

    public WaterRoundTripTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Water(atom a) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(typeof(datum_reagent_water)));

    private static float Vapor(datum_gas_mixture air) => Dm.num(air.moles[typeof(datum_gas_water_vapor)]);

    private sealed class Rig
    {
        public AudioRoom R;
        public obj_machinery_portable_atmospherics_scrubber Scrubber;
        public obj_machinery_portable_atmospherics_pump Pump;
        public obj_machinery_atmospherics_components_unary_portables_connector Port1, Port2;
    }

    private static AudioRoom Rooms()
    {
        var r = new AudioRoom(Width, Height, seed: 8400);
        r.In(() =>
        {
            for (int y = 1; y <= Height; y++)
                Waiting.NoSleep(locate(WallX, y, 1).ChangeTurf(typeof(turf_closed_wall)));
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                        gas.temperature = gas.temperature_archived = x < WallX ? RoomA : RoomB;
                }
        });
        r.Step(Second);
        return r;
    }

    /// <summary>Moles of vapor in the air of the tiles with x in [from, to].</summary>
    private static float RoomVapor(int from, int to)
    {
        float total = 0;
        for (int x = from; x <= to; x++)
            for (int y = 2; y < Height; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Vapor(air);
        return total;
    }

    private static float PipeVapor(Rig g) => g.Port1.parents[1] is datum_pipeline net ? Vapor(net.air) : 0;

    private static float TotalWater(Rig g)
    {
        float total = FloorPuddle.UnitsPerMole * (RoomVapor(2, Width - 1) + Vapor(g.Scrubber.air_contents) + Vapor(g.Pump.air_contents) + PipeVapor(g));
        for (int x = 2; x < Width; x++)
            for (int y = 2; y < Height; y++)
                foreach (obj thing in Dm.each<obj>(locate(x, y, 1).contents))
                    if (thing.reagents is datum_reagents)
                        total += Water(thing);
        return total;
    }

    private static float PuddleWater(int from, int to)
    {
        float total = 0;
        for (int x = from; x <= to; x++)
            for (int y = 2; y < Height; y++)
                total += Water(FloorPuddle.On(locate(x, y, 1)));
        return total;
    }

    private static string BTiles()
        => string.Join(" ", Enumerable.Range(WallX + 1, Width - WallX - 1).SelectMany(x => Enumerable.Range(2, Height - 2).Select(y => (x, y)))
            .Select(p => $"({p.x},{p.y}) {Water(FloorPuddle.On(locate(p.x, p.y, 1))):0.##}"));

    /// <summary>R1 to R3: the boil in A, the scrubber taking the vapor, the scrubber and the pump joined. Returns T0.</summary>
    private float BoilScrubAndJoin(Rig g)
    {
        var r = g.R;
        // R1: a 200 u water puddle in A heated to 380 K
        float t0 = r.In(() =>
        {
            g.Port1 = Dm.@new<obj_machinery_atmospherics_components_unary_portables_connector_visible>(locate(2, 3, 1), TRUE, EAST);
            var pipe = Dm.@new<obj_machinery_atmospherics_pipe_smart>(locate(3, 3, 1));
            g.Port2 = Dm.@new<obj_machinery_atmospherics_components_unary_portables_connector_visible>(locate(4, 3, 1), TRUE, WEST);
            SSair.setup_template_machinery(Dm.list(g.Port1, pipe, g.Port2));
            g.Scrubber = Dm.@new<obj_machinery_portable_atmospherics_scrubber>(locate(3, 2, 1));
            g.Pump = Dm.@new<obj_machinery_portable_atmospherics_pump>(locate(4, 3, 1));
            var puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(locate(3, 4, 1));
            Holder(puddle).maximum_volume = Boiled; // one puddle holding it all, past FloorPuddle.Capacity
            Waiting.NoSleep(Holder(puddle).add_reagent(typeof(datum_reagent_water), Boiled));
            float before = RoomVapor(2, WallX - 1);
            Holder(puddle).set_temperature(380);
            Assert.Equal(0, PuddleWater(2, WallX - 1), 4);
            Assert.Equal(before + Boiled / FloorPuddle.UnitsPerMole, RoomVapor(2, WallX - 1), 0.001f);
            float total = TotalWater(g);
            Assert.Equal(Boiled + FloorPuddle.UnitsPerMole * before, total, 0.01f);
            return total;
        });

        // R2: the scrubber, on, takes the vapor for 120 s
        r.In(() =>
        {
            g.Scrubber.on = TRUE; // the tgui window's "power" (scrubber.dm:174)
            SSair.start_processing_machine(g.Scrubber);
        });
        r.Step(120 * Second);
        r.In(() =>
        {
            _output.WriteLine($"R2: A {RoomVapor(2, WallX - 1):0.####} mol, scrubber {Vapor(g.Scrubber.air_contents):0.####} mol");
            Assert.True(RoomVapor(2, WallX - 1) < 0.1f, "the scrubber took A's vapor");
            Assert.Equal(t0, TotalWater(g), 0.05f);
        });

        // R3: the scrubber on the first port, the pump on the second
        r.In(() =>
        {
            Waiting.NoSleep(g.Scrubber.forceMove(locate(2, 3, 1)));
            Assert.True(Dm.truthy(Waiting.NoSleep(g.Scrubber.connect(g.Port1))));
            Assert.True(Dm.truthy(Waiting.NoSleep(g.Pump.connect(g.Port2))));
        });
        r.Step(10 * Second);
        r.In(() =>
        {
            _output.WriteLine($"R3: scrubber {Vapor(g.Scrubber.air_contents):0.####}, pipe {PipeVapor(g):0.####}, pump {Vapor(g.Pump.air_contents):0.####} mol");
            Assert.True(Vapor(g.Pump.air_contents) > 0.01f, "the pump's tank holds vapor");
            Assert.Equal(t0, TotalWater(g), 0.05f);
        });
        return t0;
    }

    /// <summary>R4 (pump on) or R5 (pump off): the pump freed and carried to B, run 120 s.</summary>
    private void PumpInB(Rig g, float t0, bool on)
    {
        var r = g.R;
        r.In(() =>
        {
            Waiting.NoSleep(g.Pump.disconnect());
            Waiting.NoSleep(g.Pump.forceMove(locate(7, 3, 1)));
            g.Pump.direction = PUMP_OUT; // "Pump → Area"
            g.Pump.target_pressure = PUMP_MAX_PRESSURE; // the "max" preset
            if (on)
            {
                g.Pump.on = TRUE;
                SSair.start_processing_machine(g.Pump);
            }
        });
        for (int s = 10; s <= 120; s += 10)
        {
            r.Step(10 * Second);
            r.In(() =>
            {
                _output.WriteLine($"t={s} s: total {TotalWater(g):0.###} u; B vapor {RoomVapor(WallX + 1, Width - 1):0.####} mol; pump {Vapor(g.Pump.air_contents):0.####} mol; B puddles {BTiles()}");
                Assert.Equal(t0, TotalWater(g), on ? 0.1f : 0.05f);
            });
        }
    }

    [Fact]
    public void R1_to_R4_boiled_water_goes_through_the_scrubber_pipe_and_pump_and_lands_as_puddles_in_a_cool_room()
    {
        var g = new Rig { R = Rooms() };
        float t0 = BoilScrubAndJoin(g);
        PumpInB(g, t0, on: true);
        g.R.In(() => Assert.True(PuddleWater(WallX + 1, Width - 1) > 0, "a puddle in B holds water"));
        g.R.AssertNoRuntimes();
    }

    [Fact]
    public void R5_with_the_pump_left_off_in_the_cool_room_no_puddle_forms()
    {
        var g = new Rig { R = Rooms() };
        float t0 = BoilScrubAndJoin(g);
        PumpInB(g, t0, on: false);
        g.R.In(() =>
        {
            for (int x = WallX + 1; x < Width; x++)
                for (int y = 2; y < Height; y++)
                    Assert.Null(FloorPuddle.On(locate(x, y, 1)));
        });
        g.R.AssertNoRuntimes();
    }
}
