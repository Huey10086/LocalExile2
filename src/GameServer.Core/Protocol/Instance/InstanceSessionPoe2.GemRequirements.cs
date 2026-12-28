using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A socketed gem's level and attribute requirements (<see cref="Poe2GemRequirements"/>, SKILL-05). They are looked at
/// when its skill is used, never when the gem is cut, upgraded or left in its slot: taking off the item that gave the
/// attribute keeps the gem, its supports and its place on the bar, and refuses the skill until the attribute is back.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Whether the gem behind a skill id cannot be used now: its level requirement or a socketed support's is above the
    // character's level, or an attribute is short (the client's 0x14210b480). The attributes are the ones the client
    // checks against, of the weapon set in use. False for a skill of no gem, and for a gem whose requirements gems.json
    // does not give.
    private bool GemUnusable(uint skillId, double now)
    {
        uint slot = skillId - InstanceGemsPoe2.FirstGemSkillId;
        if (skillId < InstanceGemsPoe2.FirstGemSkillId || slot >= InstanceGemsPoe2.SkillSlotCount || !_gems.TryGetValue((byte)slot, out var g))
            return false;
        // The warcry and other skill-kind handlers run before attacks.
        if (g.Gem.Is("ShieldSkill") && ShieldRefused(g.Gem)) return true;
        if (SupportsOf((byte)slot).Any(s => s.Gem.RequiredLevel(s.Level) > _level)) return true;
        var stats = CombatStatsLocked(now);
        // The saved level, not EquippedLevel: the client takes it from the gem's item.
        if (Poe2GemRequirements.Of(g.Gem, g.Level, S(stats, "global_item_attribute_requirements_+%")) is not { } needs) return false;
        if (needs.Level > _level) return true;
        if (S(stats, "global_skill_gems_no_attribute_requirements") != 0) return false;
        var (strength, dexterity, intelligence) = CurrentSheet().ForGems;
        if (S(stats, "can_fulfill_dexterity_requirements_with_intelligence") != 0) dexterity = Math.Max(dexterity, intelligence);
        return needs.Strength > strength || needs.Dexterity > dexterity || needs.Intelligence > intelligence;
    }
}
