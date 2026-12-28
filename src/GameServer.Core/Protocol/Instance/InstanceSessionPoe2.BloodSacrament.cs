using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Blood Sacrifice (Viper's Pledge): "Sacrifice a portion of your Life to gain Blood Sacrament". While it lasts the player's attack
/// hits always inflict Bleeding (the buff's own stat) and every second each enemy in the Presence gains Corrupted Blood of a percent of
/// the player's maximum life. Of the texts: 25% of the maximum life, which leaves at least 1 (KeywordPopups Sacrifice); a second longer for
/// each 100 life sacrificed. Ours: only whole hundreds count, the first Corrupted Blood comes after a second, and a new use replaces the
/// buff. Not read: what the byte of the client's class for it (0x141693140) is.</summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SacramentBuff = "blood_sacrament", SacramentBlood = "blood_sacrament_enemies_in_presence_gain_%_of_your_maximum_life_as_corrupted_blood_per_second";
    private (double Until, double Next, int Percent)? _sacrament;

    /// <summary>Until when the player has Blood Sacrament; 0 without it.</summary>
    public double SacramentUntil { get { lock (_lock) return _sacrament?.Until ?? 0; } }

    private List<byte[]> SacrificeBlood(SkillCastPoe2 cast, double now)
    {
        int life = Math.Min(_playerLife - 1, _maximumLife * SkillStat(cast, "blood_sacrament_life_%_to_sacrifice") / 100);
        if (life < 0) return [];
        _playerLife -= life;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before = _playerLife + life, after = _playerLife,
            maximum = _maximumLife, amount = life }, cast.SkillId);
        double seconds = SkillStat(cast, "base_skill_effect_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier
            + life / 100 * SkillStat(cast, "blood_sacrament_duration_ms_+_per_100_life_sacrificed") / 1000.0;
        _sacrament = (now + seconds, now + 1, SkillStat(cast, SacramentBlood));
        ForgetCombatStats();
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife), .. ApplyBuff(PlayerId, SacramentBuff, seconds, now, cast.SkillId), .. BuiltUpChanged(now)];
    }

    private IEnumerable<(string Id, uint Key, int Value)> SacramentModifiers() =>
        _sacrament is null ? [] : [("attacks_inflict_bleeding_on_hit", Poe2Build.Stat(2291), 1)];

    private IEnumerable<byte[]> SacramentTick(double now)
    {
        while (_sacrament is { } s && s.Next <= Math.Min(now, s.Until))
        {
            foreach (int i in EnemiesInPresence(now)) InflictCorruptedBlood(i, _maximumLife * (double)s.Percent / 100);
            _sacrament = s with { Next = s.Next + 1 };
        }
        if (_sacrament is not { } last || now < last.Until && _playerLife > 0) return [];
        _sacrament = null;
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }
}
