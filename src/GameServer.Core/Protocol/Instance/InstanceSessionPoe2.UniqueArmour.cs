using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The rules of unique helmets, body armours, gloves and boots: what the player avoids or takes otherwise of a hit, resistances that
/// are set or gone, charges and Rage at their maximum, deflection, and what enemies in the Presence get. Where the client works a
/// value out its function is named (build 27491293); the others only have their text, and what that leaves open is marked "inferred".
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- A hit on the player ----------------------------------------------------------------------------------------

    // Of the hit that lands now: the share of its physical part an unlucky roll leaves, whether it was deflected, and the percent of
    // it that passes the energy shield.
    private double _physicalLuck = 1;
    private int _hitPastShield;

    // "Physical Damage of Enemies Hitting you is Unlucky": rolled twice, the physical part has the worse roll.
    private double PhysicalLuck(Poe2Monsters.Attack attack, int rolled)
    {
        if (rolled <= 0 || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "enemies_extra_damage_rolls_with_physical_damage") >= 0) return 1;
        return Math.Min(rolled, _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1)) / (double)rolled;
    }

    // "{0}% chance to avoid Projectiles" (avoid_projectiles_%_chance 0x1427a83a0).
    private bool AvoidsProjectile(double now) =>
        S(CombatStatsLocked(now), "base_avoid_projectiles_%_chance") is > 0 and var chance && CombatRandom.Next(100) < chance;

    // A hit's parts without those avoided: "{0}% chance to Avoid Fire Damage from Hits" (0x142754000 and the next two, physical
    // 0x1427dbbf0), each type by its own roll. What is avoided counts as neither taken nor prevented (inferred).
    private List<(Poe2DamageType Type, int Amount)> WithoutAvoided(List<(Poe2DamageType Type, int Amount)> parts, double now)
    {
        if (!Poe2PassiveStats.Enabled) return parts;
        var s = CombatStatsLocked(now);
        return [.. parts.Where(p => S(s, $"avoid_{p.Type.ToString().ToLowerInvariant()}_damage_%") is not (> 0 and var chance) || CombatRandom.Next(100) >= chance)];
    }

    // More and increased damage taken by the player's state: "{0}% less Damage taken if you have not been Hit Recently"
    // (damage_taken_+%_final 0x14276fb00), "Every Rage also grants {0}% increased Physical Damage Taken" (0x142772580: in one sum with
    // the other increased damage taken).
    private double UniqueTaken(Poe2DamageType type, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        var s = CombatStatsLocked(now);
        double factor = S(s, "damage_taken_+%_if_not_hit_recently_final") is not 0 and var final && _hitsTaken.Within(RecentlySeconds, now) == 0 ? Math.Max(0, 1 + final / 100.0) : 1;
        factor *= CharmTaken(s, type);
        if (type == Poe2DamageType.Physical && _rage > 0 && S(s, "physical_damage_taken_+%_per_rage") is not 0 and var each)
        {
            double sum = 100 + S(s, "base_damage_taken_+%");
            if (sum > 0) factor *= Math.Max(0, (sum + each * RagePoe2.Effective(RageStat, _rage)) / sum);
        }
        return factor;
    }

    // "{0}% of Damage taken from Hits bypasses Energy Shield if Energy Shield is below half" (0x142791bb0).
    private int HitPastShield() => Poe2PassiveStats.Enabled && _maximumEnergyShield > 0 && _playerEnergyShield * 2L < _maximumEnergyShield
        ? S(PassiveStatBag(), "hit_damage_bypass_energy_shield_%_when_below_half_energy_shield") : 0;

    // ---- Armour against a hit ---------------------------------------------------------------------------------------

    // "Defend against Hits as though you had {0}% more Armour per 1% current Energy Shield": whole percents (inferred).
    private double DefendingArmour(IReadOnlyDictionary<string, int> s, double armour) => _maximumEnergyShield > 0
        && S(s, "armour_+%_final_vs_hits_per_1%_current_energy_shield") is not 0 and var each
            ? armour * Math.Max(0, 1 + each * (int)(_playerEnergyShield * 100L / _maximumEnergyShield) / 100.0) : armour;

    // Whose hit is being mitigated.
    private int _mitigatedFrom = -1;

    // "+{0}% of Armour also applies to Elemental Damage per 5% Chance to Deflect that Hit": whole fives, before the chance's luck (inferred).
    private double DeflectingArmour(IReadOnlyDictionary<string, int> s, Poe2DamageType type, double armour, double now) =>
        type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning
            && _mitigatedFrom >= 0 && S(s, "x%_of_armour_applies_to_elemental_damage_per_5%_chance_to_deflect_each_hit") is > 0 and var each
                ? armour * each * (int)(DeflectChanceOf(_mitigatedFrom, now) * 20 + 1e-9) / 100.0 : 0;

    // ---- Deflection -------------------------------------------------------------------------------------------------

    // The chance (0–1) to deflect a hit of the monster's, without luck: all with "Deflect all Hits you take while you have Endurance
    // Charges" (always_deflect 0x142757520).
    private double DeflectChanceOf(int monster, double now)
    {
        if (monster < 0 || monster >= _monsters.Count) return 0;
        if (AlwaysDeflects(now)) return 1;
        return AccuracyAgainstPlayer(monster, now) is > 0 and var accuracy && DeflectionLocked(now) is > 0 and var rating ? DeflectChance(accuracy, rating) : 0;
    }

    // After a deflected hit: "Lose {0} Endurance Charge when you take Damage from a Deflected Hit", "Use a Random Charm when you
    // Deflect a Hit" (inferred: one of those that can be used now).
    private List<byte[]> Deflected(int damage, double now)
    {
        var sent = new List<byte[]>();
        if (!_hitDeflected || !Poe2PassiveStats.Enabled) return sent;
        var s = PassiveStatBag();
        if (damage > 0 && S(s, "lose_X_endurance_charges_when_damaged_by_deflected_hit") is > 0 and var lost) sent.AddRange(LoseCharges(ChargeTypePoe2.Endurance, lost, now));
        if (S(s, "use_a_random_charm_when_you_deflect_a_hit") != 0)
            foreach (var cell in _flasks.Items.Select(e => (e.X, e.Y)).OrderBy(_ => ChargeRandom.Next()).ToList())
                if (TriggerCharms(Poe2FlaskRules.CharmTrigger.None, now, null, only: cell) is { Count: > 0 } used) { sent.AddRange(used); break; }
        return sent;
    }

    // ---- Resistances ------------------------------------------------------------------------------------------------

    // "You have no Elemental Resistances", "You have no Lightning Resistance", "Chaos Resistance is zero": whatever else changes them
    // (0x14271f8f0, 0x142722230, 0x142723420).
    private static bool ResistanceGone(IReadOnlyDictionary<string, int> s, Poe2DamageType type) => Poe2PassiveStats.Enabled && type switch
    {
        Poe2DamageType.Chaos => S(s, "zero_chaos_resistance") != 0,
        Poe2DamageType.Lightning => S(s, "your_elemental_resistances_do_not_exist") != 0 || S(s, "your_lightning_resistance_does_not_exist") != 0,
        Poe2DamageType.Fire or Poe2DamageType.Cold => S(s, "your_elemental_resistances_do_not_exist") != 0,
        _ => false,
    };

    // "Lightning Resistance does not affect Lightning damage taken".
    private double ResistedFactor(IReadOnlyDictionary<string, int> s, Poe2DamageType type, double now, int penetration = 0) =>
        type == Poe2DamageType.Lightning && Poe2PassiveStats.Enabled && S(s, "lightning_resistance_does_not_apply_to_lighting_damage") != 0
            ? 1 : Poe2CombatRules.ResistFactor(Poe2CombatRules.Penetrated(_treatedAs90 ? 90 : PlayerResistanceLocked(type, now), penetration));

    // "Enemies in your Presence have no Elemental Resistances", and as ChaosResistanceGone: penetration changes nothing then.
    private bool ElementalResistancesGone(int i, Poe2DamageType type, double now) => type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning
        && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_in_presence_have_no_elemental_resistances") != 0 && MonsterInPresence(i, now);

    // "Enemies in your Presence have Lightning Resistance equal to yours": in place of their own with its curses and Exposure; the
    // player's penetration still counts (inferred).
    private int? LightningResistanceAsMine(int i, Poe2DamageType type, double now) => type == Poe2DamageType.Lightning && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "enemies_in_presence_lightning_resist_equal_to_yours") != 0 && MonsterInPresence(i, now) ? PlayerResistanceLocked(type, now) : null;

    // ---- Charges and Rage -------------------------------------------------------------------------------------------

    private IEnumerable<byte[]> LoseCharges(ChargeTypePoe2 type, int most, double now)
    {
        int lost = Math.Min(most, _charges.Count(type, now));
        if (lost <= 0) return [];
        _charges.Consume(type, lost, now);
        int left = _charges.Count(type, now);
        return left > 0 ? ApplyBuff(PlayerId, SkillChargesPoe2.BuffId(type), _charges.Ends(type) - now, now, stacks: left)
            : RemoveBuff(PlayerId, SkillChargesPoe2.BuffId(type));
    }

    // The power charges have just reached their maximum: "Shocks you when you reach maximum Power Charges" (4 seconds by the stat's
    // name), "Lose all Power Charges on reaching maximum Power Charges".
    private IEnumerable<byte[]> PowerChargesFull(Dictionary<string, int> s, double now)
    {
        if (S(s, "shocked_for_4_seconds_on_reaching_maximum_power_charges") != 0 && !PlayerAilmentImmune(PlayerAilmentPoe2.Shock, now))
        {
            foreach (var m in ShockPlayer(Poe2AilmentConstants.BaseShockMagnitude / 100.0 * SelfEffect("shocked_effect", now), 4, now)) yield return m;
            foreach (var m in PlayerAilmentNow(PlayerAilmentPoe2.Shock, now)) yield return m;
        }
        if (S(s, "lose_all_power_charges_on_reaching_maximum_power_charges") != 0)
            foreach (var m in LoseCharges(ChargeTypePoe2.Power, int.MaxValue, now)) yield return m;
    }

    private double _rageChargeAt = double.NegativeInfinity, _criticalTailwindAt = double.NegativeInfinity;

    // The Rage has just reached its maximum: "Gain a random Charge on reaching Maximum Rage, no more than once every {0} seconds",
    // "Lose all Rage on reaching Maximum Rage".
    private List<byte[]> RageFull(double now)
    {
        var sent = new List<byte[]>();
        if (!Poe2PassiveStats.Enabled) return sent;
        if (RageStat("gain_1_random_charge_on_reaching_maximum_rage_no_more_than_once_every_X_ms") is > 0 and var ms && now - _rageChargeAt >= ms / 1000.0 - 1e-9)
        {
            _rageChargeAt = now;
            sent.AddRange(GainChargesWithStats((ChargeTypePoe2)ChargeRandom.Next(3), 1, now, null));
        }
        if (RageStat("lose_all_rage_on_reaching_maximum_rage") != 0)
        {
            _rageRest = 0;
            sent.AddRange(SetRage(0, now));
        }
        return sent;
    }

    // What the player gains by a hit of its own, one that kills too: "{0}% chance to gain a Power Charge on Hit" and "on Critical Hit",
    // "Gain Tailwind on Critical Hit, no more than once per second", and by a spell's hit "Gain {0} Rage on Hit" (an attack's is in
    // RageOnAttackHit).
    private List<byte[]> GainsOnHit(bool critical, bool attack, uint skillId, double now)
    {
        var sent = new List<byte[]>();
        var s = PassiveStatBag();
        if (Roll(S(s, "add_power_charge_on_skill_hit_%"))) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null));
        if (critical && Roll(S(s, "add_power_charge_on_critical_strike_%"))) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null));
        if (critical && S(s, "gain_tailwind_on_critical_hit") != 0 && now - _criticalTailwindAt >= 1 - 1e-9)
        {
            _criticalTailwindAt = now;
            sent.AddRange(GainTailwind(skillId, 1, now));
        }
        if (!attack && S(s, "base_gain_x_rage_on_hit") is > 0 and var rage) sent.AddRange(GainRage(rage, now, fromHit: true));
        return sent;
    }

    // ---- Energy shield and life recharge ----------------------------------------------------------------------------

    private double _lifeRechargeFrom = double.NaN;

    // "Energy Shield Recharge is not interrupted by Damage if Recharge began Recently".
    private bool RechargeHolds(double now) => Poe2PassiveStats.Enabled && _recharging && now - _rechargeBegunAt < RecentlySeconds
        && S(PassiveStatBag(), "energy_shield_recharge_is_not_interrupted_if_recharge_begaen_recently") != 0;

    // "Life Recharges" (0x142652060): life does so beside the energy shield. The two share the delay, which either's loss begins anew
    // (inferred).
    private bool LifeRechargesToo => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "base_life_recharges_like_energy_shield") != 0;

    // ---- Enemies in the Presence ------------------------------------------------------------------------------------

    private const double PresenceAuraStep = 0.25;
    private double _nextPresenceAura = double.NegativeInfinity, _nextPresenceWeakness = double.NegativeInfinity;
    private readonly HashSet<int> _presenceBlinds = [], _presenceIntimidates = [];

    // "Enemies in your Presence are Blinded", "... are Intimidated": from entering it until leaving it. "Every second, inflicts Critical
    // Weakness on enemies in your Presence for {0} seconds".
    private IEnumerable<byte[]> PresenceAuras(Dictionary<string, int> s, double now)
    {
        if (now < _nextPresenceAura) yield break;
        // What passed since the last time, two steps at most.
        CountPresence(double.IsNegativeInfinity(_nextPresenceAura) ? 0 : Math.Min(2 * PresenceAuraStep, now - _nextPresenceAura + PresenceAuraStep), now);
        _nextPresenceAura = now + PresenceAuraStep;
        AggravateOnEntering(s, now);
        if (Poe2Build.Is101) BodachPresence(s, now);
        foreach (var m in ReserveEnemyLife(s, now)) yield return m;
        bool blinds = S(s, "enemies_in_presence_are_blinded") != 0 || S(s, "enemies_in_presence_are_blinded_by_the_wendigo") != 0,
            intimidates = S(s, "enemies_in_presence_are_intimidated") != 0;
        int weakens = S(s, "enemies_in_presence_gain_critical_weakness_every_second_for_seconds");
        if (!blinds && !intimidates && weakens <= 0 && _presenceBlinds.Count == 0 && _presenceIntimidates.Count == 0) yield break;
        bool weakensNow = weakens > 0 && now >= _nextPresenceWeakness;
        if (weakensNow) _nextPresenceWeakness = now + 1;
        for (int i = 0; i < _monsters.Count; i++)
        {
            bool near = MonsterAlive(i) && MonsterInPresence(i, now);
            if (near && blinds && MonsterModStat(i, "cannot_be_blinded") == 0)
            {
                // A blind of a hit's own takes the place of this one and ends: then this one is back.
                if (_presenceBlinds.Add(i) || !HasBuff(MonsterId(i), BlindBuff, now))
                    foreach (var m in ApplyBuff(MonsterId(i), BlindBuff, double.PositiveInfinity, now, values: [-BlindPercent, -BlindPercent])) yield return m;
            }
            else if (_presenceBlinds.Remove(i)) foreach (var m in RemoveBuff(MonsterId(i), BlindBuff)) yield return m;
            if (near && intimidates)
            {
                if (_presenceIntimidates.Add(i)) foreach (var m in IntimidateMonster(i, double.PositiveInfinity, now)) yield return m;
            }
            else if (_presenceIntimidates.Remove(i))
            {
                _intimidated.Remove(i);
                foreach (var m in HideBuff(MonsterId(i), IntimidatedBuff, now)) yield return m;
            }
            if (near && weakensNow) foreach (var m in WeakenToCriticals(i, 1, 0, now, weakens)) yield return m;
        }
    }
}
