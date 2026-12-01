using System.IO;
using Anomaly.Core.Tg;
using Anomaly.Server;

namespace Anomaly.Server.Tests.M3Contracts;

/// <summary>The M3 contracts step's server options: MAP, MAPS_FOLDER and the access dev command's syntax.</summary>
public class ServerOptionsContractTests
{
    private static ServerConfig Parse(string[] args, string file, out string error)
        => ServerConfig.Parse(args, path => path == "config/server.txt" ? file : null, out error);

    // DV96 (the owner, 2026-11-20): aimed shots keep half of tg's spread by default; the command log replays a round with its own share
    [Fact]
    public void TheSpreadScaleIsHalfTgsAndAReplayKeepsIt()
    {
        Assert.Equal(0.5f, Parse(new[] { "--ticks", "1" }, null, out _).SpreadScale);
        Assert.Equal(1f, Parse(new[] { "--ticks", "1", "--spread-scale", "1" }, null, out _).SpreadScale);
        Assert.Equal(0.25f, Parse(new[] { "--ticks", "1" }, "SPREAD_SCALE 0.25\n", out _).SpreadScale);
        Assert.Null(Parse(new[] { "--ticks", "1", "--spread-scale", "3" }, null, out string error));
        Assert.Contains("--spread-scale", error);

        string text = CommandLog.For(new ServerConfig { SpreadScale = 0.5f }).ToText();
        Assert.Contains("spreadscale 0.5\n", text);
        Assert.Equal(0.5f, CommandLog.Parse(text, out error).ReplayConfig().SpreadScale);
        // a log from before the setting was played with tg's spread
        Assert.Equal(1f, CommandLog.Parse(text.Replace("spreadscale 0.5\n", ""), out error).ReplayConfig().SpreadScale);
    }

