using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;
using Trial = GameServer.Core.World.Poe2ChaosTrial;

namespace GameServer.Core.Tests;

public partial class ChaosTrialTests
{
    [Fact]
    public void A_lethal_bypass_fails_Chaos_before_retaliation_can_clear_the_wave()
    {
        var s = Enter(challenges: true, shield: 100, bypass: 80);
        Choose(s, "2", .1);
        s.CombatRules = true;
        _ = s.BossHitPlayer(0, _ => true, (100, 100), .2).ToList();
        Assert.Equal((0, 80), (s.PlayerLife, s.PlayerEnergyShield));
        CheckFailure(s);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chaos_uses_life_loss_after_mana_or_nightguard_and_still_fails_on_death(bool nightguard)
    {
        var s = Enter(challenges: true);
        Choose(s, "2", .1);
        s.CombatRules = true;
        s.BonusPlayerStats[nightguard ? Poe2PassiveStats.EmbraceTheNight : Poe2PassiveStats.MindOverMatter] = 1;
        _ = s.BossHitPlayer(0, _ => true, (90, 90), .2).ToList();
        Assert.True(s.PlayerLife > 0);
        if (nightguard) Assert.True(s.NightguardReserved(.2) > 0);
        else Assert.Equal(0, s.PlayerMana);
        Assert.Contains(Trial.Running, s.QuestFlags);
        _ = s.BossHitPlayer(0, _ => true, (500, 500), .4).ToList();
        Assert.Equal(0, s.PlayerLife);
        CheckFailure(s);
    }
}

public partial class SekhemasRelicTests
{
    private static void ApplyTrialGround(Session s, int damage, double now)
    {
        var messages = typeof(Session).GetMethod("GroundDamagePlayer", Private)!
            .Invoke(s, [damage, now, false, 0, 0d, "trial test"]);
        _ = ((IEnumerable<byte[]>)messages!).ToList();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lethal_bypass_ends_Sekhemas_with_shield_remaining(bool overTime)
    {
        var s = Enter(shield: 100, bypass: 10);
        s.CombatRules = true;
        Set(s, "_playerLife", 10);
        if (overTime) ApplyTrialGround(s, 100, 1);
        else Hit(s, 100);
        Assert.Equal((0, 10, 0), (s.PlayerLife, s.PlayerEnergyShield, s.SekhemasHonour));
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
    }

    [Fact]
    public void Losing_a_bonus_shield_on_failure_consumes_only_the_absorbed_share()
    {
        var s = Enter(shield: 100, bypass: 80);
        Assert.True(s.GrantSekhemasEffect(88));
        Assert.True(s.GrantSekhemasEffect(42));
        s.CombatRules = true;
        Hit(s, 100);
        Assert.Equal((120, 100, 0), (s.PlayerLife, s.PlayerEnergyShield, s.SekhemasHonour));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Sekhemas_applies_honour_but_does_not_fail_on_damage_that_mana_or_nightguard_absorbs(
        bool ground, bool nightguard)
    {
        var s = Enter();
        s.CombatRules = true;
        s.BonusPlayerStats[nightguard ? Poe2PassiveStats.EmbraceTheNight : Poe2PassiveStats.MindOverMatter] = 1;
        Set(s, "_playerLife", 10);
        int honour = s.SekhemasHonour;
        void Damage(int damage, double now)
        {
            if (!ground) { Hit(s, damage, now: now); return; }
            ApplyTrialGround(s, damage, now);
        }
        Damage(25, 1);
        Assert.Equal(10, s.PlayerLife);
        Assert.InRange(s.SekhemasHonour, 1, honour - 1);
        Damage(500, 2);
        Assert.Equal((0, 0), (s.PlayerLife, s.SekhemasHonour));
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
    }
}
