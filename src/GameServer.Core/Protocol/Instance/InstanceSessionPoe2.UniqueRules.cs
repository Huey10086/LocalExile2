using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the stats of uniques change in the rules of life, stuns, corpses, resistances and projectiles. Where the client works a value
/// out its function is named; the others only have their text.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- "You count as on Low Life" ---------------------------------------------------------------------------------

    private double _reachedLowLifeAt = double.NegativeInfinity;
    private bool _wasOnLowLife;

    private bool CountsAsLow(string stat, int points, int maximum) =>
        Poe2PassiveStats.Enabled && S(PassiveStatBag(), stat) is > 0 and var percent && points * 100L <= maximum * (long)percent;

    // "... while at {0}% of maximum Mana or below" (0x1427ae8cf); "... if you reached Low Life in the past {0} seconds".
    // "You count as on Low Life" (0x142642cbe), on its own.
    private bool CountsAsLowLife() => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "you_count_as_low_life") != 0
        || CountsAsLow("unique_you_count_as_on_low_life_while_at_%_of_maximum_mana_or_below", _playerMana, _maximumMana)
        || Poe2PassiveStats.Enabled && S(PassiveStatBag(), "unique_count_as_low_life_for_X_ms_on_reaching_low_life") is > 0 and var ms && observationTime - _reachedLowLifeAt < ms / 1000.0;

    // "You count as on Full Mana while at {0}% of maximum Mana or above": that share of the maximum, rounded, in place of all of it (0x1427aed9a).
    private bool PlayerOnFullMana => _playerMana >= (Poe2PassiveStats.Enabled && S(PassiveStatBag(), "full_mana_threshold_%_override") is not 0 and var percent
        ? (int)Math.Round(_maximumMana * (double)percent / 100, MidpointRounding.AwayFromZero) : _maximumMana);

    // ---- Each tick --------------------------------------------------------------------------------------------------

    private double _nextCorpseMeal = double.NegativeInfinity, _nextNearestCorpse = double.NegativeInfinity;

    private IEnumerable<byte[]> UniqueTick(double now)
    {
        bool low = _playerLife <= _maximumLife * LowLifeFraction;
        if (low && !_wasOnLowLife) _reachedLowLifeAt = now;
        _wasOnLowLife = low;
        if (!Poe2PassiveStats.Enabled || _playerLife <= 0) yield break;
        var s = PassiveStatBag();
        foreach (var m in PresenceAuras(s, now)) yield return m;
        foreach (var m in UniqueArmourTick(s, now)) yield return m;
        foreach (var m in UniquePresenceTick(s, now)) yield return m;
        foreach (var m in EverlastingTick(s, now)) yield return m;
        foreach (var m in UniqueBuffTick(s, now)) yield return m;
        SpectralFireTick(now);
        foreach (var m in SelfChaosTick(s, now)) yield return m;
        // "Every 3 seconds, Consume a nearby Corpse to Recover {0}% of maximum Life"; how near is not said (ours: in the Presence).
        if (S(s, "consume_nearby_corpse_every_3_seconds_to_recover_%_maximum_life") is > 0 and var share && now >= _nextCorpseMeal && NearestCorpse(now) is { } meal)
        {
            _nextCorpseMeal = now + 3;
            foreach (var m in UseCorpse(meal, now)) yield return m;
            if (Poe2PassiveStats.LifeRecoveryAllowed(CombatStatsLocked(now)))
                foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * share / 100.0)) yield return m;
        }
        // "Every {0} seconds, gain a Verisium Infusion".
        if (S(s, "gain_1_verisium_infusion_every_X_seconds") is not (> 0 and var every)) _nextVerisium = double.NaN;
        else if (double.IsNaN(_nextVerisium)) _nextVerisium = now + every;
        else if (now >= _nextVerisium)
        {
            _nextVerisium += every;
            foreach (var m in GainInfusion(InfusionPoe2.Verisium, 1, now)) yield return m;
        }
        // "Consume a Corpse in your Presence every {0} seconds".
        if (S(s, "unique_body_armour_consume_nearest_corpse_in_presence_every_x_seconds") is > 0 and var seconds && now >= _nextNearestCorpse && NearestCorpse(now) is { } nearest)
        {
            _nextNearestCorpse = now + seconds;
            foreach (var m in UseCorpse(nearest, now)) yield return m;
        }
    }

    private Corpse? NearestCorpse(double now)
    {
        var at = Walk.Cell(now);
        double reach = PresenceCells();
        return AllCorpses(now).Where(c => Distance(c.Cell, at) <= reach).MinBy(c => Distance(c.Cell, at));
    }

    // "{0}% chance to gain a Frenzy Charge when you Consume a Corpse".
    private List<byte[]> CorpseConsumed(double now)
    {
        _corpsesTaken.Add(now);
        if (!Poe2PassiveStats.Enabled) return [];
        var s = PassiveStatBag();
        int life = S(s, "gain_X_life_flask_charges_on_using_corpse"), mana = S(s, "gain_X_mana_flask_charges_on_using_corpse");
        List<byte[]> sent = life + mana > 0 ? AddFlaskCharges((kind, local) => (kind == Poe2FlaskRules.Kind.Life ? life : kind == Poe2FlaskRules.Kind.Mana ? mana : 0)
            * Poe2FlaskRules.ChargeGainFactor(kind, local, PlayerStatBag())) : [];
        if (Chance(S(s, "add_frenzy_charge_on_consuming_corpse_%_chance"))) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Frenzy, 1, now, s));
        return sent;
    }

    // ---- Resistances, leech, movement -------------------------------------------------------------------------------

    // "Modifiers to Maximum Block Chance instead apply to Maximum Resistances" (0x14263ca12, 0x14271d847).
    private static bool BlockRaisesResistances(Dictionary<string, int> s) => S(s, "maximum_block_modifiers_apply_to_maximum_resistances_instead") != 0;

    /// <summary>"No Movement Speed Penalty from Blocking Skills".</summary>
    public const string NoRaisedPenalty = "no_movement_penalty_while_shield_is_raised";

    private bool MonsterInPresence(int i, double now) => Distance(Walk.Look(now), MonsterCell(i, now)) <= PresenceCells();

    // "Chaos Resistance of Enemies in your Presence is 0": whatever else changes it.
    private bool ChaosResistanceGone(int i, double now) =>
        Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_in_presence_have_no_chaos_resistance") != 0 && MonsterInPresence(i, now);

    // "Excess Life Recovery from Leech is applied to Energy Shield": the leech goes on at full life while the shield has room (ours).
    private bool LeechFillsShield(Dictionary<string, int> s) => S(s, "life_leech_excess_goes_to_energy_shield") != 0 && _playerEnergyShield < _maximumEnergyShield;

    // The roll of the last hit taken, 0 to 100, for the random movement speed.
    private int _hitSpeedShare;

    // What the sheet's own sums get from other stats of the character.
    private IEnumerable<(string, uint, int)> UniqueSheetStats(Dictionary<string, int> s)
    {
        // "Energy Shield is increased by Uncapped Cold Resistance" (0x14264a9e2, one for one).
        if (S(s, "energy_shield_increased_by_uncapped_cold_resistance") != 0 && ResistanceSums(s, Poe2DamageType.Cold, observationTime).Uncapped is > 0 and var cold)
            yield return ("maximum_energy_shield_+%", 0u, cold);
        // "{0}% increased Maximum Life per socketed Grand Spectrum" (0x142645e55): each jewel has it, so it counts by itself.
        if (S(s, "maximum_life_+%_per_stackable_unique_jewel") * S(s, "number_of_stackable_unique_jewels") is not 0 and var life)
            yield return ("maximum_life_+%", 0u, life);
        // "Convert {0}% of maximum Life to twice as much Armour per 1% Chaos Resistance above 0%": of the capped resistance.
        if (S(s, "maximum_life_%_to_convert_to_twice_as_much_armour_per_1%_chaos_resistance") is > 0 and var loyal
            && ResistanceSums(s, Poe2DamageType.Chaos, observationTime) is var chaos && Poe2CombatRules.CappedResistance(chaos.Uncapped, chaos.Maximum) is > 0 and var resisted)
            yield return (Poe2CharacterStats.LifeToArmour, 0u, loyal * resisted);
        // "+{0} to maximum Life per Charm" (0x1426452d0: of the base life, by the charms in their slots).
        if (S(s, "maximum_life_+_per_charm") is not 0 and var charm) yield return ("base_maximum_life", 0u, charm * _flasks.Items.Count(e =>
            _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { Flask: { } flask } && Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm));
    }

    // ---- Hits -------------------------------------------------------------------------------------------------------

    // "Projectiles Pierce all Ignited enemies".
    private bool AlwaysPierces(int i, double now) =>
        Poe2PassiveStats.Enabled && S(PassiveStatBag(), "always_pierce_burning_enemies") != 0 && HasBuff(MonsterId(i), "ignited", now);

    private double DaggerFreezeMore() => Poe2PassiveStats.Enabled ? Math.Max(0, 1 + S(PassiveStatBag(), "unique_dagger_freeze_duration_+%_final") / 100.0) : 1;   // 0x1427856fc

    // "Ignites you inflict deal Damage {0}% faster per Ignite you have inflicted Recently, up to a maximum of 200%" (0x1427a5126), in
    // one sum with the other "faster": how many times the ignite's own speed.
    private double IgniteFaster(int i, SkillModifiers mods, double now)
    {
        int each = S(CombatStatsLocked(now), "ignites_you_inflict_deal_damage_+%_faster_per_ignite_inflicted_recently_up_to_200%"), blinded = BlindedIgniteFaster(i, now);
        if (each == 0 && blinded == 0) return 1;
        double own = 1 + mods.AilmentFaster.GetValueOrDefault(AilmentPoe2.Ignite) / 100.0;
        return (own + (Math.Min(200, each * _ignites.Within(RecentlySeconds, now)) + blinded) / 100.0) / own;
    }

    private bool NoElementalDamage => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "deal_no_elemental_damage") != 0;

    // "On Hitting an enemy, gains maximum added Cold damage equal to the enemy's Power for 20 seconds, up to a total of {0}": each
    // enemy once, as the stat's name has it (total_monster_power_of_enemies_hit) and the lightning twin does (InstanceSessionPoe2.UniqueWeaponRules.cs).
    private const string ColdOfPower = "local_maximum_added_cold_damage_equal_to_total_monster_power_of_enemies_hit_in_past_20_seconds_up_to_X";
    private readonly Dictionary<int, (double At, int Power)> _coldPowerHit = [];

    private void NotePowerHit(int i, double now)
    {
        if (_offHandStrikes || MainHandLocal(ColdOfPower) == 0) return;
        _coldPowerHit[i] = (now, WholePower(i));
    }

    // Damage the weapon adds by something of the character's: "per 1% Block Chance" (0x142673b8b), "Added Cold Damage per Player Level".
    private void AddWeaponDamage(Dictionary<string, int> t, double now, bool offHand)
    {
        if (!offHand && MainHand?.Weapon is null) return;
        if (!offHand && MainHandLocal(ColdOfPower) is > 0 and var most)
            t["attack_maximum_added_cold_damage"] = t.GetValueOrDefault("attack_maximum_added_cold_damage") + Math.Min(most, _coldPowerHit.Values.Where(h => now - h.At < PowerHitSeconds).Sum(h => h.Power));
        foreach (string end in new[] { "minimum", "maximum" })
        {
            if (t.GetValueOrDefault($"main_hand_attacks_with_this_weapon_{end}_added_physical_damage_per_1%_block_chance") is not 0 and var block)
                t[$"attack_{end}_added_physical_damage"] = t.GetValueOrDefault($"attack_{end}_added_physical_damage") + block * PlayerBlockChance(now);
            if ((offHand ? OffHandLocal : (Func<string, int>)MainHandLocal)($"local_{end}_added_cold_damage_per_player_level") is not 0 and var cold)
                t[$"attack_{end}_added_cold_damage"] = t.GetValueOrDefault($"attack_{end}_added_cold_damage") + cold * Math.Max(1, _level);
            // "Gains {0} to {1} Added Chaos damage per Rage".
            if (MainHandLocal($"local_{end}_added_chaos_attack_damage_+_per_rage") is not 0 and var chaos)
                t[$"attack_{end}_added_chaos_damage"] = t.GetValueOrDefault($"attack_{end}_added_chaos_damage") + chaos * PlayerStateLocked("effective_rage_for_per_rage_effects", now);
        }
    }
}
