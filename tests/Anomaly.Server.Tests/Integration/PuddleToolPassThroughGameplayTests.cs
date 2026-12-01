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
/// DV832 through a real server: a tool the floor puddle has no use for acts on what lies under it (the crowbar pries the floor, tiles and cable
/// are laid, wirecutters cut the cable the client names behind the puddle), while the puddle's own uses and a modified click keep the puddle.
/// </summary>
public class PuddleToolPassThroughGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleToolPassThroughGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static ClickTarget On(atom a) => new(TargetKind.Entity, a.dm_id, 0, 0, 0, 16, 16);

    // 20 u of orange juice (it does not dry) splashed on the bench's floor, then combat mode off for the tool clicks
    private static obj_effect_decal_cleanable_mixed_spill Spill(FloorPuddleGameplayTests.Bench b)
    {
        using (b.World.World.Enter())
            b.Me.set_combat_mode(Dm.TRUE);
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (b.World.World.Enter())
        {
            Assert.Equal(20, Holder(puddle).total_volume, 1);
            b.Me.set_combat_mode(Dm.FALSE);
        }
        return puddle;
    }

    private static void Use(FloorPuddleGameplayTests.Bench b, obj_effect_decal_cleanable puddle, ClickModifiers modifiers = ClickModifiers.None, ClickTarget behind = default)
    {
        b.World.Run(Second);
        Assert.True(b.Player.Session.Click(On(puddle), ClickButton.Left, modifiers, behind: behind));
        b.World.Run(Second);
    }

    private static turf Tile => locate(11, 10, 1);

    private static bool Plating => Tile is turf_open_floor_plating;

    // The bench with its puddle tile an iron floor laid on plating (the test room's own base is indestructible plating, which takes no tiles)
    private static FloorPuddleGameplayTests.Bench Bench(ulong seed)
    {
        var b = FloorPuddleGameplayTests.Bench.Start(seed, pen: false);
        using (b.World.World.Enter())
        {
            var plating = (turf)Waiting.NoSleep(Tile.ChangeTurf(typeof(turf_open_floor_plating)));
            Waiting.NoSleep(plating.place_on_top(typeof(turf_open_floor_iron)));
            b.Floor = Tile;
        }
        return b;
    }

    [Fact]
    public void A_tool_the_puddle_does_not_use_acts_on_the_floor_or_the_cable_under_it()
    {
        var b = Bench(951);
        using var w = b.World;
        int runtimes = w.World.RuntimeErrorCount;
        var puddle = Spill(b);

        // T1: a crowbar pries the floor tile from under the puddle; the puddle keeps its 20 u
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, puddle);
        using (w.World.Enter())
        {
            Assert.True(Plating, Tile.type.ToString());
            Assert.NotEmpty(Dm.each<obj_item_stack_tile>(Tile.contents));
            Assert.Same(puddle, FloorPuddle.On(Tile));
            Assert.Equal(20, Holder(puddle).total_volume, 1);
        }

        // T2: a stack of iron floor tiles lays an iron floor under it
        b.Hold(loc => Dm.@new<obj_item_stack_tile_iron>(loc, 5));
        Use(b, puddle);
        using (w.World.Enter())
        {
            Assert.IsType<turf_open_floor_iron>(Tile);
            Assert.Same(puddle, FloorPuddle.On(Tile));
            Assert.Equal(20, Holder(puddle).total_volume, 1);
        }

        // T3: pried again, a cable coil lays a cable on the plating
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, puddle);
        b.Hold(loc => Dm.@new<obj_item_stack_cable_coil>(loc));
        Use(b, puddle);
        obj_structure_cable cable;
        using (w.World.Enter())
        {
            Assert.True(Plating, Tile.type.ToString());
            cable = Dm.each<obj_structure_cable>(Tile.contents).Single();
        }

        // T5: wirecutters with no Behind fall to the plating: the cable stays
        b.Hold(loc => Dm.@new<obj_item_wirecutters>(loc));
        Use(b, puddle);
        using (w.World.Enter())
            Assert.Null(cable.gc_destroyed);

        // T4: wirecutters with the cable as the Behind, as the client's pick sends it, cut it
        Use(b, puddle, behind: On(cable));
        using (w.World.Enter())
        {
            Assert.NotNull(cable.gc_destroyed);
            Assert.Empty(Dm.each<obj_structure_cable>(Tile.contents));
            Assert.NotEmpty(Dm.each<obj_item_stack_cable_coil>(Tile.contents));
            Assert.Equal(20, Holder(puddle).total_volume, 1);
        }

        // T7: a shift-click with a crowbar in hand examines the puddle
        var chat = new List<ServerText>();
        b.Player.Client.ServerTextReceived += chat.Add;
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, puddle, ClickModifiers.Shift);
        Assert.Contains(chat, t => t.Html.Contains("puddle", StringComparison.Ordinal));
        using (w.World.Enter())
            Assert.True(Plating, Tile.type.ToString());
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }

    // T6: the puddle's own uses keep it. A syringe's draw (PuddleSyringeGameplayTests), a drink (PuddleDrinkGameplayTests), a lit welder's heat and an
    // extinguisher's cooling (PuddleHeldFlameGameplayTests) click the puddle through the same path and are asserted there.
    [Fact]
    public void An_empty_beaker_scoops_the_puddle_and_a_mop_cleans_it()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(952, pen: false);
        using var w = b.World;
        int runtimes = w.World.RuntimeErrorCount;
        var puddle = Spill(b);
        var beaker = b.Hold(loc => Dm.@new<obj_item_reagent_containers_cup_beaker>(loc));
        Use(b, puddle);
        using (w.World.Enter())
        {
            Assert.Equal(20, Holder(beaker).total_volume, 1);
            Assert.IsType<turf_open_floor_iron>(Tile);
        }

        puddle = Spill(b);
        var mop = b.Hold(loc => Dm.@new<obj_item_mop>(loc));
        using (w.World.Enter())
            Waiting.NoSleep(Holder(mop).add_reagent(typeof(datum_reagent_water), 10));
        Use(b, puddle);
        w.Run(5 * Second); // the mop's do_after
        using (w.World.Enter())
        {
            Assert.NotNull(puddle.gc_destroyed);
            Assert.IsType<turf_open_floor_iron>(Tile);
        }
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }

    // T8: the floor pried from under the puddle, does a barefoot step still take DV806's touch? (PF5's L13 owns any fix.)
    [Fact]
    public void A_barefoot_step_after_the_floor_is_pried_still_touches_the_puddle()
    {
        var b = Bench(953);
        using var w = b.World;
        var puddle = Spill(b);
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, puddle);
        using (w.World.Enter())
        {
            Assert.True(Plating, Tile.type.ToString());
            Waiting.NoSleep(b.Me.drop_all_held_items());
            if (b.Me.shoes != null)
                Waiting.NoSleep(b.Me.dropItemToGround(b.Me.shoes));
            Waiting.NoSleep(b.Me.forceMove(Tile));
        }
        w.Run(Second);
        using (w.World.Enter())
            Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch, Holder(puddle).total_volume, 1);
    }

    // A powder pile of <paramref name="units"/> u of sugar on the bench's floor, then combat mode off for the tool clicks
    private static obj_effect_decal_cleanable_powder_pile Heap(FloorPuddleGameplayTests.Bench b, float units)
    {
        obj_effect_decal_cleanable_powder_pile pile;
        using (b.World.World.Enter())
        {
            var source = Dm.@new<datum_reagents>(units);
            Waiting.NoSleep(source.add_reagent(typeof(datum_reagent_consumable_sugar), units));
            Waiting.NoSleep(PowderPile.Receive(Tile, source, null));
            pile = PowderPile.On(Tile);
            b.Me.set_combat_mode(Dm.FALSE);
        }
        b.World.Run(Second);
        return pile;
    }

    // DV839 (PF6 G3): a crowbar reaches through a 20 u sugar pile to pry the floor; the pile keeps its sugar.
    [Fact]
    public void PF6_G3_a_crowbar_pries_the_floor_under_a_small_powder_pile()
    {
        var b = Bench(8393);
        using var w = b.World;
        int runtimes = w.World.RuntimeErrorCount;
        var pile = Heap(b, 20);
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, pile);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF6 G3: floor {Tile.type.Name}; pile {Holder(pile).total_volume} u");
            Assert.True(Plating, Tile.type.ToString());
            Assert.Same(pile, PowderPile.On(Tile));
            Assert.Equal(20, Holder(pile).total_volume, 1);
        }
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }

    // DV839 (PF6 G4): a 120 u pile covers its tile and keeps the crowbar's click; scooped down to 90 u, the crowbar reaches the floor again.
    [Fact]
    public void PF6_G4_a_full_powder_pile_keeps_the_crowbar_until_it_is_scooped_below_full()
    {
        var b = Bench(8394);
        using var w = b.World;
        int runtimes = w.World.RuntimeErrorCount;
        var pile = Heap(b, 120);
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, pile);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF6 G4: 120 u pile, crowbar: floor {Tile.type.Name}; pile {Holder(pile).total_volume} u");
            Assert.IsType<turf_open_floor_iron>(Tile);
            Assert.Equal(120, Holder(pile).total_volume, 1);
        }
        var beaker = b.Hold(loc =>
        {
            var cup = Dm.@new<obj_item_reagent_containers_cup_beaker>(loc);
            Holder(cup).maximum_volume = 30; // a scoop of 30 u
            return cup;
        });
        Use(b, pile);
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        Use(b, pile);
        using (w.World.Enter())
        {
            _output.WriteLine($"PF6 G4: scooped {Holder(beaker).total_volume} u; pile {Holder(pile).total_volume} u; crowbar again: floor {Tile.type.Name}");
            Assert.Equal(30, Holder(beaker).total_volume, 1);
            Assert.Equal(90, Holder(pile).total_volume, 1);
            Assert.True(Plating, Tile.type.ToString());
        }
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }
}
