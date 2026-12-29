using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the quality of some gems gives the player as long as it is on, beyond what the gem itself does (gems.json quality and altQuality,
/// the latter with Advanced Thaumaturgy): Arctic Armour's armour for each of its stages, Cast on Critical's critical chance, Grim Bargain's
/// away from maximum Darkness, Magma Barrier's maximum block, Time of Need's life regeneration, Alchemist's Boon's speeds while a flask
/// works, a Herald's damage of its own kind, Blood Rage's damage after a Frenzy Charge was consumed. And where a skill's own quality lies elsewhere than what it raises: a later stat
/// set, the effect a trap or a palm sets off, a crossbow's bolt (their further quality). Toxic Growth's further quality is an increase of
/// its poisons' duration, in the one sum of them (PoisonOf).
/// <para>Inferred: Blood Rage's counts for all the player's damage; it deals none itself.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether these qualities count (<c>Game_POE2_QUALITY_GIFTS=0</c>: they do nothing).</summary>
    public static bool QualityGifts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_QUALITY_GIFTS") != "0";

    private sealed record QualityGift(string Effect, string Own, string Stat, uint Key, Func<InstanceSessionPoe2, double, int> Times, bool Persistent = true);

    private static readonly QualityGift[] Gifts =
    [
        new(ArcticArmourEffect, "arctic_armour_armour_granted_+%_per_stage", "physical_damage_reduction_rating_+%", 0x70, (s, _) => s._arcticStages),
        new("MetaCastOnCritPlayer", "cast_on_crit_global_critical_hit_chance_granted_+%", "critical_strike_chance_+%", 0x220, (_, _) => 1),
        new(GrimBargainEffect, "skill_buff_grants_critical_strike_chance_+%_while_not_at_maximum_darkness", "critical_strike_chance_+%", 0x220,
            (s, now) => 1 - PlayerStateOf["is_at_maximum_darkness"](s, now)),
        new(MagmaBarrier, "magma_barrier_maximum_block_chance_granted_%", "additional_maximum_block_%", 0x1e1, (_, _) => 1),
        new("TimeOfNeedPlayer", "time_of_need_global_life_regeneration_rate_granted_+%", "life_regeneration_rate_+%", 0x919, (_, _) => 1),
        new(AlchemistsBoonEffect, "alchemists_boon_attack_speed_granted_+%_during_life_flask", "attack_speed_+%", 71, (s, now) => PlayerStateOf["using_life_flask"](s, now)),
        new(AlchemistsBoonEffect, "alchemists_boon_cast_speed_granted_+%_during_mana_flask", "base_cast_speed_+%", 215, (s, now) => PlayerStateOf["using_mana_flask"](s, now)),
        new(ThunderEffect, "herald_of_thunder_lightning_damage_+%", "lightning_damage_+%", 57, (_, _) => 1),
        new(IceEffect, "herald_of_ice_cold_damage_+%", "cold_damage_+%", 50, (_, _) => 1),
        new(AshEffect, "herald_of_ash_fire_damage_+%", "fire_damage_+%", 43, (_, _) => 1),
        new(BloodEffect, "herald_of_blood_global_physical_damage_granted_+%", "physical_damage_+%", 27, (_, _) => 1),
        new(BloodRage, "damage_+%_if_consumed_frenzy_charge_recently", "damage_+%", 25, (s, now) => s.ChargesConsumed(ChargeTypePoe2.Frenzy, RecentlySeconds, now) > 0 ? 1 : 0, Persistent: false),
    ];

    // A limit the first stat set has and the quality raises in a later one (Tornado Shot, Storm Lance; the latter's in both of its later sets).
    private static int WithFurtherSets(AttackUse use, string stat) => use.Value(0, stat) + (!QualityGifts || use.Ammo ? 0
        : Enumerable.Range(1, Math.Max(0, (use.Gem.Effect.Sets?.Count ?? 1) - 1)).Select(set => use.Gem.Effect.Own(use.Combat, set, stat) ?? 0).DefaultIfEmpty().Max());

    // A skill's own increase of an ailment's duration, in the one sum with the player's and the supports': Stormcaller Arrow's quality
    // (shocks), Shattering Concoction (freezes). The supports' alone is in the skill's modifiers already.
    private int OwnAilmentDuration(uint skillId, AilmentPoe2 ailment)
    {
        if (!QualityGifts || skillId == 0 || _hitBy is not null || ailment switch
            {
                AilmentPoe2.Shock => "shock_duration_+%", AilmentPoe2.Freeze => "freeze_duration_+%", AilmentPoe2.Ignite => "ignite_duration_+%",
                AilmentPoe2.Chill => "chill_duration_+%", _ => null,
            } is not { } id) return 0;
        return SkillStatBag(skillId).GetValueOrDefault(id) - GemModifiers(skillId).Stat(id);
    }

    // "{0}% increased Damage against Frozen Enemies" of the skill itself, in the one sum of its increases: the further quality of Escape Shot,
    // Comet, Frostflame Nova and Skyfall.
    private int OwnVersusFrozen(uint skillId, int i, double now)
    {
        const string stat = "damage_+%_vs_frozen_enemies";
        return QualityGifts && skillId != 0 && _hitBy is null && FrozenForSkills(i, now) ? SkillStatBag(skillId).GetValueOrDefault(stat) - GemModifiers(skillId).Stat(stat) : 0;
    }

    private IEnumerable<byte[]> QualityGiftsTick(double now)
    {
        if (!QualityGifts) return [];
        List<(string Id, uint Key, int Value)>? given = null;
        foreach (var gift in Gifts)
        {
            if (_playerLife <= 0 || !_gems.Values.Any(g => g.Gem.Quality > 0 && g.Gem.Effect.Id == gift.Effect)) continue;
            var own = gift.Persistent ? StatsWhileOn(gift.Effect) : SocketedSkill(gift.Effect) is uint skill ? SkillStatBag(skill) : null;
            if (own?.GetValueOrDefault(gift.Own) is not (int value and not 0) || value * gift.Times(this, now) is not (var gives and not 0)) continue;
            (given ??= []).Add((gift.Stat, gift.Key, gives));
        }
        return GiveSpiritStats("quality", now, given is null ? [] : [.. given]);
    }
}
