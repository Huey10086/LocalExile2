using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What lines of runes, soul cores, idols and talismans do that belong to no calculator of the client: each is asked from the worn
/// items' stats at the place it works (Agents/docs/poe2-gear-stats.md lists them).</summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- The player's hits ----

    // "Targets that are Blinded, Maimed, and Bleeding cannot Evade your Hits": all three.
    private bool CannotEvadeAiling(int i, double now) => Keystone("hits_cannot_be_evaded_vs_blinded_maimed_bleeding_enemies")
        && HasBuff(MonsterId(i), BlindBuff, now) && HasBuff(MonsterId(i), "maim", now) && HasBuff(MonsterId(i), "bleeding", now);

    // "Critical Hit chance is Lucky against Parried enemies", and against Surprised ones: the roll that counts is the better of two.
    private double? LuckyCritical(double? roll, int i, double now) => roll is { } r && CriticalRerolls && (MonsterSurprised(i, now)
        || _hitBy is null && Keystone("critical_chance_luck_against_parry_debuffed_enemies") && MonsterParried(i, now)) ? Math.Min(r, CombatRandom.NextDouble() * 100) : roll;

    // After an attack's hit: "Attacks Break Armour equal to {0}% of maximum Runic Ward".
    private IEnumerable<byte[]> SocketablesAfterAttack(int i, uint skillId, Dictionary<string, int> s, double now)
    {
        if (S(s, "break_armour_on_attack_hit_%_of_max_ward") is > 0 and var share)
            foreach (var m in BreakArmour(skillId, i, (int)((long)_maximumWard * share / 100), now)) yield return m;
    }

    // "Enemies you Curse take {0}% increased Damage" (a mark is no curse).
    private int CursedTaken(int i, double now) => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_damage_taken_+%_while_cursed") is not 0 and var value
        && _debuffs.TryGetValue(i, out var list) && list.Any(d => d.Kind == Poe2SkillKinds.Kind.Curse && now < d.Until) ? value : 0;

    // The player's mark activated: "Gain Onslaught for {0} seconds when your Marks Activate", "A random Skill that requires Glory generates
    // {0}% of its maximum Glory when your Marks Activate".
    private IEnumerable<byte[]> OnMarkActivated(double now)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        var s = PassiveStatBag();
        foreach (var m in GrantOnslaught(S(s, "gain_onslaught_for_x_seconds_when_your_marks_activate"), now)) yield return m;
        foreach (var m in HoldYourApplause(now)) yield return m;
    }

    // ---- Hits on the player ----

    // When the player last blinded each monster.
    private readonly Dictionary<int, double> _blindedAt = [];

    // "Enemies have no Critical Damage Bonus for {0} seconds after you Blind them", "Hits against you have no Critical Damage Bonus while on
    // Consecrated Ground".
    private bool NoCriticalBonusAgainstYou(int monster, double now)
    {
        if (!Poe2PassiveStats.Enabled) return false;
        var s = PassiveStatBag();
        return S(s, "enemies_you_blind_have_no_crit_bonus_for_x_seconds") is > 0 and var seconds && _blindedAt.TryGetValue(monster, out double at) && now < at + seconds
            || S(s, "self_take_no_extra_damage_from_critical_strikes_while_on_consecrated_ground") != 0 && OnConsecratedGround(Walk.Cell(now), now);
    }

    // ---- What goes on by itself ----

    private bool _lowLifeBefore;
    private double _lowLifeChargeAt = double.NegativeInfinity;

    // "Gain 1 Endurance Charge on reaching Low Life, only once every 2 seconds".
    private IEnumerable<byte[]> OnReachingLowLife(Dictionary<string, int> s, double now)
    {
        bool low = PlayerOnLowLife, reached = low && !_lowLifeBefore;
        _lowLifeBefore = low;
        if (reached) foreach (var m in AffinitiesOnLowLife(s, now)) yield return m;
        if (!reached || S(s, "gain_endurance_charge_on_reaching_low_life_once_per_2s") is not (> 0 and var charges) || now < _lowLifeChargeAt + 2) yield break;
        _lowLifeChargeAt = now;
        foreach (var m in GainChargesWithStats(ChargeTypePoe2.Endurance, charges, now, s)) yield return m;
    }

    // "Allies in your Presence Regenerate {0}% of your Maximum Life per second", in life a minute.
    private double AllyLifeOfYours(Minion m, double now) => _maximumLife / 100.0
        * PresenceStat(m, "allies_in_presence_life_regeneration_rate_per_minute_equal_to_your_maximum_life_%", now);

    private double _sprintingSince;

    // "When you stop Sprinting, gain Guard equal to {0}% of maximum Life per second spent Sprinting, up to a maximum of 20%, for 4 seconds".
    private IEnumerable<byte[]> GuardAfterSprint(double now) =>
        _playerLife > 0 && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "gain_guard_after_sprinting_equal_to_x%_of_maximum_life_per_second_sprinted_up_to_20%") is > 0 and var share
            ? GainGuard((int)(_maximumLife * Math.Min(20, share * (now - _sprintingSince)) / 100), 4, now) : [];

    // The life hits took in the past 8 seconds.
    private readonly List<(double At, int Life)> _lifeLostToHits = [];

    // After a hit that cost life: "Gain Guard equal to {0}% of maximum Life for 4 seconds on taking Savage Hit" (KeywordPopups SavageHit: "a
    // Hit that removes at least 15% of Maximum Life").
    private IEnumerable<byte[]> OnLifeLostToHit(int lost, double now)
    {
        if (lost <= 0 || !Poe2PassiveStats.Enabled) return [];
        var s = PassiveStatBag();
        if (S(s, "gain_armour_from_%_life_loss_from_hits_lasting_8_seconds") != 0)
        {
            _lifeLostToHits.RemoveAll(l => now - l.At >= 8);
            _lifeLostToHits.Add((now, lost));
            ForgetCombatStats();   // the sheet shows the armour
        }
        return lost * 100L >= _maximumLife * 15L ? GainGuard((int)((long)_maximumLife * S(s, "gain_guard_%_of_maximum_life_for_4_seconds_on_taking_savage_hit") / 100), 4, now) : [];
    }

    // "Gain Armour equal to {0}% of Life Lost from Hits in the past 8 seconds".
    private double ArmourOfLifeLost(IReadOnlyDictionary<string, int> s, double now) =>
        Poe2PassiveStats.Enabled && S(s, "gain_armour_from_%_life_loss_from_hits_lasting_8_seconds") is > 0 and var share
            ? _lifeLostToHits.Where(l => now - l.At < 8).Sum(l => (double)l.Life) * share / 100 : 0;

    // "Increases and Reductions to Movement Speed also apply to Energy Shield Recharge Rate".
    private static int RechargeOfMovement(IReadOnlyDictionary<string, int> s) =>
        Poe2PassiveStats.Enabled && S(s, "increases_and_reductions_to_move_speed_apply_to_es_recharge_rate") != 0 ? S(s, "base_movement_velocity_+%") : 0;

    private int _manaTowardsRecharge;
    private double _rechargedByManaAt = double.NegativeInfinity;

    // "Energy Shield Recharge starts after spending a total of 2000 Mana, no more than once every 2 seconds". Ours: what is spent beyond
    // counts for the next, and mana spent within the two seconds counts too.
    private void RechargeAfterMana(int mana, double now)
    {
        if (!Keystone("energy_shield_recharge_starts_after_spending_2000_mana_every_2_seconds")) { _manaTowardsRecharge = 0; return; }
        _manaTowardsRecharge += mana;
        if (_manaTowardsRecharge < 2000 || now < _rechargedByManaAt + 2) return;
        (_manaTowardsRecharge, _rechargedByManaAt) = (_manaTowardsRecharge % 2000, now);
        StartRecharge(now);
    }
}
