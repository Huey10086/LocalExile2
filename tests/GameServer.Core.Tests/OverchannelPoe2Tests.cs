using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Overchannel (InstanceSessionPoe2.MovedDistance.cs), against the same fight without it.
public class OverchannelPoe2Tests : SkillSurveyKitPoe2
{
    // A channel held for some seconds beside the monster: its hits by the time since it began.
    static (List<(double After, int Damage)> Hits, double Now) Channelled(InstanceSessionPoe2 s, double seconds)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), 0.5);
        List<(double, int)> hits = [];
        int life = s.MonsterLife(0);
        double t = 0.5 + Frame;
        for (; t < 0.5 + seconds; t += Frame)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits.Add((t - 0.5, life - s.MonsterLife(0)));
            life = s.MonsterLife(0);
        }
        s.Handle(Release, t);
        for (double end = t + 1; t < end; t += Frame) s.Tick(t);
        return (hits, t);
    }

    [Fact]
    public void Overchannel_makes_the_channel_deal_more_after_a_second_and_a_half()
    {
        if (!HitSupports) return;
        double plain = Channelled(Armed("Cyclone", null), 1).Hits[0].Damage;
        var with = Channelled(Armed("Cyclone", "Overchannel"), 4).Hits;
        Assert.Contains(with, h => h.After < 1.45);
        Assert.Contains(with, h => h.After > 1.6);
        Assert.All(with, h => { if (Math.Abs(h.After - 1.5) > 0.05)
        {
            double due = h.After < 1.5 ? plain : plain * 1.15;      // to the whole point of damage
            Assert.InRange(h.Damage, Math.Floor(due), Math.Ceiling(due));
        } });
        SupportProof.Of("Overchannel", "support_overflowing_channel_become_prepared_after_X_ms_of_channel_time", "support_overflowing_channel_damage_+%_final");
    }

    // A freeze of 2 s after a tenth of a second: the channel is over for its supports too, and what goes on after it is another one.
    static (InstanceSessionPoe2 Session, double Thaw) FrozenChannel(string skill, string support, int frenzy = 0)
    {
        var s = Armed(skill, support);
        if (frenzy > 0) s.GainCharges(ChargeTypePoe2.Frenzy, frenzy, 0.45);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), 0.5);
        double t = 0.5 + Frame;
        for (; t < 0.6; t += Frame) s.Tick(t);
        WornStats.Call(s, "FreezePlayer", t);
        Assert.True(s.PlayerFrozen(t + 1.95) && !s.PlayerFrozen(t + 2.05));
        return (s, t + 2);
    }

    [Theory]
    [InlineData("Cyclone")]
    [InlineData("Flameblast")]
    public void A_channel_that_a_freeze_cut_gives_no_Overchannel(string skill)
    {
        if (!HitSupports) return;
        const string Buff = "overflowing_channel_support";
        var (s, thaw) = FrozenChannel(skill, "Overchannel");
        double t = thaw - 2;
        for (; t < thaw + 1.4; t += Frame)
        {
            s.Tick(t);
            Assert.False(s.HasBuff(s.PlayerId, Buff, t), $"{t - thaw} s after the thaw");
        }
        for (; t < thaw + 1.8; t += Frame) s.Tick(t);
        Assert.True(s.HasBuff(s.PlayerId, Buff, t));
    }

    [Theory]
    [InlineData("Cyclone")]
    [InlineData("Flameblast")]
    public void A_channel_that_goes_on_after_a_freeze_takes_a_charge_again(string skill)
    {
        if (!HitSupports) return;
        var (s, thaw) = FrozenChannel(skill, "Ferocity", frenzy: 3);
        double t = thaw - 2;
        for (; t < thaw - 0.05; t += Frame) s.Tick(t);
        Assert.Equal(2, s.Charges(ChargeTypePoe2.Frenzy, t));
        for (; t < thaw + 3; t += Frame) s.Tick(t);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, t));
    }

    [Theory]
    [InlineData("Bloodied Blade")]
    [InlineData("Engage")]
    [InlineData("Fireball")]
    public void The_next_skill_that_is_not_channelled_takes_the_Overchannel(string next)
    {
        if (!HitSupports) return;
        const string Buff = "overflowing_channel_support";
        int[] After(double channelled, string? support)
        {
            var s = Armed("Cyclone", support, second: next);
            double t = Channelled(s, channelled).Now;
            Assert.Equal(support is not null && channelled > 1.5, s.HasBuff(s.PlayerId, Buff, t));
            var damage = new int[2];
            for (int n = 0; n < 2; n++)
            {
                int life = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t);
                s.Handle(Release, t + 0.02);
                Assert.False(s.HasBuff(s.PlayerId, Buff, t + 0.02));
                for (double end = t + 4; t < end; t += Frame) s.Tick(t);
                damage[n] = life - s.MonsterLife(0);
                Assert.True(damage[n] > 0, $"{next} hit nothing ({n}, {channelled}, {support})");
            }
            return damage;
        }
        var plain = After(2.5, null);
        var with = After(2.5, "Overchannel");
        Assert.Equal(1.15, with[0] / (double)plain[0], 2);
        Assert.Equal(1.0, with[1] / (double)plain[1], 2);
        Assert.Equal(1.0, After(1, "Overchannel")[0] / (double)plain[0], 2);
    }
}
