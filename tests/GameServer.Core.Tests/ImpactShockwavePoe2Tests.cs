namespace GameServer.Core.Tests;

// Impact Shockwave (InstanceSessionPoe2.ImpactShockwave.cs).
public class ImpactShockwavePoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Impact_Shockwave_strikes_the_others_round_a_heavily_stunned_enemy()
    {
        if (!HitSupports) return;
        // The struck monster stands at 205; one 12 cells from it, one 30.
        (int Struck, int Near, int Far) Blow(string? support, bool heavy)
        {
            var s = Armed("Mace Strike", support, others: [(205, 212), (205, 230)]);
            if (heavy) NearlyStunned(s);
            double hit = Strike(s, 0.5, 3);
            Assert.False(double.IsNaN(hit));
            Assert.Equal(heavy, s.MonsterHeavyStunned(0, hit + 0.05));
            int struck = Many - s.MonsterLife(0);
            for (double t = 3; t < 5; t += Frame) s.Tick(t);
            return (struck, Many - s.MonsterLife(1), Many - s.MonsterLife(2));
        }
        Assert.Equal((0, 0), (Blow(null, true).Near, Blow(null, true).Far));
        Assert.Equal((0, 0), (Blow("Impact Shockwave", false).Near, Blow("Impact Shockwave", false).Far));
        var with = Blow("Impact Shockwave", true);
        Assert.True(with.Struck > 0);
        Assert.Equal(1, with.Near / (double)with.Struck, 2);
        Assert.Equal(0, with.Far);
        SupportProof.Of("Impact Shockwave", "support_impact_shockwave_base_non_slam_aftershock_on_heavy_stun_radius");
    }

    // "Aftershocks caused this way cannot Stun": an enemy a breath from its heavy stun does not get it.
    [Fact]
    public void Impact_Shockwaves_aftershock_does_not_stun()
    {
        if (!HitSupports) return;
        var s = Armed("Mace Strike", "Impact Shockwave", others: [(205, 212)]);
        NearlyStunned(s);
        NearlyStunned(s, 1);
        Strike(s, 0.5, 3);
        bool stunned = false;
        for (double t = 3; t < 5; t += Frame) { s.Tick(t); stunned |= s.MonsterHeavyStunned(1, t); }
        Assert.True(s.MonsterLife(1) < Many);
        Assert.False(stunned);
    }
}
