using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Withered and Exposure on the player, from the hits of the monsters whose skills have the stats (monster-hit-types.json:
/// apply_x_wither_on_hit, withered_on_hit_for_2_seconds_%_chance, inflict_exposure_on_hit_%_chance). Withered: 5 % increased damage over time taken each (KeywordPopups Withered), at most ten; Exposure:
/// the elemental resistances lowered (<see cref="ExposurePercent"/> for <see cref="ExposureSeconds"/>, the values of the player's own).
/// <para>Inferred: the effect of Withered with "{0}% increased effect of Withered on you" is one sum with the monster's withered_magnitude_+%.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const double MonsterWitherSeconds = 2;
    private const string WitheredBuff = "withered";
    internal static readonly (Poe2DamageType Type, string Buff, string Stat)[] PlayerExposure =
    [
        (Poe2DamageType.Fire, "exposure_fire", "exposure_-_to_total_fire_resistance"), (Poe2DamageType.Cold, "exposure_cold", "exposure_-_to_total_cold_resistance"),
        (Poe2DamageType.Lightning, "exposure_lightning", "exposure_-_to_total_lightning_resistance"),
    ];

    private readonly List<(double Until, int Magnitude)> _playerWithered = [];

    /// <summary>How often the player is Withered.</summary>
    public int PlayerWithered(double now) { lock (_lock) return _playerWithered.Count(w => now < w.Until); }

    /// <summary>What the player's Withered adds to the damage over time it takes: 0.05 for one of them.</summary>
    internal double PlayerWitheredTaken(double now)
    {
        lock (_lock)
        {
            if (_playerWithered.Count == 0) return 0;
            int own = Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "withered_effect_on_self_+%") : 0;
            return _playerWithered.Where(w => now < w.Until).Sum(w => WitheredPercent * Math.Max(0, 1 + (own + w.Magnitude) / 100.0)) / 100;
        }
    }

    /// <summary>One Withered more on the player; at the most of them the one that ends first makes room.</summary>
    internal IEnumerable<byte[]> WitherPlayer(double seconds, double now, int magnitude = 0)
    {
        if (_playerLife <= 0 || InScene(now)) return [];
        seconds /= Math.Max(0.01, 1 + S(CombatStatsLocked(now), "debuff_time_passed_+%") / 100.0);
        _playerWithered.RemoveAll(w => now >= w.Until);
        if (_playerWithered.Count >= MaximumWithered) _playerWithered.Remove(_playerWithered.MinBy(w => w.Until));
        _playerWithered.Add((now + seconds, magnitude));
        return ShowPlayerWithered(now);
    }

    private IEnumerable<byte[]> ShowPlayerWithered(double now)
    {
        _playerWithered.RemoveAll(w => now >= w.Until);
        if (_playerWithered.Count == 0) return RemoveBuff(PlayerId, WitheredBuff);
        double first = _playerWithered.Min(w => w.Until);
        Schedule(first, t => _playerWithered.Any(w => w.Until <= t + 1e-9) ? ShowPlayerWithered(t) : []);
        return ApplyBuff(PlayerId, WitheredBuff, _playerWithered.Max(w => w.Until) - now, now, stacks: _playerWithered.Count, values: [WitheredPercent]);
    }

    /// <summary>Exposes the player to every element.</summary>
    internal IEnumerable<byte[]> ExposePlayer(double now, int percent = ExposurePercent, double seconds = ExposureSeconds) =>
        _playerLife <= 0 || InScene(now) || S(CombatStatsLocked(now), "immune_to_exposure") != 0 ? []
            : [.. PlayerExposure.SelectMany(e => PutOnPlayer(e.Buff, false, seconds, [(e.Stat, percent)], now))];

    private int PlayerExposureTo(Poe2DamageType type) => _playerDebuffs.Count == 0 ? 0 : PlayerExposure.Where(e => e.Type == type).Sum(e => PlayerDebuffStat(e.Stat));

    private IEnumerable<byte[]> WitherAndExposeOfHit(Poe2HitTypes.Hit hit, double now)
    {
        if (DebuffRolled(hit.Stat("withered_on_hit_for_2_seconds_%_chance")))
            foreach (var m in WitherPlayer(MonsterWitherSeconds * Math.Max(0, 1 + hit.Stat("wither_duration_+%") / 100.0), now, hit.Stat("withered_magnitude_+%"))) yield return m;
        // "Inflicts {0} Withered on Hit", lasting the skill's own time.
        for (int k = hit.Stat("apply_x_wither_on_hit"); k > 0; k--)
            foreach (var m in WitherPlayer(hit.Stat("active_skill_withered_base_duration_ms") / 1000.0, now, hit.Stat("withered_magnitude_+%"))) yield return m;
        if (DebuffRolled(hit.Stat("inflict_exposure_on_hit_%_chance")))
            foreach (var m in ExposePlayer(now)) yield return m;
    }
}
