using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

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
}

public partial class SekhemasRelicTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lethal_bypass_ends_Sekhemas_with_shield_remaining(bool overTime)
    {
        var s = Enter(shield: 100, bypass: 10);
        s.CombatRules = true;
        Set(s, "_playerLife", 10);
        if (overTime) ApplyGround(s, 100, true);
        else Hit(s, 100);
        Assert.Equal((0, 10, 0), (s.PlayerLife, s.PlayerEnergyShield, s.SekhemasHonour));
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
    }

    [Fact]
    public void A_scripted_cost_keeps_shield_priority_and_does_not_advance_dot_fractions()
    {
        var s = Enter(shield: 100, bypass: 10);
        s.CombatRules = true;
        ApplyGround(s, 5, true);
        ApplyGround(s, 13, false);
        ApplyGround(s, 4, true);
        Assert.Equal((200, 78), (s.PlayerLife, s.PlayerEnergyShield));
        ApplyGround(s, 1, true);
        Assert.Equal((199, 78), (s.PlayerLife, s.PlayerEnergyShield));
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

    static void ApplyGround(Session s, int damage, bool overTime)
    {
        var messages = typeof(Session).GetMethod("GroundDamagePlayer", Private)!.Invoke(s, [damage, 1d, overTime, "test"]);
        _ = ((IEnumerable<byte[]>)messages!).ToList();
    }
}
