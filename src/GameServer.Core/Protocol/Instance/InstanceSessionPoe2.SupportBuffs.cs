using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The supports of persistent buffs that give the player something while the supported skill is on. Each has an invisible
// buff of its own (BuffDefinitions 2410 to 2414 and 2653 to 2659, implementation SupportPersistentBuff), whose one stat is
// the player's; its MergeMode 1 keeps one for each supported skill, so two of them add up.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The support's stat, the player's stat its buff gives and that one's key.</summary>
    internal static readonly (string Support, string Player, uint Key)[] PersistentSupports =
    [
        ("support_precision_accuracy_rating_+%", "accuracy_rating_+%", 85),
        ("support_clarity_mana_regeneration_rate_+%", "mana_regeneration_rate_+%", 125),
        ("support_vitality_life_regeneration_rate_per_minute_%", "life_regeneration_rate_per_minute_%", 441),
        ("support_herbalism_life_recovery_+%_from_life_flasks", "flask_life_to_recover_+%", 391),
        ("support_cannibalism_recover_%_maximum_life_on_kill", "recover_%_maximum_life_on_kill", Poe2Build.Stat(3166)),
        ("support_thorns_spirit_cost_thorns_damage_+%", "thorns_damage_+%", Poe2Build.Stat(19771)),
        ("support_attack_damage_spirit_cost_attack_damage_+%_on_low_life", LowLifeAttackDamage, 20954),
        ("support_minion_damage_spirit_cost_minion_damage_+%_while_missing_mana", MissingManaMinionDamage, 20955),
        ("support_freeze_protection_spirit_cost_freeze_duration_on_self_+%_final", "freeze_duration_on_self_+%_final_from_warm_blooded", Poe2Build.Stat(20956)),
        ("support_shock_protection_spirit_cost_shock_duration_on_self_+%_final", "shock_duration_on_self_+%_final_from_strong_hearted", Poe2Build.Stat(20957)),
        ("support_ignite_protection_spirit_cost_ignite_duration_on_self_+%_final", "ignite_duration_on_self_+%_final_from_cool_headed", Poe2Build.Stat(20958)),
        ("support_seraphs_heart_enemy_hits_%_chance_to_treat_all_resistances_as_90%", TreatsAs90, Poe2Build.Stat(0x64f7)),
    ];

    private const string LowLifeAttackDamage = "attack_damage_+%_on_low_life", MissingManaMinionDamage = "minion_damage_+%_while_missing_mana";

    private IEnumerable<byte[]> PersistentSupportsTick(double now)
    {
        var bags = _activePersistent.Values.Select(a => GemModifiers(a.SkillId).Stats).ToList();
        return GiveSpiritStats("supports", now, [.. PersistentSupports
            .Select(s => (s.Player, s.Key, bags.Sum(b => b.GetValueOrDefault(s.Support)))).Where(s => s.Item3 != 0)]);
    }

    // ---- Buffs a supported skill's own hit or cost gives for a time: Ice Bite, Innervate, Thrill of the Kill, Arcane Surge ----

    private const string ColdGain = "non_skill_base_all_damage_%_to_gain_as_cold", LightningGain = "non_skill_base_all_damage_%_to_gain_as_lightning",
        ArcaneSurgeRegeneration = "arcane_surge_mana_regeneration_+%_final";

    /// <summary>What Arcane Surge gives: "15% increased Cast Speed and 20% more Mana Regeneration Rate" (KeywordPopups ArcaneSurge).</summary>
    public const int ArcaneSurgeCastSpeed = 15, ArcaneSurgeManaRegeneration = 20;

    private readonly Dictionary<string, double> _supportBuffs = [];

    // A new one takes the place of the last (the rows' MergeMode is 3, Arcane Surge's 13: one at a time).
    private IEnumerable<byte[]> GrantSupportBuff(uint skillId, string buff, double seconds, double now, params (string Id, uint Key, int Value)[] stats) =>
        GrantStackedBuff(skillId, buff, seconds, now, 1, stats);

    private IEnumerable<byte[]> GrantStackedBuff(uint skillId, string buff, double seconds, double now, int stacks, params (string Id, uint Key, int Value)[] stats)
    {
        if (seconds <= 0 || _playerLife <= 0) return [];
        seconds = BuffSeconds(buff, seconds);
        _supportBuffs[buff] = now + seconds;
        return [.. ApplyBuff(PlayerId, buff, seconds, now, skillId, stacks, real: true), .. GiveSpiritStats(buff, now, [.. stats.Where(s => s.Value != 0)])];
    }

    private IEnumerable<byte[]> SupportBuffsTick(double now)
    {
        List<byte[]> sent = [.. VerglasTick(now), .. PotentialTick(now)];
        foreach (string buff in _supportBuffs.Where(b => now >= b.Value || _playerLife <= 0).Select(b => b.Key).ToList())
        {
            _supportBuffs.Remove(buff);
            if (buff == ArcaneSurgeBuff) _surgeGiven = default;
            sent.AddRange([.. RemoveBuff(PlayerId, buff), .. GiveSpiritStats(buff, now)]);
        }
        sent.AddRange(ArcaneSurgeTick(now));
        return sent;
    }

    private const string ArcaneSurgeBuff = "arcane_surge";
    private (int Regeneration, int CastSpeed) _surgeGiven;

    // What Arcane Surge gives the player now: with its effect, and "{0}% increased Effect of Arcane Surge on you per ten percent
    // missing Mana" (Force of Will; inferred: whole tens).
    private (int Regeneration, int CastSpeed) ArcaneSurgeValues()
    {
        var bag = PassiveStatBag();
        int effect = 100 + bag.GetValueOrDefault("arcane_surge_effect_on_self_+%")
            + (_maximumMana <= 0 ? 0 : bag.GetValueOrDefault("arcane_surge_effect_on_self_+%_per_10%_missing_mana") * (int)((long)(_maximumMana - _playerMana) * 10 / _maximumMana));
        return (ArcaneSurgeManaRegeneration * effect / 100, ArcaneSurgeCastSpeed * effect / 100);
    }

    // Constant Gale, "You have Arcane Surge": it is always there. And what any Arcane Surge gives follows the missing mana.
    private IEnumerable<byte[]> ArcaneSurgeTick(double now)
    {
        bool always = _playerLife > 0 && PassiveStatBag().GetValueOrDefault("base_should_have_arcane_surge_from_stat") != 0;
        if (!always && !_supportBuffs.ContainsKey(ArcaneSurgeBuff))
        {
            if (_surgeGiven == default) return [];
            _surgeGiven = default;
            return [.. RemoveBuff(PlayerId, ArcaneSurgeBuff), .. GiveSpiritStats(ArcaneSurgeBuff, now)];
        }
        var gives = ArcaneSurgeValues();
        if (gives == _surgeGiven) return [];
        bool had = HasBuff(PlayerId, ArcaneSurgeBuff, now);
        _surgeGiven = gives;
        return [.. had ? [] : ApplyBuff(PlayerId, ArcaneSurgeBuff, EndlessSeconds, now),
            .. GiveSpiritStats(ArcaneSurgeBuff, now, (ArcaneSurgeRegeneration, Poe2Build.Stat(19896), gives.Regeneration), ("base_cast_speed_+%", 215, gives.CastSpeed))];
    }

    // A supported skill's hit froze, shocked or electrocuted the i-th monster ("UsedByProxy" is excluded: only the player's own).
    private IEnumerable<byte[]> AfterInflicted(uint skillId, SkillModifiers m, int i, bool ignited, bool froze, bool shocked, bool electrocuted, double now)
    {
        // The mark's own condition is the monster's, whoever froze it.
        List<byte[]> marked = froze ? [.. OnMarkedFrozen(i, now)] : [];
        if (_hitBy is not null) return marked;
        List<byte[]> sent = [.. marked, .. TriggersAfterAilment(skillId, m, i, froze, shocked, electrocuted, now)];
        if (froze) SiphonElement(i, InfusionPoe2.Cold, now);
        if (froze || electrocuted) sent.AddRange(SkillsOnImmobilising(i, now));
        if (froze) _brittleFreeze[i] = m.Stat("freeze_applies_%_physical_damage_taken_as_armour_break");
        if (froze || electrocuted) sent.AddRange(BreakShare(skillId, m, i, now));   // Breachlord's Rift
        if (froze) sent.AddRange(ShatterFang(skillId, m, now));
        // Fire, Cold and Lightning Exposure: "Supported Skills inflict Exposure for {0} second on ...", to every element (KeywordPopups).
        int exposed = Math.Max(ignited ? m.Stat("inflict_exposure_for_x_ms_on_ignite") : 0, Math.Max(
            froze ? m.Stat("support_apply_exposure_for_X_ms_on_freeze") : 0, shocked ? m.Stat("inflict_exposure_for_x_ms_on_shock") : 0));
        if (exposed > 0) sent.AddRange(ExposeMonster(i, exposed / 1000.0, now, effect: m.Stat("exposure_effect_+%")));
        if (froze) sent.AddRange(OnImmobilised(i, now));
        if (electrocuted) sent.AddRange(OnImmobilised(i, now));
        if (froze && m.Stat("support_ice_bite_buff_grant_%_added_cold_attack_damage") is > 0 and var cold)
            sent.AddRange(GrantSupportBuff(skillId, "ice_bite", m.Stat("support_ice_bite_base_buff_duration") / 1000.0 * m.DurationMultiplier
                * (_monsters[i].Object.Rarity == MonsterRarity.Unique ? 1 + m.Stat("support_ice_bite_vs_unique_buff_duration_+%_final") / 100.0 : 1),
                now, (ColdGain, 17450, cold)));
        if ((shocked || electrocuted) && m.Stat("support_innervate_buff_grant_%_added_lightning_attack_damage") is > 0 and var lightning)
            sent.AddRange(GrantSupportBuff(skillId, "innervate_support", m.Stat("support_innervate_buff_base_duration_ms") / 1000.0 * m.DurationMultiplier,
                now, (LightningGain, 17451, lightning)));
        return sent;
    }

    // Shock Conduction: "Shocking Hits from supported Skills have a {0}% chance to also Shock enemies in a {2} metre radius". Each of
    // them gets the shock the hit gave (ours: the text names no other), and those shocks conduct no further.
    private IEnumerable<byte[]> ConductShock(uint skillId, SkillModifiers m, int i, double shock, double seconds, double now)
    {
        if (_hitBy is not null || m.Stat("support_%_chance_to_shock_nearby_enemy_on_shock") is not (> 0 and var chance) || AilmentRandom.NextDouble() * 100 >= chance) yield break;
        double radius = AreaCells(m.Stat("shock_nearby_enemy_base_area_of_effect_radius")) * m.RadiusMultiplier;
        var from = MonsterCell(i, now);
        for (int k = 0; k < _monsters.Count; k++)
        {
            if (k == i || !MonsterAlive(k) || !InArea(k, from, radius, now)) continue;
            LayShock(k, shock, seconds, now, TwoShocks(m, now), skillId);
            _shocksDealt.Add(now);
            foreach (var msg in ShowShock(k, now, skillId)) yield return msg;
        }
    }

    // Overamplification: "Shocks caused by Supported Skills are reflected back to you": the same magnitude and time, as far as the
    // player's own shock stats let them (ours: the text says no more).
    private IEnumerable<byte[]> ReflectShock(SkillModifiers m, double shock, double seconds, double now)
    {
        if (_hitBy is not null || m.Stat("shocks_reflected_to_self") == 0 || _playerLife <= 0 || PlayerAilmentImmune(PlayerAilmentPoe2.Shock, now)) return [];
        return [.. ShockPlayer(shock * SelfEffect("shocked_effect", now), OnSelf("shock", seconds, now), now), .. PlayerAilmentNow(PlayerAilmentPoe2.Shock, now)];
    }

    /// <summary>Mysticism "grants: 15% more Spell Damage, Spells have Mana costs Converted to Energy Shield costs" (KeywordPopups).</summary>
    public const int MysticismSpellDamage = 15;

    private bool _mysticism;
    private double _mysticismUntil = double.NegativeInfinity;

    // Mysticism I and II: "while on full Energy Shield while a Supported Skill is active", and skill_mysticism_lingers_x_ms after it.
    private IEnumerable<byte[]> MysticismTick(double now)
    {
        var active = _activePersistent.Values.Select(a => GemModifiers(a.SkillId)).Where(m => m.Stat("you_have_mysticism_while_on_full_energy_shield") != 0).ToList();
        if (active.Count > 0 && _maximumEnergyShield > 0 && _playerEnergyShield >= _maximumEnergyShield)
            _mysticismUntil = now + active.Max(m => m.Stat("skill_mysticism_lingers_x_ms")) / 1000.0;
        bool on = active.Count > 0 && _playerLife > 0 && now <= _mysticismUntil;
        int more = on ? MysticismSpellDamage * (100 + active.Max(m => m.Stat("skill_mysticism_effect_+%"))) / 100 : 0;   // whole
        var stats = GiveSpiritStats("mysticism", now, more == 0 ? [] : [("spell_damage_+%_final_from_mysticism", Poe2Build.Stat(27625), more)]);
        if (on == _mysticism) return stats;
        _mysticism = on;
        return [.. on ? ApplyBuff(PlayerId, "mysticism", double.PositiveInfinity, now) : RemoveBuff(PlayerId, "mysticism"), .. stats];
    }

    // Blazing Critical: "Attacks Gain {0}% of Damage as Fire Damage for {1} second on Critically Hitting with Supported Skills".
    private IEnumerable<byte[]> BlazingCritical(uint skillId, double now)
    {
        if (_hitBy is not null) return [];
        var m = GemModifiers(skillId);
        return m.Stat("support_blazing_crits_gain_%_fire_damage_with_attacks_on_critical_hit") is > 0 and var fire
            ? GrantSupportBuff(skillId, "blazing_crits", m.Stat("support_blazing_crits_base_duration_ms") / 1000.0 * m.DurationMultiplier, now,
                ("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks", Poe2Build.Stat(17465), fire)) : [];
    }

    // Overpowering Fury: "Gain {0}% of Damage as Physical Damage for {1} seconds on Heavy Stunning an enemy with Supported Skills".
    private IEnumerable<byte[]> OverpoweringFury(int i, double now) =>
        HitSkillModifiers(i) is { } m && m.Stat("support_fury_buff_grant_%_added_physical_damage") is > 0 and var physical
            ? GrantSupportBuff(_lastHitSkill[i], "fury", m.Stat("support_fury_base_buff_duration") / 1000.0 * m.DurationMultiplier, now,
                ("non_skill_base_all_damage_%_to_gain_as_physical", Poe2Build.Stat(17448), physical)) : [];

    // A supported hit culled a shocked or electrocuted monster.
    private IEnumerable<byte[]> ThrillOfTheKill(SkillModifiers m, int i, double now) =>
        _hitBy is null && m.Stat("support_thrill_of_the_kill_buff_grant_%_added_lightning_damage") is > 0 and var lightning
            ? GrantSupportBuff(_lastHitSkill.GetValueOrDefault(i), "support_thrill_of_the_kill_buff",
                m.Stat("support_thrill_of_the_kill_buff_base_duration_ms") / 1000.0 * m.DurationMultiplier, now,
                (LightningGain, 17451, lightning), ("shock_chance_+%", Poe2Build.Stat(17573), m.Stat("support_thrill_of_the_kill_buff_shock_chance_+%"))) : [];

    // The mana each skill supported by Arcane Surge has cost since it last gave the buff.
    private readonly Dictionary<uint, long> _surgeMana = [];

    private IEnumerable<byte[]> SpentOnArcaneSurge(uint skillId, int mana, double now)
    {
        var m = GemModifiers(skillId);
        if (m.Stat("support_arcane_surge_gain_buff_on_%_of_maximum_mana_use_threshold") is not (> 0 and var percent)
            || PassiveStatBag().GetValueOrDefault("base_should_have_arcane_surge_from_stat") != 0) return [];   // it is there already
        long spent = _surgeMana.GetValueOrDefault(skillId) + mana;
        if (spent * 100 < (long)percent * _maximumMana) { _surgeMana[skillId] = spent; return []; }
        _surgeMana.Remove(skillId);
        return GrantArcaneSurge(skillId, m.Stat("support_arcane_surge_base_duration_ms") / 1000.0 * m.DurationMultiplier, now);
    }

    private IEnumerable<byte[]> GrantArcaneSurge(uint skillId, double seconds, double now)
    {
        // It is there always with Constant Gale (ArcaneSurgeTick).
        if (PassiveStatBag().GetValueOrDefault("base_should_have_arcane_surge_from_stat") != 0) return [];
        _surgeGiven = ArcaneSurgeValues();
        return GrantSupportBuff(skillId, ArcaneSurgeBuff, seconds, now,
            (ArcaneSurgeRegeneration, Poe2Build.Stat(19896), _surgeGiven.Regeneration), ("base_cast_speed_+%", 215, _surgeGiven.CastSpeed));
    }

    /// <summary>KeywordPopups ArcaneSurge: "It lasts for 8 seconds by default."</summary>
    public const double ArcaneSurgeSeconds = 8;

    // "{0}% chance to Gain Arcane Surge when you deal a Critical Hit", after the hit.
    private void SurgeOnCritical(double now)
    {
        if (!Poe2PassiveStats.Enabled || PassiveStatBag().GetValueOrDefault("gain_arcane_surge_on_crit_%_chance") is not (> 0 and var chance) || !Roll(chance)) return;
        Schedule(now, t => GrantArcaneSurge(0, ArcaneSurgeSeconds, t));
    }

    // The "more" duration a support gives an ailment on the player.
    private double SelfAilmentMore(string ailment)
    {
        var bag = PassiveStatBag();
        return PersistentSupports.Where(s => s.Player.StartsWith(ailment + "_duration_on_self", StringComparison.Ordinal))
            .Aggregate(1.0, (more, s) => more * Math.Max(0, 1 + bag.GetValueOrDefault(s.Player) / 100.0));
    }
}
