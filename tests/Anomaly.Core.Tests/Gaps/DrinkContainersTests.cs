using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;
using static Anomaly.Core.Tests.Gaps.GapsHarness;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV810's definitions, restated from the DM paths: a drink is a cup under cup/glass or cup/soda_cans; a cup that boils open is
/// a drink, a bucket, a jerrycan or a watering can; the janitor's mop bucket is no cup and keeps its water.
/// </summary>
public class DrinkContainersTests
{
    private const string Cup = "/obj/item/reagent_containers/cup";

    private readonly ITestOutputHelper _output;

    public DrinkContainersTests(ITestOutputHelper output) => _output = output;

    private static bool Under(string path, params string[] roots) => roots.Any(root => path == $"{Cup}/{root}" || path.StartsWith($"{Cup}/{root}/", StringComparison.Ordinal));

    /// <summary>Every port type under the cup, with an instance of each.</summary>
    private static List<(string Path, obj_item_reagent_containers_cup Cup)> Cups(AudioRoom r) => r.In(()
        => DmTypes.Subtypes(typeof(obj_item_reagent_containers_cup), true)
            .Select(t => (DmTypes.PathOf(t), (obj_item_reagent_containers_cup)Dm.@new(t, locate(6, 4, 1)))).ToList());

    private static T Make<T>(AudioRoom r) where T : obj_item_reagent_containers_cup => r.In(() => Dm.@new<T>(locate(6, 4, 1)));

    [Fact]
    public void D1_a_drink_is_exactly_a_cup_under_glass_or_soda_cans()
    {
        var r = new AudioRoom(13, 9, seed: 8101);
        var cups = Cups(r);
        var wrong = cups.Where(c => DrinkContainers.IsDrink(c.Cup) != Under(c.Path, "glass", "soda_cans")).Select(c => c.Path).ToList();
        _output.WriteLine($"D1: {cups.Count(c => DrinkContainers.IsDrink(c.Cup))} drinks, {cups.Count(c => !DrinkContainers.IsDrink(c.Cup))} other cups");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void D2_named_drinks_and_named_others()
    {
        var r = new AudioRoom(13, 9, seed: 8102);
        Assert.True(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_glass_drinkingglass>(r)));
        Assert.True(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_glass_bottle>(r)));
        Assert.True(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_glass_flask>(r)));
        Assert.True(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_glass_waterbottle>(r)));
        Assert.True(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_soda_cans_cola>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_beaker>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_bucket>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_jerrycan>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_watering_can>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_mortar>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_bottle>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_tube>(r)));
        Assert.False(DrinkContainers.IsDrink(Make<obj_item_reagent_containers_cup_coffeepot>(r)));
    }

    [Fact]
    public void D3_a_cup_boils_open_exactly_when_it_is_a_drink_bucket_jerrycan_or_watering_can()
    {
        var r = new AudioRoom(13, 9, seed: 8103);
        var cups = Cups(r);
        var wrong = cups.Where(c => DrinkContainers.BoilsOpen(c.Cup) != Under(c.Path, "glass", "soda_cans", "bucket", "jerrycan", "watering_can")).Select(c => c.Path).ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        _output.WriteLine("D3: boil open but are not drinks: " + string.Join(", ", cups.Where(c => DrinkContainers.BoilsOpen(c.Cup) && !DrinkContainers.IsDrink(c.Cup)).Select(c => c.Path)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_beaker>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_tube>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_bottle>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_mortar>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_soup_pot>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_coffeepot>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_bowl>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_bowl_soup>(r)));
        Assert.False(DrinkContainers.BoilsOpen(Make<obj_item_reagent_containers_cup_maunamug>(r)));
    }

    [Fact]
    public void D4_the_mop_bucket_keeps_its_water()
    {
        var r = new AudioRoom(13, 9, seed: 8104);
        r.In(() =>
        {
            var floor = (turf_open)locate(6, 4, 1);
            var bucket = Dm.@new<obj_structure_mop_bucket>(floor);
            var holder = (datum_reagents)bucket.reagents;
            Waiting.NoSleep(holder.add_reagent(typeof(datum_reagent_water), 50));
            float before = Dm.num(floor.air.moles[typeof(datum_gas_water_vapor)]);
            holder.set_temperature(500);
            Assert.Equal(50, Dm.num(holder.get_reagent_amount(typeof(datum_reagent_water))), 0.01f);
            Assert.Equal(before, Dm.num(floor.air.moles[typeof(datum_gas_water_vapor)]), 0.0001f);
        });
        r.AssertNoRuntimes();
    }
}
