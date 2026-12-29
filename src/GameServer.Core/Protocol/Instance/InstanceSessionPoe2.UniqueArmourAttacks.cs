using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lines of unique helmets and gloves that change a hit by its target, or a melee skill: Heatshiver's fire damage from cold by the
/// chill, Atziri's Acuity's Blood Loss, Caged Mammoth's jagged ground under aftershocks and its shorter fuse.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants JaggedGroundBaseDurationMs: the client takes it for a slam's jagged ground without a duration of the
    /// skill's own (0x1427b4bce).</summary>
    public const int JaggedGroundMs = 4000;

    // "Gain {0}% of Cold damage as Extra Fire damage per 1% Chill Magnitude on enemy": the percent on the i-th monster, for the chill
    // on it before the hit. The magnitude is the chill's own, not what the monster's rarity leaves of its slow (inferred); no
    // calculator of the client works it out, it only knows the stat as one that asks for the target (0x1427ac1e5).
    private const string FireOfCold = "non_skill_base_cold_damage_%_to_gain_as_fire";

    private int ColdGainedAsFire(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(CombatStatsLocked(now), "non_skill_cold_damage_%_to_gain_as_fire_per_1%_chill_effect_on_enemy") is not (not 0 and var each)) return 0;
        return (int)(each * MonsterChillMagnitude(i, now) * 100 + 1e-6);
    }

    // The share of a hit on a monster that is Blood Loss: "{0}% of Physical damage dealt by your Hits causes Blood Loss", of what the
    // hit takes of its life, for its physical part.
    private double HitBloodShare(double physicalShare) =>
        Poe2PassiveStats.Enabled ? physicalShare * S(PassiveStatBag(), "%_of_physical_hit_damage_you_deal_causes_additional_blood_loss") / 100.0 : 0;

    // The worn items' stats the client itself asks the player for, beside those of the sheet (Stats row + 1): looks, and the way a hit's
    // knockback goes, which it works out from the hit's angle on its own (0x14222f44c). Whom it asks was read for the knockback, the extra
    // gore and the extra blood (0x1419b5ce4, 0x1419b5cb2); the Lineage limit (0x140535de4); that the others are asked of the player too is inferred.
    // A class of its own: other static fields of the session are made of it.
    private static class Shown
    {
        public static readonly (string Stat, uint Key)[] Stats =
        [
            (KnockbackReversed, Poe2Build.Stat(0xa0f)), ("extra_gore", Poe2Build.Stat(0x422)), ("blood_price_extra_blood", Poe2Build.Stat(0x6a95)), ("use_thunderfist_art_variation", Poe2Build.Stat(0x58b4)),
            ("cannon_ball_footsteps", Poe2Build.Stat(0x588c)), ("footstep_effect_variation", Poe2Build.Stat(0x54a)), ("lightning_coil_replace_damage_hit_effect_index", Poe2Build.Stat(0x595e)),
            ("has_gloomform_visuals", Poe2Build.Stat(0x6af6)), ("banished_knight_armour_break_art_variation", Poe2Build.Stat(0x2276)), ("unique_kingsguard_endurance_art_variation", Poe2Build.Stat(0x697b)),
            // Global item visual selectors from Stats and Mods. Keep them in the hand update's
            // removal list too, so swapping sets cannot leave an old effect on the character.
            ("power_siphon_unique_elemental_art_variation", Poe2Build.Stat(0x56e4)),
            ("visual_use_power_charges_elemental_epk", Poe2Build.Stat(0x56e5)),
            ("bluetongue_sword_glows_blue", Poe2Build.Stat(0x69ab)),
            ("mace_fire_skills_are_blue", Poe2Build.Stat(0x6405)),
            ("discipline_art_variation", Poe2Build.Stat(0x620a)),
            ("totem_art_variation_from_ancestral_commander_unique", Poe2Build.Stat(0x6bf6)),
            ("base_is_floating", Poe2Build.Stat(0x4ce2)),
            ("enable_unfettered_authority_roll_variation", Poe2Build.Stat(0x64f1)),
            ("spotlight_marked_targets_and_self_while_not_in_stealth", Poe2Build.Stat(0x7250)),
            ("use_unique_blackflame_ignite_effect", Poe2Build.Stat(0x301e)),
            ("parry_skill_art_variation_from_item", Poe2Build.Stat(0x55b5)),
            ("unique_reveal_weakness_art_variation", Poe2Build.Stat(0x6a48)),
            ("rathpith_surge", Poe2Build.Stat(0x5562)),
            ("feast_of_entropy_surge", Poe2Build.Stat(0x4cf3)),
            (LineageLimit, Poe2Build.Stat(0x4cfd)), (ConstantLifeFlasks, Poe2Build.Stat(0x60e3)),
            (Wayfarer, Poe2Build.Stat(0x6bf0)), (WaypointsVisited, Poe2Build.Stat(0x6b93)),
        ];
        public static readonly uint[] Keys = Poe2Build.Is100 ? [.. Stats.Select(s => s.Key)] : [];
    }

    private const string KnockbackReversed = "enemy_knockback_direction_is_reversed";

    private IEnumerable<(uint Key, int Value)> WornShown()
    {
        if (!Poe2PassiveStats.Enabled || !Poe2Build.Is100) return [];
        var bag = PassiveStatBag();
        // Several independent lines of Rathpith Globe carry the same boolean selector.
        return [.. Shown.Stats.Select(s => (s.Key, s.Stat == "rathpith_surge" ? Math.Min(1, S(bag, s.Stat)) : S(bag, s.Stat)))
            .Where(s => s.Item2 != 0)];
    }

    // Where a hit's knockback moves the monster: the other way with "Knockback direction is reversed" (0x14222f5c7 negates both parts). The
    // message keeps the hit's own angle, which the client turns round by the player's stat.
    private (int X, int Y) KnockbackWay((int X, int Y) offset) => WornFlag(KnockbackReversed) ? (-offset.X, -offset.Y) : offset;

    // "Inflict Sundered Armour on Knocking back enemies with Fully Broken Armour": after the hit that knocks back (inferred).
    private void KnockedBack(int i, uint skillId, double now)
    {
        if (!WornFlag("inflict_sundered_armour_on_knock_back") || !MonsterArmourFullyBroken(i, now)) return;
        Schedule(now, t => MonsterAlive(i) && MonsterArmourFullyBroken(i, t) ? SunderArmour(i, skillId, t) : []);
    }

    // "Aftershocks of Slam skills have {0}% chance to create Jagged Ground" (the client's 0x141e772bc: a slam's, unless the skill
    // cannot create any).
    private bool AftershockLeavesJagged(AttackUse use) => Poe2PassiveStats.Enabled && !use.Has(0, "cannot_create_jagged_ground")
        && Chance(S(PassiveStatBag(), "aftershocks_create_jagged_ground_chance_%"));

    // "Drop Shocked Ground while moving, lasting 8 seconds": the text gives the time alone. How wide a patch is and how far apart they lie is
    // not in the data: as a monster's own trail of the same ground (inferred), and none goes before its time.
    private const double PlayerTrailSeconds = 8;
    private (double At, (int X, int Y) Where)? _playerTrail;

    private void PlayerTrailTick(double now)
    {
        int burns = GroundEffectsEnabled && Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "unique_boots_secondary_ground_ignite_while_moving_base_fire_damage_%_of_life") : 0;
        bool shocks = GroundEffectsEnabled && WornFlag("unique_boots_secondary_ground_shock_while_moving");
        if (_playerLife <= 0 || !shocks && burns <= 0) { _playerTrail = null; return; }
        var p = Walk.Cell(now);
        if (_playerTrail is not { } last) { _playerTrail = (now, p); return; }
        if (now - last.At < Poe2MonsterModEffects.TrailSeconds || Distance(p, last.Where) < Poe2MonsterModEffects.TrailStepCells) return;
        _playerTrail = (now, p);
        void Drop(string type, string key, Func<int, double, IEnumerable<byte[]>>? stand = null)
        {
            var spec = new GroundSpecPoe2(type, 0, last.Where, AreaCells(Poe2MonsterModEffects.TrailRadiusUnits), PlayerTrailSeconds, Hostile: false, Dot: [],
                Key: key, Limit: (int)Math.Ceiling(PlayerTrailSeconds / Poe2MonsterModEffects.TrailSeconds) + 1) { Stand = stand };
            Schedule(now, t => AddGround(spec, t));
        }
        if (shocks) Drop("ShockedGround", "trail:player");
        // "Drop Ignited Ground while moving, which lasts 8 seconds and Ignites as though dealing Fire Damage equal to {0}% of your maximum Life".
        if (burns > 0) Drop("IgnitedGround", "trail:player:fire", (i, t) => ApplyHitAilments(0, _ => 0, f => f == OnIgnitedGround, new SkillModifiers(), i,
            [(Poe2DamageType.Fire, Math.Max(1, (int)Math.Round(_maximumLife * (double)burns / 100)))], t, attack: false));
    }

    // "Warcries Explode Corpses dealing {0}% of their Life as Physical Damage": each corpse in the warcry's area. No increase of the player's
    // counts for a share of a corpse's life, and the area of one explosion is that of Detonate Dead, the one explosion of a corpse whose
    // radius the data has (both inferred).
    private IEnumerable<byte[]> WarcryExplodesCorpses(uint skillId, (int X, int Y) at, double radius, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "corpses_in_your_area_of_effect_explode_dealing_%_maximum_life_physical_damage_on_warcry") is not (> 0 and var share)) yield break;
        double wide = AreaCells(CorpseExplosionUnits) + AreaSlack;
        foreach (var corpse in AllCorpses(now).Where(c => Distance(c.Cell, at) <= radius).ToList())
        {
            foreach (var m in UseCorpse(corpse, now)) yield return m;
            double physical = corpse.Life * (double)share / 100;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i) || !InArea(i, corpse.Cell, wide, now)) continue;
                NoteHitSkill(i, skillId);
                Provoke(i);
                var parts = new DamagePoe2 { Physical = physical };
                if (CombatRules) parts = MitigateAttack(i, skillId, new AttackRoll((int)Math.Round(physical), 0, null), parts, now);
                foreach (var m in DamageMonster(i, WholeHit(parts.Total), now, mitigated: CombatRules)) yield return m;
            }
        }
    }

    /// <summary>Detonate Dead's active_skill_base_area_of_effect_radius.</summary>
    public const int CorpseExplosionUnits = 26;

    // melee_skill_detonation_time_+% of a melee skill, in the same sum as skill_detonation_time_+% (0x1428221e0).
    private int MeleeFuse(Poe2Gems.Gem gem) => Poe2PassiveStats.Enabled && IsMelee(gem) ? S(PassiveStatBag(), "melee_skill_detonation_time_+%") : 0;

    // The client's action counts the fuse by the skill's record.
    private GrantedSkillPoe2? WithFuse(GrantedSkillPoe2? skill)
    {
        if (skill?.SkillStats?.Any(s => s.Key == Poe2SkillRecordStats.DetonationTimeStat) != true || GemOf(skill.Id) is not { Gem: var gem } || !gem.Effect.Is("Attack")
            || gem.Effect.Sets is not [var first, ..] || first.Stats.GetValueOrDefault("base_skill_detonation_time") is not (> 0 and var ms)) return skill;
        int fuse = FuseMs(GemModifiers(skill.Id), ms, MeleeFuse(gem));
        return skill with { SkillStats = [.. skill.SkillStats.Select(s => s.Key == Poe2SkillRecordStats.DetonationTimeStat ? (s.Key, fuse) : s)] };
    }
}
