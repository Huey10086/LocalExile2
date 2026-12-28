using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Feral Invocation (build 27491293; skill_stat_descriptions.csd, meta_gem_stat_descriptions.csd): 1 energy per 20 mana spent, at most 500.
/// Used, it makes a visage for each 10 energy per 0.1 s of a socketed Shapeshift Attack's Base Skill Attack Time (KeywordPopups: the
/// weapon's attacks per second and the gem's percentage only), 400 ms after another, 20 units from the target; each attacks once.
/// The socketed attacks need no form and no talisman (its support: shapeshift_ignore_form_check, ignore_skill_weapon_restrictions).
/// Inferred: it goes at the enemy aimed at or the nearest to the aim, on the player's side of it; an attack pays its mana as an invoked
/// spell does. Not here: channelled attacks, the visage as an object the client shows.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VisageCost = "skill_invocation_energy_cost_per_X_ms_of_base_attack_time", ManaEnergy = "feral_invocation_gain_1_energy_per_X_mana_spent";

    private void GainManaEnergy(int mana, uint by, double now)
    {
        if (_socketedSkills.ContainsKey(by)) return;
        foreach (uint skill in _activePersistent.Values.Select(a => a.SkillId).ToList())
            if (SkillStatBag(skill) is var stats && stats.GetValueOrDefault(ManaEnergy) is > 0 and var per) AddEnergy(skill, stats, mana * 100.0 / per, -1, now);
    }

    // The socketed attacks it can use, each with the energy (hundredths) of one visage. A bear's stance is in the record's time, but not in the
    // Base Skill Attack Time.
    private List<(uint Id, long Centi)> VisageAttacks(uint metaSkill, int per)
    {
        var attacks = new List<(uint, long)>();
        foreach (uint id in _socketedSkills.Keys.Where(id => (id & ~0xf00u) == metaSkill).Order())
            if (SocketedGemOf(id) is { } inner && inner.Gem.At(inner.Level)?.Combat is var combat && inner.Gem.Effect is var e && e.Is("Attack") && e.Is("Shapeshift") && !e.Is("Meta") && !e.Is("HasUsageCondition")
                && !e.Is("Triggered") && !e.Is("Persistent") && !e.Is("UsedByProxy") && !e.Is("Channel") && AttackPoe2.Of(_socketedSkills[id]) is { } weapon)
                attacks.Add((id, (long)Math.Round((weapon.AttackMs - (combat is null ? 0 : InstanceGemsPoe2.StanceTime(inner.Gem, combat))) * 100.0 / (100 + (combat?.AttackSpeed ?? 0)) * 100 / per)));
        return attacks;
    }

    private IEnumerable<byte[]> Visage(uint id, uint metaSkill, int cause, (int X, int Y)? aim, double now)
    {
        if (_playerLife <= 0 || SocketedGemOf(id) is not { } inner || GemOf(metaSkill) is not { } meta || !_socketedSkills.TryGetValue(id, out var record)) return [];
        var from = Walk.Cell(now);
        var at = aim is { } a ? (X: from.X + a.X, Y: from.Y + a.Y) : from;
        int target = cause >= 0 && cause < _monsters.Count && MonsterAlive(cause) ? cause : Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && Distance(at, MonsterCell(i, now)) <= MirageAggroCells)
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(at, MonsterCell(i, now)));
        if (target < 0 || AttackPoe2.Of(record) is not { } weapon) return [];
        var cast = CastOf(record, inner.Gem.Effect.Id, 0, MonsterId(target), (0, 0), now, repeat: false, null) with { Triggered = true };
        if (cast.Combat is not { Hits: { Count: > 0 } hits } combat || AttacksPoe2.ShapeOf(inner.Gem, combat) is not { } shape || !CooldownReady(cast, now)
            || !SpendMana(id, out var spent)) return [];
        StartCooldown(cast);
        ushort sequence = NextActionSequence(PlayerId);
        var use = WithPlayerDamage(new AttackUse(id, inner.Gem, combat, weapon, GemModifiers(id), false), now) with { Sequence = sequence };
        var aimed = MonsterCell(target, now);
        int units = meta.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("feral_invocation_distance_from_target") ?? 0;
        StrikeFor(use, inner.Gem, combat, hits, weapon, shape, target, Toward(aimed, (from.X - aimed.X, from.Y - aimed.Y), AreaCells(units)), now,
            PlayerAttackClock(id, weapon, combat, sequence).Seconds);
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, sequence, aimed.X, aimed.Y, TriggeredPartFlags), .. spent];
    }
}
