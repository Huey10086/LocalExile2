using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Sacrifice: a living undead minion that revives is a corpse to the player's skills (InstanceSessionPoe2.MinionSkills.cs).</summary>
public class SacrificePoe2Tests : SpiritKitPoe2
{
    [Theory]
    [Trait("Confirms", "SacrificePlayer")]
    [InlineData(1, 8 / 0.41)]
    [InlineData(20, 8 / 0.6)]
    public void A_living_skeleton_is_a_corpse_and_revives_more_slowly(int level, double revives)
    {
        if (!Ready) return;
        int skeletons = 0;                                   // their own hits, without the gem: the most at one time
        foreach (bool on in new[] { false, true })
        {
            var s = Sacrifices(on ? level : null);
            int had = s.MinionsOf(Slot(0)).Count, life = s.MonsterLife(0), biggest = 0;
            s.Handle(PresetWorldPoe2.UseAt(Slot(2), 5, 0), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.05);
            double died = double.NaN, back = double.NaN;
            for (double t = 2.05; t < 40; t += 1 / 30.0)
            {
                s.Tick(t);
                biggest = Math.Max(biggest, life - s.MonsterLife(0));
                life = s.MonsterLife(0);
                int now = s.MinionsOf(Slot(0)).Count;
                if (double.IsNaN(died) && now < had) died = t;
                if (!double.IsNaN(died) && double.IsNaN(back) && now == had) back = t;
            }
            if (!on)
            {
                Assert.True(double.IsNaN(died));
                skeletons = biggest;
                continue;
            }
            Assert.True(biggest > 3 * skeletons, $"nothing exploded: {biggest} against {skeletons}");
            Assert.InRange(back - died, revives - 0.1, revives + 0.1);
        }
    }

    // The timer of a minion that monsters kill, the gem on or not.
    [Theory]
    [Trait("Confirms", "SacrificePlayer")]
    [InlineData(null, 8)]
    [InlineData(1, 8 / 0.41)]
    [InlineData(20, 8 / 0.6)]
    public void The_reviving_timer_is_longer_by_the_gems_amount(int? level, double seconds)
    {
        if (!Ready) return;
        var s = Sacrifices(level);
        int had = s.MinionsOf(Slot(0)).Count;
        Dies(s, 3);
        Run(s, 3, 3 + seconds - 0.1);
        Assert.Equal(had - 1, s.MinionsOf(Slot(0)).Count);
        Run(s, 3 + seconds - 0.1, 3 + seconds + 0.2);
        Assert.Equal(had, s.MinionsOf(Slot(0)).Count);
    }
}
