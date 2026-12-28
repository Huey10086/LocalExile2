using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player possessed by a Spirit of the Azmeri: what each gives, by its own KeywordPopups text (SpiritOfTheBoarPossessedPlayer and the
/// other eight; the Fox is DNT-UNUSED). "Players can only be possessed by one Spirit at a time." Edyrn's Tusks: the Boar for as long as they
/// are worn; Rite of Passage's Wildwood Empowerment (randomly_possessed_every_x_ms): one drawn every 20 seconds, which stays until the next
/// (inferred: no text says for how long). Rite of Passage as a charm (charm_possesed_by_..._spirit_for_x_seconds_when_used): its Spirit for so
/// many seconds from each use; while it lasts it takes the place of a drawn one (ours). Open: the beasts each summons (their skills are in GrantedEffects, how often they come is not in the
/// data), and the client is told nothing of the possession itself but the stats.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BoarPossesses = "has_spirit_of_the_boar_player", RandomSpiritEvery = "randomly_possessed_every_x_ms";

    /// <summary>What the player has of each Spirit.</summary>
    public static readonly IReadOnlyDictionary<string, (string Stat, int Value)[]> SpiritsOfTheAzmeri = new Dictionary<string, (string, int)[]>
    {
        ["Owl"] = [("energy_shield_recharge_rate_+%", 25), ("damage_+%", 30), ("non_skill_base_all_damage_%_to_gain_as_cold", 20)],
        ["Serpent"] = [("non_skill_base_all_damage_%_to_gain_as_chaos", 20), ("base_poison_effect_+%", 50), ("damage_+%", 30)],
        ["Primate"] = [("base_chaos_damage_resistance_%", 23), ("base_maximum_chaos_damage_resistance_%", 3), ("minion_damage_+%", 30)],
        ["Bear"] = [("life_regeneration_rate_+%", 30), ("stun_threshold_+%", 60), ("hit_damage_stun_multiplier_+%", 60), ("base_damage_taken_+%", -8)],
        ["Boar"] = [("non_skill_base_all_damage_%_to_gain_as_physical", 20), ("base_bleeding_effect_+%", 50), ("base_damage_taken_+%", -8)],
        ["Ox"] = [("base_slow_potency_+%", -50), ("ailment_threshold_+%", 60), ("physical_damage_reduction_rating_+%", 60), ("base_damage_taken_+%", -8)],
        ["Wolf"] = [("skill_speed_+%", 10), ("base_movement_velocity_+%", 5), (SpiritBreak, 3)],
        ["Stag"] = [("additional_maximum_all_elemental_resistances_%", 3), ("skill_speed_+%", 10), ("base_movement_velocity_+%", 5), ("non_skill_base_all_damage_%_to_gain_as_lightning", 20)],
        ["Cat"] = [("evasion_rating_+%", 60), ("critical_strike_chance_+%", 30), ("skill_speed_+%", 10), ("base_movement_velocity_+%", 5)],
    };

    // "Break Armour equal to 3% of Hit Damage dealt".
    private const string SpiritBreak = "armour_break_damage_%_dealt_as_armour_break";

    private string? _drawnSpirit;
    private double _spiritDrawAt = double.NaN;
    private string? _charmSpirit;
    private double _charmSpiritUntil;

    private const string RandomSpiritOfCharm = "charm_possesed_by_random_azmerian_spirit_for_x_seconds_when_used";

    // A charm was used: its Spirit's stats, for its seconds.
    private IEnumerable<byte[]> PossessedByCharm(Dictionary<string, int> local, double now)
    {
        foreach (string spirit in SpiritsOfTheAzmeri.Keys.Order(StringComparer.Ordinal))
            if (local.GetValueOrDefault($"charm_possesed_by_{spirit.ToLowerInvariant()}_spirit_for_x_seconds_when_used") is > 0 and var seconds)
                (_charmSpirit, _charmSpiritUntil) = (spirit, now + seconds);
        if (local.GetValueOrDefault(RandomSpiritOfCharm) is > 0 and var any)
            (_charmSpirit, _charmSpiritUntil) = (SpiritsOfTheAzmeri.Keys.Order(StringComparer.Ordinal).ElementAt(ChargeRandom.Next(SpiritsOfTheAzmeri.Count)), now + any);
        if (_charmSpiritUntil <= now || _charmSpirit is null) return [];
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }

    /// <summary>The Spirit that possesses the player, null without one.</summary>
    public string? PossessedBy { get { lock (_lock) return WornStat(BoarPossesses) != 0 ? "Boar" : _charmSpirit ?? _drawnSpirit; } }

    private void PossessionTick(double now)
    {
        if (_charmSpirit is not null && (now >= _charmSpiritUntil || _playerLife <= 0))
        {
            _charmSpirit = null;
            ForgetCombatStats();
        }
        if (S(PassiveStatBag(), RandomSpiritEvery) is not (> 0 and var ms) || _playerLife <= 0)
        {
            _spiritDrawAt = double.NaN;
            if (_drawnSpirit is null) return;
            _drawnSpirit = null;
            ForgetCombatStats();
            return;
        }
        if (double.IsNaN(_spiritDrawAt)) _spiritDrawAt = now + ms / 1000.0;
        if (now < _spiritDrawAt) return;
        _spiritDrawAt += ms / 1000.0;
        _drawnSpirit = SpiritsOfTheAzmeri.Keys.Order(StringComparer.Ordinal).ElementAt(ChargeRandom.Next(SpiritsOfTheAzmeri.Count));
        ForgetCombatStats();
    }

    private IEnumerable<byte[]> PossessionShown(double now)
    {
        var before = (_drawnSpirit, _charmSpirit);
        PossessionTick(now);
        return before == (_drawnSpirit, _charmSpirit) ? [] : BuiltUpChanged(now);
    }
}
