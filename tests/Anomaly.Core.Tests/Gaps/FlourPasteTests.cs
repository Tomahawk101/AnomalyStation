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
/// DV842 in a toy room of 320 K air (dried water stays vapor): flour and water make flour paste only in a floor puddle, and paste
/// splashed on an item makes it sticky as tg's sticky tape does (its embed, the "sticky" name, a grenade's flag) for
/// paste.sticky_seconds, then puts the item back as it was.
/// </summary>
public class FlourPasteTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private static readonly Type Flour = typeof(datum_reagent_consumable_flour), Water = typeof(datum_reagent_water), Paste = typeof(datum_reagent_flour_paste);

    private readonly ITestOutputHelper _output;

    public FlourPasteTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static turf Tile(int x = X, int y = Y) => locate(x, y, 1);

    private static Type EmbedOf(obj_item item) => (item.get_embed() as datum)?.type;

    private static AudioRoom Room(ulong seed)
    {
        var r = new AudioRoom(Width, Height, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                    {
                        gas.temperature = 320;
                        gas.temperature_archived = 320;
                    }
                }
        });
        r.Step(Second);
        return r;
    }

    private static float Vapor()
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (Tile(x, y) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    private static obj_item_reagent_containers_cup_beaker Beaker(params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Tile(2, 2));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        return beaker;
    }

    /// <summary>A beaker of <paramref name="contents"/> splashed onto the floor at (X, Y).</summary>
    private static void Splash(params (Type Reagent, float Units)[] contents) => Waiting.NoSleep(Beaker(contents).splash_reagents(Tile()));

    /// <summary>A beaker of <paramref name="units"/> of flour paste splashed on <paramref name="item"/>; returns the beaker.</summary>
    private static obj_item_reagent_containers_cup_beaker Smear(obj_item item, float units = 5)
    {
        var beaker = Beaker((Paste, units));
        Waiting.NoSleep(beaker.splash_reagents(item));
        return beaker;
    }

    /// <summary>A crowbar on a table at (X + 2, Y).</summary>
    private static obj_item_crowbar CrowbarOnTable()
    {
        Dm.@new<obj_structure_table>(Tile(X + 2));
        return Dm.@new<obj_item_crowbar>(Tile(X + 2));
    }

    private static bool Coated(obj_item item) => item.GetComponent(typeof(datum_component_urc_paste_coat)) != null;

    [Fact]
    public void K1_flour_then_water_splashed_on_one_tile_make_flour_paste_and_no_dough()
    {
        var r = Room(84201);
        r.In(() =>
        {
            // tg's dough forms at once in a beaker of 15 u flour and 10 u water, so the two are splashed one after the other
            Splash((Flour, 15));
            Splash((Water, 20));
        });
        int ticks = UntilPasteMade(r, X, Y);
        r.In(() =>
        {
            var puddle = FloorPuddle.On(Tile());
            float water = Amount(puddle, Water) + FloorPuddle.UnitsPerMole * Vapor();
            int food = Dm.each<obj_item_food>(Tile().contents).Count();
            _output.WriteLine($"K1: after {ticks} ticks puddle {Amount(puddle, Paste):0.00} paste, {Amount(puddle, Water):0.00} water (+ vapor: {water:0.00}), {Amount(puddle, Flour):0.00} flour; food items {food}");
            Assert.Equal(30, Amount(puddle, Paste), 0.001f);
            Assert.Equal(5, water, 0.01f);
            Assert.Equal(0, Amount(puddle, Flour), 0.001f);
            Assert.Equal(0, food);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K2_K3_flour_and_water_make_no_paste_in_a_beaker_or_a_damp_pile()
    {
        var r = Room(84202);
        r.In(() =>
        {
            var beaker = Beaker((Flour, 10), (Water, 10));
            _output.WriteLine($"K2: beaker {Amount(beaker, Paste):0.00} paste, {Amount(beaker, Flour):0.00} flour, {Amount(beaker, Water):0.00} water");
            Assert.Equal(0, Amount(beaker, Paste));
            Splash((Flour, 10), (Water, 5));
            var pile = PowderPile.On(Tile());
            _output.WriteLine($"K3: pile {Amount(pile, Paste):0.00} paste, {Amount(pile, Flour):0.00} flour, {Amount(pile, Water):0.00} water; puddle {FloorPuddle.On(Tile()) != null}");
            Assert.NotNull(pile);
            Assert.Equal(0, Amount(pile, Paste));
            Assert.Null(FloorPuddle.On(Tile()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K4_K5_K6_pasted_crowbar_is_sticky_sticks_to_a_person_and_is_restored_after_the_coat_wears_off()
    {
        const int MaxThrows = 10;
        var r = Room(84204);
        var thrower = r.Dummy(X + 2, Y + 1);
        var victim = r.Dummy(X + 2, Y + 4);
        obj_item_crowbar crowbar = null;
        string name = null;
        r.In(() =>
        {
            crowbar = CrowbarOnTable();
            name = crowbar.name;
            Assert.Null(EmbedOf(crowbar));
            var beaker = Smear(crowbar);
            _output.WriteLine($"K4: \"{name}\" is now \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name}; beaker {Holder(beaker).total_volume} u");
            Assert.Equal(typeof(datum_embedding_sticky_tape), EmbedOf(crowbar));
            Assert.Equal($"sticky {name}", crowbar.name);
            Assert.Equal(0, Holder(beaker).total_volume);
        });
        // tg's sticky-tape embed keeps the default embed_chance (45), so a throw sticks by chance: it is thrown again until it does
        int throws = 0;
        while (throws < MaxThrows && r.In(() => crowbar.loc != victim))
        {
            throws++;
            r.In(() =>
            {
                Waiting.NoSleep(crowbar.forceMove(thrower.loc));
                Waiting.Detach(crowbar.throw_at(victim, 10, crowbar.throw_speed, thrower));
            });
            r.Step(Second);
        }
        r.In(() =>
        {
            _output.WriteLine($"K5: stuck in the victim after {throws} throw(s): {crowbar.loc == victim}");
            Assert.Same(victim, crowbar.loc);
            Assert.Same(victim, ((datum_embedding)crowbar.get_embed()).owner);
        });
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"K6: 60 s after the coat \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}; coat {Coated(crowbar)}");
            Assert.Null(EmbedOf(crowbar));
            Assert.Equal(name, crowbar.name);
            Assert.False(Coated(crowbar));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K7_a_taped_crowbar_takes_no_paste_coat_and_stays_taped()
    {
        var r = Room(84207);
        var who = r.Dummy(X + 1, Y);
        var crowbar = r.In(() => CrowbarOnTable());
        var tape = r.In(() => Dm.@new<obj_item_stack_medical_wrap_sticky_tape>(who.loc));
        r.In(() => Waiting.NoSleep(who.put_in_hands(tape)));
        r.In(() => Waiting.Detach(tape.interact_with_atom(crowbar, who)));
        r.Step(4 * Second);
        r.In(() =>
        {
            Assert.Equal(typeof(datum_embedding_sticky_tape), EmbedOf(crowbar));
            string taped = crowbar.name;
            Smear(crowbar);
            _output.WriteLine($"K7: taped \"{taped}\"; after paste \"{crowbar.name}\", coat {Coated(crowbar)}");
            Assert.Equal(taped, crowbar.name);
            Assert.False(Coated(crowbar));
        });
        r.Step(60 * Second + 2);
        r.In(() =>
        {
            _output.WriteLine($"K7: after 60 s \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name}");
            Assert.Equal(typeof(datum_embedding_sticky_tape), EmbedOf(crowbar));
            Assert.StartsWith("sticky", crowbar.name, StringComparison.Ordinal);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K8_four_units_of_paste_do_nothing()
    {
        var r = Room(84208);
        r.In(() =>
        {
            var crowbar = CrowbarOnTable();
            string name = crowbar.name;
            Smear(crowbar, 4);
            _output.WriteLine($"K8: \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}; coat {Coated(crowbar)}");
            Assert.Null(EmbedOf(crowbar));
            Assert.Equal(name, crowbar.name);
            Assert.False(Coated(crowbar));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K9_a_pasted_grenade_is_sticky_until_the_coat_wears_off()
    {
        var r = Room(84209);
        var grenade = r.In(() => Dm.@new<obj_item_grenade_flashbang>(Tile(X + 2)));
        string name = r.In(() => grenade.name);
        r.In(() =>
        {
            Assert.False(Dm.truthy(grenade.sticky));
            Smear(grenade);
            _output.WriteLine($"K9: sticky {grenade.sticky}, \"{grenade.name}\"");
            Assert.True(Dm.truthy(grenade.sticky));
        });
        r.Step(60 * Second + 2);
        r.In(() =>
        {
            _output.WriteLine($"K9: after 60 s sticky {grenade.sticky}, \"{grenade.name}\"");
            Assert.False(Dm.truthy(grenade.sticky));
            Assert.Equal(name, grenade.name);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K10_a_second_coat_30_s_later_keeps_it_sticky_until_60_s_after_the_second()
    {
        var r = Room(84210);
        var crowbar = r.In(() => CrowbarOnTable());
        string name = r.In(() => crowbar.name);
        r.In(() => Smear(crowbar));
        r.Step(30 * Second);
        r.In(() =>
        {
            Smear(crowbar);
            Assert.Equal($"sticky {name}", crowbar.name); // the second coat adds no second prefix
        });
        r.Step(50 * Second);
        r.In(() =>
        {
            _output.WriteLine($"K10: 80 s after the first coat \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}");
            Assert.Equal(typeof(datum_embedding_sticky_tape), EmbedOf(crowbar));
        });
        r.Step(10 * Second + 2);
        r.In(() =>
        {
            _output.WriteLine($"K10: 90 s after the first coat \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}");
            Assert.Null(EmbedOf(crowbar));
            Assert.Equal(name, crowbar.name);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K11_a_tuned_sticky_seconds_of_5_restores_the_item_after_5_s()
    {
        var r = Room(84211);
        string reply = r.In(() => DevCommands.Urc("paste.sticky_seconds", "5"));
        _output.WriteLine($"K11: urc paste.sticky_seconds 5: {reply}");
        var crowbar = r.In(() => CrowbarOnTable());
        string name = r.In(() => crowbar.name);
        r.In(() =>
        {
            Assert.Equal(5, UrcTunables.PasteStickySeconds.Value);
            Smear(crowbar);
            Assert.Equal(typeof(datum_embedding_sticky_tape), EmbedOf(crowbar));
        });
        r.Step(5 * Second + 2);
        r.In(() =>
        {
            _output.WriteLine($"K11: after 5 s \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}");
            Assert.Null(EmbedOf(crowbar));
            Assert.Equal(name, crowbar.name);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void K12_a_coat_on_an_embedded_crowbar_lasts_until_it_is_plucked_out_and_a_timer_passes()
    {
        var r = Room(84212);
        var medic = r.Join(X, Y, "Medic");
        var victim = r.Dummy(X + 1, Y);
        r.Step(Second);
        var crowbar = r.In(() => CrowbarOnTable());
        string name = r.In(() => crowbar.name);
        r.In(() =>
        {
            Smear(crowbar);
            Assert.Equal(TRUE, Waiting.NoSleep(crowbar.force_embed(victim, BODY_ZONE_L_ARM)));
            // no pain rolls, and it does not fall out by itself (tg's default fall_chance), so it stays until it is plucked
            var embed = (datum_embedding)crowbar.get_embed();
            embed.pain_chance = 0;
            embed.fall_chance = 0;
            Waiting.NoSleep(medic.put_in_active_hand(Dm.@new<obj_item_wirecutters>(medic.loc)));
            medic.zone_selected = BODY_ZONE_L_ARM;
        });
        r.Step(60 * Second + 2);
        r.In(() =>
        {
            var embed = (datum_embedding)crowbar.get_embed();
            _output.WriteLine($"K12: 60 s after the coat \"{crowbar.name}\" in {crowbar.loc?.GetType().Name}, embed {embed?.GetType().Name}, owner {embed?.owner != null}");
            Assert.Same(victim, crowbar.loc);
            Assert.Same(victim, embed.owner);
            Assert.IsType<datum_embedding_sticky_tape>(embed);
            Assert.Equal($"sticky {name}", crowbar.name);
        });
        r.Command(() => ClientSeam.Click(medic.client, victim, "left=1;button=left"));
        r.Step(6 * Second);
        r.In(() =>
        {
            _output.WriteLine($"K12: plucked into the medic's hand {Dm.@in(crowbar, medic.held_items)}; \"{crowbar.name}\"; limb embeds {LAZYLEN(((obj_item_bodypart)victim.get_bodypart(BODY_ZONE_L_ARM)).embedded_objects)}");
            Assert.True(Dm.@in(crowbar, medic.held_items), "the wirecutters plucked the crowbar into the medic's hand");
            Assert.Equal(0f, LAZYLEN(((obj_item_bodypart)victim.get_bodypart(BODY_ZONE_L_ARM)).embedded_objects));
        });
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"K12: a timer later \"{crowbar.name}\", embed {EmbedOf(crowbar)?.Name ?? "none"}; coat {Coated(crowbar)}");
            Assert.Null(EmbedOf(crowbar));
            Assert.Equal(name, crowbar.name);
            Assert.False(Coated(crowbar));
        });
        r.AssertNoRuntimes();
    }
}
