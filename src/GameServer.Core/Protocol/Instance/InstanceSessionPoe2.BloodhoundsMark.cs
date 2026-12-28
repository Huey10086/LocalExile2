using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Bloodhound's Mark: "Mark a target, making them suffer Heavy Stun build up from Blood Loss. The Mark will Activate, Consuming itself to
/// Trigger Blood Explosion, when they are Heavy Stunned, or when they are killed if they suffered enough Blood Loss. The Mark's duration does
/// not expire while the Marked target is suffering Blood Loss." The build-up is hunters_mark_%_of_phys_damage_over_time_as_build_up of the
/// Blood Loss, and a kill needs hunters_mark_%_of_max_threshold_to_trigger_explosion_on_death of the threshold from it. The explosion "Gains
/// up to 100 % more damage and 100 % more area of effect based on the percentage of target's Heavy Stun buildup caused by Blood Loss".
/// <para>Inferred: the build-up is filled in as it is, without the factor of a hit's; the percentage is what Blood Loss built up since the mark
/// was placed, and grows the explosion evenly; the duration stands still while damage over time makes the target bleed.
/// Not here: hunters_mark_buildup, the hidden buff that tells the client of the build-up.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BloodhoundsMark = "BloodhoundsMarkPlayer", BloodhoundsExplosion = "BloodhoundsMarkExplosionPlayer";

    // The share of the threshold that Blood Loss built up on each marked monster since its mark.
    private readonly Dictionary<int, double> _bloodStun = [];

    /// <summary>The share of the i-th monster's stun threshold that Blood Loss built up since it was marked.</summary>
    public double MonsterBloodStun(int i) { lock (_lock) return _bloodStun.GetValueOrDefault(i); }

    // The i-th monster lost blood.
    private void BuildUpFromBlood(int i, double lost, double now)
    {
        if (lost <= 0 || !MarkedBy(i, BloodhoundsMark, now) || SocketedSkill(BloodhoundsMark) is not uint skill || PoiseOf(i).HeavyStunned(now)) return;
        double amount = lost * SkillStatBag(skill).GetValueOrDefault("hunters_mark_%_of_phys_damage_over_time_as_build_up") / 100.0 * MarkEffectMore(i, BloodhoundsMark, now);
        double threshold = MonsterStunThreshold(i), scale = 1 / ThresholdModifiersOf(i).Factor(now);
        if (amount <= 0 || threshold <= 0) return;
        _bloodStun[i] = _bloodStun.GetValueOrDefault(i) + amount * scale / threshold;
        if (_monsterLife[i] <= 0) return;
        if (PoiseOf(i).Hit(amount, threshold, _monsters[i].Object.Rarity, 0, () => 1, now, canLightStun: false, buildupScale: scale) == StunPoe2.Outcome.Heavy)
            _stormMessages.AddRange(HoldStunned(i, StunPoe2.Outcome.Heavy, now));
    }

    // The marked monster died.
    private void BloodhoundsOnDeath(int i, double now)
    {
        double share = _bloodStun.GetValueOrDefault(i);
        if (!MarkedBy(i, BloodhoundsMark, now) || SocketedSkill(BloodhoundsMark) is not uint skill
            || share * 100 < SkillStatBag(skill).GetValueOrDefault("hunters_mark_%_of_max_threshold_to_trigger_explosion_on_death")) return;
        ActivateBloodhounds(i, now);
    }

    // The mark goes, and its blood explodes once the blow is dealt out: the explosion may kill again.
    private void ActivateBloodhounds(int i, double now)
    {
        if (!MarkedBy(i, BloodhoundsMark, now) || SocketedSkill(BloodhoundsMark) is not uint skill) return;
        double share = Math.Min(1, _bloodStun.GetValueOrDefault(i));
        var at = MonsterCell(i, now);
        if (SkillStatBag(skill).GetValueOrDefault("marks_avoid_consumption_when_first_activated") == 0 || !_markSpared.Add(i))
        {
            _bloodStun.Remove(i);
            var gone = DropMark(i, now, BloodhoundsMark).ToList();
            // The client ends a dead monster's buffs itself (CancelOnDeath).
            if (MonsterAlive(i)) _stormMessages.AddRange(gone);
        }
        _stormMessages.AddRange(MarkActivated(skill, i, now));
        if (_gemTable?.Triggered(BloodhoundsExplosion) is not { } gem || TriggeredUse(skill, gem, now) is not { } use) return;
        double damage = 1 + share * use.Value(0, "hunters_mark_buildup_%_as_explosion_damage_+%_final") / 100.0,
            area = 1 + share * use.Value(0, "hunters_mark_explosion_area_of_effect_+%_final_from_buildup") / 100.0;
        double radius = SetRadius(use, 0) * Math.Sqrt(area);
        var blast = Weaker(use, damage) with { More = use.More * damage };
        Schedule(now, t => AttackArea(blast, 0, at, radius, t));
    }

    // While damage over time makes the marked monster bleed, its mark's time stands still.
    private void HoldBloodhounds(double passed, double now)
    {
        foreach (var (i, list) in _debuffs)
            for (int k = 0; k < list.Count; k++)
            {
                if (list[k] is not { EffectId: BloodhoundsMark } mark || now - passed >= mark.Until || !_spellDots.Any(d => d.Monster == i && d.Physical && now < d.Until)) continue;
                list[k] = mark with { Until = mark.Until + passed };
                uint id = MonsterId(i);
                int? own = mark.Buff is { } buff ? Buffs.Find(buff)?.Row : null;
                foreach (var ((target, row), b) in _buffs) if (target == id && row == own) b.Ends += passed;
            }
    }
}
