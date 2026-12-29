using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

// A server-side expedition over the generated room markers. No client completion message
// or room index is trusted. The encounter lives for one visit, like the guardian roster.
public sealed partial class InstanceSessionPoe2
{
    public IReadOnlyList<Poe2TrialRoom> TrialRooms { get; init; } = [];
    public Cell? TrialBossEntry { get; init; }
    private int _roomIndex = -1, _roomGoal;
    private double _roomDeadline, _nextGuards;
    private int _trialRoomSummoned;
    private int[][] _roomEnemies = [];
    private bool SekhemasApproaching => _roomIndex >= 0;
    private bool IsRoomEnemy(int i) => Poe2TrialRoom.IsGuard(_monsters[i].Placement);
    private Poe2TrialRoom CurrentRoom => TrialRooms[_roomIndex];
    private int[] CurrentGuards => _roomEnemies[_roomIndex];

    /// <summary>Why a floor of the Trial of the Sekhemas could not be played: the run ends at its first room.</summary>
    public Action<string>? TrialLog { get; set; }

    private bool PrepareTrialRooms()
    {
        bool Refused(string why) { TrialLog?.Invoke($"{_area?.Id} REFUSED, the run ends: {why}"); return false; }
        bool Accessible(Cell point) => _playerWalkable?.Invoke(point.X, point.Y) != false;
        if (TrialBossEntry is not { } boss || !Accessible(boss)) return Refused($"the guardian's room, its entry {TrialBossEntry} is closed ground");
        if (TrialRooms.Count != 7 ||
            !TrialRooms.Select(r => r.Kind).SequenceEqual(["endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual"]))
            return Refused($"its rooms are {string.Join(", ", TrialRooms.Select(r => r.Kind))}");
        var groups = new int[TrialRooms.Count][];
        for (int room = 0; room < TrialRooms.Count; room++)
        {
            var r = TrialRooms[room];
            var cells = r.Guards;
            if (r.Objectives.Count < 2 || cells.Count == 0) return Refused($"room {room + 1} ({r.Kind}) has {r.Objectives.Count} objectives and {cells.Count} guards");
            if (r.Objectives.Prepend(r.Entry).Concat(cells).Where(c => !Accessible(c)).Distinct().ToList() is { Count: > 0 } shut)
                return Refused($"room {room + 1} ({r.Kind}), closed ground at {string.Join(" ", shut)}; entry {r.Entry}");
            groups[room] = new int[cells.Count];
            for (int j = 0; j < cells.Count; j++)
            {
                string slot = Poe2TrialRoom.Slot(room, j);
                var matches = Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k].Placement == slot).ToArray();
                if (matches is not [var k] || !_dormant[k] || _monsters[k].Object.Life == 0) return Refused($"room {room + 1} ({r.Kind}), {matches.Length} guards for its place {j} at {cells[j]}, or one that does not wait");
                var obj = _monsters[k].Object;
                if ((obj.GridX, obj.GridY) != cells[j]) return Refused($"room {room + 1} ({r.Kind}), its guard {j} is at ({obj.GridX}, {obj.GridY}), not at {cells[j]}");
                groups[room][j] = k;
            }
        }
        _roomEnemies = groups;
        _roomIndex = 0;
        _trialPath = null;
        TrialRoomsCleared = 0;
        return true;
    }

    private IReadOnlyList<byte[]> StartTrialRoom(double now)
    {
        if (!SekhemasApproaching) return [];
        _roomGoal = _trialRoomSummoned = 0;
        if (_roomIndex == 0 && TrialRooms[0].RouteSeed is uint seed && _trialPath is null)
            _trialPath = NewTrialPath(seed);
        ResetTrialTrap();
        _roomDeadline = CurrentRoom.Kind == "reach" ? now + 35 : 0;
        if (CurrentRoom.Kind is "endure" or "lair")
            return _trialPath is { } path && TrialRoomsCleared == 0
                ? [InstanceShopPoe2.ChatLine($"Local route seed {path.Seed}. /trial route previews the next rooms."), RoomHint(now)]
                : [RoomHint(now)];
        return [.. WakeRoomGuards(now), RoomHint(now)];
    }

    private IEnumerable<byte[]> WakeRoomGuards(double now)
    {
        int count = CurrentRoom.Kind == "endure" ? 3 : CurrentGuards.Length;
        _nextGuards = now + 8;
        while (count-- > 0 && _trialRoomSummoned < CurrentGuards.Length)
        {
            int k = CurrentGuards[_trialRoomSummoned++];
            var o = _monsters[k].Object;
            foreach (var message in WakeDormant(k, (o.GridX, o.GridY), now, emerge: false)) yield return message;
        }
    }

    private Cell RoomTarget(double now)
    {
        var room = CurrentRoom;
        if (room.Kind == "endure") return room.Objectives[1];
        if (room.Kind == "ritual" || room.Kind == "lair" && _roomGoal != 0)
        {
            int guard = CurrentGuards.FirstOrDefault(MonsterAlive, -1);
            return guard < 0 ? Walk.Cell(now) : _monsterStates[guard].Walk.Cell(now);
        }
        return room.Objectives[_roomGoal];
    }

    private byte[] RoomHint(double now)
    {
        var room = CurrentRoom;
        int left = (int)Math.Max(0, Math.Ceiling(_roomDeadline - now - (room.Kind == "endure" ? TimerCredit() : 0)));
        string action = room.Kind switch
        {
            "endure" when _roomGoal == 0 => "Reach the timer lever",
            "endure" => $"Survive {left}s. Rare kills shorten the timer",
            "reach" => $"Crystal {_roomGoal + 1}/{room.Objectives.Count}, {left}s left",
            "gauntlet" => _roomGoal + 1 == room.Objectives.Count ? "Reach the goal" : $"Lever {_roomGoal + 1}/{room.Objectives.Count - 1}",
            "lair" when _roomGoal == 0 => "Reach the chalice",
            _ => $"Defeat the remaining {CurrentGuards.Count(MonsterAlive)} guards"
        };
        return InstanceShopPoe2.ChatLine($"Sekhemas {TrialRoomsCleared + 1}/8. {action} at {RoomTarget(now)}. /trial next or /trial status");
    }

    // A convenience click toward the next objective. Never move the character directly or grant progress.
    private IReadOnlyList<byte[]> WalkToTrialGoal(double now)
    {
        var target = RoomTarget(now);
        if (_playerWalkable is { } walk)
        {
            var route = GridPath.Route(walk, Walk.Cell(now), target, 0, maxNodes: 60000);
            if (route.Count == 0) return [RoomHint(now)];
            target = route[Math.Min(route.Count - 1, 72)];
        }
        return ClickMove(target.X, target.Y, now, absoluteCell: true);
    }

    private int TimerCredit() => 3 * CurrentGuards.Take(_trialRoomSummoned).Count(i =>
        _monsters[i].Object.Rarity == MonsterRarity.Rare && _monsterLife[i] == 0 && !_dormant[i]);

    private IReadOnlyList<byte[]> TickTrialRooms(double now)
    {
        if (!TrialRoomActive) return FailTrialRoute();
        if (TrialRoomResting) return [];
        if (_trialPath is not null && TickTrialTrap(now) is { Count: > 0 } trap)
        {
            if (!SekhemasApproaching || !TrialRoomActive) return trap;
            return [.. trap, .. TickRoomObjective(now)];
        }
        return TickRoomObjective(now);
    }

    private IReadOnlyList<byte[]> TickRoomObjective(double now)
    {
        var room = CurrentRoom;
        bool Near(Cell p) => Distance(Walk.Cell(now), p) <= 7;
        switch (room.Kind)
        {
            case "endure":
                if (_roomGoal == 0)
                {
                    if (!Near(room.Objectives[1])) return [];
                    _roomGoal = 1;
                    _roomDeadline = now + 30;
                    return [.. WakeRoomGuards(now), RoomHint(now)];
                }
                if (now + TimerCredit() < _roomDeadline)
                    return now >= _nextGuards && _trialRoomSummoned < CurrentGuards.Length ? [.. WakeRoomGuards(now)] : [];
                break;
            case "lair":
                if (_roomGoal == 0)
                {
                    if (!Near(room.Centre)) return [];
                    _roomGoal++;
                    return [.. WakeRoomGuards(now), RoomHint(now)];
                }
                goto case "ritual";
            case "ritual":
                if (CurrentGuards.Any(MonsterAlive)) return [];
                break;
            case "reach":
            case "gauntlet":
                if (room.Kind == "reach" && now > _roomDeadline) return SekhemasFailed("Crystal timer expired.");
                if (!Near(room.Objectives[_roomGoal])) return [];
                if (room.Kind == "reach") _roomDeadline += 15;
                if (++_roomGoal < room.Objectives.Count) return [RoomHint(now)];
                break;
            default: return FailTrialRoute();
        }

        var sent = RetireTrialGuards(now);
        sent.AddRange(CompleteSekhemasRoom());
        if (!SekhemasApproaching || _sekhemas is not { Honour: > 0 }) return sent;
        TrialRoomsCleared++;
        if (_trialPath is { } path) path.Resting = true;
        sent.AddRange(SettleSekhemasRoom(_roomIndex, room.Kind));
        if (!SekhemasApproaching || _sekhemas is not { Honour: > 0 }) return sent;
        if (TrialRoomResting) sent.AddRange(TrialPathPreview());
        else sent.AddRange(TravelToTrialRoom(_roomIndex + 1, now));
        return sent;
    }

    private IReadOnlyList<byte[]> TravelToTrialRoom(int index, double now)
    {
        var sent = new List<byte[]>();
        if (index == TrialRooms.Count)
        {
            _roomIndex = -1;
            sent.AddRange(TakeInAreaTransition(TrialBossEntry!.Value, now));
            sent.AddRange(BeginSekhemasGuardianRoom(now));
        }
        else
        {
            _roomIndex = index;
            sent.AddRange(TakeInAreaTransition(CurrentRoom.Entry, now));
            sent.AddRange(StartTrialRoom(now));
        }
        return sent;
    }

    private List<byte[]> RetireTrialGuards(double now)
    {
        var sent = new List<byte[]>();
        if (!SekhemasApproaching || _roomIndex >= _roomEnemies.Length) return sent;
        foreach (int k in CurrentGuards.Where(MonsterAlive))
        {
            _dormant[k] = true;
            _monsterLife[k] = 0;
            _usedCorpses.Add(k);
            _monsterStates[k].Walk.Stop(now);
            sent.Add(RemoveWorldObject(MonsterId(k)));
        }
        return sent;
    }
}
