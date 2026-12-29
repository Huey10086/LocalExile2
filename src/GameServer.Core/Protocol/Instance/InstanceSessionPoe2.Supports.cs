using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the supports of a gem's skill do when its hit lands (PORTING-POE2.md, wave 46 follow-up): the conditional "more" the
/// server can judge (a target on low life: Execute I), Culling Strike (Culling Strike I on rare and unique monsters),
/// the life and mana recovered over four seconds after a cull (Life Drain, Soul Drain) and the life and mana leeched from the physical
/// attack damage (Life Leech I, Mana Leech; PoE leeches over time, the server gives it at once, up to the maximum).
/// The supports' cost, damage, speed and area are in the skill's record and combat values already
/// (<see cref="InstanceGemsPoe2.Skill"/>, <see cref="InstanceGemsPoe2.SupportedCombat"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>PoE2's "low life": at most 35 % of the maximum.</summary>
    public const double LowLifeFraction = 0.35;

    /// <summary>The supports' modifiers of the gem behind a skill id (InstanceGemsPoe2.GemSkillId(slot)), for the skills' own code:
    /// projectiles, ailments, culling, leech, duration ... (<see cref="SkillModifiers"/>). Empty for the other skills. An ammunition gem's
    /// are its shot's: only that is a projectile, may have an area or a duration, and takes the supports for these. The object is the
    /// kept one of every reader: add to a <see cref="SkillModifiers.Copy"/>.</summary>
    public SkillModifiers GemModifiers(uint skillId)
    {
        lock (_lock)
        {
            return WithBounty(WithFlasks(RecordModifiers(skillId), _flasksConsumed.GetValueOrDefault(skillId)), skillId);
        }
    }

    // The same without what the last use consumed: what the skill's record is made with.
    private SkillModifiers RecordModifiers(uint skillId) =>
        InRoar(skillId, GemOf(skillId) is { } g ? KeptModifiers(skillId, ShotGem(g.Gem, g.Level), SupportsOf(g.Slot)) : new SkillModifiers());

    // Made again when the gem, one of its supports or the player's stats are others: each of these is a new object after a change.
    private SkillModifiers KeptModifiers(uint skillId, Poe2Gems.Gem gem, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        var (fit, player) = (SupportsPoe2.FitOf(gem, supports), SkillPlayerStats());
        if (_modifiersKept.TryGetValue(skillId, out var kept) && ReferenceEquals(kept.Gem, gem) && ReferenceEquals(kept.Fit, fit) && ReferenceEquals(kept.Player, player))
        {
            if (KeptCheck.Now) KeptCheck.Same("modifiers", kept.Made, SupportsPoe2.Modifiers(gem, supports, player));
            return kept.Made;
        }
        ModifiersMade++;
        var made = SupportsPoe2.Modifiers(gem, supports, player);
        _modifiersKept[skillId] = (gem, fit, player, made);
        return made;
    }

    private readonly Dictionary<uint, (Poe2Gems.Gem Gem, SupportsPoe2.Fit Fit, IReadOnlyDictionary<string, int>? Player, SkillModifiers Made)> _modifiersKept = [];
    /// <summary>How often a skill's modifiers were made anew (tests).</summary>
    internal int ModifiersMade { get; private set; }

    // The area of a warcry in Ferocious Roar's socket (its damage: PlayerOffence, as for every socketed skill).
    private SkillModifiers InRoar(uint skillId, SkillModifiers m)
    {
        if (RoarGives(skillId)?.GetValueOrDefault("base_skill_area_of_effect_+%") is > 0 and var area) (m = m.Copy()).AreaIncrease += area;
        return m;
    }

    // The modifiers of an ammunition gem's own skill, which loads: how many bolts and how fast.
    private SkillModifiers LoadingModifiers(uint skillId) =>
        GemOf(skillId) is { } g ? WithFlasks(SupportsPoe2.Modifiers(g.Gem, SupportsOf(g.Slot), SkillPlayerStats()), _flasksConsumed.GetValueOrDefault(skillId)) : new SkillModifiers();

    // A hit of `damage` from the skill `skillId` on the i-th monster, with its supports' on-hit effects; a skill without
    // supports (or not a gem's) is a plain DamageMonster.
    // `attack`: not a spell's bolt, so that the weapon's and the player's leech apply.
    private IEnumerable<byte[]> DamageMonsterWith(uint skillId, int i, int damage, double now, bool attack = true, int stun = 0)
    {
        NoteHitSkill(i, skillId);   // wave 95: its kill's and stun's charges
        var m = skillId == 0 ? null : GemModifiers(skillId);
        int before = _monsterLife[i];
        if (m is null || m.IsEmpty)
        {
            foreach (var msg in DamageMonster(i, damage, now, stun)) yield return msg;
            if (attack) foreach (var msg in LeechFromHit(null, i, DealtTo(i, before), 1, now)) yield return msg;
            foreach (var msg in KillingNodes(i, before, now)) yield return msg;
            yield break;
        }
        damage = ConditionalDamage(m, DamageType.Physical, i, damage);   // the weapon skills the server knows hit physical
        foreach (var msg in DamageMonster(i, damage, now, stun)) yield return msg;
        foreach (var msg in AfterSupportedHit(m, i, before, now)) yield return msg;
        foreach (var msg in KillingNodes(i, before, now)) yield return msg;
    }

    // A hit's damage with the supports' conditional "more" the server can judge (the unconditional ones are in the
    // record's stats or the cast already): a target on low life (≤ 35 %) or full life, the player on low life, an attack's
    // projectile that has pierced, forked or chained before this hit.
    private int ConditionalDamage(SkillModifiers m, DamageType type, int i, int damage)
    {
        if (m.More.All(x => x.Condition is null)) return damage;
        var conditions = HitConditionsOn(i, m);
        double conditional = m.DamageMultiplier(type, conditions: conditions, pierced: _hitPierced) / m.DamageMultiplier(type);
        // 0 is a factor too: Pierce III from the sixth enemy on (NaN: the supports leave the type nothing already).
        return double.IsFinite(conditional) ? (int)Math.Round(damage * conditional, MidpointRounding.AwayFromZero) : damage;
    }

    // The same for a hit of several types: a "more" of one type leaves the others.
    private DamagePoe2 ConditionalDamage(SkillModifiers m, int i, DamagePoe2 types)
    {
        if (m.More.All(x => x.Condition is null)) return types;
        var conditions = HitConditionsOn(i, m);
        return DamagePoe2.From(t => m.DamageMultiplier(t, conditions: conditions, pierced: _hitPierced) / m.DamageMultiplier(t) is var factor && double.IsFinite(factor)
            ? types[t] * factor : types[t]);
    }

    // The conditions a hit on the i-th monster meets now; with `m`, also what the supports ask of the player and the use
    // of the skill (InstanceSessionPoe2.SupportState.cs), by default the skill whose hit is landing.
    internal HitConditionsPoe2 HitConditionsOn(int i, SkillModifiers? m = null, uint? skillId = null)
    {
        int full = Math.Max(1, (int)_monsters[i].Object.Life);
        var conditions = new HitConditionsPoe2();
        if (_monsterLife[i] <= full * LowLifeFraction) conditions.Add(SupportsPoe2.Conditions.TargetLowLife);
        else conditions.Add(SupportsPoe2.Conditions.TargetNotLowLife);
        if (_monsterLife[i] >= full || CountsAsFullLife(i)) conditions.Add(SupportsPoe2.Conditions.TargetFullLife);
        if (PlayerOnLowLife) conditions.Add(SupportsPoe2.Conditions.UserLowLife);
        if (_hitConditions is { } met) conditions.UnionWith(met);   // a projectile's fork, chain, pierce (Spells.cs)
        double now = observationTime;
        if (_playerMana > _maximumMana * 0.9) conditions.Add(SupportsPoe2.Conditions.UserHighMana);
        // "Enemies with a higher percentage of their Life remaining than you": neither at the same share.
        long theirs = (long)_monsterLife[i] * _maximumLife, mine = (long)_playerLife * full;
        if (theirs != mine) conditions.Add(theirs > mine ? SupportsPoe2.Conditions.TargetMoreLife : SupportsPoe2.Conditions.TargetLessLife);
        if (now - _projectileAttackHitAt <= 8) conditions.Add(SupportsPoe2.Conditions.ProjectileAttackHit8);
        if (now - _projectileAttackHitAt <= 4) conditions.Add(SupportsPoe2.Conditions.ProjectileAttackHit4);
        if (now - _meleeHitAt <= 8) conditions.Add(SupportsPoe2.Conditions.MeleeHit8);
        if (now - _meleeHitAt <= 4) conditions.Add(SupportsPoe2.Conditions.MeleeHit4);
        conditions.Add(SupportsPoe2.Conditions.ElementalAilments, ElementalAilmentsOn(i, now));
        if (MonsterArmourFullyBroken(i, now)) conditions.Add(SupportsPoe2.Conditions.TargetArmourBroken);
        if (IsMonsterFrozen(i, now)) conditions.Add(SupportsPoe2.Conditions.TargetFreezeConsumed);
        // Arakaali's Lust: "for each Poison on the Enemy, up to {1}%".
        if (m?.Stat("support_debilitate_hit_damage_+%_final_per_poison_stack") is int perPoison && perPoison != 0)
            conditions.Add(SupportsPoe2.Conditions.TargetPoisons, Math.Min(PoisonsOn(i, now), m.Stat("support_debilitate_hit_damage_+%_final_max") / (double)perPoison));
        if (m?.Stat("support_voranas_siege_hit_damage_+%_final_vs_isolated_enemies") is not (null or 0) && Isolated(i, now)) conditions.Add(SupportsPoe2.Conditions.TargetIsolated);
        // "further than 7 metres from you, scaling down to no bonus at 3.5 metres or closer"; "within 1 metre of you, scaling
        // down to no bonus at 3.5 metres or further" (the client's texts; it has no calculator for the way between, taken as even).
        double metres = Distance(Walk.Look(now), MonsterCell(i, now)) / AreaCells(10);
        conditions.Add(SupportsPoe2.Conditions.FarAway, Math.Clamp((metres - 3.5) / 3.5, 0, 1));
        conditions.Add(SupportsPoe2.Conditions.CloseBy, Math.Clamp((3.5 - metres) / 2.5, 0, 1));
        if (m is not null && _hitBy is null) AddStateConditions(conditions, m, skillId ?? _lastHitSkill.GetValueOrDefault(i), now);
        return conditions;
    }

    // When the player last damaged an enemy with a Projectile Attack Hit, and with a Melee Hit (Pursuit, Retreat).
    private double _projectileAttackHitAt = double.NegativeInfinity, _meleeHitAt = double.NegativeInfinity;

    // A hit of the player's own has landed; `lost`: the life it took. Not a minion's, a totem's or the mirage's.
    private void NoteHitKind(bool melee, bool projectileAttack, int lost, double now)
    {
        if (lost <= 0 || _hitBy is not null) return;
        if (melee) _meleeHitAt = now;
        if (projectileAttack) _projectileAttackHitAt = now;
    }

    // After a supported hit took the i-th monster from `before`: Culling Strike (the rest of its life when it was at or
    // under the threshold before the hit; no resistance saves it), the leech of the physical attack damage dealt (the
    // culled rest does not count), and the life / mana on a cull.
    private IEnumerable<byte[]> AfterSupportedHit(SkillModifiers m, int i, int before, double now, double physicalShare = 1)
    {
        int full = Math.Max(1, (int)_monsters[i].Object.Life);
        int after = _monsterLife[i], dealt = Math.Max(0, DealtTo(i, before));
        if (before >= full && _hitBy is null)   // "on Hit against Enemies on Full Life"
            foreach (var msg in WeakenToCriticals(i, m.Stat("apply_X_stacks_of_critical_weakness_on_hit_vs_enemies_on_full_life"), _lastHitSkill.GetValueOrDefault(i), now)) yield return msg;
        bool culled = m.Culls((int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity), before / (double)full, CullThreshold(i, now))
            || CullsByNode(i, before, now);
        if (culled && after > 0) foreach (var msg in Cull(i, now, supports: m)) yield return msg;
        else if (culled) foreach (var msg in SupportsOnCull(m, i, now)) yield return msg;      // the blow itself took the rest
        if (culled) foreach (var msg in OnCull(i, now)) yield return msg;
        if (MonsterTargetable(i, now) && m.Stat("support_gem_consume_enemy_fully_broken_armour_to_gain_damage_+%_final") != 0 && MonsterArmourFullyBroken(i, now))
            foreach (var msg in ConsumeBrokenArmour(i, now)) yield return msg;
        if (MonsterTargetable(i, now) && (m.Stat("support_active_skill_consume_enemy_freeze_to_gain_damage_+%_final") != 0 || m.Stat("support_morrigans_refuge_damage_+%_final_vs_frozen_enemies") != 0) && IsMonsterFrozen(i, now))
            foreach (var msg in ConsumeFreeze(i, now)) yield return msg;
        bool attack = m.SkillTypes.Count == 0 || m.SkillTypes.Contains("Attack");
        if (attack) foreach (var msg in LeechFromHit(m, i, dealt, physicalShare, now)) yield return msg;
        else if (m.SkillTypes.Contains("Spell")) foreach (var msg in LeechFromSpell(i, dealt, now)) yield return msg;
    }

    private (int Monster, double At) _supportsCulled = (-1, 0);

    // What the skill's supports give for a cull with it, whatever gave the Culling Strike: a support, the skill, the weapon or the player. Once for a hit.
    private IEnumerable<byte[]> SupportsOnCull(SkillModifiers m, int i, double now)
    {
        if (_supportsCulled == (i, now)) yield break;
        _supportsCulled = (i, now);
        if (now < SpellAilmentOf(i).ShockUntil || MonsterElectrocuted(i, now))
            foreach (var msg in ThrillOfTheKill(m, i, now)) yield return msg;
        // Culling Strike II: "Gain {0}% increased Culling Strike Threshold for 20 seconds on Culling with Supported Skills".
        if (_hitBy is null && m.Stat("support_culling_strike_threshold_+%_on_cull_for_seconds_from_code") is > 0 and var wider)
            (_cullWider, _cullWiderUntil) = (wider, now + CullWiderSeconds);
        if (m.LifeOnCullPercent > 0) foreach (var msg in RecoverOnCull(InstanceCombatPoe2.LifePool, _maximumLife * m.LifeOnCullPercent / 100.0, now)) yield return msg;
        if (m.ManaOnCullPercent > 0) foreach (var msg in RecoverOnCull(InstanceCombatPoe2.ManaPool, _maximumMana * m.ManaOnCullPercent / 100.0, now)) yield return msg;
    }

    /// <summary>The seconds of Culling Strike II's text; its stat is "for seconds from code".</summary>
    public const double CullWiderSeconds = 20;

    private int _cullWider;
    private double _cullWiderUntil = double.NegativeInfinity;

    /// <summary>How long the recovery on a cull takes: 1.0's "Recover {0}% of maximum Life over four seconds when Supported
    /// Skills Cull an Enemy". It does not stack: "Applying it again before the first expires will refresh the duration"
    /// (KeywordPopups NonStackingEffect).</summary>
    public const double CullRecoverySeconds = 4;

    private readonly Dictionary<byte, (double PerSecond, double From, double Until)> _cullRecovery = [];

    private IEnumerable<byte[]> RecoverOnCull(byte pool, double amount, double now)
    {
        var sent = CullRecoveryTick(now);   // what the last one has given by now
        double perSecond = amount / CullRecoverySeconds;
        if (_cullRecovery.TryGetValue(pool, out var last)) perSecond = Math.Max(perSecond, last.PerSecond);
        _cullRecovery[pool] = (perSecond, now, now + CullRecoverySeconds);
        return sent;
    }

    // What the recoveries on a cull give since they last did.
    private List<byte[]> CullRecoveryTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var (pool, r) in _cullRecovery.ToList())
        {
            double to = Math.Min(now, r.Until);
            if (to > r.From) sent.AddRange(RecoverPlayer(pool, r.PerSecond * (to - r.From), "cull"));
            if (now >= r.Until || _playerLife <= 0) _cullRecovery.Remove(pool);
            else _cullRecovery[pool] = r with { From = Math.Max(r.From, to) };
        }
        return sent;
    }

    // What each enemy hit by one of the player's attacks gives: life_gain_per_target as the client adds it (0x14277a770), of it
    // what gear has (base_life_gain_per_target, life_and_mana_gain_per_hit) with the main hand's own
    // local_life_gain_per_target, and mana_gain_per_target. A minion's or a totem's hit is not the player's (KillRewards).
    private IEnumerable<byte[]> GainFromHit(double now)
    {
        if (_hitBy is not null) yield break;
        var s = CombatStatsLocked(now);
        int life = S(s, "base_life_gain_per_target") + S(s, "life_and_mana_gain_per_hit") + StrikingHandLocal("local_life_gain_per_target"),
            mana = S(s, "mana_gain_per_target") + S(s, "life_and_mana_gain_per_hit");
        if (life > 0 && Poe2PassiveStats.LifeRecoveryAllowed(s)) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (mana > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
    }

    // What an attack's hit on the i-th monster gives back (GainFromHit first), and what it leeches of the physical damage it dealt: the supports' share (`m`), the
    // passives' and worn items' (base_*_leech_from_physical_attack_damage_permyriad) and the main hand's own
    // (local_*_leech_from_physical_damage_permyriad), less the monster's leech resistance. Of the whole hit at most
    // EffectiveMaxDamageForLeech counts, the ratio of its types kept (KeywordPopups row 28). With Game_POE2_COMBAT_RULES it
    // comes over time.
    private IEnumerable<byte[]> LeechFromHit(SkillModifiers? m, int i, int dealt, double physicalShare, double now)
    {
        foreach (var msg in GainFromHit(now)) yield return msg;
        StoreBriar(dealt * physicalShare);
        var player = CombatStatsLocked(now);
        var elemental = _leechTypes is { } types ? types.Fire + types.Cold + types.Lightning : 0;
        var (lifeShare, manaShare) = LeechShares(physicalShare, player);
        if (m?.Stat("mana_leech_from_elemental_instead") is not (null or 0)) manaShare = Math.Min(1, elemental);   // Oisin's Oath
        double whole = Poe2CombatRules.LeechDamage(dealt);
        double leeched = Math.Round(whole * lifeShare) * LeechedFrom(i, "life", now), leechedMana = Math.Round(whole * manaShare) * LeechedFrom(i, "mana", now);
        // Death's fourth Chord: "Leeches 100% of Hit Damage as Life", whatever its type.
        if ((_hitChords & Chords.Leech) != 0) foreach (var msg in Leech(InstanceCombatPoe2.LifePool, whole * LeechedFrom(i, "life", now))) yield return msg;
        if (leeched <= 0 && leechedMana <= 0) yield break;
        int Permyriad(string pool, int supports) => S(player, "base_cannot_leech") != 0 || S(player, $"base_cannot_leech_{pool}") != 0 ? 0
            : supports + (pool == "life" && _strikeBoost == StrikeBoost.Vampiric ? VampiricLeech : 0) + S(player, $"base_{pool}_leech_from_physical_attack_damage_permyriad") + StrikingHandLocal($"local_{pool}_leech_from_physical_damage_permyriad") + QuiverLocal($"local_{pool}_leech_from_physical_damage_permyriad")
                // "Opening Blows Leech {0}% of Physical Attack Damage as Life" (0x14271d497): by the life it had before the hit.
                + (S(player, $"base_{pool}_leech_from_physical_attack_damage_permyriad_on_opening_strike") is not 0 and var opening && OpeningBlow(i, _monsterLife[i] + dealt) ? opening : 0);
        // "Leech {0}% of Physical Attack Damage as Life against Ignited Enemies" (0x14271c930).
        int life = Permyriad("life", (m?.LifeLeechPermyriad ?? 0) + _vampiricLeech + MarkedStat(i, "marked_enemies_leech_physical_attack_damage_taken_as_life_to_you_permyriad", now)
                + (HasBuff(MonsterId(i), "ignited", now) ? S(player, "base_life_leech_from_physical_attack_damage_permyriad_vs_ignited_enemies") : 0)),
            mana = Permyriad("mana", (m?.ManaLeechPermyriad ?? 0) + S(player, ManaFromMainHand) + MarkedStat(i, "marked_enemies_leech_physical_attack_damage_taken_as_mana_to_you_permyriad", now));
        if (life > 0)
        {
            foreach (var msg in Leech(InstanceCombatPoe2.LifePool, leeched * life / 10_000.0, m?.Stat("life_leech_from_source_not_removed_at_full_life") is > 0)) yield return msg;
            AlliesLeech(leeched * life / 10_000.0, now);
        }
        if (mana > 0) foreach (var msg in Leech(InstanceCombatPoe2.ManaPool, leechedMana * mana / 10_000.0)) yield return msg;
    }

    // DefaultMonsterStats' leech resistance of the i-th monster's level (permyriad): a rare or unique one's from its own
    // column (the client's resist_life_leech_permyriad 0x14277cbb0 adds the columns' difference from rarity 2 on).
    private int MonsterLeechResistance(int i) => _monsters[i].LevelStats is not { } level ? 0
        : (_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity) >= MonsterRarity.Rare ? level.RareLeechResistance : level.LeechResistance;

    // ---- K0's skill engine (InstanceSessionPoe2.SkillEngine.cs): the supports of a registered skill's cast ----------

    /// <summary>The supports a cast of K0's engine carries, as <see cref="SkillModifiers"/> (compatible ones only).</summary>
    /// With the player's own skill stats (<see cref="SkillPlayerStats"/>: passive speed, area ...).
    internal SkillModifiers ModifiersOf(SkillCastPoe2 cast) =>
        cast.Gem is { } gem   // also without supports: the skill's types are in it
            ? WithBounty(WithFlasks(SupportsPoe2.Modifiers(gem, cast.Supports, SkillPlayerStats()), cast.FlaskCharges), cast.SkillId) : new SkillModifiers();

    // The element a cast's hits deal most of: physical for an attack (the weapon), the spell's largest resolved damage.
    private static DamageType MainType(SkillCastPoe2 cast)
    {
        if (cast.Weapon is not null && (cast.Is("Attack") || !cast.Is("Spell"))) return DamageType.Physical;
        var damage = cast.LevelSet(0)?.Damage;
        if (damage is null || damage.Count == 0) return DamageType.Physical;
        return TypeOf(damage.MaxBy(d => d.Value.Min + d.Value.Max).Key);
    }

    static DamageType TypeOf(string element) => element switch
    {
        "fire" => DamageType.Fire, "cold" => DamageType.Cold, "lightning" => DamageType.Lightning, "chaos" => DamageType.Chaos,
        _ => DamageType.Physical,
    };

    /// <summary>
    /// K0's engine hook after the supports' own <see cref="SupportBehaviourPoe2.Cast"/>s (CastOf): the supports'
    /// combined values on the cast. A spell's damage gets the supports' damage (<see cref="SkillModifiers.Apply"/> of its
    /// resolved damage by element) in <see cref="SkillCastPoe2.DamageMore"/> (the spells of SpellHit take it from the
    /// modifiers instead, by type); an attack's is in its weapon values
    /// already (the record's stats, <see cref="InstanceGemsPoe2.SupportedStats"/>). The area: <see
    /// cref="SkillModifiers.RadiusMultiplier"/> in <see cref="SkillCastPoe2.AreaMore"/>, over what <see
    /// cref="SkillCastPoe2.RadiusCells"/> takes from gems.json's support values itself. Added projectiles.
    /// </summary>
    private SkillCastPoe2 SupportsCast(SkillCastPoe2 cast)
    {
        var m = ModifiersOf(cast);
        if (m.IsEmpty && m is { AreaMore: 1, AreaIncrease: 0, DurationMore: 1 }) return cast;
        double more = 1;
        if (MainType(cast) != DamageType.Physical || cast.Weapon is null || cast.Is("Spell"))
        {
            // By the calculators, the supports' gain and conversion are in it; `more` is what their "more" does to that.
            bool calculated = cast.TypedDamage is { Count: > 0 };
            var d = calculated ? cast.TypedDamage : cast.LevelSet(0)?.Damage;
            var split = d is { Count: > 0 }
                ? DamagePoe2.From(t => d.Where(e => TypeOf(e.Key) == t).Sum(e => (e.Value.Min + e.Value.Max) / 2.0))
                : DamagePoe2.Of(MainType(cast), 1);
            Action<string, DamagePoe2>? observe = null;
            if (measure?.Detail(PlayerId, cast.Target, cast.SkillId) == true)
            {
                observe = (stage, values) => measure.Emit("support_projection", cast.Now, PlayerId, cast.Target,
                    new { stage, values, basis = "level_set_range_midpoints_or_unit_fallback", cast.Key }, cast.SkillId);
                observe("base", split);
            }
            more = split.Total > 0 ? m.ApplyObserved(split, false, null, observe, calculated: calculated).Total / split.Total : 1;
        }
        int legacy = cast.Supports.Sum(s => s.Gem.At(s.Level)?.Combat?.Support?.AreaIncrease ?? 0);
        double area = m.RadiusMultiplier / Math.Sqrt(Math.Max(0.01, 100 + legacy) / 100.0);
        return cast with
        {
            MoreBeforeSupports = cast.DamageMore,
            DamageMore = cast.DamageMore * more,
            AreaMore = cast.AreaMore * area,
            ExtraProjectiles = cast.ExtraProjectiles + m.AdditionalProjectiles,
            DurationMore = SupportMechanicsPoe2.Duration ? cast.DurationMore * m.DurationMultiplier : cast.DurationMore,
        };
    }

    // K0's engine hooks (InstanceSessionPoe2.SkillEngine.cs), filled with the methods below: the supports' combined
    // damage, area and projectiles on a cast; the conditional "more" before a hit; culling and leech after it (the
    // monster's life before the hit is kept for the cull check).
    partial void ApplySupportModifiers(ref SkillCastPoe2 cast) => cast = SupportsCast(cast);

    private int _supportHitLifeBefore;

    partial void BeforeSkillHit(SkillCastPoe2 cast, int monster, bool byType, ref int damage)
    {
        if (!byType) damage = SupportsDamage(cast, monster, damage);
        _supportHitLifeBefore = _monsterLife[monster];
    }

    partial void AfterSkillHit(SkillCastPoe2 cast, int monster, int damage, double now, List<byte[]> sent)
    {
        int before = _supportHitLifeBefore;
        sent.AddRange(SupportsAfterHit(cast, monster, before, now));
        sent.AddRange(KillingNodes(monster, before, now));
    }

    // A cast's hit by kind: a strike that also throws something counts by what has hit.
    private void NoteHitKind(SkillCastPoe2 cast, int monster, bool projectile, double now) =>
        NoteHitKind(cast.Is("Melee") && !projectile, projectile && cast.Is("Attack"), DealtTo(monster, _supportHitLifeBefore), now);

    // K0's engine hook in HitMonster before the hit lands: the conditional "more" (Execute ...).
    private int SupportsDamage(SkillCastPoe2 cast, int monster, int damage) =>
        ModifiersOf(cast) is { IsEmpty: false } m ? ConditionalDamage(m, MainType(cast), monster, damage) : damage;

    // K0's engine hook in HitMonster after the damage: culling, leech, recovery on cull.
    private IEnumerable<byte[]> SupportsAfterHit(SkillCastPoe2 cast, int monster, int before, double now) =>
        ModifiersOf(cast) is { IsEmpty: false } m ? AfterSupportedHit(m, monster, before, now)
            : cast.Is("Attack") ? LeechFromHit(null, monster, DealtTo(monster, before), 1, now)
            : cast.Is("Spell") ? LeechFromSpell(monster, DealtTo(monster, before), now) : [];

    // The fractions of a point of life and mana recovered but not given yet (a hit's leech is often under a point).
    private double _lifeRecovered, _manaRecovered;

    // Life or mana back to the player (whole points, the fractions kept for later, up to the maximum): the pool's
    // update, or nothing.
    private byte[][] RecoverPlayer(byte pool, double amount, [System.Runtime.CompilerServices.CallerMemberName] string cause = "", string? overflows = null)
    {
        bool life = pool == InstanceCombatPoe2.LifePool;
        double kept = (life ? _lifeRecovered : _manaRecovered) + amount;
        int give = (int)Math.Floor(kept + 1e-9);
        if (life) _lifeRecovered = kept - give; else _manaRecovered = kept - give;
        if (give <= 0 || _playerLife <= 0) return [];
        if (life && LifeHeld) return [];
        // "Cannot Recover Life to above Low Life except with Flasks" (LifeRecoveryCap).
        int room = cause == nameof(UseFlaskWithRules) ? LifeRoom(overflows) : LifeRecoveryCap(overflows);
        if (life) ExcessRecovery(_playerLife + give - room);
        if (life && _playerLife < room)
        {
            int before = _playerLife;
            FillLife(give, room);
            measure?.Emit("pool", observationTime, null, PlayerId, new { pool = "life", cause, before, after = _playerLife, maximum = _maximumLife, amount, give });
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
        }
        if (!life && _playerMana < _maximumMana && !OnlyRegeneratesMana && _siphon is null)     // a Mana Siphon: "You cannot recover Mana"
        {
            int before = _playerMana;
            _playerMana = Math.Min(_maximumMana, _playerMana + give);
            measure?.Emit("pool", observationTime, null, PlayerId, new { pool = "mana", cause, before, after = _playerMana, maximum = _maximumMana, amount, give });
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
        }
        return [];
    }
}
