using Anomaly.Core.DmShim;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Defines;

[assembly: DmPortType(typeof(Anomaly.Core.Tg.obj_structure_stairs_landing))]

namespace Anomaly.Core.Tg;

// DEVIATION(DV823): the flat stair piece, the port's own, with no tg counterpart. It is tg's stairs that never lift anyone: drawn flat, it carries a
// flight on at its own height (StairFlight on the client, FlightChain here). In a straight flight it faces the flight's way and tg's chain test goes on
// through it as through any stairs of that dir (stairs.dm:364-366); for a turn, the marked test in obj_structure_stairs.isTerminator (DV824).
[DmPath("/obj/structure/stairs/landing")]
public partial class obj_structure_stairs_landing : obj_structure_stairs
{
    public obj_structure_stairs_landing()
    {
        name = "landing";
        icon_state = "landing";
        has_merged_sprites = 0;
    }

    public override object isTerminator() => FALSE;
}
