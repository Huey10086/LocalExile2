using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shrines (<see cref="Poe2Shrines"/>): a click gives its effect for its time, once. Its stats count like the Archon's and Tailwind's
/// (<c>BuiltUpModifiers</c>) for as long as the buff is there. With an active Omen of Answered Prayers "the next Shrine you click on will grant
/// an additional Effect": a second one, named in the component's list.
/// Not built: the meteors, bolts and shards of the three elemental shrines (their SummonPlayer daemons), the explosions of the Gloom Shrine,
/// the monsters a shrine strengthens, and the map modifiers about shrines.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The area's shrines; each is one of the server objects, at its cell.</summary>
    public IReadOnlyList<Poe2Shrines.Placed> Shrines { get; init; } = [];

    /// <summary>All shrines there are, for the omen's additional effect.</summary>
    public IReadOnlyList<Poe2Shrines.Shrine> ShrineTable { get; init; } = [];

    /// <summary>Told when a shrine has been used.</summary>
    public Action<int>? OnShrineUsed { get; init; }

    private IReadOnlyList<Poe2Shrines.Shrine> _shrineEffects = [];

    private IEnumerable<byte[]> UseShrine(int i, double now)
    {
        if (_objects[i].Shrine is not { Used: false } part
            || Shrines.FirstOrDefault(p => (p.X, p.Y) == (_objects[i].GridX, _objects[i].GridY)) is not { } placed) yield break;
        List<Poe2Shrines.Shrine> gives = [placed.Shrine];
        if (Poe2Shrines.Draw(ShrineTable, _random, placed.Shrine) is { } second && SpendOmen(Poe2Shrines.OmenOfAnsweredPrayers) is { } omen)
        {
            gives.Add(second);
            ItemsChanged();
            yield return omen;
        }
        _objects[i] = _objects[i] with { Shrine = part with { Used = true, Additional = [.. gives.Skip(1).Select(g => g.Row)] } };
        OnShrineUsed?.Invoke(placed.Number);
        yield return InstanceProgressionPoe2.ComponentUpdate(ServerObjectId(i), (byte)_objects[i].ComponentIndex("Shrine"), _objects[i].Shrine!.Update(PlayerId));
        foreach (var shrine in gives)
            foreach (var m in ApplyBuff(PlayerId, shrine.Buff, shrine.Seconds, now)) yield return m;
        foreach (var m in ShrineEffectsAre([.. _shrineEffects.Except(gives), .. gives], now)) yield return m;
    }

    private IEnumerable<byte[]> ShrineEffectsAre(IReadOnlyList<Poe2Shrines.Shrine> effects, double now)
    {
        _shrineEffects = effects;
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }

    private IEnumerable<byte[]> ShrineTick(double now) => _shrineEffects.Count > 0 && _shrineEffects.Any(s => !HasBuff(PlayerId, s.Buff, now))
        ? ShrineEffectsAre([.. _shrineEffects.Where(s => HasBuff(PlayerId, s.Buff, now))], now) : [];

    // "You cannot be Damaged" (the Divine Shrine).
    internal bool CannotBeDamaged => S(PassiveStatBag(), "base_cannot_be_damaged") > 0;
}
