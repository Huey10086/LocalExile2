using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Archon buffs (KeywordPopups rows 620-626; Steam build 27491293). One at a time, 10 seconds each; after it is lost, for
/// whatever reason, none can be gained for a recovery period of 20 seconds (the buff archon_delay). What each gives are the stats of
/// its BuffDefinitions row with the values of its KeywordPopups text; the client's calculators ask for casting_spell where the text
/// says "with Spells" (<see cref="Poe2OffenceConditions100"/>). The four spell Archons end at once when an attack is used.
/// <para>archon_effect_on_you_+% and its "more" scale every value of the buff, whole, as the client scales a buff's stats
/// (0x14230bbf0: value x (100 + effect) / 100, then x (100 + more) / 100, each cut). archon_delay_expires_x%_faster is in the rate at
/// which the client's archon_delay passes (0x14230bb7d).</para>
/// <para>Inferred: the mana spent counts from the start again once it has reached the maximum, also when no Archon could be gained
/// then; Archon duration is not raised by increased Skill Effect Duration.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const double ArchonSeconds = 10, ArchonRecoverySeconds = 20;
    public const string ElementalArchon = "archon_elemental", FlameArchon = "archon_fire", IceArchon = "archon_cold", LightningArchon = "archon_lightning",
        UndeathArchon = "archon_undeath", NatureArchon = "archon_nature", ChayulaArchon = "archon_of_chayula", ArchonRecovery = "archon_delay";

    const string FreezeOfArchon = "archon_spells_hit_damage_freeze_multiplier_+%_final", IgniteOfArchon = "archon_spells_ignite_chance_+%_final",
        ShockOfArchon = "archon_spells_shock_chance_+%_final";

    // The values of the KeywordPopups texts under the stats of the buffs' rows.
    private static readonly IReadOnlyDictionary<string, (string Stat, int Value)[]> ArchonGives = new Dictionary<string, (string, int)[]>
    {
        [ElementalArchon] = [("elemental_damage_with_spell_skills_+%_final_from_archon_buff", 25), (FreezeOfArchon, 100), (IgniteOfArchon, 100), (ShockOfArchon, 100)],
        [FlameArchon] = [("fire_damage_with_spell_skills_+%_final_from_archon_buff", 25), ("archon_elemental_damage_with_spells_%_to_convert_to_fire", 100), (IgniteOfArchon, 100)],
        [IceArchon] = [("cold_damage_with_spell_skills_+%_final_from_archon_buff", 25), ("archon_elemental_damage_with_spells_%_to_convert_to_cold", 100), (FreezeOfArchon, 100)],
        [LightningArchon] = [("lightning_damage_with_spell_skills_+%_final_from_archon_buff", 25), ("archon_elemental_damage_with_spells_%_to_convert_to_lightning", 100), (ShockOfArchon, 100)],
        [UndeathArchon] = [("undead_minion_damage_+%_final_from_archon_of_undeath", 25), ("undead_minion_command_skill_cooldown_speed_+%", 100), ("temporary_minion_limit_+%_final_from_archon_of_undeath", 100)],
        [NatureArchon] = [("plant_skill_damage_+%", 25), ("chance_for_plants_to_be_overgrown_%", 100), ("plant_skill_effect_duration_+%_final_from_archon_of_nature", 200), ("plant_skill_limit_+", 2)],
        [ChayulaArchon] = [],   // its gem's own
    };

    // "Archon Buffs also grant ...": the last stats of every Archon's row.
    internal static readonly (string Grant, string Stat)[] ArchonGrants =
    [
        ("archon_grants_movement_speed_+%", "base_movement_velocity_+%"), ("archon_grants_all_elemental_resistance_+%", "base_resist_all_elements_%"),
        ("archon_grants_base_critical_strike_multiplier_+", "base_critical_strike_multiplier_+"), ("archon_grants_critical_strike_chance_+%", "critical_strike_chance_+%"),
    ];

    // The Archon the player has: its buff, when it was gained and what it gives before its effect.
    private (string Buff, double At, IReadOnlyList<(string Stat, int Value)> Gives)? _archon;
    private IReadOnlyList<(string Id, int Value)> _archonStats = [];
    private double _archonMana, _archonLostAt = double.NegativeInfinity;

    /// <summary>The player's Archon buff (BuffDefinitions Id), or null.</summary>
    public string? Archon(double now) { lock (_lock) return _archon is { } a && HasBuff(PlayerId, a.Buff, now) ? a.Buff : null; }

    /// <summary>Whether the player waits out the recovery period of a lost Archon.</summary>
    public bool ArchonRecovering(double now) { lock (_lock) return HasBuff(PlayerId, ArchonRecovery, now); }

    /// <summary>The one way to an Archon buff, for nodes, supports and gems alike: nothing while the player has one or recovers from
    /// one. <paramref name="gives"/>: the values of a gem that brings its own (Archon of Chayula), else those of the texts.</summary>
    internal IEnumerable<byte[]> GainArchon(string buff, double now, double seconds = ArchonSeconds, uint skillId = 0, IReadOnlyList<(string Stat, int Value)>? gives = null)
    {
        if (!Poe2PassiveStats.Enabled || _playerLife <= 0 || _archon is not null || HasBuff(PlayerId, ArchonRecovery, now)) return [];
        seconds *= Math.Max(0, 1 + S(PassiveStatBag(), "archon_duration_+%") / 100.0);
        if (seconds <= 0) return [];
        _archon = (buff, now, gives ?? ArchonGives[buff]);
        if (buff == UndeathArchon) ReviveUndead(now);
        return [.. ApplyBuff(PlayerId, buff, seconds, now, skillId), .. ArchonStatsNow(now)];
    }

    /// <summary>The Archon ends, and the recovery period begins.</summary>
    internal IEnumerable<byte[]> LoseArchon(double now)
    {
        if (_archon is not { } lost) return [];
        _archon = null;
        _archonLostAt = now;
        var sent = new List<byte[]>([.. RemoveBuff(PlayerId, lost.Buff), .. ArchonStatsNow(now)]);
        var stats = PassiveStatBag();
        if (S(stats, "archon_no_recovery_period") == 0)
            sent.AddRange(ApplyBuff(PlayerId, ArchonRecovery, ArchonRecoverySeconds, now));
        return sent;
    }

    // What the Archon gives with its effect as it is now.
    private IEnumerable<byte[]> ArchonStatsNow(double now)
    {
        IReadOnlyList<(string Id, int Value)> gives = [];
        if (_archon is { } archon)
        {
            var stats = PassiveStatBag();
            long effect = Math.Max(-100, S(stats, "archon_effect_on_you_+%")), more = Math.Max(-100, S(stats, "archon_effect_on_you_+%_final_from_passive"));
            gives = [.. archon.Gives.Concat(ArchonGrants.Select(g => (g.Stat, Value: S(stats, g.Grant)))).Select(g => (g.Stat, (int)(g.Value * (100 + effect) / 100 * (100 + more) / 100))).Where(g => g.Item2 != 0)];
        }
        if (gives.SequenceEqual(_archonStats)) return [];
        _archonStats = gives;
        return BuiltUpChanged(now);
    }

    private IEnumerable<byte[]> ArchonTick(double now)
    {
        if (_archon is not { } archon) return [];
        // "Using a non-instant Attack causes ... Archon to be removed immediately."
        bool ofSpells = archon.Buff is ElementalArchon or FlameArchon or IceArchon or LightningArchon;
        return !HasBuff(PlayerId, archon.Buff, now) || ofSpells && _attackedAt > archon.At ? LoseArchon(now) : ArchonStatsNow(now);
    }

    // "{0}% chance to gain Elemental Archon when you Ignite an Enemy", the player's and the igniting skill's supports' (Arbiter's Ignition).
    private IEnumerable<byte[]> ArchonOnIgnite(SkillModifiers supports, double now)
    {
        var stats = PassiveStatBag();
        if (Roll(S(stats, "gain_archon_elemental_when_you_ignite_enemy_chance_%") + (int)supports.Stat("gain_archon_elemental_when_you_ignite_enemy_chance_%"))) return GainArchon(ElementalArchon, now);
        return Roll(S(stats, "gain_archon_fire_when_you_ignite_enemy_chance_%")) ? GainArchon(FlameArchon, now) : [];
    }

    // "when your Energy Shield Recharge begins".
    private IEnumerable<byte[]> ArchonOnRecharge(double now)
    {
        var stats = PassiveStatBag();
        return S(stats, "gain_archon_elemental_when_energy_shield_recharge_starts") != 0 ? GainArchon(ElementalArchon, now)
            : S(stats, "gain_archon_cold_when_energy_shield_recharge_starts") != 0 ? GainArchon(IceArchon, now) : [];
    }

    // "after spending 100% of your Maximum Mana".
    private IEnumerable<byte[]> ArchonOnMana(int spent, double now)
    {
        var stats = PassiveStatBag();
        bool elemental = S(stats, "gain_archon_elemental_after_spending_100%_of_your_maximum_mana") != 0, lightning = S(stats, "gain_lightning_archon_after_spending_100%_of_your_maximum_mana") != 0;
        if (!elemental && !lightning) { _archonMana = 0; return []; }
        _archonMana += spent;
        if (_archonMana < _maximumMana) return [];
        _archonMana = 0;
        return GainArchon(elemental ? ElementalArchon : LightningArchon, now);
    }

    /// <summary>"{0}% chance to gain Archon of Undeath when you use a Command skill": the caller is the use of one.</summary>
    internal IEnumerable<byte[]> ArchonOnCommand(double now) =>
        Roll(S(PassiveStatBag(), "chance_%_to_gain_archon_of_undeath_on_using_command_skill")) ? GainArchon(UndeathArchon, now) : [];

    // The elements the player's spells still deal: deal_no_non_elemental_spell_damage and its three like, flags of the buffs' rows.
    private bool SpellsDeal(Poe2DamageType type) => _archon?.Buff switch
    {
        ElementalArchon => type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning,
        FlameArchon => type == Poe2DamageType.Fire,
        IceArchon => type == Poe2DamageType.Cold,
        LightningArchon => type == Poe2DamageType.Lightning,
        _ => true,
    };

    // The conversions of the three single-element Archons, on spells: the client's non_skill_unscaled_*_damage_%_to_convert_to_* (0x14265a7d0 ...).
    private static void AddArchonConversion(Dictionary<string, int> t)
    {
        string[] elements = ["fire", "cold", "lightning"];
        foreach (string to in elements)
            if (t.GetValueOrDefault($"archon_elemental_damage_with_spells_%_to_convert_to_{to}") is > 0 and var share)
                foreach (string from in elements.Where(e => e != to))
                    t[$"non_skill_base_{from}_damage_%_to_convert_to_{to}"] = t.GetValueOrDefault($"non_skill_base_{from}_damage_%_to_convert_to_{to}") + share;
    }
}
