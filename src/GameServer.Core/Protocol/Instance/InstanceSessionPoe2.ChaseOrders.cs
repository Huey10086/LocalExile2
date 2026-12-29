using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters that chase by the attack order itself (PORTING-POE2.md, "A chase by orders"). Recorded on the official server (28 Dec 2026, 1.0.1): from the
/// frame in which it notices her, a monster is told its attack at her (0x1c8), again every 6 frames while it walks, and the client walks it until that
/// attack's own range test holds. The server walks its estimate by the same search to the same live target and asks the same test in every frame, so both
/// begin the blow in the same one. All other ways (wandering, a step, a kite, a stand) are Move orders: a direction move (0x64) does not reach an object
/// that holds an attack order. Bosses keep their direction moves.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether ordinary monsters chase and walk by orders (env <c>Game_POE2_CHASE_BY_ORDER</c>, off unless "1": by direction moves, a stop and
    /// one attack order). The official server uses orders; off because
    /// server and client still walk different ways with them; back on when they agree.</summary>
    public bool ChaseByOrder { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHASE_BY_ORDER") == "1";

    /// <summary>Whether a boss's legs are Move orders to their cell too (env <c>Game_POE2_BOSS_LEGS_BY_ORDER</c>, off unless "1", until it has been seen in the client).
    /// Direction moves keep what the client's object lags behind; an order ends on its cell, so what a clip left between the two is walked off.</summary>
    public static bool BossLegsByOrder { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_LEGS_BY_ORDER") == "1";

    /// <summary>Whether an unhurt monster lets her go beyond its MaxAgroRange (env <c>Game_POE2_GIVE_UP</c>, on unless "0").</summary>
    public bool ChaseGivesUp { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GIVE_UP") != "0";

    /// <summary>Whether a hurt one does so too, once it was not hurt for a while (env <c>Game_POE2_HURT_GIVES_UP</c>, on unless "0": it follows without end).</summary>
    public static bool HurtGivesUp { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HURT_GIVES_UP") != "0";

    /// <summary>Whether a shot, a spell or a shape is chased with by its own order, too (env <c>Game_POE2_SHOTS_BY_ORDER</c>, on unless "0": the
    /// monster is led into its range and told it there).</summary>
    public bool ShotsByOrder { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHOTS_BY_ORDER") != "0";

    /// <summary>Whether a shooter or caster stays where it is when she comes near (env <c>Game_POE2_STANDS_ITS_GROUND</c>, on unless "0": it steps back).
    /// Recorded: of 67 attacks begun with her within 30 cells not one was followed by a step back.</summary>
    public static bool StandsItsGround { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STANDS_ITS_GROUND") != "0";

    /// <summary>The client's Move action as a monster's skill.</summary>
    public const uint MoveSkillId = 0x20002909;

    // As recorded: the flags of an attack order (a target follows) and its last byte; the time between two while it walks (6 frames).
    internal const ushort AttackOrderFlags = 0x80;
    internal const byte OrderLast = 0xff;
    private const double OrderSeconds = 6 * FrameMs / 1000.0, HalfAFrame = FrameMs / 2000.0;
    // Recorded: the last order came 0 to 1 s after she was farther than that.
    private const double GiveUpSeconds = 1;
    // Recorded (28 Dec 2026, 1.0.1): beyond their range hurt ones were still ordered at her 10.0 s after they last lost life; the three seen to turn away had
    // lost none for 11.2, 17.0 and 36.5 s.
    internal const double HurtSeconds = 10;
    // Ours: how long one that finds no way through walls stands before it is led round them, and how long it is led.
    private const double LostSeconds = 0.5, LedSeconds = 2;
    // The client's MoveTo aims at a goal this far away at 126 cells instead.
    private const int FarthestAim = 136, PulledAim = 126;

    // Each order counts two on.
    private ushort NextOrderNumber(uint id)
    {
        ushort n = NextActionSequence(id);
        NextActionSequence(id);
        return n;
    }

    /// <summary>Whether what a monster decides is told as part of its own update of the frame (env <c>Game_POE2_ORDER_OWN_UPDATE</c>, on unless "0": before any object's).
    /// Recorded on the official server (28 Dec 2026, 1.0.1): cause = the monster, phase 0x0a, step 0 for its attack and Move orders; the begin at step 9 of the same phase in the
    /// order's frame, at phase 0, step 9 in a later one. Cause 0 is the players' own uses.</summary>
    public static bool OrdersInOwnUpdate { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ORDER_OWN_UPDATE") != "0";

    private const byte DecisionPhase = 0x0a;
    private const ushort BeginStep = 9;

    /// <summary>Whether one that stands without a way and is told again before its 6 frames are over is told so at its own place in its update (env
    /// <c>Game_POE2_ORDER_AGAIN_PHASE</c>, on unless "0": as every other order). Recorded on the official server (28 Dec 2026, 1.0.1): phase 9, step 1 in 2,260 of 2,453 told one
    /// frame after the last on the same cell. (Phase 0, step 3 there is an early order to one that walks, which this server does not send.)</summary>
    public static bool OrderAgainPhase { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ORDER_AGAIN_PHASE") != "0";

    private const byte AgainPhase = 9;
    private const ushort AgainStep = 1;

    internal static byte[] Decided(uint id, byte[] order, bool again = false) => !OrdersInOwnUpdate ? order
        : again && OrderAgainPhase ? InstanceSkillsPoe2.During(order, id, AgainPhase, AgainStep) : InstanceSkillsPoe2.During(order, id, DecisionPhase, 0);

    // The ordered action begins: in the frame of its order, or in a later one.
    internal static byte[] OrderBegins(uint id, bool inItsFrame)
    {
        byte[] begins = InstanceSkillsPoe2.ActionBegins(id);
        return OrdersInOwnUpdate ? InstanceSkillsPoe2.During(begins, id, inItsFrame ? DecisionPhase : (byte)0, BeginStep) : begins;
    }

    // The Move order for a leg or a stand.
    private byte[] MoveOrder(uint id, MonsterWalk walk, MonsterWalk.Order order)
    {
        walk.OrderOver();
        var to = order.IsStop ? (order.X, order.Y) : walk.To;
        return Decided(id, InstanceSkillsPoe2.ActionStarted(id, order.X, order.Y, to.X, to.Y, MoveSkillId, 0, null, NextOrderNumber(id), OrderLast));
    }

    // It stands where it is, to act: an order that comes with it takes the place of the one before, so nothing is told.
    private byte[]? StandsToAct(int i, MonsterState s, double now)
    {
        var stop = s.Walk.Stop(now);
        if (!s.Walk.ByOrder) return stop is { } told ? SendWalk(MonsterId(i), s.Walk, told, now) : null;
        s.Walk.OrderOver();
        return null;
    }

    // Whether its chase is its plain swing's order.
    private bool ChasesByOrder(int i, MonsterState s, MonsterKit? kit, double now) =>
        s.Walk.ByOrder && !_bosses.ContainsKey(i) && s.Barred is null && now >= s.LedUntil && SwingsPlainly(i, s, kit)
        && (_walkable is null || WalkArea is not null && MonsterClientPathEnabled);      // (without the client's search it would walk through walls)

    private bool OrdersMoves(int i, MonsterState s, double now) =>
        ShotsByOrder && s.Walk.ByOrder && _monsters[i].Variety is { MovementSpeed: > 0 } && s.Barred is null && s.Target is null && now >= s.LedUntil && (_walkable is null || WalkArea is not null && MonsterClientPathEnabled);

    private static bool HoldsOrderTo(MonsterState s, MonsterMove move) =>
        s.Walk.HoldsOrder && ReferenceEquals(s.OrderMove, move) && s.OrderFoe == s.Target && s.Barred is null;

    // The client's bounds for a move told with its target: a shot or a spell from its class, a shape from the hand's.
    private (int Min, int Max) MoveBounds(int i, MonsterMove m) => !m.FromReach ? (0, m.StartCells)
        : m.Kind == MonsterMoveKind.Melee ? (_monsters[i].Variety?.MinimumAttackDistance ?? 0, Poe2ClientReach.MeleeMaximumDistance((_monsters[i].Attack?.Reach ?? 1) + (int)m.MaxCells, 0, MonsterBody(i), TargetBody(null)))
        : (_monsters[i].Variety?.MinimumAttackDistance ?? 0, (_monsters[i].Attack?.Reach ?? _monsters[i].Variety?.MaximumAttackDistance ?? 1) + (int)m.MaxCells);

    private bool MoveInRange(int i, MonsterMove m, (int X, int Y) at, (int X, int Y) foe) => MoveBounds(i, m) is var (min, max)
        && (Poe2ClientReach.InRange(at, foe, min, max, MonsterBody(i), TargetBody(null), lineBlockedAt: MonsterStartLine && !m.NeedsNoLine ? LineBlockedAt : null)
            || Poe2ClientReach.TooClose(at, foe, min, TargetBody(null)) && (m.NeedsNoLine || StartLineClear(i, at, foe, TargetBody(null), named: false)));

    // One of its ready moves to be ordered to from out here; null: none whose begin on the client is known.
    private MonsterMove? MoveToOrder(int i, MonsterState s, MonsterKit kit, KitState k, (int X, int Y) at, (int X, int Y) player, double now, bool everyday = false)
    {
        if (!OrdersMoves(i, s, now)) return null;
        var moves = kit.Moves.Where(m => !m.Generic && !m.RoundItself && (m.Basic || !everyday) && !(k.Ready.TryGetValue(m, out double ready) && now < ready)
            && (m.StartCells > 0 && m.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Area or MonsterMoveKind.Curse
                || kit.BasicShape && m is { FromReach: true, Basic: true, Kind: MonsterMoveKind.Area } && ShapeReachesFromAfar(i, m))
            && !MoveInRange(i, m, at, player)).ToList();
        return moves.Count == 0 ? null : moves[_random.Next(moves.Count)];
    }

    // (A shape that takes nobody from the farthest it begins at would miss one who stands: led in as before.)
    private bool ShapeReachesFromAfar(int i, MonsterMove m) =>
        KitReaches(i, m, (0, 0), (Poe2ClientReach.Reach(MoveBounds(i, m).Max, MonsterBody(i), TargetBody(null)), 0), MonsterReach(i));

    private bool SwingsPlainly(int i, MonsterState s, MonsterKit? kit) =>
        _monsters[i] is { Attack: not null, NoSwing: false } m && (kit is null ? m.Ranged is null
            : !kit.KeepsDistance && !kit.BasicShot && !kit.SuppressBasicSwing && !(kit.BasicShape && s.Target is null) && !KitImmobile(i, kit));

    /// <summary>Whether one that has no way, or whose next step is refused, is told its attack again in every frame (env <c>Game_POE2_NO_WAY_EVERY_FRAME</c>, on unless "0": at most
    /// six of them in a frame, and only when something round it has moved). Recorded on the official server (28 Dec 2026, 1.0.1): in every frame. An order left standing for 0.2 s is one
    /// the client may carry out by itself (PORTING-POE2.md, "A chase by orders").</summary>
    public static bool NoWayEveryFrame { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_NO_WAY_EVERY_FRAME") != "0";

    private const int WaitingToldAtOnce = 6;
    private (double At, int Told) _waiting = (double.NaN, 0);

    private bool OrderDue(int i, MonsterState s, (int X, int Y) foe, double now)
    {
        if (!s.Walk.HoldsOrder || s.OrderFoe != s.Target) return true;
        double since = now - s.OrderAt;
        if (since >= OrderSeconds - HalfAFrame) return true;
        // One that has no way is told again in every frame (recorded, in packs of up to about twenty).
        if (since <= HalfAFrame || !s.Walk.WaitsForAWay(now)) return false;
        if (NoWayEveryFrame) return true;
        if (_waiting.At != now) _waiting = (now, 0);
        if (_waiting.Told >= WaitingToldAtOnce || RoundOf(i, foe, now) == s.OrderRound) return false;
        _waiting.Told++;
        return true;
    }

    // What its search depends on: its cell, the target's, and the bodies as far as a search to her goes.
    private long RoundOf(int i, (int X, int Y) foe, double now)
    {
        var at = MonsterCell(i, now);
        double far = Math.Max(20, 2 * Distance(at, foe)) + 10;
        long hash = 17;
        Add(at.X, at.Y, foe.X, foe.Y);
        foreach (var b in BodiesRound(i, now)) if (Distance((b.X, b.Y), at) <= far) Add(b.X, b.Y, b.Size);
        return hash;
        void Add(params ReadOnlySpan<int> parts) { foreach (int part in parts) hash = unchecked(hash * 1_000_003 + part); }
    }

    private byte[] OrderAttack(int i, MonsterState s, (int X, int Y) foe, double now, bool waits = false, MonsterMove? move = null)
    {
        var at = MonsterCell(i, now);
        if (!waits) s.Order = NextOrderNumber(MonsterId(i));
        // (Without a map there is no search: the straight way ends in the first body, and it is led round as well.)
        bool stuck = WalkArea is null && s.OrderCell == at && s.OrderFoe == s.Target;
        bool again = !waits && !s.OrderWaits && s.Walk.HoldsOrder && s.OrderFoe == s.Target && now - s.OrderAt < OrderSeconds - HalfAFrame && s.Walk.WaitsForAWay(now);
        bool stood = s.Walk.HoldsOrder && !s.OrderWaits && s.OrderCell == at && s.OrderFoe == s.Target && Equals(s.OrderMove, move);
        (s.OrderAt, s.OrderFoe, s.OrderWaits, s.OrderCell, s.OrderMove) = (now, s.Target, waits, at, move);
        if (!waits)
        {
            s.Walk.Speed = Math.Max(1, _monsters[i].Variety!.MovementSpeed) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            // With nothing round it moved since a search that found no way, another ends the same: the order goes out without it.
            long round = NoWayEveryFrame && s.OrderRound != 0 && stood && s.Walk.WaitsForAWay(now) ? RoundOf(i, foe, now) : 0;
            if (round == 0 || round != s.OrderRound) s.Walk.Follow(OrderWay(i, s.Target, move), now);
            bool waitsForAWay = s.Walk.WaitsForAWay(now);
            s.OrderRound = !waitsForAWay ? 0 : round != 0 ? round : RoundOf(i, foe, now);
            // Walls it finds no way round: the server knows one.
            if (!stuck && (!waitsForAWay || LineBlockedAt(at, foe) is null)) s.StandsSince = double.NaN;
            else if (double.IsNaN(s.StandsSince)) s.StandsSince = now;
            else if (now - s.StandsSince > LostSeconds) (s.LedUntil, s.StandsSince) = (now + LedSeconds, double.NaN);
        }
        TurnsTo(i, foe.X - at.X, foe.Y - at.Y);
        MonsterTrace?.Invoke(FormattableString.Invariant($"order {MonsterId(i)} n {s.Order} at {at.X},{at.Y} to {foe.X},{foe.Y} speed {s.Walk.Speed:0.##}"));
        return Decided(MonsterId(i), InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, foe.X, foe.Y, move?.SkillId ?? _monsters[i].Attack!.SkillId, AttackOrderFlags,
            s.Target ?? PlayerId, s.Order, OrderLast), again);
    }

    // In every frame between its decisions: the order that is due, or whether it decides now, as its blow is in range or whom it follows is gone.
    private byte[]? FollowOrder(int i, MonsterState s, (int X, int Y) player, double now, out bool decides)
    {
        decides = false;
        bool stunned = MonsterStunned(i, now);
        if (!stunned && (now < s.FreeAt || s.NextDecision > now + 1.5 * DecisionSeconds)) return null;
        var foe = player;
        if (s.OrderFoe is uint id)
        {
            if (FindMinion(id) is not { } minion) { decides = true; return null; }
            foe = MinionCell(minion, now);
        }
        if (stunned) return now - s.OrderAt >= OrderSeconds - HalfAFrame ? OrderAttack(i, s, foe, now, waits: true, s.OrderMove) : null;
        // The stun is over: the order that waited begins now, from here.
        if (s.OrderWaits) { s.OrderWaits = false; s.Walk.Follow(OrderWay(i, s.OrderFoe, s.OrderMove), now); }
        if (RunsBurning(i) is not null) return null;      // (its decisions come with its orders)
        if (s.OrderMove is { } move ? MoveInRange(i, move, MonsterCell(i, now), foe) : MonsterSwingInRange(i, MonsterCell(i, now), foe, s.OrderFoe, now)) { decides = true; return null; }
        return now < s.NextDecision && s.OrderFoe == s.Target && OrderDue(i, s, foe, now) ? OrderAttack(i, s, foe, now, move: s.OrderMove) : null;
    }

    // The order that waits through a flinch.
    private byte[]? OrdersThroughStun(int i, MonsterState s, double now)
    {
        var move = RunsBurning(i) is { } burst ? PigMove(i, burst, now) : s.Walk.HoldsOrder && OrdersMoves(i, s, now) ? s.OrderMove : null;
        if (!s.Aggro || _playerLife <= 0 || move is null && !ChasesByOrder(i, s, KitOf(i), now)) return null;
        var foe = s.Target is uint id ? FindMinion(id) is { } m ? MinionCell(m, now) : ((int X, int Y)?)null : Walk.Peek(now).Cell;
        if (foe is not { } cell) return null;
        var order = OrderAttack(i, s, cell, now, move: move);
        s.OrderWaits = true;
        return order;
    }

    // Tests: a light stun begun now, and when a stun is over.
    internal List<byte[]> HoldLightly(int i, double now)
    {
        lock (_lock)
        {
            PoiseOf(i).StunnedUntil = now + StunPoe2.LightStunSeconds;
            return [.. HoldStunned(i, StunPoe2.Outcome.Light, now)];
        }
    }

    internal void RollsSpeed(int i, double roll) { lock (_lock) _monsterStates[i].SpeedRoll = roll; }

    internal void StandsAt(int i, (int X, int Y) cell, double now) { lock (_lock) _monsterStates[i].Walk.Place(cell, now); }

    internal double MonsterStunnedUntil(int i) { lock (_lock) return PoiseOf(i).StunnedUntil; }

    // The client's way for its swing (or that move) at the target, which it looks up anew at each search.
    private MonsterWalk.OrderedWay OrderWay(int i, uint? target, MonsterMove? move = null) => (t, place, from) =>
    {
        (int X, int Y) goal;
        if (target is not uint id) goal = Walk.Peek(t).Cell;
        else if (FindMinion(id) is { } m) goal = m.Walk.KnownCell(t);
        else return [];
        var (self, body) = (MonsterBody(i), TargetBody(target));
        var (min, max) = move is not null ? MoveBounds(i, move)
            : (_monsters[i].Variety?.MinimumAttackDistance ?? 0, Poe2ClientReach.MeleeMaximumDistance(_monsters[i].Attack!.Reach, 0, self, body));
        Func<(int X, int Y), (int X, int Y), (int X, int Y)?>? line = MonsterStartLine && move?.NeedsNoLine != true ? LineBlockedAt : null;
        if (Poe2ClientReach.InRange(from, goal, min, max, self, body, lineBlockedAt: line)) return [];
        double d = Distance(from, goal);
        if (WalkArea is not { } area || !MonsterClientPathEnabled)
        {
            double share = Math.Max(0, d - Poe2ClientReach.Reach(max, self, body)) / d;
            return [from, (goal.X - (int)((goal.X - from.X) * (1 - share)), goal.Y - (int)((goal.Y - from.Y) * (1 - share)))];
        }
        if (d >= FarthestAim)
        {
            goal = (from.X + (int)((goal.X - from.X) * PulledAim / d), from.Y + (int)((goal.Y - from.Y) * PulledAim / d));
            return ClientWay(i, area, t, from, goal, within: place);
        }
        var range = new Poe2Pathfinder.Range(Math.Max(min, 1) - 1, Math.Max(max, 1) - 1, body.TargetingSize, line);
        return ClientWay(i, area, t, from, goal, range, place);
    };

    // Whether it lets her go: recorded, one that is not hurt follows no farther than its MaxAgroRange and wanders about its first place again. Hurt ones go
    // on until HurtSeconds after they last lost life.
    private bool GivesUp(int i, MonsterState s, Poe2Monsters.Variety variety, double d, double now)
    {
        int life = _monsterLife[i];
        if (life < (s.LifeSeen ?? (int)_monsters[i].Object.Life)) s.HurtAt = now;
        s.LifeSeen = life;
        if (!ChaseGivesUp || !s.Walk.ByOrder || !s.Aggro || variety.MaxAgroRange <= 0 || d <= variety.MaxAgroRange || now < s.FreeAt
            || s.Grudge is not null || (HurtGivesUp ? now - s.HurtAt <= HurtSeconds : life < _monsters[i].Object.Life)) { s.FarSince = double.NaN; return false; }
        if (double.IsNaN(s.FarSince)) s.FarSince = now;
        if (now - s.FarSince < GiveUpSeconds) return false;
        (s.Aggro, s.FarSince, s.Target) = (false, double.NaN, null);
        return true;
    }
}
