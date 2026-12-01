using Anomaly.Protocol;

namespace Anomaly.Server.Tests.Protocol;

/// <summary>Protocol version 102 (MessagesV102.cs, DV820): the level spacing after the wall height at the end of MapGrid.</summary>
public class ProtocolV102LevelSpacingTests
{
    private static MapGrid Map(int wall, int spacing)
    {
        MapGrid map = Msg.Map(2, 2, 1, new[] { "/turf/open/floor" }, new TurfRun(4, 0));
        (map.WallHeightMillimetres, map.LevelSpacingMillimetres) = (wall, spacing);
        return map;
    }

    [Theory]
    [InlineData(2250, 3000)]
    [InlineData(2250, 3750)]
    [InlineData(2500, 4000)]
    [InlineData(2000, 2000)]
    public void TheSpacingRoundTrips(int wall, int spacing)
    {
        Assert.True(Codec.TryDecode(Codec.Encode(Map(wall, spacing)), out MapGrid read, out ProtocolError error), error.ToString());
        Assert.Equal((wall, spacing), (read.WallHeightMillimetres, read.LevelSpacingMillimetres));
    }

    [Fact]
    public void ASpacingBelowTheWallHeightOrOverFourMetresIsRefused()
    {
        Assert.Throws<ProtocolException>(() => Codec.Encode(Map(2500, 2400)));
        Assert.Throws<ProtocolException>(() => Codec.Encode(Map(2500, 4001)));
        byte[] bytes = Codec.Encode(Map(2500, 3000));
        bytes[^3] = 0xC3; // 2499 = 0x09C3, under the wall height (the turf lights' count follows it)
        bytes[^2] = 0x09;
        Assert.False(Codec.TryDecode(bytes, out MapGrid _, out _));
    }

    [Theory]
    [InlineData(2250, 3000, "A")]
    [InlineData(2250, 3750, "C")]
    [InlineData(2500, 4000, "B")]
    [InlineData(2000, 2000, "off")]
    [InlineData(3000, 3000, "off")]
    public void BothSidesNameTheStoreyByItsHeights(int wall, int spacing, string name) => Assert.Equal(name, Storeys.NameOf(wall, spacing));

    [Fact]
    public void TheStartupLineSaysTheHeights()
    {
        Assert.Equal("storey A: room 2.25 m, level spacing 3 m", Storeys.Line("A", 2.25f, 3f));
        Assert.Equal("storey C: room 2.25 m, level spacing 3.75 m", Storeys.Line("C", 2.25f, 3.75f));
    }
}
