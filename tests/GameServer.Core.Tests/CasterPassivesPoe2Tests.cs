using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class CasterPassivesPoe2Tests
{
    const string BlockRecharge = "enemies_you_curse_cannot_recharge_energy_shield";
    const string SpellPin = "physical_spell_damage_can_pin_on_critical_hit";

    static Poe2Monster Shielded(int x)
    {
        var m = Still(x, 200, level: 1);
        return m with { Object = m.Object with { EnergyShield = 800 } };
    }

    [Theory]
    [InlineData("cursed", 1, 0)]
    [InlineData("marked", 1, 200)]
    [InlineData("cursed", 0, 200)]
    public void A_curse_pauses_only_the_cursed_targets_recharge_and_no_time_is_paid_back(string state, int node, int expected)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000), monsters: [Shielded(215), Shielded(250)]) { CombatRules = true };
        s.Handle(WornStats.AreaGenerated, 0);
        s.BonusPlayerStats[BlockRecharge] = node;
        for (int i = 0; i < 2; ++i) _ = s.DamageMonsterQuietly(i, 800, 1).Count();
        Assert.Equal(0, s.MonsterShield(0));
        s.PutMonster(0, state, 2, seconds: 6);
        s.Tick(7); // The normal delay ended at 5. It recharges 100 per second.
        Assert.Equal(expected, s.MonsterShield(0));
        Assert.Equal(200, s.MonsterShield(1));
        s.Tick(9); // This tick crosses the expiry at 8.
        Assert.Equal(expected == 0 ? 100 : 400, s.MonsterShield(0));
    }

    [Fact]
    public void Casting_Despair_blocks_recharge_only_with_the_passive()
    {
        if (!Ready) return;
        foreach (int node in new[] { 0, 1 })
        {
            var s = Fight("DespairPlayer", 1, [Shielded(215)], CharacterClass.Witch, []);
            s.CombatRules = true;
            s.BonusPlayerStats[BlockRecharge] = node;
            _ = s.DamageMonsterQuietly(0, 800, 0.5).Count();
            Use(s, 1, 5, 15);
            Assert.Contains("DespairPlayer", s.MonsterDebuffs(0, 5));
            Assert.Equal(node == 1, s.MonsterShield(0) == 0);
        }
    }

    [Theory]
    [InlineData("UnearthPlayer", 1, 0.00, true)]
    [InlineData("UnearthPlayer", 1, 0.99, false)]
    [InlineData("UnearthPlayer", 0, 0.00, false)]
    [InlineData("EssenceDrainPlayer", 1, 0.00, false)]
    public void Only_a_physical_spell_critical_builds_pin(string effect, int node, double roll, bool builds)
    {
        if (!Ready) return;
        var s = Fight(effect, 1, [Still(217, 200, level: 1)], CharacterClass.Witch, []);
        s.CombatRules = s.OffenceCalc = true;
        s.CombatRandom = new ItemWorldPoe2.Always(roll);
        s.BonusPlayerStats[SpellPin] = node;
        int before = s.MonsterLife(0);
        Use(s, 1, 3, 30);
        Assert.True(before > s.MonsterLife(0));
        Assert.Equal(roll == 0, s.LastSpellCritical);
        Assert.Equal(builds, s.MonsterPinShare(0) > 0 || s.MonsterPinned(0, 3));
    }
}
