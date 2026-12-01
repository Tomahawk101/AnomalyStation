using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV845 through a real server on MetaStation's Lavaland level: a player outside sets an open beaker down and starts tg's blood
/// rain with the dev command <c>weather blood Z</c> (tg's Run Weather). The storm's 5 u holder never drains, its hits leave
/// splatters across the level (before DV845 the first splatter emptied the holder and nothing more landed), and the beaker fills
/// by 5 u for each hit.
/// </summary>
public class UrcWeatherGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static bool Clear(turf t) => t is turf_open_misc_asteroid_basalt && t.loc is area_lavaland_surface_outdoors
        && !Dm.each_cast<atom>(t.contents).Any(a => Dm.truthy(a.density));

    /// <summary>The nearest open basalt outdoors to <paramref name="from"/> whose eight neighbours are open basalt outdoors too.</summary>
    private static turf Outside(turf from)
    {
        for (int r = 1; r <= 30; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || locate(from.x + dx, from.y + dy, from.z) is not turf t || !Clear(t))
                        continue;
                    if (Enumerable.Range(-1, 3).All(i => Enumerable.Range(-1, 3).All(j => locate(t.x + i, t.y + j, t.z) is turf n && Clear(n))))
                        return t;
                }
        return null;
    }

    private static int Splatters(float z) => Dm.each<obj_effect_decal_cleanable_blood>().Count(s => s is not obj_effect_decal_cleanable_blood_gibs
        && Dm.num(s.z) == z && (s.bloodiness - s.dm_unbacked) * BLOOD_TO_UNITS_MULTIPLIER > 0);

    [MetaServerFact]
    public void A_blood_rain_never_runs_dry_and_fills_an_open_beaker_5_u_a_hit()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 845, TimeoutSteps = 200000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder(), noInterest: true), strict: false);
        var p = w.Join("Shaft Miner");
        mob_living_carbon_human me;
        obj_item_reagent_containers_cup_beaker beaker;
        float z;
        int runtimes;
        using (w.World.Enter())
        {
            var dock = (obj_docking_port_stationary)SSshuttle.getDock("mining_away");
            z = dock.z;
            var spot = Outside(get_turf(dock));
            Assert.NotNull(spot);
            output.WriteLine($"Lavaland z {z}; the player outside at {spot.x},{spot.y} ({spot.loc})");
            me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(spot));
            Waiting.NoSleep(me.drop_all_held_items());
            beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(spot);
            Waiting.NoSleep(me.put_in_active_hand(beaker));
            runtimes = w.World.RuntimeErrorCount;
        }
        w.Run(Second);
        p.Session.Keybinding(KeybindingCode.DropItem); // the beaker set down, open, on the basalt
        w.Run(Second / 2);
        using (w.World.Enter())
        {
            Assert.Same(me.loc, beaker.loc);
            Assert.True(Dm.truthy(beaker.is_open_container()));
        }
        p.Session.DevCommand($"weather blood {z}");
        w.Run(Second);

        datum_weather storm;
        using (w.World.Enter())
        {
            storm = SSweather.get_weather_by_type(typeof(datum_weather_particle_rain_storm_blood)) as datum_weather;
            Assert.NotNull(storm);
            output.WriteLine($"the storm: {storm.name}, stage {storm.stage}, {storm.impacted_areas.len} areas, {storm.weather_turfs_per_tick} turfs a tick");
        }
        var held = new List<float>();
        var fills = new List<float>();
        float last = 0;
        int main = 0, splatters = 0;
        for (int tick = 0; tick < 240 * Second && (fills.Count < 2 || main < 30 * Second); tick++)
        {
            w.Run(1);
            using (w.World.Enter())
            {
                if (Dm.num(storm.stage) != MAIN_STAGE)
                    continue;
                main++;
                float now = ((datum_reagents)beaker.reagents).total_volume;
                if (now != last)
                    fills.Add(now - last);
                last = now;
                if (main % Second == 0)
                    held.Add(((datum_reagents)storm.weather_reagent_holder.reagents).total_volume);
            }
        }
        using (w.World.Enter())
        {
            splatters = Splatters(z);
            output.WriteLine($"{main / Second} s of rain: holder {string.Join(", ", held.Distinct().Select(v => v.ToString("0.00")))}; "
                + $"{splatters} splatters with units on the level; beaker {last:0.00} u from {fills.Count} hits ({string.Join(", ", fills.Select(v => v.ToString("+0.00")))})");
            Assert.True(main > 0, "the rain reached its main stage");
            Assert.All(held, v => Assert.Equal(5, v, 0.001f));
            Assert.True(splatters >= 10, "the rain kept landing after its first splatter");
            Assert.NotEmpty(fills);
            Assert.All(fills, v => Assert.Equal(5, v, 0.01f));
            Assert.Equal(5 * fills.Count, last, 0.01f);
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
