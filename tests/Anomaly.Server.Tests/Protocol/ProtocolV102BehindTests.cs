using Anomaly.Protocol;
using Anomaly.Server;

namespace Anomaly.Server.Tests.Protocol;

/// <summary>
/// Protocol version 102 (DV832, Codec.V102.cs; docs/ai/specs/protocol.md section 105): a click may end with its Behind, what the client's pick
/// found behind the floor puddle it hit, in the Over fields. A click without one is the bytes of version 101; a Behind on any other kind but a
/// drop, or one that is a screen entry or a ceiling, is refused.
/// </summary>
public class ProtocolV102BehindTests
{
    private static readonly ShotAim Aim = new(800, 2048, 1300, 16384, -2000);

    private static ActionMessage Click(ShotAim? aim = null) => new(5, ActionKind.Click, 44, ClickButton.Left, ClickModifiers.None, null)
        { TargetKind = TargetKind.Entity, IconX = 16, IconY = 12, Aim = aim };

    private static void RoundTrips(ActionMessage message)
    {
        byte[] bytes = Codec.Encode(message);
        Assert.True(Codec.TryDecode(bytes, out ActionMessage back, out ProtocolError error), error.ToString());
        Assert.Equal(message, back);
        Assert.Equal(bytes, Codec.Encode(back));
    }

    [Fact]
    public void P1_AClickWithABehindTurfOrEntityRoundTrips()
    {
        var turf = Click() with { OverKind = TargetKind.Turf, OverX = 11, OverY = 10, OverZ = 1 };
        Assert.Equal(new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12, 2, 11, 10, 1 }, Codec.Encode(turf));
        RoundTrips(turf);
        var cable = Click() with { OverKind = TargetKind.Entity, OverTarget = 300 };
        Assert.Equal(new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12, 1, 0xAC, 0x02 }, Codec.Encode(cable));
        RoundTrips(cable);
        // after the camera's aim
        RoundTrips(Click(Aim) with { OverKind = TargetKind.Entity, OverTarget = 300 });
        RoundTrips(Click(Aim) with { OverKind = TargetKind.Turf, OverX = 255, OverY = 1, OverZ = 16 });
    }

    [Fact]
    public void P2_AClickWithoutABehindIsTheBytesOfVersion101()
    {
        Assert.Equal(new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12 }, Codec.Encode(Click()));
        RoundTrips(Click());
        RoundTrips(Click(Aim));
    }

    [Fact]
    public void P3_OverFieldsOnAHoverAKeybindingAThrowOrAPutDownAreRefused()
    {
        var hover = new ActionMessage(5, ActionKind.Hover, 44, ClickButton.None, ClickModifiers.None, null) { TargetKind = TargetKind.Entity, OverKind = TargetKind.Turf, OverX = 1, OverY = 1, OverZ = 1 };
        var key = new ActionMessage(5, ActionKind.Keybinding, 0, ClickButton.None, ClickModifiers.None, null) { Keybinding = KeybindingCode.SwapHands, OverKind = TargetKind.Entity, OverTarget = 3 };
        var thrown = new ActionMessage(5, ActionKind.Throw, 44, ClickButton.Left, ClickModifiers.None, null) { TargetKind = TargetKind.Entity, OverKind = TargetKind.Entity, OverTarget = 3 };
        foreach (ActionMessage message in new[] { hover, key, thrown, thrown with { Kind = ActionKind.PutDown }, Click() with { DragTime = 3 } })
            Assert.Throws<ProtocolException>(() => Codec.Encode(message));
        // a Behind that is a screen entry or a ceiling, or over fields without a kind
        Assert.Throws<ProtocolException>(() => Codec.Encode(Click() with { OverKind = TargetKind.Screen, OverTarget = 3 }));
        Assert.Throws<ProtocolException>(() => Codec.Encode(Click() with { OverKind = TargetKind.Ceiling, OverX = 1, OverY = 1, OverZ = 1 }));
        Assert.Throws<ProtocolException>(() => Codec.Encode(Click() with { OverTarget = 3 }));
        // the same on the wire: a trailing target after a hover, a throw, a screen or ceiling behind
        foreach (byte[] bytes in new[]
        {
            new byte[] { 10, 5, 7, 1, 44, 1, 3 },
            new byte[] { 10, 5, 24, 1, 44, 1, 0, 16, 12, 1, 3 },
            new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12, 3, 3 },
            new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12, 4, 1, 1, 1 },
            new byte[] { 10, 5, 4, 1, 44, 1, 0, 16, 12, 1, 3, 0 },
        })
            Assert.False(Codec.TryDecode(bytes, out ActionMessage _, out ProtocolError _), Convert.ToHexString(bytes));
    }

    // The host's own checks (ServerHost.ValidAction): a Behind on a click only, an entity or a turf in the map's range.
    [Theory]
    [InlineData(ActionKind.Click, TargetKind.Entity, true)]
    [InlineData(ActionKind.Click, TargetKind.Turf, true)]
    [InlineData(ActionKind.Click, TargetKind.Screen, false)]
    [InlineData(ActionKind.Click, TargetKind.Ceiling, false)]
    [InlineData(ActionKind.Throw, TargetKind.Entity, false)]
    [InlineData(ActionKind.Hover, TargetKind.Turf, false)]
    public void TheHostTakesABehindOnAClickOnly(ActionKind kind, TargetKind behind, bool taken)
    {
        bool cell = behind is TargetKind.Turf or TargetKind.Ceiling;
        ActionMessage action = new ActionMessage(5, kind, 44, kind == ActionKind.Hover ? ClickButton.None : ClickButton.Left, ClickModifiers.None, null)
            { TargetKind = TargetKind.Entity, OverKind = behind, OverTarget = cell ? 0 : 3, OverX = cell ? 3 : 0, OverY = cell ? 3 : 0, OverZ = cell ? 1 : 0 };
        object[] args = { action, null };
        Assert.Equal(taken, (bool)typeof(ServerHost).GetMethod("ValidAction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, args));
    }

    [Fact]
    public void P5_ACommandLogLineOfAClickWithABehindParsesBack()
    {
        var log = new CommandLog();
        var turf = new QueuedCommand(30, 1, 7, CommandKind.Action, Action: ActionKind.Click, Target: 44, Button: ClickButton.Left, TargetKind: TargetKind.Entity,
            IconX: 16, IconY: 12, OverKind: TargetKind.Turf, OverX: 11, OverY: 10, OverZ: 1);
        var cable = turf with { ApplyTick = 31, OverKind = TargetKind.Entity, OverTarget = 300, OverX = 0, OverY = 0, OverZ = 0, Aim = Aim };
        var plain = turf with { ApplyTick = 32, OverKind = TargetKind.None, OverX = 0, OverY = 0, OverZ = 0 };
        foreach (QueuedCommand command in new[] { turf, cable, plain })
            log.Add(command);
        CommandLog back = CommandLog.Parse(log.ToText(), out string error);
        Assert.Null(error);
        Assert.Equal(new[] { turf, cable, plain }, back.Commands);
    }
}
