using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV798 through a real server: a player in combat mode right-clicks the floor beside him with an open beaker (tg's splash,
/// reagent_containers.dm:146). tg's tile effect runs once, and then the liquid stays on the tile as one finite puddle the
/// clients see. What tg's effect already turned into something else (gas, its own decal) does not stay as liquid.
/// </summary>
public class FloorPuddleGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public FloorPuddleGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;
    private static float Units<T>(atom a) where T : datum_reagent => Dm.num(Holder(a).get_reagent_amount(typeof(T)));

    /// <summary>
    /// Runs <paramref name="w"/> one tick at a time until the flour-paste reaction in the puddle on <paramref name="floor"/> has
    /// stopped, its flour or its water used up (DV842: an ordinary reaction, over ticks, while the water also dries), at most 10 s.
    /// Returns the ticks taken; asserts it stopped.
    /// </summary>
    private static int UntilPasteMade(RealHeadlessWorld w, Func<turf> floor)
    {
        bool done()
        {
            using (w.World.Enter())
                return FloorPuddle.On(floor()) is { } p && (Units<datum_reagent_consumable_flour>(p) == 0 || Units<datum_reagent_water>(p) == 0);
        }
        int ticks = 0;
        while (!done() && ticks < 10 * Second)
        {
            w.Run(1);
            ticks++;
        }
        Assert.True(done(), "the flour-paste reaction in the puddle stopped within 10 s");
        return ticks;
    }

    /// <summary>The pen in the test room: the player's tile (10,10) and the floor at (11,10) and (12,10), closed round with windows.</summary>
    internal static class Pen
    {
        public static readonly (int X, int Y)[] Walls = [(9, 10), (10, 9), (10, 11), (11, 9), (11, 11), (12, 9), (12, 11), (13, 10)];
        public static readonly (int X, int Y)[] Tiles = [(10, 10), (11, 10), (12, 10)];

        public static float Total() => Tiles.Sum(t => FloorPuddle.On(locate(t.X, t.Y, 1)) is { } p ? Holder(p).total_volume : 0);

        public static int Floors() => Tiles.Count(t => locate(t.X, t.Y, 1) is turf_open_floor f && !isgroundlessturf(f));
    }

    internal sealed class Bench
    {
        public RealHeadlessWorld World;
        public RealHeadlessWorld.Player Player;
        public mob_living_carbon_human Me;
        public turf Floor;
        public ClickTarget Tile = new(TargetKind.Turf, 0, 11, 10, 1);

        public static Bench Start(ulong seed, bool pen = true, int x = 11, int y = 10, ServerConfig config = null)
        {
            var w = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 2000 }, config);
            var player = w.Join("Chemist");
            var me = (mob_living_carbon_human)w.MobOf(player);
            turf floor;
            using (w.World.Enter())
            {
                floor = (turf)Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                Waiting.NoSleep(locate(12, 10, 1).ChangeTurf(typeof(turf_open_floor_iron))); // solid floor beside it, for an overflow
                // A closed pen round the player's tile and the two floor tiles, so that every unit poured can be counted.
                // The pen is floor with a full-tile window on it, which air (and so a spreading puddle) cannot pass.
                foreach (var (wx, wy) in pen ? Pen.Walls : [])
                {
                    Waiting.NoSleep(locate(wx, wy, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    Dm.@new<obj_structure_window_fulltile>(locate(wx, wy, 1));
                }
                Waiting.NoSleep(locate(14, 10, 1).ChangeTurf(typeof(turf_open_floor_iron))); // beyond the window
                if (pen)
                    Waiting.NoSleep(locate(x - 1, y, 1).ChangeTurf(typeof(turf_open_floor_iron))); // laid before the player stands on it
                Waiting.NoSleep(me.forceMove(locate(x - 1, y, 1)));
                me.set_combat_mode(Dm.TRUE); // a deliberate splash
            }
            w.Run(Second);
            return new Bench { World = w, Player = player, Me = me, Floor = floor, Tile = new ClickTarget(TargetKind.Turf, 0, x, y, 1) };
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

        public obj_item_reagent_containers_cup_beaker Beaker(params (Type Type, float Units)[] contents) => Hold(loc =>
        {
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(loc);
            foreach (var (type, units) in contents)
                Waiting.NoSleep(Holder(beaker).add_reagent(type, units));
            return beaker;
        });

        public void Splash(ClickTarget? at = null)
        {
            World.Run(Second);
            Assert.True(Player.Session.Click(at ?? Tile, ClickButton.Right, ClickModifiers.None));
            World.Run(Second);
        }

        public obj_effect_decal_cleanable_mixed_spill Puddle()
        {
            using (World.World.Enter())
                return FloorPuddle.On(Floor);
        }
    }

    [Fact]
    public void A_splashed_liquid_stays_as_one_finite_puddle_and_flour_in_it_dissolves()
    {
        var b = Bench.Start(941);
        using var w = b.World;
        var first = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 18), (typeof(datum_reagent_consumable_flour), 5));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (w.World.Enter())
        {
            Assert.Equal(0, Holder(first).total_volume);
            Assert.Equal(18, Units<datum_reagent_consumable_orangejuice>(puddle));
            // DV839: with more liquid than powder the flour dissolves in the puddle; no patch forms
            _output.WriteLine($"flour in the puddle: {Units<datum_reagent_consumable_flour>(puddle)} u of the 5 u splashed");
            Assert.Equal(5, Units<datum_reagent_consumable_flour>(puddle), 4);
            Assert.Empty(Dm.each<obj_effect_decal_cleanable_food_flour>(b.Floor.contents));
        }
        Assert.True(b.Player.Session.Replica.TryGet(puddle.dm_id, out _), "the puddle reached the client");

        // A second splash onto the same floor joins the puddle. It is aimed at the floor: a cup used on the puddle itself
        // scoops it up, as tg scoops any reagent decal (cleanable.dm:97).
        b.Beaker((typeof(datum_reagent_consumable_limejuice), 12));
        b.Splash();
        Assert.Same(puddle, b.Puddle());
        using (w.World.Enter())
        {
            Assert.Equal(18, Units<datum_reagent_consumable_orangejuice>(puddle));
            Assert.Equal(12, Units<datum_reagent_consumable_limejuice>(puddle));
        }

        // The puddle holds 100 units. A pour joins it first; then whatever is over leaves as a share of the mixture and
        // spreads to the open floor beside it. Nothing is lost.
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 50));
        b.Splash();
        var big = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 50));
        b.Splash();
        float poured = 135; // 18 + 5 flour (DV839) + 12 + 50 + 50
        int floors;
        using (w.World.Enter())
        {
            Assert.Equal(FloorPuddle.Capacity, Holder(puddle).total_volume);
            Assert.Equal(0, Holder(big).total_volume);
            var next = FloorPuddle.On(locate(12, 10, 1));
            Assert.NotNull(next);
            // the share keeps the mixture's proportions: lime is 12 of the 135
            Assert.Equal(12f / 135f, Units<datum_reagent_consumable_limejuice>(next) / Holder(next).total_volume, 2);
            Assert.Equal(poured, Pen.Total(), 1);
            floors = Pen.Floors();
        }

        // Fill the pen. What no reachable tile has room for stays in the beaker; nothing passes the window.
        var beakers = new List<obj_item_reagent_containers_cup_beaker>();
        while (poured < floors * FloorPuddle.Capacity + 50)
        {
            beakers.Add(b.Beaker((typeof(datum_reagent_consumable_orangejuice), 50)));
            b.Splash();
            poured += 50;
        }
        using (w.World.Enter())
        {
            Assert.Equal(floors * FloorPuddle.Capacity, Pen.Total(), 1);
            Assert.Equal(poured - floors * FloorPuddle.Capacity, beakers.Sum(beaker => Holder(beaker).total_volume), 1);
            Assert.Null(FloorPuddle.On(locate(14, 10, 1)));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void Splashed_water_wets_the_floor_as_in_tg_and_stays_as_a_puddle_with_whatever_it_carried()
    {
        var b = Bench.Start(944);
        using var w = b.World;
        var beaker = b.Beaker((typeof(datum_reagent_water), 20), (typeof(datum_reagent_consumable_sugar), 10));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (w.World.Enter())
        {
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.NotNull(b.Floor.GetComponent(typeof(datum_component_wet_floor))); // tg's tile effect, once
            Assert.InRange(Units<datum_reagent_water>(puddle), 17, 20); // it has begun to dry (DV805: 1.5 s a unit)
            Assert.Equal(10, Units<datum_reagent_consumable_sugar>(puddle)); // no tile effect: it simply stays
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_reagent_that_becomes_gas_on_the_tile_leaves_no_puddle()
    {
        var b = Bench.Start(942);
        using var w = b.World;
        var oxygen = b.Beaker((typeof(datum_reagent_oxygen), 15));
        b.Splash();
        using (w.World.Enter())
            Assert.Equal(0, Holder(oxygen).total_volume);
        Assert.Null(b.Puddle());
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV830: 2 u of uranium in water makes a glowing goo of exactly 2 u (below tg's 3 u threshold) and the water stays as a
    // puddle; an empty beaker scoops each back whole.
    [Fact]
    public void G1_uranium_in_water_lands_as_two_units_of_goo_and_a_water_puddle_that_each_scoop_back()
    {
        var b = Bench.Start(8281);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_uranium), 2), (typeof(datum_reagent_water), 8));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        obj_effect_decal_cleanable_greenglow goo;
        float water;
        using (w.World.Enter())
        {
            goo = Assert.Single(Dm.each<obj_effect_decal_cleanable_greenglow>(b.Floor.contents));
            water = Units<datum_reagent_water>(puddle);
            _output.WriteLine($"G1: goo {Units<datum_reagent_uranium>(goo)} u uranium; puddle {Units<datum_reagent_uranium>(puddle)} u uranium, {water} u water");
            Assert.Equal(2, Units<datum_reagent_uranium>(goo), 4);
            Assert.Equal(0, Units<datum_reagent_uranium>(puddle));
            Assert.InRange(water, 6, 8); // it has begun to dry (DV805: 1.5 s a unit)
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var forGoo = b.Beaker();
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, goo.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"G1: scooped {Units<datum_reagent_uranium>(forGoo)} u uranium from the goo; goo gone {QDELETED(goo)}");
            Assert.Equal(2, Units<datum_reagent_uranium>(forGoo), 4);
            Assert.True(QDELETED(goo));
            water = Units<datum_reagent_water>(puddle);
        }
        var forPuddle = b.Beaker();
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"G1: scooped {Units<datum_reagent_water>(forPuddle)} u water of the puddle's {water} u");
            Assert.Equal(0, Units<datum_reagent_uranium>(forPuddle));
            Assert.Equal(water, Units<datum_reagent_water>(forPuddle), 1);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV828: a beaker thrown at the pen's window spills on the window, which flour has no effect on; the whole spill lands on
    // the floor where the beaker falls, with no flour patch.
    [Fact]
    public void G2_flour_thrown_at_a_window_lands_whole_in_the_puddle_where_the_beaker_falls()
    {
        var b = Bench.Start(8282);
        using var w = b.World;
        var beaker = b.Beaker((typeof(datum_reagent_consumable_flour), 10), (typeof(datum_reagent_water), 10));
        obj_structure_window_fulltile window;
        using (w.World.Enter())
            window = Dm.locate<obj_structure_window_fulltile>(locate(13, 10, 1));
        Assert.True(b.Player.Session.Throw(new ClickTarget(TargetKind.Entity, window.dm_id, 0, 0, 0, 16, 16), null));
        w.Run(2 * Second);
        // DV842: the flour and water react into flour paste over ticks while some of the water dries, so a little flour is left
        int ticks = UntilPasteMade(w, () => get_turf(beaker));
        using (w.World.Enter())
        {
            var landed = get_turf(beaker);
            var puddle = FloorPuddle.On(landed);
            _output.WriteLine($"G2: after {ticks} more ticks beaker at {landed.x},{landed.y}; puddle {(puddle == null ? "none" : $"{Units<datum_reagent_water>(puddle)} u water, {Units<datum_reagent_consumable_flour>(puddle)} u flour, {Units<datum_reagent_flour_paste>(puddle)} u flour paste")}; flour patches {Dm.each<obj_effect_decal_cleanable_food_flour>().Count()}");
            Assert.Equal(0, Holder(beaker).total_volume);
            float paste = Units<datum_reagent_flour_paste>(puddle);
            Assert.Equal(10, Units<datum_reagent_consumable_flour>(puddle) + paste / 2, 0.01f);
            Assert.InRange(Units<datum_reagent_water>(puddle) + paste / 2, 8, 10); // the rest has dried (DV805)
            Assert.InRange(paste, 15, 20);
            Assert.Empty(Dm.each<obj_effect_decal_cleanable_food_flour>());
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV830 (PF2 G1): splashed ants make one pile holding exactly what was splashed, and an empty beaker scoops all of it back.
    [Fact]
    public void Splashed_ants_make_one_pile_of_exactly_the_splash_that_a_beaker_scoops_back()
    {
        var b = Bench.Start(8301);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_ants), 20));
        b.Splash();
        obj_effect_decal_cleanable_ants pile;
        using (w.World.Enter())
        {
            pile = Assert.Single(Dm.each<obj_effect_decal_cleanable_ants>(b.Floor.contents));
            _output.WriteLine($"PF2 G1: pile {Units<datum_reagent_ants>(pile)} u ants; puddle {(b.Puddle() == null ? "none" : "present")}");
            Assert.Equal(20, Units<datum_reagent_ants>(pile), 4);
            Assert.Null(FloorPuddle.On(b.Floor));
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var empty = b.Beaker();
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, pile.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF2 G1: scooped {Units<datum_reagent_ants>(empty)} u ants; pile gone {QDELETED(pile)}");
            Assert.Equal(20, Units<datum_reagent_ants>(empty), 4);
            Assert.True(QDELETED(pile));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV836 (PF5 G1): a splashed beaker of liquid carpet carpets its tile with 1 u; the rest stays liquid on the new carpet.
    [Fact]
    public void Splashed_liquid_carpet_lays_one_tile_from_one_unit_and_the_rest_stays_liquid()
    {
        var b = Bench.Start(8361);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_carpet), 20));
        b.Splash();
        using (w.World.Enter())
        {
            var tile = locate(11, 10, 1);
            var puddle = FloorPuddle.On(tile);
            _output.WriteLine($"PF5 G1: tile {tile.type.Name}; puddle {(puddle == null ? "none" : $"{Units<datum_reagent_carpet>(puddle)} u carpet")}");
            Assert.IsAssignableFrom<turf_open_floor_carpet>(tile);
            Assert.Equal(19, Units<datum_reagent_carpet>(puddle), 2);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV834 (PF5 G2): a lube puddle keeps its floor lubed past tg's 12 s, so the player running onto it at 30 s slips.
    [Fact]
    public void A_lube_puddle_still_slips_the_player_thirty_seconds_after_the_splash()
    {
        const double East = -Math.PI / 2; // Godot's yaw: 0 looks north, +90 degrees west
        var b = Bench.Start(8341);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_lube), 10));
        b.Splash();
        w.Run(30 * Second);
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(b.Me.drop_all_held_items());
        }
        b.Player.Yaw = East;
        b.Player.Keys = MoveKeys.Forward;
        bool Slipped()
        {
            using (w.World.Enter())
                return b.Me.mind.memories[typeof(datum_memory_was_slipped)] != null;
        }
        for (int i = 0; i < 4 * Second && !Slipped(); i++)
            w.Run(1);
        b.Player.Keys = MoveKeys.None;
        bool slipped = Slipped();
        using (w.World.Enter())
        {
            _output.WriteLine($"PF5 G2: the player at {b.Me.x},{b.Me.y}; slipped {slipped}, knocked down {Dm.truthy(b.Me.IsKnockdown())}; lube left {Units<datum_reagent_lube>(FloorPuddle.On(locate(11, 10, 1)))}");
            Assert.True(slipped);
            Assert.True(Dm.truthy(b.Me.IsKnockdown()));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV839 (PF6 G1): a splashed beaker of sugar lands as a powder pile, and an empty beaker scoops all of it back.
    [Fact]
    public void PF6_G1_splashed_sugar_lands_as_a_pile_that_an_empty_beaker_scoops_back()
    {
        var b = Bench.Start(8391);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_consumable_sugar), 20));
        b.Splash();
        obj_effect_decal_cleanable_powder_pile pile;
        using (w.World.Enter())
        {
            pile = PowderPile.On(b.Floor);
            _output.WriteLine($"PF6 G1: pile {(pile == null ? "none" : $"{Holder(pile).total_volume} u")}; puddle {(b.Puddle() == null ? "none" : "present")}");
            Assert.NotNull(pile);
            Assert.Equal(20, Units<datum_reagent_consumable_sugar>(pile), 4);
            Assert.Null(b.Puddle());
            b.Me.set_combat_mode(Dm.FALSE);
        }
        Assert.True(b.Player.Session.Replica.TryGet(pile.dm_id, out _), "the pile reached the client");
        var empty = b.Beaker();
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, pile.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF6 G1: scooped {Units<datum_reagent_consumable_sugar>(empty)} u sugar; pile gone {QDELETED(pile)}");
            Assert.Equal(20, Units<datum_reagent_consumable_sugar>(empty), 4);
            Assert.True(QDELETED(pile));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV839, DV841 (PF6 G2): salt splashed onto a water puddle dissolves in it and becomes saltwater by tg's recipe; no salt pile forms.
    [Fact]
    public void PF6_G2_salt_splashed_on_a_water_puddle_makes_saltwater_and_no_salt_pile()
    {
        var b = Bench.Start(8392);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_water), 20));
        b.Splash();
        b.Beaker((typeof(datum_reagent_consumable_salt), 10));
        b.Splash();
        w.Run(3 * Second); // tg's recipe reacts over ticks
        using (w.World.Enter())
        {
            var puddle = b.Puddle();
            float brine = Units<datum_reagent_water_salt>(puddle);
            _output.WriteLine($"PF6 G2: puddle {brine} u saltwater, {Units<datum_reagent_water>(puddle)} u water, {Units<datum_reagent_consumable_salt>(puddle)} u salt; salt piles {Dm.each<obj_effect_decal_cleanable_food_salt>(b.Floor.contents).Count()}");
            Assert.Equal(20, brine, 1);
            Assert.Equal(0, Units<datum_reagent_consumable_salt>(puddle), 2);
            Assert.Empty(Dm.each<obj_effect_decal_cleanable_food_salt>(b.Floor.contents));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    // DV842 (PF7 G1): flour, then water, splashed on one tile make flour paste in the puddle (tg's dough forms at once in a beaker
    // of both, so they are splashed one after the other). Scooped up and splashed on a crowbar, the paste makes it sticky as tape.
    [Fact]
    public void PF7_G1_flour_and_water_make_paste_in_a_puddle_that_makes_a_crowbar_sticky()
    {
        var b = Bench.Start(8421);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_consumable_flour), 15));
        b.Splash();
        b.Beaker((typeof(datum_reagent_water), 20));
        b.Splash();
        int ticks = UntilPasteMade(w, () => b.Floor);
        obj_effect_decal_cleanable_mixed_spill puddle = b.Puddle();
        obj_item_crowbar crowbar = null;
        string name = null;
        using (w.World.Enter())
        {
            float paste = Units<datum_reagent_flour_paste>(puddle), water = Units<datum_reagent_water>(puddle);
            _output.WriteLine($"PF7 G1: after {ticks} ticks puddle {paste} u flour paste, {water} u water, {Units<datum_reagent_consumable_flour>(puddle)} u flour");
            Assert.Equal(30, paste, 1);
            Assert.InRange(water, 1, 5); // 5 u left over, partly dried while the paste formed (DV805)
            Assert.Equal(0, Units<datum_reagent_consumable_flour>(puddle), 4);
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var scoop = b.Beaker();
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF7 G1: scooped {Units<datum_reagent_flour_paste>(scoop)} u flour paste; puddle gone {QDELETED(puddle)}");
            Assert.Equal(30, Units<datum_reagent_flour_paste>(scoop), 1);
            // dropped beside the player: the scooped tile is still wet from the water (tg's wet floor), and a step onto it would
            // slip the player and drop the beaker
            crowbar = Dm.@new<obj_item_crowbar>(locate(11, 10, 1));
            name = crowbar.name;
            b.Me.set_combat_mode(Dm.TRUE);
        }
        b.Splash(new ClickTarget(TargetKind.Entity, crowbar.dm_id, 0, 0, 0, 16, 16));
        using (w.World.Enter())
        {
            _output.WriteLine($"PF7 G1: player at {b.Me.x},{b.Me.y}; crowbar \"{crowbar.name}\", embed {(crowbar.get_embed() as datum)?.type.Name ?? "none"}; beaker {Holder(scoop).total_volume} u");
            Assert.Equal($"sticky {name}", crowbar.name);
            Assert.Equal(typeof(datum_embedding_sticky_tape), (crowbar.get_embed() as datum)?.type);
            Assert.Equal(0, Holder(scoop).total_volume);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
