using System.IO;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.Tg.Boot;
using Anomaly.Core.Tests.Tg.M3Maps.P2;
using Anomaly.Core.Tg;
using Xunit;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Tg.Storeys;

/// <summary>The storey prototype's test map (maps/map_jsons/proto_storeys.json, a private tool) boots whole: three linked levels and no runtimes.</summary>
public class ProtoStoreysMapTests
{
    private static string Folder()
    {
        string folder = MetaMaps.Folder();
        return folder != null && File.Exists(Path.Combine(folder, "map_jsons", "proto_storeys.json")) ? folder : null;
    }

    [Fact]
    public void TheTestMapLoads()
    {
        string folder = Folder();
        Assert.NotNull(folder);
        World world = TgTestWorld.Boot(out TgTestWorld.Log log, configure: w => MapSeam.Select(w, new MapSelection(folder, "proto_storeys")), compiledMap: TgWorld.CompiledMap, maxTicks: 200);
        using (world.Enter())
        {
            Assert.Empty(log.Runtimes);
            Assert.Equal("Proto Storeys", Dm.str(SSmapping.current_map.map_name));
            // the map's (1, 1) corner on its first level: the shell's south-west wall, wherever the loader put it
            int z0 = (int)Dm.num(((DmList)SSmapping.levels_by_trait(Defines.ZTRAIT_STATION))[1]);
            turf corner = null;
            for (int y = 1; corner == null && y <= Dm.num(Dm.world.maxy); y++)
                for (int x = 1; corner == null && x <= Dm.num(Dm.world.maxx); x++)
                    if (locate(x, y, z0) is turf_closed_wall wall)
                        corner = wall;
            Assert.NotNull(corner);
            int ox = (int)Dm.num(corner.x) - 1, oy = (int)Dm.num(corner.y) - 1;
            turf At(int x, int y, int z) => locate(ox + x, oy + y, z0 + z - 1) as turf;
            Assert.Equal(3, ((DmList)SSmapping.levels_by_trait(Defines.ZTRAIT_STATION)).len);
            Assert.IsType<turf_open_openspace>(At(21, 25, 2)); // the atrium
            Assert.Same(At(4, 4, 1), GET_TURF_BELOW(GET_TURF_ABOVE(At(4, 4, 1)) as turf)); // the levels are one stack
            Assert.NotEmpty(Dm.each<obj_structure_window_reinforced_fulltile>(At(9, 30, 2)));
            Assert.NotEmpty(Dm.each<obj_structure_flora_tree_pine>(At(21, 25, 1)));
        }
    }
}
