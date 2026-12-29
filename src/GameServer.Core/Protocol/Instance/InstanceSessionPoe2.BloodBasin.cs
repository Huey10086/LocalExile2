using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The scene of the Blood Basin (<see cref="Poe2BloodBasin"/>).</summary>
public sealed partial class InstanceSessionPoe2
{
    private bool _basinUsed;

    private IEnumerable<byte[]> ChangeBasin(Func<ServerObjectPoe2, ServerObjectPoe2> change, string type = Poe2BloodBasin.Basin)
    {
        if (ObjectOf(type) is not (>= 0 and var i)) yield break;
        var before = _objects[i];
        _objects[i] = change(before);
        foreach (var m in InPlaceUpdates(i, before, _objects[i])) yield return m;
    }

    private IEnumerable<byte[]> BloodBasinTick(double now)
    {
        if (!Poe2BloodBasin.Enabled || _playerLife <= 0 || ObjectOf(Poe2BloodBasin.Basin) is not (>= 0 and var i) || _objects[i].State("landmark_found") != 0
            || Distance(Walk.Cell(now), (_objects[i].GridX, _objects[i].GridY)) > Poe2BloodBasin.SeenWithin) yield break;
        foreach (var m in ChangeBasin(Poe2BloodBasin.Found)) yield return m;
        foreach (var m in SetQuestFlags(Poe2BloodBasin.Seen)) yield return m;
    }

    private IEnumerable<byte[]> UseBloodBasin(double now)
    {
        int acolyte = DormantOf(Poe2BloodBasin.Acolyte).DefaultIfEmpty(-1).First();
        if (_basinUsed || acolyte < 0 || HadQuestItem(Poe2BloodBasin.Hammer)) return [];
        _basinUsed = true;
        Schedule(now + Poe2BloodBasin.Drains, _ => Drains());
        Schedule(now + Poe2BloodBasin.Opens, _ => Opens());
        Schedule(now + Poe2BloodBasin.Comes, t => Comes(acolyte, Poe2BloodBasin.Acts - Poe2BloodBasin.Comes, t));
        return [];

        IEnumerable<byte[]> Drains()
        {
            foreach (var m in ChangeBasin(o => Poe2BloodBasin.Drained(o, 1))) yield return m;
            foreach (var m in SetQuestFlags(Poe2BloodBasin.Used)) yield return m;
        }

        IEnumerable<byte[]> Opens()
        {
            if (ObjectOf(Poe2BloodBasin.Coffin) is >= 0 and var coffin)
                yield return InstanceNpcsPoe2.TextAudio(ServerObjectId(coffin), Poe2BloodBasin.Speaker, Poe2BloodBasin.Woken);
            foreach (var m in ChangeBasin(o => o.WithState("activated", 1), Poe2BloodBasin.Coffin)) yield return m;
            foreach (var m in ChangeBasin(o => o.WithState("drained", 2))) yield return m;
        }
    }

    // A monster kept back stands at its place, and does nothing for these seconds (waking it frees it, so the wait comes after). One that waits in a
    // stance leaves it at once: recorded once (28 Dec 2026, 1.0.1), the acolyte's CTS1BossFightStart ran from her creation, 0.70 s of the 0.73; ours
    // played it when she began to walk and broke that off.
    private IEnumerable<byte[]> Comes(int k, double idle, double now)
    {
        var o = _monsters[k].Object;
        var place = StandingCell(k, (o.GridX, o.GridY), now);
        // Recorded once (the same day): the pig was created in its WalkEmergeExplodingPig, with no 0x1c8, from 41 cells away (walk_emerge_distance) to its place.
        var walksIn = _monsters[k].ComesWith is { } own ? BornActing(k, place, own, ActingPoe2.RunRow, walked: 0, speed: (float)PigClipSpeed) : null;
        foreach (var m in WakeDormant(k, place, now, acting: walksIn)) yield return m;
        if (_monsters[k].ComesWith is { } skill && walksIn is null && MonsterCell(k, now) is var at)
            yield return InstanceSkillsPoe2.ActionStarted(MonsterId(k), at.X, at.Y, at.X, at.Y, skill, MonsterActionFlags);
        if (LeavesItsWait(k) && StandsInItsStance(k)) foreach (var m in PlayBasicAction(k, "ChangeToStance1", now, 0)) yield return m;
        BossBusy(k, now + idle);
    }

    // Her death: the basin is done and the journal goes on. The hammer falls with her other drops, on the same cell.
    private IEnumerable<byte[]> AcolyteDefeated(string variety, List<Item> drops)
    {
        if (!Poe2BloodBasin.Enabled || !string.Equals(variety, Poe2BloodBasin.Acolyte, StringComparison.OrdinalIgnoreCase)) yield break;
        if (!HadQuestItem(Poe2BloodBasin.Hammer) && _itemTypes.TryGetValue(Poe2BloodBasin.Hammer, out var hammer)) drops.Add(Poe2Items.Create(hammer, 1));
        foreach (var m in ChangeBasin(o => o.WithState("complete", 1))) yield return m;
        foreach (var m in SetQuestFlags(Poe2BloodBasin.Killed)) yield return m;
    }
}
