using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's offence as the client computes it (Agents/docs/poe2-offence-calc.md; <see cref="Poe2OffenceCalc"/>,
/// <see cref="Poe2OffenceStats"/>), behind <see cref="OffenceCalc"/> (env <c>Game_POE2_OFFENCE_CALC</c>, on by default;
/// =0 restores the earlier rules):
/// <list type="bullet">
/// <item>a gem hit's damage per type: the client's hit damage calculators over the weapon (or the spell's base damage),
/// the global added damage, the gem level's share of both (GESSPL BaseMultiplier as
/// active_skill_attack_damage_+permyriad_final_from_gem), conversion, the combined increases and mores of the passives, the
/// worn items, the quest rewards and the gem's own stats; the supports' damage stays the cast's
/// <see cref="SkillCastPoe2.DamageMore"/>, and the wave 101 passive increase is not added again;</item>
/// <item>with <see cref="CombatRules"/>: the player's accuracy (6 a level past the first, 6 a point of dexterity, the
/// weapon's, the increases), its falloff over grid distance (20 → 120 cells, Character.ot's −90 %), the chance to hit
/// a monster (1.25 A / (A + 0.3 E)) and the monsters' chance to hit the player (1 − 0.95 E / (E + 4 A)), both between 5 %
/// and 100 %; the attack's critical chance (permyriad, rounded, capped) and bonus ((100 + local) × the bonus +%).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The default of each session's <see cref="OffenceCalc"/> (env Game_POE2_OFFENCE_CALC=0 turns it off).</summary>
    public static bool OffenceCalcDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OFFENCE_CALC") != "0";

    /// <summary>Whether the player's offence follows the client's calculators (see the class notes).</summary>
    public bool OffenceCalc { get; set; } = OffenceCalcDefault;

    /// <summary>Metadata/Characters/Character.ot's offence stats (Steam build 26744644).</summary>
    public static readonly IReadOnlyDictionary<string, int> CharacterOtOffence = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["accuracy_rating_per_level"] = 6,
        ["unarmed_base_critical_strike_chance"] = 500,
        ["base_critical_hit_damage_bonus"] = 100,
        ["accuracy_rating_+%_final_at_max_distance_scaled"] = -90,
    };

    /// <summary>The player's offence stats for a cast (or none): Character.ot, the level and attributes, the global
    /// stats of the passives, quest rewards and worn items, the main hand's weapon values, and the cast's gem stats
    /// (its main stat set's constant and level stats, its base damage, its BaseMultiplier).</summary>
    public Poe2OffenceStats PlayerOffence(SkillCastPoe2? cast, double now)
    {
        lock (_lock) return PlayerOffenceLocked(cast, now);
    }

    // With a spell part: that stat set's stats and base damage stand in for the main set's (each stat set is its own
    // calculation context in the client; the part's stats are its constant and level stats merged, Poe2Spells.Resolve).
    private Poe2OffenceStats PlayerOffenceLocked(SkillCastPoe2? cast, double now, SpellPayload? part = null, int increase = 0, Dictionary<string, int>? target = null, FlameWallAddedPoe2? wall = null, int onto = -1, bool draw = true)
    {
        var t = OffenceBag(cast?.Weapon, cast?.Skill.Stats, now, draw);
        if (increase != 0) t["damage_+%"] = t.GetValueOrDefault("damage_+%") + increase;   // for the target of this hit
        wall?.AddTo(t);
        void Add(string id, int v) => t[id] = t.GetValueOrDefault(id) + v;
        foreach (var (id, v) in target ?? []) Add(id, v);
        if (cast is not null && draw) GainAsRandomElement(t);
        if (cast?.Invoked == true) t["generic_ongoing_triggerer_is_invocation_skill"] = 1;
        if (cast is not null)
        {
            Add("damage_+%", ModifiersOf(cast).ConnectedDamage);
            if (_lichCharged.Contains(cast.SkillId)) Add(LichChargeDamage, BagStat(LichCharge));
            if (part is not null)
            {
                foreach (var (id, v) in part.Stats) Add(id, v);
                t["base_spell_critical_strike_chance"] = SpellCriticalBase(t, part.Critical);
                foreach (var h in part.Hit)
                {
                    string type = Poe2OffenceCalc.Types[(int)h.Type];
                    t[$"spell_minimum_base_{type}_damage"] = h.Minimum;
                    t[$"spell_maximum_base_{type}_damage"] = Math.Max(h.Minimum, h.Maximum);
                }
            }
            else if (cast.Effect?.Sets is [var main, ..]) foreach (var (id, v) in main.Stats) Add(id, v);
            if (part is null && cast.LevelSet(0) is { } level)
            {
                foreach (var (id, v) in level.Stats) Add(id, v);
                t["base_spell_critical_strike_chance"] = SpellCriticalBase(t, level.SpellCritical);
                foreach (var (type, (min, max)) in level.Damage)
                {
                    t[$"spell_minimum_base_{type}_damage"] = min;
                    t[$"spell_maximum_base_{type}_damage"] = Math.Max(min, max);
                }
                if (level.Multiplier != 0) t["active_skill_attack_damage_+permyriad_final_from_gem"] = level.Multiplier;
            }
            else if (part is null && cast.Combat?.Hits is { Count: > 0 } hits && hits[0].Multiplier != 0)
                t["active_skill_attack_damage_+permyriad_final_from_gem"] = hits[0].Multiplier;
            // A spell's supports; an attack's are in its record (or WithPlayerDamage adds them).
            if (part is not null || cast.LevelSet(0) is { Damage.Count: > 0 }) foreach (var (id, v) in ModifiersOf(cast).CalculatorStats) Add(id, v);
            AddWardCost(t, GemCombat(cast.SkillId)?.Ward ?? 0, GemModifiers(cast.SkillId));
            AddCrystalGain(t, ModifiersOf(cast));
            if (_hitConditions is not null) foreach (var added in AddedByWay(ModifiersOf(cast))) AddOnWay(t, added);
            // The client's 0x142661803: a spell that is not channelled.
            if (cast.Is("Spell") && !cast.Is("Channel")) Add("non_skill_base_all_damage_%_to_gain_as_lightning", t.GetValueOrDefault(ArchmageGain));
            if (cast.Is("Spell") && !cast.Is("Channel")) Add("non_skill_base_all_damage_%_to_gain_as_fire", t.GetValueOrDefault(PactGain));
            if (cast.TempestGain > 0) Add("non_skill_base_all_damage_%_to_gain_as_lightning", cast.TempestGain);
            // What the meta gem gives the spells socketed in it (Fire Spell on Hit).
            if (_socketedSkills.ContainsKey(cast.SkillId) && GemOf(cast.SkillId & ~0xf00u) is { Gem: var metaGem, Level: var metaLevel }
                && metaGem.At(metaLevel)?.Combat?.Meta.GetValueOrDefault("damage_+%") is > 0 and var increased) Add("damage_+%", increased);
            if (cast.Is("Spell")) AddDefiler(t, cast.SkillId);
            if (cast.Triggered) t["skill_is_triggered"] = 1;
            if (cast.ByTotem) t["skill_used_by_totem"] = 1;
            if (cast.FateMore != 0) t["spell_damage_+%_final_from_spellflux"] = cast.FateMore;
            if (cast.Combat is { } cost && Poe2PassiveStats.Costs(PassiveStatBag(), cost, cast.Effect?.Types).Life is > 0 and var life) t["life_cost"] = life;
            var flags = cast.Effect?.Sets is [var first, ..] ? first.Flags : [];
            Poe2SkillFlags.Apply(t, cast.Effect?.Types, part is null ? flags : flags.Concat(part.Flags), MainHandClass);
            if (cast.Is("Spell") && _archon is not null) AddArchonConversion(t);
            if (_socketedSkills.ContainsKey(cast.SkillId)) t["skill_is_triggered"] = 1;   // the spells in the meta gems
            if (Blackflame(cast)) Add("non_skill_base_fire_damage_%_to_convert_to_chaos", 100);
            AddSkillGains(t, cast.Gem, cast.Effect?.Types);
            if (onto >= 0) foreach (var (id, v) in TargetGains(onto, spell: true, now)) Add(id, v);
        }
        // Before 1.0; there it is the calculator's own, with using_mana_flask, whatever its text ("during any Flask Effect") says.
        if (!Poe2Build.Is100 && _recoveries.Any(r => r is { Pool: InstanceCombatPoe2.ManaPool, Start: not null }))
            Add("spell_damage_+%", t.GetValueOrDefault("spell_damage_+%_during_mana_flask_effect"));
        return _offences.Of(t);
    }

    /// <summary>What the player's stats make of a skill's own damage over time of a type, as the client's
    /// X_skill_dot_damage_to_deal_per_minute do (0x1426d6d30 physical, 0x1426d8780 fire, 0x1426dc6d0 cold, 0x1426de750 lightning,
    /// 0x1426e0be0 chaos, their _area_ forms; 2000 random cases under the emulator): 1 + the sum of all increases, times each
    /// "more". Spell and projectile damage count only for a set that says so (spell_ and
    /// projectile_damage_modifiers_apply_to_skill_dot), area damage for an area's; what is for hits or attacks never does.</summary>
    internal static double SkillDotFactor(Poe2OffenceStats s, Poe2DamageType type, bool spell, bool projectile, bool area, int chaosResistance = 0, double more = 0)
    {
        string name = Poe2OffenceCalc.Types[(int)type];
        bool elemental = type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning;
        List<string> sums = ["combined_all_damage", $"combined_{name}_damage"];
        if (elemental) sums.Add("combined_elemental_damage");
        if (area) sums.Add("combined_all_area_damage");
        if (projectile) sums.Add("combined_all_projectile_damage");
        // A part that inherits spell damage also inherits type-specific spell modifiers. In particular,
        // Ervig's Cane grants both Fungal Terrain and a more multiplier for its physical spore cloud.
        if (spell)
        {
            sums.Add("combined_spell_all_damage");
            sums.Add($"combined_spell_{name}_damage");
            if (elemental) sums.Add("combined_spell_elemental_damage");
        }
        double increase = sums.Sum(x => s[x + "_+%"]) + s["damage_over_time_+%"] + s[$"{name}_damage_over_time_+%"] + more;
        if (type == Poe2DamageType.Fire) increase += s["burn_damage_+%"];
        // Growing Peril: 1 % for each x % of chaos resistance (0x1426d5f20).
        if (type == Poe2DamageType.Chaos && s["chaos_damage_over_time_+%_per_x_capped_chaos_damage_resistance_for_growing_peril"] is > 0 and var each)
            increase += Math.Max(0, chaosResistance) / each;
        // The type's damage over time multiplier (total_X_dot_multiplier_+, chaos 0x14274d9c0) is a factor of its own.
        double multiplier = Math.Max(0, 1 + s[$"{name}_dot_multiplier_+"] / 100.0);
        return sums.Aggregate(multiplier * Math.Max(0, 1 + increase / 100), (factor, x) => factor * Math.Max(0, 1 + s[x + "_+%_final"] / 100.0));
    }

    private double SpellDotIncreases(SpellCast c, Poe2DamageType type)
    {
        if (!OffenceCalc || (c.Def.DotPart ?? c.Def.Main) is not { } part) return 1;
        return SkillDotFactor(PlayerOffenceLocked(c.Cast, observationTime, part), type, part.Flags.Contains("spell_damage_modifiers_apply_to_skill_dot"),
            part.Flags.Contains("projectile_damage_modifiers_apply_to_skill_dot"), part.Flags.Contains("is_area_damage"),
            type == Poe2DamageType.Chaos ? PlayerResistanceLocked(Poe2DamageType.Chaos, observationTime) : 0);
    }

    // The player's part of the calculators' stats: Character.ot, the level, the attributes, the global stats and the main
    // hand, as the skill record `stats` of the weapon attack `weapon` has it.
    private Dictionary<string, int> OffenceBag(AttackPoe2? weapon, IReadOnlyList<(uint Key, int Value)>? stats, double now, bool draw = true)
    {
        var t = new Dictionary<string, int>(CharacterOtOffence, StringComparer.Ordinal);
        void Add(string id, int v) => t[id] = t.GetValueOrDefault(id) + v;
        var sheet = CurrentSheet();
        t["level"] = Math.Max(1, _level);
        t["strength"] = sheet.Strength;
        t["dexterity"] = sheet.Dexterity;
        t["intelligence"] = sheet.Intelligence;
        t["maximum_mana"] = sheet.MaximumMana;
        t["spirit"] = SpiritMaximumUnlocked();
        t["spirit_unreserved"] = Math.Max(0, SpiritMaximumUnlocked() - SpiritReserved);   // 0x142647db0
        foreach (var (id, v) in CombatStatsLocked(now)) Add(id, v);
        foreach (var (id, v) in PlayerDebuffStats()) if (id is EnfeebledDamage or BlindAccuracy) Add(id, v);
        // "Gain {0}% of Damage as Extra Damage of a random Element": drawn for each hit, not for the panel.
        if (draw && t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_random_element") is > 0 and var extra)
            Add($"non_skill_base_all_damage_%_to_gain_as_{Poe2OffenceCalc.Types[1 + CombatRandom.Next(3)]}", extra);
        if (t.GetValueOrDefault("non_skill_base_physical_damage_%_to_gain_as_random_element") is > 0 and var ofPhysical)
            Add($"non_skill_base_physical_damage_%_to_gain_as_{Poe2OffenceCalc.Types[1 + CombatRandom.Next(3)]}", ofPhysical);
        // "Increased Damage with Unarmed Attacks": no code of the client reads it; in the one sum of attack damage (inferred).
        if (MainHand?.Weapon is null) Add("attack_damage_+%", t.GetValueOrDefault("unarmed_damage_+%"));
        // Inferred: the client reads it for minions alone; by its text it is the bow's physical attack damage.
        if (MainHand?.Wieldable == 6) Add("physical_attack_damage_+%", t.GetValueOrDefault("physical_bow_damage_+%"));
        if (t.GetValueOrDefault("gain_accuracy_rating_equal_to_intelligence") != 0) Add("accuracy_rating", sheet.Intelligence);
        if (t.GetValueOrDefault("gain_accuracy_rating_equal_to_strength") != 0) Add("accuracy_rating", sheet.Strength);
        AvatarConverts(t);
        KaomConverts(t, now);
        AddOffenceStates(t, now);
        // combined_attack_all_damage_+% counts the 75s in the sum of a shield's armour and evasion; the rule asks one stat for it.
        if (OffHand?.Wieldable is 12 or 21 or 28 or 29 && t.ContainsKey("attack_damage_+%_per_75_armour_or_evasion_on_shield") && OffHandDefences() is var held)
            t["base_shield_physical_damage_reduction_rating"] = held.Armour + held.Evasion;
        AddUniqueOffence(t, now);
        foreach (var state in PlayerStateOf) if (state.Value(this, now) is var holds and not 0) t[state.Key] = holds;
        if (MainHand?.Weapon is { } item)
        {
            t["has_main_hand_weapon_stats"] = 1;
            // "{0}% increased Weapon Damage per 10 Strength" (0x1426c67d8).
            Add("attack_damage_+%", t.GetValueOrDefault("weapon_damage_+%_per_10_str") * sheet.Strength / 10);
            // "Base Critical Hit Chance for Attacks with Weapons is {0}%": before the skill's own and the weapon's (0x142740538).
            t["main_hand_weapon_critical_strike_chance"] = t.GetValueOrDefault(WeaponCriticalOverride) is > 0 and var instead ? instead : item.Critical;
            t["main_hand_weapon_accuracy_rating"] = MainHandLocal("local_accuracy_rating");
            t["main_hand_no_critical_strike_multiplier"] = MainHandLocal("local_no_critical_strike_multiplier");
            t["main_hand_local_critical_strike_multiplier_+"] = MainHandLocal("local_critical_strike_multiplier_+");
        }
        if (weapon is { } w)
        {
            // The weapon's range by damage type from the skill's record (InstanceGemsPoe2.DamageKeys: its elemental mods and
            // the supports' conversions in it), or one physical range for a record without them; the client reads them as the main hand's weapon stats (unarmed: the class's fist values,
            // read the same way, as a fist counts as the hand's weapon stats for these calculators' purpose).
            t["has_main_hand_weapon_stats"] = 1;
            var record = (stats ?? []).ToDictionary(s => s.Key, s => s.Value);
            bool byType = InstanceGemsPoe2.DamageKeys.Values.Sum(k => record.GetValueOrDefault(k.Min)) == w.MinimumDamage
                && InstanceGemsPoe2.DamageKeys.Values.Sum(k => record.GetValueOrDefault(k.Max)) == w.MaximumDamage;
            foreach (var (type, keys) in InstanceGemsPoe2.DamageKeys)
            {
                string name = type.ToString().ToLowerInvariant();
                int low = byType ? record.GetValueOrDefault(keys.Min) : type == DamageType.Physical ? w.MinimumDamage : 0;
                int high = byType ? record.GetValueOrDefault(keys.Max) : type == DamageType.Physical ? w.MaximumDamage : 0;
                t[$"main_hand_weapon_minimum_{name}_damage"] = low;
                t[$"main_hand_weapon_maximum_{name}_damage"] = Math.Max(low, high);
            }
            t["main_hand_base_weapon_attack_duration_ms"] = w.AttackMs;
            if (MainHand?.Weapon is null) t["main_hand_weapon_critical_strike_chance"] = t["unarmed_base_critical_strike_chance"];
        }
        return t;
    }

    // The main hand's WieldableClasses row, 0 for none.
    private int MainHandClass => MainHandBase is { Weapon: not null, Wieldable: int held } ? held : 0;

    // What the calculators' conditions ask about the player (Poe2OffenceConditions100): the hands, the pools, the charges, the
    // Heralds, the flasks and charms at work.
    private void AddOffenceStates(Dictionary<string, int> t, double now)
    {
        // In the skill's own attack speed already (InstanceSessionPoe2.AddRageSpeed).
        t.Remove("attack_speed_+%_per_rage");
        t.Remove("attack_speed_+%_per_2_rage");
        // The table's sum has it as the client's with no critical hit in the past 4 seconds.
        if (PlayerStateLocked("have_crit_recently", now) != 0) t.Remove("critical_strike_multiplier_+_if_have_not_dealt_critical_strike_recently");
        t["has_main_hand_weapon"] = MainHandClass != 0 ? 1 : 0;
        t["main_hand_weapon_type"] = t["main_hand_wieldable_type"] = MainHandClass;
        t["off_hand_wieldable_type"] = OffHand?.Wieldable ?? 0;
        t["object_is_dual_wielding"] = MainHandClass != 0 && OffHand?.Weapon is not null ? 1 : 0;
        t["attack_is_dual_wielding"] = t["object_is_dual_wielding"];
        t["weapon_set_index"] = _weaponSet + 1;
        AddFormStates(t, now);
        (t["maximum_life"], t["maximum_mana"], t["maximum_energy_shield"]) = (_maximumLife, _maximumMana, _maximumEnergyShield);
        if (BlindOnYou(t) is not 0 and var blind) t["accuracy_rating_+%_final_from_blinded"] = blind;
        t["virtual_on_full_life"] = PlayerCountsAsFullLife ? 1 : 0;
        t["virtual_on_low_life"] = PlayerOnLowLife ? 1 : 0;
        t["on_full_mana"] = PlayerCountsAsFullMana ? 1 : 0;
        t["on_low_mana"] = PlayerOnLowMana ? 1 : 0;
        t["spirit_unreserved"] = Math.Max(0, SpiritMaximumUnlocked() - SpiritReserved);
        t["current_endurance_charges"] = _charges.Count(ChargeTypePoe2.Endurance, now);
        t["current_frenzy_charges"] = _charges.Count(ChargeTypePoe2.Frenzy, now);
        t["current_power_charges"] = _charges.Count(ChargeTypePoe2.Power, now);
        int heralds = 0;
        foreach (var active in _activePersistent.Values)
            if (SkillKind(active.SkillId) is { } k && k.Gem.Effect.Is("Herald"))
            {
                heralds++;
                if (AffectedByHerald.TryGetValue(k.Gem.Effect.Id, out string? stat)) t[stat] = 1;
            }
        t["number_of_active_heralds"] = heralds;
        t["using_charm"] = _charmActiveUntil.Values.Any(until => now < until) ? 1 : 0;
        bool life = _constantFlaskShown > 0 || _recoveries.Any(r => r is { Pool: InstanceCombatPoe2.LifePool, Start: not null }), mana = _recoveries.Any(r => r is { Pool: InstanceCombatPoe2.ManaPool, Start: not null });
        (t["using_life_flask"], t["using_mana_flask"], t["using_flask"]) = (life ? 1 : 0, mana ? 1 : 0, life || mana ? 1 : 0);
        if (now - _lifeFlaskAt < 8) t["number_of_life_flasks_used_in_past_8_seconds"] = 1;
        // "Gain {0}% of damage as Fire damage per 2% Chance to Block" (0x142660975), "Gain {0}% of Damage as Extra Physical Damage per ten
        // percent missing Mana" (0x14265fe76: the whole tenths times the hundredths of a percent): each in the sum of what all damage gains.
        if (t.GetValueOrDefault("non_skill_all_damage_%_to_gain_as_fire_+_per_2%_attack_block_chance") is not 0 and var perBlock)
            t["non_skill_base_all_damage_%_to_gain_as_fire"] = t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire") + perBlock * (PlayerBlockChance(now) / 2);
        if (t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical_per_10%_missing_mana_permyriad") is not 0 and var perMana && _maximumMana > 0)
            t["non_skill_base_all_damage_%_to_gain_as_physical"] = t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical")
                + perMana * (int)(Math.Max(0, _maximumMana - _playerMana) * 10L / _maximumMana) / 100;
        // virtual_damage_+%_from_presence_of_companion (0x142801da0), one of the sum in combined_all_damage_+%.
        if (t.GetValueOrDefault("damage_+%_while_in_presence_of_companion") is not 0 and var beside && CompanionsInPresence(now).Any())
            t["damage_+%"] = t.GetValueOrDefault("damage_+%") + beside;
        // "Increases and Reductions to Companion Damage also apply to you".
        if (t.GetValueOrDefault("companion_damage_increases_and_reductions_also_affects_you") != 0)
            t["damage_+%"] = t.GetValueOrDefault("damage_+%") + CompanionDamageSum(t);
    }

    private static readonly IReadOnlyDictionary<string, string> AffectedByHerald = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["HeraldOfThunderPlayer"] = "affected_by_herald_of_thunder", ["HeraldOfIcePlayer"] = "affected_by_herald_of_ice",
        ["HeraldOfAshPlayer"] = "affected_by_herald_of_ash", ["HeraldOfBloodPlayer"] = "affected_by_herald_of_blood",
        ["HeraldOfPlaguePlayer"] = "affected_by_herald_of_agony",
    };

    /// <summary>A cast's hit damage per type as the client computes it (the main hand's for an attack, the spell's
    /// otherwise), or null when the offence calculators are off or the cast deals no hit damage.</summary>
    internal IReadOnlyDictionary<string, (int Min, int Max)>? OffenceDamage(SkillCastPoe2 cast, double now)
    {
        if (!OffenceCalc) return null;
        bool spell = cast.LevelSet(0) is { Damage.Count: > 0 };
        bool attack = !spell && cast.Weapon is not null;
        if (!spell && !attack) return null;
        var s = PlayerOffence(cast, now);
        string hand = spell ? "spell" : "main_hand";
        var result = new Dictionary<string, (int Min, int Max)>(StringComparer.Ordinal);
        foreach (var type in Poe2OffenceCalc.Types)
        {
            var (min, max) = s.Damage(hand, type);
            if (max > 0) result[type] = (min, Math.Max(min, max));
        }
        return result;
    }

    /// <summary>The hit damage per type of one part of a spell as the client computes it (the spell hand's damage of
    /// that stat set, with the player's increases: the passives', the items', the quest rewards'), or null when the
    /// offence calculators are off. Without it a spell hit for its gem's base damage only.</summary>
    internal IReadOnlyList<SpellDamage>? OffenceSpellDamage(SkillCastPoe2 cast, SpellPayload part, double now) =>
        OffenceCalc ? [.. SpellDamageOf(PlayerOffenceLocked(cast, now, part)).Where(d => !cast.Is("Spell") || SpellsDeal(d.Type))] : null;

    private static List<SpellDamage> SpellDamageOf(Poe2OffenceStats s)
    {
        var result = new List<SpellDamage>();
        for (int i = 0; i < Poe2OffenceCalc.Types.Length; i++)
        {
            var (min, max) = s.Damage("spell", Poe2OffenceCalc.Types[i]);
            if (max > 0) result.Add(new((Poe2DamageType)i, min, Math.Max(min, max)));
        }
        return result;
    }
}
