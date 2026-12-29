using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The walk to a clicked object or an enemy (PORTING-POE2.md, "The walk to a clicked object"). The client gets no path and sends no
// steps: its movement slot (0x142212f00) hands the action's target and range to the Pathfinding component (0x1421ff3d0),
// which starts the action at once when the range test holds (0x1421fec50) and else walks its own path search's way
// (0x1421ffb60, 0x1421c1fc0) until it does. The server walks the same way.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A walk over the ground: along its corners from Start on, at one speed.</summary>
    internal sealed record GroundWay(IReadOnlyList<(int X, int Y)> Corners, double Start, double Speed)
    {
        public (int X, int Y) From => Corners[0];
        public (int X, int Y) Stop => Corners[^1];
        public double Length { get; } = Corners.Zip(Corners.Skip(1), Apart).Sum();
        public double Arrive => Start + Length / Speed;
        /// <summary>Whether it ends where the range test holds. Without: the client drops the action at its end
        /// (0x14221f400 without "reached" → 0x142216c40) and plays nothing.</summary>
        public bool Reaches { get; init; } = true;
        public bool Walks => Stop != From;

        public (double X, double Y) At(double now)
        {
            double gone = Math.Max(0, (now - Start) * Speed);
            for (int i = 1; i < Corners.Count; i++)
            {
                double leg = Apart(Corners[i - 1], Corners[i]);
                if (gone < leg)
                    return (Corners[i - 1].X + (Corners[i].X - Corners[i - 1].X) * gone / leg, Corners[i - 1].Y + (Corners[i].Y - Corners[i - 1].Y) * gone / leg);
                gone -= leg;
            }
            return Stop;
        }

        public static double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
    }

    // A goal this far or farther is first pulled to PulledGoal cells on the straight line (0x1421ffbf3: 0x4840 squared cells).
    private const int FarGoal = 136, PulledGoal = 126;

    // The way from a cell to the first one on the client's path where its range test holds; without one, to the path's end.
    // Without the area's walk values: straight, up to closed ground.
    private GroundWay WayInto((int X, int Y) from, (int X, int Y) target, Func<(int X, int Y), bool> inRange, double now) =>
        WayInto(from, _ => target, (cell, _) => inRange(cell), now);

    // The same to a target that moves: the client asks its test every frame with the target's cell of that frame.
    private GroundWay WayInto((int X, int Y) from, Func<double, (int X, int Y)> targetAt, Func<(int X, int Y), (int X, int Y), bool> inRange, double now)
    {
        List<(int X, int Y)> corners = [from];
        double gone = 0;
        bool there = inRange(from, targetAt(now));
        // A pulled goal is reached outside the range; that the client then searches on from there is our reading.
        for (int leg = 0; !there && leg < 8; leg++)
        {
            var at = corners[^1];
            var target = targetAt(now + gone / _walkSpeed);
            double far = GroundWay.Apart(at, target);
            var goal = far < FarGoal ? target
                : (at.X + (int)((target.X - at.X) * PulledGoal / far), at.Y + (int)((target.Y - at.Y) * PulledGoal / far));
            foreach (var corner in (_walkArea is null ? [at, TraceRoll(at, goal, out _)] : PlayerPath(at, goal, BodiesNear(at, now))).Skip(1))
            {
                var start = corners[^1];
                double length = GroundWay.Apart(start, corner);
                int steps = (int)Math.Ceiling(length * 2);
                for (int i = 1; i <= steps && !there; i++)
                {
                    (int X, int Y) cell = ((int)Math.Round(start.X + (corner.X - start.X) * (double)i / steps), (int)Math.Round(start.Y + (corner.Y - start.Y) * (double)i / steps));
                    if (!inRange(cell, targetAt(now + (gone + length * i / steps) / _walkSpeed)) || _playerWalkable?.Invoke(cell.X, cell.Y) == false) continue;
                    there = true;
                    corners.Add(cell);
                }
                if (there) break;
                corners.Add(corner);
                gone += length;
            }
            if (corners[^1] == at || goal == target && targetAt(now + gone / _walkSpeed) == target) break;
        }
        return new(corners, now, _walkSpeed) { Reaches = there };
    }

    // The client's path for the player to a cell, his own first (0x1421c1fc0). The walk estimate's own obstacles (closed
    // quest gates, checkpoints) are walls here too, and it goes round the bodies.
    private IReadOnlyList<(int X, int Y)> PlayerPath((int X, int Y) from, (int X, int Y) goal, IReadOnlyList<Poe2Pathfinder.Body> bodies, int size = PlayerSize) =>
        Poe2HeldWay.Path(_walkArea!, _playerWalkable, from, goal, Outside(from, bodies, size), size: size).Waypoints;

    // Whether the client knows its player as one with a gamepad (InstanceSessionPoe2.Gamepad.cs), which interacts from farther away.
    private int InteractionMaximum(int objectSize, int distanceOverride) => _gamepad
        ? Poe2ClientReach.GamepadInteractionMaximum(objectSize) : Poe2ClientReach.InteractionMaximum(objectSize, distanceOverride);

    // Whether the interaction with an object starts from a cell: the client's range test with the interaction's range.
    private bool InInteractionRange((int X, int Y) from, (int X, int Y) target, int objectSize, int distanceOverride = 0) =>
        InRangeOf(from, target, objectSize, InteractionMaximum(objectSize, distanceOverride));

    private bool InRangeOf((int X, int Y) from, (int X, int Y) target, int objectSize, int maximum) =>
        Poe2ClientReach.InRange(from, target, 0, maximum,
            Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(objectSize), lineBlockedAt: LineBlockedAt);

    // The first closed cell of the client's line, null when it is clear. The line of sight of an attack and an interaction asks
    // the projectile grid (their line slot 0x141c1d470 gives 1, the layer).
    private (int X, int Y)? LineBlockedAt((int X, int Y) from, (int X, int Y) to) => LineBlockedAt(from, to, ShotOpen());

    // The same over the ground a player walks.
    private (int X, int Y)? WayBlockedAt((int X, int Y) from, (int X, int Y) to) => LineBlockedAt(from, to, _walkable);

    /// <summary>Whether monsters start an action only on a clear line, as the client has them do (0x1421fec50 asks for the line; with a closed one
    /// it walks the monster first and plays the action from there, aimed at where the player is then). Off without a projectile grid made by the
    /// client's rule: on the older one the server would walk a monster that stands and attacks there.</summary>
    public bool MonsterStartLine { get; init; }

    // The client's line test for the i-th monster's action at a target: an attack asks the projectile grid (0x141c1d3a0's layer 1), a table
    // charge and a drive-by one the walk grid, as wide as the actor (Poe2StartLine.OverGround). Touching
    // bodies need no line, and one closed within the target's own size is clear: both only for an action whose message names the target
    // object (its size slot 0x141c1d560 reads that object: 0x1421ff12c, 0x1421ff1ea). Without one the cell is the target and the line must be
    // open up to it, unless it is closed to walking itself (0x1421feeb0, the line slot 0x141c1d470).
    private bool StartLineClear(int i, (int X, int Y) at, (int X, int Y) target, Poe2ClientReach.Body body, bool charge = false, bool named = true)
    {
        if (MonsterStartLine && !charge && !named) return at == target || _walkable?.Invoke(target.X, target.Y) == false || LineBlockedAt(at, target) is null;
        if (!MonsterStartLine || at == target || (charge ? MonsterLands(i) : ShotOpen()) is not { } open) return true;
        double touch = body.TargetingSize + 1 + MonsterBody(i).Size;
        if (!charge && Distance(at, target) <= touch) return true;
        return (open(at.X, at.Y) ? LineBlockedAt(at, target, open) : at) is not { } closed || Distance(closed, target) <= body.TargetingSize;
    }

    // The next leg on the i-th monster's way to its target, up to the first cell from which that line is clear; null without one.
    private (int X, int Y)? StepToLine(int i, (int X, int Y) at, (int X, int Y) target, Func<(int X, int Y), bool> clear)
    {
        if ((MonsterLands(i) ?? _walkable) is not { } stands) return null;
        var ground = GroundOf(i, stands);
        foreach (var cell in GridPath.Route(ground, at, target, 1).Skip(1))
            if (clear(cell)) return ChaseStep(i, ground, at, cell, 0) is var leg && leg != at ? leg : null;
        return null;
    }

    private static (int X, int Y)? LineBlockedAt((int X, int Y) from, (int X, int Y) to, Func<int, int, bool>? ground)
    {
        if (ground is not { } open) return null;
        foreach (var cell in LineCells(from, to))
            if (!open(cell.X, cell.Y)) return cell;
        return null;
    }

    internal (int X, int Y) WayCell(GroundWay way, double now)
    {
        // Between two corners the straight way can touch the corner of a closed cell.
        for (double back = 0; back < 2; back += 0.25)
        {
            var (x, y) = way.At(now - back / way.Speed);
            (int X, int Y) cell = ((int)Math.Round(x), (int)Math.Round(y));
            if (_playerWalkable?.Invoke(cell.X, cell.Y) != false) return cell;
        }
        var (lastX, lastY) = way.At(now);
        return ((int)Math.Round(lastX), (int)Math.Round(lastY));
    }

    // The client starts the interaction only in range. The line test is left out here: an object set into a wall or a cliff
    // has no open line to it, and the client has walked as far as it can.
    private bool Reached(GroundWay way, (int X, int Y) target, int objectSize, int distanceOverride = 0) =>
        ReachedFrom(way.Stop, target, objectSize, distanceOverride);

    private bool ReachedFrom((int X, int Y) cell, (int X, int Y) target, int objectSize, int distanceOverride) =>
        Poe2ClientReach.InRange(cell, target, 0, InteractionMaximum(objectSize, distanceOverride),
            Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(objectSize), needsLineOfSight: false);

    // The last open cell the player was seen on.
    private (int X, int Y)? _openCell;

    private void NoteOpenGround(double now)
    {
        if (_playerWalkable is not { } open) return;
        var cell = Walk.Peek(now).Cell;
        if (cell != _openCell && open(cell.X, cell.Y)) _openCell = cell;
    }

    // The player put far from where he was: from closed ground there he goes to the open cell nearest to it, not back.
    internal void PlaceFar(int x, int y, double now)
    {
        (_roll, _backflip, _fall) = (null, null, null);   // a movement from where the player was goes no further
        Walk.Place(x, y, now);
        _openCell = _playerWalkable?.Invoke(x, y) == false ? null : (x, y);
    }

    // The client never walks onto closed ground, and finds no way from there: a player the server has on it is put back
    // (0x1dd) on the open cell he was last seen on, else on the nearest one, before his next use.
    private byte[]? ReturnToOpenGround(double now)
    {
        if (_playerWalkable is not { } open) return null;
        var at = Walk.Cell(now);
        if (open(at.X, at.Y)) return null;
        if ((_openCell is { } last && open(last.X, last.Y) ? last : NearestOpen(at, open)) is not { } cell) return null;
        EndPlayerActions(now);
        Walk.Place(cell.X, cell.Y, now);
        return InstanceMovementPoe2.Teleport(PlayerId, cell.X, cell.Y);
    }

    private const int NearestOpenCells = 100;

    private static (int X, int Y)? NearestOpen((int X, int Y) at, Func<int, int, bool> open)
    {
        ((int X, int Y) Cell, int Square)? best = null;
        for (int r = 1; r <= NearestOpenCells && !(best is { } found && found.Square <= r * r); r++)
            for (int d = -r; d <= r; d++)
                foreach (var (x, y) in ((int, int)[])[(d, -r), (d, r), (-r, d), (r, d)])
                    if (x * x + y * y < (best?.Square ?? int.MaxValue) && open(at.X + x, at.Y + y)) best = ((at.X + x, at.Y + y), x * x + y * y);
        return best?.Cell;
    }

    private void PlaceOn(GroundWay way, double now)
    {
        if (!way.Walks) return;
        var (x, y) = WayCell(way, now);
        Walk.Place(x, y, now);
    }

    // The walks to an object the player clicked, each up to where it has brought him by now: a move or another click ends it.
    internal void EndObjectWalks(double now)
    {
        CancelPickup(now);
        CancelTalk(now);
        CancelMounting(now);
        CancelChestAction(now);
        CancelPortalWalk(now);
        _exitWalk = null;
        _clickedExit = null;
    }

    // ---- an exit's label clicked ----

    /// <summary>AreaTransition.ot's Positioned object_size; its InteractionAction sets no distance.</summary>
    public const int ExitObjectSize = 5;

    // Started: the 0x1c8 the client walks by. Another action of the player's ends the walk (NotePlayerActions).
    private sealed record PendingExit(int Exit, GroundWay Way, byte[] Started);

    private PendingExit? _exitWalk;

    private int? ExitIndex(uint objectId)
    {
        long i = (long)objectId - ExitId(0);
        return i >= 0 && i < _exits.Count && CaravanStopTaken is null && _exits[(int)i] is { Lift: null } exit && exit.Open(_questFlags, _openers) ? (int)i : null;
    }

    // The label's click (C→S 0x1a5 with the interaction and the exit): echoed, so that the client walks into range, where the
    // exit is taken.
    private IReadOnlyList<byte[]> BeginExitWalk(int exit, UseSkillPoe2 use, double now)
    {
        CancelAttack(now);
        EndObjectWalks(now);
        (_approach, _held) = (null, null);
        var e = _exits[exit];
        var from = Walk.Cell(now);
        var started = StartPlayerAction(from.X, from.Y, e.GridX, e.GridY, use.SkillId, use.Flags, ExitId(exit));
        var way = WayInto(from, (e.GridX, e.GridY), cell => InInteractionRange(cell, (e.GridX, e.GridY), ExitObjectSize), now);
        // Label interactions use this path, not ClickMove. A long approach can stall on a wall
        // before reaching the lobby door. Only substitute a complete, collision-checked route.
        if (!way.Reaches && TrialRoutesOn && _walkArea is not null && e.InAreaTarget is null &&
            _area?.Id is Foyer or Poe2ChaosTrial.Airlock)
        {
            var target = ExitTrigger(e);
            var path = TrialEntrancePath(from, target, [], BodiesNear(from, now));
            if (path.Count > 0)
                way = new GroundWay([from, .. path], now, _walkSpeed)
                {
                    Reaches = InInteractionRange(path[^1], (e.GridX, e.GridY), ExitObjectSize)
                };
        }
        _exitWalk = new(exit, way, started);
        return [started];
    }

    // Null: no exit is reached, or it is locked.
    private IReadOnlyList<byte[]>? ExitWalkTick(double now)
    {
        if (_clickedExit is int clicked) return ClickedExitTick(clicked, now);
        if (_exitWalk is not { } walk) return null;
        if (_playerLife <= 0 || PlayerStunBlocks(now))
        {
            _exitWalk = null;
            return null;
        }
        PlaceOn(walk.Way, now);
        if (now < walk.Way.Arrive) return null;
        var exit = _exits[walk.Exit];
        var (tx, ty) = ExitTrigger(exit);
        var stop = walk.Way.Stop;
        bool near = Reached(walk.Way, (exit.GridX, exit.GridY), ExitObjectSize)
            || Math.Abs(tx - stop.X) <= ExitReach && Math.Abs(ty - stop.Y) <= ExitReach;
        // Still set while it is taken: the client's walk is stopped before it is put elsewhere (EndActionsForTeleport).
        var taken = near ? TakeExit(exit, now) : null;
        _exitWalk = null;
        return taken;
    }

    // The walk of a move click on an exit (UseOnExit): taken within reach of the exit's position, given up where the walk ends short.
    private IReadOnlyList<byte[]>? ClickedExitTick(int i, double now)
    {
        if (_playerLife <= 0) _clickedExit = null;
        if (_clickedExit is null || PlayerStunBlocks(now)) return null;
        var (at, to) = (Walk.Cell(now), ExitTrigger(_exits[i]));
        if (Math.Max(Math.Abs(at.X - to.X), Math.Abs(at.Y - to.Y)) > ExitReach)
        {
            if (_clickPath is null) _clickedExit = null;
            return null;
        }
        _clickedExit = null;
        return TakeExit(_exits[i], now);
    }
}
