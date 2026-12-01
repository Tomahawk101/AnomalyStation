using Anomaly.Client.Shared;
using Anomaly.Client.Shared.World;
using Anomaly.Core.Tg;

namespace Anomaly.Server.Tests.Client.Play;

/// <summary>The server's copies of the client's drawing that an aimed shot is tested against (ShotGeometry) match the client's own.</summary>
public class ShotGeometryMirrorTests
{
    [Fact]
    public void TheLadderHatchOpeningIsTheClients()
    {
        Assert.Equal(WorldGeometry.HatchWest, ShotGeometry.HatchWest);
        Assert.Equal(WorldGeometry.HatchEast, ShotGeometry.HatchEast);
        Assert.Equal(WorldGeometry.HatchSouth, ShotGeometry.HatchSouth);
        Assert.Equal(WorldGeometry.HatchNorth, ShotGeometry.HatchNorth);
    }

    [Theory]
    [InlineData(1, 0f, -0.5f)]
    [InlineData(1, 0.3f, 0.2f)]
    [InlineData(2, 0f, 0.25f)]
    [InlineData(4, 0.4f, -0.1f)]
    [InlineData(8, -0.2f, 0.4f)]
    [InlineData(4, 0.9f, 0f)]
    public void TheStairsFlightRisesAsTheClientDrawsIt(byte dir, float east, float north)
        => Assert.Equal(StairRamp.Progress(dir, 5 + east, 5 + north, 5, 5), ShotGeometry.FlightProgress(dir, east, north), 4);

    // DV822: the server's copy of the client's flight (FlightChain) gives the same height at sample points on every piece of S3, S6 and S10
    [Fact]
    public void TheServersCopyMatchesTheClient()
    {
        var layouts = new[]
        {
            new[] { (11, 7, StairPiece.Slope, (byte)1), (11, 8, StairPiece.Flat, (byte)4), (12, 8, StairPiece.Flat, (byte)2), (12, 7, StairPiece.Slope, (byte)2) },
            new[] { (23, 7, StairPiece.Slope, (byte)1), (23, 8, StairPiece.Slope, (byte)1), (23, 9, StairPiece.Flat, (byte)1), (23, 10, StairPiece.Slope, (byte)1) },
            new[] { (36, 7, StairPiece.Slope, (byte)1), (36, 8, StairPiece.Slope, (byte)1), (36, 9, StairPiece.Flat, (byte)4), (37, 9, StairPiece.Flat, (byte)2), (37, 8, StairPiece.Slope, (byte)2), (37, 7, StairPiece.Slope, (byte)2) },
        };
        foreach (var layout in layouts)
        {
            StairFlight.PieceAt client = StairFlightTests.Pieces(layout);
            (int, int) Server(int x, int y) => client(x, y) is var p ? ((int)p.Piece, p.Dir) : default;
            foreach ((int x, int y, _, _) in layout)
                foreach ((float e, float n) in new[] { (0f, 0f), (0.3f, -0.4f), (-0.45f, 0.45f), (0.5f, 0.5f) })
                {
                    Assert.True(FlightChain.TryHeight(x, y, e, n, 3.75, Server, out double server));
                    Assert.Equal(StairFlightTests.HeightAt(client, x, y, 3.75f, e, n), (float)server, 4);
                }
        }
    }
}
