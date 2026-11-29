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
/// DV801 through ordinary throws on MetaStation: a full orange juice carton and then a full vodka bottle thrown at the same
/// floor tile meet in its puddle and react there (tg's screwdriver, drinks_alcoholic.dm:80), and a gulp from the puddle tastes of it.
/// </summary>
public class ThrownCocktailGameplayTests
{
    private const int Second = 20;
    private const int X = 65, Y = 134; // MetaStation's Port Primary Hallway, open floor with air

    private readonly ITestOutputHelper _output;

    public ThrownCocktailGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static string Contents(obj_effect_decal_cleanable_mixed_spill p)
        => string.Join(", ", Dm.each_cast<datum_reagent>(Holder(p).reagent_list).Select(r => $"{r.GetType().Name.Replace("datum_reagent_consumable_", "")} {Dm.num(r.volume):0.#}"));

    [MetaServerFact]
    public void A_juice_carton_then_a_vodka_bottle_thrown_at_one_tile_make_a_screwdriver_puddle()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 93, TimeoutSteps = 40000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Bartender");
        var me = (mob_living_carbon_human)world.MobOf(player);
        var texts = new List<string>();
        player.Client.ServerTextReceived += t => texts.Add(t.Html);
        using (world.World.Enter())
        {
            Waiting.NoSleep(me.forceMove(locate(X - 2, Y, 1)));
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.drop_all_held_items());
        }
        int runtimes0 = world.World.RuntimeErrorCount;

        void Throw<T>() where T : obj_item_reagent_containers
        {
            T bottle;
            using (world.World.Enter())
            {
                bottle = Dm.@new<T>(me.loc);
                Waiting.NoSleep(me.put_in_active_hand(bottle));
            }
            world.Run(Second);
            if (!In(world, () => Dm.truthy(bottle.is_open_container())))
            {
                player.Session.Keybinding(KeybindingCode.ActivateInhand); // open it
                world.Run(Second);
            }
            _output.WriteLine($"{typeof(T).Name}: {In(world, () => Holder(bottle).total_volume)} u, open {In(world, () => Dm.truthy(bottle.is_open_container()))}");
            player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
            world.Run(5);
            Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, X, Y, 1), ClickButton.Left, ClickModifiers.None));
            world.Run(3 * Second);
        }

        string Tiles() => In(world, () => string.Join(" | ", Enumerable.Range(-1, 3).SelectMany(dy => Enumerable.Range(-1, 3).Select(dx => (dx, dy)))
            .Select(d => (d, p: FloorPuddle.On(locate(X + d.dx, Y + d.dy, 1)))).Where(e => e.p != null).Select(e => $"({e.d.dx},{e.d.dy}) {Contents(e.p)}")));

        Throw<obj_item_reagent_containers_cup_glass_bottle_juice_orangejuice>();
        _output.WriteLine("after the juice: " + Tiles());
        texts.Clear();
        Throw<obj_item_reagent_containers_cup_glass_bottle_vodka>();
        _output.WriteLine("after the vodka: " + Tiles());
        _output.WriteLine("what the thrower read: " + string.Join(" | ", texts));

        var puddle = In(world, () => FloorPuddle.On(locate(X, Y, 1)));
        Assert.NotNull(puddle);
        float screwdriver = In(world, () => Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_consumable_ethanol_screwdrivercocktail))));

        // A gulp from the puddle: what the player tastes.
        using (world.World.Enter())
            Waiting.NoSleep(me.forceMove(locate(X - 1, Y, 1)));
        world.Run(Second);
        texts.Clear();
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(4 * Second);
        _output.WriteLine("the gulp: " + string.Join(" | ", texts));
        Assert.True(screwdriver > 0, "the puddle made a screwdriver");
        // tg's screwdriver tastes of "oranges" (alcohol_reagents.dm:640), so the mix tastes of oranges; the leftover vodka adds the grain.
        Assert.Contains(texts, t => t.Contains("oranges", StringComparison.Ordinal) && t.Contains("grain alcohol", StringComparison.Ordinal));
        Assert.Equal(runtimes0, world.World.RuntimeErrorCount);
    }

    private static T In<T>(RealHeadlessWorld w, Func<T> read)
    {
        using (w.World.Enter())
            return read();
    }
}
