using Anomaly.Client.Shared;
using Anomaly.Client.Shared.Icons;
using Anomaly.Protocol;
using Anomaly.Server.Tests.Client.Interaction;

namespace Anomaly.Server.Tests.Client.Play;

/// <summary>DV832: the pick behind a floor puddle (WorldPicker.PickBehind) finds the cable or the floor under it; only the puddle's type path asks for it.</summary>
public class ClickBehindTests
{
    private const long Puddle = 40, Cable = 30;

    private static PickShape Flat(long id, double up)
        => PickShape.FlatPicture(id, PickSurface.StaticProp, 5, 5, 1, PickFixture.CentreOf(5), PickFixture.CentreOf(5), up, SpriteRect.OfFlat(32, 32, 0, 0), Raster.Solid(32, 32, 0xFFFFFFFF), 0, 0);

    // From the eye over tile (3, 5), down at the middle of tile (5, 5)
    private static PickRay Down => PickFixture.RayTo(3, 5, PickFixture.CentreOf(5), PickFixture.CentreOf(5), 0);

    [Fact]
    public void BehindAPuddleOverACableThePickFindsTheCable()
    {
        var world = new PickFixture { Width = 10, Height = 10 };
        world.AddStatic(Flat(Cable, 0.01));
        world.AddStatic(Flat(Puddle, 0.02));
        var picker = new WorldPicker(world);
        Assert.Equal(Puddle, picker.Pick(Down, exclude: 1).Id);
        PickHit behind = picker.PickBehind(Down, exclude: 1, skip: Puddle);
        Assert.Equal((TargetKind.Entity, Cable), (behind.Kind, behind.Id));
    }

    [Fact]
    public void BehindAPuddleOnBareFloorThePickFindsTheTurf()
    {
        var world = new PickFixture { Width = 10, Height = 10 };
        world.AddStatic(Flat(Puddle, 0.02));
        PickHit behind = new WorldPicker(world).PickBehind(Down, exclude: 1, skip: Puddle);
        Assert.Equal((TargetKind.Turf, 5, 5, 1), (behind.Kind, behind.X, behind.Y, behind.Z));
    }

    [Theory]
    [InlineData("/obj/effect/decal/cleanable/mixed_spill", true)]
    [InlineData("/obj/effect/decal/cleanable/powder_pile", true)]
    [InlineData("/obj/effect/decal/cleanable", false)]
    [InlineData("/obj/effect/decal/cleanable/blood", false)]
    [InlineData("/obj/effect/decal/cleanable/mixed_spill/other", false)]
    [InlineData(null, false)]
    public void OnlyThePuddleAndPilePathsPassTools(string path, bool passes) => Assert.Equal(passes, ClickBehind.PassesTools(path));
}
