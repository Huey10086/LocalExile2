using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a magic or rare monster's modifiers and the auras on it make of its hits on the player
/// (Agents/docs/poe2-damage-order.md, "What a monster's modifiers do"). The hit's own types and stats are its skill's and its variety's
/// (monster-hit-types.json); these come on top.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a monster's hits carry its modifiers' ailments, stun, accuracy and types (Game_POE2_MONSTER_HIT_MODIFIERS=0: not).</summary>
    public bool MonsterHitModifiers { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HIT_MODIFIERS") != "0";

    private static readonly string[] HitModifierStats =
    [
        "global_poison_on_hit", "global_bleed_on_hit", "all_damage_can_ignite", "always_ignite", "all_damage_can_chill", "chill_minimum_slow_%",
        "all_damage_can_shock", "always_shock", "hit_damage_stun_multiplier_+%", "armour_break_physical_damage_%_dealt_as_armour_break",
    ];

    internal static readonly (string Stat, Poe2DamageType Type)[] GainedTypes =
    [
        ("non_skill_base_all_damage_%_to_gain_as_fire", Poe2DamageType.Fire), ("non_skill_base_all_damage_%_to_gain_as_cold", Poe2DamageType.Cold),
        ("non_skill_base_all_damage_%_to_gain_as_lightning", Poe2DamageType.Lightning), ("non_skill_base_all_damage_%_to_gain_as_chaos", Poe2DamageType.Chaos),
    ];

    /// <summary>The distance (metres) over which a rare's projectiles gain their damage: none to the first, all from the second. The modifier's
    /// text names no distance; this is what the Deadeye's stat of the same form says (inferred).</summary>
    public const double FarShotFrom = 3.5, FarShotTo = 7;

    // "Projectiles gain Damage as they travel farther, dealing up to {0}% increased Damage": in the sum of the monster's increases.
    private Poe2Monsters.Attack Flown(int i, Poe2Monsters.Attack attack, double cells)
    {
        int most = MonsterHitModifiers ? ModAndAuraStat(i, "projectile_damage_+%_max_as_distance_travelled_increases") : 0;
        double share = Math.Clamp((cells / AreaCells(10) - FarShotFrom) / (FarShotTo - FarShotFrom), 0, 1);
        if (most == 0 || share == 0) return attack;
        double more = Poe2MonsterModEffects.IncreasedMore(ModAndAuraStat(i, "damage_+%") + ModAndAuraStat(i, "physical_damage_+%"), (int)Math.Round(most * share));
        int min = (int)Math.Round(attack.MinimumDamage * more, MidpointRounding.AwayFromZero);
        return attack with { MinimumDamage = min, MaximumDamage = Math.Max(min, (int)Math.Round(attack.MaximumDamage * more, MidpointRounding.AwayFromZero)) };
    }

    // The volley of the i-th monster's skill with its modifier's additional projectiles.
    private Poe2MonsterVolley VolleyOf(int i, Poe2MonsterVolley volley) =>
        Poe2MonsterRarity.SkillModifiers && MonsterModStat(i, "number_of_additional_projectiles") is not 0 and var more ? volley.WithMore?.Invoke(more) ?? volley : volley;

    // How much more area the i-th monster's skills have (percent).
    private int MonsterMoreArea(int i) => Poe2MonsterRarity.SkillModifiers ? MonsterModStat(i, "rare_monster_mod_area_of_effect_+%_final") : 0;

    // The critical damage bonus of a hit on the i-th monster: "Hits against it have {0}% reduced Critical Damage Bonus" multiplies the finished
    // bonus (by Path of Building; the client has the target's sum apart, 0x142707fb0, and nothing that joins the two).
    private int CriticalBonusOn(int i, int bonus) => MonsterHitModifiers && MonsterModStat(i, "base_self_critical_strike_multiplier_-%") is > 0 and var less
        ? (int)Math.Round(bonus * Math.Max(0, 1 - less / 100.0), MidpointRounding.AwayFromZero) : bonus;

    // What is left of life or mana leeched from the i-th monster: its level's resistance and its modifier's, each of what the other leaves
    // (inferred: the client has no reader of the modifier's stats).
    private double LeechedFrom(int i, string pool, double now) => Poe2CombatRules.LeechFactor(MonsterLeechResistance(i))
        * (pool == "life" ? RavenousLeech(i, now) : 1)
        * (MonsterHitModifiers ? Poe2CombatRules.LeechFactor(MonsterModStat(i, pool + "_leeched_from_-permyriad")) : 1);

    // The kind of a hit of the i-th monster's attack.
    private Poe2HitTypes.Hit HitKindOf(int i, Poe2Monsters.Attack attack)
    {
        var hit = attack.HitProfile ?? HitTypes.HitOf(_monsters[i].VarietyId, attack.Projectile is not null, attack.Effect);
        if (!MonsterHitModifiers || _monsters[i].Rolled is null && !_auraOn.ContainsKey(i)) return hit;
        Dictionary<string, int>? stats = null;
        foreach (string stat in HitModifierStats)
            if (ModAndAuraStat(i, stat) is not 0 and var value) (stats ??= new(hit.Stats))[stat] = hit.Stat(stat) + value;
        // Only what is in the amount of the hit already (Poe2MonsterRarity.With): its own, not an aura's.
        var gained = GainedTypes.Select(g => (g.Type, Percent: MonsterModStat(i, g.Stat))).Where(g => g.Percent > 0).ToList();
        return stats is null && gained.Count == 0 ? hit : hit with { Stats = stats ?? hit.Stats, Gained = gained };
    }
}
