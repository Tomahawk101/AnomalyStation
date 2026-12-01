using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Motion;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// The infiltrator's nuke through the real server on MetaStation: the map bolts it in a nook of the shuttle's hallway behind a glass door
/// on one side and a railing on the other. Bolted, a ctrl-click does not pull it (tg's start_pulling refuses anchored things). Unbolted (the disk and
/// the code's Anchor button), with the door open, the player ctrl-clicks it from the hallway and walks north: it follows out of the nook.
/// </summary>
public class NukePullGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static T In<T>(RealHeadlessWorld w, Func<T> f)
    {
        using (w.World.Enter())
            return f();
    }

    private static void Do(RealHeadlessWorld w, Action a)
    {
        using (w.World.Enter())
            a();
    }

    private static void RunUntil(RealHeadlessWorld w, Func<bool> done, int seconds)
    {
        for (int i = 0; i < seconds * 4 && !In(w, done); i++)
            w.Run(Second / 4);
    }

    private static (int X, int Y) Tile(RealHeadlessWorld w, atom a) => In(w, () => ((int)Dm.num(a.x), (int)Dm.num(a.y)));

    internal static void WalkTo(RealHeadlessWorld w, RealHeadlessWorld.Player p, double x, double y, int maxTicks = 20 * 20)
    {
        for (int ticks = 0; ticks < maxTicks; ticks++)
        {
            MotionState predicted = p.Session.Prediction.Predicted;
            double dx = x - predicted.X / 256.0, dy = y - predicted.Y / 256.0;
            if (Math.Sqrt(dx * dx + dy * dy) < 0.15)
                break;
            p.Keys = MoveKeys.Forward;
            p.Yaw = Math.Atan2(-dx, dy);
            w.Run(1);
        }
        p.Keys = MoveKeys.None;
        w.Run(10);
    }

    [MetaServerFact]
    public void The_unbolted_nuke_is_pulled_out_through_its_glass_door()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 48, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder(), noInterest: true), strict: false);
        RealHeadlessWorld.Player p = w.Join("Alice");
        var me = (mob_living_carbon_human)w.MobOf(p);
        w.Run(2 * Second);

        Do(w, () => Waiting.Detach(SSmapping.lazy_load_template(LAZY_TEMPLATE_KEY_NUKIEBASE)));
        RunUntil(w, () => SSshuttle.getDock("syndicate_away") != null, 60);
        var leader = In(w, () => Dm.@new<datum_antagonist_nukeop_leader>());
        Do(w, () => Waiting.Detach(me.mind.add_antag_datum(leader)));
        var ship = In(w, () => SSshuttle.getShuttle("syndicate") as obj_docking_port_mobile);
        Assert.NotNull(ship);
        RunUntil(w, () => ship.get_docked() is obj_docking_port_stationary dock && Dm.str(dock.shuttle_id) == "syndicate_away", 120);
        RunUntil(w, () => leader.nuke_team.tracked_nuke != null, 40);
        var nuke = In(w, () => leader.nuke_team.tracked_nuke as obj_machinery_nuclearbomb_syndicate);
        Assert.NotNull(nuke);
        Assert.True(In(w, () => Dm.truthy(nuke.anchored)), "the map bolts it");

        (int nx, int ny) = Tile(w, nuke);
        int z = In(w, () => (int)Dm.num(nuke.z));
        var door = In(w, () => Dm.each_cast<atom>(((turf)locate(nx, ny, z)).contents).OfType<obj_machinery_door_window>().FirstOrDefault());
        Assert.NotNull(door);
        // the shuttle may dock turned: the way out is the door's side
        int dir = In(w, () => (int)Dm.num(door.dir));
        int sx = dir == Dm.EAST ? 1 : dir == Dm.WEST ? -1 : 0, sy = dir == Dm.NORTH ? 1 : dir == Dm.SOUTH ? -1 : 0;
        output.WriteLine($"nuke at ({nx},{ny},{z}), door dir {dir}");
        Do(w, () => Waiting.NoSleep(me.forceMove(locate(nx + sx, ny + sy, z))));
        w.Run(Second);

        // bolted: the ctrl-click does not take it
        Assert.True(p.Session.Click(nuke.dm_id, ClickButton.Left, ClickModifiers.Ctrl));
        w.Run(5);
        Assert.Null(In(w, () => me.pulling));

        // unbolted (what the Anchor button does with the disk in and the code typed), the glass door open
        Do(w, () => Waiting.Detach(nuke.set_anchored(Dm.num(false))));
        Do(w, () => Waiting.Detach(door.open(forced: 1)));
        w.Run(2 * Second);
        Assert.False(In(w, () => Dm.truthy(door.density)), "the door is open");
        Assert.True(p.Session.Click(nuke.dm_id, ClickButton.Left, ClickModifiers.Ctrl));
        w.Run(5);
        Assert.Same(nuke, In(w, () => me.pulling));

        WalkTo(w, p, nx + 3 * sx, ny + 3 * sy);
        output.WriteLine($"me at {Tile(w, me)}, nuke at {Tile(w, nuke)}, pulling {In(w, () => me.pulling)}");
        Assert.Equal((nx + 2 * sx, ny + 2 * sy), Tile(w, nuke));
    }
}
