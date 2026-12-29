using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Elemental ailments in a basic form (K1, PORTING-POE2.md wave 62), from the spells' hits: cold chills (the monster
/// acts and walks slower) and builds up freeze (a frozen monster stands and does nothing), lightning may shock (more
/// damage taken, from any hit), fire may ignite (a burn). The threshold is the client's (<see cref="MonsterAilmentThreshold"/>);
/// the numbers are GameConstants' (<see cref="Poe2AilmentConstants"/>).
/// Each also goes to the client as its buff (K0's 0x1eb: chilled with its slow, shocked with its damage taken, frozen,
/// ignited), which is not seen live yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Chill: a cold hit slows by its share of the threshold (without the combat rules 10 % more), at most
    /// <see cref="ChillMaxSlow"/>, for <see cref="ChillSeconds"/>; active_skill_chill_effect_+%_final raises it. One under
    /// <see cref="Poe2AilmentConstants.ChillMinimumEffect"/> is not applied.</summary>
    public const double ChillSeconds = Poe2AilmentConstants.ChillSeconds, ChillMaxSlow = 0.5;

    /// <summary>Freeze: cold damage (times 1 + active_skill_hit_damage_freeze_multiplier_+%_final) builds up; at the
    /// threshold the monster is frozen for <see cref="FreezeSeconds"/>. The build-up is lost after
    /// <see cref="FreezeBuildupSeconds"/> without a cold hit.</summary>
    public const double FreezeSeconds = 4, FreezeBuildupSeconds = 4;

    /// <summary>Shock: a lightning hit's chance is its share of the threshold (times 1 + active_skill_shock_chance_+%_final);
    /// a shocked monster takes <see cref="ShockMore"/> more damage (times 1 + shock_effect_+%) for <see cref="ShockSeconds"/>.</summary>
    public const double ShockSeconds = Poe2AilmentConstants.ShockSeconds, ShockMore = 0.2;

    /// <summary>Ignite: a fire hit adds its share of the threshold (times 1 + active_skill_ignite_chance_+%_final) to the
    /// monster's Flammability for <see cref="Poe2AilmentConstants.FlammabilitySeconds"/>, and its chance is the sum then;
    /// the monster burns for <see cref="IgnitePerSecond"/> of the hit's fire damage a second for <see cref="IgniteSeconds"/>.</summary>
    public const double IgniteSeconds = Poe2AilmentConstants.IgniteSeconds, IgnitePerSecond = 0.2;

    internal sealed class SpellAilment
    {
        public double ChillUntil, Slow, SecondChillUntil, SecondSlow, FrozenUntil, Buildup, BuildupAt, ShockUntil, Shock, ShockFor;
        public readonly TimedModifiersPoe2 Flammability = new();
        /// <summary>The shocks while there are several (InstanceSessionPoe2.Shocks.cs); empty while <see cref="Shock"/> is the only one.</summary>
        public readonly List<ShockCopy> Shocks = [];
        public ShockCopy LaidShock;
        public int ShocksLaid, ShockTurn;
    }

    private readonly Dictionary<int, SpellAilment> _spellAilments = [];

    internal SpellAilment SpellAilmentOf(int i) => _spellAilments.TryGetValue(i, out var a) ? a : _spellAilments[i] = new SpellAilment();

    /// <summary>Whether the i-th monster is frozen at <paramref name="now"/>.</summary>
    public bool IsMonsterFrozen(int i, double now) => _spellAilments.TryGetValue(i, out var a) && now < a.FrozenUntil;

    // Heavy Snows, "Targets can be affected by two of your Chills at the same time": each a buff of its own with
    // action_speed_+%_final_from_chill, so the two add up (inferred, as the two shocks do).
    private static double ChillsOf(SpellAilment a, double now) => (now < a.ChillUntil ? a.Slow : 0) + (now < a.SecondChillUntil ? a.SecondSlow : 0);

    // A chill beside one that lasts: the second, or in the place of the weaker of two.
    private static void AddChill(SpellAilment a, double slow, double until, double now)
    {
        if (now >= a.SecondChillUntil || a.SecondSlow <= a.Slow && slow >= a.SecondSlow) (a.SecondSlow, a.SecondChillUntil) = (slow, until);
        else if (slow >= a.Slow) (a.Slow, a.ChillUntil) = (slow, until);
    }

    /// <summary>How much the i-th monster's chill slows it at <paramref name="now"/> (0 to <see cref="ChillMaxSlow"/>).</summary>
    public double MonsterChillSlow(int i, double now) => MonsterChillMagnitude(i, now) * MonsterSlowShare(i);

    // The chill's own magnitude, before the monster's rarity takes its share.
    private double MonsterChillMagnitude(int i, double now) =>
        Math.Max(_spellAilments.TryGetValue(i, out var a) ? ChillsOf(a, now) : 0, _heartOfIce.GetValueOrDefault(i));

    /// <summary>Until when the i-th monster is ignited, 0 when it is not (tests).</summary>
    internal double MonsterIgnitedUntil(int i) { lock (_lock) return _spellDots.Where(d => d.Monster == i && d.Key == "ignite").Select(d => d.Until).DefaultIfEmpty(0).Max(); }

    /// <summary>The i-th monster's Flammability at <paramref name="now"/>: the percent chance of its next hit to ignite it,
    /// before that hit's own.</summary>
    public double MonsterFlammability(int i, double now)
    {
        lock (_lock) return _spellAilments.TryGetValue(i, out var a) ? Math.Min(100, a.Flammability.Sum(now)) : 0;
    }

    /// <summary>The i-th monster's elemental ailment threshold, the client's ailment_threshold (1.0.0, 0x142643120): the
    /// DefaultMonsterStats AilmentThreshold of its level (virtual_base_ailment_threshold, 0x14282b790: neither its variety's
    /// nor its rarity's life counts) × 1 + ailment_threshold_+%; its maximum life without the data.</summary>
    public double MonsterAilmentThreshold(int i) => HitTypes.AilmentThreshold(_monsters[i].Level) is > 0 and var level
        ? Math.Max(1, level * Math.Max(0, 1 + ModAndAuraStat(i, "ailment_threshold_+%") / 100.0))
        : SpellMaximumLife(i);

    /// <summary>The freeze built up on the i-th monster without the stun bar (tests).</summary>
    internal double MonsterFreezeBuildup(int i) { lock (_lock) return _spellAilments.TryGetValue(i, out var a) ? a.Buildup : 0; }

    /// <summary>The factor on the damage the i-th monster takes at <paramref name="now"/> (its shock).</summary>
    public double MonsterShockFactor(int i, double now) => _spellAilments.TryGetValue(i, out var a) && now < a.ShockUntil ? 1 + ShockOf(a, now) : 1;

    private static int SpellStat(SpellPayload part, string name) => part.Stat(name);

    private static bool SpellFlag(SpellPayload part, string name) => part.Has(name);

    private IEnumerable<byte[]> SpellApplyAilments(SpellCast c, SpellPayload part, int i, IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, double now) =>
        ApplyHitAilments(c.SkillId, s => SpellStat(part, s), f => SpellFlag(part, f), ModifiersOf(c.Cast), i, rolled, now, attack: false);

    /// <summary>What a hit counted for the elemental ailments of a monster, for the tests' measures: its damage as rolled, what of it
    /// counted for the chill and (after the defences) the freeze and the shock, the threshold, and what lay on it after the hit.</summary>
    internal sealed record AilmentHit(int Monster, double At, uint SkillId, bool Critical, IReadOnlyList<(Poe2DamageType Type, int Amount)> Rolled, double Fire, double Chilling,
        double Freezing, double Shocking, double Threshold, bool Shocked, bool Ignited, bool Chilled, double Flammability);
    internal Action<AilmentHit>? AilmentHitSeen { get; set; }

    // What ignited ground inflicts, for ApplyHitAilments' flags (not a stat of the client).
    private const string OnIgnitedGround = "server:on_ignited_ground";

    // The ailments of a player skill's hit, a spell's or an attack's: `stat` and `flag` read the skill's stat set, `mods`
    // are its supports'.
    // `rolled` is the hit's damage before the monster's defences. KeywordPopups: a bleeding and a poison are a share of the
    // "Pre-mitigation" damage, an ignite of "the final damage dealt by the Hit, but not any modifiers on the target that affect how
    // much damage they will take from the Hit". Flammability and chill take it before the defences too; the build-up of freeze and
    // electrocution and the chance to shock take it after them: by Path of Building, the client's texts say only "dealt".
    internal IEnumerable<byte[]> ApplyHitAilments(uint skillId, Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods, int i,
        IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, double now, bool attack)
    {
        if (BossTakesNone(i, now)) return [];   // the hit did nothing: no burn or poison that outlasts the intermission
        var supports = mods;
        bool primed = !flag(OnIgnitedGround) && FreezingMarkFreezes(i, now);   // before this hit builds anything up
        // Game_POE2_SUPPORT_AILMENTS=0: the skill's own ailments, nothing of the supports' (SupportMechanicsPoe2.Ailments).
        if (!SupportMechanicsPoe2.Ailments) mods = new SkillModifiers();
        // The player's own increases with the skill's and the supports' (Poe2HitStats).
        var of = HitStatOf(stat, mods, now, i);
        // An attack's by what the main hand holds: virtual_main_hand_ailment_chance_+% (0x142801a20), combined_main_hand_hit_damage_freeze_multiplier_+%.
        int oneHanded = attack && Poe2PassiveStats.OneHanded(MainHandBase?.Wieldable ?? 0) ? of("one_handed_attack_ailment_chance_+%") : 0;
        int staff = attack && MainHandBase?.Wieldable == 16 ? of("quarterstaff_hit_damage_freeze_multiplier_+%") : 0;
        if (attack && CountsEmpowered(skillId)) staff += of("hit_damage_freeze_multiplier_+%_with_empowered_attacks");   // by its text
        bool ofHazard = flag("is_hazard") || mods.SkillTypes.Contains("TriggeredByTrap");
        _hazardHit = ofHazard;
        int hazard = (ofHazard ? of(HazardBuildup) : 0) + (attack && flag(Ballistified) ? of(BallistaBuildup) : 0), hazardSlow = ofHazard ? of(HazardSlow) : 0;
        if (attack && _hitBy is null) hazard += AmbushBuildup(skillId);
        if (attack && LunarisHits(skillId)) staff += LunarisFreezeIncrease;
        double stunAsFreeze = 1;
        if (attack && StunIsFreeze(flag("base_skill_applies_parry") ? ["base_skill_applies_parry"] : [], now))
        {
            staff += of("hit_damage_stun_multiplier_+%") + StrikingHandLocal("local_hit_damage_stun_multiplier_+%")
                + (WeaponWord is "mace" or "quarterstaff" ? of(WeaponWord + "_hit_damage_stun_multiplier_+%") : 0);
            stunAsFreeze += stat("active_skill_hit_damage_stun_multiplier_+%_final") / 100.0;
        }
        if (HitDebuffs && MonsterParried(i, now)) staff += of("freeze_buildup_+%_against_parried_enemy");   // 0x1427ac470
        if (of("freeze_buildup_+%_per_rage") is not 0 and var perRage) staff += perRage * PlayerStateLocked("effective_rage_for_per_rage_effects", now);
        if (ChargesConsumed(ChargeTypePoe2.Power, RecentlySeconds, now) > 0) staff += of("hit_damage_freeze_multiplier_+%_if_consumed_power_charge_recently");   // 0x1427e4dda
        if (CastEffect(skillId)?.Is("Fragment") == true) staff += of("fragment_skill_hit_damage_freeze_multiplier_+%");   // combined_hit_damage_freeze_multiplier_+%
        Func<string, int> increase = oneHanded == 0 && staff == 0 && hazard == 0 && hazardSlow == 0 ? of
            : id => of(id) + (id == "ailment_chance_+%" ? oneHanded : id == "hit_damage_freeze_multiplier_+%" ? staff : id == "hit_damage_immobilisation_multiplier_+%" ? hazard : id == "debuff_slow_magnitude_+%" ? hazardSlow : 0);
        bool projectile = mods.SkillTypes.Contains("Projectile"), bow = WieldedClass() == 6;
        double Applied(AilmentPoe2 a) => Math.Max(0, 1 + Poe2HitStats.AilmentIncrease(a, increase, projectile) / 100.0) * (a == AilmentPoe2.Freeze ? stunAsFreeze : a == AilmentPoe2.Ignite && of("chance_to_ignite_is_doubled") != 0 ? 2 : 1) * OfArchon(a);   // 0x14277e530
        // combined_chance_to_ignite_+%_final, _to_shock_+%_final and combined_hit_damage_freeze_multiplier_+%_final, with casting_spell.
        double OfArchon(AilmentPoe2 a) => attack || _archon is null || CastEffect(skillId)?.Is("Spell") != true ? 1 : 1 + S(CombatStatsLocked(now),
            a switch { AilmentPoe2.Freeze => FreezeOfArchon, AilmentPoe2.Ignite => IgniteOfArchon, AilmentPoe2.Shock => ShockOfArchon, _ => "" }) / 100.0;
        double Lasting(AilmentPoe2 a) => mods.AilmentDurationOf(a, Poe2HitStats.DurationIncrease(a, increase, bow) + OwnAilmentDuration(skillId, a) + (a == AilmentPoe2.Ignite ? stat(PelletDuration) : 0));
        // The client's virtual_shock_effect_+% (0x142788840): the skill's own increase is in the one sum with the player's.
        double Magnitude(AilmentPoe2 a) => mods.AilmentEffectOf(a, Poe2HitStats.EffectIncrease(a, increase, attack ? LastAttackCritical : LastSpellCritical) + (a == AilmentPoe2.Shock ? stat("shock_effect_+%") + of("shock_effect_+%_per_blade_pillar_in_presence") * BladesInPresence(now) : 0)
            // "Increases and Reductions to Light Radius also apply to Ignite Magnitude" (0x142787a58).
            + (a == AilmentPoe2.Ignite && _hitOfWeapon ? StrikingHandLocal("local_ignite_effect_+%") : 0)
            + (a == AilmentPoe2.Ignite && of("additive_modifiers_to_light_radius_also_apply_to_ignite_magnitude") != 0 ? of("light_radius_+%") : 0)
            + (a == AilmentPoe2.Ignite && ChargesConsumed(ChargeTypePoe2.Endurance, RecentlySeconds, now) > 0 ? of("ignite_effect_+%_if_consumed_endurance_charge_recently") : 0)   // 0x142787a0a
            + (a == AilmentPoe2.Shock && ChargesConsumed(ChargeTypePoe2.Frenzy, RecentlySeconds, now) > 0 ? of("shock_effect_+%_if_consumed_frenzy_charge_recently") : 0)
            // In the elemental ailments' magnitude, of a spell (virtual_elemental_ailment_magnitude_+%, 0x142786c80).
            + (a is AilmentPoe2.Ignite or AilmentPoe2.Chill or AilmentPoe2.Shock && mods.SkillTypes.Contains("Spell") ? of("spell_elemental_ailment_magnitude_+%") : 0));
        double threshold = MonsterAilmentThreshold(i) * OverwhelmingFactor(i, "ailment", now);
        var player = CombatStatsLocked(now);
        bool Own(string id) => Poe2PassiveStats.Enabled && S(player, id) != 0 || mods.Stat(id) != 0;   // or the skill's supports' (Xoph's Pyre)
        // 0x142706750, 0x142706b30, 0x142707000.
        const string AllElementalAilments = "all_damage_can_chill_ignite_shock";
        bool allIgnites = Own("all_damage_can_ignite") || Own(AllElementalAilments);
        var a = SpellAilmentOf(i);
        var sent = new List<byte[]>();
        uint id = MonsterId(i);
        bool shocked = false, chilled = false, overloads = mods.Stat("active_skill_can_overload") != 0 && MonsterPrimedForElectrocution(i, now);   // primed before the hit
        bool wasShocked = now < a.ShockUntil, wasIgnited = MonsterIgnited(i, now);
        double frozenUntil = a.FrozenUntil, heldUntil = _electrocutedUntil.GetValueOrDefault(i);
        int cold = rolled.Where(r => r.Type == Poe2DamageType.Cold).Sum(r => r.Amount);
        int lightning = rolled.Where(r => r.Type == Poe2DamageType.Lightning).Sum(r => r.Amount);
        // Chaos Incarnate: "Chaos Damage from Attacks Contributes to Flammability and Ignite Magnitudes" (0x142706975), "Ignite Inflicted
        // with Attacks deals Chaos Damage instead of Fire Damage".
        bool incarnate = attack && _hitBy is null && Keystone(ChaosIncarnate);
        bool elementals = Own("elemental_damage_also_contributes_to_flammability_ignite_chill_freeze_and_shock");
        int fire = rolled.Where(r => r.Type == Poe2DamageType.Fire || r.Type == Poe2DamageType.Chaos && (_blackflameHit || incarnate || Own("base_chaos_damage_can_ignite"))
            || r.Type == Poe2DamageType.Cold && Own("cold_damage_can_ignite") || r.Type == Poe2DamageType.Lightning && Own("lightning_damage_can_ignite") /* 0x1427068d0 */
            || r.Type is (Poe2DamageType.Cold or Poe2DamageType.Lightning) && elementals || allIgnites).Sum(r => r.Amount);
        // "... also Contributes to": what of the hit counts for the chill, the freeze and the shock.
        int all = rolled.Sum(r => r.Amount), chaos = rolled.Where(r => r.Type == Poe2DamageType.Chaos).Sum(r => r.Amount);
        // The Three Dragons: "Fire Damage from Hits Contributes to Shock Chance instead of Flammability and Ignite Magnitudes", "Cold Damage ... to
        // Flammability and Ignite Magnitudes instead of Chill Magnitude or Freeze Buildup", "Lightning Damage ... to Freeze Buildup instead of Shock Chance".
        int fireShocks = Own("unique_fire_damage_shocks") ? rolled.Where(r => r.Type == Poe2DamageType.Fire).Sum(r => r.Amount) : 0,
            coldIgnites = Own("unique_cold_damage_ignites") ? cold : 0, lightningFreezes = Own("unique_lightning_damage_freezes") ? lightning : 0;
        fire += (Own("cold_damage_can_ignite") || elementals || allIgnites ? 0 : coldIgnites) - fireShocks;
        // "Chills Enemies as though dealing {0}% more damage" (Ice Nova).
        bool physicalFreezes = Own("physical_damage_from_hits_also_contributes_to_chill_and_freeze");
        int physicalChills = physicalFreezes || Own("physical_damage_can_chill") ? rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => r.Amount) : 0;
        // What of the hit counts for the chill (as rolled), and for the freeze, the electrocution and the shock (as the target takes it).
        // "Elemental Damage from Hits Contributes to Flammability, Ignite, and Chill Magnitudes, Freeze Buildup, and Shock Chance".
        bool Shared(Poe2DamageType t) => elementals && t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning;
        double TakenOf(Func<Poe2DamageType, bool> counts) => rolled.Where(r => r.Amount > 0 && counts(r.Type)).Sum(r => HitTaken(i, r.Type, r.Amount, skillId, now, attack));
        bool chillsAll = Own("all_damage_can_chill") || Own(AllElementalAilments) || AllDamageChills(i, now) || _hitOfWeapon && StrikingHandLocal("local_all_damage_can_chill") != 0;
        double chilling = (rolled.Where(r => r.Type == Poe2DamageType.Cold || chillsAll || Shared(r.Type)).Sum(r => r.Amount) + (chillsAll ? 0 : physicalChills) - coldIgnites) * (1 + stat("active_skill_chill_as_though_damage_+%_final") / 100.0);
        // "All Damage with this Weapon ...", "Physical Damage from Hits also Contributes to Shock Chance" (0x142707080).
        bool freezesAll = attack && StrikingHandLocal("local_all_damage_can_freeze") != 0, electrocutesAll = attack && StrikingHandLocal("local_all_damage_can_electrocute") != 0;
        double freezing = Math.Round(TakenOf(t => freezesAll || t == Poe2DamageType.Cold && coldIgnites == 0 || t == Poe2DamageType.Lightning && lightningFreezes > 0
            || t == Poe2DamageType.Chaos && (Own("chaos_damage_can_freeze") || FreezesByChaos(i, now)) || t == Poe2DamageType.Physical && (physicalFreezes || Own("physical_damage_can_freeze")) || t != Poe2DamageType.Cold && Shared(t)), MidpointRounding.AwayFromZero);
        double shocking = TakenOf(t => t == Poe2DamageType.Lightning ? !Own("lightning_damage_cannot_shock") && lightningFreezes == 0
            : Own("all_damage_can_shock") || Own(AllElementalAilments) || t == Poe2DamageType.Fire && fireShocks > 0 || t == Poe2DamageType.Chaos && Own("chaos_damage_can_shock") || t == Poe2DamageType.Physical && Own("physical_damage_can_shock") || Shared(t));
        // "Never freeze, shock or ignite" is one flag of some skills.
        bool none = flag("active_skill_never_freeze_shock_ignite") || Own("cannot_inflict_elemental_ailments"), canFreeze = !none && !NeverImmobilises && !ConsumedLately(i, "frozen", now) && !mods.NeverInflicts.Contains(AilmentPoe2.Freeze);
        if (chilling > 0 && !Own("cannot_inflict_elemental_ailments") && !flag("cold_damage_cannot_chill") && !flag("never_freeze_or_chill") && !mods.NeverInflicts.Contains(AilmentPoe2.Chill))
        {
            double effect = (1 + stat("active_skill_chill_effect_+%_final") / 100.0) * Magnitude(AilmentPoe2.Chill)
                * (1 + (_hitBy is null ? S(player, "stormweaver_chill_effect_+%_final") : 0) / 100.0);
            // "Your Chills can Slow targets by up to a maximum of 35%": the stat is a chill's maximum magnitude, so each one's.
            double most = _hitBy is null && Poe2PassiveStats.Enabled && S(player, "elementalist_chill_maximum_magnitude_override") is > 0 and var own ? own : Poe2AilmentConstants.ChillMaxEffect;
            // Wave 104 (Game_POE2_COMBAT_RULES): GameConstants ChillEffectMultiplier × the share, at most ChillMaxEffect.
            double slow = CombatRules ? Poe2CombatRules.ChillEffect(chilling, threshold, effect, most) / 100
                : Math.Min(ChillMaxSlow, (0.1 + chilling / threshold) * effect);
            if (slow * 100 >= Poe2AilmentConstants.ChillMinimumEffect - 1e-9)
            {
                double lasts = now + ChillSeconds * Lasting(AilmentPoe2.Chill);
                if (_hitBy is null && Own("can_apply_additional_chill") && now < a.ChillUntil) AddChill(a, slow, lasts, now);
                else
                {
                    if (now >= a.ChillUntil || slow >= a.Slow) a.Slow = slow;
                    a.ChillUntil = Math.Max(a.ChillUntil, lasts);
                }
                if (_hitBy is null) _chilledEnemyAt = now;
                chilled = true;
                sent.AddRange(ApplyBuff(id, "chilled", Math.Max(a.ChillUntil, a.SecondChillUntil) - now, now, skillId, values: [-(int)Math.Round(ChillsOf(a, now) * 100)]));
            }
        }
        // With the stun bar (wave 92) freeze and electrocute build up as the client's bars (InstanceSessionPoe2.StunBar.cs).
        if (StunBar)
        {
            var (freezeMore, canElectrocute, electrocuteMore) = BarStats(stat, flag, mods);
            (freezeMore, electrocuteMore) = (freezeMore * ImmobilisationMore() * MarkedImmobilisation(i, now), electrocuteMore * ImmobilisationMore() * MarkedImmobilisation(i, now));
            bool freezes = canFreeze && !flag("never_freeze") && !flag("never_freeze_or_chill");
            canElectrocute |= electrocutesAll;
            canElectrocute |= Own("base_lightning_damage_can_electrocute") || ElectrocutesOnShockedGround(i, now);
            bool byLightning = canElectrocute, byChaos = Own("base_chaos_damage_can_electrocute");   // 0x142780450
            canElectrocute = (byLightning || byChaos) && !NeverImmobilises && !Own("cannot_inflict_elemental_ailments") && !mods.NeverInflicts.Contains(AilmentPoe2.Electrocute);
            double electrocuting = Math.Round(TakenOf(t => electrocutesAll || t == Poe2DamageType.Lightning && (byLightning || !byChaos) || t == Poe2DamageType.Chaos && byChaos), MidpointRounding.AwayFromZero);
            sent.AddRange(BarColdLightning(i, freezes ? freezing : 0, electrocuting,
                freezeMore * Applied(AilmentPoe2.Freeze) * FreezeBuildup(i, now), canElectrocute, electrocuteMore * Applied(AilmentPoe2.Electrocute), skillId, now));
        }
        else if (freezing > 0 && canFreeze && !ConsumedLately(i, "frozen", now) && !flag("never_freeze") && !flag("never_freeze_or_chill") && now >= a.FrozenUntil)
        {
            if (now - a.BuildupAt > FreezeBuildupSeconds) a.Buildup = 0;
            a.Buildup += freezing * (1 + stat("active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0) * (1 + mods.Stat(SupportFreezeMore) / 100.0) * Applied(AilmentPoe2.Freeze) * FreezeBuildup(i, now) / ThresholdModifiersOf(i).Factor(now);
            a.BuildupAt = now;
            if (a.Buildup >= threshold * ImmobilisesAt)
            {
                a.Buildup = 0;
                ThresholdModifiersOf(i).Add(Poe2AilmentConstants.FreezeThresholdModifier, Poe2AilmentConstants.FreezeModifierSeconds, now);
                double frozen = FreezeSeconds * DaggerFreezeMore() * Lasting(AilmentPoe2.Freeze);
                SpellFreeze(i, now + frozen);
                NoteFreeze(i, skillId);
                sent.AddRange(ApplyBuff(id, "frozen", frozen, now, skillId));
                sent.AddRange(CombatFrenzyCharge(now));
                GainEnergy(EnergyOnFreeze, PowerOf(i), skillId, i, now);
            }
        }
        // The Storm Lord, "Targets you Electrocute are Shocked": without a roll, else as any shock (its magnitude inferred).
        bool mustShock = _hitBy is null && Own("enemies_are_shocked_when_electrocuted") && _electrocutedUntil.GetValueOrDefault(i) > heldUntil;
        if ((shocking > 0 || mustShock) && !none && !flag("never_shock") && !ConsumedLately(i, "shocked", now)
            && (mustShock || ShockDrenched(mods, i, now) || _random.NextDouble() < mods.AilmentChanceOf(AilmentPoe2.Shock, 100 * ShareChance(shocking, threshold, Poe2CombatRules.ShockChanceMultiplier) * Applied(AilmentPoe2.Shock))
                * (1 + stat("active_skill_shock_chance_+%_final") / 100.0) * (1 + DrenchedOf(i, now).Shock / 100.0) * FieldShockChance(now) / 100))
        {
            double shock = ShockMore * (1 + stat("active_skill_shock_effect_+%_final") / 100.0) * Magnitude(AilmentPoe2.Shock) * (1 + S(player, "stormweaver_shock_effect_+%_final") / 100.0);
            double shocks = ShockSeconds * Lasting(AilmentPoe2.Shock) * (1 + stat("active_skill_shock_duration_+%_final") / 100.0);
            LayShock(i, shock, shocks, now, Own("can_apply_additional_shock"), skillId);
            if (_hitBy is null) _shocksDealt.Add(now);
            NoteStormfire(i, mods, now + shocks, now);
            shocked = true;
            sent.AddRange(ShowShock(i, now, skillId));
            SpreadShock(i, shock, shocks, skillId, now, sent);
            sent.AddRange(FieldOnShock(i, now));
            GainEnergy(EnergyOnShock, PowerOf(i), skillId, i, now);
            sent.AddRange(ConductShock(skillId, mods, i, shock, shocks, now));
            sent.AddRange(ReflectShock(mods, shock, shocks, now));
        }
        bool ignited = false;
        if (fire > 0 && !none && !(_frostflame.GetValueOrDefault(i) > now) && !flag("never_ignite") && !mods.NeverInflicts.Contains(AilmentPoe2.Ignite))
        {
            // The hit's Flammability counts for its own chance; a flat chance of the supports is this hit's alone.
            double more = 1 + stat("active_skill_ignite_chance_+%_final") / 100.0, flat = mods.AilmentChanceOf(AilmentPoe2.Ignite) * more;
            double own = mods.AilmentChanceOf(AilmentPoe2.Ignite, 100 * ShareChance(fire, threshold, Poe2CombatRules.IgniteChanceMultiplier) * Applied(AilmentPoe2.Ignite)) * more - flat;
            own *= OilyFlammability(i, now);
            if (!ConsumedLately(i, "ignited", now))
            {
                a.Flammability.Add(own, Poe2AilmentConstants.FlammabilitySeconds, now);
                sent.AddRange(ShowFlammability(MonsterId(i), a.Flammability, now, added: true));
            }
            // Ignited ground: "Igniting them when it reaches 50%" (KeywordPopups IgnitedGround), without a roll.
            if (!HeldByFrostflame(i, now) && !ConsumedLately(i, "ignited", now) && (flag(OnIgnitedGround) ? a.Flammability.Sum(now) >= 50 : flag("always_ignite") || _random.NextDouble() < (a.Flammability.Sum(now) + flat) / 100))
            {
                double perSecond = fire * IgnitePerSecond * OwnDamagingMore(stat) * (1 + stat("active_skill_ignite_effect_+%_final") / 100.0) * Magnitude(AilmentPoe2.Ignite);
                // Frostfire: more against a frozen target, and for each consumption the freeze has left (that they add up: inferred).
                if (IsMonsterFrozen(i, now))
                {
                    perSecond *= 1 + mods.Stat("ignite_effect_+%_final_against_frozen_enemies") / 100.0;
                    if (mods.Stat("consume_all_freeze_on_ignite") != 0)
                    {
                        perSecond *= 1 + mods.Stat("support_frostfire_ignite_effect_+%_final_per_freeze_consumption") * FreezeConsumptionsLeft(i, now) / 100.0;
                        sent.AddRange(EndFreeze(i, now));
                    }
                }
                // "Deals Damage X% faster": a factor of the ignite's effect (0x1427880c1) that divides its duration (0x142784a52).
                double burns = Math.Max(0.01, 1 + stat("active_skill_faster_burn_%_final") / 100.0);
                perSecond *= burns;
                double seconds = IgniteSeconds * (1 + stat("active_skill_ignite_duration_+%_final") / 100.0) * Lasting(AilmentPoe2.Ignite) / burns
                    * (attack ? 1 + StrikingHandLocal("local_blackfire_implicit_ignite_duration_+%_final") / 100.0 : 1)
                    * (_hitBy is null ? 1 + S(player, "master_at_arms_ignite_duration_+%_final") / 100.0 : 1);
                if (IgniteFaster(i, mods, now) is var faster && faster != 1) (perSecond, seconds) = (perSecond * faster, seconds / faster);
                bool chaosIgnite = _blackflameHit || incarnate || _hitBy is null && Own("base_ignite_deals_chaos_instead");
                string kindled = chaosIgnite ? ChaosIgnite : "ignite";
                bool compounds = _hitBy is null && flag("active_skill_compounding_ignites") && !flag(OnIgnitedGround);
                if (compounds) perSecond *= Compounded(i, kindled, skillId, now);
                sent.AddRange(SpellAddDot(i, kindled, perSecond, now + seconds, now, "ignited"));
                if (compounds) NoteCompound(i, skillId);
                if (_addedDot is { } burn)
                {
                    burn.Seconds = Math.Max(burn.Until - now, seconds);
                    burn.Had = [];   // From the Ashes: whom it has gone on to
                    if (perSecond >= burn.PerSecond) NoteSpread(burn, attack, mods, faster * (1 + mods.AilmentFaster.GetValueOrDefault(AilmentPoe2.Ignite) / 100.0), stat);   // the strongest one burns
                }
                // Molten Blast: "Armour Break from Ignite damage", of each tick as Corrosion's from poison.
                if (stat("armour_break_for_%_of_ignite_damage_over_ignite_duration") is > 0 and var breaks
                    && _addedDot is { } burning && perSecond >= burning.PerSecond)
                    burning.Breaks = (skillId, breaks);
                if (_hitBy is null) _ignitedEnemyAt = now;
                ignited = true;
                if (_hitBy is null) NoteFieryDeath(i, skillId, mods);
                if (_hitBy is null) NoteCombustion(i, skillId, mods);
                // "Ignites you cause are reflected back to you": the same damage and time, less the player's own fire resistance (inferred).
                if (_hitBy is null && Own("ignites_reflected_to_self") && !PlayerAilmentImmune(PlayerAilmentPoe2.Ignite, now))
                    sent.AddRange(AddPlayerDot("ignite", DotTaken(Poe2DamageType.Fire, perSecond, now), seconds, false, "ignited", now));
                if (_hitBy is null) sent.AddRange(ArchonOnIgnite(supports, now));
                if (_hitBy is null) _ignites.Add(now);
                // "Take {0} Fire Damage when you Ignite an Enemy".
                if (_hitBy is null) sent.AddRange(DamageYourself(Poe2DamageType.Fire, S(player, "fire_damage_taken_when_enemy_ignited"), now));
                if (_hitBy is null) sent.AddRange(RageFor("gain_X_rage_on_ignite_hit", now, fromHit: true));
                if (!wasIgnited) SiphonElement(i, InfusionPoe2.Fire, now);
                if (_hitBy is null) _ignitedAt[i] = now;
                if (_hitBy is null) LatchFrostflame(i, perSecond / threshold * 100, now + seconds, now);
                GainGemGlory(GloryPerIgnite, i, now);
                GainGemGlory(GloryEachIgnite, i, now);
                GainEnergy(EnergyOnIgnite, PowerOf(i) * ThresholdShare(perSecond * seconds, threshold), skillId, i, now);
            }
        }
        AilmentHitSeen?.Invoke(new(i, now, skillId, attack ? LastAttackCritical : LastSpellCritical, rolled, fire, chilling, freezing, shocking, threshold, shocked, ignited, chilled, a.Flammability.Sum(now)));
        if (attack ? LastAttackCritical : LastSpellCritical) sent.AddRange(RefreshIgnite(skillId, supports, i, now));
        if (shocked) GainGemGlory(GloryEachShock, i, now);
        if (a.FrozenUntil > frozenUntil && _hitBy is null) _frozenAt[i] = now;
        sent.AddRange(GainUnboundFury((chilled ? 1 : 0) + (shocked ? 1 : 0) + (ignited ? 1 : 0) + (a.FrozenUntil > frozenUntil ? 6 : 0)
            + (_electrocutedUntil.GetValueOrDefault(i) > heldUntil ? 6 : 0), now));
        if (a.FrozenUntil > frozenUntil) GainGemGlory(GloryPerFreeze, i, now);
        if (rolled.Any(r => r.Amount > 0 && r.Type is (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning))) GainGemGlory(GloryPerElementalHit, i, now);
        if (overloads && !MonsterElectrocuted(i, now)) sent.AddRange(ElectrocutePrimed(i, skillId, now));
        sent.AddRange(WitherOnHit(skillId, supports, i, chaos, now));
        // "Hits that Freeze targets always inflict Bleeding".
        bool bleeds = a.FrozenUntil > frozenUntil && _hitBy is null && Own("hits_that_freeze_enemies_always_inflict_bleeding");
        sent.AddRange(ApplyPoisonAndBleeding(skillId, stat, n => bleeds && n == "global_bleed_on_hit" || flag(n), mods, i, rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => r.Amount),
            chaos, attack, now, bleeding: Own("elemental_damage_can_inflict_bleeding") ? all - chaos : null, all: all, fire: rolled.Where(r => r.Type == Poe2DamageType.Fire).Sum(r => r.Amount),
            cold: rolled.Where(r => r.Type == Poe2DamageType.Cold).Sum(r => r.Amount)));
        // "Aggravate Bleeding on targets you Freeze": with what the hit itself has left on it (ours).
        if (a.FrozenUntil > frozenUntil && Chance(S(player, "aggravate_bleeding_when_freezing_targets"))) AggravateBleeding(i);
        sent.AddRange(AfterInflicted(skillId, supports, i, ignited, a.FrozenUntil > frozenUntil, shocked, _electrocutedUntil.GetValueOrDefault(i) > heldUntil, now));
        if (primed) sent.AddRange(FreezePrimed(i, skillId, now));
        if (shocked && !wasShocked) SiphonElement(i, InfusionPoe2.Lightning, now);
        return sent;
    }

    // "When Igniting a target which has already been Ignited by the same use of this Skill, the existing Ignite is removed to boost the new Ignite,
    // multiplying its Magnitude by the total number of Ignites compounded this way" (KeywordPopups CompoundIgnite). A channel is one use, that
    // is one action. Inferred: once the ignite has burned out, the next one of the same channel begins at one again.
    private readonly Dictionary<int, (uint Skill, ushort Use, SpellDot Dot, int Count)> _compounds = [];
    private int _compounding;

    private int Compounded(int i, string key, uint skillId, double now)
    {
        _compounding = 1;
        if (!_compounds.TryGetValue(i, out var on) || on.Skill != skillId || on.Use != _clientSequence || now >= on.Dot.Until || !_spellDots.Contains(on.Dot)) return 1;
        SettleDots(i, key, now);
        on.Dot.PerSecond = 0;       // the new one takes over what it still owes
        return _compounding = on.Count + 1;
    }

    private void NoteCompound(int i, uint skillId)
    {
        if (_addedDot is { } dot) _compounds[i] = (skillId, _clientSequence, dot, _compounding);
    }

    // A skill's own "more" of all its damaging ailments (Shattering Spite: 50 % less), beside its own of each
    // (virtual_damaging_ailment_effect_+%_final, 0x142786760, a factor of the ignite's, the bleeding's and the poison's).
    private static double OwnDamagingMore(Func<string, int> stat) => (1 + stat("active_skill_damaging_ailment_effect_+%_final") / 100.0)
        * (1 + stat("gem_quality_earthquake_damaging_ailment_effect_+%_final") / 100.0);   // Earthquake's further quality, a factor of the same (0x14279aed0)

    // What of a hit's damage of one type the i-th monster's defences leave (the rules'; without them all of it).
    private double HitTaken(int i, Poe2DamageType type, double amount, uint skillId, double now, bool attack) => !CombatRules ? amount
        : type == Poe2DamageType.Physical ? PhysicalHitTaken(i, amount, now) : amount * RulesTaken(i, type, now, byPlayer: _hitBy is null, skillId, weapon: attack);

    // A hit's chance (0–1) to shock or ignite from its damage's share of the threshold: the share itself (wave 62), or
    // under the combat rules (wave 104) the share × the GameConstants multiplier in percent (shock 25, ignite 20).
    private double ShareChance(double damage, double threshold, double multiplier) =>
        CombatRules ? Math.Min(100, damage / threshold * multiplier) / 100 : damage / threshold;

    // Frozen: the swing under way is lost and the monster waits until it thaws (MonsterTick stops its walk).
    private void SpellFreeze(int i, double until)
    {
        var a = SpellAilmentOf(i);
        a.FrozenUntil = Math.Max(a.FrozenUntil, until);
        var s = _monsterStates[i];
        (s.Hit, s.Curse) = (null, null);
        s.FreeAt = Math.Max(s.FreeAt, a.FrozenUntil);
        s.NextDecision = Math.Max(s.NextDecision, a.FrozenUntil);
    }
}
