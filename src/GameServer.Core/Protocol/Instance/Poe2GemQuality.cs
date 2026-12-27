using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

internal static class Poe2GemQuality
{
    internal const string Key = "supported_active_skill_gem_quality_%";

    internal static void Apply(Poe2Gems.Gem skill, SkillModifiers m, int quality)
    {
        var entry = skill.QualityIndex?.Value.Find(skill.Effect);
        // A single set can be addressed explicitly. Never broaden a subset of a multi-part skill.
        if (entry is null || entry.Sets.Length > 0 && !(entry.Sets is [0] && skill.Effect.Sets?.Count == 1))
        {
            m.Unapplied.Add(Key);
            return;
        }
        bool complete = true;
        foreach (var (stat, permille) in entry.Bonuses)
        {
            // The table stores thousandths of one stat unit per quality point. Scale the
            // combined quality once, before any other support multiplies this value.
            // A duplicate final stat on the active effect needs merging at its original
            // source, not another independent "more" multiplier.
            if (stat.EndsWith("_+%_final", StringComparison.Ordinal)
                && (skill.Effect.Sets?.Any(s => s.Stats.ContainsKey(stat)) == true
                    || skill.Levels.Any(l => l.Combat?.Sets?.Any(s => s.Stats.ContainsKey(stat)) == true)))
            {
                complete = false;
                continue;
            }
            long scaled = (long)permille * quality / 1000;
            if (scaled is < int.MinValue or > int.MaxValue) { complete = false; continue; }
            int value = (int)scaled;
            double more = Math.Max(0, 1 + value / 100d);
            switch (stat)
            {
                case "active_skill_base_area_of_effect_radius" when skill.Levels.Any(l => l.Combat?.Hits.Any(h => h.Radius > 0) == true):
                    m.QualityRadiusAdded += value;
                    break;
                case "base_skill_effect_duration" when skill.Levels.Any(l => l.Combat?.DurationMs > 0):
                    m.QualityDurationMs += value;
                    break;
                case "base_number_of_projectiles": m.AdditionalProjectiles += value; break;
                case "active_skill_area_of_effect_+%_final": m.AreaMore *= more; break;
                case "active_skill_cast_speed_+%_final": m.CastSpeedMore *= more; break;
                case "active_skill_damage_+%_final": m.More.Add(new(value)); break;
                case "active_skill_lightning_damage_+%_final": m.More.Add(new(value, DamageTypeSet.Lightning)); break;
                case "active_skill_physical_damage_+%_final": m.More.Add(new(value, DamageTypeSet.Physical)); break;
                case "active_skill_hit_damage_stun_multiplier_+%_final": m.HitStunMore *= more; break;
                case "active_skill_hit_damage_freeze_multiplier_+%_final": m.FreezeBuildupMore *= more; break;
                case "active_skill_critical_strike_chance_+%_final": m.CriticalChanceMore *= more; break;
                case "active_skill_ignite_chance_+%_final": Multiply(m.AilmentChanceMore, AilmentPoe2.Ignite, more); break;
                case "active_skill_shock_chance_+%_final": Multiply(m.AilmentChanceMore, AilmentPoe2.Shock, more); break;
                case "active_skill_poison_effect_+%_final": Multiply(m.AilmentEffectMore, AilmentPoe2.Poison, more); break;
                case "active_skill_bleeding_effect_+%_final": Multiply(m.AilmentEffectMore, AilmentPoe2.Bleed, more); break;
                case "active_skill_chill_effect_+%_final": Multiply(m.AilmentEffectMore, AilmentPoe2.Chill, more); break;
                case "active_skill_shock_effect_+%_final": Multiply(m.AilmentEffectMore, AilmentPoe2.Shock, more); break;
                case "active_skill_base_physical_damage_%_to_gain_as_cold":
                    m.Gain[(DamageType.Physical, DamageType.Cold)] = m.Gain.GetValueOrDefault((DamageType.Physical, DamageType.Cold)) + value;
                    break;
                case "active_skill_base_all_damage_%_to_gain_as_chaos":
                    m.Gain[(null, DamageType.Chaos)] = m.Gain.GetValueOrDefault((null, DamageType.Chaos)) + value;
                    break;
                case "active_skill_minion_damage_+%_final" or "active_skill_minion_life_+%_final"
                    or "base_cooldown_speed_+%" or "base_cast_speed_+%" or "attack_speed_+%"
                    or "base_projectile_speed_+%" or "number_of_chains" or "skill_effect_duration_+%"
                    or "shock_effect_+%" or "chill_effect_+%" or "shock_duration_+%" or "slam_aftershock_chance_%"
                    or "recover_%_maximum_mana_on_cull" or "recover_%_maximum_life_on_cull"
                    or "base_skill_area_of_effect_+%" or "base_chance_to_pierce_%":
                    SupportsPoe2.ApplyStat(m, stat, value);
                    break;
                default: complete = false; break;
            }
        }
        if (!complete) m.Unapplied.Add(Key);
    }

    // SkillCast.Stat reads constant + level values independently of Hit.Radius and DurationMs.
    // Add the same flat bonus once to the level side only, on sets that actually define the stat.
    internal static Poe2Gems.Combat? ApplySets(Poe2Gems.Gem skill, Poe2Gems.Combat? combat, SkillModifiers m)
    {
        if (combat?.Sets is null || m.QualityRadiusAdded == 0 && m.QualityDurationMs == 0) return combat;
        Poe2Gems.LevelSet Adjust(Poe2Gems.LevelSet level)
        {
            var stats = new Dictionary<string, int>(level.Stats);
            void Add(string id, int amount)
            {
                if (amount != 0 && (stats.ContainsKey(id) || skill.Effect.Sets is { } sets
                    && level.Set >= 0 && level.Set < sets.Count && sets[level.Set].Stats.ContainsKey(id)))
                    stats[id] = stats.GetValueOrDefault(id) + amount;
            }
            Add("active_skill_base_area_of_effect_radius", m.QualityRadiusAdded);
            Add("base_skill_effect_duration", m.QualityDurationMs);
            return level with { Stats = stats };
        }
        return combat with { Sets = [.. combat.Sets.Select(Adjust)] };
    }

    private static void Multiply(Dictionary<AilmentPoe2, double> values, AilmentPoe2 kind, double more) =>
        values[kind] = values.GetValueOrDefault(kind, 1) * more;
}
