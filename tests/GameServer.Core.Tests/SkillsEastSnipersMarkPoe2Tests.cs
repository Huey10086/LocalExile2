using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Sniper's Mark at its first and last level (InstanceSessionPoe2.SnipersMark.cs).</summary>
public class SkillsEastSnipersMarkPoe2Tests
{
    const string Mark = "SnipersMarkPlayer";
    const uint Bow = Poe2StartingSkills.WeaponAttackId;

    static uint Marking => InstanceGemsPoe2.GemSkillId(1);

    static InstanceSessionPoe2 Archer(int level, int seed, bool critical)
    {
        var s = InFight(["ElectrocutingArrowPlayer", Mark], level, seed, Still(225, 200));
        s.CombatRules = true;
        s.BonusPlayerStats["critical_strike_chance_+%"] = critical ? 1_000_000 : -100;
        return s;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_next_critical_hit_uses_the_mark_up_for_more_damage_and_a_frenzy_charge(int level)
    {
        if (!Ready) return;
        (double First, double Second) Fight(int seed, bool marked)
        {
            var s = Archer(level, seed, true);
            if (marked)
            {
                Use(s, 1, 1.9, target: 0, skill: Marking);
                Assert.Contains(Mark, s.MonsterDebuffs(0, 1.9));
            }
            double first = Use(s, 2, 2.9, target: 0, monsters: 1, skill: Bow)[0].Life;
            Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 2.9));
            Assert.Equal(marked ? 1 : 0, s.Charges(ChargeTypePoe2.Frenzy, 2.9));
            return (first, Use(s, 3, 3.9, target: 0, monsters: 1, skill: Bow)[0].Life);
        }
        int own = Archer(level, 1, true).PlayerAttackCriticalBonus(2, Bow), extra = Data(Mark, level, 0, "enemy_additional_critical_strike_multiplier_against_self");
        double more = (100.0 + own + extra) / (100 + own);
        Assert.InRange(Mean(k => Fight(k, true).First) / Mean(k => Fight(k, false).First), more * 0.98, more * 1.02);
        Assert.InRange(Mean(k => Fight(k, true).Second) / Mean(k => Fight(k, false).Second), 0.98, 1.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_hit_that_is_not_critical_leaves_the_mark_for_its_eight_seconds(int level)
    {
        if (!Ready) return;
        var s = Archer(level, 1, false);
        Use(s, 1, 1.9, target: 0, skill: Marking);
        Assert.NotEmpty(Use(s, 2, 2.9, target: 0, monsters: 1, skill: Bow));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 2.9));
        // From the contact of its cast on (player-clips.json: 123 ms into the clip of 500, its cast time).
        Assert.Contains(Mark, s.MonsterDebuffs(0, 9.123 - 0.05));
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 9.123 + 0.05));
    }
}