    // DV810, DV811: BOIL_RULE and BOIL_VESSEL lines replace the built-in boil table; the shipped config lists the built-in entries
    [Fact]
    public void TheShippedConfigsBoilLinesAreTheBuiltInTable()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "AnomalyStation.sln")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("no AnomalyStation.sln above the tests");
        string[] sample = File.ReadAllLines(Path.Combine(dir, "config", "server.txt")).Where(l => l.StartsWith("#BOIL_", StringComparison.Ordinal)).Select(l => l[1..]).ToArray();
        ServerConfig c = Parse(new[] { "--ticks", "1" }, string.Join("\n", sample), out string error);
        Assert.Null(error);
        Assert.Empty(c.Warnings);
        Assert.Equal(BoilTable.DefaultRules, c.BoilRules);
        Assert.Equal(BoilTable.DefaultVessels, c.BoilVessels);
        Assert.Null(Parse(new[] { "--ticks", "1" }, null, out _).BoilRules); // no lines: the built-in table
    }

    [Fact]
    public void ABoilLineThatCannotBeReadIsReportedAndSkippedAndTheRestKept()
    {
        ServerConfig c = Parse(new[] { "--ticks", "1" },
            "BOIL_RULE /datum/reagent/nonesuch water_vapor 0.05 373.15\n"
            + "BOIL_RULE /datum/reagent/water steam 0.05 373.15\n"
            + "BOIL_RULE /datum/reagent/water water_vapor -1 373.15\n"
            + "BOIL_RULE /datum/reagent/water water_vapor 0.05 hot\n"
            + "BOIL_RULE /datum/reagent/toxin/plasma plasma 1 323.15\n"
            + "BOIL_RULE /datum/reagent/water water_vapor 0.05 350\n"
            + "BOIL_VESSEL /obj/item/reagent_containers/cup/glass\n"
            + "BOIL_VESSEL /obj/structure/mop_bucket\n", out string error);
        Assert.Null(error);
        Assert.Equal(6, c.Warnings.Count);
        Assert.All(c.Warnings, w => Assert.EndsWith("(skipped)", w));
        Assert.Contains("config/server.txt:1: BOIL_RULE '/datum/reagent/nonesuch' is not a reagent type (skipped)", c.Warnings);
        Assert.Contains(c.Warnings, w => w.StartsWith("config/server.txt:2:") && w.Contains("'steam' is not a gas id"));
        Assert.Contains(c.Warnings, w => w.StartsWith("config/server.txt:5:") && w.Contains("not configurable"));
        Assert.Contains(c.Warnings, w => w.StartsWith("config/server.txt:8: BOIL_VESSEL"));
        Assert.Equal(new[] { new BoilRule(typeof(datum_reagent_water), Defines.GAS_WATER_VAPOR, 0.05f, 350, false) }, c.BoilRules);
        Assert.Equal(new[] { typeof(obj_item_reagent_containers_cup_glass) }, c.BoilVessels);

        // every line refused: the built-in table stays
        c = Parse(new[] { "--ticks", "1" }, "BOIL_RULE /datum/reagent/water water_vapor 0.05\n", out _);
        Assert.Single(c.Warnings);
        Assert.Null(c.BoilRules);
    }

    [Fact]
    public void TheCommandLogKeepsTheBoilTableForAReplay()
    {
        ServerConfig c = Parse(new[] { "--ticks", "1" }, "BOIL_RULE /datum/reagent/water water_vapor 0.05 330\nBOIL_RULE /datum/reagent/healium healium 0.05 ANY FLOOR\nBOIL_VESSEL /obj/item/reagent_containers/cup/beaker\n", out _);
        string text = CommandLog.For(c).ToText();
        Assert.Contains("boilrule /datum/reagent/water water_vapor 0.05 330\n", text);
        Assert.Contains("boilrule /datum/reagent/healium healium 0.05 ANY FLOOR\n", text);
        Assert.Contains("boilvessel /obj/item/reagent_containers/cup/beaker\n", text);
        ServerConfig replay = CommandLog.Parse(text, out string error).ReplayConfig();
        Assert.Null(error);
        Assert.Equal(c.BoilRules, replay.BoilRules);
        Assert.Equal(c.BoilVessels, replay.BoilVessels);
        // a log of a run on the built-in table, and every log before it, has no such lines and replays on the built-in table
        string plain = CommandLog.For(new ServerConfig()).ToText();
        Assert.DoesNotContain("boil", plain);
        Assert.Null(CommandLog.Parse(plain, out _).ReplayConfig().BoilRules);
    }

    [Fact]
    public void TheMapOptionNamesAMapJson()
    {
        ServerConfig c = Parse(new[] { "--ticks", "1" }, null, out _);
        Assert.Null(c.Map); // the test room
        Assert.Equal("maps", c.MapsFolder);
        c = Parse(new[] { "--ticks", "1", "--map", "metastation", "--maps-folder", "/tmp/maps" }, null, out _);
        Assert.Equal("metastation", c.Map);
        Assert.Equal("/tmp/maps", c.MapsFolder);
        c = Parse(new[] { "--ticks", "1" }, "MAP metastation\nMAPS_FOLDER converted\n", out _);
        Assert.Equal("metastation", c.Map);
        Assert.Equal("converted", c.MapsFolder);
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("maps/metastation")]
    [InlineData("meta station")]
    public void AMapIsAPlainName(string name)
    {
        Assert.Null(Parse(new[] { "--ticks", "1", "--map", name }, null, out string error));
        Assert.Contains("--map", error);
    }

    [Fact]
    public void AnEmptyWorldHasNoMap()
    {
        Assert.Null(Parse(new[] { "--ticks", "1", "--empty", "--map", "metastation" }, null, out string error));
        Assert.Contains("--map", error);
    }

    [Fact]
    public void AccessIsRetiredAndGiveTakesAnItemPath()
    {
        // M4a P5 (D130): the ID card gives access; give spawns tg's items (the debug card has all access).
        Assert.False(DevCommandLine.IsDevVerb("access"));
        Assert.True(DevCommandLine.TryParse("give me /obj/item/card/id/advanced/debug", out DevCommand give, out string error), error);
        Assert.Equal((DevVerb.Give, "me", "/obj/item/card/id/advanced/debug"), (give.Verb, give.Who, give.TypePath));
        Assert.False(DevCommandLine.TryParse("give me /mob/living/carbon/human", out _, out _));
    }
}
