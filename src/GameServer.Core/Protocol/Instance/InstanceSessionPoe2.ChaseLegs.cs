using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// One leg of a chase after the other without a stop between (PORTING-POE2.md, "A chase without stops"). The client's walk clip begins
/// anew after every stop (0x64 with 0, 0), and runs on through a move that comes while it walks: recorded with build 27491293.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A monster whose leg ends decides at once where the next one goes, and stops only when there is none (env
    /// <c>Game_POE2_CHASE_LEGS</c>, on unless "0": then it stops at every leg's end and stands until its next decision).</summary>
    public bool ChaseLegsJoin { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHASE_LEGS") != "0";

    // Ours: how far ahead of a moving player a chase aims (one decision, so that a leg lasts until the next one), over which time her pace is
    // taken, and the shortest leg worth walking on for (below it the monster has caught up, and each tick would be a leg of its own).
    private const double LeadSeconds = DecisionSeconds, PaceSeconds = 0.15, ShortestLegSeconds = 0.15;
    // Faster than any walk: a dash, a leap or a teleport is no pace to follow (ours).
    private const double FastestPace = 120;
    private const double StandsAfterSeconds = 0.06;

    /// <summary>A monster is sent nowhere while it has no way there, as a boss is (env <c>Game_POE2_ONLY_WITH_A_WAY</c>, on unless "0"): one that
    /// stood in another's body was sent off and stopped again several times a second.</summary>
    public static bool OnlyWithAWay { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ONLY_WITH_A_WAY") != "0";

    // How long a boss that has caught up with a player who moves on stands at most while she is hardly out of his reach (ours).
    private const double CaughtUpSeconds = 0.5;

    private readonly List<(double At, (int X, int Y) Cell)> _pace = [];

    private void NotePlayerPace((int X, int Y) player, double now)
    {
        if (_pace.Count > 0 && (now < _pace[^1].At || now - _pace[^1].At > PaceSeconds)) _pace.Clear();
        _pace.Add((now, player));
        while (_pace.Count > 2 && now - _pace[1].At >= PaceSeconds) _pace.RemoveAt(0);
    }

    private (double X, double Y) PlayerPace(double now)
    {
        if (_pace.Count < 2) return default;
        var (first, last) = (_pace[0], _pace[^1]);
        double seconds = last.At - first.At;
        // She stands: no pace, however fast she came. A walk of 37 cells a second stays on one cell for up to 38 ms, so one look at the same
        // cell is no stand (each such look had the pack behind her stop for a tick).
        int same = _pace.Count - 1;
        while (same > 0 && _pace[same - 1].Cell == last.Cell) same--;
        if (seconds <= 0 || last.At - _pace[same].At > StandsAfterSeconds) return default;
        var pace = ((last.Cell.X - first.Cell.X) / seconds, (last.Cell.Y - first.Cell.Y) / seconds);
        return Math.Sqrt(pace.Item1 * pace.Item1 + pace.Item2 * pace.Item2) <= FastestPace ? pace : default;
    }

    private bool PlayerMoves(double now) => PlayerPace(now) != default;

    // Where a moving player will be when the next decision is due, as far as the ground there is open and in a clear line from her.
    private (int X, int Y) PlayerAhead((int X, int Y) player, double now)
    {
        var (x, y) = PlayerPace(now);
        if (!ChaseLegsJoin || (x, y) == default) return player;
        (int X, int Y) ahead = ((int)Math.Round(player.X + x * LeadSeconds), (int)Math.Round(player.Y + y * LeadSeconds));
        return ahead == player || WayBlockedAt(player, ahead) is null ? ahead : player;
    }

    /// <summary>A monster whose leg ends near a player who stands decides at once too: it strikes, walks on or stops there (env <c>Game_POE2_LEG_END_DECIDES</c>, on
    /// unless "0": then it stops there and waits for its next decision, up to a quarter of a second). Officially 97 % of the actions after a walk begin out of it.</summary>
    public static bool LegEndDecides { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LEG_END_DECIDES") != "0";

    // Whether the monster, whose leg is over, is asked for the next one now instead of being stopped: once for each leg, and only when that
    // leg brought it on (one that a body holds really stands).
    private bool DecidesAtLegEnd(int i, MonsterState s, (int X, int Y) player, double now)
    {
        if (!ChaseLegsJoin || !s.Aggro || !s.Walk.Walking || now < s.Walk.Arrive || now < s.FreeAt || _playerLife <= 0 || s.LegAsked == s.Walk.Arrive
            || s.NextDecision > now + 1.5 * DecisionSeconds) return false;      // (told to wait longer than decisions are apart: it waits)
        s.LegAsked = s.Walk.Arrive;
        return s.Walk.CameOn(now) && (LegEndDecides && !_bosses.ContainsKey(i) || BossStraightOn && _bosses.TryGetValue(i, out var b) && b.Approach is not null || PlayerMoves(now) || Distance(s.Walk.Cell(now), player) > MonsterReach(i, s.Target) + SpreadCells);
    }

    // The same for one who walks with the player (a minion, the copy of her, a pet): asked once for each leg, and only while she moves.
    private bool WalksOnAtLegEnd(MonsterWalk walk, ref double asked, double now)
    {
        if (!ChaseLegsJoin || !walk.Walking || now < walk.Arrive || asked == walk.Arrive) return false;
        asked = walk.Arrive;
        return walk.CameOn(now) && PlayerMoves(now);
    }

    // Whether an action that names her and starts from up to `far` cells begins at once in the client too, when the monster comes walking and she
    // walks on: its object is up to a cell behind there, and she a cell further on. Else the client takes the action, but walks its object after her until
    // its own range test holds (Rathbreaker, 2026-12-27: told at 16 cells of 16, it ran on for 0.13 to 0.17 s and struck five cells from here).
    // The one cell each is ours, from those records.
    private bool InReachToo(int i, (int X, int Y) at, (int X, int Y) foe, double far, double now)
    {
        var walk = _monsterStates[i].Walk;
        if (!ChaseLegsJoin || !walk.Walking || foe != Walk.Cell(now) || PlayerPace(now) is var pace && pace == default) return true;
        var (behind, on) = (Unit(walk.Direction.X, walk.Direction.Y) ?? default, Unit(pace.X, pace.Y) ?? default);
        if (Distance(at, foe) <= NearestCells(i) + 1) return true;     // it comes no nearer
        double x = foe.X + on.X - (at.X - behind.X), y = foe.Y + on.Y - (at.Y - behind.Y);
        return Math.Sqrt(x * x + y * y) <= far;
    }

    // The nearest a chase leads to the player: a cell from where the two bodies touch.
    private int NearestCells(int i) => MonsterBody(i).Size + Poe2ClientReach.Player.Size + 1;

    // Ours: how short a leg may get so that it ends outside the others' bodies, and by which angles it is turned when that is not enough.
    private const double ShortestFreeLeg = 8;
    private static readonly double[] FreeTurns = [0, 15, -15, 30, -30, 45, -45, 60, -60];

    // A chase's next leg that ends in the body of another monster ends before it, or beside it. The client's search has no way to a cell inside a body,
    // and where it then leads hangs on each cell of each body: a pack that ran one behind the other ended up to 34 cells apart
    // (the lab's dead_boss, 2026-12-27, 12:57:44 to 12:57:58). A body it already stands in is left out, and hers: she runs on.
    private (int X, int Y) FreeLeg(int i, (int X, int Y) at, (int X, int Y) leg, double now)
    {
        if (!WideWay || leg == at || WalkArea is not { } area || !MonsterBodiesEnabled) return leg;
        int size = MonsterBody(i).Size, walls = MonsterBody(i).ObjectSize;
        var her = Walk.Peek(now).Cell;
        var bodies = BodiesRound(i, now);
        bodies.RemoveAll(b => (b.X, b.Y) == her || Poe2Bodies.Blocks(at, size, b));
        double far = Distance(at, leg), longest = Math.Min(far, MonsterWalk.DirectionLength * (double)MonsterWalk.UnitsToCells);
        double way = Math.Atan2(leg.Y - at.Y, leg.X - at.X);
        (int X, int Y) End(double cells, double turn) => (at.X + (int)Math.Round(Math.Cos(way + turn) * cells), at.Y + (int)Math.Round(Math.Sin(way + turn) * cells));
        if (!Poe2Bodies.Blocked(End(longest, 0), size, bodies)) return leg;
        foreach (double turn in FreeTurns)
            for (double cells = longest; cells >= Math.Min(ShortestFreeLeg, longest); cells -= 2)
                if (End(cells, turn * Math.PI / 180) is var end && area.Walk(end.X, end.Y) > walls && !Poe2Bodies.Blocked(end, size, bodies)
                    && (turn == 0 || WayBlockedAt(at, end) is null)) return end;
        return leg;
    }

    // One that has all but caught up with a player who runs away from it runs on with her for the shortest leg. Officially a pack behind her
    // stops 3.9 times a walked minute, ours stopped 15.6 times: each time for the tick until she was far enough again. Null: it stands.
    private (int X, int Y)? RunsAlong(MonsterState s, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var (x, y) = PlayerPace(now);
        if ((x, y) == default || x * (player.X - at.X) + y * (player.Y - at.Y) <= 0) return null;
        // Towards where she will be in two decisions, so that it stays behind her and not beside her.
        double dx = player.X + x * 2 * LeadSeconds - at.X, dy = player.Y + y * 2 * LeadSeconds - at.Y, far = Math.Sqrt(dx * dx + dy * dy);
        double cells = Math.Min(far, Math.Ceiling(s.Walk.Speed * ShortestLegSeconds) + 1);
        (int X, int Y) on = (at.X + (int)Math.Round(dx / far * cells), at.Y + (int)Math.Round(dy / far * cells));
        return WayBlockedAt(at, on) is null ? on : null;
    }

    // Whether the next leg is not worth it: the monster has caught up with a player who moves, and stands until its next decision.
    private bool TooShortALeg(MonsterState s, (int X, int Y) target, double now) =>
        ChaseLegsJoin && s.Walk.Walking && now >= s.Walk.Arrive && PlayerMoves(now)
        && Distance(s.Walk.Cell(now), target) < s.Walk.Speed * ShortestLegSeconds;
}
