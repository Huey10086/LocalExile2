using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// 1.0.1 KeywordPopups.Rage. A read never advances time, spends rage, or rolls the skip chance.
internal sealed class RagePool
{
    internal const int Maximum = 30;
    private int _balance;
    private double _decayFrom, _nextGain = double.NegativeInfinity;

    internal int At(double now)
    {
        if (_balance == 0 || now <= _decayFrom) return _balance;
        return _balance - (int)Math.Min(_balance, Math.Floor((now - _decayFrom) * 5 + 1e-8));
    }

    internal void Hit(int amount, double now, int limit = Maximum)
    {
        if (amount <= 0 || now < _nextGain) return;
        _balance = Math.Min(limit, At(now) + amount);
        _nextGain = now + 0.5;
        _decayFrom = now + 4;
    }

    internal void Damaged(double now)
    {
        _balance = At(now);
        _decayFrom = now + 4;
    }

    internal bool Spend(int amount, int skip, double now, Func<int, bool> roll)
    {
        if (amount <= 0 || At(now) < amount) return false;
        if (skip <= 0 || !roll(skip)) _balance -= amount;
        return true;
    }

    internal void Adjust(int delta, double now, int limit = Maximum)
    {
        _balance = Math.Clamp(At(now) + delta, 0, limit);
        _decayFrom = now + 4;
    }

    // A smaller maximum after unequipping an item must not leave hidden, spendable rage.
    internal bool HasBalance => _balance > 0;
    internal void Trim(int limit) => _balance = Math.Min(_balance, Math.Max(0, limit));

    internal void Clear() => (_balance, _nextGain) = (0, double.NegativeInfinity);
}

public sealed partial class InstanceSessionPoe2
{
    private readonly RagePool _rage = new();

    private int RageLimit(double now) =>
        Math.Max(0, RagePool.Maximum + S(CombatStatsLocked(now), "maximum_rage"));

    internal int RageAt(double now) => _rage.At(now) is > 0 and var rage ? Math.Min(RageLimit(now), rage) : 0;

    internal (int Min, int Max) MeleeRageDamage(double now)
    {
        int rage = RageAt(now);
        if (rage == 0) return default;
        var stats = CombatStatsLocked(now);
        return (rage * S(stats, "minimum_physical_melee_attack_damage_+_per_rage"),
            rage * S(stats, "maximum_physical_melee_attack_damage_+_per_rage"));
    }

    private void MeleeRage(double now)
    {
        int gain = S(CombatStatsLocked(now), "gain_x_rage_on_melee_hit");
        if (gain > 0) _rage.Hit(gain, now, RageLimit(now));
    }
}
