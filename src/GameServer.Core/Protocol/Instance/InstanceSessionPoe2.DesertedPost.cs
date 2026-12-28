using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Farrow in the last room of the Deserted Post (Poe2DesertedPost): summoned, he walks to the two places the room marks for him, the
// Verisium falls into its well, and the quest's flag is set. The client's files give the states, the lines, the places and the clip;
// the order and the pauses are the server's script, which no file has: ours.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The two places Farrow walks to (<see cref="Poe2DesertedPost.FarrowPlaces"/>).</summary>
    public ((int X, int Y) First, (int X, int Y) Second)? FarrowPlaces { get; init; }

    private enum FarrowStep { Waiting, ToFirst, ToSecond, Pulsing, Falling, Fallen, Done }

    private FarrowStep _farrowStep;
    private MonsterWalk? _farrowWalk;
    private double _farrowNext;

    private int ObjectOf(string type) => Array.FindIndex(_objects, o => string.Equals(o.TypePath, type, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<byte[]> SetObjectState(int i, string state, int value)
    {
        if (i < 0) return [];
        var before = _objects[i];
        _objects[i] = before.WithState(state, value);
        return InPlaceUpdates(i, before, _objects[i]);
    }

    private IEnumerable<byte[]> FarrowTick(double now)
    {
        if (_farrowStep == FarrowStep.Done || FarrowPlaces is not { } places) yield break;
        int farrow = ObjectOf(Poe2DesertedPost.Farrow), verisium = ObjectOf(Poe2DesertedPost.Verisium);
        if (farrow < 0 || _objects[farrow].AwaitsSummon) yield break;
        uint id = ServerObjectId(farrow);
        switch (_farrowStep)
        {
            case FarrowStep.Waiting:
                // A character that has the flag finds him at his point, and nothing left to do.
                if (_questFlags.Contains(Poe2DesertedPost.VerisiumComplete)) { _farrowStep = FarrowStep.Done; yield break; }
                _farrowWalk = new MonsterWalk(_objects[farrow].GridX, _objects[farrow].GridY, Poe2DesertedPost.FarrowSpeed);
                _farrowStep = FarrowStep.ToFirst;
                goto case FarrowStep.ToFirst;
            case FarrowStep.ToFirst:
                foreach (var m in Walked(places.First)) yield return m;
                if (_farrowWalk!.Walking) yield break;
                // "Buried knowledge...", then his second line, which the client holds back for 3 s, on the way to the well.
                foreach (var m in SetObjectState(farrow, "wild", 1)) yield return m;
                foreach (var m in SetObjectState(farrow, "wild", 2)) yield return m;
                _farrowStep = FarrowStep.ToSecond;
                yield break;
            case FarrowStep.ToSecond:
                foreach (var m in Walked(places.Second)) yield return m;
                if (_farrowWalk!.Walking) yield break;
                foreach (var m in SetObjectState(verisium, "activated", 2)) yield return m;
                (_farrowStep, _farrowNext) = (FarrowStep.Pulsing, now + 3 + Poe2DesertedPost.LineSeconds);
                yield break;
            case FarrowStep.Pulsing when now >= _farrowNext:
                foreach (var m in SetObjectState(verisium, "activated", 3)) yield return m;
                (_farrowStep, _farrowNext) = (FarrowStep.Falling, now + Poe2DesertedPost.ActivatedSeconds);
                yield break;
            case FarrowStep.Falling when now >= _farrowNext:
                // The Verisium goes (its serialisation_stop_flag) and the well splashes and is full. The well's state before the flag:
                // set by the flag it would be created again, full at once.
                if (verisium >= 0) yield return InstanceProtocolPoe2.RemoveObject(ServerObjectId(verisium));
                foreach (var m in SetObjectState(ObjectOf(Poe2DesertedPost.Well), "activated", 1)) yield return m;
                foreach (var m in SetQuestFlags([Poe2DesertedPost.VerisiumComplete])) yield return m;
                foreach (var m in SetObjectState(farrow, "wild", 3)) yield return m;
                (_farrowStep, _farrowNext) = (FarrowStep.Fallen, now + Poe2DesertedPost.LineSeconds);
                yield break;
            case FarrowStep.Fallen when now >= _farrowNext:
                foreach (var m in SetObjectState(farrow, "wild", 4)) yield return m;
                _farrowStep = FarrowStep.Done;
                yield break;
        }

        // His walk's moves up to a place, and his cell once he stands there.
        IEnumerable<byte[]> Walked((int X, int Y) to)
        {
            var walk = _farrowWalk!;
            if (walk.Cell(now) != to)
            {
                if (walk.Go(to, now) is { } order) yield return SendWalk(id, walk, order, now);
                yield break;
            }
            if (walk.Stop(now) is { } stop) yield return SendWalk(id, walk, stop, now);
            _objects[farrow] = _objects[farrow] with { GridX = to.X, GridY = to.Y };
        }
    }
}
