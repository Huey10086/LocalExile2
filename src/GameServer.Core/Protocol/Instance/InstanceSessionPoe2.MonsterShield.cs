using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A monster's energy shield (Agents/docs/poe2-damage-order.md, "A monster's energy shield"): the share of its life its type turns into
/// one (<see cref="MonsterObjectPoe2.EnergyShield"/>, made in <see cref="Poe2Monsters.MonsterEnergyShield"/>). Damage takes it first, chaos twice
/// as much of it, bleeding and poison none; <c>_monsterLife</c> is its life alone, so everything that asks for its life (low life, culling, a
/// boss's phases, full life) goes by that.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // What the i-th monster's shield lacks and until when its recharge is counted (at first: when it starts); without an entry it is whole.
    private sealed class ShieldLoss { public double Lost, Counted; }
    private readonly Dictionary<int, ShieldLoss> _shieldLost = [];

    // Damage its shield took, in points of damage (not of shield): of the last damage, and of all since it was created.
    private readonly Dictionary<int, (int Last, long All)> _shieldTook = [];

    private bool _pastShield;   // the damage over time given now is bleeding or poison

    /// <summary>The stat of the rare suffix "of Buffering" (25) and of the energy shield aura (30).</summary>
    public const string LifeAsShield = "base_maximum_life_%_to_gain_as_total_energy_shield";

    /// <summary>The i-th monster's maximum energy shield: its own ("of Buffering" in it, <see cref="Poe2MonsterRarity.With"/>) and what an
    /// aura gives it of its maximum life.</summary>
    public int MonsterMaximumShield(int i) => (int)CurrentObject(i).EnergyShield + (Poe2Monsters.EnergyShields
        ? Poe2MonsterRarity.ShieldOfLife(CurrentObject(i).Life, AuraStat(i, LifeAsShield)) : 0);

    // An aura came or went: the maximum changes, the shield it has stays, at most the new maximum. What is missing recharges from now on, or
    // when an earlier loss lets it (as the player's when its maximum grows; on a monster inferred).
    private IEnumerable<byte[]> ShieldMaximumChanged(int i, int was, double now)
    {
        int most = MonsterMaximumShield(i);
        if (most == was || !MonsterAlive(i)) yield break;
        var s = _shieldLost.GetValueOrDefault(i);
        double has = Math.Min(most, was - (s?.Lost ?? 0));
        if (has >= most) _shieldLost.Remove(i);
        else _shieldLost[i] = new() { Lost = most - has, Counted = Math.Max(now, s?.Counted ?? now) };
        yield return TellMaximumShield(i);
        yield return TellShield(i);
    }

    private byte[] TellMaximumShield(int i) => InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(Poe2CharacterStats.MaximumEnergyShield, MonsterMaximumShield(i))]);

    // Created (again) with a shield that is not the one of its creation.
    private IEnumerable<byte[]> ShieldAtCreation(int i)
    {
        if (MonsterMaximumShield(i) != (int)CurrentObject(i).EnergyShield) yield return TellMaximumShield(i);
        else if (!_shieldLost.ContainsKey(i)) yield break;
        yield return TellShield(i);
    }

    /// <summary>The energy shield the i-th monster has.</summary>
    public int MonsterShield(int i) { lock (_lock) return ShieldOf(i); }

    private int ShieldOf(int i) => _monsterLife[i] <= 0 || MonsterMaximumShield(i) is var most && most <= 0 ? 0
        : !_shieldLost.TryGetValue(i, out var s) ? most : Math.Max(0, (int)Math.Floor(most - s.Lost + 1e-9));

    // The damage of the last DamageMonster on the i-th monster, which had `before` life: what its life lost and what its shield took.
    private int DealtTo(int i, int before) => before - _monsterLife[i] + _shieldTook.GetValueOrDefault(i).Last;

    // Falls by the damage the monster takes, whatever takes it.
    private long LifeLessShieldTaken(int i) => _monsterLife[i] - _shieldTook.GetValueOrDefault(i).All;

    // Damage on a shield of which `chaos` is chaos: what the shield loses and what is left for life. Chaos damage removes twice its value
    // (KeywordPopups rows 5 and 90). A shield too small for the hit takes the chaos part first (Path of Building PoE2, CalcDefence
    // reducePoolsByDamage: the damage types from Chaos down to Physical).
    private static (int Shield, int Left) ShieldTakesOf(int damage, double chaos, int shield)
    {
        double absorbed = Math.Min(chaos, shield / 2.0);
        double rest = shield - 2 * absorbed, other = Math.Min(damage - chaos, rest);
        return ((int)Math.Round(2 * absorbed + other, MidpointRounding.AwayFromZero),
            (int)Math.Round(damage - absorbed - other, MidpointRounding.AwayFromZero));
    }

    private static bool IsPoisonKey(string key) => key.StartsWith("poison:", StringComparison.Ordinal)
        || key.StartsWith(NecroticPoison + ":", StringComparison.Ordinal) || key.StartsWith(GasPoison, StringComparison.Ordinal);

    // The damage over time that goes past an energy shield to life (KeywordPopups Bleeding, Poison).
    private static bool PastShieldKey(string key) => key == "bleeding" || IsPoisonKey(key);

    // Lets the i-th monster's shield take its part of `damage`; what is left for its life. Only a loss of shield puts the recharge off, as
    // the player's (PutOffRecharge).
    private int ShieldAbsorbs(int i, int damage, double chaosShare, bool past, double now)
    {
        _shieldTook[i] = (0, _shieldTook.GetValueOrDefault(i).All);
        if (damage <= 0 || past || ShieldOf(i) is not (> 0 and var had)) return damage;
        var (loses, left) = ShieldTakesOf(damage, damage * chaosShare, had);
        if (!_shieldLost.TryGetValue(i, out var s)) _shieldLost[i] = s = new();
        (s.Lost, s.Counted) = (MonsterMaximumShield(i) - (had - loses), now + Poe2CombatRules.EnergyShieldRechargeDelaySeconds);
        _shieldTook[i] = (damage - left, _shieldTook[i].All + damage - left);
        measure?.Emit("pool", now, _hitBy?.Id, MonsterId(i), new { pool = "es", cause = "damage", before = had, after = had - loses, maximum = MonsterMaximumShield(i) });
        return left;
    }

    private byte[] TellShield(int i) => InstanceCombatPoe2.LifeUpdate(MonsterId(i), ShieldOf(i), InstanceCombatPoe2.EnergyShieldPool);

    // Its shield is whole again, with its life.
    private IEnumerable<byte[]> FillShield(int i)
    {
        if (_shieldLost.Remove(i)) yield return TellShield(i);
    }

    // Discard only the interval under the curse. Do not restart the normal recharge delay or
    // pay back the suppressed recovery on expiry, even if the next tick is after the curse ends.
    private void PauseCursedRecharge(int i, double until)
    {
        if (_shieldLost.TryGetValue(i, out var loss) && loss.Counted < until && BagStat("enemies_you_curse_cannot_recharge_energy_shield") != 0)
            loss.Counted = until;
    }

    // 750 % of the maximum a minute (Monster.ot), as the player's.
    private IEnumerable<byte[]> MonsterShieldTick(double now)
    {
        if (_shieldLost.Count == 0) yield break;
        foreach (var (i, s) in _shieldLost.ToList())
        {
            if (_monsterLife[i] <= 0) { _shieldLost.Remove(i); continue; }
            if (IsAway(i)) { s.Counted = Math.Max(s.Counted, now); continue; }     // out of sight its time stands still
            if (now > s.Counted && _debuffs.ContainsKey(i) && MonsterCursed(i, now)) PauseCursedRecharge(i, now);
            if (now <= s.Counted) continue;
            int had = ShieldOf(i);
            s.Lost -= MonsterMaximumShield(i) * Poe2CombatRules.EnergyShieldRechargePerSecond * (now - s.Counted);
            s.Counted = now;
            if (s.Lost <= 0) _shieldLost.Remove(i);
            if (ShieldOf(i) is var has && has == had) continue;
            measure?.Emit("pool", now, null, MonsterId(i), new { pool = "es", cause = "recharge", before = had, after = has, maximum = MonsterMaximumShield(i) });
            yield return TellShield(i);
        }
    }
}
