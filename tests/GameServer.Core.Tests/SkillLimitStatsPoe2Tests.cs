using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The most a skill may have of what it makes, in the record the client gets (Poe2SkillRecordStats.ActionStats): its start check
/// drops an action without it.</summary>
public class SkillLimitStatsPoe2Tests
{
    [Fact]
    public void Every_skill_with_such_a_limit_tells_it()
    {
        if (!Ready || !Poe2SkillRecordStats.ActionStatsEnabled) return;
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Id.EndsWith("Player")))
            foreach (var (name, key) in Poe2SkillRecordStats.LimitKeys)
            {
                if (SkillCooldownPoe2.SkillStats(gem, 1) is not { } own || own.GetValueOrDefault(name) <= 0) continue;
                var stats = Poe2SkillRecordStats.ActionStats(gem.Effect, own, own.GetValueOrDefault, 1, 1).Where(s => s.Key == key).ToList();
                Assert.True(stats.Count == 1 && stats[0].Value == own[name], $"{gem.Effect.Id} {name}: {string.Join(", ", stats)}");
                seen++;
            }
        Assert.True(seen >= 10, $"{seen} skills");
    }

    [Theory]
    [InlineData("RaiseZombiePlayer", "base_number_of_zombies_allowed")]
    [InlineData("BoneOfferingPlayer", "base_number_of_bone_offerings_allowed")]
    [InlineData("PainOfferingPlayer", "base_number_of_pain_offerings_allowed")]
    public void The_players_record_has_it_once(string effect, string limit)
    {
        if (!Ready || !Poe2SkillRecordStats.ActionStatsEnabled) return;
        uint key = Poe2SkillRecordStats.LimitKeys.Single(l => l.Base == limit).Key;
        var record = InFight(effect, 1, 1, Still(230, 200)).PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0));
        Assert.True(Assert.Single((record.Stats ?? []).Concat(record.RecordStats ?? []), s => s.Key == key).Value > 0);
    }

    /// <summary>What these actions add to a timer until it is above 0 (1.0.1: 0x141fa92b0, 0x141fa81f0, 0x141e2b410, 0x141e64c20). At 0 the
    /// client never leaves that loop: "Deadlock detected" with a Projected Mirage that threw a Storm Lance.</summary>
    [Theory]
    [InlineData("StormLancePlayer", "overcharged_spear_base_frequency_ms", 2)]
    [InlineData("StormLancePlayer", "overcharged_spear_detonated_duration_ms", 2)]
    [InlineData("StormLancePlayer", "overcharged_spear_detonate_number_of_beams", 2)]
    [InlineData("StormLancePlayer", "skill_effect_duration", 2)]
    [InlineData("FirestormPlayer", "fire_storm_fireball_delay_ms", 1)]
    [InlineData("IcestormPlayer", "fire_storm_fireball_delay_ms", 1)]
    [InlineData("ByrnabasTornadoColdPlayer", "archon_of_chayula_tornado_attack_interval_ms", 1)]
    [InlineData("ByrnabasTornadoLightningPlayer", "archon_of_chayula_tornado_attack_interval_ms", 1)]
    public void A_record_tells_the_step_its_actions_loop_waits_for(string effect, string stat, int sets)
    {
        if (!Ready || !Poe2SkillRecordStats.ActionStatsEnabled) return;
        uint key = Poe2ActionFinals101.Keys.TryGetValue(stat, out uint own) ? own : Poe2ActionStatReads100.Keys[stat];
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        foreach (int level in gem.Levels.Select(l => l.GemLevel))
        {
            var record = InstanceGemsPoe2.Skill(gem, level, 0)!;
            int main = (record.SkillStats ?? []).FirstOrDefault(s => s.Key == key).Value;
            for (int set = 0; set < sets; set++)
            {
                int told = set > 0 && record.FurtherSetStats![set - 1].Any(s => s.Key == key) ? record.FurtherSetStats[set - 1].First(s => s.Key == key).Value : main;
                Assert.True(told > 0, $"level {level}, set {set}");
            }
        }
    }
}
