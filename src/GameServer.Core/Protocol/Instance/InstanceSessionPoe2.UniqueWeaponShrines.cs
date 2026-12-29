using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The shrines' effects that unique weapons give: the Palm of the Dreamer's Dreaming Gloom Shrine and The Hammer of Faith's random
/// one. The values are those of BuffTemplates (the rows that the Shrines table names for the player). The three Guiding Palms' (Guided
/// Meteoric, Tempest and Freezing Shrine) strike by monsters of their own, whose level and damage no table gives: only their buffs are
/// shown.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed record Shrine(string Buff, (string Id, uint Key, int Value)[] Stats);

    // shrine_acceleration_2_player, _massive_2_, _regeneration_2_, _resistance_2_, _critical_2_ (BuffTemplates 450, 457, 459, 467, 469).
    // Which of the shrines the hammer picks from is not in the data: those that neither deal damage nor change drops, experience or
    // whether the player can be damaged at all (ours).
    private static class HammerShrines
    {
        public static readonly Shrine[] All =
        [
            new("shrine_acceleration_2", [("skill_speed_+%", 19626u, 60), ("base_movement_velocity_+%", 173, 40)]),
            new("shrine_massive_2", [("global_armour_evasion_energy_shield_+%", 1974u, 100), ("maximum_life_+%", 119, 50)]),
            new("shrine_regeneration_2", [("mana_regeneration_rate_per_minute_%", 124, 600), ("life_regeneration_rate_per_minute_%", 441, 600)]),
            new("shrine_resistance_2", [("base_resist_all_elements_%", 137, 50), ("additional_maximum_all_resistances_%", 947, 10)]),
            new("shrine_critical_2", [("always_crit", 339, 1)]),
        ];
    }

    private const double HammerEvery = 10, HammerSeconds = 20;
    private readonly Dictionary<int, double> _shrines = [];     // which of HammerShrines, until when
    private double _nextShrine = double.NaN;
    private readonly HashSet<string> _wornShrines = [];

    /// <summary>The buffs of the shrines The Hammer of Faith has given and not ended.</summary>
    public IReadOnlyList<string> HammerShrineBuffs(double now) { lock (_lock) return [.. _shrines.Where(s => now < s.Value).Select(s => HammerShrines.All[s.Key].Buff)]; }

    // BuffTemplates 473 to 476 (Shrines UniqueGuidingPalm..., UniqueClosedFistChaosShrine), while the staff is worn.
    internal static readonly (string Stat, string Buff, int[] Values)[] WornShrineBuffs =
    [
        ("has_unique_fire_shrine_effect", "shrine_fire_2", [1, 0]), ("has_unique_lightning_shrine_effect", "shrine_lightning_2", [1, 0]),
        ("has_unique_cold_shrine_effect", "shrine_cold_2", [1, 0]), ("has_unique_chaos_shrine_effect", "shrine_gloom_2", [0, 100, 1]),
    ];

    private IEnumerable<byte[]> GainRandomShrine(double seconds, double now)
    {
        int k = _random.Next(HammerShrines.All.Length);
        _shrines[k] = now + seconds;
        var shrine = HammerShrines.All[k];
        return ApplyBuff(PlayerId, shrine.Buff, seconds, now, values: [.. shrine.Stats.Select(v => v.Value), 1]);
    }

    private IEnumerable<byte[]> ShrineTick(IReadOnlyDictionary<string, int> s, double now)
    {
        foreach (var (stat, buff, values) in WornShrineBuffs)
        {
            bool has = S(s, stat) != 0;
            if (has && _wornShrines.Add(buff)) foreach (var m in ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, values: values)) yield return m;
            else if (!has && _wornShrines.Remove(buff)) foreach (var m in RemoveBuff(PlayerId, buff)) yield return m;
        }
        bool changed = false;
        foreach (int k in _shrines.Where(e => now >= e.Value).Select(e => e.Key).ToList()) changed |= _shrines.Remove(k);
        if (MainHandLocal("local_gain_shrine_buff_every_10_seconds") == 0) _nextShrine = double.NaN;
        else if (double.IsNaN(_nextShrine)) _nextShrine = now + HammerEvery;
        else if (now >= _nextShrine)
        {
            _nextShrine += HammerEvery;
            changed = true;
            foreach (var m in GainRandomShrine(HammerSeconds, now)) yield return m;
        }
        if (!changed) yield break;
        ForgetCombatStats();
        foreach (var m in BuiltUpChanged(now)) yield return m;
    }

    private IEnumerable<(string Id, uint Key, int Value)> ShrineModifiers() => _shrines.Keys.SelectMany(k => HammerShrines.All[k].Stats);

    private bool AlwaysCriticalByShrine => _hitBy is null && _shrines.Count > 0 && S(PassiveStatBag(), "always_crit") != 0;

    /// <summary>KeywordPopups UniqueShrineChaos: "Slain enemies explode, dealing Chaos damage equal to a quarter of their maximum Life."
    /// How far is not said: as the other explosions of a corpse here.</summary>
    public const int GloomPercent = 25;

    private void GloomExplodes(int i, double now)
    {
        if (_hitBy is null && _wornShrines.Contains("shrine_gloom_2")) ExplodeAt(MonsterCell(i, now), SpellMaximumLife(i) * (GloomPercent / 100.0), i, null, now, Poe2SkillKinds.Element.Chaos);
    }

    private void ForgetShrines() { _shrines.Clear(); _wornShrines.Clear(); }
}
