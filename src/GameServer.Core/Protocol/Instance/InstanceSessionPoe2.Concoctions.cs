using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the Pathfinder's five Concoctions do beside their explosion (1.0, skills of the ascendancy nodes 38004, 18940, 56618, 58379
/// and 9710). Each takes flask_throw_base_charges_used charges of the mana flask (<see cref="GrenadeFlask"/>).
/// <list type="bullet">
/// <item>Shattering: "inflicting Exposure", the common one (30 %, 4 seconds);</item>
/// <item>Bleeding: the skill's own chance to aggravate, with the bleeding of the hit itself (<see cref="RollAggravation"/>);</item>
/// <item>Explosive: "Additional smaller flasks are thrown at nearby Ignited Enemies", the nearest ones first, one each (inferred);</item>
/// <item>Acidic: "creating a cloud ... if hitting a target that is Poisoned"; "all regular Poison on the target is transformed into
/// Necrotic Poison and its duration is refreshed"; the cloud has 30 % more damage and area for each poison taken, of all targets
/// together (inferred).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string PoisonsMakeCloud = "poisonous_concoction_damage_+%_final_per_active_poison_consumed",
        PoisonsWidenCloud = "poisonous_concoction_area_of_effect_+%_final_per_active_poison_consumed";

    private int _transformedPoisons;

    // The cloud set's stat, which only Acidic Concoction has.
    private static bool TakesPoisons(AttackUse use) => Enumerable.Range(1, Math.Max(0, use.Count - 1)).Any(set => use.Own(set, PoisonsMakeCloud) is > 0);

    // The regular poisons of a monster that was hit become necrotic ones: at the same rate, for their whole time again.
    private IEnumerable<byte[]> TransformPoisons(AttackUse use, int i, double now)
    {
        if (!TakesPoisons(use) && use.Gem.Effect.Id != VipersBite) return [];
        var poisons = _spellDots.Where(d => d.Monster == i && d.Until > now && d.Key.StartsWith("poison:", StringComparison.Ordinal)).ToList();
        if (poisons.Count == 0) return [];
        use.Once.PoisonsTaken += poisons.Count;
        foreach (var d in poisons)
        {
            d.Key = $"{GasPoison}:from {_transformedPoisons++}";      // beside a cloud's one poison, "necrotic:0"
            d.Until = now + d.Seconds;
        }
        return [.. RemoveBuff(MonsterId(i), "poison"), .. ApplyBuff(MonsterId(i), GasPoisonBuff, poisons.Max(d => d.Until) - now, now, use.SkillId)];
    }

    // The smaller flasks: how near "nearby" is and how long they fly is not in the data (ours: the reach and the speed of the
    // other follow-up projectiles).
    private void ThrowAtIgnited(AttackUse use, int set, AttackFollowUpsPoe2.Rule rule, (int X, int Y) point, double now)
    {
        double reach = AreaCells(rule.RangeUnits), speed = (ProjectileGeometry ? AttackProjectileSpeed(use.Gem.Effect.Id) : ProjectileCellsPerSecond) * SpeedFactor(use.Modifiers);
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && HasBuff(MonsterId(i), "ignited", now) && Distance(MonsterCell(i, now), point) <= reach)
            .OrderBy(i => Distance(MonsterCell(i, now), point)).Take(use.Value(set, rule.CountStat)).ToList())
        {
            var at = MonsterCell(i, now);
            Schedule(now + Distance(at, point) / speed, t => AttackArea(use, set, at, SetRadius(use, set), t));
        }
    }
}
