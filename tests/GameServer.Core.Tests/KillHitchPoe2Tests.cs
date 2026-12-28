using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>What a pack's death costs the server (PORTING-POE2.md, "The pause when a pack dies").</summary>
[Collection(SharedState.Name)]
public class KillHitchPoe2Tests
{
    // Measured by what it allocates, which does not depend on the PC or its load: 5 MB; 39 MB when each hit put the
    // calculators' names together and each death searched the item table. The beams strike at once here: with their own travel
    // time (Game_POE2_BEAM_TIME) the pack dies over some ten ticks, five at most in one.
    [Fact]
    public void Twenty_monsters_that_die_in_one_tick_do_not_each_build_the_players_tables()
    {
        if (!PresetWorldPoe2.Ready) return;
        var at = Enumerable.Range(0, 20).Select(k => (222 + k % 5 * 2, 197 + k / 5 * 2)).ToArray();
        (int Killed, long Bytes) worst = default;
        bool beamsTakeTime = InstanceSessionPoe2.BeamsTakeTime;
        InstanceSessionPoe2.BeamsTakeTime = false;
        try
        {
            for (int round = 0; round < 2; round++)   // the second without what is made once
            {
                var s = PresetWorldPoe2.InWorld(300, at);
                worst = default;
                s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Lightning Arrow"), s.MonsterId(0), at[0].Item1, at[0].Item2), 1);
                s.Handle([0x01, 0xbe, 0x00], 1);
                for (double t = 1; t < 2; t += 0.033)
                {
                    int alive = at.Where((_, i) => s.MonsterLife(i) > 0).Count();
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    s.Tick(t);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    int killed = alive - at.Where((_, i) => s.MonsterLife(i) > 0).Count();
                    if (killed > worst.Killed) worst = (killed, bytes);
                }
            }
        }
        finally { InstanceSessionPoe2.BeamsTakeTime = beamsTakeTime; }
        Assert.True(worst.Killed >= 15, $"{worst.Killed} died in one tick");
        Assert.True(worst.Bytes < 12_000_000, $"{worst.Bytes} bytes for {worst.Killed} deaths");
    }
}
