using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A socketed gem's level and attribute requirements (<see cref="Poe2GemRequirements"/>, SKILL-05). They are looked at
/// when its skill is used, never when the gem is cut, upgraded or left in its slot: taking off the item that gave the
/// attribute keeps the gem, its supports and its place on the bar, and refuses the skill until the attribute is back.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static int GemRequirementPercent(IReadOnlyDictionary<string, int> stats) =>
        S(stats, "global_item_attribute_requirements_+%") + S(stats, "global_gem_attribute_requirements_+%");

    // Whether the gem behind a skill id cannot be used now: its level requirement or a socketed support's is above the
    // character's level, or an attribute is short (the client's 0x14210b480). The attributes are the ones the client
    // checks against, of the weapon set in use. False for a skill of no gem, and for a gem whose requirements gems.json
    // does not give.
    private bool GemUnusable(uint skillId, double now)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (slot >= InstanceGemsPoe2.GemSlotCount || !_gems.TryGetValue((byte)slot, out var g)) return false;
        if (SupportsOf((byte)slot).Any(s => s.Gem.RequiredLevel(s.Level) > _level)) return true;
        // Granted skills scale with the character. Only the supports in currently unlocked sockets
        // can gate them, not attribute requirements inherited from a gem template.
        if (IsGranted((byte)slot)) return false;
        var stats = CombatStatsLocked(now);
        // The saved level, not EquippedLevel: the client takes it from the gem's item.
        if (Poe2GemRequirements.Of(g.Gem, g.Level, GemRequirementPercent(stats)) is not { } needs) return false;
        var (strength, dexterity, intelligence) = CurrentSheet().ForGems;
        if (S(stats, "can_fulfill_dexterity_requirements_with_intelligence") != 0) dexterity = Math.Max(dexterity, intelligence);
        if (needs.Level <= _level && needs.Strength <= strength && needs.Dexterity <= dexterity && needs.Intelligence <= intelligence) return false;
        // What frees a skill of its requirements (MeetsGemRequirements, InstanceSessionPoe2.GemSlots.cs) holds here too. Asked only for one
        // that falls short: it sums up the player's stats, and a persistent skill asks twice a second.
        return !MeetsGemRequirements(g.Gem, g.Level);
    }
}
