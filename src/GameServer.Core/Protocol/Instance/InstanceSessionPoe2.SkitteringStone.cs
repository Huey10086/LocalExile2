using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Skittering Stone I and II (support_hatching_elementals_triggered_on_shatter): "causing formations created by Supported Skills to Trigger
/// Skittering Stone Minions when shattered". The skills that take it (CanCreateStoneElementals) are Earthshatter, whose pillars a warcry
/// shatters, and Shield Wall, whose segments a slam, a warcry, a charge or the enemies break.
/// <list type="bullet">
/// <item>From the data: the skill TriggeredSkitteringStonePlayer(Two), one minion for each formation, 20 seconds, 8 at once (12 with the second),
/// 1 % more in the sum of its increased damage for each point of the player's Strength; the monster of the same name in MonsterVarieties.</item>
/// <item>Inferred: that monster is the skill's (no table joins them, only the name and "PlayerSummoned"); its level is that of the other minion
/// gems at the supported gem's level; it comes up where the formation stood; one that only runs out is not shattered.</item>
/// </list>
/// The Conquerors' "Trigger Skittering Stone on Slam" has the same minion (InstanceSessionPoe2.ConquerorTriggers.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Skittering Stone's MonsterVarieties id.</summary>
    public const string StoneVariety = "Metadata/Monsters/Bugbot/BugbotRockyNoEmergePlayerSummoned";

    private const string StoneOnShatter = "support_hatching_elementals_triggered_on_shatter";

    internal static readonly (string Support, string Effect)[] StoneSkills =
        [("SupportSkitteringStonePlayer", "TriggeredSkitteringStonePlayer"), ("SupportSkitteringStonePlayerTwo", "TriggeredSkitteringStonePlayerTwo")];

    // The skill's Skittering Stone support: what it triggers, at the supported gem's level.
    private (Poe2Gems.Gem Gem, Poe2Gems.Combat Combat)? StonesOf(uint skillId) =>
        GemModifiers(skillId) is var m && m.Stat(StoneOnShatter) != 0 && OfSupport(skillId, m, StoneSkills) is { } gem && GemOf(skillId) is { } host
            && gem.At(host.Level)?.Combat is { } combat ? (gem, combat) : null;

    // Registered on entering with the other minions'.
    private IEnumerable<Poe2Monster> StoneTypes()
    {
        foreach (byte slot in _gems.Keys.ToList())
            if (StonesOf(InstanceGemsPoe2.GemSkillId(slot)) is { } stones && SkillMinionType(StoneVariety, stones.Combat) is { } type) yield return type;
        if (ItemSkill(StoneOnSlam) is { } item && item.Gem.At(item.Level)?.Combat is { } combat && SkillMinionType(StoneVariety, combat) is { } worn) yield return worn;
    }

    // A formation of the skill was shattered at a cell.
    private IEnumerable<byte[]> HatchStones(uint skillId, (int X, int Y) at, double now) => StonesOf(skillId) is var (gem, combat)
        ? HatchStones(skillId, gem, combat, SupportsPoe2.Modifiers(gem, SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId)), SkillPlayerStats()).DurationMultiplier, at, now) : [];

    private List<byte[]> HatchStones(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat combat, double lasts, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife <= 0 || SkillMinionType(StoneVariety, combat) is not { } type) return sent;
        int Of(string stat) => gem.Effect.Stat(combat, 0, stat);
        for (int n = 0; n < Of("support_hatching_elementals_number_of_elementals_per_hatch"); n++)
            sent.AddRange(SpawnMinion(type, at, Of("base_skill_effect_duration") / 1000.0 * lasts, skillId, Of("maximum_hatching_elementals_allowed"), now,
                m => m.StrengthAPercent = Of("minion_1%_damage_+%_per_X_player_strength")));
        return sent;
    }
}
