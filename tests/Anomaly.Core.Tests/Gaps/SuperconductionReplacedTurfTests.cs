using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.Tg;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// tg's super_conduct (LINDA_turf_tile.dm:618) when the neighbour it heats melts: a BYOND turf reference names its cell, so the
/// turf that replaced the neighbour is what joins SSair.active_super_conductivity. A wall at 5,000 K beside a plasma wall, the one
/// tg wall that conducts heat (mineral_walls.dm:153; a plain wall's thermal_conductivity is 0, walls.dm:10). With a heat
/// capacity of 1 the plasma wall melts on its first exposure.
/// </summary>
public class SuperconductionReplacedTurfTests
{
    private readonly ITestOutputHelper _output;

    public SuperconductionReplacedTurfTests(ITestOutputHelper output) => _output = output;

    private static (TgToyRoom Room, turf Neighbour) Walls(bool melts)
    {
        var r = TgToyRoom.Boot(7, 5, seed: 618);
        var neighbour = r.In(() =>
        {
            var source = (turf)Waiting.NoSleep(locate(3, 3, 1).ChangeTurf(typeof(turf_closed_wall)));
            var n = (turf)Waiting.NoSleep(locate(4, 3, 1).ChangeTurf(typeof(turf_closed_wall_mineral_plasma)));
            source.temperature = 5000;
            if (melts)
            {
                // atmos_expose marks it at any temperature >= 1 K and raises max_fire_temperature_sustained to about 100.25 K, so
                // burn_turf's chance_of_deletion (LINDA_turf_tile.dm:141) is about 802: prob() is certain.
                n.heat_capacity = 1;
                n.max_fire_temperature_sustained = 100;
            }
            SSair.active_super_conductivity = Dm.list(source);
            return n;
        });
        return (r, neighbour);
    }

    /// <summary>One whole process_super_conductivity pass, resumed after each MC_TICK_CHECK pause until its run is empty.</summary>
    private static void Pass(TgToyRoom r) => r.In(() =>
    {
        Waiting.NoSleep(SSair.process_super_conductivity());
        while (Dm.truthy(SSair.currentrun?.len))
            Waiting.NoSleep(SSair.process_super_conductivity(resumed: 1));
    });

    private static turf[] Listed() => Dm.each<turf>(SSair.active_super_conductivity).ToArray();

    private static string Describe(IEnumerable<turf> turfs) =>
        string.Join(", ", turfs.Select(t => $"{DmTypes.PathOf(t.GetType())}{(t.dm_replaced_by != null ? " (replaced)" : "")}"));

    [Fact]
    public void S1_a_melted_neighbour_leaves_no_replaced_turf_in_the_list()
    {
        var (r, neighbour) = Walls(melts: true);
        Pass(r);
        r.In(() =>
        {
            _output.WriteLine($"cell 4,3: {DmTypes.PathOf(locate(4, 3, 1).GetType())}; listed: {Describe(Listed())}");
            Assert.NotSame(neighbour, locate(4, 3, 1));
            Assert.DoesNotContain(Listed(), t => t.dm_replaced_by != null);
        });
    }

    [Fact]
    public void S2_a_second_pass_after_the_melt_does_not_throw()
    {
        var (r, _) = Walls(melts: true);
        Pass(r);
        Pass(r);
        Assert.True(r.Runtimes.Count == 0, string.Join("\n", r.RuntimeText));
    }

    [Fact]
    public void S3_the_turf_now_at_the_cell_is_listed_if_tg_would_list_it()
    {
        var (r, _) = Walls(melts: true);
        Pass(r);
        r.In(() =>
        {
            var now = locate(4, 3, 1);
            bool listed = Listed().Contains(now);
            // tg's own test (consider_superconductivity, LINDA_turf_tile.dm:654-667): conductivity, then temperature (and air).
            bool accepted = Dm.truthy(now.consider_superconductivity());
            _output.WriteLine($"cell 4,3 now {DmTypes.PathOf(now.GetType())}: thermal_conductivity {now.thermal_conductivity}, listed {listed}, consider_superconductivity {accepted}");
            Assert.Equal(accepted, listed);
        });
    }

    [Fact]
    public void S4_a_neighbour_that_does_not_melt_is_listed_as_itself()
    {
        var (r, neighbour) = Walls(melts: false);
        Pass(r);
        r.In(() =>
        {
            _output.WriteLine($"neighbour at {neighbour.temperature} K; listed: {Describe(Listed())}");
            Assert.Same(neighbour, locate(4, 3, 1));
            Assert.Contains(neighbour, Listed());
        });
        Assert.True(r.Runtimes.Count == 0, string.Join("\n", r.RuntimeText));
    }
}
