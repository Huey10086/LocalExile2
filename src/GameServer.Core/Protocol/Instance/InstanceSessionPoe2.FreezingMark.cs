using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Freezing Mark (gems.json FreezingMarkPlayer and the skill's text, build 27491293): hits on the marked monster build up
/// freeze_multiplier more freeze (its quality adds to the same stat). When the monster is frozen the mark activates: the
/// player has the buff of base_secondary_skill_effect_duration, which gains cold damage, and the mark is consumed, but not
/// the first time with Eternal Mark. Marking another monster ends the buff. The rules are Voltaic Mark's
/// (InstanceSessionPoe2.LightningTriggers.cs). A marked monster that is primed for freeze is frozen by any hit.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FreezingMark = "FreezingMarkPlayer", FreezingMarkBuff = "freezing_mark_damage_buff",
        FreezingMarkBuildup = "freezing_mark_hit_damage_freeze_multiplier_+%_final";

    private int _freezingMarkGain, _freezingMarkActivatedBy = -1;

    private int FreezingMarkGain(double now) => _freezingMarkGain > 0 && HasBuff(PlayerId, FreezingMarkBuff, now) ? _freezingMarkGain : 0;

    // What the mark adds to the freeze that hits build up, in percent, with the player's mark effect.
    private int FreezingMarkMore(int i, double now) => SocketedSkill(FreezingMark) is uint skill
        ? (int)Math.Round(SkillStatBag(skill).GetValueOrDefault(FreezingMarkBuildup) * MarkEffectMore(i, FreezingMark, now)) : 0;

    // The factor of the freeze a hit builds up on the monster.
    private double FreezeBuildup(int i, double now) =>
        (MarkedBy(i, FreezingMark, now) ? 1 + FreezingMarkMore(i, now) / 100.0 : 1) * (1 + DrenchedOf(i, now).Freeze / 100.0);

    // "Marked enemy becomes Frozen when Hit while Primed for Freeze": by any hit of the player's.
    private bool FreezingMarkFreezes(int i, double now) => HitDebuffs && MarkedBy(i, FreezingMark, now) && SocketedSkill(FreezingMark) is uint skill
        && GemOf(skill)?.Gem.Effect.Flag(0, "active_skill_show_freeze_range_from_freezing_mark") == true && MonsterPrimedForFreeze(i, now);

    /// <summary>For tests: the factor of the freeze a hit builds up on the monster.</summary>
    internal double FreezeBuildupForTest(int i, double now) { lock (_lock) return FreezeBuildup(i, now); }

    // The values the mark's buff on the monster is shown with: freezing_mark's one is the build-up (BuffDefinitions).
    private IReadOnlyList<int>? MarkValues(string effectId, int i, double now) => effectId == FreezingMark ? [FreezingMarkMore(i, now)] : null;

    // "Marking another target while you have the Buff will remove the Buff".
    private IEnumerable<byte[]> LeaveFreezingMark(string effectId, int marked, double now)
    {
        if (effectId != FreezingMark || marked == _freezingMarkActivatedBy || !HasBuff(PlayerId, FreezingMarkBuff, now)) return [];
        List<byte[]> sent = [.. RemoveBuff(PlayerId, FreezingMarkBuff)];
        ForgetCombatStats();
        return sent;
    }

    // The monster was frozen: its mark activates.
    private IEnumerable<byte[]> OnMarkedFrozen(int i, double now)
    {
        if (!MarkedBy(i, FreezingMark, now) || SocketedSkill(FreezingMark) is not uint skill) return [];
        var stats = SkillStatBag(skill);
        double seconds = stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        _freezingMarkGain = stats.GetValueOrDefault("freezing_mark_damage_buff_damage_%_to_gain_as_cold");
        _freezingMarkActivatedBy = i;
        List<byte[]> sent = [.. ApplyBuff(PlayerId, FreezingMarkBuff, seconds, now, skill)];
        ForgetCombatStats();
        sent.AddRange(MarkActivated(skill, i, now));
        if (stats.GetValueOrDefault("marks_avoid_consumption_when_first_activated") == 0 || !_markSpared.Add(i)) sent.AddRange(DropMark(i, now, FreezingMark));
        return sent;
    }
}
