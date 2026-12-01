using System.IO;
using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Protocol;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV810, DV811 through a real server: the config file's BOIL_RULE lines replace the built-in boil table, so a lit welder's
/// first use boils a water puddle the built-in 100 C would keep, and hydrogen, no longer listed, stays on the floor; a BOIL_VESSEL
/// line makes a beaker boil and a drinking glass keep its water; a recorded
/// round carries its table, and its replay boils by it and ends with the same hash.
/// </summary>
public class BoilConfigTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public BoilConfigTests(ITestOutputHelper output) => _output = output;

    private const string LowWaterRule = "BOIL_RULE /datum/reagent/water water_vapor 0.05 330\n";

    private static ServerConfig Parsed(string file)
    {
        ServerConfig parsed = ServerConfig.Parse(["--ticks", "1"], path => path == ServerConfig.DefaultConfigFile ? file : null, out string error);
        Assert.Null(error);
        Assert.Empty(parsed.Warnings);
        return parsed;
    }

    private static IReadOnlyList<BoilRule> Rules(string file) => Parsed(file).BoilRules;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Gas(Type gas)
    {
        float total = 0;
        for (int x = 8; x <= 14; x++)
            for (int y = 7; y <= 13; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[gas]);
        return total;
    }

    [Fact]
    public void A_config_line_changes_what_boils_and_what_stays()
    {
        var config = new ServerConfig { Seed = 7, RoomWidth = 24, RoomHeight = 24, Console = false, StatusEveryTicks = 100000, MoveSpeedScale = 1f, BoilRules = Rules(LowWaterRule) };
        var b = FloorPuddleGameplayTests.Bench.Start(814, config: config);
        using var w = b.World;
        using (w.World.Enter())
            Assert.Equal(config.BoilRules, BoilTable.Of(w.World).Rules);

        // Hydrogen is no longer listed: a splash of it stays on the floor as liquid.
        b.Beaker((typeof(datum_reagent_hydrogen), 10));
        b.Splash();
        var puddle = b.Puddle();
        using (w.World.Enter())
            Assert.Equal(10, Amount(puddle, typeof(datum_reagent_hydrogen)), 0.01f);

        // Water at 330 K: the welder's first use, which takes it to about 370 K, boils it.
        b.Beaker((typeof(datum_reagent_water), 20));
        b.Splash();
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.FALSE);
        var welder = b.Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ActivateInhand);
        w.Run(Second);
        float water, vapour;
        using (w.World.Enter())
        {
            Assert.True(Dm.truthy(welder.get_temperature()), "the welder is lit");
            water = Amount(puddle, typeof(datum_reagent_water));
            vapour = Gas(typeof(datum_gas_water_vapor));
            Assert.True(water > 15, $"{water} u of water before the use");
        }
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(2);
        using (w.World.Enter())
        {
            _output.WriteLine($"one use: puddle at {Holder(puddle).chem_temp} K, {Amount(puddle, typeof(datum_reagent_water))} u water, {Amount(puddle, typeof(datum_reagent_hydrogen))} u hydrogen; vapour {vapour} -> {Gas(typeof(datum_gas_water_vapor))} mol");
            Assert.InRange(Holder(puddle).chem_temp, 330, WATER_BOILING_POINT);
            Assert.Equal(0, Amount(puddle, typeof(datum_reagent_water)), 4);
            Assert.Equal(10, Amount(puddle, typeof(datum_reagent_hydrogen)), 0.01f);
            Assert.Equal(vapour + water / 20, Gas(typeof(datum_gas_water_vapor)), 0.01f);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_config_vessel_line_changes_which_cups_boil()
    {
        var config = new ServerConfig { Seed = 7, RoomWidth = 24, RoomHeight = 24, Console = false, StatusEveryTicks = 100000, MoveSpeedScale = 1f, BoilVessels = Parsed("BOIL_VESSEL /obj/item/reagent_containers/cup/beaker\n").BoilVessels };
        var b = FloorPuddleGameplayTests.Bench.Start(815, config: config);
        using var w = b.World;
        obj_item_reagent_containers_cup_beaker beaker;
        obj_item_reagent_containers_cup_glass_drinkingglass glass;
        using (w.World.Enter())
        {
            Assert.Equal([typeof(obj_item_reagent_containers_cup_beaker)], BoilTable.Of(w.World).Vessels);
            beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(b.Floor);
            glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(b.Floor);
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_water), 30));
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_water), 30));
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var welder = b.Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ActivateInhand);
        w.Run(Second);
        float vapour;
        using (w.World.Enter())
        {
            Assert.True(Dm.truthy(welder.get_temperature()), "the welder is lit");
            vapour = Gas(typeof(datum_gas_water_vapor));
        }
        // Three uses each take 30 u of water to about 370, 438 and 505 K.
        for (int use = 1; use <= 3; use++)
            foreach (atom cup in new atom[] { beaker, glass })
            {
                Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, cup.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
                w.Run(Second);
            }
        using (w.World.Enter())
        {
            // Part of the steam condenses back on the floors (DV808), so the beaker's 30 u is the vapour gained plus those puddles.
            float condensed = 0;
            for (int x = 8; x <= 14; x++)
                for (int y = 7; y <= 13; y++)
                    condensed += Amount(FloorPuddle.On(locate(x, y, 1)), typeof(datum_reagent_water));
            _output.WriteLine($"beaker {Holder(beaker).chem_temp} K, {Amount(beaker, typeof(datum_reagent_water))} u; glass {Holder(glass).chem_temp} K, {Amount(glass, typeof(datum_reagent_water))} u; vapour {vapour} -> {Gas(typeof(datum_gas_water_vapor))} mol; condensed {condensed} u");
            Assert.Equal(0, Amount(beaker, typeof(datum_reagent_water)), 0.1f);
            Assert.True(Holder(glass).chem_temp > WATER_BOILING_POINT, $"the glass is at {Holder(glass).chem_temp} K");
            Assert.Equal(30, Amount(glass, typeof(datum_reagent_water)), 0.1f);
            Assert.Equal(30, (Gas(typeof(datum_gas_water_vapor)) - vapour) * 20 + condensed, 0.5f);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_recorded_round_replays_with_its_own_boil_table()
    {
        IReadOnlyList<BoilRule> rules = Rules(LowWaterRule + "BOIL_RULE /datum/reagent/consumable/orangejuice water_vapor 0.05 ANY FLOOR\n");
        ulong live;
        var config = new ServerConfig { Seed = 7, RoomWidth = IntegrationRig.RoomSize, RoomHeight = IntegrationRig.RoomSize, Console = false, StatusEveryTicks = 1000, MoveSpeedScale = 1f, BoilRules = rules };
        var record = new StringWriter();
        using (var rig = new IntegrationRig(config: config, record: record))
        {
            rig.AddBot("Walker");
            rig.Tick(60);
            rig.Stop();
            live = rig.Host.FinalHash;
        }
        string text = record.ToString();
        Assert.Contains("boilrule /datum/reagent/water water_vapor 0.05 330\n", text);
        Assert.Contains("boilrule /datum/reagent/consumable/orangejuice water_vapor 0.05 ANY FLOOR\n", text);
        CommandLog log = CommandLog.Parse(text, out string error);
        Assert.Null(error);
        Assert.Equal(rules, log.ReplayConfig().BoilRules);

        using var replay = new ServerHost(log.ReplayConfig(), replay: log, strictNotTranslated: true);
        SoundLengths.Install(replay.World, RigSoundLengths.Lengths);
        Assert.Equal(rules, BoilTable.Of(replay.World).Rules);
        Assert.Equal(BoilTable.DefaultVessels, BoilTable.Of(replay.World).Vessels);
        RunResult result = replay.Run(FastForwardPacer.Instance);
        Assert.Equal(live, result.FinalHash);
        Assert.Equal(0, replay.World.RuntimeErrorCount);
    }
}
