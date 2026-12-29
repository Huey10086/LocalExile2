using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Keeping the server's monster estimates on what the client animates (PORTING-POE2.md, wave 85 and "Monster bodies on
/// the client"). The client walks a monster told a direction (S→C 0x64) with its Move action and its own path search;
/// the estimate walks the same way (<see cref="MonsterWalk.ClientPath"/>). The server does not keep monsters apart: the
/// client draws them overlapping. Each estimate keeps a bound on how far the client may have drifted
/// (<see cref="MonsterWalk.Drift"/>); with <see cref="MonsterResyncCells"/> set, a monster that stops (to swing, or at
/// its leg's end) with more drift than that is hard set on the estimate with a teleport (S→C 0x1dd). Melee reach can be
/// measured between the bodies' edges (<see cref="MonsterBodyReach"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The other monsters are bodies to a monster's client path walk: its path search goes round them and its
    /// walk stops at a step into one (<see cref="Poe2Bodies"/>), the rule the client's code applies to a `blocking`
    /// object (Monster.ot) whose team word has the mover's bit 15. On by default: client 1.0 keeps monsters apart by
    /// their full bodies (PORTING-POE2.md, "Monster bodies on the client"; build 0.5.5 drew them overlapping). Env
    /// Game_POE2_MONSTER_BODIES=0 turns it off; it needs the client path walk
    /// (<see cref="MonsterClientPathEnabled"/>).</summary>
    public bool MonsterBodiesEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BODIES") != "0";

    /// <summary>A monster's melee reach is its MaximumAttackDistance in world units between the two bodies' edges
    /// (<see cref="MonsterCrowd.MeleeReach"/>), not that number in cells from centre to centre plus
    /// <see cref="ReachSlack"/>: a Rotting Guard (size 3, distance 7) swings from 4.6 cells instead of 9. Off by default
    /// until seen live (the unit is the player's weapon range's, which the client takes from the same stat, but the
    /// client's own body test is not mapped on PoE2); env Game_POE2_MONSTER_BODY_REACH=1 turns it on.</summary>
    public bool MonsterBodyReach { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BODY_REACH") == "1";

    /// <summary>Cells added to a body-edge reach for the estimates' error (<see cref="MonsterBodyReach"/>).</summary>
    public const double BodyReachSlack = 1;

    /// <summary>A monster that stops with at least this much <see cref="MonsterWalk.Drift"/> (cells) is teleported onto
    /// the estimate (S→C 0x1dd), a visible jump. 0 (the default) never does; env Game_POE2_MONSTER_RESYNC sets it.</summary>
    public double MonsterResyncCells { get; set; } =
        double.TryParse(Environment.GetEnvironmentVariable("Game_POE2_MONSTER_RESYNC"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double cells) && cells > 0 ? cells : 0;

    /// <summary>The server's estimate of how far the i-th monster's client object may be from it (cells).</summary>
    public double MonsterDrift(int i) { lock (_lock) return _monsterStates[i].Walk.Drift; }

    // The i-th monster's body radius (cells).
    private double MonsterRadius(int i) => MonsterCrowd.RadiusOf(_monsters[i].Variety?.ObjectSize ?? 0);

    // The body radius of what a monster goes for: a minion's, else the player's.
    private double TargetRadius(uint? target) =>
        target is uint id && FindMinion(id) is { } m ? MonsterCrowd.RadiusOf(m.Monster.Variety?.ObjectSize ?? 0) : MonsterCrowd.PlayerRadius;

    /// <summary>The i-th monster's melee reach (cells, centre to centre) against <paramref name="target"/> (a minion's
    /// id, null for the player): with <see cref="MonsterClientReach"/> the farthest distance at which the client starts
    /// the swing without walking (<see cref="Poe2ClientReach.Reach"/>); else MaximumAttackDistance +
    /// <see cref="ReachSlack"/> as cells, or with <see cref="MonsterBodyReach"/> the bodies' edges apart by the distance
    /// in world units.</summary>
    private double MonsterReach(int i, uint? target = null)
    {
        int reach = _monsters[i].Attack?.Reach ?? 1;
        if (MonsterBodyReach) return MonsterCrowd.MeleeReach(MonsterRadius(i), TargetRadius(target), reach, BodyReachSlack, UnitsPerCell);
        if (!MonsterClientReach) return reach + ReachSlack;
        var (self, body) = (MonsterBody(i), TargetBody(target));
        return Poe2ClientReach.Reach(Poe2ClientReach.MeleeMaximumDistance(reach, 0, self, body), self, body);
    }

    /// <summary>A monster's melee swing at the player or a minion starts when the client's own range test holds
    /// (<see cref="Poe2ClientReach.InRange"/>, whole cells, the two bodies' sizes, MonsterVarieties
    /// MinimumAttackDistance and MaximumAttackDistance), so a swing the server starts is one the client plays at once
    /// when its view of the monster is the server's (on by default; env Game_POE2_MONSTER_CLIENT_REACH=0 turns it off and
    /// goes back to MaximumAttackDistance + <see cref="ReachSlack"/>). Live 2026-12-01, 280 of 870 swings were walked
    /// into range by the client first (median 230 ms late): with the same rule, those are the client's view drifting from
    /// the estimate (PORTING-POE2.md, "The client's walk-in range test").</summary>
    public bool MonsterClientReach { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CLIENT_REACH") != "0";

    // The i-th monster's Positioned body on the client.
    private Poe2ClientReach.Body MonsterBody(int i) => BodyOf(_monsters[i].Variety);

    // The size its body keeps others off with (tests).
    internal int BodySizeOf(int i) => MonsterBody(i).Size;

    private static Poe2ClientReach.Body BodyOf(Poe2Monsters.Variety? variety) => variety?.Body ?? Poe2ClientReach.Body.Monster(0);

    // The body of what a monster swings at: a minion's (a monster variety), else the player's.
    private Poe2ClientReach.Body TargetBody(uint? target) =>
        target is uint id && FindMinion(id) is { } m ? BodyOf(m.Monster.Variety) : Poe2ClientReach.Player;

    // Whether the i-th monster, at the whole cell `at`, starts its melee swing at `foe` now (the client's test, or the
    // reach as before when MonsterClientReach or MonsterBodyReach say so).
    private bool MonsterSwingInRange(int i, (int X, int Y) at, (int X, int Y) foe, uint? target, double now)
    {
        if (MonsterBodyReach || !MonsterClientReach) return DistanceFrom(i, foe, now) <= MonsterReach(i, target);
        var (self, body) = (MonsterBody(i), TargetBody(target));
        int max = Poe2ClientReach.MeleeMaximumDistance(_monsters[i].Attack?.Reach ?? 1, 0, self, body), min = _monsters[i].Variety?.MinimumAttackDistance ?? 0;
        // Too close: the client steps it out to its minimum first, then swings; the server does not walk that step, so it
        // swings from here rather than stand (its chase would not move it away).
        return Poe2ClientReach.InRange(at, foe, min, max, self, body, lineBlockedAt: MonsterStartLine ? LineBlockedAt : null) || Poe2ClientReach.TooClose(at, foe, min, body);
    }

    // The next leg of a chase on the walk map: round the walls, keeping the body clear of them. The bodies are the client
    // walk's (ClientPathOf), not the server's leg's.
    private (int X, int Y) ChaseStep(int i, Func<int, int, bool> walkable, (int X, int Y) at, (int X, int Y) goal, double stop) =>
        WideStep(BodyOf(_monsters[i].Variety).ObjectSize, ref _monsterStates[i].NarrowSteps, GroundOf(i, walkable), at, goal, stop)
        ?? GridPath.Next(GroundOf(i, walkable), at, goal, stop, body: BodyRadius(_monsters[i].Variety));

    /// <summary>A walker's way keeps to the cells the client lets it into, those whose walk value is above its object size, so that it rounds a
    /// corner as widely as its body needs (env <c>Game_POE2_WIDE_WAY</c>, on unless "0"). Without it the way passes the corner of a door or a
    /// wall within three cells; the client finds no way there for a large body, and it stands at the door.</summary>
    public bool WideWay { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WIDE_WAY") != "0";

    // Ours: how many legs one that finds no way wide enough takes by the old rule before it is looked for again (a search without an end is long),
    // and how far from a goal at a wall the place is looked for that it can stand on (no walk value asks for more).
    private const int NarrowStepsKept = 8, WideCells = 5;

    // The next leg on such a way, or null when there is none: from a place it does not fit itself, or up to a door too narrow for it.
    private (int X, int Y)? WideStep(int size, ref int narrow, Func<int, int, bool> ground, (int X, int Y) at, (int X, int Y) goal, double stop)
    {
        if (!WideWay || size <= 0 || WalkArea is not { } area) return null;
        if (narrow > 0) { narrow--; return null; }
        bool Fits(int x, int y) => ground(x, y) && area.Walk(x, y) > size;
        if (!Fits(goal.X, goal.Y))
        {
            (int X, int Y)? near = null;
            for (int dy = -WideCells; dy <= WideCells; dy++)
                for (int dx = -WideCells; dx <= WideCells; dx++)
                    if ((goal.X + dx, goal.Y + dy) is var c && (near is not { } n || Distance(c, goal) < Distance(n, goal)) && Fits(c.Item1, c.Item2)) near = c;
            if (near is not { } place) return null;
            if (Distance(place, goal) > stop) (goal, stop) = (place, 0);
        }
        var next = GridPath.Next(Fits, at, goal, stop);
        if (next != at || Distance(at, goal) <= stop) return next;
        narrow = NarrowStepsKept;
        return null;
    }

    // The same for one that sees its goal and walks into range: not to a place in range from which it would no longer see it (ours: it would come out
    // from behind the wall there and turn back in for good).
    private (int X, int Y) ChaseInSight(int i, Func<int, int, bool> walkable, (int X, int Y) at, (int X, int Y) goal, double stop) =>
        ChaseStep(i, walkable, at, goal, stop) is var leg && (stop <= 1 || leg == at || StartLineClear(i, leg, goal, TargetBody(null), named: false))
            ? leg : ChaseStep(i, walkable, at, goal, 1);

    // A monster that has stopped: the teleport that puts the client's object on the estimate when its drift has reached
    // MonsterResyncCells.
    private IEnumerable<byte[]> ResyncIfDrifted(int i, double now)
    {
        if (MonsterResyncCells <= 0 || _monsterStates[i].Walk is not { Walking: false } walk || walk.Drift < MonsterResyncCells)
            yield break;
        var cell = walk.Cell(now);
        walk.Synced(now);
        MonsterTrace?.Invoke(FormattableString.Invariant($"resync {MonsterId(i)} at {cell.X},{cell.Y}"));
        yield return InstanceMovementPoe2.Teleport(MonsterId(i), cell.X, cell.Y);
    }

    /// <summary>On demand: teleports every living monster that stands with at least <paramref name="minimumDrift"/> cells
    /// of drift onto the server's estimate (S→C 0x1dd) and clears its drift; a walking one is left to its corrections.</summary>
    public IReadOnlyList<byte[]> ResyncMonsters(double now, double minimumDrift = 0)
    {
        lock (_lock)
        {
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
            {
                var walk = _monsterStates[i].Walk;
                if (_monsterLife[i] <= 0 || walk.Walking || walk.Drift < minimumDrift) continue;
                var cell = walk.Cell(now);
                walk.Synced(now);
                sent.Add(InstanceMovementPoe2.Teleport(MonsterId(i), cell.X, cell.Y));
            }
            return sent;
        }
    }

    /// <summary>A skill use on a monster puts the server's estimate of it where the client shows it (on by default; env
    /// Game_POE2_MONSTER_ANCHOR=0 turns it off). See <see cref="MonsterWalk.Anchor"/>.</summary>
    public bool MonsterAnchorEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_ANCHOR") != "0";

    /// <summary>
    /// The client's view of a monster, from a C→S 0x1a5 that targets it: its x, y are the object's own grid cell on the
    /// client (<c>[entity +0x98] +0x444</c>, 0x14211ee50 → 0x14211ef20; the interaction 0x2000c266 sends another
    /// component's position instead and is left out). Live 2026-12-01 the server's estimate was off by a median 5.4 cells
    /// at such presses (128 in gateway-session-1201-afternoon.log; scripts/re/poe2/monster_sync.py), because a stop (0, 0)
    /// does not move the client's object and a correction only bends its direction (0x142159271), so a lag along the
    /// line, an idle walk or a detour stays until the next hard set. The estimate takes the client's cell (no message:
    /// the client is already there), the aim of this use with it; a melee swing not yet landed is measured from there.
    /// </summary>
    private void AnchorOnUse(UseSkillPoe2 use, double now)
    {
        if (!MonsterAnchorEnabled || use.TargetId is not uint id || use.SkillId == InstanceNpcsPoe2.InteractSkillId) return;
        if (MonsterIndex(id) is not int i || WaitingToEmerge(i)) return;
        var s = _monsterStates[i];
        if (now < s.FreeAt && s.MovesIn == s.SwingSequence) return;      // its clip moves it: where the clip has it counts
        // (Our client, 01:53:26: she shot the Devourer as he was put 59 cells on under the ground, her click still had him where he dived, and the
        // server took him back there for six seconds.)
        if (s.Walk.FromBeforeAJump((use.X, use.Y), now)) return;
        var (bx, by) = MonsterPosition(i, now);
        s.Walk.Anchor((use.X, use.Y), now);
        if (s.Hit is not null && !s.Throw) s.SwingFrom = (use.X, use.Y);
        MonsterTrace?.Invoke(FormattableString.Invariant($"anchor {id} pos {bx:0.##},{by:0.##} at {use.X},{use.Y}"));
    }

    /// <summary>A walking monster's estimate is the client's own walk (<see cref="MonsterWalk.ClientPath"/>): its path
    /// search (<see cref="Poe2Pathfinder"/>, 0x141edeb10) from the monster's cell to the Move's aim, re-pathed every
    /// 0.25 s, standing at a short path's end, round the player's and the minions' bodies (and with
    /// <see cref="MonsterBodiesEnabled"/> the other monsters', cut where its walk steps into one). Needs
    /// <see cref="WalkArea"/>. On by default; env Game_POE2_MONSTER_CLIENT_PATH=0 turns it off (the straight leg to the
    /// server's next corner, as before).</summary>
    public bool MonsterClientPathEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CLIENT_PATH") != "0";

    private Poe2Pathfinder.Area? _walkArea;

    /// <summary>The area's walk grid with its walk values, for the client's path search (the Gateway sets it from the
    /// level's cells). Setting it lets the monsters walk the client's paths (<see cref="MonsterClientPathEnabled"/>).</summary>
    public Poe2Pathfinder.Area? WalkArea
    {
        get => _walkArea;
        set
        {
            lock (_lock)
            {
                _walkArea = value;
                if (value is not null)
                    // Terrain +0x138: at least 3 (0x141d18111), raised by every blocking object to its largest size + 1
                    // (0x141d1ccf0); the player's is 5 (Character.ot: secondary_object_size 4).
                    value.LargestBody = Math.Max(Math.Max(value.LargestBody, Math.Max(Poe2ClientReach.Player.Size, LargestStandingBody) + 1),
                        _monsters.Count == 0 ? 0 : _monsters.Max(m => BodyOf(m.Variety).Size + 1));
                for (int i = 0; i < _monsterStates.Length; i++)
                    _monsterStates[i].Walk.ClientPath = value is not null && MonsterClientPathEnabled ? ClientPathOf(i, value) : null;
            }
        }
    }

    // The i-th monster's path as the client walks it: a monster's Move from `from` to `aim` (min/max range 0), its size
    // the body's, round the bodies of the player and the minions where the estimates have them at `t`
    // (with MonsterBodiesEnabled also the other living monsters', the walk cut where it steps into one of them).
    private Func<double, (int X, int Y), (int X, int Y), IReadOnlyList<(int X, int Y)>> ClientPathOf(int i, Poe2Pathfinder.Area area) =>
        (t, from, aim) => ClientWay(i, area, t, from, aim);

    // The same up to the first place within `range` of the aim, from the place in its cell where it walks (`within`).
    private IReadOnlyList<(int X, int Y)> ClientWay(int i, Poe2Pathfinder.Area area, double t, (int X, int Y) from, (int X, int Y) aim,
        Poe2Pathfinder.Range range = default, (double X, double Y)? within = null)
        {
            // Walls ask only its object size, bodies the larger of the two (as for the player: 0 and 4).
            int size = MonsterBody(i).Size, walls = MonsterBody(i).ObjectSize;
            var bodies = BodiesRound(i, t, Interlocked.Exchange(ref _spareBodies, null) ?? []);
            // Without the way out (MonsterWayOut) a body it already stands in is left out until they are apart again: inside it no step is
            // free, so the estimate would stand for good.
            if (!MonsterWayOut) bodies.RemoveAll(b => Poe2Bodies.Blocks(from, size, b));
            foreach (var m in _minions)
                if (BodyOf(m.Monster.Variety).Size is var ms && ms + 1 > area.LargestBody) area.LargestBody = ms + 1;
            // A start the client's older search calls blocked (0x1421bd45e): too narrow for the mover, or inside a body. With a way to walk, the client lets it out.
            bool blocked = MonsterWayOut && (from.X < 0 || from.Y < 0 || from.X >= area.Width || from.Y >= area.Height || area.Walk(from.X, from.Y) <= walls
                || Poe2Bodies.Blocked(from, size, bodies));
            if (HemmedInUnsearched && !blocked && MonsterBodiesEnabled && HemmedIn(area, from, walls, size, bodies)) { _spareBodies = bodies; return [from]; }
            // A unique monster's older search may take 1000 expansions (ObjectMagicProperties rarity 3), another's 100.
            int limit = _monsters[i].Object.Rarity == MonsterRarity.Unique ? 1000 : 100;
            var path = Poe2Pathfinder.Find(area, from, aim, walls, size, bodies, monster: true,
                fallback: (a, s, g, sz, bs, b, coarse) => Poe2Pathfinder.Older(a, s, g, sz, bs, b, coarse, limit, range), within: within, range: range);
            // A re-path due since the last tick can begin on a cell that KeepOff has not asked yet: the client asks every cell before it searches again, so
            // a start inside a body there is no way out.
            var walk = _monsterStates[i].Walk;
            if (blocked && path.Waypoints.Count > 0 && walk.LetInto == from) walk.WayOut = true;
            var walked = MonsterBodiesEnabled ? Poe2Bodies.WalkUntilBlocked(path.Waypoints, size, bodies, walk.WayOut) : path.Waypoints;
            _spareBodies = bodies;
            var end = walked.Count > 0 ? walked[^1] : from;
            MonsterTrace?.Invoke(FormattableString.Invariant(
                $"path {MonsterId(i)} from {from.X},{from.Y} to {aim.X},{aim.Y} end {end.X},{end.Y} n {path.Waypoints.Count} reached {(path.Reached ? 1 : 0)}{(path.Fallback ? " older" : "")}{(ReferenceEquals(walked, path.Waypoints) ? "" : " blocked")}"));
            return walked;
        }

    /// <summary>Whether one that can enter none of the cells beside its own goes without a search (it ends where it stands, whatever way is found; tests compare with "false").</summary>
    internal static bool HemmedInUnsearched { get; set; } = true;

    private static bool HemmedIn(Poe2Pathfinder.Area area, (int X, int Y) from, int walls, int size, List<Poe2Pathfinder.Body> bodies)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var (x, y) = (from.X + dx, from.Y + dy);
                if (x >= 0 && y >= 0 && x < area.Width && y < area.Height && area.Walk(x, y) > walls && !Poe2Bodies.Blocked((x, y), size, bodies)) return false;
            }
        return true;
    }

    /// <summary>Whether a monster whose walk begins inside another's body walks out through bodies as the client's does
    /// (<see cref="Poe2Bodies.WalkUntilBlocked"/>, wayOut; env <c>Game_POE2_MONSTER_WAY_OUT</c>, on unless "0": the search leaves that body out, leads through it,
    /// and the step is refused in every frame).</summary>
    public bool MonsterWayOut { get; init; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_WAY_OUT") != "0";

    // The walking monsters' steps since the last tick, each asked against the bodies where they are now, as the client's walk asks
    // every cell it enters (MonsterWalk.KeepOff).
    private void KeepMonstersApart(double now)
    {
        if (!MonsterBodiesEnabled) return;
        var spare = new List<Poe2Pathfinder.Body>(_monsters.Count);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0 || IsAway(i) || WaitingToEmerge(i)) continue;
            List<Poe2Pathfinder.Body>? bodies = null;
            int size = MonsterBody(i).Size, k = i;
            var walk = _monsterStates[i].Walk;
            // (A shove without room refuses the step as a body does, and the way out lets both through: 1.0.1 0x142103880.)
            if (MonsterWayOut) walk.KeepOff(now, (leaves, enters) => Poe2Bodies.Blocked(enters, size, bodies ??= BodiesRound(k, now, spare)) || !ShovesPast(k, leaves, enters, now));
            // Out of a body it already stands in, a step that does not lead nearer is free.
            else walk.KeepOff(now, (leaves, enters) =>
            {
                foreach (var b in bodies ??= BodiesRound(k, now, spare))
                {
                    if (!Poe2Bodies.Blocks(enters, size, b)) continue;
                    if (!Poe2Bodies.Blocks(leaves, size, b) || Squared(enters, b) < Squared(leaves, b))
                    {
                        MonsterTrace?.Invoke(FormattableString.Invariant($"refused {MonsterId(k)} from {leaves.X},{leaves.Y} into {enters.X},{enters.Y} by {b.X},{b.Y} size {b.Size} own {size} inside {(Poe2Bodies.Blocks(leaves, size, b) ? 1 : 0)}"));
                        return true;
                    }
                }
                return !ShovesPast(k, leaves, enters, now);
            });
        }
        static long Squared((int X, int Y) c, Poe2Pathfinder.Body b) => (long)(c.X - b.X) * (c.X - b.X) + (long)(c.Y - b.Y) * (c.Y - b.Y);
    }

    // The bodies in the i-th monster's way at `t`: the player's, the checkpoints', the minions' and (with MonsterBodiesEnabled) the other living
    // monsters'.
    // `into`: a list of the caller's own that is used again; what was in it goes.
    private List<Poe2Pathfinder.Body> BodiesRound(int i, double t, List<Poe2Pathfinder.Body>? into = null)
    {
        into?.Clear();
        if (_hidden.Contains(i)) return into ?? [];
        var bodies = into ?? new List<Poe2Pathfinder.Body>(_minions.Count + 1 + (MonsterBodiesEnabled ? _monsters.Count : 0));
        if (_playerLife > 0 && !ShovesPlayer(i, t))
        {
            // Only looked at: a projectile asks where a monster will be, and that must not walk the player there already.
            var (px, py) = Walk.Peek(t).Cell;
            bodies.Add(new(px, py, Poe2ClientReach.Player.Size));
        }
        bodies.AddRange(FixedBodiesRound(i, t));
        bodies.AddRange(MinionBodies(t));
        if (MonsterBodiesEnabled)
            for (int j = 0; j < _monsters.Count; j++)
            {
                if (j == i || !InTheWay(j, t) || Shoves(i, _monsters[j].Variety?.Pushiness ?? 0)) continue;
                // The cell its walk was last let into (a search of its own from here could ask this one back).
                var c = _monsterStates[j].Walk.StandsOn(t);
                bodies.Add(new(c.X, c.Y, MonsterBody(j).Size));
            }
        return bodies;
    }

    // The list of the last search for a way (ClientWay), used again by the next; a search takes it out for as long as it runs.
    private List<Poe2Pathfinder.Body>? _spareBodies;

    private (double At, Poe2Pathfinder.Body[] Bodies) _standsAt = (double.NaN, []);

    // What stands in the area, asked once for all who walk at that time.
    private Poe2Pathfinder.Body[] StandingAt(double t)
    {
        if (_standsAt.At != t) _standsAt = (t, [.. StandingBodies()]);
        return _standsAt.Bodies;
    }

    // Those no push moves.
    private IEnumerable<Poe2Pathfinder.Body> FixedBodiesRound(int i, double t)
    {
        // Checkpoint.ot is blocking, object_size 2 (Siro's melee ended a step before one in the client, look-join-boss2-rec2 53.4 s; ours went on).
        // The other blocking things (people, chests, the stash, essence crystals, quest blockers) by the same rule: inferred from it, no film of one.
        if (CheckpointsBlockWalk && StandingBodiesOn) foreach (var b in StandingAt(t)) yield return b;
        else if (CheckpointsBlockWalk) foreach (int k in _checkpoints) yield return new(_objects[k].GridX, _objects[k].GridY, CheckpointFootprint);
        foreach (var b in IceBefore(i, t)) yield return b;
        foreach (var b in WallBefore(i, t)) yield return b;
        foreach (var b in CrystalsBefore(i)) yield return b;
    }

    private IEnumerable<Poe2Pathfinder.Body> MinionBodies(double t)
    {
        foreach (var m in _minions)
        {
            if (m.Ridden) continue;     // out of the body grid
            var c = m.Walk.Cell(t);
            yield return new(c.X, c.Y, BodyOf(m.Monster.Variety).Size);
        }
    }

    /// <summary>Where the k-th monster appears for a spawn at <paramref name="cell"/>: the nearest cell it can walk from. The
    /// client's path search opens a cell only when its walk value is above the object_size (<see cref="Poe2Pathfinder"/>), so
    /// one put at a wall's foot (value 1) finds no way out (two of the Miller's Drowned, live 2026-12-25), and one that starts
    /// inside another's body walks through bodies until it is out (<see cref="Poe2Bodies.WalkUntilBlocked"/>). That the official server moves the summoned monster to the nearest such
    /// cell is not known.</summary>
    internal (int X, int Y) StandingCell(int k, (int X, int Y) cell, double now)
    {
        int size = MonsterBody(k).Size, walls = MonsterBody(k).ObjectSize;
        var bodies = new List<Poe2Pathfinder.Body>();
        for (int j = 0; MonsterBodiesEnabled && j < _monsters.Count; j++)
        {
            if (j == k || _dormant[j] || !MeetsShots(j) || WaitingToEmerge(j)) continue;     // (a form that gave way: the next one stands on its cell)
            var c = _monsterStates[j].Walk.KnownCell(now);
            bodies.Add(new(c.X, c.Y, MonsterBody(j).Size));
        }
        bool Free(int x, int y) => WalkableCell(x, y)
            && (_walkArea is not { } area || x >= 0 && y >= 0 && x < area.Width && y < area.Height && area.Walk(x, y) > walls)
            && !bodies.Any(b => Poe2Bodies.Blocks((x, y), size, b));
        return Free(cell.X, cell.Y) ? cell : NearestOpen(cell, Free) ?? cell;
    }

    // Centre distance from the i-th monster's estimate (fractional) to a cell.
    private double DistanceFrom(int i, (int X, int Y) to, double now)
    {
        var (x, y) = MonsterPosition(i, now);
        return Math.Sqrt((x - to.X) * (x - to.X) + (y - to.Y) * (y - to.Y));
    }
}
