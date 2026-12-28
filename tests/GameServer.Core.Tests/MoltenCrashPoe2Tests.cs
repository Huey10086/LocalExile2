using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Molten Crash: the leap.</summary>
public class MoltenCrashPoe2Tests
{
    const string Crash = "MoltenCrashPlayer";

    // As far as it is aimed, 60 cells at most, and 300 ms longer for each 60 cells to the aim.
    [Theory]
    [Trait("Confirms", Crash)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_leaps_where_it_aims_and_takes_longer_the_farther_it_goes(int level)
    {
        if (!Ready) return;
        (double Hit, double Free, int X) Leap(int x)
        {
            var s = Fight(Crash, level, [Still(200 + Math.Min(x, 60), 206)]);
            Run(s, 0.1, 1);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), x, 0), 1);
            s.Handle(Release, 1.02);
            double free = (double)typeof(GameServer.Core.Protocol.Instance.InstanceSessionPoe2).GetField("_attackFreeAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!, hit = double.NaN;
            for (double t = 1.03; t < 6; t += 0.01)
            {
                s.Tick(t);
                if (double.IsNaN(hit) && Lost(s, 0) > 0) hit = t;
            }
            return (hit, free, s.PlayerCellAt(6).X - 200);
        }
        var (near, middle, far, beyond) = (Leap(12), Leap(36), Leap(60), Leap(120));
        // The jump to the aimed cell is the action's; the clip goes on from where it lands (ClipMovesPoe2Tests).
        const int Clip = 4;
        Assert.Equal((12 + Clip, 36 + Clip, 60 + Clip, 60 + Clip), (near.X, middle.X, far.X, beyond.X));
        Assert.Equal(0.300 * (36 - 12) / 60, middle.Free - near.Free, 3);
        Assert.Equal(0.300 * (60 - 12) / 60, far.Free - near.Free, 3);
        Assert.Equal(0.300 * (120 - 12) / 60, beyond.Free - near.Free, 3);     // the way to the aimed cell, no limit (0x141d85fa0)
        Assert.True(near.Hit < far.Hit, $"{near} {far}");
    }
}
