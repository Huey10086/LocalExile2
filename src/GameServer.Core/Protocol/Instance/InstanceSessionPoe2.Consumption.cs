namespace GameServer.Core.Protocol.Instance;

/// <summary>Consuming a freeze: one rule for all that does it. KeywordPopups Freeze (build 27491293): "By default, Freeze can be
/// Consumed 1 additional time from Rare enemies before being removed, or 2 additional times from Unique enemies", the same words at
/// Electrocution, Pin and Engulfed in Darkness. Effect Consumption: "Consuming a Debuff on an enemy causes the enemy to be immune to
/// that Debuff for 1 second", and with more than one consumption "the enemy does not become immune until the Debuff has been Consumed
/// enough times to fully remove it". Inferred: that the immune enemy builds none of it up. Not here: a skill that consumes Pin (the server
/// has none), and that only one benefit of a consumption can occur at once.</summary>
public sealed partial class InstanceSessionPoe2
{
    // The freeze (by its end) or electrocution a monster's consumptions were counted on.
    private readonly Dictionary<int, (double Until, int Times)> _freezeConsumed = [];

    /// <summary>How often a debuff can be consumed from an enemy until it is gone.</summary>
    public static int ConsumptionsOf(MonsterRarity rarity) => rarity switch { MonsterRarity.Unique => 3, MonsterRarity.Rare => 2, _ => 1 };

    // What a skill finds as frozen ends here: the freeze itself, else the electrocution that counts as one.
    private double FrozenEnd(int i, double now) => IsMonsterFrozen(i, now) ? SpellAilmentOf(i).FrozenUntil : _electrocutedUntil.GetValueOrDefault(i);

    /// <summary>How often the monster's freeze can still be consumed.</summary>
    internal int FreezeConsumptionsLeft(int i, double now) => !FrozenForSkills(i, now) ? 0 : ConsumptionsOf(_monsters[i].Object.Rarity) + FreezeConsumptions + (IsMonsterFrozen(i, now) ? _spareFreezes : _spareElectrocutions).GetValueOrDefault(i)
        - (_freezeConsumed.TryGetValue(i, out var last) && last.Until == FrozenEnd(i, now) ? last.Times : 0);

    /// <summary>One consumption of the monster's freeze: the last one ends it.</summary>
    private IEnumerable<byte[]> ConsumeFreeze(int i, double now)
    {
        if (FreezeConsumptionsLeft(i, now) <= 1) return EndFreeze(i, now);
        NoteFreezeConsumed(i, now);
        double until = FrozenEnd(i, now);
        _freezeConsumed[i] = (until, _freezeConsumed.TryGetValue(i, out var last) && last.Until == until ? last.Times + 1 : 1);
        return ScavengeShards(now);
    }

    /// <summary>All consumptions the freeze has left (Drain Ailments, Frostfire).</summary>
    private IEnumerable<byte[]> EndFreeze(int i, double now)
    {
        if (!FrozenForSkills(i, now)) return [];
        NoteFreezeConsumed(i, now);
        _freezeConsumed.Remove(i);
        double until = FrozenEnd(i, now);
        bool frozen = IsMonsterFrozen(i, now);
        if (frozen) SpellAilmentOf(i).FrozenUntil = now;
        else _electrocutedUntil[i] = now;     // "Can Consume Electrocution from targets as though it was Freeze"
        _consumedUntil[(i, frozen ? "frozen" : "electrocuted")] = now + ConsumeImmunitySeconds;
        var s = _monsterStates[i];
        if (s.FreeAt == until) s.FreeAt = now;
        if (s.NextDecision == until) s.NextDecision = now;
        return [.. frozen ? HideBuff(MonsterId(i), "frozen", now) : [], .. ScavengeShards(now)];
    }
}
