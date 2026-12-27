using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using System.Reflection;
using System.Text.Json;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    [Fact]
    public void Natures_exchange_keeps_the_exact_child_level()
    {
        using var json = JsonDocument.Parse("""
            {"triggerDamage":{"TriggeredMorrigansInsightPlayer":{"20":{"min":106,"max":159,"guard":531}}}}
            """);
        var rows = Poe2Gems.ReadTriggers(json.RootElement);
        Assert.Equal(new Poe2Gems.TriggerDamage(0, 106, 159) { Guard = 531 }, rows[("TriggeredMorrigansInsightPlayer", 20)]);
        Assert.False(rows.ContainsKey(("TriggeredMorrigansInsightPlayer", 19)));
    }

    [Fact]
    public void Nature_exchange_consumes_freeze_and_grants_guard_and_retaliation_until_expiry()
    {
        var sup = Support(4990, new() { ["never_freeze"] = 1, ["consume_enemy_freeze_to_trigger_morrigan_ward"] = 1,
            ["support_morrigans_refuge_damage_+%_final_vs_frozen_enemies"] = 50 });
        var s = TwoSpells(Nova("cold", 400), Nova("physical"), sup, Target(life: 810), Target(208));
        Cast(s);
        Assert.True(s.IsMonsterFrozen(0, .9));
        Assert.Equal(0, s.SupportGuard(.9));
        SecondCast(s, 1);
        Assert.Equal(260, s.MonsterLife(0));
        Assert.Equal(9500, s.MonsterLife(1));
        Assert.False(s.IsMonsterFrozen(0, 1.9));
        Assert.Equal(16, s.SupportGuard(1.9));
        void Hit(double now)
        {
            var attack = new Poe2Monsters.Attack(10, 10, 2000, 7, 21391, 26777);
            var method = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", BindingFlags.NonPublic | BindingFlags.Instance);
            ((IEnumerable<byte[]>)method!.Invoke(s, [attack, now, 0])!).ToList();
        }
        Hit(2);
        Assert.Equal(500, s.PlayerLife);
        Assert.Equal(6, s.SupportGuard(2));
        Assert.InRange(s.MonsterLife(0), 255, 257);
        Hit(2.1);
        Assert.Equal(496, s.PlayerLife);
        Assert.Equal(0, s.SupportGuard(2.1));
        int before = s.MonsterLife(0);
        Hit(10);
        Assert.Equal(before, s.MonsterLife(0));
        Assert.Equal(486, s.PlayerLife);
    }

    [Fact]
    public void Guard_does_not_stack_or_extend_forever_and_is_limited_by_life()
    {
        var s = Session(Spell(), [], life: 100);
        var method = typeof(InstanceSessionPoe2).GetMethod("GainSupportGuard", BindingFlags.Instance | BindingFlags.NonPublic);
        method!.Invoke(s, [900, 4d, 0d]);
        Assert.Equal(200, s.SupportGuard(1));
        method.Invoke(s, [50, 4d, 3d]);
        Assert.Equal(200, s.SupportGuard(4.9));
        Assert.Equal(0, s.SupportGuard(5));
        method.Invoke(s, [10, 4d, 5d]);
        Assert.Equal(10, s.SupportGuard(5.1));
    }

    [Fact]
    public void Vanguard_uses_the_guard_for_the_stun_that_occurred()
    {
        var s = Strike(0, new() { ["gain_X_guard_on_stun"] = 10, ["gain_X_guard_on_heavy_stun"] = 50,
            ["guard_on_stun_guard_duration_ms"] = 4000 }, life: 200);
        s.StunBar = false;
        Swing(s);
        Assert.True(s.MonsterHeavyStunned(0, 2));
        Assert.Equal(50, s.SupportGuard(2));
        Assert.Equal(0, s.SupportGuard(6));
    }

    [Theory]
    [InlineData(true, 12)]
    [InlineData(false, 0)]
    public void Combustion_requires_the_supported_ignite_then_adds_flat_fire_to_other_attacks(bool enabled, int extra)
    {
        var s = Strike(100, new() { ["support_fiery_demise_base_buff_duration"] = enabled ? 8000 : 0 },
            life: 160, neighbours: 1, second: [], combustion: 12, nativeFlags: ["always_ignite"]);
        Swing(s, firstHitOnly: true);
        Assert.True(s.MonsterSpellDot(0) > 0);
        Assert.Equal((0, 0), s.FieryBonus(.8));
        Swing(s, 1.2, slot: 1);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal((extra, extra), s.FieryBonus(4));
        var second = Convert.FromHexString("01A500" + (Id + 1).ToString("X8") + "0400FF0800001002000000CE000000C8");
        Assert.NotEmpty(s.Handle(second, 4));
        s.Handle(Release, 4.01);
        for (int n = 1; n < 35 && s.MonsterLife(1) == 10000; n++) s.Tick(4 + n / 30d);
        Assert.Equal(9900 - extra, s.MonsterLife(1));
        Assert.Equal((0, 0), s.FieryBonus(12));
    }
}
