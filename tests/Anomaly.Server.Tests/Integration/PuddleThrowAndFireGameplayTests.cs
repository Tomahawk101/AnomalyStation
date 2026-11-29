using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV798 through a real server. A thrown open container spills, by tg's own impact splash (reagent_containers.dm:224-276),
/// and that spill now stays on the floor as a puddle. A capped bottle does not splash in tg, and putting a container down
/// does not either.
/// </summary>
public class PuddleThrowAndFireGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleThrowAndFireGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float AllPuddles(FloorPuddleGameplayTests.Bench b)
    {
        float total = 0;
        for (int x = 8; x <= 15; x++)
            for (int y = 8; y <= 12; y++)
                if (FloorPuddle.On(locate(x, y, 1)) is { } puddle)
                    total += Holder(puddle).total_volume;
        return total;
    }

    [Fact]
    public void A_thrown_open_beaker_leaves_its_liquid_as_a_puddle_where_it_lands()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(961, pen: false);
        using var w = b.World;
        var beaker = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 30));
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.FALSE);
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"beaker at {beaker.x},{beaker.y}, holding {Holder(beaker).total_volume} u; puddles {AllPuddles(b)} u");
            Assert.True(beaker.loc is turf, "the beaker left the hand");
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.Equal(30, AllPuddles(b), 1);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_thrown_capped_bottle_and_a_dropped_beaker_spill_nothing()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(962, pen: false);
        using var w = b.World;
        var bottle = b.Hold(loc => Dm.@new<obj_item_reagent_containers_cup_glass_waterbottle>(loc));
        float inBottle;
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            inBottle = Holder(bottle).total_volume;
            Assert.False(Dm.truthy(bottle.is_open_container())); // starts capped
        }
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            Assert.Equal(inBottle, Holder(bottle).total_volume);
            Assert.Equal(0, AllPuddles(b));
        }

        var beaker = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 30));
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.DropItem);
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.True(beaker.loc is turf, "the beaker was put down");
            Assert.Equal(30, Holder(beaker).total_volume);
            Assert.Equal(0, AllPuddles(b));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
