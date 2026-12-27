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

    internal int Hit(int amount, double now)
    {
        if (amount <= 0 || now < _nextGain) return 0;
        int extra = Math.Max(0, At(now) + amount - Maximum);
        _balance = Math.Min(Maximum, At(now) + amount);
        _nextGain = now + 0.5;
        _decayFrom = now + 4;
        return extra;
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

    internal void Adjust(int delta, double now)
    {
        _balance = Math.Clamp(At(now) + delta, 0, Maximum);
        _decayFrom = now + 4;
    }

    internal void Clear() => (_balance, _nextGain) = (0, double.NegativeInfinity);
}

public sealed partial class InstanceSessionPoe2
{
    private readonly RagePool _rage = new();
    private int _spentRage;

    private IEnumerable<byte[]> ConvertRageToFrenzy(SkillCastPoe2 cast)
    {
        int spent = RageAt(cast.Now);
        int chance = spent * cast.Stat("blood_rage_surpassing_chance_%_to_gain_frenzy_charge_per_rage_consumed");
        _rage.Adjust(-spent, cast.Now);
        _spentRage += spent;
        int gains = chance / 100 + (Roll(chance % 100) ? 1 : 0);
        return SkillChargeGain(ChargeTypePoe2.Frenzy, gains, cast.Now, cast.ResolvedSupports?.Stats ?? new());
    }

    internal int RageAt(double now) => _rage.At(now);

    private void MeleeRage(SkillModifiers mods, int i, double now)
    {
        int gain = mods.RageOnMelee + RagePool.Maximum * mods.RageGainPercent / 100;
        if (mods.RageOnBleeding > 0 && _spellDots.Any(d => d.Monster == i && d.Key == "bleeding" && d.Until > now))
            gain += mods.RageOnBleeding;
        ExcessRage(_rage.Hit(gain, now));
    }

    // Capture the post-payment damage once. A volley cannot pay once per projectile.
    private void ResolveRage(SkillModifiers mods, bool attack, double now)
    {
        if (mods.SpendThreshold > 0 && mods.RefundRage > 0 && _spentRage >= mods.SpendThreshold)
        {
            _spentRage = 0;
            _rage.Adjust(mods.RefundRage, now);
        }
        int before = RageAt(now);
        if (mods.RageBonus > 0 && _rage.Spend(mods.RageCost, mods.RageSkip, now, Roll))
            mods.More.Add(new(mods.RageBonus));
        _spentRage += before - RageAt(now);
        if (attack && _rage.At(now) is > 0 and var remaining) mods.More.Add(new(remaining));
    }

    private Poe2Gems.Combat? RageSpeed(Poe2Gems.Combat? combat, SkillModifiers mods, double now)
    {
        int rage = _rage.At(now);
        int bonus = (rage == RagePool.Maximum ? 0 : mods.RageSpeed) + rage / 5 * mods.RageSpeedPerFive;
        if (combat is null || bonus <= 0) return combat;
        double speed = Math.Max(1, 100 + mods.AttackSpeedIncrease);
        return combat with { ActionTimeMultiplier = combat.ActionTimeMultiplier * speed / (speed + bonus) };
    }
}
