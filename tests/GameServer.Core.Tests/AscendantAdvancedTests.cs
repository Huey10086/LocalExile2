using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public partial class AscendantGrantTests
{
    static SkillCastPoe2 Strike(double now, bool spell = false) =>
        new(1, "test", new(1, 0, 0), null, 1, new(1, "Test", 0, "test", "Test",
            Types: spell ? ["Spell"] : ["Attack", "Melee", "Strike"]), null, [], spell ? null : new(1, 3, 700, 10),
            0, null, 0, (200, 200), (3, 0), now, now, .1);
    static int StrikeDamage(InstanceSessionPoe2 s, DamageType type, double now, int value = 100, bool spell = false, bool crit = false)
    {
        int before = s.MonsterLife(0);
        s.HitMonster(Strike(now, spell), 0, value, now, typedHit: DamagePoe2.Of(type, value), critical: crit);
        return before - s.MonsterLife(0);
    }
    [LocalGrantFact]
    public void Demon_form_ramps_drain_and_spell_damage_only_then_stops_on_toggle()
    {
        var s = Local(1, 1, 64379, 25239);
        Assert.NotEmpty(s.Handle(Use(604), 1));
        s.Tick(2);
        s.Tick(5.1);
        Assert.True(s.PlayerLife < 1000);
        Assert.True(StrikeDamage(s, DamageType.Fire, 5.2, spell: true) > 100);
        Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 5.3));
        Assert.NotEmpty(s.Handle(Use(604), 6));
        s.Tick(7);
        int life = s.PlayerLife;
        s.Tick(10);
        Assert.Equal(life, s.PlayerLife);
        Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 10.1, spell: true));
    }
    [LocalGrantFact]
    public void Blood_boil_needs_an_interval_and_goes_away_on_refund()
    {
        var s = Local(8, 3, 11776, 37046);
        s.Tick(1);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, 1.1));
        s.Tick(3.1);
        Assert.Equal(115, StrikeDamage(s, DamageType.Physical, 3.2));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{37046:X4}00"), 4);
        Assert.Equal(0, s.ActiveAscendantGrants);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, 4.1));
    }
    [LocalGrantFact]
    public void Dominate_delays_chaos_penalty_then_reanimates_a_normal_target_once()
    {
        var s = Local(1, 2, 8415, 47442, 65518);
        Assert.NotEmpty(s.Handle(Use(1391), 1));
        s.Tick(2);
        Assert.Equal(100, StrikeDamage(s, DamageType.Chaos, 2.01));
        s.Tick(4);
        Assert.Equal(135, StrikeDamage(s, DamageType.Chaos, 4.1));
        Assert.Equal(100, StrikeDamage(s, DamageType.Cold, 4.2));
        StrikeDamage(s, DamageType.Physical, 4.3, 6000);
        s.Tick(4.5);
        Assert.Single(s.MinionIds);
        s.Tick(21);
        Assert.Empty(s.MinionIds);
    }
    [LocalGrantFact]
    public void Expression_requires_attack_crit_and_spends_once_not_per_secondary_hit()
    {
        var s = Local(10, 2, 44357, 63713, 57181, 52448);
        StrikeDamage(s, DamageType.Physical, 1, spell: true, crit: true);
        StrikeDamage(s, DamageType.Physical, 1.1);
        Assert.Equal(500, s.PlayerMana);
        StrikeDamage(s, DamageType.Physical, 1.2, crit: true);
        Assert.Equal(497, s.PlayerMana);
    }
    [LocalGrantFact]
    public void Apocalypse_needs_elemental_glory_and_rejects_a_second_cast()
    {
        var s = Local(11, 2, 28022, 62523, 26063, 28745);
        for (int j = 0; j < 100; j++) StrikeDamage(s, DamageType.Physical, .01 * j, 1);
        Assert.Empty(s.Handle(Use(1132), 1));
        for (int j = 0; j < 100; j++) StrikeDamage(s, DamageType.Lightning, 2 + .01 * j, 1);
        Assert.NotEmpty(s.Handle(Use(1132), 4));
        int before = s.MonsterLife(0);
        for (int j = 1; j < 80; j++) s.Tick(4 + .1 * j);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Empty(s.Handle(Use(1132), 12.1));
    }
    [LocalGrantFact]
    public void Archon_requires_chaos_and_does_not_scale_lightning()
    {
        var s = Local(10, 3, 24475, 59759, 60251, 34567);
        Assert.Empty(s.Handle(Use(1170), 1));
        for (int j = 0; j < 100; j++) StrikeDamage(s, DamageType.Chaos, 2 + .01 * j, 1);
        Assert.NotEmpty(s.Handle(Use(1170), 4));
        s.Tick(5);
        Assert.Equal(120, StrikeDamage(s, DamageType.Physical, 5.2));
        Assert.Equal(100, StrikeDamage(s, DamageType.Lightning, 5.3));
        s.Tick(20);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, 20.1));
    }
    [LocalGrantFact]
    public void Uncharged_unlinked_and_automatic_skills_cannot_be_forced_by_id()
    {
        foreach (var (s, row) in new[] {
            (Local(1, 2, 8415, 59342, 23416, 48551, 52703), 163), (Local(10, 2, 17268, 7621, 55611, 64031), 578),
            (Local(10, 1, 36643, 1739), 613), (Local(8, 1, 60662, 7979), 1020), (Local(6, 3, 5386, 22541), 624),
            (Local(2, 1, 39723, 5817), 616), (Local(2, 1, 49165, 59913), 623) })
        {
            Assert.True(s.ActiveAscendantGrants > 0);
            Assert.Empty(s.Handle(Use(row), 1));
            Assert.Equal(500, s.PlayerMana);
            s.Tick(2);
            Assert.Equal(5000, s.MonsterLife(0));
        }
    }
    [LocalGrantFact]
    public void Moment_hits_and_the_breach_only_releases_flames_after_its_interval()
    {
        var s = Local(11, 1, 56505, 4197);
        Assert.NotEmpty(s.Handle(Use(598), 1));
        s.Tick(2);
        Assert.InRange(5000 - s.MonsterLife(0), 1, 2);
        var breach = Local(10, 3, 1347, 50098);
        breach.Tick(1);
        Assert.Equal(100, StrikeDamage(breach, DamageType.Physical, 1.1));
        for (int j = 2; j < 60; j++) breach.Tick(j);
        Assert.True(breach.PlayerLife > 0);
    }
}
