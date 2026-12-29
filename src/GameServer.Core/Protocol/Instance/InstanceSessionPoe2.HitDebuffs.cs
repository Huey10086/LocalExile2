using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The debuffs an attack's hit puts on a monster beside its ailments, the ones it consumes, and what follows from both
/// (client build 27491293, the rules are KeywordPopups'):
/// <list type="bullet">
/// <item>Blind: 20 % less accuracy and evasion for 4 seconds. Daze: 50 % more stun build-up for 8 seconds. Parried: 50 % more
/// attack damage taken and no evading of attacks for 2 seconds. Maim by the skill's own <c>global_maim_on_hit</c>.</item>
/// <item>Consumption: one benefit a hit, then the monster is immune to that debuff for 1 second. A freeze is consumed once
/// more from a rare monster and twice more from a unique one before it goes.</item>
/// <item>Culling Strike of the skill itself, by the monster's rarity and its life before the hit, and the further dashing
/// strikes at other monsters that can be culled (<c>skill_maximum_culling_dashes</c>).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>These debuffs, consumptions and strikes: on unless <c>Game_POE2_HIT_DEBUFFS=0</c>.</summary>
    public static bool HitDebuffs { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIT_DEBUFFS") != "0";

    public const string BlindBuff = "blinded", DazeBuff = "dazed", ParriedBuff = "parried";
    public const int BlindPercent = 20, DazeStunPercent = 50, ParriedAttackPercent = 50;
    public const double BlindSeconds = 4, DazeSeconds = 8, ParriedSeconds = 2, ConsumeImmunitySeconds = 1;

    /// <summary>The rolls of the debuffs' chances: their own, so that the damage rolls do not move.</summary>
    public Random DebuffRandom { get; set; } = new(193);

    /// <summary>When the player last blocked a hit with Parry.</summary>
    public double LastParry { get; private set; } = double.NegativeInfinity;

    public bool MonsterBlinded(int i, double now) => HasBuff(MonsterId(i), BlindBuff, now);
    public bool MonsterDazed(int i, double now) => HasBuff(MonsterId(i), DazeBuff, now);
    public bool MonsterParried(int i, double now) => HasBuff(MonsterId(i), ParriedBuff, now);

    // Until when a monster is immune to a debuff that was consumed on it, and how often its freeze was consumed (by its end).
    private readonly Dictionary<(int Monster, string Buff), double> _consumedUntil = [];

    // What removes or consumes an ignite does the same to the Flammability of its target, and who is immune to ignite gets none: the
    // official patch notes of 0.3.0 (web; no later change found). The client's texts say nothing of it.
    private void EndFlammability(int i)
    {
        var on = SpellAilmentOf(i).Flammability;
        on.Clear();
        if (FlammabilityShown) Schedule(observationTime, t => ShowFlammability(MonsterId(i), on, t));
    }

    private bool ConsumedLately(int i, string buff, double now) => _consumedUntil.TryGetValue((i, buff), out double until) && now < until;

    // A stat of the hit: the set's with the main one's, and the supports' and the player's.
    private static int HitStat(AttackUse use, int set, string id) => use.Value(set, id) + use.Modifiers.Stats.GetValueOrDefault(id);

    private bool DebuffRolled(int chance) => chance >= 100 || chance > 0 && DebuffRandom.Next(100) < chance;

    // ---- the debuffs ----

    // By monster, what its Blind takes (percent) and whether the player inflicted it.
    private readonly Dictionary<int, (double Percent, bool Own)> _blinds = [];

    // The player's "increased Blind Effect" (virtual_blind_effect_+%): on the Blind it inflicts and on Stolen Sight.
    private double BlindMagnitude(double now, int supports = 0) => Greater(BlindPercent, "blind_effect_+%", BlindPerDarkness(now) + supports);

    internal IEnumerable<byte[]> BlindMonster(int i, double now, uint skillId = 0)
    {
        if (MonsterModStat(i, "cannot_be_blinded") != 0 || GemModifiers(skillId).Stat("cannot_inflict_blind") != 0) return [];
        // KeywordPopups HighAlert: "Unique monsters cannot be Blinded while on High Alert".
        if (_monsters[i].Object.Rarity == MonsterRarity.Unique && MonsterOnHighAlert(i, now)) return [];
        _blindedAt[i] = now;
        // Ours: a weaker one leaves a stronger one's magnitude.
        int supports = GemModifiers(skillId).Stat("blind_effect_+%");
        double percent = _hitBy is null ? BlindMagnitude(now, supports) : BlindPercent * (100 + supports) / 100.0;
        if (MonsterBlinded(i, now) && _blinds.TryGetValue(i, out var had)) percent = Math.Max(percent, had.Percent);
        _blinds[i] = (percent, _hitBy is null);
        int shown = -(int)Math.Round(percent, MidpointRounding.AwayFromZero);
        return [.. ApplyBuff(MonsterId(i), BlindBuff, BlindSeconds * Longer("blind_duration_+%"), now, skillId, values: [shown, shown]),
            .. _hitBy is null && BagStat("apply_haunted_for_x_ms_on_blind") is > 0 and var ms ? Haunt(i, ms / 1000.0, now) : []];
    }

    // What Blind leaves of the i-th monster's accuracy and evasion.
    private double BlindMore(int i, double now) => MonsterBlinded(i, now) ? 1 - _blinds.GetValueOrDefault(i, (BlindPercent, false)).Percent / 100 : 1;

    // "Blind you inflict with Hits against Enemies is also applied to You".
    private IEnumerable<byte[]> BlindBack(int i, double now) => MonsterBlinded(i, now) && S(PassiveStatBag(), "blind_reflected_to_self") != 0
        ? BlindPlayer(now, (int)Math.Round(100 * (1 - BlindMore(i, now)), MidpointRounding.AwayFromZero), BlindSeconds * Longer("blind_duration_+%")) : [];

    // What the player's stats make of the debuffs it inflicts: virtual_blind_effect_+% (0x142709280), virtual_daze_duration_+%. A blind
    // takes 100 % at most.
    private int Greater(int percent, string stat, int supports = 0) =>
        Math.Clamp((int)Math.Round(percent * (1 + ((Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault(stat) : 0) + supports) / 100.0), MidpointRounding.AwayFromZero), 0, 100);
    internal double Longer(string stat) => !Poe2PassiveStats.Enabled ? 1 : Math.Max(0, 1 + PassiveStatBag().GetValueOrDefault(stat) / 100.0);

    // combined_aura_magnitude_+% (0x142797000): every magnitude an aura gives, a banner's with the banners' own increase in the
    // same sum, to the nearest whole number (0x142797000 and the magnitudes that ask it, run).
    private int AuraMagnitude(int value, bool banner = false) => (int)Math.Round(value * AuraFactor(banner), MidpointRounding.AwayFromZero);
    private double AuraFactor(bool banner) => !Poe2PassiveStats.Enabled ? 1 : Math.Max(0, 1 + (PassiveStatBag() is var own
        ? S(own, "aura_effect_+%") + S(own, "non_curse_aura_effect_+%") + (banner ? S(own, "banner_aura_effect_+%") : 0) : 0) / 100.0);

    // The stun build-up a dazed one takes more, in percent.
    private readonly Dictionary<int, int> _dazeStun = [];
    private int DazeStun(int i) => _dazeStun.GetValueOrDefault(i, DazeStunPercent);

    internal IEnumerable<byte[]> DazeMonster(int i, double now, uint skillId = 0, double seconds = DazeSeconds)
    {
        if (MonsterBrokenStance(i, now) > 0) return [];   // "cannot be Dazed again"
        _dazeStun[i] = Greater(DazeStunPercent, "daze_magnitude_+%");
        return ApplyBuff(MonsterId(i), DazeBuff, seconds * Longer("daze_duration_+%"), now, skillId);
    }

    // Its values: attack_damage_taken_+%_final_from_parried and the spell damage's, one of them 50, or the other with
    // parry_applies_spell_damage_debuff_instead, times 1 + parried_magnitude_+% (0x14281c690, 0x14281c7e0).
    internal IEnumerable<byte[]> ParryMonster(int i, double now, uint skillId = 0, double seconds = ParriedSeconds)
    {
        if (ConsumedLately(i, ParriedBuff, now)) return [];
        var stats = CombatStatsLocked(now);
        int more = (int)Math.Round(ParriedAttackPercent * Math.Max(0, 100 + S(stats, "parried_magnitude_+%")) / 100.0, MidpointRounding.AwayFromZero);
        bool spells = S(stats, "parry_applies_spell_damage_debuff_instead") != 0;
        _parriedMore[i] = spells ? (0, more) : (more, 0);
        return [.. ApplyBuff(MonsterId(i), ParriedBuff, seconds, now, skillId, values: [_parriedMore[i].Attack, _parriedMore[i].Spell]), .. BarrierOfParry(stats, now), .. BloodOfParry(i, stats, now)];
    }

    private readonly Dictionary<int, (int Attack, int Spell)> _parriedMore = [];
    internal static readonly (int Attack, int Spell) PlainParried = (ParriedAttackPercent, 0);

    // What a Parried monster takes more of a spell's hit.
    private double ParriedSpellMore(int i, double now) => HitDebuffs && MonsterParried(i, now) ? 1 + _parriedMore.GetValueOrDefault(i, PlainParried).Spell / 100.0 : 1;

    // The Parried debuff's time (0x14281c4f0, 0x14281c1d0): two seconds and parry_duration_ms_+, by the skill's own increases and Parry's.
    private double ParrySeconds(double now)
    {
        var stats = CombatStatsLocked(now);
        int increase = S(stats, "skill_effect_duration_+%") + S(stats, "parry_skill_effect_duration_+%") + S(stats, "parry_skill_effect_duration_+%_per_10_tribute") * S(stats, "tribute") / 10;
        return (ParriedSeconds + S(stats, "parry_duration_ms_+") / 1000.0) * Math.Max(0, 1 + increase / 100.0);
    }

    // ---- what a hit reads before its damage ----

    private const string FreezeEater = "active_skill_consume_enemy_freeze_to_gain_damage_+%_final", CullFlag = "kill_enemy_on_hit_if_under_10%_life",
        CullDashes = "skill_maximum_culling_dashes";

    // "Critical Hits have Culling Strike" (0x142718380).
    private bool CriticalsCull() => Poe2PassiveStats.Enabled && _hitBy is null && S(PassiveStatBag(), "crits_have_culling_strike") != 0;

    // What the hit finds on the monster.
    private readonly record struct HitFinds(bool Culls, bool EatsFreeze, bool Parried, bool EatsShock, double More, int ParriedMore = 0, bool InCullRange = false, bool FullLife = false, double Blood = 0);

    private HitFinds FindOnMonster(AttackUse? use, int set, int i, double now) => use is null || !HitDebuffs ? default
        : new((use.Has(set, CullFlag) || WornFlag(CullFlag)) && InCullRange(i), (use.Own(set, FreezeEater) is not null || Shatters(use, set)) && FrozenForSkills(i, now), MonsterParried(i, now),
            EatsShock(use, set, i, now), (_hitPierced > 0 ? 1 + use.Value(set, "active_skill_projectile_damage_+%_final_if_pierced_enemy") / 100.0 : 1)
                * (MonsterImmobilised(i, now) ? 1 + use.Value(set, VsImmobilised) / 100.0 : 1)
                * (_monsters[i].Object.Rarity is MonsterRarity.Unique ? 1 + use.Value(set, VsUnique) / 100.0 : 1),
            _parriedMore.GetValueOrDefault(i, PlainParried).Attack, InCullRange(i), AtFullLife(i), BloodFound(use, set, i));

    // "Bolts that hit a Frozen enemy Consume the Freeze and cause an explosion of shrapnel" (Fragmentation Rounds' further set).
    private static bool Shatters(AttackUse use, int set) => set == 0 && use.Count > 1 && use.Id(1) == "FragmentationRoundsFreezeShatterPlayer";

    // The hit's "more" from what it finds.
    private static double DebuffMore(AttackUse use, int set, HitFinds found) =>
        (found.More > 0 ? found.More : 1) * (found.Parried ? 1 + found.ParriedMore / 100.0 : 1) * (found.EatsFreeze ? 1 + (use.Own(set, FreezeEater) ?? 0) / 100.0 : 1);

    // ---- after the damage ----

    private IEnumerable<byte[]> AfterDebuffHit(AttackUse use, int set, int i, HitFinds found, double now)
    {
        if (!HitDebuffs) yield break;
        bool culls = found.Culls || found.InCullRange && LastAttackCritical && CriticalsCull();
        if (culls && MonsterTargetable(i, now)) foreach (var m in Cull(i, now)) yield return m;
        if (culls && _monsterLife[i] <= 0)
        {
            foreach (var m in SupportsOnCull(use.Modifiers, i, now)) yield return m;      // also when the blow itself took the rest
            CullOn(use, set, i, now);
            // Killing Palm's quality (a support's: AfterSupportedHit).
            if (use.Value(set, "recover_%_maximum_mana_on_cull") is > 0 and var share)
                foreach (var m in RecoverOnCull(InstanceCombatPoe2.ManaPool, _maximumMana * share / 100.0, now)) yield return m;
        }
        if (found.EatsFreeze)
        {
            foreach (var m in ConsumeFreeze(i, now)) yield return m;
            if (Shatters(use, set)) foreach (var m in AttackArea(use, 1, MonsterCell(i, now), SetRadius(use, 1), now)) yield return m;
        }
        else if (found.EatsShock) foreach (var m in ConsumeShock(use, i, now)) yield return m;
        else if (found.Parried) foreach (var m in ConsumeParried(use, set, i, now)) yield return m;
        foreach (var m in StagStrike(use, set, i, now)) yield return m;
        // "Gain Onslaught for {0} seconds on Killing Blow with Boosted Skills".
        if (_monsterLife[i] <= 0 && use.Boosted)
            foreach (var m in GrantOnslaught(S(PassiveStatBag(), "boosted_skills_grant_onslaught_on_killing_blow_for_x_ms") / 1000.0, now)) yield return m;
        if (use.Perfect && DebuffRolled(use.Modifiers.Stat("chance_to_gain_endurance_charge_on_perfect_timing_hit_%")))   // Perfected Endurance
            foreach (var m in GainSkillCharges(use.SkillId, ChargeTypePoe2.Endurance, 1, now)) yield return m;
        foreach (var m in AfterAmbushStrike(use, i, now)) yield return m;
        if (found.Blood > 0) foreach (var m in HuntBlood(use, i, found.Blood, now)) yield return m;
        foreach (var m in AfterRend(use, set, i, now)) yield return m;
        if (!MonsterTargetable(i, now)) yield break;
        foreach (var m in HandOfChayulaHit(use, i, now)) yield return m;
        uint skill = use.SkillId;
        if (DebuffRolled(HitStat(use, set, "attacks_chance_to_blind_on_hit_%") + HitStat(use, set, "global_chance_to_blind_on_hit_%")))
            foreach (var m in BlindMonster(i, now, skill).Concat(BlindBack(i, now))) yield return m;
        foreach (var m in WeakenToCriticals(i, HitStat(use, set, "apply_X_stacks_of_critical_weakness_on_hit"), skill, now)) yield return m;     // the dash of Shadow Assault's Shade
        // "Boosted Skills have a {0}% chance to Intimidate on hit": for the keyword's 4 seconds.
        if (use.AnyBoost && DebuffRolled(S(CombatStatsLocked(now), "boosted_skills_%_chance_to_intimidate_on_hit")))
            foreach (var m in IntimidateMonster(i, IntimidateSeconds, now, boosted: true)) yield return m;
        if (!use.Has(set, "cannot_daze") && (DebuffRolled(HitStat(use, set, "base_chance_to_daze_%"))
            || found.FullLife && use.Modifiers.Stat("daze_on_hit_vs_enemies_at_full_life") != 0))   // Opening Move
            foreach (var m in DazeMonster(i, now, skill)) yield return m;
        // "Engage applies Parried on Hit while in Off-hand" (Greentusk).
        if (use.Has(set, "base_skill_applies_parry") && !use.Has(set, "base_cannot_apply_parried") && use.Modifiers.Stat("base_cannot_apply_parried") == 0
            || set == 0 && use.Gem.Effect.Id == "EngagePlayer" && OffHandLocal(Greentusk) != 0
            // Raise Shield's own input stat of it (ActiveSkills shield_block: it becomes base_skill_applies_parry).
            || set == 0 && use.Gem.Effect.Id == RaiseShieldEffect && S(CombatStatsLocked(now), "raise_shield_skill_inflicts_parry") != 0)
        {
            bool lately = ConsumedLately(i, ParriedBuff, now);
            foreach (var m in ParryMonster(i, now, skill, ParrySeconds(now)).Concat(WeakenToCriticals(i, S(CombatStatsLocked(now), "apply_X_stacks_of_critical_weakness_on_parry"), skill, now))) yield return m;
            // Shattering Parry: "Supported skills Break {0} Armour when inflicting Parried".
            if (!lately) foreach (var m in BreakArmour(skill, i, use.Modifiers.Stat("apply_X_armour_break_to_targets_when_applying_parry_with_supported_skills"), now)) yield return m;
        }
    }

    private readonly Dictionary<int, List<double>> _freezesConsumed = [];   // by monster, when the player did

    private int FreezesConsumedFrom(int i, double now) => _freezesConsumed.GetValueOrDefault(i)?.Count(at => now - at < 8) ?? 0;

    private void NoteFreezeConsumed(int i, double now)
    {
        if (!_freezesConsumed.TryGetValue(i, out var times)) _freezesConsumed[i] = times = [];
        times.RemoveAll(at => now - at >= 8);
        times.Add(now);
    }

    private const string Greentusk = "local_unique_greentusk";

    // A skill that consumes Parried (Disengage, Fangs of Frost) sets its burst off at the monster it struck (where, ours).
    private IEnumerable<byte[]> ConsumeParried(AttackUse use, int set, int i, double now)
    {
        int own = use.Own(0, "consume_parry_debuff_on_hit_to_gain_X_frenzy_charges") ?? 0, charges = own + use.Modifiers.Stat("consume_parry_debuff_on_hit_to_gain_X_frenzy_charges");   // Frenzied Riposte
        bool consumes = own > 0 || use.OwnFlag(0, "consume_parried_on_hit");
        if (set != 0 || charges <= 0 && !consumes) return [];
        EarnStance(use, blood: true);
        var sent = new List<byte[]>();
        // Greentusk: "Hits do not remove the Parried Debuff while in your Main Hand", "All Hits count as Consuming" it: where the weapon
        // is counts, not which hand strikes.
        if (MainHandLocal(Greentusk) == 0 && !DebuffRolled(S(CombatStatsLocked(now), "chance_to_not_consume_parried_%") + use.Value(0, "chance_to_not_consume_parried_%")))
        {
            sent.AddRange(RemoveBuff(MonsterId(i), ParriedBuff));
            _consumedUntil[(i, ParriedBuff)] = now + ConsumeImmunitySeconds;
            GainAdvantage(use.SkillId, use.Modifiers, now);
        }
        if (charges > 0) sent.AddRange(GainSkillCharges(use.SkillId, ChargeTypePoe2.Frenzy, charges, now));
        if (use.Count < 2 || !consumes) return sent;
        var cell = MonsterCell(i, now);
        double radius = SetRadius(use, 1);
        sent.AddRange(AttackArea(use, 1, cell, radius, now));
        // Disengage's quality: a chance of one more shockwave, a quarter of a second later (0x141e939f7).
        if (DebuffRolled(use.Value(0, "disengage_%_chance_for_additional_shockwave"))) Schedule(now + 0.25, t => AttackArea(use, 1, cell, radius, t));
        if (use.Gem.Is("CreatesGroundEffect"))
            sent.AddRange(AddGround(new("ChilledGround", 0, cell, radius, use.Value(1, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers),
                Hostile: false, Dot: [], Key: $"parried:{use.SkillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0) }, now));
        return sent;
    }

    // ---- dashing strikes ----

    // The further strikes of one use, and when the last one began (a strike that culls several goes on once).
    internal sealed class CullChain
    {
        public int Done;
        public double At = double.NegativeInfinity;
    }

    /// <summary>How far (cells) a strike dashes to its monster: <c>base_melee_dash_range</c>, which the client scales by
    /// nothing with a weapon in hand (0x142801680).</summary>
    internal static int DashRange(Poe2Gems.Gem gem) =>
        HitDebuffs && gem.Is("Strike") && gem.Effect.Sets is [var set, ..] ? Math.Max(0, set.Stats.GetValueOrDefault("base_melee_dash_range")) : 0;

    // Where a dash at the monster ends: within the attack's own maximum distance and melee_dash_placement_added_range.
    private (int X, int Y) DashEnd((int X, int Y) from, (int X, int Y) monster, AttackUse use)
    {
        double gap = Math.Max(1, use.Weapon.Range + use.Value(0, "melee_dash_placement_added_range")), far = Distance(from, monster);
        return far <= gap ? from : AttacksPoe2.MoveEnd(from, (monster.X - from.X, monster.Y - from.Y), far - gap, _walkable);
    }

    private const string MoreByDistance = "base_additional_damage_from_distance_+%_final";

    // "Deals up to {0}% more Damage, based on the distance travelled" (Rake, Tasalio's Charge). The client's dash measures the way from its start on
    // (0x141f303c0 makes the counter 0x142289bc0 when the stat is there) and works out no damage from it. Inferred: that it grows evenly, as Shield
    // Charge's here, and is whole at the skill's base_melee_dash_range.
    private static SkillHit WithDistance(SkillHit hit, (int X, int Y) player)
    {
        if (hit.Use is not { DashedFrom: { } from } use || use.Value(0, "base_melee_dash_range") is not (> 0 and var range)) return hit;
        double more = 1 + use.Value(0, MoreByDistance) / 100.0 * Math.Min(1, Distance(from, player) / range);
        return more == 1 ? hit : hit with
        {
            Minimum = (int)Math.Round(hit.Minimum * more), Maximum = (int)Math.Round(hit.Maximum * more),
            Use = Weaker(use, more) with { More = use.More * more, DashedFrom = null },
        };
    }

    // How far round the aimed cell a dash whose target is dead looks for another (0x14132e5c0).
    private const int OtherPreyCells = 20;

    // The strike's dash is made at its clip's dash_start (0x141f1f840 -> 0x141f1fc60), and only to a living target: when the action's own is dead
    // then, the client looks once for another enemy round the aimed cell (0x141f20f10) and dashes to that one, else he stays where he is. One
    // that dies later changes nothing. Inferred: that it is the nearest one, and that the blow is then at it too. A living one he dashes to where it
    // then is: the real client's palms ended 4 cells short of the place it stood at when he began (2026-12-27, it came towards him).
    private void DashOnlyToTheLiving(AttackUse use, int monster, (int X, int Y) aim, double at) => ScheduleAction(at, t =>
    {
        var from = Walk.Cell(t);
        bool living = _monsterLife[monster] > 0;
        int? other = null;
        double best = OtherPreyCells;
        for (int i = 0; !living && i < _monsters.Count; i++)
            if (MeetsShots(i) && Distance(MonsterCell(i, t), aim) is var off && off <= best) (other, best) = (i, off);
        (int X, int Y)? to = living ? DashEnd(from, MonsterCell(monster, t), use) : null;
        if (other is int next && MonsterCell(next, t) is var cell && cell != from && LineBlockedAt(from, cell) is null)
        {
            double way = Distance(from, cell) - Math.Max(1, use.Weapon.Range + use.Value(0, "melee_dash_placement_added_range"));
            if (way > 0 && way <= DashRange(use.Gem) + PlayerMeleeStep(use.SkillId, use.Combat)) to = DashEnd(from, cell, use);
        }
        for (int k = 0; k < _skillHits.Count; k++)
            if (_skillHits[k] is { Use: { } mine, Carry: var carry } hit && mine.Sequence == use.Sequence && (hit.Target == monster || carry is not null))
                _skillHits[k] = hit with { Target = living || to is null || hit.Target is null ? hit.Target : other, Carry = carry is null ? null : to };
    }, cancellable: true);

    // "Performing additional dashing Strikes to other Cullable targets in range if your target was Culled": the nearest one,
    // an attack's time later (ours).
    private void CullOn(AttackUse use, int set, int culled, double now)
    {
        if (set != 0 || use.Culls is not { } chain || chain.At == now || chain.Done >= use.Value(0, CullDashes)) return;
        var from = Walk.Cell(now);
        int range = DashRange(use.Gem);
        int next = Enumerable.Range(0, _monsters.Count).Where(i => i != culled && !_swingMeets.Contains(i) && MonsterAlive(i) && InCullRange(i) && Distance(from, MonsterCell(i, now)) <= range)
            .OrderBy(i => Distance(from, MonsterCell(i, now))).DefaultIfEmpty(-1).First();
        // "Other Cullable targets in range": a bell of Hollow Focus is one, the nearer goes first.
        var bell = _standing.Where(o => o.Spectral && Distance(from, o.Cell) <= range).MinBy(o => Distance(from, o.Cell));
        if (bell is not null && next >= 0 && Distance(from, bell.Cell) >= Distance(from, MonsterCell(next, now))) bell = null;
        if (next < 0 && bell is null) return;
        (chain.Done, chain.At) = (chain.Done + 1, now);
        var (min, max) = use.Damage(0);
        var cell = bell?.Cell ?? MonsterCell(next, now);
        double at = now + Math.Max(0.05, use.Seconds);
        _skillHits.Add(new(at, cell, bell is null ? next : null, StrikeRadius + StrikeSlack, true, min, max, 0, DashEnd(from, cell, use), range, Use: use, Set: 0));
        _attackFreeAt = Math.Max(_attackFreeAt, at);
    }

    // ---- Disengage ----

    // "causes Strikes and Projectiles to miss you while jumping" (Disengage; no stat of its data says so). The jump is from the
    // use to the contact, where this server lands it. A strike is a monster's own melee blow; a kit's move has an effect.
    private const string EvasiveLeap = "DisengagePlayer";
    private double _missedUntil = double.NegativeInfinity;

    private bool MissesLeap(World.Poe2Monsters.Attack attack, double now) =>
        HitDebuffs && now < _missedUntil && (attack.Projectile is not null || attack.Effect is null);

    // ---- Parry ----

    // Percent, for the next projectile attack and the next melee attack.
    private int _afterParry, _meleeAfterParry;

    private int TakeAfterParry(Poe2Gems.Gem gem)
    {
        if (!gem.Effect.Is("Attack")) return 0;
        int increase = 0;
        if (gem.Effect.Is("Projectile")) (increase, _afterParry) = (_afterParry, 0);
        if (gem.Effect.Is("Melee")) (increase, _meleeAfterParry) = (increase + _meleeAfterParry, 0);
        return increase;
    }

    // is_active_blocking: the raised shield, not a parry (ours).
    internal bool ActiveBlocking => _block is not null && !Parrying;

    internal bool Parrying => _block is { Effect: { } effect } && effect.Id.StartsWith("Parry", StringComparison.Ordinal);

    // "Block and retaliate against an enemy Hit, leaving them off balance and inflicting the Parried Debuff": the blow back at a
    // monster that struck from near, and at all others in its sweep: it is an area ("a quick sweep"), the damage pattern of the clip the client ends
    // the channel with (PerfectParryEnd), as wide as the skill's area makes it, at that clip's contact. It goes towards the one parried, who is struck
    // wherever he stands (both inferred). A shot is only blocked: the client dashes at an enemy only from Ready Stance (is_readied without
    // parry_cant_dash, build 27643583 0x141efec60, 0x141efebb0), and that is not ported.
    private void StrikeBackFromParry(int monster, bool near, double now)
    {
        LastParry = now;
        // "Successfully Parrying a Melee Hit grants {0}% increased damage to your next Projectile Attack": till it is used.
        if (near) _afterParry = S(CombatStatsLocked(now), "parry_successfully_parrying_melee_attack_gives_damage_+%_to_your_next_ranged_attack");
        else _meleeAfterParry = S(CombatStatsLocked(now), "parry_successfully_parrying_projectile_gives_damage_+%_to_your_next_melee_attack");
        // "Infinite Parry Range" (0x1427f3240): the blow back reaches a shooter too.
        near |= Poe2PassiveStats.Enabled && S(PassiveStatBag(), "infinite_active_block_distance") != 0;
        if (!near || BlockingGem is not { } gem || gem.At(BlockingSkillLevel)?.Combat is not { } combat) return;
        // A shield's own weapon damage is what the skill's level gives (InstanceGemsPoe2.OwnHand), which is none for Parry: its
        // damage is what the shield's armour and evasion add.
        var hand = gem.Is("ShieldSkill") ? Poe2StartingSkills.WeaponStats(0, 0, combat.AttackTimeMs, Poe2StartingSkills.UnarmedAttackDistance)
            : Poe2StartingSkills.MainHandStats(ClassRow, OffHandWeapon is { Weapon: not null } blade ? blade : MainHand);
        var weapon = AttackPoe2.Of(new GrantedSkillPoe2(Poe2StartingSkills.BlockingSkillId, 0, 0, hand)) ?? new AttackPoe2(0, 0, combat.AttackTimeMs, Poe2StartingSkills.UnarmedAttackDistance);
        _ = NoteSkillUse(Poe2StartingSkills.BlockingSkillId, now, strikes: true).ToList();
        var use = WithPlayerDamage(new AttackUse(Poe2StartingSkills.BlockingSkillId, gem, combat, weapon, BlockingModifiers(), false), now, hand);
        var (min, max) = use.Damage(0);
        int stun = combat.Hits is [var hit, ..] && !StunIsFreeze(use.FlagsOf(0), now) ? hit.Stun : 0;
        double seconds = combat.AttackTimeMs / 1000.0;
        string clip = gem.Effect.Id + "|end";
        int range = weapon.Range + use.Value(0, "melee_strike_bonus_attack_distance");
        double area = use.Modifiers.RadiusMultiplierPlus(S(CombatStatsLocked(now), "parry_area_of_effect_+%"));
        Schedule(now + PlayerContact(clip, use.SkillId, seconds, 0), t =>
        {
            var (from, foe) = (Walk.Cell(t), MonsterCell(monster, t));
            // The clip has two patterns, a quarter circle and a strip ahead: whom one struck the other leaves out (the set of the action's +0x760, 0x141efe930).
            var (patterns, gap) = PlayerClips.Swing(ClassRow.ObjectType, clip, MainHand?.Stance, OffHand?.Stance, seconds);
            if (patterns is null) Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {clip} swing", gap!);
            PlayerSwing? swing = patterns is null || foe == from ? null : new(patterns, range, (foe.X - from.X, foe.Y - from.Y), area);
            return Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && (i == monster || swing is not null && Swings(swing, from, i, t))).ToList()
                .SelectMany(i => HitMonster(i, min, max, stun, from, melee: true, t, use, 0)).ToList();
        });
    }
}
