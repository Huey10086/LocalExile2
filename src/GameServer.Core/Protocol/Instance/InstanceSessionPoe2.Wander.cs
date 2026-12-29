using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters that have not noticed the player (PORTING-POE2.md, "Before a monster notices her"). Recorded once on the official server (1.0.1, 27 Dec 2026,
/// 584 walks): nearly every kind takes short walks about the place it was made at, 0.7 of its speed (the stat it is sent, movement_velocity −3000, stays while
/// it stands and is taken back when it notices her), and begins to chase from its variety's MinAgroRange (193 packs, median 1.02 of it), not MaxAgroRange.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether they wander (env <c>Game_POE2_WANDER</c>, on unless "0").</summary>
    public static bool Wanders { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WANDER") != "0";

    /// <summary>Whether they notice her from MinAgroRange (env <c>Game_POE2_NOTICE_MIN</c>, on unless "0": from MaxAgroRange, as before).</summary>
    public static bool NoticeFromMin { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_NOTICE_MIN") != "0";

    /// <summary>Whether only those walk whose way is long enough and which are not kinds that keep their place (env <c>Game_POE2_WANDER_RECORDED</c>, on unless "0": all,
    /// however short the way). Recorded on the official server, 28 Dec, 1.0.1: of 1,341 such walks none is under 4 cells, and the 20 kinds whose Pathfinding is immobile
    /// began none in 1,098 s, the bloom serpents in the ground none in 746 s (134 of them). The client does not carry out most of those under 3 cells, nor any of a
    /// buried burrower's: ours then stood elsewhere on the server.</summary>
    public static bool WandersAsRecorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WANDER_RECORDED") != "0";

    // The shortest recorded walk, in cells. BloomSerpentEmerge1 bears no mark of its own in the data: named as recorded.
    private const double ShortestWander = 4;
    private const string WaitsInTheGround = "Metadata/Monsters/SnakeFlowerMan/BloomSerpentEmerge1";

    /// <summary>The share of its speed a monster that wanders walks at (recorded).</summary>
    public const double WanderSpeed = 0.7;

    // Fitted to the recorded walks: one that stands begins one with 0.17 a second, however long it has stood; their lengths (a tenth under 6, half under 13, a
    // tenth over 23 cells) are those between random places of a disc of 16 cells; as many began at 200 to 250 cells from her as at 150 (one in 12 s of standing), and the official server shows none beyond about 290.
    private const double WandersPerSecond = 0.17, WanderRadius = 16, WanderFrom = 290;
    private const int WanderTries = 6;     // ours

    // Those that have begun to: they are slow until they notice her.
    private readonly HashSet<int> _wandered = [];
    private readonly Random _wanderRandom;

    private double WanderPace(int i) => _wandered.Contains(i) && !_monsterStates[i].Aggro ? WanderSpeed : 1;

    /// <summary>From how far the variety notices the player.</summary>
    internal static int NoticeRange(Poe2Monsters.Variety v) => NoticeFromMin && v.MinAgroRange > 0 ? v.MinAgroRange : v.MaxAgroRange;

    private IEnumerable<byte[]> Wander(int i, MonsterState s, (int X, int Y) at, double toPlayer, double now)
    {
        if (!Wanders || _walkable is not { } walkable || s.Walk.Walking || now < s.FreeAt || toPlayer > WanderFrom
            || _monsters[i] is not { Variety: { MovementSpeed: > 0 } variety } monster || monster.Object.Held is not null
            || WandersAsRecorded && (monster.Kit is { Immobile: true } || monster.VarietyId == WaitsInTheGround)
            || _wanderRandom.NextDouble() >= 1 - Math.Exp(-WandersPerSecond * DecisionSeconds)) yield break;
        for (int k = 0; k < WanderTries; k++)
        {
            double far = WanderRadius * Math.Sqrt(_wanderRandom.NextDouble()), turn = _wanderRandom.NextDouble() * 2 * Math.PI;
            var goal = (X: (int)Math.Round(monster.Object.GridX + far * Math.Cos(turn)), Y: (int)Math.Round(monster.Object.GridY + far * Math.Sin(turn)));
            if (goal == at || !WayOpen(walkable, i, at, goal)) continue;
            goal = FreeLeg(i, at, goal, now);
            if (goal == at || WandersAsRecorded && Distance(at, goal) < ShortestWander) continue;
            if (_wandered.Add(i)) foreach (var m in TellMonsterSpeed(i, now)) yield return m;
            s.Walk.Speed = Math.Max(1, variety.MovementSpeed) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            if (s.Walk.Go(goal, now, MonsterCorrectionSeconds) is { } order) yield return SendWalk(MonsterId(i), s.Walk, order, now);
            yield break;
        }
    }

    // It has noticed her: its own speed again, told before its first leg.
    private IEnumerable<byte[]> WanderEnds(int i, double now) => _wandered.Remove(i) ? TellMonsterSpeed(i, now) : [];

    // The straight way, wide enough for its body.
    private bool WayOpen(Func<int, int, bool> walkable, int i, (int X, int Y) from, (int X, int Y) to)
    {
        int walls = MonsterBody(i).ObjectSize, steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        for (int k = 1; k <= steps; k++)
        {
            int x = from.X + (int)Math.Round((to.X - from.X) * k / (double)steps), y = from.Y + (int)Math.Round((to.Y - from.Y) * k / (double)steps);
            if (!walkable(x, y) || WalkArea is { } area && area.Walk(x, y) <= walls) return false;
        }
        return true;
    }
}
