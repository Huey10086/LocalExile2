using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What holds for the player now, under the 1.0 client's names of its calculators' inputs ("is_moving",
/// "have_killed_recently" ...), and the stats that count only while it does (<see cref="Poe2ConditionalStats"/>). Recently is
/// the past 4 seconds, low life and low mana 35 % or less, surrounded at least 5 enemies within 3 metres (the client's
/// KeywordPopups). Inferred: the 3 metres are taken from centre to centre.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const double RecentlySeconds = 4, SurroundedMetres = 3;   // RecentlySeconds is in SpiritBuffs.cs
    public const int SurroundedEnemies = 5;

    private double _criticalBefore = double.NegativeInfinity;   // the critical hit before those of _criticalAt
    private bool _hitDone;   // what follows from a hit is being worked out, no longer its damage: its own critical hit counts
    private void NoteCritical(double now)
    {
        if (_criticalAt != now) (_criticalBefore, _criticalAt) = (_criticalAt, now);
    }

    private double _killedAt = double.NegativeInfinity, _criticalAt = double.NegativeInfinity, _stunnedEnemyAt = double.NegativeInfinity,
        _manaFlaskAt = double.NegativeInfinity, _chilledEnemyAt = double.NegativeInfinity, _attackedAt = double.NegativeInfinity, _totemAt = double.NegativeInfinity,
        _ignitedEnemyAt = double.NegativeInfinity, _powerChargeGainedAt = double.NegativeInfinity, _triggeredAt = double.NegativeInfinity,
        _heavyStunnedAt = double.NegativeInfinity, _minionKilledAt = double.NegativeInfinity, _stunnedTwoHandedAt = double.NegativeInfinity;
    // The times of what is counted; those past 8 seconds are dropped.
    private readonly Recent _hitsTaken = new(), _stunsTaken = new(), _spellsEchoed = new(), _shocksDealt = new(), _kills = new(), _warcries = new(), _pins = new(), _corpsesTaken = new(), _spellCriticals = new(), _ignites = new(), _hazardsTriggered = new(), _blocks = new(), _glorySkills = new(), _gloryConsumed = new();
    private readonly Dictionary<uint, double> _spellsCastAt = [], _attacksUsedAt = [], _warcriesAt = [], _grenadesFiredAt = [], _ammunitionFiredAt = [];
    // The mana paid for skills in the last four seconds (inferred: what a flask takes and what a hit takes from mana is not "spent").
    private readonly List<(double At, int Mana)> _manaSpent = [];
    private void SpentMana(int mana, double now)
    {
        _manaSpent.RemoveAll(m => now - m.At >= RecentlySeconds);
        _manaSpent.Add((now, mana));
        SpentInSigil(mana, now);
        ManaForPlants(mana);
    }
    private readonly Recent[] _chargesConsumed = [new(), new(), new()];

    private sealed class Recent
    {
        private readonly List<double> _times = [];
        public void Add(double now, int times = 1)
        {
            _times.RemoveAll(t => now - t >= 20);
            for (int i = 0; i < times; i++) _times.Add(now);
        }
        public int Within(double seconds, double now) => _times.Count(t => now - t < seconds);
        public bool Before(double seconds, double now) => _times.Any(t => t < now && now - t < seconds);
    }

    // The states that can be asked for. None may ask for the player's summed combat stats (CombatStatsLocked): those ask here.
    private static readonly IReadOnlyDictionary<string, Func<InstanceSessionPoe2, double, int>> PlayerStateOf =
        new Dictionary<string, Func<InstanceSessionPoe2, double, int>>(StringComparer.Ordinal)
        {
            ["number_of_hazard_triggered_last_8_seconds"] = (s, now) => s._hazardsTriggered.Within(8, now),
            ["number_of_grenades_types_fired_in_past_8_seconds"] = (s, now) => s._grenadesFiredAt.Values.Count(at => at <= now && now - at < 8),
            // By the text, "while on Ignited (Shocked) Ground"; inferred: whoever has made it.
            ["is_on_ground_fire_burn"] = (s, now) => Flag(s.StandsOn("IgnitedGround", now)),
            ["is_on_ground_lightning_shock"] = (s, now) => Flag(s.StandsOn("ShockedGround", now)),
            ["is_moving"] = (s, now) => Flag(s.Walk.Walking && now >= s.Walk.PausedUntil),
            ["virtual_is_surrounded"] = (s, now) => Flag(s.Surrounded(now)),
            ["always"] = (_, _) => 1,   // not the client's: for a stat that adds to two sums at all times
            ["virtual_on_full_life"] = (s, _) => Flag(s.PlayerCountsAsFullLife),
            ["on_full_life"] = (s, _) => Flag(s.PlayerCountsAsFullLife),
            ["on_full_mana"] = (s, _) => Flag(s.PlayerCountsAsFullMana),
            ["number_of_times_have_deflected_a_hit_recently"] = (s, now) => Flag(now - s._deflectedAt < RecentlySeconds),
            ["lightning_damage_taken_from_enemy_hits_recently"] = (s, now) => s.LightningTakenRecently(now),
            ["amount_of_missing_10%_mana_chunks"] = (s, _) => MissingParts(s._playerMana, s._maximumMana, 10),
            ["amount_of_missing_5%_energy_shield_chunks"] = (s, _) => MissingParts(s._playerEnergyShield, s._maximumEnergyShield, 5),
            ["num_unique_spells_cast_in_last_8_seconds"] = (s, now) => s._spellsCastAt.Values.Count(at => now - at < 8),
            ["num_unique_spells_cast_recently"] = (s, now) => s._spellsCastAt.Values.Count(at => now - at < RecentlySeconds),
            ["using_life_flask"] = (s, _) => Flag(s._recoveries.Any(r => r is { Pool: InstanceCombatPoe2.LifePool, Start: not null })),
            ["using_mana_flask"] = (s, _) => Flag(s._recoveries.Any(r => r is { Pool: InstanceCombatPoe2.ManaPool, Start: not null })),
            ["total_mana_spent_recently"] = (s, now) => s._manaSpent.Where(m => now - m.At < RecentlySeconds).Sum(m => m.Mana),
            ["num_unique_attacks_used_in_last_8_seconds"] = (s, now) => s._attacksUsedAt.Values.Count(at => now - at < 8),
            ["number_of_enemies_pinned_in_past_8_seconds"] = (s, now) => s._pins.Within(8, now),
            ["have_pinned_an_enemy_recently"] = (s, now) => Flag(s._pins.Within(RecentlySeconds, now) > 0),
            ["stunned_in_the_past_second"] = (s, now) => Flag(s._stunsTaken.Within(1, now) > 0),
            ["enemy_stunned_with_two_handed_melee_weapon_recently"] = (s, now) => Flag(now - s._stunnedTwoHandedAt < RecentlySeconds),
            ["number_of_blind_enemies_in_your_presence"] = (s, now) => s.EnemiesWithinCells(s.PresenceCells(), now, i => s.MonsterBlinded(i, now)),
            ["num_warcries_used_recently"] = (s, now) => s._warcries.Within(RecentlySeconds, now),
            ["number_of_different_warcries_used_recently"] = (s, now) => s._warcriesAt.Values.Count(at => now - at < RecentlySeconds),
            ["have_ignited_an_enemy_recently"] = (s, now) => Flag(now - s._ignitedEnemyAt < RecentlySeconds),
            ["have_gained_power_charge_recently"] = (s, now) => Flag(now - s._powerChargeGainedAt < RecentlySeconds),
            ["have_triggered_skill_recently"] = (s, now) => Flag(now - s._triggeredAt < RecentlySeconds),
            ["have_been_heavy_stunned_recently"] = (s, now) => Flag(now - s._heavyStunnedAt < RecentlySeconds),
            ["has_player_minion_been_killed_recently"] = (s, now) => Flag(now - s._minionKilledAt < RecentlySeconds),
            ["have_hit_with_melee_attack_recently"] = (s, now) => Flag(now - s._meleeHitAt < RecentlySeconds),
            ["have_hit_with_melee_attack_in_past_8_seconds"] = (s, now) => Flag(now - s._meleeHitAt < 8),
            ["have_hit_with_projectile_attack_damage_in_past_8_seconds"] = (s, now) => Flag(now - s._projectileAttackHitAt < 8),
            ["number_of_enemies_in_close_range"] = (s, now) => s.EnemiesWithin(2, now),   // "within 2 metres"
            // Not the client's names, by the stats' texts:
            ["rare_or_unique_enemy_in_presence"] = (s, now) => Flag(s.EnemiesWithinCells(s.PresenceCells(), now, i => s._monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique) > 0),
            ["enemies_killed_recently_with_a_sword"] = (s, now) => s.MainHandBase?.Wieldable is 3 or 8 ? s._kills.Within(RecentlySeconds, now) : 0,
            ["have_attacked_recently"] = (s, now) => Flag(now - s._attackedAt < RecentlySeconds),
            ["have_summoned_a_totem_recently"] = (s, now) => Flag(now - s._totemAt < RecentlySeconds),
            ["twenty_fives_of_dexterity"] = (s, _) => s.CurrentSheet().Dexterity / 25,
            ["virtual_on_low_life"] = (s, _) => Flag(s.PlayerOnLowLife),
            ["on_low_life"] = (s, _) => Flag(s.PlayerOnLowLife),
            ["on_low_mana"] = (s, _) => Flag(s.PlayerOnLowMana),
            ["currently_has_no_energy_shield"] = (s, _) => Flag(s._playerEnergyShield <= 0),
            ["on_full_energy_shield"] = (s, _) => Flag(s._maximumEnergyShield > 0 && s._playerEnergyShield >= s._maximumEnergyShield),
            ["maximum_energy_shield"] = (s, _) => s._maximumEnergyShield,
            ["on_low_ward"] = (s, _) => Flag(s._maximumWard > 0 && s._playerWard <= s._maximumWard * LowWardFraction),
            ["missing_ward"] = (s, _) => Flag(s._maximumWard > 0 && s._playerWard < s._maximumWard),
            ["maximum_ward"] = (s, _) => s._maximumWard,
            ["in_readied_stance"] = (s, now) => Flag(s.InStance(now) && !s._stance!.Blood && !s._stance.Sand),
            ["in_blood_stance"] = (s, now) => Flag(s.InStance(now) && s._stance!.Blood),
            ["in_sand_stance"] = (s, now) => Flag(s.InStance(now) && s._stance!.Sand),
            ["is_readied"] = (s, now) => Flag(s.InStance(now)),
            ["skill_used_from_readied"] = (s, now) => Flag(s._usedReadied),
            ["is_readied_or_skill_used_from_readied"] = (s, now) => Flag(s.InStance(now) || s._usedReadied),
            ["has_used_a_skill_from_readied_stance_recently"] = (s, now) => Flag(now - s._readiedUseAt < RecentlySeconds),
            ["number_of_impales_extracted_in_past_8_seconds"] = (s, now) => s._impalesExtracted.Within(8, now),
            ["has_extracted_impale_past_8_seconds"] = (s, now) => Flag(s._impalesExtracted.Within(8, now) > 0),
            ["is_sprinting"] = (s, _) => Flag(s.SprintBenefits),   // what counts "while sprinting" asks get_sprinting_benefits (0x1427a23e0)
            ["in_stealth"] = (s, _) => Flag(s._stealthUntil is not null),
            ["has_broken_stealth_recently"] = (s, now) => Flag(now - s._stealthBrokenAt < RecentlySeconds),
            ["have_picked_up_a_remnant_recently"] = (s, now) => Flag(now - s._remnantAt < RecentlySeconds),
            ["number_of_fire_infusions_collected_last_8_seconds"] = (s, now) => Flag(now - s._infusionAt[(int)InfusionPoe2.Fire] < 8),     // whether any, not how many
            ["number_of_cold_infusions_collected_last_8_seconds"] = (s, now) => Flag(now - s._infusionAt[(int)InfusionPoe2.Cold] < 8),
            ["number_of_lightning_infusions_collected_last_8_seconds"] = (s, now) => Flag(now - s._infusionAt[(int)InfusionPoe2.Lightning] < 8),
            ["number_of_blade_pillars_in_presence"] = (s, now) => s.BladesInPresence(now),
            ["is_parrying"] = (s, _) => Flag(s.Parrying),
            ["is_active_blocking"] = (s, now) => Flag(s.Parrying || s.ShieldUp(now)),
            ["is_active_blocking_with_shield"] = (s, now) => Flag(!s.InBubble && s.ShieldUp(now)),
            ["have_blocked_with_active_block_recently"] = (s, now) => Flag(now - s._activeBlockAt < RecentlySeconds),
            ["have_successfully_parried_recently"] = (s, now) => Flag(now - s.LastParry < RecentlySeconds),
            ["have_used_a_mark_recently"] = (s, now) => Flag(now - s._markUsedAt < RecentlySeconds),
            ["life_flask_used_in_the_past_10_seconds"] = (s, now) => Flag(now - s._lifeFlaskAt < 10),
            ["have_dodge_rolled_recently"] = (s, now) => Flag(now - s._rolledAt < RecentlySeconds),
            // The blocks of ten seconds and the Glory of six have no state of their own in the client: names of ours.
            ["times_blocked_in_past_10_seconds"] = (s, now) => s._blocks.Within(10, now),
            ["glory_consumed_in_past_6_seconds"] = (s, now) => s._gloryConsumed.Within(6, now),
            ["number_of_glory_skills_used_in_last_6_seconds"] = (s, now) => s._glorySkills.Within(6, now),
            ["number_of_active_totems_in_presence"] = (s, now) => s._minions.Count(m => m.IsTotem && m.Life > 0 && now < m.Expires && s.InPresence(m, now)),
            ["have_blocked_recently"] = (s, now) => Flag(now - s._blockedAt < RecentlySeconds),
            ["spirit_reserved"] = (s, _) => s._activePersistent.Values.Sum(a => a.Reservation),
            ["current_frenzy_charges"] = (s, now) => s._charges.Count(ChargeTypePoe2.Frenzy, now),
            ["current_power_charges"] = (s, now) => s._charges.Count(ChargeTypePoe2.Power, now),
            ["is_ignited"] = (s, now) => Flag(s.HasBuff(s.PlayerId, "ignited", now)),
            ["is_bleeding"] = (s, now) => Flag(s.HasBuff(s.PlayerId, "bleeding", now)),
            ["is_poisoned"] = (s, now) => Flag(s.HasBuff(s.PlayerId, "poison", now)),
            ["is_shocked"] = (s, now) => Flag(now < s._playerShockUntil),
            ["currently_has_onslaught"] = (s, now) => Flag(s.HasBuff(s.PlayerId, OnslaughtBuff, now)),
            ["is_chilled"] = (s, now) => Flag(s.HasBuff(s.PlayerId, "chilled", now)),
            ["enemies_ignited_in_past_8_seconds"] = (s, now) => Within(s._ignitedAt, 8, now),      // not the client's names, these two
            ["enemies_frozen_in_past_8_seconds"] = (s, now) => Within(s._frozenAt, 8, now),
            ["is_on_ground_ice_chill"] = (s, now) => Flag(s.StandsOn("ChilledGround", now)),
            ["in_empowered_attack"] = (s, now) => Flag(s.CountsEmpowered(s._attackSkillInFlight) && now < s._attackFreeAt),   // not the client's name
            ["is_frozen"] = (s, now) => Flag(now < s._playerFrozenUntil),
            ["virtual_has_a_damaging_ailment"] = (s, now) => Flag(s._playerDots.Any(d => now < d.Until && d.Kind is "ignite" or "poison" or "bleeding")),
            ["is_leeching"] = (s, _) => Flag(s._leech.Count > 0),
            ["number_of_corpses_consumed_recently"] = (s, now) => s._corpsesTaken.Within(RecentlySeconds, now),
            ["number_of_spells_echoed_recently"] = (s, now) => s._spellsEchoed.Within(RecentlySeconds, now),
            [Poe2ConditionalStats.BloodRemoved] = (s, now) => s.BloodRemovedByHits(now),
            ["have_cast_spell_recently"] = (s, now) => Flag(s._spellsCastAt.Values.Any(at => now - at < RecentlySeconds)),
            ["amount_of_10%_mana_chunks"] = (s, _) => s._maximumMana > 0 ? s._playerMana * 10 / s._maximumMana : 0,
            ["number_of_recent_spell_crits"] = (s, now) => s._spellCriticals.Within(RecentlySeconds, now),
            ["random_movement_speed_share"] = (s, _) => s._hitSpeedShare,
            ["alternates_to_evasion"] = (_, now) => Flag((int)Math.Floor(now / 5) % 2 != 0),
            ["is_channelling"] = (s, _) => Flag(s._spellChannel is not null),
            ["using_charm"] = (s, now) => Flag(s._charmActiveUntil.Values.Any(until => now < until)),
            ["object_is_dual_wielding"] = (s, _) => Flag(s.MainHandBase?.Weapon is not null && s.OffHand?.Weapon is not null),
            // Not the client's names: the main hand's wieldable type.
            ["wielding_quarterstaff"] = (s, _) => Flag(s.MainHandBase?.Wieldable == 16),
            ["wielding_spear"] = (s, _) => Flag(s.MainHandBase?.Wieldable == 17),
            ["wielding_dagger"] = (s, _) => Flag(s.MainHandBase?.Wieldable == 1),
            ["wielding_crossbow"] = (s, _) => Flag(s.MainHandBase?.Wieldable == 18),
            ["wielding_bow"] = (s, _) => Flag(s.MainHandBase?.Wieldable == 6),
            ["number_of_active_totems"] = (s, now) => s._minions.Count(m => m.IsTotem && m.Life > 0 && now < m.Expires),
            ["number_of_times_have_been_hit_recently"] = (s, now) => s._hitsTaken.Within(RecentlySeconds, now),
            ["have_been_stunned_recently"] = (s, now) => Flag(s._stunsTaken.Within(RecentlySeconds, now) > 0),
            ["number_of_times_stunned_recently"] = (s, now) => s._stunsTaken.Within(RecentlySeconds, now),
            ["have_stunned_an_enemy_recently"] = (s, now) => Flag(now - s._stunnedEnemyAt < RecentlySeconds),
            ["have_hit_an_enemy_recently"] = (s, now) => Flag(now - s._hitEnemyAt < RecentlySeconds),
            ["have_killed_recently"] = (s, now) => Flag(now - s._killedAt < RecentlySeconds),
            // The hit being worked out does not count itself: its damage bonus is asked for after it is known to be critical.
            ["have_crit_recently"] = (s, now) => Flag(now - (s._criticalAt == now && !s._hitDone ? s._criticalBefore : s._criticalAt) < RecentlySeconds),
            ["have_crit_in_past_8_seconds"] = (s, now) => Flag(now - s._criticalAt < 8),
            ["have_chilled_an_enemy_recently"] = (s, now) => Flag(now - s._chilledEnemyAt < RecentlySeconds),
            ["have_consumed_infusion_recently"] = (s, now) => Flag(now - s._infusionConsumedAt < RecentlySeconds),
            ["has_arcane_surge"] = (s, now) => Flag(s.HasBuff(s.PlayerId, "arcane_surge", now)),
            ["energy_shield_recharge_started_in_past_2_seconds"] = (s, now) => Flag(s._recharging && now - s._rechargeBegunAt < 2),
            ["have_no_life_flask_uses"] = (s, _) => Flag(!s.LifeFlaskUsable()),
            ["curse_count"] = (s, now) => s.PlayerCurseCount(now),
            ["have_archon"] = (s, _) => Flag(s._archon is not null),
            ["is_life_leeching"] = (s, _) => Flag(s._leech.Any(l => l.Pool == InstanceCombatPoe2.LifePool)),
            ["virtual_number_of_flasks_used_in_past_8_seconds"] = (s, now) => Flag(now - s._lifeFlaskAt < 8 || now - s._manaFlaskAt < 8),
            ["number_of_rare_or_unique_enemies_in_your_presence"] = (s, now) => s._monsterStates.Length < s._monsters.Count ? 0
                : s.EnemiesInPresence(now).Count(i => s._monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique),
            ["number_of_own_minions_in_presence"] = (s, now) => s.AlliesInPresence(now, totems: false),
            ["you_are_inside_X_of_your_storms"] = (s, now) => s.StormsAt(s.Walk.Look(now), 0, now),
            ["number_of_own_companions_in_presence"] = (s, now) => s.CompanionsInPresence(now).Count(),
            ["number_of_own_companion_types_in_presence"] = (s, now) => s.CompanionsInPresence(now).Select(m => m.Monster.VarietyId).Distinct().Count(),
            ["have_used_a_command_skill_recently"] = (s, now) => Flag(s._commandsUsed.Values.Any(at => now - at <= RecentlySeconds)),
            ["number_of_active_minions"] = (s, now) => s.ActiveMinions(now).Count(),
            ["number_of_active_undead_minions"] = (s, now) => s.ActiveMinions(now).Count(s.IsUndead),
            ["is_at_maximum_rage"] = (s, _) => Flag(s._rage > 0 && s._rage >= s.MaximumRageLocked()),
            ["number_of_allies_in_presence"] = (s, now) => s.AlliesInPresence(now, totems: true),
            ["number_of_active_totems_in_presence"] = (s, now) => s.AlliesInPresence(now, totems: true) - s.AlliesInPresence(now, totems: false),
            ["current_darkness"] = (s, _) => (int)(s._darkness + 1e-9),
            ["is_at_maximum_darkness"] = (s, _) => Flag(s.MaximumDarknessLocked() is > 0 and var most && (int)(s._darkness + 1e-9) == most),
            ["number_of_shades_created_last_8_seconds"] = (s, now) => Within(s._shadesMade, 8, now),
            ["darkness_spent_last_8_seconds"] = (s, now) => Within(s._darknessSpent, 8, now),
            ["number_of_darkness_remnants_collected_last_8_seconds"] = (s, now) => Within(s._darknessRemnants, 8, now),
            ["effective_rage_for_per_rage_effects"] = (s, _) => s._rage == 0 ? 0 : RagePoe2.Effective(s.RageStat, s._rage),
            ["num_soul_eater_stacks"] = (s, _) => s._souls,
            ["number_of_enemies_shocked_recently"] = (s, now) => s._shocksDealt.Within(RecentlySeconds, now),
            ["number_of_life_flasks_used_in_past_8_seconds"] = (s, now) => Flag(now - s._lifeFlaskAt < 8),
            ["number_of_mana_flasks_used_in_past_8_seconds"] = (s, now) => Flag(now - s._manaFlaskAt < 8),
            ["number_of_endurance_charges_consumed_in_past_8_seconds"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Endurance, 8, now),
            ["number_of_frenzy_charges_consumed_in_past_8_seconds"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Frenzy, 8, now),
            ["number_of_power_charges_consumed_in_past_8_seconds"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Power, 8, now),
            ["number_of_endurance_charges_consumed_recently"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Endurance, RecentlySeconds, now),
            ["number_of_frenzy_charges_consumed_recently"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Frenzy, RecentlySeconds, now),
            ["number_of_power_charges_consumed_recently"] = (s, now) => s.ChargesConsumed(ChargeTypePoe2.Power, RecentlySeconds, now),
        };

    /// <summary>Tests: the player's life, mana and energy shield as they are to be; a loss of shield at <paramref name="lostAt"/> puts off its recharge.</summary>
    internal void SetPools(int? life = null, int? mana = null, int? shield = null, double? lostAt = null, int? ward = null)
    {
        lock (_lock) (_lastHitAt, _playerLife, _playerMana, _playerEnergyShield) = (lostAt ?? _lastHitAt, life ?? _playerLife, mana ?? _playerMana, shield ?? _playerEnergyShield);
        lock (_lock) _playerWard = ward ?? _playerWard;
    }

    /// <summary>Tests: the attack projectiles in flight.</summary>
    internal int SkillProjectilesInFlight { get { lock (_lock) return _skillProjectiles.Count; } }

    /// <summary>Tests: a monster's life as it is to be.</summary>
    internal void SetMonsterLife(int i, int life) { lock (_lock) _monsterLife[i] = life; }

    private static int Flag(bool holds) => holds ? 1 : 0;

    private int ChargesConsumed(ChargeTypePoe2 type, double seconds, double now) => _chargesConsumed[(int)type].Within(seconds, now);

    // The allies here are the player's minions and totems (as in Presence.cs).
    private int AlliesInPresence(double now, bool totems)
    {
        if (_minions.Count == 0) return 0;
        var at = Walk.Look(now);
        double reach = PresenceCells();
        return _minions.Count(m => m.Life > 0 && now < m.Expires && (totems || !m.IsTotem && m.Illusion is null) && Distance(MinionCell(m, now), at) <= reach);
    }

    // "{0}% increased Surrounded Area of Effect": of the area, so the radius by its root, as every area.
    private double SurroundedReach() => Poe2PassiveStats.Enabled ? Math.Sqrt(Math.Max(0, 1 + S(PassiveStatBag(), "surrounded_area_of_effect_+%") / 100.0)) : 1;
    private bool Surrounded(double now) => BagStat("always_is_surrounded") != 0 || EnemiesWithin(SurroundedMetres * SurroundedReach(), now)
        >= Math.Max(1, SurroundedEnemies + BagStat("required_enemies_to_be_considered_surrounded_offset"));   // "Require {0} fewer enemies"; at least one (inferred)

    private int EnemiesWithin(double metres, double now) => EnemiesWithinCells(AreaCells(10 * metres), now);   // a metre is 10 of the area radius units

    private int EnemiesWithinCells(double reach, double now, Func<int, bool>? which = null)
    {
        var at = Walk.Look(now);
        int count = 0;
        for (int i = 0; i < Math.Min(_monsters.Count, _monsterStates.Length); i++)   // none yet while the session is being built
        {
            if (!MonsterAlive(i) || which?.Invoke(i) == false) continue;
            var c = MonsterCell(i, now);
            double dx = c.X - at.X, dy = c.Y - at.Y;
            if (dx * dx + dy * dy <= reach * reach) count++;
        }
        return count;
    }

    /// <summary>A state of the player by the client's name of it (0: it does not hold, or is not known here).</summary>
    public int PlayerState(string name, double now)
    {
        lock (_lock) return PlayerStateLocked(name, now);
    }

    private int PlayerStateLocked(string name, double now) => PlayerStateOf.TryGetValue(name, out var state) ? state(this, now) : 0;

    /// <summary>The states this session knows.</summary>
    public static IEnumerable<string> PlayerStates => PlayerStateOf.Keys;

    // The summed stats without what the conditions add, the conditional ones among them and their states then.
    private Dictionary<string, int>? _unconditional;
    private List<(Poe2ConditionalStats.Row Row, int Value)> _conditional = [];
    private int[] _conditionalStates = [];

    // The stats that add one of the player's sums to another (AddFromSums), and to which.
    internal static readonly IReadOnlyDictionary<string, string> SumsOfSums = new Dictionary<string, string>
    {
        ["armour_increased_by_uncapped_fire_resistance"] = "physical_damage_reduction_rating_+%",
        ["evasion_rating_increased_by_uncapped_lightning_resistance"] = "evasion_rating_+%",
        ["ailment_threshold_increased_by_uncapped_chaos_resistance"] = "ailment_threshold_+%",
        ["additive_modifiers_to_life_regeneration_also_apply_to_mana_regeneration_rate"] = "mana_regeneration_rate_+%",
        ["additive_modifiers_to_mana_regeneration_also_apply_to_energy_shield_recharge_rate"] = "energy_shield_recharge_rate_+%",
        ["additive_modifiers_to_mana_regeneration_also_apply_to_mana_flask_recovery_amount"] = "flask_mana_to_recover_+%",
    };

    private bool ConditionsAsKept(double now)
    {
        for (int k = 0; k < _conditional.Count; k++)
            if (PlayerStateLocked(_conditional[k].Row.State, now) != _conditionalStates[k]) return false;
        return true;
    }

    private Dictionary<string, int> WithConditions(Dictionary<string, int> stats, double now)
    {
        if (!ReferenceEquals(stats, _unconditional)) (_unconditional, _conditional) = (stats, Poe2ConditionalStats.Of(stats, movement: false));
        if (_conditional.Count == 0 && !SumsOfSums.Keys.Any(stats.ContainsKey) && !stats.ContainsKey(RegenerationPerMinion)) return stats;
        _conditionalStates = [.. _conditional.Select(c => PlayerStateLocked(c.Row.State, now))];
        var with = new Dictionary<string, int>(stats, StringComparer.Ordinal);
        for (int k = 0; k < _conditional.Count; k++)
            if (Poe2ConditionalStats.Adds(_conditional[k].Row, _conditional[k].Value, _conditionalStates[k]) is var more and not 0)
                with[_conditional[k].Row.Plain] = with.GetValueOrDefault(_conditional[k].Row.Plain) + more;
        AddFromSums(with, now);
        return with;
    }

    // The increased Movement Speed whose condition holds.
    private int ConditionalMovement(double now) =>
        Poe2ConditionalStats.Of(CombatStatsLocked(now), movement: true).Sum(c => Poe2ConditionalStats.Adds(c.Row, c.Value, PlayerStateLocked(c.Row.State, now)));
}
