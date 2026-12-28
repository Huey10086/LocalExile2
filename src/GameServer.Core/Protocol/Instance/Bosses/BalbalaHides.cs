namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Balbala's "Hide and Seek": she fades away (disappear_01, 1 s), stands still at the edge of the arena, the better seen the nearer the player is, and as she
/// is found she slams the ground under herself.
/// <para>From the client: the skills BalbalaHideAndSeekDisappear (cooldown 40 s, which her .ot starts at the slam's contact), ...Slam and ...SlamImpact with its shape
/// and damage, the states visible (0: no mesh) and hiding (1: fade_by_player_dist.epk), stance4 (Idle disappear_idle_01, GroundSlam disappear_slam_01), the slam's
/// contact at 0.931 s of 2.5. From guides: from 90 % of her life, the edge of the arena, that being found ends it. OURS: found means within
/// <see cref="FoundWithin"/> cells; that she ends it herself after <see cref="HidesAtMost"/> s; up to <see cref="EdgeCells"/> cells from her place; that hits
/// reach her while she hides. Not made: the poison gas that spreads from the middle (her BalbalaFog, not among the server's monsters), so nothing hurts meanwhile.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string BalbalaVanishes = "BalbalaHideAndSeekDisappear", BalbalaFound = "BalbalaHideAndSeekSlam";
    const string BalbalaImpact = "BalbalaHideAndSeekSlamImpact";
    internal const double FoundWithin = 14, HidesAtMost = 25;
    const double FadeSeconds = 1, SlamContact = 0.931, SlamSeconds = 2.5, LooksEvery = 0.2;
    const int EdgeCells = 40, FromTheWall = 4;

    static BossMovePoe2 HideAndSeek => BossMovePoe2.Custom(BalbalaVanishes, (b, cast) =>
    {
        double hidden = cast.Start + FadeSeconds, until = hidden + HidesAtMost;
        b.Busy(hidden + LooksEvery);
        b.Schedule(hidden, t =>
        {
            if (!b.MonsterAlive(b.Index)) return [];
            b.Busy(t + 2 * LooksEvery);
            b.Schedule(t + LooksEvery, Looks);
            return [.. b.SetState("visible", 0), .. b.StandAt(HidingPlace(b, t), t), .. b.BasicAction(b.Index, "ChangeToStance4", t, 0), .. b.SetState("hiding", 1), .. b.SetState("visible", 1)];
        });
        return [];

        IEnumerable<byte[]> Looks(double t)
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var (at, player) = (b.Cell(t), b.PlayerCell(t));
            if (t < until && Math.Sqrt(Math.Pow(at.X - player.X, 2) + Math.Pow(at.Y - player.Y, 2)) > FoundWithin)
            {
                b.Busy(t + 2 * LooksEvery);
                b.Schedule(t + LooksEvery, Looks);
                return [];
            }
            b.Busy(t + SlamSeconds);
            b.Schedule(t + SlamContact, now =>
            {
                b.StartCooldown(BalbalaVanishes, now);
                if (!b.MonsterAlive(b.Index) || b.SkillData(BalbalaImpact) is not { } impact) return [];
                double more = 1 + impact.Multiplier / 10000.0;
                b.HitGeometry(impact, b.Cell(now), b.Cell(now), ((int)(b.Hit.Min * more), (int)(b.Hit.Max * more)), now);
                return [b.TriggeredPart(BalbalaImpact, b.Cell(now))];
            });
            b.Schedule(t + SlamSeconds, now => b.MonsterAlive(b.Index) ? b.BasicAction(b.Index, "ChangeToStance1", now, 0).ToList() : []);
            return [.. b.SetState("hiding", 0), .. b.Action(BalbalaFound, at, t, SlamSeconds)];
        }
    }, weight: 6, cooldown: 40) with { ActionSeconds = FadeSeconds, OwnClock = true, OpensBelow = 0.9 };

    // One of the farthest places she can stand at, seen from where she stood at the start, and not beside the player.
    static (int X, int Y) HidingPlace(BossContextPoe2 b, double now)
    {
        var (from, player) = (b.Spawn, b.PlayerCell(now));
        var places = new List<(int X, int Y)>();
        for (int n = 0; n < 16; n++)
        {
            double angle = 2 * Math.PI * n / 16;
            for (int r = EdgeCells; r > 2 * FromTheWall; r -= 2)
            {
                (int X, int Y) wall = (from.X + (int)Math.Round((r + FromTheWall) * Math.Cos(angle)), from.Y + (int)Math.Round((r + FromTheWall) * Math.Sin(angle)));
                (int X, int Y) cell = (from.X + (int)Math.Round(r * Math.Cos(angle)), from.Y + (int)Math.Round(r * Math.Sin(angle)));
                if (!b.Walkable(cell.X, cell.Y) || !b.StraightWay(from, wall) && !(r <= 2 * FromTheWall + 2 && b.StraightWay(from, cell))) continue;
                places.Add(cell);
                break;
            }
        }
        double Off((int X, int Y) c) => Math.Sqrt(Math.Pow(c.X - player.X, 2) + Math.Pow(c.Y - player.Y, 2));
        var far = places.Where(c => Off(c) > 2 * FoundWithin).ToList();
        return far.Count > 0 ? far[b.Random.Next(far.Count)] : places.Count > 0 ? places.MaxBy(Off) : b.Cell(now);
    }

    // A boss that is put at another place at once, not seen on the way.
    internal byte[] StandBossAt(int i, (int X, int Y) cell, double now)
    {
        _monsterStates[i].Walk.Place(cell, now);
        if (_bosses.TryGetValue(i, out var b)) b.OtherStance = true;
        return InstanceMovementPoe2.Teleport(MonsterId(i), cell.X, cell.Y);
    }

    internal void StartBossCooldown(int i, string effect, double now)
    {
        if (_bosses.TryGetValue(i, out var b) && b.Script.Phases.SelectMany(p => p.Moves).FirstOrDefault(m => m.Effect == effect) is { } move) StartsCooldown(b, move, now);
    }
}
