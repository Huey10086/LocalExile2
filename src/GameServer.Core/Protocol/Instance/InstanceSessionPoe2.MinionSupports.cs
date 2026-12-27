using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class SkillModifiers
{
    internal int MinionBurnPerMinute, MinionIgniteBase, MinionIgniteRadius, MinionFireResist, MinionAllResist, MinionExplosion;

    internal bool MinionSplash, MinionImmune, MinionDealsNoDamage;
    internal int MinionArea, MinionMuster;

    internal bool ApplyMinionSupport(string stat, int value)
    {
        switch (stat)
        {
            case "minion_fire_damage_%_of_maximum_life_taken_per_minute": MinionBurnPerMinute += value; return true;
            case "support_minions_ignite_for_%_max_life": MinionIgniteBase += value; return true;
            case "infernal_legion_minion_burning_effect_radius": MinionIgniteRadius = Math.Max(MinionIgniteRadius, value); return true;
            case "minion_fire_damage_resistance_%": MinionFireResist += value; return true;
            case "minion_elemental_resistance_%": MinionAllResist += value; return true;
            case "explode_on_low_life_%_maximum_life_to_deal": MinionExplosion += value; return true;
            case "minion_melee_splash": MinionSplash |= value != 0; return true;
            case "minion_skill_area_of_effect_+%": MinionArea += value; return true;
            case "minions_cannot_be_damaged": MinionImmune |= value != 0; return true;
            case "minions_deal_no_damage": MinionDealsNoDamage |= value != 0; return true;
            case "support_undead_minion_damage_+%_final_per_different_persistent_undead_minion": MinionMuster += value; return true;
            default: return false;
        }
    }
}

public sealed partial class InstanceSessionPoe2
{
    // The 1.0.1 extract gives the explosion damage but no radius. Use a local 2 m area until measured.
    private const int InstabilityRadius = 20;
    private static double MinionAreaRadius(SkillModifiers support, int units) =>
        AreaCells(units) * Math.Sqrt(Math.Max(0, 1 + support.MinionArea / 100d));

    // A temporary undead can benefit, but only live reviving undead contribute, once per variety.
    private double MinionSupportFactor(Minion m, double now)
    {
        if (m.Support.MinionDealsNoDamage) return 0;
        if (m.Support.MinionMuster <= 0) return 1;
        int count = _minions.Where(p => p.Persistent && p.Life > 0 && p.Expires > now && p.Device is null
                && SkillKind(p.SkillId)?.Gem.SkillData?.Types.Contains("CreatesUndeadMinion") == true)
            .Select(p => p.Monster.VarietyId).Distinct(StringComparer.Ordinal).Count();
        return 1 + m.Support.MinionMuster * count / 100d;
    }

    private static double MinionResistanceFactor(SkillModifiers support, Poe2DamageType type)
    {
        if (type is not (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning)) return 1;
        int resist = support.MinionAllResist + (type == Poe2DamageType.Fire ? support.MinionFireResist : 0);
        return Poe2CombatRules.ResistFactor(Poe2CombatRules.CappedResistance(resist));
    }

    private int MinionResistedHit(Minion m, int source, bool projectile, int damage)
    {
        if (m.Support.MinionImmune) return 0;
        if (m.Support.MinionAllResist == 0 && m.Support.MinionFireResist == 0) return damage;
        var parts = HitTypes.HitOf(_monsters[source].VarietyId, projectile).Split(damage);
        return (int)Math.Round(parts.Sum(p => p.Amount * MinionResistanceFactor(m.Support, p.Type)), MidpointRounding.AwayFromZero);
    }

    // Do not explode on expiry, replacement, or a one-shot which bypassed low life.
    private static bool UnstableMinion(Minion m) => m.Life > 0 && m.Life <= m.MaximumLife * LowLifeFraction
        && m.Support.MinionExplosion > 0 && m.Device is null;

    private IEnumerable<byte[]> MinionExplode(Minion m, double now)
    {
        var centre = MinionCell(m, now);
        int damage = (int)Math.Round(m.MaximumLife * (m.Support.MinionExplosion / 100d) * MinionDamageMore(m, now),
            MidpointRounding.AwayFromZero);
        m.Life = 0;
        if (damage <= 0) yield break;
        foreach (var target in MonstersInRadius(centre, MinionAreaRadius(m.Support, InstabilityRadius), now))
            foreach (var msg in HitWith(Poe2SkillKinds.Element.Fire, m, () => DamageMonster(target, damage, now))) yield return msg;
    }

    // Self-damage is continuous. A fractional remainder keeps small-life minions from becoming immune at high tick rates.
    private IEnumerable<byte[]> MinionLegion(Minion m, double now)
    {
        var s = m.Support;
        double elapsed = Math.Max(0, now - m.BurnFrom);
        m.BurnFrom = now;
        if (!s.MinionImmune) m.BurnFraction += elapsed * m.MaximumLife * (s.MinionBurnPerMinute / 6000d)
            * MinionResistanceFactor(s, Poe2DamageType.Fire) * MinionTakenMore(m, now);
        int loss = (int)Math.Min(m.Life, Math.Floor(m.BurnFraction + 1e-8));
        if (loss > 0)
        {
            m.BurnFraction -= loss;
            // A long server tick still crosses the low-life threshold before the continuous burn kills a minion.
            int threshold = (int)(m.MaximumLife * LowLifeFraction);
            m.Life = s.MinionExplosion > 0 && m.Life > threshold ? Math.Max(threshold, m.Life - loss) : m.Life - loss;
            if (m.Life <= 0 || UnstableMinion(m)) yield break;
            yield return InstanceCombatPoe2.LifeUpdate(m.Id, m.Life);
        }
        if (s.MinionDealsNoDamage || now < m.NextIgnite || s.MinionIgniteBase <= 0 || s.MinionIgniteRadius <= 0) yield break;
        m.NextIgnite = now + HoundBurnSeconds;
        double rate = m.MaximumLife * (s.MinionIgniteBase / 100d) * IgnitePerSecond * MinionDamageMore(m, now);
        // Use the common ignite key, so overlapping minions cannot stack a separate DoT per source.
        foreach (var target in MonstersInRadius(MinionCell(m, now), MinionAreaRadius(s, s.MinionIgniteRadius), now))
            foreach (var msg in SpellAddDot(target, "ignite", Poe2DamageType.Fire, rate, now + IgniteSeconds, now, "ignited")) yield return msg;
    }
}
