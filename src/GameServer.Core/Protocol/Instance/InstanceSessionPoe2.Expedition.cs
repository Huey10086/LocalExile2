using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The explosives of Plunder's Point (Poe2Expedition): the chain from the detonator, placed and taken back one by one. It lasts as long as
// the session: a new entry starts without explosives. A click on the detonator sets the chain off: once per character, as the quest's flag
// has it; on a later entry nothing is buried any more.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether this session has the explosives (<see cref="Poe2Expedition.Enabled"/>).</summary>
    public bool ExplosivesOn { get; init; } = Poe2Expedition.Enabled;

    /// <summary>An explosive as its type's row makes it (<see cref="Poe2Expedition.Explosive"/>); without it none can be placed.</summary>
    public ServerObjectPoe2? ExplosiveObject { get; init; }

    /// <summary>What lies buried on the island (<see cref="Poe2Expedition.Bury"/>), and a marker as its type's row makes it; the
    /// monsters and chests name their target by its index (<see cref="Poe2Monster.Buried"/>, <see cref="ChestObjectPoe2.Buried"/>).</summary>
    public IReadOnlyList<Poe2Expedition.Target> ExpeditionTargets { get; init; } = [];
    public ServerObjectPoe2? MarkerObject { get; init; }

    private readonly List<((int X, int Y) Cell, uint Id)> _explosives = [];
    private readonly Dictionary<int, uint> _markers = [];                      // by target, those still there
    private readonly Queue<(double At, int Explosive)> _blasts = [];
    private readonly HashSet<int> _unearthed = [];                             // targets a blast reached
    private readonly List<(double At, int Chest)> _risingChests = [];

    /// <summary>The targets a blast has reached.</summary>
    public IReadOnlyCollection<int> Unearthed { get { lock (_lock) return [.. _unearthed]; } }

    private bool Detonated => _questFlags.Contains(Poe2Expedition.Detonated);

    private bool StillBuried(ChestObjectPoe2 chest) => chest.Buried is int t && (!_unearthed.Contains(t) || _risingChests.Any(r => _chests[r.Chest] == chest));

    /// <summary>The cells of the explosives placed, in their order.</summary>
    public IReadOnlyList<(int X, int Y)> Explosives { get { lock (_lock) return PlacedExplosives(); } }

    private List<(int X, int Y)> PlacedExplosives() => [.. _explosives.Select(e => e.Cell)];

    private int DetonatorIndex => ExplosivesOn && ExplosiveObject is not null ? ObjectOf(Poe2Expedition.Detonator) : -1;

    // Before the objects: the detonator's own file tells the ruleset when it is made (DispatchRulesetEvent( expedition_marker )).
    private IEnumerable<byte[]> ExpeditionRuleset() =>
        DetonatorIndex < 0 ? [] : [InstanceExpeditionPoe2.AddRuleset(Poe2Expedition.Ruleset, Poe2Expedition.RulesetNumber)];

    // After them: where one may place, and what is placed.
    private IEnumerable<byte[]> ExpeditionState()
    {
        int i = DetonatorIndex;
        if (i < 0 || Detonated) yield break;
        if (MarkerObject is { } marker)
            for (int t = 0; t < ExpeditionTargets.Count; t++)
            {
                var target = ExpeditionTargets[t];
                var (id, create) = SpawnObject(Poe2Expedition.Marker, (marker with { GridX = target.X, GridY = target.Y, Model = Poe2Expedition.MarkerModel(target.Kind) }).Blob(), 0);
                _markers[t] = id;
                yield return create;
            }
        var (x, y) = (_objects[i].GridX, _objects[i].GridY);
        // The rectangle: as far as the whole chain can go from the detonator (ours; the file that has the dig site's is not known).
        const int far = Poe2Expedition.ReachCells * Poe2Expedition.Explosives;
        yield return InstanceExpeditionPoe2.Bounds(Poe2Expedition.RulesetNumber, (Math.Max(0, x - far), Math.Max(0, y - far)), (x + far, y + far));
        yield return InstanceExpeditionPoe2.State(Poe2Expedition.RulesetNumber, (x, y), ChainEnd(i), Poe2Expedition.Explosives, PlacedExplosives());
    }

    private (int X, int Y) ChainEnd(int detonator) => _explosives.Count > 0 ? _explosives[^1].Cell : (_objects[detonator].GridX, _objects[detonator].GridY);

    private IReadOnlyList<byte[]>? HandleExpedition(ReadOnlySpan<byte> message, double now)
    {
        if (DetonatorIndex is var i && i < 0 || InstanceExpeditionPoe2.ReadInput(message) is not { } input) return null;
        if (input.Ruleset != Poe2Expedition.RulesetNumber || input.Site != 0 || Detonated) return [];
        var sent = new List<byte[]>();
        if (input.At is { } at)
        {
            if (Poe2Expedition.CanPlace(PlacedExplosives(), ChainEnd(i), at, _walkable))
            {
                var (id, create) = SpawnObject(Poe2Expedition.Explosive, (ExplosiveObject! with { GridX = at.X, GridY = at.Y }).Blob(), now);
                _explosives.Add((at, id));
                sent.Add(create);
            }
        }
        else if (_explosives.Count > 0)
        {
            sent.Add(RemoveWorldObject(_explosives[^1].Id));
            _explosives.RemoveAt(_explosives.Count - 1);
        }
        // The chain as it is now, a refused one too: the client's preview goes back to it.
        sent.Add(InstanceExpeditionPoe2.Placements(Poe2Expedition.RulesetNumber, ChainEnd(i), PlacedExplosives()));
        // "Ready" (its own text) once something is placed: inferred from the state's name.
        sent.AddRange(SetObjectState(i, "explosives_placed", _explosives.Count > 0 ? 1 : 0));
        // Step 475, "Return to Dannig to Detonate the Explosives": with the last one placed (inferred from the flag's name; the first one's is
        // ExpeditionFirstExplosivePlaced).
        if (_explosives.Count == Poe2Expedition.Explosives) sent.AddRange(SetQuestFlags([Poe2Expedition.Primed]));
        return sent;
    }

    // The detonator can be clicked once Dannig has spoken (its required_quest_flag) and something is placed: not all need be (ours).
    private bool CanDetonate(int i) => i >= 0 && i == DetonatorIndex && _explosives.Count > 0 && !Detonated && _questFlags.Contains(Poe2Expedition.Briefed);

    private IEnumerable<byte[]> Detonate(int i, double now)
    {
        // The plunger and the watchtower's wall change with the flag (Poe2QuestObjects.ServerRules), and the way down opens.
        foreach (var m in SetQuestFlags([Poe2Expedition.Primed, Poe2Expedition.Detonated])) yield return m;
        // Any state but 1 ends the placing: the client empties its chain (0x1419dc3df).
        yield return InstanceExpeditionPoe2.Closed(Poe2Expedition.RulesetNumber, (_objects[i].GridX, _objects[i].GridY));
        for (int e = 0; e < _explosives.Count; e++) _blasts.Enqueue((now + (e + 1) * Poe2Expedition.FuseSeconds, e));
    }

    private IEnumerable<byte[]> ExpeditionTick(double now)
    {
        if (DetonatorIndex < 0 || !Detonated || _questFlags.Contains(Poe2Expedition.Complete)) yield break;
        while (_blasts.TryPeek(out var next) && now >= next.At)
        {
            _blasts.Dequeue();
            var (cell, id) = _explosives[next.Explosive];
            var fired = ExplosiveObject!.WithState("activated", 1);
            if (fired.ComponentIndex("StateMachine") is >= 0 and var component) yield return InstanceProgressionPoe2.ComponentUpdate(id, (byte)component, fired.StateMachineData());
            for (int t = 0; t < ExpeditionTargets.Count; t++)
                if (Poe2Expedition.InBlast(cell, (ExpeditionTargets[t].X, ExpeditionTargets[t].Y)) && _unearthed.Add(t))
                    foreach (var m in Unearth(t, now)) yield return m;
        }
        foreach (var due in _risingChests.Where(r => now >= r.At).ToList())
        {
            _risingChests.Remove(due);
            foreach (var m in ChestEncounter(due.Chest, 2)) yield return m;     // it can be clicked
        }
        // Step 473: all that woke is dead. After a visit left in the middle nothing is awake any more, and the step is done (ours).
        if (_blasts.Count == 0 && !Enumerable.Range(0, _monsters.Count).Any(k => _monsters[k].Buried is not null && !_dormant[k] && _monsterLife[k] > 0))
            foreach (var m in SetQuestFlags([Poe2Expedition.Complete])) yield return m;
    }

    private IEnumerable<byte[]> Unearth(int target, double now)
    {
        if (_markers.Remove(target, out uint marker)) yield return RemoveWorldObject(marker);
        for (int k = 0; k < _monsters.Count; k++)
        {
            if (_monsters[k].Buried != target || !_dormant[k]) continue;
            // ExpeditionMonsterEmerge.ot: created with emerge 1 it is not drawn, effect 1 plays the dust and shows it; Emerge is the basic
            // action of its base type.
            SetMonsterState(k, "emerge", 1);
            foreach (var m in WakeDormant(k, (_monsters[k].Object.GridX, _monsters[k].Object.GridY), now, emerge: false)) yield return m;
            foreach (var m in SetMonsterState(k, "effect", 1)) yield return m;
            if (AnimationClips.KeyLengthMs(_monsters[k].VarietyId, "Emerge") is not > 0
                || BossBasicActionsPoe2.Message(MonsterId(k), MonsterCell(k, now), "Emerge") is not { } emerge) continue;
            BossBusy(k, now + EmergeSeconds(k));
            yield return emerge;
        }
        for (int c = 0; c < _chests.Length; c++)
        {
            if (_chests[c].Buried != target) continue;
            _chests[c] = WithEncounter(_chests[c], 1);                          // emerge_01
            _risingChests.Add((now + Poe2Expedition.ChestSeconds, c));
            yield return InstanceProtocolPoe2.CreateObject(ChestId(c), InstanceEntities.ObjectTypeHash(_chests[c].TypePath), _chests[c].Blob());
        }
    }

    private static ChestObjectPoe2 WithEncounter(ChestObjectPoe2 chest, int value) =>
        chest with { States = [.. chest.States.Select(s => s.Name == "encounter" ? (s.Name, value) : s)] };

    private IEnumerable<byte[]> ChestEncounter(int c, int value)
    {
        _chests[c] = WithEncounter(_chests[c], value);
        if (_chests[c].ComponentIndex("StateMachine") is >= 0 and var component)
            yield return InstanceProgressionPoe2.ComponentUpdate(ChestId(c), (byte)component, _chests[c].StateMachineData());
    }
}
