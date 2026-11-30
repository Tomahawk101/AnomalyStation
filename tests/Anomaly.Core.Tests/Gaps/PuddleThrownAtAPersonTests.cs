using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV798: a container thrown at a person. tg's impact splash exposes the person by touch, which adds a skin-penetrating
/// reagent to them (reagents.dm:137-140); the spill kept on the floor under them is only what they did not soak up, so the
/// person, the puddle and the container together hold what was thrown.
/// </summary>
public class PuddleThrownAtAPersonTests
{
    private readonly ITestOutputHelper _output;

    public PuddleThrownAtAPersonTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static turf_open_floor Iron(int x, int y) => (turf_open_floor)Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));

    // At purity 0.2, below naloxone's inverse_chem_val, tg adds what soaks in as its inverse (mob_life.dm:173), so the person
    // gains a reagent the beaker never held.
    [Theory]
    [InlineData(typeof(datum_reagent_medicine_naloxone), 1f, true)]
    [InlineData(typeof(datum_reagent_medicine_naloxone), 0.2f, true)]
    [InlineData(typeof(datum_reagent_water), 1f, false)]
    public void What_a_person_soaks_up_is_not_also_kept_on_the_floor(Type reagent, float purity, bool penetratesSkin)
    {
        var r = new AudioRoom(9, 5, seed: 7961);
        r.In(() =>
        {
            var floor = Iron(4, 3);
            var person = Dm.@new<mob_living_carbon_human_dummy>(floor);
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Iron(6, 3));
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, 30, added_purity: purity));

            Waiting.NoSleep(beaker.splash_reagents(person, null, was_thrown: TRUE));

            float inPerson = Holder(person).total_volume;
            float onFloor = Dm.num(Holder(FloorPuddle.On(floor)).get_reagent_amount(reagent));
            _output.WriteLine($"{reagent.Name} at purity {purity}: in the person {inPerson} u ({Holder(person).get_reagent_log_string()}), on the floor {onFloor} u");
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.Equal(30, inPerson + onFloor, 1);
            if (purity < 1)
                Assert.Equal(0, Dm.num(Holder(person).get_reagent_amount(reagent)), 2); // all of it became the inverse
            if (penetratesSkin)
                Assert.True(inPerson > 0 && onFloor < 30, "some soaked into the person and is not on the floor");
            else
                Assert.Equal(30, onFloor, 1);
        });
        r.AssertNoRuntimes();
    }
}
