using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The walk contract (PORTING-POE2.md, "The held walk as a contract"): while a direction is held a client with
/// scripts/re/poe2/patch_walk_record.py repeats C→S 0x63 in every frame, with its own cell, and once more right before each
/// skill use. The server runs no walk of its own then. It takes a record whole or not at all, and answers none: an echo would
/// bend the client's way.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>On unless env Game_POE2_WALK_RECORDS is "0". It begins once a client has repeated a held direction several times
    /// running (<see cref="World.DirectionWalk.ByRecords"/>); for every other client, and whenever the repeats of a held direction stay away
    /// (<see cref="World.DirectionWalk.RecordsSilentAfter"/>), the server walks her itself.</summary>
    public bool WalkRecords { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WALK_RECORDS") != "0";

    /// <summary>One record: the cell it names, the server's cell before it, how far it may be from that, and what became of it.
    /// <paramref name="Locked"/> is the Stopwatch time at which the session took it up.</summary>
    public readonly record struct WalkRecord((int X, int Y) Cell, (int X, int Y) Before, double Gap, double Allowed, WalkRecordResult Result, long Locked);

    /// <summary>Held: an action of the player's holds or moves her, and the server's own course of it counts.</summary>
    public enum WalkRecordResult { Taken, Held, Wall, Far }

    public Action<WalkRecord>? WalkRecordSeen { get; set; }
    public int WalkRecordsTaken { get; private set; }
    public int WalkRecordsRefused { get; private set; }

    // A cell names a place to half a cell on each axis, so two cells are up to a cell's diagonal further apart than the places.
    private static readonly double RecordRounding = Math.Sqrt(2);

    private (int Dx, int Dy) _recordWay;
    private double _recordAt = double.NegativeInfinity, _recordSeenAt = double.NegativeInfinity, _recordSpeed, _recordSpare;     // taken; seen, taken or not
    private double? _refusedSince;

    /// <summary>Whether the walk goes on for a frame after a stop (env <c>Game_POE2_STOP_WALKS_ON</c>; on unless "0"):
    /// <see cref="World.DirectionWalk.StopOnTheBeat"/>. Not while the client's own records lead it.</summary>
    public static bool StopWalksOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STOP_WALKS_ON") != "0";

    // The stop is the one message whose cell is not where she ends up. It names the cell of the client's last update, and the client walks on
    // until it runs the frame with the answer. No message tells of that way: a shot after it carries its target alone, and she stands there
    // until the next key. So the server goes it, at the pace of her last records: for as long as they had named that cell, and for one server
    // frame. That is an estimate, checked against the client's own cells (2026-12-27, PORTING-POE2.md). The answer keeps the cell she named.
    private const double StopPaceOver = 0.3, StopPaceLeast = 0.1, StopCellAge = 0.15;
    private readonly List<(double At, (int X, int Y) Cell)> _recordTrail = [];   // of the direction in force: when its records first named a cell, from the one named StopPaceOver ago on

    private void WalkOnToTheStop((int X, int Y) cell, double now)
    {
        // An action's own way, or one refused: she is not where her records led.
        if (!WalkRecords || !Walk.LedByRecords(now) || now < Walk.PausedUntil || now < _ownWay.Until || RollKeepsMove(now) || _slamTravel is not null || Walk.Cell(now) != cell) return;
        if (_recordTrail is not [var first, ..]) return;
        double from = Math.Max(first.At, now - StopPaceOver);
        if (now - from < StopPaceLeast) return;
        double since = now - _recordTrail[^1].At;
        if (_recordTrail[^1].Cell != cell) since = 0;
        if (since > StopCellAge) return;            // something holds her there
        double pace = Math.Min(Distance(first.Cell, cell) / (now - from), Walk.Speed);
        Walk.GoOn(_recordWay.Dx, _recordWay.Dy, pace * (since + FrameMs / 1000.0), now);
    }

    // When a client is taken for the patched one. That one repeated its direction 0.1 to 19.8 ms after the last time (85,838 repeats of ours); the
    // official one did so once in 5,717 directions, 758 ms after it, with a skill use between (recorded there, 28 Dec, 1.0.1), and a client that names
    // its cell but has no record patch never in 10,047. So: three running within 0.3 s, with a cell, and no stop, turn or use between. Both
    // numbers are ours: far from the one repeat at 758 ms, and wide enough for a client that draws 15 frames a second.
    private const double RepeatsWithin = 0.3;
    private const int RepeatsToTrust = 3;
    private readonly Queue<double> _directionsAt = [];      // the last messages of the direction in force, with a cell

    private bool RepeatsAsThePatchedClient(double now)
    {
        _directionsAt.Enqueue(now);
        while (_directionsAt.Count > RepeatsToTrust + 1) _directionsAt.Dequeue();
        return _directionsAt.Count > RepeatsToTrust && now - _directionsAt.Peek() <= RepeatsWithin;
    }

    // A repeat of the direction already walked. Everything a new direction does (ending an action, the echo) stays out.
    private bool ReadWalkRecord(ReadOnlySpan<byte> message, double now)
    {
        if (!WalkRecords) return false;
        if (InstanceMovementPoe2.ReadDirectionMove(message, out _) is not { IsStop: false } move)
        {
            if (message.Length > 1 && (message[0] << 8 | message[1]) == InstanceSkillsPoe2.UseSkillId) _directionsAt.Clear();
            return false;
        }
        if (move is { X: 0, Y: 0 } || (move.Dx, move.Dy) != _recordWay || _clickPath is not null || _clickHeld) return false;
        bool acts = now < Walk.PausedUntil || RollKeepsMove(now) || _slamTravel is not null;
        // Something put her down standing (a teleport): the key is still held, so the repeat starts the walk as a new direction does.
        if (!Walk.Walking && !acts) return false;
        // Not known for the patched one yet: a repeat is what it is for every client, a direction pressed.
        if (!Walk.ByRecords && !RepeatsAsThePatchedClient(now)) return false;
        Walk.Cell(now);
        Walk.ByRecords = true;
        Walk.RecordSeen(now);
        _recordSeenAt = now;
        if (acts)
        {
            if (TakeFallRecord((move.X, move.Y), now)) return true;
            if (HasLeftTheAction((move.X, move.Y), now))
            {
                PrepareMove(move.Dx, move.Dy, now, left: true);
                TakeWalkRecord(move.X, move.Y, now);
                return true;
            }
            if (_roll is null && _slamTravel is null && !PlayerStunBlocks(now) && OnOwnWay((move.X, move.Y), now))
            {
                TakeWalkRecord(move.X, move.Y, now);
                return true;
            }
            var here = Walk.Cell(now);
            RollAsTheClient((move.X, move.Y), now);
            WalkRecordSeen?.Invoke(new((move.X, move.Y), here, Distance(here, (move.X, move.Y)), 0, WalkRecordResult.Held, System.Diagnostics.Stopwatch.GetTimestamp()));
        }
        else TakeWalkRecord(move.X, move.Y, now);
        return true;
    }

    // The client's cells while an action holds the player here, over the last LeftOver seconds.
    private readonly List<(double At, (int X, int Y) Cell)> _heldCells = [];
    private const double LeftOver = 0.08, LeftPace = 0.6, LeftBy = 2.5, LeftAngle = 0.3;

    // Whether the client walks although an action holds the player here: then its action is over, and so is this one. The server cannot always
    // know: the client compares directions its echoes have bent by up to 15 degrees, a key on the edge of the lock window falls on either
    // side of it, and Sunder's end lets him go up to 0.1 s early (all seen on 2026-12-27, up to 17 cells apart). He walks when he goes on
    // along the way held at a walk's pace, away from where the action may still take him; and only where a key may have ended it: about
    // at a right angle to its start or more, or with its lock window over. The measures are ours.
    private bool HasLeftTheAction((int X, int Y) client, double now)
    {
        _heldCells.RemoveAll(c => now - c.At > LeftOver * 1.5 || c.At > now);
        _heldCells.Add((now, client));
        if (now >= Walk.PausedUntil || _roll is not null || _slamTravel is not null || _backflip is { OfClip: false } || !Walk.Walking || _playerLife <= 0
            || PlayerStunBlocks(now) || WalksUp(now) || !PlayerActionInProgress(now)) return false;
        var (dx, dy) = Walk.Direction;
        // Its cells change some 30 times a second, with several records to each. Two new ones in turn, each further along the key than the last:
        // a single one, late or far off, says nothing.
        double Along((int X, int Y) cell) => cell.X * dx + cell.Y * dy;
        int further = 0, first = _heldCells.Count - 1;
        for (; first > 0 && Along(_heldCells[first - 1].Cell) <= Along(_heldCells[first].Cell); first--)
            if (_heldCells[first - 1].Cell != _heldCells[first].Cell) further++;
        double over = now - _heldCells[first].At;
        if (further < 2 || over < LeftOver / 2 || Along(client) - Along(_heldCells[first].Cell) < LeftPace * Walk.Speed * over) return false;
        // Off the action's own way: beside it, beyond its end, or on it but no longer forward, which the action never goes: of 17 of Sunder's uses
        // filmed on 2026-12-27 two still struck on the server while the client walked back along the glide.
        var at = now < _ownWay.Until ? _ownWay.To : Walk.Cell(now);
        if (!(now < _ownWay.Until && (!OnOwnWay(client, now) || NoFurtherOnIt(_heldCells[first].Cell, client))) && Along(client) - Math.Max(Along(at), now < _ownWay.Until ? Along(_ownWay.From) : Along(at)) < LeftBy) return false;
        return WithTheAction(dx, dy) <= LeftAngle || NeverBegan(dx, dy, now) || _playerAction is { } a && ActionLocks(a) is [.., var window] && now - a.Start > window.To;
    }

    // The client can take a use and drop it unplayed: its walk then goes on under the very key held at the start, which the angle to that key
    // cannot tell. Seen on 2026-12-27: a Sunder used 0.15 s into a walk was accepted (0x14220f290) and never became the current action; the
    // server held her records for 0.33 s, 16 cells, and struck from a place she had left. Which test of the queue pass (0x142210f50) drops it
    // is not known. An action moves him along its own way alone, so one who walks on away from it plays none. A client that only starts late walks
    // on as well (0.1 s, seen after the server had stood still for 91 ms), hence the wait, which is ours.
    private const double BeginsWithin = 0.15;

    private bool NeverBegan(double dx, double dy, double now)
    {
        if (_playerAction is not { } a || now - a.Start < BeginsWithin || _heldAtStart == default || _heldAtStart.X * dx + _heldAtStart.Y * dy <= 0) return false;
        bool Away(double x, double y) => dx * x + dy * y <= LeftAngle * Math.Sqrt((dx * dx + dy * dy) * (x * x + y * y));
        return Away(_actionFacing.X, _actionFacing.Y) && (now >= _ownWay.Until || Away(_ownWay.To.X - _ownWay.From.X, _ownWay.To.Y - _ownWay.From.Y));
    }

    // A way the player's own action takes him, while it does: Shroud's dash, a slam's step, the glide of Sunder's clip. The client makes it by
    // itself, and where on it he is, is the client's to say. Seen on 2026-12-27: the dash stood at bodies for 0.2 s and made the whole way in
    // the last 75 ms; it goes a searched way round what stands between, up to 1.1 times the straight one (0x14203894d); of 470 slams' steps some
    // ended short, came late, or were made on one side only when the key was about at a right angle to the aim. How long after the dash's end
    // records may still be of it, and how long without one means that the key is up, are ours; so is the 1.1 for the other ways, and that he may end up to two cells beyond the server's end of it (OwnWaySlack, there and back).
    private const double OwnWaySlack = 4, DashDetour = 1.1, DashSettles = 0.15, DashRecordGap = 0.05;
    private ((int X, int Y) From, (int X, int Y) To, double Until, double Slack) _ownWay = (default, default, double.NegativeInfinity, 0);

    private bool NoFurtherOnIt((int X, int Y) before, (int X, int Y) cell)
    {
        var (from, to) = (_ownWay.From, _ownWay.To);
        return from != to && (cell.X - before.X) * (to.X - from.X) + (cell.Y - before.Y) * (to.Y - from.Y) <= 0;
    }

    private bool OnOwnWay((int X, int Y) cell, double now) => now < _ownWay.Until
        && Distance(_ownWay.From, cell) + Distance(cell, _ownWay.To) <= DashDetour * Distance(_ownWay.From, _ownWay.To) + 2 * RecordRounding + _ownWay.Slack;

    // The cells of the records taken, one after the other, and how long her way to each was at least. A cell is a square somewhere in which she
    // was, so the steps from cell to cell add up to more than she walked: 2 cells for 1.41 at 45 degrees when the axes change one after the
    // other. Added up, they refused up to four records in ten at exactly her speed (simulated, 144 a second). What she walked for certain is the
    // way between the nearest points of two squares, on top of the way to the earlier one, and of all earlier cells the one that proves the
    // longest way counts. That is never more than she walked, and at most a cell's diagonal less on any straight way however long; a turn costs up to that much again. How many cells are
    // kept is ours: on a straight way that many cells long the diagonal lost is about a hundredth.
    private const int RecordCells = 128;
    private readonly List<((int X, int Y) Cell, double Way)> _recordCells = [];

    // How much longer her way is for certain with this cell than up to the last one.
    private double WayOn((int X, int Y) before, (int X, int Y) cell)
    {
        // Something else put her where she is (a teleport, a roll, a push, the way after a stop): her way begins there.
        if (_recordCells is not [.., var last] || last.Cell != before)
        {
            _recordCells.Clear();
            _recordCells.Add((before, 0));
            last = _recordCells[0];
        }
        double way = last.Way;
        foreach (var (earlier, there) in _recordCells)
        {
            double dx = Math.Max(0, Math.Abs(cell.X - earlier.X) - 1), dy = Math.Max(0, Math.Abs(cell.Y - earlier.Y) - 1);
            way = Math.Max(way, there + Math.Sqrt(dx * dx + dy * dy));
        }
        return way - last.Way;
    }

    // The way since the last record taken (WayOn) may be as long as the speed allows for the time since then, so a refusal does not
    // lock her out. From a refusal on it grows at twice the speed: she walks away from the server's cell at her speed all the
    // while, and at that rate alone the gap would never close. What she did not use of it carries over, up to ClientTrailSeconds of walking: records that waited behind
    // one another arrive closer together than they were sent. Used beyond it, up to a cell's rounding, it carries over as well and is made up for
    // by later records; otherwise a client twice as fast would pass.
    private void TakeWalkRecord(int x, int y, double now)
    {
        long locked = System.Diagnostics.Stopwatch.GetTimestamp();
        var before = Walk.Cell(now);
        double speed = Math.Max(Walk.Speed, _recordSpeed), gap = Distance(before, (x, y));
        double way = WayOn(before, (x, y)), allowed = _recordSpare + speed * (now - _recordAt + (now - _refusedSince ?? 0));
        if (OnOwnWay((x, y), now)) allowed = Math.Max(allowed, way);
        var result = _playerWalkable?.Invoke(x, y) == false ? WalkRecordResult.Wall
            : way > allowed + RecordRounding ? WalkRecordResult.Far : WalkRecordResult.Taken;
        if (result == WalkRecordResult.Taken)
        {
            if (before != (x, y)) _recordCells.Add(((x, y), _recordCells[^1].Way + way));
            if (_recordCells.Count > RecordCells) _recordCells.RemoveAt(0);
            Walk.SetCell(x, y, now);
            if (_recordTrail is not [.., var last] || last.Cell != (x, y)) _recordTrail.Add((now, (x, y)));
            Walk.StandsByRecords = now - _recordTrail[^1].At > StopCellAge;
            while (_recordTrail.Count > 1 && now - _recordTrail[1].At >= StopPaceOver) _recordTrail.RemoveAt(0);
            _recordSpare = Math.Min(speed * ClientTrailSeconds, allowed - way);
            (_recordAt, _recordSpeed) = (now, Walk.Speed);
            if (_backflip is { Followed: false } own && (own.Dash || own.OfClip)) _backflip = own with { Followed = true };
            _refusedSince = null;
            WalkRecordsTaken++;
        }
        else
        {
            _refusedSince ??= now;
            WalkRecordsRefused++;
        }
        WalkRecordSeen?.Invoke(new((x, y), before, gap, allowed + RecordRounding + gap - way, result, locked));
    }
}
