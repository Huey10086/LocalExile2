using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lineage supports that give or take something with a hit, a cast or a remnant:
/// <list type="bullet">
/// <item>Sevira's Malice: "Consume Freeze on enemies to inflict Corrupted Blood equal to {0}% of Damage dealt", "Hit Damage from Supported
/// Skills does not remove Corrupted Blood";</item>
/// <item>Silas' Hunger: "Vampirically Boosted" (AttackUse.Vampiric), "Gain Corrupted Blood equal to {0}% of your maximum Life on Hit";</item>
/// <item>Khatal's Rejuvenation: "stacks up to 8 times and grants 5% increased Cooldown Recovery Rate per stack. Each stack lasts for
/// 10 seconds" (the gem's text; no stat of the client's data has the numbers).</item>
/// </list>
/// Corrupted Blood on the player (InstanceSessionPoe2.PlayerBlood.cs; KeywordPopups CorruptedBlood) is as on monsters: at most half the maximum life; life lost to damage
/// removes as much of it and is lost once more; "Excess Life Recovery will harmlessly remove Corrupted Blood", of regeneration, leech and
/// what else goes through RecoverPlayer. Inferred: each enemy that a use hits is a hit of its own.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private void ExcessRecovery(int excess) => _playerBlood = Math.Max(0, _playerBlood - Math.Max(0, excess));

    // Whether the hit that is being given leaves the Corrupted Blood of its target alone.
    private bool HitLeavesBlood(int i) => _hitBy is null && _lastHitSkill.GetValueOrDefault(i) is not 0 and var skill
        && GemModifiers(skill).Stat("hits_cannot_consume_corrupted_blood") != 0;

    private IEnumerable<byte[]> BloodAfterHit(SkillModifiers m, int i, BeforeHit was, double now)
    {
        if (m.Stat("gain_corrupted_blood_%_maximum_life_on_hit") is > 0 and var share) InflictPlayerBlood(_maximumLife * share / 100.0);
        if (!was.Frozen || !MonsterAlive(i) || m.Stat("consume_freeze_on_hit_to_inflict_corrupted_blood_%_damage_dealt") is not (> 0 and var percent)) return [];
        InflictCorruptedBlood(i, (was.Life - _monsterLife[i]) * percent / 100.0);
        return ConsumeFreeze(i, now);
    }

    // ---- Khatal's Rejuvenation ----

    /// <summary>What a stack gives, how many there may be, and how long each lasts.</summary>
    public const int KhatalRecovery = 5, KhatalStacks = 8, KhatalSeconds = 10;

    private const string KhatalBuff = "support_lineage_remnants_cdr";
    private readonly List<double> _khatal = [];

    private IEnumerable<byte[]> KhatalsRejuvenation(uint skillId, double now)
    {
        if (_khatal.Count >= KhatalStacks) _khatal.RemoveAt(0);
        double seconds = BuffSeconds(KhatalBuff, KhatalSeconds);
        _khatal.Add(now + seconds);
        return [.. ApplyBuff(PlayerId, KhatalBuff, seconds, now, skillId, stacks: _khatal.Count), .. KhatalStats(now)];
    }

    private IEnumerable<byte[]> KhatalStats(double now) => _khatal.Count == 0 ? GiveSpiritStats(KhatalBuff, now)
        : GiveSpiritStats(KhatalBuff, now, ("base_cooldown_speed_+%", SkillCooldownPoe2.BaseCooldownSpeedStat, KhatalRecovery * _khatal.Count));

    private IEnumerable<byte[]> KhatalTick(double now)
    {
        if (_khatal.Count == 0 || _khatal.RemoveAll(end => now >= end || _playerLife <= 0) == 0) return [];
        return [.. _khatal.Count == 0 ? RemoveBuff(PlayerId, KhatalBuff) : ApplyBuff(PlayerId, KhatalBuff, _khatal[^1] - now, now, stacks: _khatal.Count), .. KhatalStats(now)];
    }
}
