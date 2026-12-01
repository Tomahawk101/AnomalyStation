namespace Anomaly.Protocol;

// Version 102 (DV832; docs/ai/specs/protocol.md section 105): a click may end with what lies behind the floor puddle it hit, its Behind, carried
// in ActionMessage's Over fields after the click's aim:
//
//   [... click fields ...] [aim if bit 7] [target: Behind, an entity or a turf]
//
// A click without a Behind has no such bytes, so it is the bytes of version 101. A Behind that is a screen entry or a ceiling, or one on a
// throw, a put-down or a hover, is refused (BadValue).
//
// Also (DV820): MapGrid ends with the level spacing after the wall height.

public static partial class Codec
{
    // A click's Behind, written after its aim only when there is one.
    private static void WriteBehind(ref WireWriter w, in ActionMessage message)
    {
        if (message.OverKind == TargetKind.None)
        {
            if (message.OverTarget != 0 || message.OverX != 0 || message.OverY != 0 || message.OverZ != 0)
                throw Bad("a click's behind without a kind");
            return;
        }
        if (message.OverKind is not (TargetKind.Entity or TargetKind.Turf))
            throw Bad("a click's behind that is not an entity or a turf");
        WriteTarget(ref w, message.OverKind, message.OverTarget, message.OverX, message.OverY, message.OverZ, "a click's behind");
    }

    // The Behind that may end a click (none when the message ends after the aim).
    private static void ReadBehind(ref WireReader r, out TargetKind kind, out long target, out int x, out int y, out int z)
    {
        kind = TargetKind.None;
        target = 0;
        x = y = z = 0;
        if (r.End)
            return;
        ReadTarget(ref r, out kind, out target, out x, out y, out z, "a click's behind");
        if (kind is not (TargetKind.Entity or TargetKind.Turf))
            throw Bad("a click's behind that is not an entity or a turf");
    }

    // Version 102, the end of MapGrid after the wall height: [u16 the level spacing in millimetres, wall height..4000]
    private const long LevelSpacingBytes = 2;

    private static void WriteLevelSpacing(ref WireWriter w, MapGrid m)
    {
        if (m.LevelSpacingMillimetres < m.WallHeightMillimetres || m.LevelSpacingMillimetres > MapGrid.MaxWallHeightMillimetres)
            throw Bad("a MapGrid level spacing outside the wall height..4000 mm");
        w.WriteUInt16((ushort)m.LevelSpacingMillimetres);
    }

    private static void ReadLevelSpacing(ref WireReader r, MapGrid m)
    {
        int mm = r.ReadUInt16();
        if (mm < m.WallHeightMillimetres || mm > MapGrid.MaxWallHeightMillimetres)
            throw Bad("a MapGrid level spacing outside the wall height..4000 mm");
        m.LevelSpacingMillimetres = mm;
    }
}
