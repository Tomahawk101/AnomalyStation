using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV833 through a real server: with an empty hand and combat mode on, a left click on a floor puddle dips the hand in it
/// (1 u by touch); an Alt-click touches it and flicks a few units about, a quarter back onto the player and the rest onto the
/// neighboring tiles, in place of tg's loot panel. In the closed pen every flicked unit that is not on the player stays.
/// </summary>
public class PuddleHandGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleHandGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static (FloorPuddleGameplayTests.Bench B, obj_effect_decal_cleanable_mixed_spill Puddle, List<string> Chat) Splashed(ulong seed)
    {
        var b = FloorPuddleGameplayTests.Bench.Start(seed);
        var chat = new List<string>();
        b.Player.Client.ServerTextReceived += message => chat.Add(message.Html ?? "");
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (b.World.World.Enter())
            Waiting.NoSleep(b.Me.drop_all_held_items());
        b.World.Run(Second);
        return (b, puddle, chat);
    }

    [Fact]
    public void G1_a_left_click_with_combat_on_dips_the_hand_in_the_puddle()
    {
        var (b, puddle, chat) = Splashed(8331);
        using var w = b.World;
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
            Assert.Equal(19, Holder(puddle).total_volume, 1);
        Assert.Contains(chat, line => line.Contains("You dip your hand in", StringComparison.Ordinal));
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void G2_an_alt_click_flicks_the_puddle_about_and_keeps_every_unit_not_on_the_player_in_the_pen()
    {
        var (b, puddle, _) = Splashed(8332);
        using var w = b.World;
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.Alt));
        w.Run(Second);
        using (w.World.Enter())
        {
            float left = QDELETED(puddle) ? 0 : Holder(puddle).total_volume, lost = 20 - left, flicked = lost - obj_effect_decal_cleanable_mixed_spill.Touch;
            float pen = FloorPuddleGameplayTests.Pen.Total(), expected = 20 - obj_effect_decal_cleanable_mixed_spill.Touch - flicked * UrcTunables.PuddleFlickSelfShare.Value;
            _output.WriteLine($"G2: the puddle lost {lost} (flicked {flicked}); pen total {pen}, expected {expected}");
            Assert.InRange(lost, 2, 6);
            Assert.Equal(expected, pen, 0.05f);
        }
        Assert.DoesNotContain(b.Player.Session.Replica.UiWindows.Tgui(), window => window.Interface == "LootPanel");
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
