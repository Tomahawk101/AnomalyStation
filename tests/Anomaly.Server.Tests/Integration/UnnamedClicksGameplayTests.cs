using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV760, through a real server and a headless client: no Basic or All line names a click by the click itself ("Left click", "Alt-click"); an
/// item on the floor is "Pick up" in Basic and All and takes no wheel entry's place, and Classic is upstream's answer (no Pick up, the wheel's
/// "Left click"). The clicks here have written names (DV764), each on its own key in every mode, and each, pressed, does its click. The rule for a
/// click with no written name (hidden in Basic, "Use" on its own key in All) is covered by HintModesTests.
/// </summary>
public class UnnamedClicksGameplayTests
{
    private const int Second = 20;

    private static T In<T>(RealHeadlessWorld w, Func<T> f)
    {
        using (w.World.Enter())
            return f();
    }

    // each mode as the game draws it: the answer readied for the mode as it arrives (KeyChips.Arrived), then the prompt or the wheel built from it
    private static ContextHintsMessage As(ContextHintsMessage hints, HintMode mode)
    {
        var copy = new ContextHintsMessage { TargetKind = hints.TargetKind, Target = hints.Target, Name = hints.Name, EmptyHand = hints.EmptyHand, HeldUse = hints.HeldUse };
        copy.Hints.AddRange(hints.Hints);
        KeyChips.Arrived(copy, mode);
        return copy;
    }

    private static string[] Lines(ContextHintsMessage hints, HintMode mode)
        => KeyChips.Prompts(As(hints, mode), KeyBindings.Defaults(), mode).Select(l => $"{l.Key} {l.Text}").ToArray();

    private static string[] Wheel(ContextHintsMessage hints, HintMode mode) => RadialModel.Build(As(hints, mode), 1, targetIsEntity: true).Select(e => e.Label).ToArray();

    private static ContextHintsMessage Upstream(ContextHintsMessage hints) => As(hints, HintMode.Classic);

    private static bool Entry(ContextHintsMessage hints, string label) => hints.Hints.Contains(new ContextHint(ClickButton.Left, ClickModifiers.None, label, ContextHintAction.Extra));

