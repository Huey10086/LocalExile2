using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// More of what unique helmets, body armours, gloves and boots do: stacking buffs (Fear Incarnate, Leviathan Scales, Daresso's
/// Dance), Gruelling Madness on enemies, costs paid in other ways, and rules for what immobilises. The amounts are the items' and
/// KeywordPopups'; the buffs' stats are those the client's BuffDefinitions name.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Buffs with stacks ------------------------------------------------------------------------------------------

    internal const string FearIncarnate = "fear_incarnate_buff", FearOverwhelming = "fear_overwhelming_buff", LeviathanScales = "leviathan_plate_stack", DaressosDance = "daressos_dance",
        ExecutionerBuff = "executioner";

    private readonly Dictionary<string, int> _wornStacks = [];

    /// <summary>The player's stacks of a buff a unique gives.</summary>
    public int WornStacks(string buff) { lock (_lock) return StacksOf(buff); }

    private int StacksOf(string buff) => _supportBuffs.ContainsKey(buff) ? _wornStacks.GetValueOrDefault(buff) : 0;

    // The buff with this many stacks (0: gone), each with its stats, all of them for `seconds` from now.
    private List<byte[]> SetStacks(string buff, int count, int most, double seconds, double now, params (string Id, uint Key, int Each)[] stats)
    {
        count = Math.Clamp(count, 0, most);
        if (count > 0 && _playerLife > 0)
        {
            _supportBuffs[buff] = now + seconds;
            _wornStacks[buff] = count;
            return [.. ApplyBuff(PlayerId, buff, seconds, now, stacks: count),
                .. GiveSpiritStats(buff, now, [.. stats.Select(s => (s.Id, s.Key, s.Each * count))])];
        }
        _wornStacks.Remove(buff);
        return _supportBuffs.Remove(buff) ? [.. RemoveBuff(PlayerId, buff), .. GiveSpiritStats(buff, now)] : [];
    }

    // KeywordPopups Leviathan Scales: "4% more Armour, +25% of Armour also applies to Lightning Damage. Leviathan Scales never expire, but
    // one Scale is lost each time you are Stunned. Maximum 10 stacks."
    private List<byte[]> SetScales(int count, double now) => SetStacks(LeviathanScales, count, 10, double.PositiveInfinity, now,
        ("base_armour_%_applies_to_lightning_damage", Poe2Build.Stat(22330), 25), ("armour_+%_final", Poe2Build.Stat(5007), 4));

    // Daresso's Dance: a Deflection Rating of 10% of the Evasion Rating and 2% increased Skill Speed each, at most 10.
    private List<byte[]> SetDance(int count, double now) => SetStacks(DaressosDance, count, 10, double.PositiveInfinity, now,
        ("base_deflection_rating_%_of_evasion_rating", Poe2Build.Stat(17274), 10), ("skill_speed_+%", Poe2Build.Stat(19624), 2));

    private readonly HashSet<int> _culledOnce = [];

    // The player's Culling Strike killed the i-th monster: "Gain {0} Fear Incarnate when you Cull a target". Each "grants 10% increased
    // Culling Strike Threshold and lasts 10 seconds. This duration is refreshed when you gain another", at most 20. Fear Overwhelming, the
    // item's other version, is the same with "5% increased Area of Effect for Attack Skills".
    private List<byte[]> OnCull(int i, double now)
    {
        if (_hitBy is not null || !Poe2PassiveStats.Enabled) return [];
        var s = PassiveStatBag();
        int incarnate = S(s, "grant_fear_incarnate_stack_on_culling_enemies"), overwhelming = S(s, "grant_fear_overwhelming_stack_on_culling_enemies");
        if (incarnate <= 0 && overwhelming <= 0 || !_culledOnce.Add(i)) return [];
        return [.. incarnate > 0 ? SetStacks(FearIncarnate, StacksOf(FearIncarnate) + incarnate, 20, 10, now, ("base_culling_strike_threshold_+%", Poe2Build.Stat(18738), 10)) : [],
            .. overwhelming > 0 ? SetStacks(FearOverwhelming, StacksOf(FearOverwhelming) + overwhelming, 20, 10, now, ("attack_area_of_effect_+%", Poe2Build.Stat(4652), 5)) : []];
    }

    // "Gain {0} Leviathan Scales for each Endurance Charge you consume", "Gain {0} Daresso's Dance whenever you Consume a Frenzy Charge".
    private List<byte[]> StacksForCharges(ChargeTypePoe2 type, int taken, double now)
    {
        if (taken <= 0 || !Poe2PassiveStats.Enabled) return [];
        var s = PassiveStatBag();
        int scales = S(s, "gain_X_leviathan_plate_stacks_per_endurance_charge_consumed"), dance = S(s, "gain_x_daressos_dance_when_you_consume_a_frenzy_charge");
        if (type == ChargeTypePoe2.Endurance && scales > 0) return SetScales(StacksOf(LeviathanScales) + scales * taken, now);
        return type == ChargeTypePoe2.Frenzy && dance > 0 ? SetDance(StacksOf(DaressosDance) + dance * taken, now) : [];
    }

    private List<byte[]> ScaleLostToStun(double now) => StacksOf(LeviathanScales) is > 0 and var scales ? SetScales(scales - 1, now) : [];

    // "Lose {0} Daresso's Dance when you take damage from a Hit".
    private List<byte[]> DanceHit(int damage, double now) => damage > 0 && StacksOf(DaressosDance) is > 0 and var dance
        && S(PassiveStatBag(), "lose_x_daressos_dance_stacks_when_you_take_damage_from_a_hit") is > 0 and var lost ? SetDance(dance - lost, now) : [];

    private double _nextScale = double.NaN;

    private IEnumerable<byte[]> UniqueStacksTick(Dictionary<string, int> s, double now)
    {
        // "Gain 1 Leviathan Scale every {0} seconds", the first that long after the item is put on (inferred).
        int every = S(s, "unique_body_armour_gain_1_leviathan_plate_every_Xms");
        if (every <= 0)
        {
            _nextScale = double.NaN;
            if (S(s, "gain_X_leviathan_plate_stacks_per_endurance_charge_consumed") == 0) foreach (var m in SetScales(0, now)) yield return m;
        }
        else if (double.IsNaN(_nextScale)) _nextScale = now + every / 1000.0;
        else if (now >= _nextScale)
        {
            _nextScale += every / 1000.0 * Math.Max(1, Math.Floor((now - _nextScale) * 1000 / every + 1));
            if (StacksOf(LeviathanScales) is var scales && scales < 10) foreach (var m in SetScales(scales + 1, now)) yield return m;
        }
        if (StacksOf(DaressosDance) > 0 && S(s, "gain_x_daressos_dance_when_you_consume_a_frenzy_charge") == 0) foreach (var m in SetDance(0, now)) yield return m;
        // "You have Executioner": "100% increased Culling Strike Threshold and 100% increased Damage with Hits against Enemies that are on
        // Low Life", for as long as the item is worn.
        bool executioner = S(s, "has_executioner_buff") != 0;
        if (executioner && !HasBuff(PlayerId, ExecutionerBuff, now)) foreach (var m in GiveExecutioner(double.PositiveInfinity, now)) yield return m;
        else if (!executioner && now >= _executionerUntil && StacksOf(ExecutionerBuff) > 0) foreach (var m in SetStacks(ExecutionerBuff, 0, 1, 0, now)) yield return m;
        foreach (var m in MadnessTick(s, now)) yield return m;
        foreach (var m in BlindOnYouTick(s, now)) yield return m;
    }

    // ---- Gruelling Madness ------------------------------------------------------------------------------------------

    private double _nextMadness = double.NaN;

    /// <summary>The Gruelling Madness on the i-th monster now.</summary>
    public int MonsterMadness(int i) => MonsterMadness(i, observationTime);

    // "Enemies in your Presence gain 1 Gruelling Madness each second"; and the ones lost go from the buff (UniqueWeaponStacks.cs).
    private IEnumerable<byte[]> MadnessTick(Dictionary<string, int> s, double now)
    {
        bool inflicts = S(s, "enemies_in_your_presence_gain_a_stack_of_gruelling_madness_every_second") != 0;
        if (!inflicts) _nextMadness = double.NaN;
        else if (double.IsNaN(_nextMadness)) _nextMadness = now + 1;
        else if (now >= _nextMadness)
        {
            _nextMadness += Math.Max(1, Math.Floor(now - _nextMadness + 1));
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && MonsterInPresence(i, now))
                    foreach (var m in Madden(i, 1, now)) yield return m;
        }
        foreach (var (i, on) in _madness.ToList())
        {
            int left = MonsterAlive(i) ? MonsterMadness(i, now) : 0;
            if (left == on.Count) continue;
            if (left == 0) _madness.Remove(i);
            else _madness[i] = (left, on.At + (on.Count - left) * MadnessLossSeconds);
            foreach (var m in left == 0 ? RemoveBuff(MonsterId(i), MadnessBuff)
                : ApplyBuff(MonsterId(i), MadnessBuff, _madness[i].At + left * MadnessLossSeconds - now, now, stacks: left)) yield return m;
        }
    }

    // ---- Time in the Presence ---------------------------------------------------------------------------------------

    private readonly Dictionary<int, double> _secondsInPresence = [];   // of the rare and unique monsters

    private void CountPresence(double seconds, double now)
    {
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterRareOrUnique(i) && MonsterAlive(i) && MonsterInPresence(i, now)) _secondsInPresence[i] = _secondsInPresence.GetValueOrDefault(i) + seconds;
    }

    // "Deal {0}% increased Damage with Hits to Rare or Unique Enemies for each second they've ever been in your Presence, up to a maximum of
    // 200%": whole seconds (inferred), worn or not in that time ("ever").
    private int DamageForPresence(int i, Dictionary<string, int> s) =>
        S(s, "unique_damage_+%_vs_rare_or_unique_enemy_per_second_ever_in_presence_up_to_max") is > 0 and var each && MonsterRareOrUnique(i)
            ? Math.Min(200, each * (int)(_secondsInPresence.GetValueOrDefault(i) + 1e-6)) : 0;

    // ---- What a use costs -------------------------------------------------------------------------------------------

    // "Sacrifice {0}% of maximum Life to gain that much Energy Shield when you Cast a Spell"; "Sacrificing Life cannot reduce you below 1 Life"
    // (KeywordPopups Sacrifice).
    private IEnumerable<byte[]> SacrificeForShield(uint skillId, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "sacrifice_%_maximum_life_to_gain_as_es_on_spell_cast") is not (> 0 and var share)
            || CastEffect(skillId)?.Is("Spell") != true || Math.Min(_playerLife - 1, _maximumLife * share / 100) is not (> 0 and var life)) return [];
        _playerLife -= life;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before = _playerLife + life, after = _playerLife, maximum = _maximumLife, amount = life }, skillId);
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife), .. RecoverShield(life, now)];
    }

    // "Take {0}% of Mana Costs you pay for Skills as Physical Damage". KeywordPopups TakeManaCostAsDamage: "Upfront Costs will result in taking
    // the damage all at once as a Hit. A per-second costs will instead result in taking Damage per second, which is damage over time, and thus
    // not a Hit." As every physical hit it meets the armour; inferred: nobody's hit is neither evaded, blocked nor deflected, and it comes
    // once the use has begun.
    private const string PainOfCost = "skills_deal_you_x%_of_mana_cost_as_physical_damage", OwnHitEffect = "server:own_hit";

    private void PainOfCosts(uint skillId, int mana, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), PainOfCost) is not (> 0 and var share) || mana * share / 100 is not (> 0 and var damage)) return;
        Schedule(now, t => _playerLife <= 0 ? [] : DamagePlayer(new(damage, damage, 0, 0, 0, 0, SkillId: skillId) { Effect = OwnHitEffect }, t, avoidable: false));
    }

    private double _painDue;

    // The same of a cost per second (Mana Tempest's drain).
    private IEnumerable<byte[]> PainOfDrain(int mana, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), PainOfCost) is not (> 0 and var share)) return [];
        _painDue += DotTaken(Poe2DamageType.Physical, mana * share / 100.0, now);
        int whole = (int)_painDue;
        _painDue -= whole;
        return GroundDamagePlayer(whole, now);
    }

    // ---- Immobilising -----------------------------------------------------------------------------------------------

    // "Cannot Immobilise enemies": the player's hits build up no Heavy Stun, Freeze, Electrocution or Pin.
    private bool NeverImmobilises => _hitBy is null && WornFlag("cannot_immobilise_enemies");

    // "Immobilise enemies at {0}% buildup instead of 100%": the share of the full bar at which the player's hits immobilise.
    private double ImmobilisesAt => _hitBy is null && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "crowd_control_effects_are_triggered_at_%_poise_threshold_instead") is > 0 and var percent ? percent / 100.0 : 1;

    // ---- Damage and defence -----------------------------------------------------------------------------------------

    // "Increases and Reductions to Spell damage also apply to Attacks" (0x1426c2e00 and each type's, 0x1426ca990, 0x1426d0160,
    // 0x1426d27a0): the spell's sums join the attack's.
    private static void SpellDamageForAttacks(Dictionary<string, int> t)
    {
        if (t.GetValueOrDefault("additive_spell_damage_modifiers_apply_to_attack_damage") == 0) return;
        void Join(string attack, params string[] spell) => t[attack] = t.GetValueOrDefault(attack) + spell.Sum(id => t.GetValueOrDefault(id));
        Join("attack_damage_+%", "spell_damage_+%", "spell_damage_+%_from_dexterity", "spell_damage_+%_from_iron_will", "spell_damage_+%_from_rage");
        Join("physical_attack_damage_+%", "spell_physical_damage_+%");
        Join("fire_attack_damage_+%", "spell_fire_damage_+%");
        Join("cold_attack_damage_+%", "spell_cold_damage_+%");
    }

    private static bool IsElemental(Poe2DamageType type) => type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning;

    // "Current Energy Shield also grants Elemental Damage reduction": as armour of that amount against it.
    private double ShieldAsArmour(IReadOnlyDictionary<string, int> s, Poe2DamageType type) =>
        IsElemental(type) ? _playerEnergyShield * (double)S(s, "current_energy_shield_%_as_elemental_damage_reduction") / 100 : 0;

    // "Your Hits can Penetrate Elemental Resistances down to a minimum of -50%".
    private int PenetratedBy(Poe2DamageType type, int resistance, int penetration)
    {
        if (!IsElemental(type) || !WornFlag("elemental_penetration_can_go_down_to_override")) return Poe2CombatRules.Penetrated(resistance, penetration);
        return penetration > 0 && resistance > -50 ? Math.Max(-50, resistance - penetration) : resistance;
    }

    private byte LeechedPool(byte pool) =>
        CombatRules && pool == InstanceCombatPoe2.LifePool && WornFlag("convert_all_life_leech_to_energy_shield_leech") ? InstanceCombatPoe2.EnergyShieldPool : pool;

    // ---- Queen of the Forest ----------------------------------------------------------------------------------------

    private bool _evasionForSpeed;

    // "Increases Movement Speed by 25%, plus 1% per {0} Evasion Rating, up to a maximum of 75%. Other Modifiers to Movement Speed except for
    // Sprinting do not apply": the evasion rating itself comes from the sheet, so it is asked for once the sheet is there.
    private Poe2CharacterStats.Sheet WithEvasionSpeed(Poe2CharacterStats.Sheet sheet)
    {
        if (_evasionForSpeed || !Poe2PassiveStats.Enabled || S(SheetStatBag(), "movement_speed_is_only_base_+1%_per_x_evasion_rating") is not (> 0 and var each)) return sheet;
        _evasionForSpeed = true;
        try { return sheet with { MovementOnly = Math.Min(75, 25 + (int)(ArmourAndEvasionLocked(observationTime).Evasion / each)) }; }
        finally { _evasionForSpeed = false; }
    }
}
