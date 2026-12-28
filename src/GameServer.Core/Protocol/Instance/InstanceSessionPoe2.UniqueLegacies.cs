using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Three uniques whose lines name a keyword; the client's KeywordPopups row says what it does: Mageblood's Mage's Legacies, Cradle of
/// Blood's Bloodwell and Veilpiercer's Dark Whispers.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Mageblood ----

    // Data/Balance/UniqueMagesLegacy (1.0): the stats and values of the fourteen legacies, in the table's order. The lines' value is 1 to
    // 14, the row from one.
    private static readonly (string Name, (string Id, int Value)[] Stats)[] MagesLegacies =
    [
        ("Amethyst", [("base_chaos_damage_resistance_%", 45)]),
        ("Basalt", [("physical_damage_reduction_rating_+%", 150)]),
        ("Bismuth", [("base_resist_all_elements_%", 45)]),
        ("Diamond", [("critical_strike_chance_+%", 75)]),
        ("Gold", [("base_item_found_rarity_+%", 45)]),
        ("Granite", [("base_physical_damage_reduction_rating", 2000)]),
        ("Jade", [("base_evasion_rating", 2000)]),
        ("Quicksilver", [("base_movement_velocity_+%", 30)]),
        ("Ruby", [("base_fire_damage_resistance_%", 60), ("base_maximum_fire_damage_resistance_%", 5)]),
        ("Sapphire", [("base_cold_damage_resistance_%", 60), ("base_maximum_cold_damage_resistance_%", 5)]),
        ("Silver", [("skill_speed_+%", 30)]),
        ("Stibnite", [("evasion_rating_+%", 150)]),
        ("Sulphur", [("consecrated_ground_while_stationary_radius", 25), ("damage_+%", 60)]),
        ("Topaz", [("base_lightning_damage_resistance_%", 60), ("base_maximum_lightning_damage_resistance_%", 5)]),
    ];

    // "Only one instance of each Mage's Legacy can apply its bonus to you at a time"; "All Mage's Legacies have {0}% increased effect per
    // duplicate Mage's Legacy you have". Inferred: a duplicate is each legacy beyond the first of its kind; whole values.
    private static IEnumerable<(string Id, int Value)> LegacyStats(IReadOnlyCollection<(string Id, int Value)> item)
    {
        var worn = item.Where(s => s.Id.StartsWith("local_unique_mages_legacy_", StringComparison.Ordinal) && !s.Id.EndsWith("_per_duplicate_mages_legacy", StringComparison.Ordinal)
            && s.Value >= 1 && s.Value <= MagesLegacies.Length).Select(s => s.Value).ToList();
        if (worn.Count == 0) return [];
        int percent = 100 + item.Where(s => s.Id == "local_unique_mages_legacy_effect_+%_per_duplicate_mages_legacy").Sum(s => s.Value) * (worn.Count - worn.Distinct().Count());
        return worn.Distinct().SelectMany(l => MagesLegacies[l - 1].Stats.Select(s => (s.Id, s.Value * percent / 100)));
    }

    // ---- Cradle of Blood ----

    private const string BloodwellSeconds = "unique_local_flask_consumes_all_charges_on_use_to_grant_bloodwell_for_x_seconds";
    private double _freeFlaskAt = double.NegativeInfinity;

    // "Requires no charge to use. Cannot be used more than once per second".
    private static bool UsesNoCharges(Dictionary<string, int> local) => local.GetValueOrDefault("unique_local_flask_uses_no_charges") != 0;

    // KeywordPopups Bloodwell: "causes you to Gain 1% of Damage as Extra Physical damage per 10 Flask charges consumed to grant it".
    // Inferred: whole percents.
    private IEnumerable<byte[]> GiveBloodwell(int charges, int seconds, double now) => charges < 10 || seconds <= 0 ? []
        : GrantSupportBuff(0, "bloodwell", seconds, now, ("non_skill_base_all_damage_%_to_gain_as_physical", Poe2Build.Stat(17448), charges / 10));

    // "Gains {0} Charges when you use a skill per 1% of maximum Life in that Skill's Upfront Cost"; parts of a charge are kept.
    private List<byte[]> FlaskChargesOfLifeCost(int life) => life <= 0 || _maximumLife <= 0 ? []
        : AddFlaskCharges((_, local) => local.GetValueOrDefault("unique_local_flask_gain_x_charges_for_each_%_of_maximum_life_spent_on_upfront_skill_costs") * life * 100.0 / _maximumLife);

    // ---- Veilpiercer ----

    // KeywordPopups DarkWhispers: "Curses you inflict have 4% increased Curse Magnitudes for each Dark Whisper you have. You can have a
    // maximum of 10 Dark Whispers. Dark Whispers last for 8 seconds, and this duration is refreshed whenever you gain more. When Dark
    // Whispers expire, you Lose 3% of Life, Mana, and Energy Shield for each of them, over 4 seconds."
    private const int MostWhispers = 10, WhisperMagnitude = 4, WhisperLoss = 3;
    private const double WhisperSeconds = 8, WhisperLossSeconds = 4;
    private int _whispers, _whispersLost;
    private double _whispersUntil, _whisperLossUntil = double.NegativeInfinity, _nextWhisper = double.NaN, _whisperMana, _whisperShield;

    /// <summary>The Dark Whispers the player has.</summary>
    public int DarkWhispers { get { lock (_lock) return _whispers; } }

    private bool CursedEnemyNear(double now) => _debuffs.Any(d => d.Value.Any(x => x.Kind == Poe2SkillKinds.Kind.Curse && now < x.Until)
        && MonsterAlive(d.Key) && MonsterInPresence(d.Key, now));

    // "Gain {0} Dark Whisper every second there is a Cursed Enemy in your Presence".
    private IEnumerable<byte[]> WhispersTick(Dictionary<string, int> s, double dt, double now)
    {
        int gain = S(s, "gain_dark_whispers_every_second_there_is_a_cursed_enemy_in_presence");
        if (gain <= 0 || !CursedEnemyNear(now)) _nextWhisper = double.NaN;
        else if (double.IsNaN(_nextWhisper)) _nextWhisper = now + 1;
        else if (now >= _nextWhisper)
        {
            _nextWhisper += 1;
            _whispers = Math.Min(MostWhispers, _whispers + gain);
            _whispersUntil = now + WhisperSeconds;
            foreach (var m in GrantSupportBuff(0, "dark_whispers", WhisperSeconds, now, ("curse_effect_+%", Poe2Build.Stat(1373), WhisperMagnitude * _whispers))) yield return m;
        }
        if (_whispers > 0 && now >= _whispersUntil)
        {
            (_whispersLost, _whispers, _whisperLossUntil) = (_whispers, 0, now + WhisperLossSeconds);
            foreach (var m in ApplyBuff(PlayerId, "dark_whispers_expired", WhisperLossSeconds, now)) yield return m;
            yield break;
        }
        if (WhisperLossPerMinute(now) is not (> 0 and var percent)) { (_whisperMana, _whisperShield) = (0, 0); yield break; }
        _whisperMana += _maximumMana * percent / 6000.0 * dt;
        _whisperShield += _maximumEnergyShield * percent / 6000.0 * dt;
        if (Math.Min(_playerMana, (int)(_whisperMana + 1e-6)) is > 0 and var mana)
        {
            _whisperMana -= mana;
            _playerMana -= mana;
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
        }
        if (Math.Min(_playerEnergyShield, (int)(_whisperShield + 1e-6)) is > 0 and var shield)
        {
            _whisperShield -= shield;
            _playerEnergyShield -= shield;
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        }
    }

    // The buff's stat is life_loss_%_per_minute, of the maximum; the life goes with the other losses (Degenerate), never the last point.
    private int WhisperLossPerMinute(double now) => now <= _whisperLossUntil ? (int)(WhisperLoss * _whispersLost * 60 / WhisperLossSeconds) : 0;

    // ---- Belmund's Bandolier, Eventide Petals ----

    // By skill: until when its shots take no bolt.
    private readonly Dictionary<uint, double> _freeBolts = [];

    // "{0}% chance when you Reload an empty clip for that Crossbow skill to not expend Ammunition for 4 seconds", from when it is loaded.
    private void MayKeepBolts(uint skillId, double loaded)
    {
        if (Poe2PassiveStats.Enabled && S(PassiveStatBag(), "crossbow_attack_%_chance_to_not_consume_ammo_for_4_seconds_after_reloading_an_empty_clip") is > 0 and var chance && Chance(chance))
            _freeBolts[skillId] = loaded + 4;
    }

    // "{0}% increased Ice Crystal Life" and "Ice Crystals have {0}% increased maximum Life per 5% Cold Resistance you have" (of whole
    // fives), in one sum (0x14281e4db, 0x14281e522).
    private int CrystalLifeIncrease(double now) => BagStat("ice_crystal_maximum_life_+%")
        + (BagStat("ice_crystal_maximum_life_+%_per_5%_cold_resistance") is var each and not 0 ? each * (PlayerResistanceLocked(Poe2DamageType.Cold, now) / 5) : 0);

    // ---- Dreadroar ----

    // "Recover {0}% of maximum Life per maximum Rage over 4 seconds when you Warcry while at maximum Rage", then "Lose all Rage when you
    // use a Warcry to empower 1 additional Attack per {0} Rage Lost": the attacks added. Inferred: the Rage counts as it was when the
    // warcry began, for both; a warcry that empowers nothing (no monster in range) loses the Rage and adds no attack.
    private int RageOfWarcry(bool empowers, double now, List<byte[]> sent)
    {
        if (!Poe2PassiveStats.Enabled || _rage <= 0) return 0;
        var s = PassiveStatBag();
        int rage = _rage, most = MaximumRageLocked();
        if (rage >= most && S(s, "recover_x%_of_max_life_per_max_rage_over_4_seconds_when_you_warcry_at_max_rage") is > 0 and var share && Poe2PassiveStats.LifeRecoveryAllowed(s))
        {
            double life = _maximumLife * (double)share * most / 100;
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.LifePool, Left = life, PerSecond = life / 4 });
        }
        if (S(s, "lose_all_rage_on_warcry_use_to_empower_1_additional_attack_per_x_rage_lost") is not (> 0 and var per) || !SpendRage(rage, now, sent)) return 0;
        return empowers ? rage / per : 0;
    }

    // ---- Zerphi's Genesis ----

    // "Skills from Corrupted Gems have {0}% increased Cost Efficiency during any Flask Effect": one sum with the player's other cost
    // efficiency. The skill's record keeps the cost without it, so the client may show the higher one meanwhile.
    private IReadOnlyDictionary<string, int>? CostStatsOf(byte slot)
    {
        const string Efficiency = "base_skill_cost_efficiency_+%";
        var stats = SkillPlayerStats();
        if (!Poe2PassiveStats.Enabled || _gemItems.GetValueOrDefault(slot) is not { Corrupted: true } || !_recoveries.Any(r => r.Start is not null)
            || S(PassiveStatBag(), "corrupted_skills_have_+%_increased_skill_cost_efficiency_during_flask_effect") is not (> 0 and var more)) return stats;
        var with = new Dictionary<string, int>(stats ?? PassiveStatBag(), StringComparer.Ordinal);
        with[Efficiency] = with.GetValueOrDefault(Efficiency) + more;
        return with;
    }

    // ---- Feral ----

    // The martial melee weapons by their WieldableClasses rows: daggers, swords, axes, maces, claws, quarterstaves, spears, flails, talismans.
    // The data's own list, of the gem Hollow Form.
    private static readonly HashSet<int> MeleeMartial = [1, 3, 4, 5, 8, 9, 10, 14, 16, 17, 20, 26];

    // KeywordPopups Feral: "Shapeshifting Skills may be used with any Martial Melee Weapon. Cannot Dual Wield" (Poe2Equipment.Together).
    private bool FeralAllows(Poe2Gems.Gem gem, int wieldable) => gem.Is("Shapeshift") && FeralWith(wieldable);

    private bool FeralWith(int wieldable) => MeleeMartial.Contains(wieldable) && Keystone(Poe2Equipment.Feral);

    // ---- Headhunter ----

    // The stats of the monsters' affixes that mean something on a player, by the client's key (the Stats row from one). Not among them: what
    // an affix does by a skill or a daemon of its own (beacons, mirages, volatiles ...), which this server's player cannot have.
    private static readonly IReadOnlyDictionary<string, uint> RareModStats = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["non_skill_base_all_damage_%_to_gain_as_fire"] = Poe2Build.Stat(17449), ["non_skill_base_all_damage_%_to_gain_as_cold"] = Poe2Build.Stat(17450),
        ["non_skill_base_all_damage_%_to_gain_as_lightning"] = Poe2Build.Stat(17451), ["attack_and_cast_speed_+%"] = Poe2Build.Stat(1872), ["base_movement_velocity_+%"] = 173,
        ["critical_strike_chance_+%"] = 544, ["hit_damage_stun_multiplier_+%"] = Poe2Build.Stat(17239),
        ["base_maximum_life_%_to_gain_as_total_energy_shield"] = Poe2Build.Stat(20751), ["global_poison_on_hit"] = Poe2Build.Stat(2238), ["global_bleed_on_hit"] = Poe2Build.Stat(19650),
        ["stun_threshold_+%"] = Poe2Build.Stat(3309), ["base_fire_damage_resistance_%"] = 140, ["base_maximum_fire_damage_resistance_%"] = 943,
        ["base_cold_damage_resistance_%"] = 142, ["base_maximum_cold_damage_resistance_%"] = 944, ["base_lightning_damage_resistance_%"] = 144,
        ["base_maximum_lightning_damage_resistance_%"] = 945, ["armour_break_physical_damage_%_dealt_as_armour_break"] = Poe2Build.Stat(19119),
        ["accuracy_rating_+%"] = 85, ["non_skill_base_all_damage_%_to_gain_as_chaos"] = Poe2Build.Stat(17452), ["life_regeneration_rate_per_minute_%"] = 441,
        ["number_of_additional_projectiles"] = 169, ["all_damage_can_ignite"] = Poe2Build.Stat(4727), ["always_ignite"] = 192, ["all_damage_can_chill"] = Poe2Build.Stat(4725),
        ["chill_minimum_slow_%"] = Poe2Build.Stat(6874), ["all_damage_can_shock"] = Poe2Build.Stat(4726), ["always_shock"] = 193, ["inflict_impale_X_times_on_hit"] = Poe2Build.Stat(28293),
        ["cannot_extract_impale"] = Poe2Build.Stat(21270), ["base_chaos_damage_resistance_%"] = 146, ["life_leeched_from_-permyriad"] = Poe2Build.Stat(19663),
        ["mana_leeched_from_-permyriad"] = Poe2Build.Stat(19664), ["energy_shield_leeched_from_-permyriad"] = Poe2Build.Stat(19665), ["hexproof"] = Poe2Build.Stat(4412), ["number_of_chains"] = 168,
        ["projectile_chain_from_terrain_chance_%"] = Poe2Build.Stat(12147), ["projectile_damage_+%_max_as_distance_travelled_increases"] = Poe2Build.Stat(4188),
        ["base_self_critical_strike_multiplier_-%"] = 98, ["physical_damage_+%"] = 27, ["base_resist_all_elements_%"] = 137,
        // Both act on a player in the client (skill_area_of_effect_+%_final 0x1427372c0, slow_potency_+% 0x1427929c0); extra armour and
        // evasion do not: they count only with uses_default_monster_stats (0x14282b440, 0x14282b0f0).
        ["rare_monster_mod_area_of_effect_+%_final"] = Poe2Build.Stat(19652), ["monster_slow_potency_+%_final"] = Poe2Build.Stat(19651),
    };

    private const double RareModSeconds = 60;   // in the line's text

    // "When you kill a Rare monster, you gain its Modifiers for 60 seconds": each modifier once, begun anew by another monster with it.
    private void GainModsOfRare(int i, double now)
    {
        HolyRare(i, now);
        if (Keystone("gain_rare_monster_mods_on_kill_ms")) GiveRareMods(i, now, "headhunter", RareModSeconds);
        // The Bond rune of Cadigan's Masterwork.
        if (_monsters[i].Object.Rarity == MonsterRarity.Rare && DebuffRolled(S(PassiveStatBag(), "gain_1_rare_monster_mods_on_kill_for_20_seconds_%"))) GiveRareMods(i, now, "cadigan", 20, 1);
    }

    /// <summary>Gives the player the modifiers of the rare monster the player killed, all or `count` of them at random, for `seconds`. The
    /// choice is among all it has, so one that this server cannot pass on gives nothing. Each `source` holds its own: the same modifier from
    /// two sources counts twice (inferred).</summary>
    internal void GiveRareMods(int i, double now, string source, double seconds, int count = int.MaxValue)
    {
        if (_hitBy is not null || _playerLife <= 0 || _monsters[i].Object.Rarity != MonsterRarity.Rare) return;
        var affixes = (_monsters[i].Rolled?.Affixes ?? []).ToList();
        while (affixes.Count > Math.Max(0, count)) affixes.RemoveAt(ChargeRandom.Next(affixes.Count));
        foreach (var affix in affixes)
        {
            if (affix.AuraBuff is not null && !affix.AuraAllies) continue;
            (string, uint, int)[] stats = [.. affix.Stats.Where(s => RareModStats.ContainsKey(s.Stat) && s.Min != 0).Select(s => (s.Stat, RareModStats[s.Stat], s.Min))];
            if (stats.Length == 0) continue;
            _supportBuffs[$"{source} {affix.Id}"] = now + seconds;
            _stormMessages.AddRange(GiveSpiritStats($"{source} {affix.Id}", now, stats));
        }
    }
}
