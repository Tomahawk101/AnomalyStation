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
/// DV833: a bare hand on a floor puddle. Every empty-hand click touches it first (puddle.touch_units by tg's touch exposure);
/// a left click with combat mode off then drinks; combat mode on or a right click only touches; an Alt-click flicks a few
/// units about, a share back onto the user and the rest onto random neighboring tiles, people first, in place of tg's loot
/// panel. Orange juice stands in for water where volumes are counted: a water puddle dries 1.5 s a unit (DV805).
/// </summary>
public class PuddleHandTests
{
    private readonly ITestOutputHelper _output;

    public PuddleHandTests(ITestOutputHelper output) => _output = output;

    private const int PX = 4, PY = 3; // the puddle; the user stands west of it

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static void Tune(AudioRoom r, string name, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find(name), value));

    private static (AudioRoom R, mob_living_carbon_human Bob, obj_effect_decal_cleanable_mixed_spill Puddle) Room(ulong seed, Type reagent, float units, bool combat = true)
    {
        var r = new AudioRoom(9, 7, seed: seed);
        r.In(() =>
        {
            for (int x = PX - 2; x <= PX + 2; x++)
                for (int y = PY - 2; y <= PY + 2; y++)
                    Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        var bob = r.Join(PX - 1, PY, "Bob");
        var puddle = r.In(() =>
        {
            bob.set_combat_mode(combat ? TRUE : FALSE);
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(locate(PX, PY, 1));
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
            return p;
        });
        r.Step(2);
        return (r, bob, puddle);
    }

    private static float Volume(AudioRoom r, obj_effect_decal_cleanable_mixed_spill p) => r.In(() => QDELETED(p) ? 0 : Holder(p).total_volume);

    /// <summary>The puddles on the puddle's eight neighbors, by tile.</summary>
    private static Dictionary<(int, int), float> Around(AudioRoom r) => r.In(() =>
    {
        var found = new Dictionary<(int, int), float>();
        for (int x = PX - 1; x <= PX + 1; x++)
            for (int y = PY - 1; y <= PY + 1; y++)
                if ((x, y) != (PX, PY) && FloorPuddle.On(locate(x, y, 1)) is { } p)
                    found[(x, y)] = Holder(p).total_volume;
        return found;
    });

    private static bool LootPanelOpen(AudioRoom r, mob who) => r.In(() => who.client.loot_panel?.source_turf != null);

    private const string Right = "right=1;button=right";

    [Fact]
    public void H1_a_left_click_with_combat_on_only_touches_with_the_dip_line()
    {
        var (r, bob, puddle) = Room(83301, typeof(datum_reagent_consumable_orangejuice), 20);
        var feed = Listen(r);
        Click(r, bob, puddle);
        r.Step(3 * Second);
        Assert.Equal(19, Volume(r, puddle), 2);
        Assert.True(feed.Any("You dip your hand in"), string.Join(" | ", feed.Chat.Select(c => c.Html)));
        Assert.False(feed.Any("kneel down to drink"));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H2_a_right_click_only_touches_with_the_dip_line()
    {
        var (r, bob, puddle) = Room(83302, typeof(datum_reagent_consumable_orangejuice), 20, combat: false);
        var feed = Listen(r);
        r.Command(() => ClientSeam.Click(bob.client, puddle, "icon-x=16;icon-y=16;" + Right));
        r.Step(3 * Second);
        Assert.Equal(19, Volume(r, puddle), 2);
        Assert.True(feed.Any("You dip your hand in"));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H3_a_left_click_with_combat_off_touches_then_drinks_a_gulp()
    {
        var (r, bob, puddle) = Room(83303, typeof(datum_reagent_consumable_orangejuice), 20, combat: false);
        Click(r, bob, puddle);
        r.Step(3 * Second);
        Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch - FloorPuddle.Gulp, Volume(r, puddle), 2);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H4_acid_burns_a_bare_hand_more_than_a_bio_suited_one()
    {
        var (r, bob, puddle) = Room(83304, typeof(datum_reagent_toxin_acid), 20);
        var suited = r.Join(PX - 1, PY + 1, "Sue");
        r.In(() =>
        {
            suited.set_combat_mode(TRUE);
            foreach (var (item, slot) in new (obj_item, float)[]
            {
                (Dm.@new<obj_item_clothing_suit_bio_suit>(suited.loc), ITEM_SLOT_OCLOTHING),
                (Dm.@new<obj_item_clothing_head_bio_hood>(suited.loc), ITEM_SLOT_HEAD),
                (Dm.@new<obj_item_clothing_gloves_latex>(suited.loc), ITEM_SLOT_GLOVES),
            })
                Assert.True(Dm.truthy(Waiting.NoSleep(suited.equip_to_slot_or_del(item, slot))));
        });
        float bareBefore = r.In(() => Dm.num(bob.get_fire_loss())), suitedBefore = r.In(() => Dm.num(suited.get_fire_loss()));
        Click(r, bob, puddle);
        r.Step(Second);
        Click(r, suited, puddle);
        r.Step(Second);
        float bare = r.In(() => Dm.num(bob.get_fire_loss())) - bareBefore, covered = r.In(() => Dm.num(suited.get_fire_loss())) - suitedBefore;
        _output.WriteLine($"H4: burn bare {bare}, bio suit and latex gloves {covered}; puddle {Volume(r, puddle)}");
        Assert.True(bare > 0, "the bare hand is burned");
        Assert.True(covered < bare, "the suited hand is burned less");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H5_an_alt_click_touches_and_flicks_a_quarter_onto_the_user_and_the_rest_onto_two_tiles()
    {
        var (r, bob, puddle) = Room(83305, typeof(datum_reagent_consumable_orangejuice), 20);
        Tune(r, "puddle.flick_min_units", 4);
        Tune(r, "puddle.flick_max_units", 4);
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        float left = Volume(r, puddle);
        var around = Around(r);
        float user = 20 - left - around.Values.Sum();
        _output.WriteLine($"H5: flick 4; puddle {left}; tiles {string.Join(", ", around.Select(kv => $"{kv.Key}={kv.Value}"))}; the user got {user}");
        Assert.Equal(20 - 1 - 4, left, 2);
        Assert.Equal(2, around.Count);
        Assert.All(around.Values, v => Assert.Equal(1.5f, v, 2));
        Assert.Equal(1 + 1, user, 2);
        Assert.False(LootPanelOpen(r, bob), "no loot panel from the puddle");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H6_a_person_on_a_flicked_tile_takes_its_share_instead_of_the_floor()
    {
        var (r, bob, puddle) = Room(83306, typeof(datum_reagent_consumable_orangejuice), 20);
        Tune(r, "puddle.flick_min_units", 4);
        Tune(r, "puddle.flick_max_units", 4);
        Tune(r, "puddle.flick_tiles", 8);
        var dummy = r.Dummy(PX + 1, PY);
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        float left = Volume(r, puddle);
        var around = Around(r);
        float dummyGot = 20 - left - around.Values.Sum() - (1 + 1);
        string log = r.In(() => dummy.logging[num2text(LOG_VICTIM, MAX_BITFLAG_DIGITS)] is DmList l
            ? string.Join("\n", Enumerable.Range(1, (int)l.len).Select(i => Dm.text("[]", l[l[i]]))) : "");
        _output.WriteLine($"H6: puddle {left}; tiles {string.Join(", ", around.Select(kv => $"{kv.Key}={kv.Value}"))}; the person got {dummyGot}; log: {log}");
        Assert.False(around.ContainsKey((PX + 1, PY)), "the floor under the person got nothing");
        Assert.Equal(7, around.Count);
        Assert.All(around.Values, v => Assert.InRange(v, 0.365f, 0.385f)); // tg rounds each transfer to 0.01 u
        Assert.InRange(dummyGot, 0.365f, 0.385f);
        Assert.Contains("was flicked by", log);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H7_in_a_closed_room_the_rest_lands_on_the_one_reachable_tile()
    {
        var (r, bob, puddle) = Room(83307, typeof(datum_reagent_consumable_orangejuice), 20);
        Tune(r, "puddle.flick_min_units", 4);
        Tune(r, "puddle.flick_max_units", 4);
        r.In(() =>
        {
            for (int x = PX - 1; x <= PX + 1; x++)
                for (int y = PY - 1; y <= PY + 1; y++)
                    if ((x, y) != (PX, PY) && (x, y) != (PX - 1, PY))
                        Dm.@new<obj_structure_window_fulltile>(locate(x, y, 1));
        });
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        var around = Around(r);
        _output.WriteLine($"H7: puddle {Volume(r, puddle)}; tiles {string.Join(", ", around.Select(kv => $"{kv.Key}={kv.Value}"))}");
        Assert.Equal(15, Volume(r, puddle), 2);
        Assert.Equal(3, Assert.Single(around, kv => kv.Key == (PX - 1, PY)).Value, 2);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H7b_with_the_whole_share_on_the_user_no_tile_gains_anything()
    {
        var (r, bob, puddle) = Room(83308, typeof(datum_reagent_consumable_orangejuice), 20);
        Tune(r, "puddle.flick_min_units", 4);
        Tune(r, "puddle.flick_max_units", 4);
        Tune(r, "puddle.flick_self_share", 1);
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        Assert.Equal(15, Volume(r, puddle), 2);
        Assert.Empty(Around(r));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H8_an_alt_click_holding_an_item_is_refused_without_touch_or_loot_panel()
    {
        var (r, bob, puddle) = Room(83309, typeof(datum_reagent_consumable_orangejuice), 20);
        var feed = Listen(r);
        r.In(() => Waiting.NoSleep(bob.put_in_active_hand(Dm.@new<obj_item_crowbar>(bob.loc))));
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        Assert.Equal(20, Volume(r, puddle), 2);
        Assert.Empty(Around(r));
        Assert.True(feed.Any("balloon: your hand is full"), string.Join(" | ", feed.Chat.Select(c => c.Html)));
        Assert.False(LootPanelOpen(r, bob), "no loot panel from the puddle");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H9_a_small_puddle_flicks_only_what_it_holds_and_is_gone()
    {
        var (r, bob, puddle) = Room(83310, typeof(datum_reagent_consumable_orangejuice), 2);
        Tune(r, "puddle.flick_min_units", 5);
        Tune(r, "puddle.flick_max_units", 5);
        Click(r, bob, puddle, "alt=1");
        r.Step(Second);
        var around = Around(r);
        _output.WriteLine($"H9: tiles {string.Join(", ", around.Select(kv => $"{kv.Key}={kv.Value}"))}");
        Assert.True(r.In(() => QDELETED(puddle)), "the puddle is gone");
        Assert.Equal(2, around.Count);
        Assert.All(around.Values, v => Assert.InRange(v, 0.365f, 0.385f)); // tg rounds each transfer to 0.01 u
        r.AssertNoRuntimes();
    }

    [Fact]
    public void H10_an_alt_click_on_the_floor_beside_the_puddle_opens_tgs_loot_panel()
    {
        var (r, bob, _) = Room(83311, typeof(datum_reagent_consumable_orangejuice), 20);
        var beside = r.In(() => locate(PX, PY + 1, 1));
        Click(r, bob, beside, "alt=1");
        Assert.Same(beside, r.In(() => bob.client.loot_panel?.source_turf));
        r.AssertNoRuntimes();
    }
}
