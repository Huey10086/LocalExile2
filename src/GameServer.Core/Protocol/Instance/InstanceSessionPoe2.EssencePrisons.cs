using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A monster imprisoned in essences (<see cref="Poe2EssencePrisons"/>): each click takes the crystal one stage on (Transitionable 1 to
/// 4: CrackLevel1, CrackLevel2, Shatter), the last frees the monster and its pack, and its rare one drops the essences.
/// <list type="bullet">
/// <item>The monsters are made with the area and kept back until then. In the official game the rare one stands in the crystal from the
/// start, and the client shows the crystal's label only with it there (<see cref="MonolithPart"/>): with
/// <see cref="Poe2EssencePrisons.NamesEnabled"/> it does here too, no target until the crystal breaks (<see cref="PrisonerMessages"/>).</item>
/// <item>Ours: a prison opened and left before its rare monster died is whole again on the next visit, so no essence is lost.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The area's prisons; each is one of the server objects, at its cell.</summary>
    public IReadOnlyList<Poe2EssencePrisons.Placed> EssencePrisons { get; init; } = [];

    /// <summary>Told when a prison's rare monster has dropped its essences.</summary>
    public Action<int>? OnPrisonEmptied { get; init; }

    private Poe2EssencePrisons.Placed? PrisonOf(ServerObjectPoe2 o) => !Poe2EssencePrisons.IsPrison(o.TypePath) ? null
        : EssencePrisons.FirstOrDefault(p => (p.X, p.Y) == (o.GridX, o.GridY));

    // The prison a small crystal belongs to.
    private Poe2EssencePrisons.Placed? PrisonOfSmall(ServerObjectPoe2 o) => o.TypePath != Poe2EssencePrisons.SmallPath ? null
        : EssencePrisons.FirstOrDefault(p => p.Small.Contains((o.GridX, o.GridY)));

    // The monsters standing in a crystal, by their cell. For the server each is still kept back.
    private readonly Dictionary<int, (int X, int Y)> _prisoners = [];

    // On entering, before the objects: the rare monster of each whole crystal, the others of the small ones, and the crystal told of it. The two stats are ours
    // (the official server sends them too, with others that keep it from being hurt, moved or stunned: recorded 28 Dec, 1.0.1; ours is no target here anyway).
    private IEnumerable<byte[]> PrisonerMessages()
    {
        _prisoners.Clear();
        if (!Poe2EssencePrisons.NamesEnabled) yield break;
        for (int i = 0; i < _objects.Length; i++)
        {
            bool small = _objects[i].TypePath == Poe2EssencePrisons.SmallPath;
            if ((small ? PrisonOfSmall(_objects[i]) : PrisonOf(_objects[i])) is not { } prison || _objects[i] is not { Monolith: { } crystal, TransitionState: < Poe2EssencePrisons.Shattered }
                || !_objects[i].Present(_questFlags)) continue;
            int k = Enumerable.Range(0, _monsters.Count).FirstOrDefault(n => _dormant[n]
                && _monsters[n] is { VarietyHash: not 0 } m && m.EssencePrison == prison.Number && (small
                    ? m.Rolled?.Rarity != MonsterRarity.Rare && (m.Object.GridX, m.Object.GridY) == (_objects[i].GridX, _objects[i].GridY)
                    : m.Rolled?.Rarity == MonsterRarity.Rare), -1);
            if (k < 0) continue;     // no label, as an id without its variety ends the client
            _prisoners[k] = (_objects[i].GridX, _objects[i].GridY);
            _objects[i] = _objects[i] with { Monolith = crystal with { Variety = _monsters[k].VarietyHash, MonsterId = MonsterId(k) } };
            var o = CurrentObject(k);
            o = o with { GridX = _objects[i].GridX, GridY = _objects[i].GridY,
                ExtraStats = [.. o.ExtraStats, (InstanceCombatPoe2.IsHiddenMonster, 1), (InstanceCombatPoe2.MonsterInsideMonolith, 1)] };
            yield return InstanceProtocolPoe2.CreateObject(MonsterId(k), InstanceEntities.ObjectTypeHash(_monsters[k].TypePath), CreationBlob(k, o));
            if (o.Skills is { Count: > 0 }) yield return InstanceSkillsPoe2.WeaponRecords(MonsterId(k), o.MainHandType, o.OffHandType);
        }
    }

    // After both exist: Monolith.ot's this.monster, which its script gives the crystal's look. No code of the client sets the name.
    private IEnumerable<byte[]> PrisonerLinks()
    {
        for (int i = 0; i < _objects.Length; i++)
            if (_objects[i].Monolith is { MonsterId: not 0 and var monster } && _objects[i].Present(_questFlags))
                yield return InstanceGealPoe2.SetValues(ServerObjectId(i), ("monster", InstanceGealPoe2.Value.Object(monster)));
    }

    // The k-th monster woken at a cell: a prisoner there is let go, one elsewhere is removed first. Null: it is to be created.
    private IEnumerable<byte[]>? FreePrisoner(int k, (int X, int Y) cell, MonsterObjectPoe2 woken)
    {
        if (!_prisoners.Remove(k, out var stood)) return null;
        if (stood != cell) return [InstanceProtocolPoe2.RemoveObject(MonsterId(k)), .. WokenObject(k, woken)];
        return InstanceCombatPoe2.StatsUpdate(MonsterId(k), woken.WeaponSets,
            [(InstanceCombatPoe2.IsHiddenMonster, 0), (InstanceCombatPoe2.MonsterInsideMonolith, 0)]);
    }

    private IEnumerable<byte[]> CrackPrison(int i, Poe2EssencePrisons.Placed prison, double now)
    {
        var before = _objects[i];
        if (before.TransitionState >= Poe2EssencePrisons.Shattered) yield break;
        _objects[i] = before with { TransitionState = (byte)(before.TransitionState + 1) };
        foreach (var m in InPlaceUpdates(i, before, _objects[i])) yield return m;
        // The small ones with it, on the same tick (recorded).
        for (int s = 0; s < _objects.Length; s++)
        {
            if (PrisonOfSmall(_objects[s]) != prison) continue;
            var (whole, cracked) = (_objects[s], _objects[s] with { TransitionState = _objects[i].TransitionState });
            _objects[s] = cracked;
            foreach (var m in InPlaceUpdates(s, whole, cracked)) yield return m;
        }
        if (_objects[i].TransitionState < Poe2EssencePrisons.Shattered) yield break;
        for (int k = 0; k < _monsters.Count; k++)
        {
            if (_monsters[k].EssencePrison != prison.Number) continue;
            var cell = _monsters[k].Rolled?.Rarity == MonsterRarity.Rare ? (prison.X, prison.Y) : (_monsters[k].Object.GridX, _monsters[k].Object.GridY);
            foreach (var m in WakeDormant(k, _prisoners.TryGetValue(k, out var stands) ? stands : StandingCell(k, cell, now), now, emerge: false)) yield return m;
            // An essence's helper comes in the same frame (recorded once).
            if (_monsters[k].Helpers.Any(h => h.Orbs is not null) && !_modHelpers.ContainsKey(k)) foreach (var m in ModHelpersCome(k, now)) yield return m;
        }
    }

    // What the i-th monster's death gives when it was a prison's rare one: each essence, the first with the room's flag, which its pick-up sets.
    private List<(Item Item, string? Flag)> PrisonDrops(int monster)
    {
        if (_monsters[monster] is not { EssencePrison: { } number, Rolled.Rarity: MonsterRarity.Rare }
            || EssencePrisons.FirstOrDefault(p => p.Number == number) is not { } prison) return [];
        OnPrisonEmptied?.Invoke(number);
        return [.. prison.Essences.Where(e => _itemTypes.ContainsKey(e.Type)).Select((e, n) => (Poe2Items.Create(_itemTypes[e.Type]), n == 0 ? prison.Flag : null))];
    }
}
