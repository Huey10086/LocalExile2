using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The passive tree's stats beyond wave 28's sheet and wave 104's rules (<see cref="Poe2PassiveStats"/>;
/// Agents/docs/poe2-passive-tree.md), behind <see cref="Poe2PassiveStats.Enabled"/> (env Game_POE2_PASSIVE_STATS, on):
/// <list type="bullet">
/// <item>the player's skill stats (passive attack, cast and skill speed, area, duration, projectiles, ailments, Eldritch
/// Battery's doubled cost, Blood Magic's life cost) in every gem skill's record and in the server's own timing, sent
/// again when the tree changes;</item>
/// <item>recoup (damage_taken_goes_to_life_over_4_seconds_%) and the damage taken from mana before life (Mind Over Matter,
/// base_damage_removed_from_mana_before_life_%).</item>
/// </list>
/// The other rules sit where their mechanic is: the sheet (Poe2CharacterStats.For), the defences and recovery
/// (InstanceSessionPoe2.CombatRules.cs), the stun, the ailments, the charges, the flasks, the dodge roll and sprint.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The player's summed stats (PlayerStatBag), kept until the tree, the equipment or the quest rewards change
    // (ForgetCombatStats), or BonusPlayerStats do.
    // OfSheet: before what counts by the character's attributes is added (SheetStatBag).
    private (Dictionary<string, int>? OfSheet, Dictionary<string, int>? All) _passiveStatBag;

    /// <summary>The player's stats by Stats Id for the keystone and ascendancy rules (cached <see cref="PlayerStatBag"/>).</summary>
    internal Dictionary<string, int> PassiveStatBag()
    {
        ForgetWithOtherBonus();
        if (_passiveStatBag.All is { } cached) return cached;
        var bag = new Dictionary<string, int>(SheetStatBag(), StringComparer.Ordinal);
        AddByQuantity(bag);
        if (MainHandLocal("local_projectile_speed_+%") is not 0 and var speed) bag[Poe2PassiveStats.WeaponProjectileSpeed] = speed;
        const string stance = "local_readied_stance_movement_speed_penalty_+%_final";
        if (MainHandLocal(stance) is not 0 and var slower) bag[Poe2SkillRecordStats.StancePenaltyMainHand] = slower;
        if (OffHandLocal(stance) is not 0 and var second) bag[Poe2SkillRecordStats.StancePenaltyOffHand] = second;
        if (MainHandLocal("local_additional_attack_chain_chance_%") is not 0 and var chains) bag[Poe2ProjectileCount.WeaponChainChance] = chains;
        if (S(bag, "buff_skills_spirit_reservation_efficiency_+%_per_100_maximum_life") is not 0 and var perLife)
            bag[Poe2PassiveStats.BuffReservation] = perLife * CurrentSheet().MaximumLife / 100;
        if (S(bag, "base_life_cost_+_with_non_channelling_spells_%_maximum_life") is > 0 and var ofLife)
            bag[Poe2PassiveStats.SpellLifeCost] = ofLife * CurrentSheet().MaximumLife / 100;
        if (_maximumWard > 0) bag[Poe2PassiveStats.MaximumWard] = _maximumWard;   // MoveWard makes the bag again when it changes
        if (bag.GetValueOrDefault("attacks_base_mana_cost_+_%_of_maximum_mana") is > 0 and var share)
            bag[Poe2PassiveStats.AttackCostAdded] = (int)(_maximumMana * (long)share / 100);
        _passiveStatBag.All = bag;
        return bag;
    }

    // The bonus stats the kept sums were made with: they are put in from outside, without a word to the session.
    private Dictionary<string, int> _bonusOfBag = new(StringComparer.Ordinal);

    private void ForgetWithOtherBonus()
    {
        if (_bonusOfBag.Count == BonusPlayerStats.Count && (_bonusOfBag.Count == 0
            || _bonusOfBag.All(b => BonusPlayerStats.TryGetValue(b.Key, out int v) && v == b.Value))) return;
        _bonusOfBag = new(BonusPlayerStats, StringComparer.Ordinal);
        (_passiveStatBag, _combatStats) = (default, null);
    }

    // The summed stats the sheet itself is made from: without what counts by the character's attributes (AddByQuantity),
    // which asks for the sheet. No such row of Poe2ConditionalStats adds to a stat that MakeSheet reads.
    private Dictionary<string, int> SheetStatBag()
    {
        ForgetWithOtherBonus();
        if (_passiveStatBag.OfSheet is { } cached) return cached;
        return _passiveStatBag.OfSheet = PlayerStatBag();
    }

    /// <summary>The player's stats the skills take (null with <see cref="Poe2PassiveStats.Enabled"/> off or none that
    /// changes a skill: then the supports alone count, as before).</summary>
    internal IReadOnlyDictionary<string, int>? SkillPlayerStats() => MakeSkillPlayerStats();

    private IReadOnlyDictionary<string, int>? MakeSkillPlayerStats()
    {
        if (!Poe2PassiveStats.Enabled) return null;
        bool ofSet = AskedOfSupports(SpeedInSetOne), ofFlask = observationTime - _manaFlaskAt < 8 && AskedOfSupports(EfficiencyOfManaFlask);
        var own = OwnSkillStats();
        if (!ofSet && !ofFlask) return own;
        // The same object as long as nothing of it changes: a skill's modifiers and combat values are kept by it.
        if (_skillStatsKept is { } kept && ReferenceEquals(kept.Own, own) && kept.Set == (ofSet ? _weaponSet + 1 : 0) && kept.Flask == ofFlask)
        {
            if (KeptCheck.Now) KeptCheck.Same("skill stats", kept.Stats, WithStates());
            return kept.Stats;
        }
        var made = WithStates();
        _skillStatsKept = (own, ofSet ? _weaponSet + 1 : 0, ofFlask, made);
        return made;

        Dictionary<string, int> WithStates()
        {
            var stats = new Dictionary<string, int>(own ?? new Dictionary<string, int>(), StringComparer.Ordinal);
            if (ofSet) stats[WeaponSetInUse] = _weaponSet + 1;
            if (ofFlask) stats[ManaFlaskUsed8] = 1;
            return stats;
        }
    }

    private (IReadOnlyDictionary<string, int>? Own, int Set, bool Flask, IReadOnlyDictionary<string, int> Stats)? _skillStatsKept;
    private (Dictionary<string, int> Of, int Weapon, bool Dual, bool Shield, Dictionary<string, int> With)? _heldStatsKept;

    // The summed stats with what counts by the hands' kinds, kept as long as the sum itself is the same object.
    private Dictionary<string, int> HeldStats()
    {
        var bag = PassiveStatBag();
        int weapon = MainHandBase?.Wieldable ?? 0;
        bool dual = MainHandBase?.Weapon is not null && OffHand?.Weapon is not null, shield = OffHand?.Wieldable is 12 or 21 or 28 or 29;
        if (_heldStatsKept is { } kept && ReferenceEquals(kept.Of, bag) && kept.Weapon == weapon && kept.Dual == dual && kept.Shield == shield)
        {
            if (KeptCheck.Now) KeptCheck.Same("held", kept.With, Poe2PassiveStats.WithHeld(bag, weapon, dual, shield));
            return kept.With;
        }
        var with = Poe2PassiveStats.WithHeld(bag, weapon, dual, shield);
        _heldStatsKept = (bag, weapon, dual, shield, with);
        return with;
    }

    private IReadOnlyDictionary<string, int>? OwnSkillStats()
    {
        var bag = HeldStats();
        // "{0}% increased Skill Effect Duration per Enemy you've Frozen in the last 8 seconds, up to 40%": a skill's modifiers are made from this bag.
        if (S(bag, "skill_effect_duration_+%_per_enemy_frozen_last_8_seconds") is var each and not 0 && Math.Min(40, each * Within(_frozenAt, 8, observationTime)) is var longer and not 0)
            bag = new(bag) { ["skill_effect_duration_+%"] = S(bag, "skill_effect_duration_+%") + longer };
        if (PalmSpeed() is not 0 and var palm) return new Dictionary<string, int>(bag, StringComparer.Ordinal) { [HollowPalmPoe2.Speed] = palm };
        return bag.ContainsKey(Poe2PassiveStats.DualWielding) || Poe2PassiveStats.ChangesSkills(bag) || bag.ContainsKey(SupportsPoe2.AtMaximumRage) || Poe2PassiveStats.Has(bag, Poe2PassiveStats.WildsurgeIncantation) || Poe2PassiveStats.CostMore(bag, ["Spell", "Attack", "Mark", "Channel"]) != 1
            || Poe2PassiveStats.Has(bag, Poe2PassiveStats.BloodMagic) || Poe2PassiveStats.Has(bag, Poe2PassiveStats.Sanguimancy)
            || Poe2PassiveStats.Has(bag, Poe2PassiveStats.CorruptedLifeCost)
            || bag.ContainsKey("light_radius_+%")          // of a skill with LightRadiusIsArea
            || bag.ContainsKey(Poe2PassiveStats.AttackCostAdded) || bag.ContainsKey(SkillCooldownPoe2.PlayerModifierMs)
            || bag.ContainsKey(Poe2PassiveStats.SpellLifeCost) || bag.ContainsKey(Poe2PassiveStats.BuffReservation) || bag.ContainsKey("totem_reservation_efficiency_+%") || bag.ContainsKey(NoRaisedPenalty)
            || bag.ContainsKey(Poe2PassiveStats.SpellCostAdded) || Poe2ProjectileCount.ExtraChance(bag, bow: true) > 0 || Poe2PassiveStats.TotemStats.Any(bag.ContainsKey) ? bag : null;
    }

    // The saved gems' records were built by the Gateway without the player's stats: built again here before the player
    // object goes out.
    private void InitPassiveSkillRecords()
    {
        if (_player.Skills is not { } skills) return;
        if (SkillPlayerStats() is null && PlayerCooldownRecovery() == 0 && !HollowPalm)
        {
            // Nothing of the player's changes a skill: the records stay as they are, with the hand's accuracy added.
            _player = _player with { Skills = WithPanelDamage([.. skills.Select(s => HasHandStats(s) ? WithAccuracy(s) : s)]) };
            return;
        }
        var hand = HandOf([.. skills.Select(WithPlainSpeed)]);
        _player = _player with { Skills = WithPanelDamage([.. skills.Select(s => InstanceGemsPoe2.IsGemSkill(s.Id) ? GemSkill(s.Id, hand) ?? s : ModSkillRecord(s.Id, hand) ?? WithPlainSpeed(s))]) };
    }

    // After a change of the tree: the gem skills whose record changed go to the client again (an Actor update adding them:
    // an added id that exists replaces that skill) with the skill bar's entries (0x66), as an equipment change sends them.
    internal IEnumerable<byte[]> PassiveSkillRecordsChanged()
    {
        GemsAtQuality();
        if (_player.Skills is not { } skills) yield break;
        var after = RecordsTogether(() => RecordsOf(skills));
        var changed = after.Where((s, i) => !SameRecord(skills[i], s)).ToList();
        _player = _player with { Skills = after };
        changed = KeepCountedCombo(changed, after);
        if (changed.Count == 0) yield break;
        yield return SkillsUpdate(changed);
        yield return SkillListUpdate(changed.Select(s => s.Id));
    }

    // The character level the records of the hands' own attacks were made for (Poe2StartingSkills.PlainLevel).
    private int _plainRecordsFor;

    private IReadOnlyList<GrantedSkillPoe2> AtMyLevel(IReadOnlyList<GrantedSkillPoe2> skills)
    {
        if (_plainRecordsFor == _level || !Poe2StartingSkills.PlainAttackLevels || !_gemTable.Gems.Any()) return skills;
        _plainRecordsFor = _level;
        var fresh = Poe2StartingSkills.For(ClassRow, MainHand, OffHandWeapon, _gemTable, _weaponSet, OffHand?.Wieldable ?? 0, TalismanForm, _level);
        return [.. skills.Select(s => s.Id is Poe2StartingSkills.PunchId or Poe2StartingSkills.WeaponAttackId
            && fresh.FirstOrDefault(f => f.Id == s.Id) is { } own && own.EffectsPerLevelRow != s.EffectsPerLevelRow ? WithUnarmed(own) : s)];
    }

    private IReadOnlyList<GrantedSkillPoe2> RecordsOf(IReadOnlyList<GrantedSkillPoe2> skills)
    {
        skills = AtMyLevel(skills);
        var hand = HandOf([.. skills.Select(WithPlainSpeed)]);
        return WithPanelDamage([.. skills.Select(s => InstanceGemsPoe2.IsGemSkill(s.Id) ? GemSkill(s.Id, hand) ?? s : s.Id == Poe2StartingSkills.WeaponGrantedSkillId && (ReflectionGrant(hand) ?? ThrowGrant(hand) ?? WeaponSkillRecord(hand)) is { } own ? WithPlainSpeed(own)
            : s.Id == Poe2StartingSkills.BlockingSkillId && BlockingGrant(hand) is { } block ? block
            : ModSkillRecord(s.Id, hand) ?? WithPlainSpeed(s))]);
    }

    // ---- Recoup -----------------------------------------------------------------------------------------------------

    private sealed class Recoup
    {
        public required byte Pool;
        public double Left, PerSecond;
    }

    private readonly List<Recoup> _recoup = [];
    private double _recoupFrom = double.NaN;

    /// <summary>The life still to be recouped (points).</summary>
    public double RecoupLeft { get { lock (_lock) return _recoup.Where(r => r.Pool == InstanceCombatPoe2.LifePool).Sum(r => r.Left); } }

    // Embrace the Night's reservations of Nightguard (Poe2PassiveStats.MaximumNightguard), each gone after its 5 s.
    private readonly List<(int Amount, double Until)> _nightguardReserved = [];

    /// <summary>The Nightguard reserved now.</summary>
    internal int NightguardReserved(double now)
    {
        _nightguardReserved.RemoveAll(r => r.Until <= now);
        return _nightguardReserved.Sum(r => r.Amount);
    }

    // The part of a loss of energy shield or life that reserves Nightguard instead: as much as is unreserved.
    private int ReserveNightguard(int loss, double now)
    {
        int amount = Math.Min(loss, Poe2PassiveStats.MaximumNightguard(PassiveStatBag(), _level) - NightguardReserved(now));
        if (amount <= 0) return 0;
        _nightguardReserved.Add((amount, now + Poe2PassiveStats.NightguardSeconds));
        measure?.Emit("pool", now, null, PlayerId, new { pool = "nightguard", cause = "damage", reserved = amount });
        return amount;
    }

    // Trarthan Ingenuity: the mana flask with the most charges pays for a grenade (the client's 0x141d3e3d0); false, and no
    // use, when it has too few. Nothing is taken for any other skill.
    private bool GrenadeFlask(uint skillId, out Poe2Inventory.Entry? flask, out int charges)
    {
        (flask, charges) = (null, 0);
        // The Pathfinder's Concoctions: "Consumes {0} Charges from your Mana Flask" (flask_throw_base_charges_used), with the player's
        // charges used as a grenade's (inferred).
        if (GemOf(skillId) is not { } g) return true;
        int own = g.Gem.Effect.Stat(GemCombat(skillId), 0, "flask_throw_base_charges_used");
        if (own <= 0 && !g.Gem.Is("Grenade")) return true;
        double cost = own > 0 ? Poe2PassiveStats.ManaFlaskCharges(PassiveStatBag(), own) : Poe2PassiveStats.GrenadeFlaskCharges(PassiveStatBag());
        if (cost <= 0) return true;
        charges = (int)Math.Ceiling(cost);   // whole charges; the client wants at least the cost
        flask = _flasks.Items.Where(e => _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash)?.Flask is { } values
            && Poe2FlaskRules.KindOf(values) == Poe2FlaskRules.Kind.Mana).MaxBy(e => e.Item.Charges);
        return flask is not null && flask.Item.Charges >= charges;
    }

    // A hit's damage taken: its recouped shares come back as life and mana over time (Poe2PassiveStats.Recoup).
    private void NoteRecoup(int damage, double now)
    {
        if (damage <= 0) return;
        var stats = PassiveStatBag();
        // The shares of one damage type are of its part of what the hit did.
        double physical = Math.Min(1, HitPart(Poe2DamageType.Physical) / (double)damage),
            elemental = Math.Min(1, (HitPart(Poe2DamageType.Fire) + HitPart(Poe2DamageType.Cold) + HitPart(Poe2DamageType.Lightning)) / (double)damage);
        double all = S(stats, "damage_taken_goes_to_life_mana_es_over_4_seconds_%");
        if (Poe2PassiveStats.LifeRecoveryAllowed(stats)) AddRecoup(InstanceCombatPoe2.LifePool, Math.Max(0, _playerHitPrevented) * S(stats, "physical_damage_prevented_recouped_as_life_%") / 100.0, stats, now);
        foreach (byte pool in new[] { InstanceCombatPoe2.LifePool, InstanceCombatPoe2.ManaPool, InstanceCombatPoe2.EnergyShieldPool })
        {
            bool life = pool == InstanceCombatPoe2.LifePool, shield = pool == InstanceCombatPoe2.EnergyShieldPool;
            var (share, seconds) = Poe2PassiveStats.Recoup(stats, life);
            if (shield) share = (S(stats, "recoup_%_elemental_damage_as_energy_shield") * elemental + S(stats, "recoup_%_physical_damage_as_energy_shield") * physical) / 100;   // 0x1427f3ae0
            if (life) share += (S(stats, "physical_damage_taken_recouped_as_life_%") * physical + S(stats, "elemental_damage_taken_%_recouped_as_life") * elemental
                + (_spellChannel is not null ? S(stats, "x%_of_damage_taken_while_channelling_recouped_as_life") : 0)
                + (_playerHitDeflected ? S(stats, "deflected_hit_damage_taken_%_recouped_as_life") : 0)) / 100;
            if (life)
                foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
                    share += ShareOfHit(type) * S(stats, $"{type.ToString().ToLowerInvariant()}_damage_taken_goes_to_life_over_4_seconds_%") / 100.0;
            if (life) share += FlaskDuring("local_flask_damage_taken_goes_to_life_over_4_seconds_%_during_effect") / 100.0;
            if (Poe2PassiveStats.Enabled) share += all / 100;
            if (Poe2PassiveStats.Enabled && life) share += _rage / 5 * S(stats, "x%_damage_taken_recouped_as_life_per_5_rage") / 100.0;   // 0x1427bc320
            if (share <= 0 || life && !Poe2PassiveStats.LifeRecoveryAllowed(stats)) continue;
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            if (!shield) seconds = RecoupSecondsRolled(seconds, stats);
            _recoup.Add(new Recoup { Pool = pool, Left = damage * share, PerSecond = damage * share / seconds });
            // "Damage taken Recouped as Life is also Recouped as Energy Shield".
            if (life && S(stats, "life_recoup_also_applies_to_energy_shield") != 0)
                _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.EnergyShieldPool, Left = damage * share, PerSecond = damage * share / seconds });
        }
    }

    // The part of the last hit on the player that was of these types.
    private double ShareOfHit(params Poe2DamageType[] types) => _playerHitParts.Sum(p => p.Amount) is > 0 and var all
        ? types.Sum(HitPart) / (double)all : 0;

    private IEnumerable<byte[]> RecoupTick(double now)
    {
        double from = double.IsNaN(_recoupFrom) ? now : _recoupFrom;
        _recoupFrom = now;
        if (_recoup.Count == 0) yield break;
        if (_playerLife <= 0) { _recoup.Clear(); yield break; }
        double dt = Math.Max(0, now - from), life = 0, mana = 0, shield = 0;
        foreach (var r in _recoup)
        {
            double g = Math.Min(r.Left, r.PerSecond * dt);
            r.Left -= g;
            if (r.Pool == InstanceCombatPoe2.LifePool) life += g; else if (r.Pool == InstanceCombatPoe2.ManaPool) mana += g; else shield += g;
        }
        _recoup.RemoveAll(r => r.Left <= 1e-9);
        shield *= 1 + RecoveryDebuffed(now) / 100.0;     // a Healing Nova's debuff (InstanceSessionPoe2.MonsterHelpers.cs); the rate of life has it already
        if (life > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life * LifeRecoveryRate(CombatStatsLocked(now)), "recoup")) yield return m;
        if (mana > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana * Poe2PassiveStats.ManaRecoveryRate(CombatStatsLocked(now)), "recoup")) yield return m;
        if (shield > 0) foreach (var m in RecoverShield(shield, now)) yield return m;
    }

    // ---- Mana before life ---------------------------------------------------------------------------------------------

    // The share of a hit's damage left after the energy shield that mana takes first (Mind Over Matter "All Damage is
    // taken from Mana before Life", base_damage_removed_from_mana_before_life_%), at most the mana there is.
    private List<byte[]> TakeFromManaFirst(ref int toLife, double now, double elemental, bool hit = false)
    {
        double share = Poe2PassiveStats.ManaBeforeLife(CombatStatsLocked(now));
        share = ManaShare(share, elemental, hit);
        if (share <= 0 || toLife <= 0 || _playerMana <= 0) return [];
        int fromMana = Math.Min(_playerMana, (int)Math.Round(toLife * share, MidpointRounding.AwayFromZero));
        if (fromMana <= 0) return [];
        int before = _playerMana;
        _playerMana -= fromMana;
        toLife -= fromMana;
        measure?.Emit("pool", now, null, PlayerId, new { pool = "mana", cause = "damage", before, after = _playerMana, maximum = _maximumMana });
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
    }
}
