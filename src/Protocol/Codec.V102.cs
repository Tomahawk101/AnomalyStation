namespace Anomaly.Protocol;

public static partial class Codec
{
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
