using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    [Fact]
    public void Meginord_earns_fractional_glory_on_other_attacks_and_consumes_it_once()
    {
        var s = Strike(0, new() { ["active_skill_requires_X_glory"] = 1,
            ["active_skill_generates_mp_%_glory_per_attack_hit"] = 50, ["support_meginord_damage_+%_final"] = 20 },
            manaCost: 10, second: new());
        Assert.Empty(s.Handle(Use(), 0));
        Assert.Equal(1000, s.PlayerMana);
        Assert.Equal(100, Swing(s, .1, slot: 1));
        Assert.Equal(50, s.SupportGlory(Id, 2.1));
        Assert.Empty(s.Handle(Use(), 2.2));
        Assert.Equal(100, Swing(s, 3, slot: 1));
        Assert.Equal(100, s.SupportGlory(Id, 5));
        Assert.Equal(120, Swing(s, 6));
        Assert.Equal(0, s.SupportGlory(Id, 8));
        Assert.Empty(s.Handle(Use(), 8.1));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 500)]
    public void Zerphi_gains_only_from_actual_life_payments_and_decays_after_inactivity(int lifeCost, int units)
    {
        var s = Strike(0, new() { ["active_skill_requires_X_glory"] = 5,
            ["active_skill_generates_%_of_life_spent_as_glory"] = 5,
            ["support_zerphis_legacy_damage_+%_final"] = 50 }, manaCost: 100,
            second: new() { ["base_skill_cost_life_instead_of_mana_%"] = lifeCost });
        Assert.Equal(100, Swing(s, 0, slot: 1));
        Assert.Equal(units, s.SupportGlory(Id, 2));
        Assert.Equal(units, s.SupportGlory(Id, 15));
        Assert.Equal(Math.Max(0, units - 200), s.SupportGlory(Id, 16));
        Assert.Equal(0, s.SupportGlory(Id, 20));
        if (units > 0)
        {
            Assert.Empty(s.Handle(Use(), 20));
            Assert.Equal(100, Swing(s, 21, slot: 1));
            Assert.Equal(150, Swing(s, 24));
            Assert.Equal(0, s.SupportGlory(Id, 26));
        }
    }

    [Fact]
    public void Sunder_requires_an_already_broken_target_and_only_buffs_later_hits()
    {
        var s = Strike(0, new() { ["support_hits_inflict_sundered_armour_on_hit"] = 1 },
            armour: 100, breakAmount: 100);
        Swing(s);
        Assert.True(s.FullyBroken(0, 2));
        Assert.Equal(125, Swing(s, 2.1));
        Assert.Equal(150, Swing(s, 4.2));
        Assert.Equal(150, Swing(s, 6.3));
        Assert.False(s.FullyBroken(0, 24));
    }

    [Fact]
    public void Crackling_barrier_returns_lightning_only_while_actively_channelling()
    {
        var s = Strike(0, new() { ["return_%_of_maximum_mana_as_lightning_damage_to_attacker_while_channelling"] = 15 },
            channel: true);
        var attack = new Poe2Monsters.Attack(10, 10, 2000, 7, 21391, 26777);
        var method = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int Hit(double now)
        {
            int before = s.MonsterLife(0);
            _ = ((IEnumerable<byte[]>)method.Invoke(s, [attack, now, 0])!).ToList();
            return before - s.MonsterLife(0);
        }
        Assert.Equal(0, Hit(0));
        var use = Convert.FromHexString("01A500" + Id.ToString("X8") + "0400FF0800001001000000C9000000C8");
        Assert.NotEmpty(s.Handle(use, .1));
        Assert.Equal(150, Hit(.25));
        s.Handle(Release, .3);
        Assert.Equal(0, Hit(.4));
    }
}
