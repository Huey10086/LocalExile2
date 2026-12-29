using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The finals a client action reads from the record (Poe2ActionFinals101): without them the client draws no spear and no mushroom.</summary>
public class ActionFinalsPoe2Tests : SkillSurveyKitPoe2
{
    static bool Ready => PresetWorldPoe2.Ready;

    static int Recorded(string effect, int level, string stat, params string[] supports)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        var record = InstanceGemsPoe2.Skill(gem, level, 0, supports: [.. supports.Select(n => (GemNamed(n), 1))])!.RecordStats!;
        Assert.Equal(record.Count, record.Select(s => s.Key).Distinct().Count());
        return record.Where(s => s.Key == Poe2ActionFinals101.Keys[stat]).Select(s => s.Value).SingleOrDefault(-1);
    }

    [Theory]
    [InlineData("AncestralWarriorTotemPlayer", "skill_summons_totems", 1)]
    [InlineData("AncestralWarriorTotemPlayer", "number_of_totems_allowed", 10)]     // "Cannot have more than 10 Ancestral Warrior Totems"
    [InlineData("ApocalypsePlayer", "unleash_the_elements_trigger_frequency_ms", 750)]
    [InlineData("UnboundAvatarPlayer", "buff_effect_duration", 9900)]
    [InlineData("DetonatePlayer", "active_skill_area_of_effect_radius", 55)]
    [InlineData("FungalTerrainPlayer", "virtual_fungal_terrain_number_of_mushrooms_per_use", 8)]
    [InlineData("GeyserPlayer", "virtual_geyser_limit", 15)]
    [InlineData("GeyserPlayer", "solar_orb_pulse_frequency_ms", 150)]
    public void The_record_has_the_final_the_action_reads(string effect, string stat, int value)
    {
        if (!Ready) return;
        Assert.Equal(value, Recorded(effect, 20, stat));
    }

    // Every skill of the table gets each of its finals, at its first and its last level.
    [Fact]
    public void No_final_of_the_table_is_missing_from_a_record()
    {
        if (!Ready) return;
        var gems = PresetWorldPoe2.Gems.Gems.ToLookup(g => g.Effect.Id);
        foreach (var (effect, stats) in Poe2ActionFinals101.ByEffect)
            foreach (string stat in stats)
                foreach (int level in new[] { gems[effect].First().Levels[0].GemLevel, 20 })
                    Assert.True(Recorded(effect, level, stat) > 0, $"{effect} {level} {stat}");
    }

    // The client lays ceil(count / 7) spears a ring (0x141e8cd00), six rings: as many as the server does.
    [Theory]
    [InlineData("Spearfield", "SpearfieldPlayer", 1)]
    [InlineData("Spearfield", "SpearfieldPlayer", 20)]
    [InlineData("Bonespear Field", "BonespearFieldPlayer", 1)]
    [InlineData("Bonespear Field", "BonespearFieldPlayer", 20)]
    public void The_client_is_told_as_many_spears_as_the_server_lays(string skill, string effect, int level)
    {
        if (!Ready) return;
        var s = Equipped($"{skill}:{level}", null, [], Still(330, 330, Many));
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 13, 0), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 4);
        int told = Recorded(effect, level, "spear_wall_num_spears");
        Assert.True(told > 0);
        Assert.Equal((int)Math.Ceiling(told / 7.0) * InstanceSessionPoe2.SpearRings, s.Hazards.Count);
    }
}
