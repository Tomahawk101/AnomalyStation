using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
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

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;
    private static float Units<T>(atom a) where T : datum_reagent => Dm.num(Holder(a).get_reagent_amount(typeof(T)));

    internal sealed class Bench
    {
        public RealHeadlessWorld World;
        public RealHeadlessWorld.Player Player;
        public mob_living_carbon_human Me;
        public turf Floor;
        public ClickTarget Tile = new(TargetKind.Turf, 0, 5, 4, 1);

        public static Bench Start(ulong seed)
        {
            var w = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 2000 });
            var player = w.Join("Chemist");
            var me = (mob_living_carbon_human)w.MobOf(player);
            turf floor;
            using (w.World.Enter())
            {
                floor = (turf)Waiting.NoSleep(locate(5, 4, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                Waiting.NoSleep(locate(6, 4, 1).ChangeTurf(typeof(turf_open_floor_iron))); // solid floor beside it, for an overflow
                Waiting.NoSleep(me.forceMove(locate(4, 4, 1)));
                me.set_combat_mode(Dm.TRUE); // a deliberate splash
            }
            w.Run(Second);
            return new Bench { World = w, Player = player, Me = me, Floor = floor };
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
    public void A_splashed_liquid_stays_as_one_finite_puddle_and_flour_becomes_only_its_own_decal()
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
            Assert.Equal(0, Units<datum_reagent_consumable_flour>(puddle)); // spent by its own tile effect
            Assert.Single(Dm.each<obj_effect_decal_cleanable_food_flour>(b.Floor.contents));
        }
        Assert.True(b.Player.Session.Replica.TryGet(puddle.dm_id, out _), "the puddle reached the client");

        // A second splash aimed at the puddle itself joins it.
        b.Beaker((typeof(datum_reagent_consumable_limejuice), 12));
        b.Splash(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16));
        Assert.Same(puddle, b.Puddle());
        using (w.World.Enter())
        {
            Assert.Equal(18, Units<datum_reagent_consumable_orangejuice>(puddle));
            Assert.Equal(12, Units<datum_reagent_consumable_limejuice>(puddle));
        }

        // The puddle holds 100 units; what does not fit overflows onto the open floor beside it, and nothing is lost.
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 50));
        b.Splash();
        var big = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 50));
        b.Splash();
        using (w.World.Enter())
        {
            Assert.Equal(FloorPuddle.Capacity, Holder(puddle).total_volume);
            Assert.Equal(0, Holder(big).total_volume);
            float beside = 0;
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (FloorPuddle.On(locate(5 + dx, 4 + dy, 1)) is { } spill)
                    beside += Holder(spill).total_volume;
            Assert.Equal(30, beside, 2); // 18 + 12 + 50 + 50 poured, 100 on the tile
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
            Assert.Equal(20, Units<datum_reagent_water>(puddle));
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
}
