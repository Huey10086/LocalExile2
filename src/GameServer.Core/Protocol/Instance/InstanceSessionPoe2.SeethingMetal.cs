namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Seething Metal (ActiveSkills seething_metal, build 27491293): "While active, Buried Blades in your Presence liquefy and reform as
/// floating swords that travel with you. Using a Skill from Ready Stance fires the accumulated swords at targets in front of you." One
/// blade every base_cooldown_modifiable_repeat_interval_ms, less with cooldown recovery; up to maximum_sword_assault_projectiles swords;
/// each additional projectile gives sword_assault_surpassing_chance_%_to_generate_another_blade_per_additional_projectile for one more.
/// A sword hits the area round its target (SeethingMetalProjectilePlayer) and lasts the skill's duration from its own coming on, as the
/// client's do (0x141f7dbe0). The client has the count (buff sword_assault_count) and the swords (InstanceSessionPoe2.DjinnLooks.cs).
/// Inferred: the oldest blade goes first; at the maximum none is liquefied; the targets are the enemies in the presence before the player, the nearest first and each sword the next of them; without one
/// the swords are lost; they hit at once.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SeethingMetal = "SeethingMetalReservationPlayer", SwordCount = "sword_assault_count";

    private readonly List<double> _swordEnds = [];
    private double _nextLiquid;

    /// <summary>The floating swords of Seething Metal.</summary>
    public int FloatingSwords { get { lock (_lock) return _swordEnds.Count; } }

    private AttackUse? SwordUse(double now) => SocketedSkill(SeethingMetal) is uint skill && SecondEffect(skill, "SeethingMetalProjectilePlayer") is { } gem
        ? TriggeredUse(skill, gem, now) : null;

    private IEnumerable<byte[]> SeethingMetalTick(double now)
    {
        if (_playerLife <= 0 || StatsWhileOn(SeethingMetal) is not { } stats || SocketedSkill(SeethingMetal) is not uint skill)
        {
            _nextLiquid = 0;
            return LoseSwords();
        }
        List<byte[]> sent = [];
        if (_swordEnds.RemoveAll(end => now >= end) > 0)
        {
            if (_swordEnds.Count == 0) _swordKeeper = null;
            sent.AddRange(_swordEnds.Count == 0 ? RemoveBuff(PlayerId, SwordCount) : ApplyBuff(PlayerId, SwordCount, _swordEnds.Max() - now, now, skill, stacks: _swordEnds.Count));
        }
        if (_nextLiquid == 0) _nextLiquid = now + RepeatSeconds(stats);
        int most = stats.GetValueOrDefault("maximum_sword_assault_projectiles");
        if (now < _nextLiquid || _swordEnds.Count >= most) return sent;
        var near = _blades.Where(b => Distance(b.Cell, Walk.Cell(now)) <= PresenceCells()).Take(stats.GetValueOrDefault("sword_assault_buried_blades_to_consume_per_interval")).ToList();
        if (near.Count == 0 || SwordUse(now) is not { } use) return sent;
        _nextLiquid = now + RepeatSeconds(stats);
        int chance = GemModifiers(skill).AdditionalProjectiles * stats.GetValueOrDefault("sword_assault_surpassing_chance_%_to_generate_another_blade_per_additional_projectile");
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        int had = _swordEnds.Count;
        foreach (var blade in near)
        {
            sent.AddRange(EndBlade(blade));
            for (int more = 1 + chance / 100 + (_random.Next(100) < chance % 100 ? 1 : 0); more > 0 && _swordEnds.Count < most; more--) _swordEnds.Add(now + seconds);
        }
        sent.AddRange(ApplyBuff(PlayerId, SwordCount, seconds, now, skill, stacks: _swordEnds.Count));
        sent.AddRange(ShowSwords(skill, _swordEnds.Count - had, now));
        return sent;
    }

    private List<byte[]> LoseSwords()
    {
        if (_swordEnds.Count == 0) return [];
        _swordEnds.Clear();
        _swordKeeper = null;
        return [.. RemoveBuff(PlayerId, SwordCount)];
    }

    // A skill is used from Ready Stance.
    private void FireSwords(double now)
    {
        if (_swordEnds.Count == 0 || SwordUse(now) is not { } use) return;
        int swords = _swordEnds.Count;
        _stormMessages.AddRange(LoseSwords());
        Schedule(now, t =>
        {
            var from = Walk.Cell(t);
            var targets = MonstersInCone((from.X, from.Y), (_actionFacing.X, _actionFacing.Y), PresenceCells(), 90, t).Select(i => MonsterCell(i, t)).ToList();
            return targets.Count == 0 ? [] : Enumerable.Range(0, swords).SelectMany(k => AttackArea(use, 0, targets[k % targets.Count], SetRadius(use, 0), t));
        });
    }
}