    [Fact]
    public void A_click_upstream_labels_by_the_click_shows_no_click_name_and_pressed_does_its_click()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 4606, TimeoutSteps = 12000 });
        RealHeadlessWorld.Player alice = w.Join("Alice");
        var body = (mob_living_carbon_human)w.MobOf(alice);
        int z = (int)In(w, () => Dm.num(body.z));
        const int X = 10, Y = 10;
        (obj_item_gun_ballistic_revolver_russian russian, obj_machinery_vending vendor) = In(w, () =>
        {
            for (int x = X - 1; x <= X + 1; x++)
            {
                for (int y = Y - 1; y <= Y + 1; y++)
                {
                    turf cell = locate(x, y, z);
                    foreach (obj thing in Dm.each_cast<obj>(cell).ToList())
                        qdel(thing);
                    if (cell is not turf_open_floor_iron)
                        Waiting.NoSleep(cell.ChangeTurf(typeof(turf_open_floor_iron)));
                }
            }
            foreach (obj_item item in new[] { body.get_active_held_item() as obj_item, body.get_inactive_held_item() as obj_item })
                if (item != null)
                    qdel(item);
            Waiting.NoSleep(body.forceMove(locate(X, Y, z)));
            var machine = Dm.@new<obj_machinery_vending_cigarette>(locate(X - 1, Y, z));
            machine.machine_stat = 0; // powered, as on the station
            return (Dm.@new<obj_item_gun_ballistic_revolver_russian>(locate(X + 1, Y, z)), (obj_machinery_vending)machine);
        });
        w.Run(Second);
        int runtimes = w.World.RuntimeErrorCount;
        var hints = new List<ContextHintsMessage>();
        alice.Client.ContextHintsReceived += hints.Add;
        alice.Client.ContextHintsReceived += alice.Session.HintsArrived;
        ContextHintsMessage Look(ClickTarget target)
        {
            alice.Session.Rehover();
            Assert.True(alice.Session.Hover(new ClickTarget(TargetKind.Turf, 0, X, Y - 1, z, 16, 16), w.Now));
            w.Run(4);
            int before = hints.Count;
            Assert.True(alice.Session.Hover(target, w.Now));
            w.Run(4);
            Assert.True(hints.Count > before, "the server answered the look");
            return hints.Last(h => KeyChips.AnswerFor(h, target) != null);
        }
        ClickTarget On(atom thing) => new(TargetKind.Entity, In(w, () => thing.dm_id), 0, 0, 0, 16, 16);
        static void NoClickNames(ContextHintsMessage m)
        {
            foreach (HintMode mode in new[] { HintMode.Basic, HintMode.All })
                Assert.DoesNotContain(Lines(m, mode), l => l.StartsWith("Hold ") || l.EndsWith(" click") || l.EndsWith("-click"));
        }


        // the Russian revolver on the floor: Pick up on the left click; its Alt click is "Spin chamber" (DV764) on its key in every mode; the trigger
        // pause works only held, so off the hands its Alt+right click is no entry
        ContextHintsMessage floor = Look(On(russian));
        NoClickNames(floor);
        Assert.Equal(new[] { "LMB Pick up", "Alt+E Spin chamber" }, Lines(floor, HintMode.Basic));
        Assert.Equal(new[] { "LMB Pick up", "Alt+E Spin chamber", "Ctrl+LMB Pull", "Shift+LMB Examine" }, Lines(floor, HintMode.All));
        // Classic is upstream's: no Pick up; the wheel keeps upstream's entries labelled by the click, the left click's too
        Assert.DoesNotContain(Lines(floor, HintMode.Classic), l => l.EndsWith(" Pick up"));
        Assert.Contains("Alt+E Spin chamber", Lines(floor, HintMode.Classic));
        ContextHintsMessage floorUpstream = Upstream(floor);
        Assert.True(Entry(floorUpstream, "Left click") && !Entry(floorUpstream, "Alt-click") && !Entry(floorUpstream, "Alt+right click"), string.Join(" | ", floorUpstream.Hints));
        // the wheel: Basic and All offer Pick up and not its click's own label beside it, and the Alt click by its written name; Classic offers
        // upstream's Left click and no Pick up
        foreach (HintMode mode in new[] { HintMode.Basic, HintMode.All })
        {
            string[] wheel = Wheel(floor, mode);
            Assert.True(wheel.Contains("Pick up") && !wheel.Contains("Left click") && wheel.Contains("Spin chamber") && !wheel.Contains("Alt-click"), $"{mode}: {string.Join(" | ", wheel)}");
        }
        string[] classicWheel = Wheel(floor, HintMode.Classic);
        Assert.True(classicWheel.Contains("Left click") && !classicWheel.Contains("Pick up"), string.Join(" | ", classicWheel));
        long spun = In(w, () => (long)Dm.num(russian.recent_spin));
        Assert.True(alice.Session.Click(On(russian), ClickButton.Left, ClickModifiers.Alt));
        w.Run(Second);
        Assert.True(In(w, () => Dm.num(russian.recent_spin)) > spun, "the Alt click named Spin chamber spun the chamber");

        // the vending machine: the empty hand's click is "Browse" (DV764) on its key in every mode, and it opens the vend window
        ContextHintsMessage shop = Look(On(vendor));
        NoClickNames(shop);
        foreach (HintMode mode in new[] { HintMode.Basic, HintMode.All, HintMode.Classic })
            Assert.Contains("LMB Browse", Lines(shop, mode));
        Assert.True(alice.Session.Click(On(vendor), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        Assert.Contains(alice.Session.Replica.UiWindows.Values, v => v.Interface == "Vending");

        // a pistol in the other hand, this one empty: on the HUD the left click is "Eject magazine" (DV764) in All and Classic, and it ejects
        var pistol = In(w, () =>
        {
            qdel(russian);
            var gun = Dm.@new<obj_item_gun_ballistic_automatic_pistol>(body.loc);
            Assert.True(Dm.truthy(Waiting.NoSleep(body.put_in_inactive_hand(gun))));
            return gun;
        });
        w.Run(Second);
        Assert.NotNull(In(w, () => pistol.magazine));
        ContextHintsMessage side = Look(InventoryRules.MenuTarget(In(w, () => pistol.dm_id)));
        NoClickNames(side);
        Assert.Contains("LMB Eject magazine", Lines(side, HintMode.All));
        Assert.Contains("LMB Eject magazine", Lines(side, HintMode.Classic));
        Assert.True(alice.Session.Click(InventoryRules.MenuTarget(In(w, () => pistol.dm_id)), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        Assert.Null(In(w, () => pistol.magazine));
        Assert.Equal(runtimes, w.World.RuntimeErrorCount);
    }
}