namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shard Scavenger (1.0): "Consuming Freeze, Shock, Ignite, or Fully Broken Armour on an enemy Reloads your Crossbow, restores one
/// cooldown use for your Grenades and grants a Buff causing Crossbow Attacks to not consume bolts for a duration (3 s). This can only
/// occur once every few seconds (7 to 6.05)." ConsumeFreeze, ConsumeOneFreeze (also when the enemy stays frozen: a rare one's freeze
/// can be consumed twice), ConsumeAilment and ConsumeBrokenArmour call it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShardScavengerEffect = "ShardScavengerPlayer", BoltsKeptBuff = "shard_despoiler_crossbow_not_consume_bolts";

    private double _scavengerReady, _boltsKeptUntil;

    // The player consumed an ailment of an enemy's.
    private IEnumerable<byte[]> ScavengeShards(double now)
    {
        if (_hitBy is not null || now < _scavengerReady || StatsWhileOn(ShardScavengerEffect) is not { } stats || SocketedSkill(ShardScavengerEffect) is not uint own) return [];
        double longer = GemModifiers(own).DurationMultiplier;
        _scavengerReady = now + stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0;
        double seconds = BuffSeconds(BoltsKeptBuff, stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * longer);
        _boltsKeptUntil = now + seconds;
        foreach (byte slot in _gems.Keys)
        {
            uint skill = InstanceGemsPoe2.GemSkillId(slot);
            if (GemOf(skill) is not { } g) continue;
            if (g.Gem.Is("Grenade")) _skillCooldowns.Refund(skill, now);
            if (g.Gem.Effect.Is("CrossbowAmmoSkill")) FillClip(skill, now);
        }
        return ApplyBuff(PlayerId, BoltsKeptBuff, seconds, now, own, values: [100], real: true);
    }
}
