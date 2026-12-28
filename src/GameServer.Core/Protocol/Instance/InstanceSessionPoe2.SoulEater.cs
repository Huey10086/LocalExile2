using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Soul Eater (KeywordPopups SoulEater and EatenSoul): "Eat the Souls of enemies that die in your Presence. Each Soul grants 1% increased
/// Skill Speed. You can have up to 50 eaten Souls, and lose a Soul every 0.5 seconds if you have not eaten one in the past 4 seconds."
/// The buff is BuffDefinitions soul_eater; its scale and its damage taken are for monsters only ("_if_not_player").
/// <para>Inferred: the first Soul goes half a second after the four seconds; Zerphi's Serape's loss of life leaves the last point.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int MaximumSouls = 50, SoulSkillSpeed = 1;
    public const double SoulsKeptSeconds = 4, SoulLostSeconds = 0.5;
    private const string SoulBuff = "soul_eater";

    private int _souls;
    private double _nextSoulLost, _soulLifeFrom = double.NaN, _soulLifeRest;

    /// <summary>The Souls the player has eaten and still has.</summary>
    public int EatenSouls { get { lock (_lock) return _souls; } }

    /// <summary>The player eats <paramref name="count"/> Souls, whatever gives them.</summary>
    internal IEnumerable<byte[]> EatSouls(int count, double now)
    {
        if (count <= 0 || _playerLife <= 0) return [];
        _nextSoulLost = now + SoulsKeptSeconds + SoulLostSeconds;
        return SoulsAre(Math.Min(MaximumSouls, _souls + count), now);
    }

    // The i-th monster died, by whatever hand.
    private IEnumerable<byte[]> SoulOfTheDead(int i, double now) =>
        S(PassiveStatBag(), "unique_gain_soul_eater") != 0 && MonsterInPresence(i, now) ? EatSouls(1, now) : [];

    private IEnumerable<byte[]> SoulsAre(int count, double now)
    {
        if (count == _souls) return [];
        _souls = count;
        ForgetCombatStats();
        return [.. count == 0 ? RemoveBuff(PlayerId, SoulBuff) : ApplyBuff(PlayerId, SoulBuff, double.PositiveInfinity, now, stacks: count),
            .. count == 0 ? GiveSpiritStats(SoulBuff, now) : GiveSpiritStats(SoulBuff, now, ("skill_speed_+%", Poe2Build.Stat(0x4ca8), SoulSkillSpeed * count))];
    }

    private IEnumerable<byte[]> SoulEaterTick(double now)
    {
        double passed = double.IsNaN(_soulLifeFrom) ? 0 : now - _soulLifeFrom;
        _soulLifeFrom = now;
        if (_souls == 0) return [];
        if (_playerLife <= 0) return SoulsAre(0, now);
        List<byte[]> sent = [];
        // "Lose {0}% of maximum Life per second while you have a Soul", the stat's per minute.
        int loss = S(CombatStatsLocked(now), "life_loss_%_per_minute_while_you_have_soul_eater");
        if (loss > 0 && _playerLife > 1 && !InScene(now))
        {
            _soulLifeRest += _maximumLife * (loss / 100.0) / 60 * passed;
            int whole = (int)_soulLifeRest, lost = Math.Min(whole, _playerLife - 1), before = _playerLife;
            _soulLifeRest -= whole;
            if (lost > 0)
            {
                _playerLife -= lost;
                LostLife(lost);
                measure?.Emit("pool", now, null, PlayerId, new { pool = "life", cause = "soul eater", before, after = _playerLife, maximum = _maximumLife });
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
            }
        }
        int left = _souls;
        for (; left > 0 && now >= _nextSoulLost; left--) _nextSoulLost += SoulLostSeconds;
        sent.AddRange(SoulsAre(left, now));
        return sent;
    }
}
