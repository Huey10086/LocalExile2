using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the player pays for the skills his totems use. 1.0's patch notes (web: pathofexile2.wiki.fextralife.com/Patch_Notes): "The costs of
/// skills used by Totems now must be spent by the player each time they are used." The data agree: the Shockwave Totem's quake and the Dark
/// Effigy's projectile have the cost of their level, the Siege and Artillery Ballistas' shots none; the Mortar Cannon's are its grenades'.
/// <para>skills_used_by_totem_mana_cost_efficiency_+% (0x142766d87, asked for skill_used_by_totem) and skills_used_by_totem_cost_efficiency_+%
/// are in the one sum of the efficiencies; placing the totem costs as before.</para>
/// Inferred: without enough of it the totem waits.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The stats a skill's cost is made with when a totem uses it.
    private IReadOnlyDictionary<string, int>? TotemPlayerStats()
    {
        var own = SkillPlayerStats();
        int mana = BagStat("skills_used_by_totem_mana_cost_efficiency_+%"), all = BagStat("skills_used_by_totem_cost_efficiency_+%");
        if (!Poe2PassiveStats.Enabled || (mana | all) == 0) return own;
        var bag = new Dictionary<string, int>(own ?? PassiveStatBag(), StringComparer.Ordinal);
        bag["base_mana_cost_efficiency_+%"] = bag.GetValueOrDefault("base_mana_cost_efficiency_+%") + mana;
        bag["base_skill_cost_efficiency_+%"] = bag.GetValueOrDefault("base_skill_cost_efficiency_+%") + all;
        return bag;
    }

    // What one use by a totem costs: of the skill in its sockets, or of the totem's own, which costs what the gem does.
    private Poe2Gems.Combat? TotemUseCost(uint skillId) =>
        SocketedGemOf(skillId) is { } inner ? InstanceGemsPoe2.SupportedCombat(inner.Gem, inner.Level, SupportsOf(inner.Slot), TotemPlayerStats())
        : GemOf(skillId) is { } own ? InstanceGemsPoe2.SupportedCombat(own.Gem, own.Level, SupportsOf(own.Slot), TotemPlayerStats()) : null;

    private bool PayTotemUse(uint skillId, Poe2Gems.Combat? cost, out byte[][] sent)
    {
        sent = [];
        return cost is null || SpendPools(skillId, out sent, cost);
    }
}
