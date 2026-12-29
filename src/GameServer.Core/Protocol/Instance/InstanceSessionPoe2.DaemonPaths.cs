using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The way of a boss's move daemons: the integer columns of the client's MoveDaemon table for one skill. The client does not read them (its
/// action only aims, <see cref="World.MoveDaemonData"/>), so what each means is inferred from the rows themselves: speed × a round number of seconds is the
/// distance (33 / 99, 25 / 75); the count × the angle step is a full turn (6 × 60, 5 × 72, 3 × 120); six targets that start at −25 with a side step of 10
/// lie evenly about the middle; of the three that cross, one row is the other's mirror; and 933 ms is the length of the waves' Emerge.
/// </summary>
/// <param name="Variety">The invisible (or modelled) monster whose mere creation shows the look.</param>
/// <param name="Speed">Cells a second (_2), <paramref name="Cells"/> how far (_3; negative: back towards the middle).</param>
/// <param name="Side">Where the first starts beside the boss (_4; positive is his left, our reading), each next <paramref name="SideStep"/> (_9) farther.</param>
/// <param name="Ahead">How far ahead it starts (_8), <paramref name="AngleStep"/> the turn between two (_7, degrees), <paramref name="Turn"/> the turn of
/// all (_11, positive to his right).</param>
/// <param name="DelayMs">How long it stands before it moves (_12), when the clip has no <c>move_daemons</c> event.</param>
/// <param name="TurnRate">How far it turns towards the player each client tick (_32 with _31 set; radians and 30 ticks a second are our reading).</param>
/// <param name="Band">How near it must pass to strike (cells). The Vaal statue's lasers: the width of their own shape (GeometryAttack 1478). The others: ours.</param>
/// <param name="Blast">What goes off where they meet (cells; ours, the radius the move had).</param>
/// <param name="AtTarget">Placed round the target's cell, not the boss's (the ring that closes in; ours).</param>
/// <param name="FasterPercent">By how much its speed changes evenly within <paramref name="FasterMs"/> (_35, _36).</param>
/// <param name="Events">The clip's events that each send one (none: its contact).</param>
/// <param name="Owned">Created with the boss as its owner, from whom its .ot takes the height.</param>
/// <param name="OwnHitStays">The move has a blow of its own beside them (the High Priest's staff).</param>
/// <param name="Own">The daemon strikes by a skill of its own, not by the move's hit.</param>
public sealed record DaemonPathPoe2(string Skill, string Variety, int Count, double Speed, double Cells, double Side = 0, double SideStep = 0,
    double Ahead = 0, double AngleStep = 0, double Turn = 0, int DelayMs = 0, double TurnRate = 0, double Band = 5, double Blast = 0, bool AtTarget = false,
    double FasterPercent = 0, int FasterMs = 0, string[]? Events = null, bool Owned = false, bool OwnHitStays = false, DaemonSkillPoe2? Own = null)
{
    const string Fire = "Metadata/Monsters/InvisibleFire/";
    internal const string Laser = Fire + "MDVaalBossStatueLaserTarget", CrossingLaser = Fire + "MDVaalBossStatueLaserCrissCrossTarget",
        Ball = Fire + "MDVaalBossStatueBallLightning";

    static readonly DaemonPathPoe2 Six = new("MDVaalBossStatueFrontToBack", Laser, 6, 50, 60, Side: -25, SideStep: 10, Ahead: 30, DelayMs: 1000, Band: 3);
    static readonly DaemonPathPoe2 Holy = new("MDTwilightOrderHighPriestLaserLeft9", Fire + "MDTwilightOrderHighPriestLaser", 9, 50, 110, Side: 10, SideStep: 8, Ahead: 5, Band: 3, Owned: true, OwnHitStays: true);
    static readonly DaemonPathPoe2 Demon = Holy with { Skill = "MDTwilightOrderHighPriestDemonLaserLeft9", Variety = Fire + "MDTwilightOrderHighPriestDemonLaser", Speed = 60 };
    static readonly DaemonPathPoe2 Lava = new("MDForgeBossWaves1", Fire + "MDGoldCrushLavaSunder", 1, 35, 800, Side: -25, DelayMs: 933);
    static readonly DaemonPathPoe2 Blade = new("MDGemlingBossWhirlingBlade", "Metadata/Monsters/GemlingPetMiniboss/WhirlingBlade", 1, 70, 150, TurnRate: 0.05, Band: 4,
        FasterPercent: -20, FasterMs: 15000);

    // By the move a boss starts. An action that has no daemon of its own runs those its name belongs to.
    static readonly Dictionary<string, DaemonPathPoe2[]> ByMove = new(StringComparer.Ordinal)
    {
        // The Vaal statue (rows 6 to 10, 14): Zicoatl and his copies on the maps.
        ["MDVaalBossStatueFrontToBack"] = [Six],
        ["MDVaalBossStatueLeftRightCombo"] = [Six with { Skill = "MDVaalBossStatueLeftRightCombo" }],
        ["MDVaalBossStatueFocusExplosion"] = [new("MDVaalBossStatueFocusExplosion", Laser, 6, 50, -60, Ahead: 60, AngleStep: 60, Turn: 30, DelayMs: 1000, Band: 3, Blast: 10, AtTarget: true)],
        ["EASVaalBossStatueLaserCrisCross"] =
        [
            new("MDVaalBossStatueCrisCross", CrossingLaser, 3, 50, 75, SideStep: 10, Ahead: 20, Turn: 30, DelayMs: 500, Band: 3),
            new("MDVaalBossStatueCrisCross2", CrossingLaser, 3, 50, 75, Side: -20, SideStep: 10, Ahead: 20, Turn: -30, DelayMs: 500, Band: 3),
        ],
        ["MDVaalBossStatueBallLightning"] = [new("MDVaalBossStatueBallLightning", Ball, 1, 50, 75, DelayMs: 1000)],
        // Mektul (rows 41, 42, 46, 47), Jamanra (49, 35, 36).
        ["MDForgeBossWaves1"] = [Lava],
        ["MDForgeBossWaves2"] = [Lava with { Skill = "MDForgeBossWaves2", Side = 8 }],
        ["MDForgeBossWaves3"] = [Lava with { Skill = "MDForgeBossWaves3", Side = -8 }],
        ["MDForgeBossWaves4"] = [Lava with { Skill = "MDForgeBossWaves4", Side = 25 }],
        ["MDPerennialKingObsidianBall"] = [new("MDPerennialKingObsidianBall", Fire + "MDPerennialKingObsidianStorm_", 1, 7, 160, TurnRate: 0.015)],
        ["MDPerennialKingObsidianStorm"] = [new("MDPerennialKingObsidianStorm", Fire + "MDPerennialKingObsidianStorm_", 1, 15, 200)],
        ["MDPerennialKingTornado"] = [new("MDPerennialKingTornado", Fire + "MDPerennialKingTornado", 1, 12, 300, TurnRate: 0.015)],
        // Phanos (15), Nero (24, 33, 89, 90: which of his nine rows a use takes is the server's; all nine beams here, ours), Caelus (5), the Vermin Lord (69).
        ["MDFallenGodBossFireBeam"] = [new("MDFallenGodBossFireBeam", Fire + "MDFallenGodFIreBeam", 1, 10, 80, TurnRate: 0.075, FasterPercent: 120, FasterMs: 1250)],
        ["EASTwilightOrderHighPriestLasers"] = [Holy, Holy with { Skill = "MDTwilightOrderHighPriestLaserRight9", Side = -10, SideStep = -8 }],
        ["EASTwilightOrderHighPriestDemonLasers"] = [Demon, Demon with { Skill = "MDTwilightOrderHighPriestDemonLaserRight9", Side = -10, SideStep = -8 }],
        // The sword's row has a turn (_32) with the switch beside it (_31) off, as no other single daemon's; that it turns all the same is inferred from
        // its name. It strikes by its monster's one skill.
        ["MDImperialGraveyardKnightTrackingSword"] = [new("MDImperialGraveyardKnightTrackingSword", "Metadata/Monsters/MoveDaemon/MoveDaemonImperialGraveyardKnightTrackingSword", 1, 50, 300, TurnRate: 0.05,
            Own: new("GAImperialGraveyardKnightTrackingSwordSlash", new(1391, Shape: 3, Origin: 2, From: 2, To: 6, Ahead: 100, Radius: 5, Width: 2, Arc: 0, AreaScales: true, LengthScales: true, SizeScales: true)))],
        ["EASRatKingVomitBall"] = [new("MDRatKingVomit", Fire + "MDRatKingVomit", 1, 30, 200, Events: ["vomit"])],
        ["EASRatKingVomitBallStandalone"] = [new("MDRatKingVomitStandalone", Fire + "MDRatKingVomit", 1, 30, 200, Events: ["vomit"])],
        // The maps' and the pinnacle's: blood pool (57), snowball (56), tornadoes (62), whirling blade (65).
        ["MDBloodPriestBossBloodPool"] = [new("MDBloodPriestBossBloodPool", "Metadata/Monsters/VaalMonsters/Living/BloodPriests/BloodPool", 1, 10, 100, TurnRate: 0.02)],
        ["MDIceOwlBossSnowball"] = [new("MDIceOwlBossSnowball", Fire + "MDIcyOwlBossSnowball", 1, 30, 200, TurnRate: 0.02)],
        ["MDSandStormSandTornado"] = [new("MDSandStormSandTornado", Fire + "MDSandStormTornado", 1, 12, 120, DelayMs: 600, TurnRate: 0.05, Events: ["torn1", "torn2", "torn3"])],
        ["MDGemlingBossWhirlingBlade"] = [Blade],
        ["MDGemlingBossWhirlingBladeEmpowered"] = [Blade with { Skill = "MDGemlingBossWhirlingBladeEmpowered" }],
    };

    /// <summary>The Vaal statue's moves without a daemon of their own: six of his laser's spots mark what the server strikes (ours, no data has it).
    /// The barrage bites six times, each at its own place.</summary>
    internal const string Barrage = "EASVaalStatueBossSnakeBarrage", WallToBall = "EGVaalStatueBossWallToBallLasers", TriangleSlam = "GSVaalStatueBossTriangleSlam";
    internal const int Marks = 6;

    public static IReadOnlyList<DaemonPathPoe2> Of(string? move) => move is not null && ByMove.TryGetValue(move, out var paths) ? paths : [];
    public static bool IsMarked(string? move) => move is Barrage or WallToBall or TriangleSlam;
    public static IEnumerable<string> Moves => ByMove.Keys;

    /// <summary>How many of a variety the paths of one move have out at once.</summary>
    public static IEnumerable<(string Variety, int Count)> Needs(string? move) => IsMarked(move) ? [(Laser, Marks)]
        : Of(move).GroupBy(p => p.Variety).Select(g => (g.Key, g.Sum(p => p.Count * (p.Events?.Length ?? 1))));

    // How long the daemons of a move are out, at the most: they stand at most until its action ends, then go their way.
    static double OutSeconds(BossMovePoe2 move) => InstanceSessionPoe2.LaserSpotStaysSeconds + (IsMarked(move.Effect) ? move.DelaySeconds ?? 1
        : Of(move.Effect).Max(p => Math.Max(p.DelayMs / 1000.0, move.ActionSeconds ?? 1) + Math.Abs(p.Cells) / (p.Speed * Math.Min(1, 1 + p.FasterPercent / 100))));

    /// <summary>The script with the daemons its moves need among the monsters kept back: of each variety as many as can be out at once. The data
    /// limits a daemon's skill by its cooldown alone, and some are out for longer (Jamanra's ball: 26 s of 20; the forge's waves: 25 s, four skills
    /// of one variety), so a use must find its own while those of the uses before it still go. No more uses than actions fit in that time.</summary>
    public static BossScriptPoe2 WithDaemons(BossScriptPoe2 script)
    {
        var moves = script.Phases.SelectMany(p => p.Moves).ToList();
        var uses = moves.GroupBy(m => m.Effect).Where(g => Needs(g.Key).Any()).Select(g =>
            (Of: Needs(g.Key).ToList(), Out: g.Max(OutSeconds), Every: g.Min(m => m.CooldownSeconds))).ToList();
        // (One that has them already, from the registry, keeps them as they are.)
        if (uses.Count == 0 || uses.Any(u => u.Of.Any(n => script.Adds.Any(a => a.Variety == n.Variety)))) return script;
        double action = Math.Max(1, moves.Min(m => m.ActionSeconds ?? 1.5));
        var need = uses.SelectMany(u => u.Of.Select(n => (n.Variety, n.Count, u.Out, u.Every))).GroupBy(n => n.Variety).Select(g => (g.Key,
            (int)Math.Min(g.Sum(n => n.Count * (n.Every > 0 ? Math.Floor(n.Out / n.Every) + 1 : 1000.0)), g.Max(n => n.Count) * (Math.Floor(g.Max(n => n.Out) / action) + 1))));
        return script with { Adds = [.. script.Adds, .. need] };
    }

    /// <summary>Where the n-th starts and the way it goes, for a boss at <paramref name="boss"/> who faces <paramref name="target"/>.</summary>
    public ((double X, double Y) At, (double X, double Y) Way) Start(int n, (int X, int Y) boss, (int X, int Y) target)
    {
        double fx = target.X - boss.X, fy = target.Y - boss.Y, length = Math.Sqrt(fx * fx + fy * fy);
        (fx, fy) = length == 0 ? (1, 0) : (fx / length, fy / length);
        var way = Turned((fx, fy), Turn + n * AngleStep);
        // A ring turns as a whole; the ones that cross start beside each other and only their ways are turned (inferred: else they would part).
        var ahead = AngleStep != 0 ? way : (fx, fy);
        double side = Side + n * SideStep;
        var middle = AtTarget ? target : boss;
        return ((middle.X + ahead.Item1 * Ahead - ahead.Item2 * side, middle.Y + ahead.Item2 * Ahead + ahead.Item1 * side), Cells < 0 ? (-way.X, -way.Y) : way);
    }

    static (double X, double Y) Turned((double X, double Y) v, double right)
    {
        double a = -right * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        return (v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    /// <summary>Its speed so long after it began to move.</summary>
    public double SpeedAt(double seconds) => Speed * (1 + (FasterMs == 0 ? 0 : FasterPercent / 100 * Math.Clamp(seconds * 1000 / FasterMs, 0, 1)));
}

/// <summary>The skill a daemon's monster has of its own (monster-skills.json), with its GeometryAttack row. It strikes with that monster's attack, no
/// more often than its attack time.</summary>
public sealed record DaemonSkillPoe2(string Effect, GeometryAttackData Shape);

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a boss's move daemons are shown and strike along their ways (env <c>Game_POE2_LASER_SPOTS=0</c> turns it off:
    /// then such a move strikes as before). Who is kept back for it is settled by the environment, when the scripts are made
    /// (<see cref="BossRegistryPoe2.Add(string, BossScriptPoe2)"/>); a move for which too few are left strikes as before, too.</summary>
    public bool LaserSpots { get; set; } = LaserSpotsAsked;

    // No stored value: the scripts are made before the other static ones of this class are set.
    internal static bool LaserSpotsAsked => Environment.GetEnvironmentVariable("Game_POE2_LASER_SPOTS") != "0";

    /// <summary>How long a spot stays after its last hit, how often a daemon's hit is tested, and how often one that turns is told its next step (ours).</summary>
    internal const double LaserSpotStaysSeconds = 0.3, DaemonHitSeconds = 0.1, DaemonStepSeconds = 0.33;

    // One daemon on its way: from one cell to the next, evenly.
    private sealed class DaemonFlight
    {
        public required int K;
        public required DaemonPathPoe2 Path;
        public (double X, double Y) From, To, Way, Last;
        public double At, Until, Begun, Left, Ready;
        public (double X, double Y) Place(double t)
        {
            double f = Until <= At ? 1 : Math.Clamp((t - At) / (Until - At), 0, 1);
            return (From.X + (To.X - From.X) * f, From.Y + (To.Y - From.Y) * f);
        }
    }

    private static (int X, int Y) CellAt((double X, double Y) p) => ((int)Math.Round(p.X), (int)Math.Round(p.Y));
    private bool OpenAt((double X, double Y) p) => CellAt(p) is { X: >= 0, Y: >= 0 } c && WalkableCell(c.X, c.Y);

    private static double ToSegment((int X, int Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, square = dx * dx + dy * dy;
        double f = square == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / square, 0, 1);
        double x = a.X + dx * f - p.X, y = a.Y + dy * f - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    // A move whose daemons are still out, so that too few are left for another use: he does not begin it, as it would strike with nothing to be seen.
    // (With none kept back at all, the switch put on after the scripts were made, it strikes as before.)
    private bool DaemonsAllOut(string? effect) => LaserSpots && _daemons.Count > 0
        && DaemonPathPoe2.Needs(effect).Any(n => DormantOf(n.Variety).Count < n.Count && _daemons.Any(k => _monsters[k].VarietyId == n.Variety));

    /// <summary>The spots and daemons of a boss's move, when they are shown. True when they strike in the move's place.</summary>
    private bool ShowDaemons(BossContextPoe2 b, BossMoveCastPoe2 cast, bool harmless)
    {
        string? effect = cast.Move.Effect;
        var needs = LaserSpots ? DaemonPathPoe2.Needs(effect).ToList() : [];
        if (needs.Count == 0 || needs.Any(n => b.DormantCount(n.Variety) < n.Count)) return false;
        if (effect == DaemonPathPoe2.Barrage) return ShowBarrage(b, cast);
        if (DaemonPathPoe2.IsMarked(effect))
        {
            MarkUntil(b, MarksOf(b, cast), cast.Start, cast.HitAt);
            return false;
        }
        var paths = DaemonPathPoe2.Of(effect);
        (int Min, int Max)? damage = harmless ? null : cast.Move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line ? cast.Damage : cast.Move.SpellHit?.Invoke(b);
        RunDaemons(b, cast, paths, damage);
        return damage is not null && !paths.Any(p => p.OwnHitStays);
    }

    private void MarkUntil(BossContextPoe2 b, IEnumerable<(int X, int Y)> places, double from, double hit)
    {
        foreach (var place in places)
            b.Schedule(from, t =>
            {
                if (b.WakeDaemon(DaemonPathPoe2.Laser, place, t) is not var (k, sent)) return [];
                b.Schedule(hit + LaserSpotStaysSeconds, end => b.ReleaseDaemon(k, end));
                return sent;
            });
    }

    // Six places in the shape the server strikes: along a line, else round its middle.
    private List<(int X, int Y)> MarksOf(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double radius = cast.Move.RadiusCells > 0 ? cast.Move.RadiusCells : BossScriptPoe2.DefaultRadiusCells;
        var middle = cast.At;
        if (Poe2GeometryAttack.HitsEnabled && b.SkillData(cast.Move.HitEffect ?? cast.Move.Effect!)?.GeometryShape is { } shape
            && shape.Place(cast.From, cast.At, BossScale(b.Index), cast.ContactAt) is { } placed)
        {
            if (placed.Data.Shape == 3)
                return [.. Enumerable.Range(0, DaemonPathPoe2.Marks).Select(n => (placed.Length * (n + 0.5) / DaemonPathPoe2.Marks) is var far
                    ? CellAt((placed.Centre.X + placed.Direction.X * far, placed.Centre.Y + placed.Direction.Y * far)) : default)];
            if (placed.Data.Shape == 1) (middle, radius) = (placed.Centre, placed.Radius);
        }
        return [middle, .. Enumerable.Range(0, DaemonPathPoe2.Marks - 1).Select(n => n * 2 * Math.PI / (DaemonPathPoe2.Marks - 1)).Select(a =>
            CellAt((middle.X + Math.Cos(a) * radius, middle.Y + Math.Sin(a) * radius)))];
    }

    // The snakes' bites: each strikes the circle of its own row where the clip's contact is; the player is struck once in all, as before (ours).
    private bool ShowBarrage(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        int i = b.Index;
        double rate = MonsterActionSpeed(i, cast.Start) * MonsterAttackSpeed(i, effect: cast.Move.Effect);
        if (b.SkillData(cast.Move.Effect!)?.Animation is not { } key
            || ClockedSwing(_monsters[i], key, cast.From, cast.At, (int)Math.Round(cast.Seconds * rate * 1000), false, cast.Sequence) is not { Source: "contact" } clip
            || clip.ContactsAt.Count < DaemonPathPoe2.Marks || clip.ContactsAt.Any(p => p is null)) return false;
        double radius = b.SkillData("GAVaalStatueBossSnakeBarrage")?.Geometry?.Radius ?? BossScriptPoe2.DefaultRadiusCells;
        bool struck = false;
        for (int n = 0; n < DaemonPathPoe2.Marks; n++)
        {
            var at = clip.ContactsAt[n]!.Value;
            var place = Poe2GeometryAttack.ContactCell(cast.From, (cast.At.X - cast.From.X, cast.At.Y - cast.From.Y), (at.X, at.Y), BossScale(i));
            double bites = cast.Start + clip.ContactsSeconds[n] / rate;
            MarkUntil(b, [place], cast.Start, bites);
            b.Schedule(bites, t =>
            {
                if (struck || !MonsterAlive(i)) return [];
                var hit = b.HitCircle(place, radius, cast.Damage, t).ToList();
                struck = hit.Count > 0;
                return hit;
            });
        }
        return true;
    }

    /// <summary>The daemons of a boss's move: each is created at the clip's contact, stands there (the warning), glides its way (S→C 0x1e0, the
    /// client's own glide) and is removed at its end. The player is struck once in all, by the first that comes near enough, or by the blast where
    /// they meet. One with a skill of its own strikes by that, again and again. <paramref name="damage"/> null: the others only show.</summary>
    private void RunDaemons(BossContextPoe2 b, BossMoveCastPoe2 cast, IReadOnlyList<DaemonPathPoe2> paths, (int Min, int Max)? damage)
    {
        string effect = cast.Move.Effect!;
        int i = b.Index;
        double rate = MonsterActionSpeed(i, cast.Start) * MonsterAttackSpeed(i, effect: cast.Move.Effect);
        double? moves = b.SkillEventSeconds(effect, "move_daemons") is [var m, ..] ? m : null;
        bool struck = false;
        foreach (var path in paths)
        {
            var starts = (path.Events ?? ["contact"]).Select(e => b.SkillEventSeconds(effect, e) is [var s, ..] ? s : (double?)null).OfType<double>().ToList();
            foreach (double begins in starts.Count > 0 ? starts : [(cast.HitAt - cast.Start) * rate])
            {
                double created = cast.Start + begins / rate, waits = moves is { } at && at > begins ? (at - begins) / rate : path.DelayMs / 1000.0;
                for (int k0 = 0; k0 < path.Count; k0++)
                {
                    int n = k0;
                    b.Schedule(created, t =>
                    {
                        // (By where he aims as it is made: his clip may have turned him.)
                        var (from, way) = path.Start(n, cast.From, cast.AimNow);
                        double left = Math.Abs(path.Cells);
                        // One that would start in a wall starts where its way comes out of it.
                        for (; left > 0 && !OpenAt(from); left--) from = (from.X + way.X, from.Y + way.Y);
                        if (left <= 0 || !MonsterAlive(i) || b.WakeDaemon(path.Variety, CellAt(from), t, path.Owned ? MonsterId(i) : null, waits) is not var (k, sent)) return [];
                        double begun = t + waits;
                        var f = new DaemonFlight { K = k, Path = path, From = from, To = from, Last = from, Way = way, Left = left, At = t, Until = begun, Begun = begun };
                        if (damage is not null || path.Own is not null)
                        {
                            b.Schedule(begun + DaemonHitSeconds, next => Look(f, next));
                        }
                        // On its way its type's state is 1 (Jamanra's ball: on_state_move_daemon_1 plays its Idle).
                        b.Schedule(begun, next => [.. _daemons.Contains(k) ? b.SetMonsterState(k, "move_daemon", 1) : [], .. Step(f, next)]);
                        return sent;
                    });
                }
                if (path.Blast > 0 && damage is { } blast)
                {
                    double meets = created + waits + Math.Abs(path.Cells) / path.Speed;
                    var middle = cast.At;
                    b.Schedule(created, _ => { middle = cast.AimNow; return []; });
                    b.Schedule(meets, t =>
                    {
                        if (struck || !MonsterAlive(i)) return [];
                        struck = true;
                        return b.HitCircle(middle, path.Blast, blast, t);
                    });
                }
            }
        }

        // The next part of its way; at a wall, at its end or without its boss it is over.
        IEnumerable<byte[]> Step(DaemonFlight f, double t)
        {
            var here = f.Place(t);
            double speed = f.Path.SpeedAt(t - f.Begun), step = f.Path.TurnRate > 0 || f.Path.FasterMs > 0 ? Math.Min(f.Left, speed * DaemonStepSeconds) : f.Left, open = 0;
            if (f.Path.TurnRate > 0)
            {
                var p = b.PlayerCell(t);
                double turn = Math.Atan2(f.Way.X * (p.Y - here.Y) - f.Way.Y * (p.X - here.X), f.Way.X * (p.X - here.X) + f.Way.Y * (p.Y - here.Y));
                double most = f.Path.TurnRate * 30 * DaemonStepSeconds, a = Math.Atan2(f.Way.Y, f.Way.X) + Math.Clamp(turn, -most, most);
                f.Way = (Math.Cos(a), Math.Sin(a));
            }
            while (open < step && OpenAt((here.X + f.Way.X * Math.Min(step, open + 1), here.Y + f.Way.Y * Math.Min(step, open + 1)))) open = Math.Min(step, open + 1);
            if (open <= 0 || !MonsterAlive(i))
            {
                var last = Strikes(f, t).ToList();
                (f.From, f.To, f.At, f.Until, f.Left) = (here, here, t, t, 0);
                b.Schedule(t + LaserSpotStaysSeconds, end => b.ReleaseDaemon(f.K, end));
                return last;
            }
            f.Left = open < step ? 0 : f.Left - open;
            (f.From, f.To, f.At, f.Until) = (here, (here.X + f.Way.X * open, here.Y + f.Way.Y * open), t, t + open / Math.Max(1, speed));
            b.Schedule(f.Until, next => Step(f, next));
            return GlideDaemon(f.K, CellAt(f.To), f.Until - t, t);
        }

        IEnumerable<byte[]> Look(DaemonFlight f, double t)
        {
            if (struck || !_daemons.Contains(f.K) || f.Left <= 0 && t > f.Until + DaemonHitSeconds) return [];
            b.Schedule(t + DaemonHitSeconds, next => Look(f, next));
            return Strikes(f, t);
        }

        IEnumerable<byte[]> Strikes(DaemonFlight f, double t)
        {
            var (was, here) = (f.Last, f.Place(t));
            f.Last = here;
            if (f.Path.Own is { } own) return StrikesByItself(f, own, was, here, t);
            if (struck || damage is not { } blow || !MonsterAlive(i) || ToSegment(b.PlayerCell(t), was, here) > f.Path.Band + AreaToPlayer) return [];
            struck = true;
            return BossHitPlayer(i, _ => true, blow, t);
        }

        // The daemon's own attack: its shape from every cell it has come over since the last look, along its way.
        IEnumerable<byte[]> StrikesByItself(DaemonFlight f, DaemonSkillPoe2 own, (double X, double Y) was, (double X, double Y) here, double t)
        {
            if (t < f.Ready || !MonsterAlive(i) || _monsters[f.K].Attack is not { } attack) return [];
            double dx = here.X - was.X, dy = here.Y - was.Y;
            int cells = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy));
            var way = cells > 0 ? (dx, dy) : f.Way;
            var player = b.PlayerCell(t);
            bool Takes(int n)
            {
                var at = CellAt(cells == 0 ? here : (was.X + dx * n / cells, was.Y + dy * n / cells));
                return Poe2GeometryAttack.Place(own.Shape, at, player, way, 1, BossScale(f.K)) is { } cast
                    && Poe2GeometryAttack.Contains(cast, player, Poe2ClientReach.Player.TargetingSize);
            }
            if (!Enumerable.Range(0, cells + 1).Any(Takes)) return [];
            f.Ready = t + attack.AttackMs / 1000.0;
            (int, int) blow = (Math.Max(1, (int)Math.Round(attack.MinimumDamage * Poe2Bosses.HitRescale)), Math.Max(1, (int)Math.Round(attack.MaximumDamage * Poe2Bosses.HitRescale)));
            return WithBossHit(own.Effect, () => BossHitPlayer(f.K, _ => true, blow, t, skill: own.Effect));
        }
    }

    // The k-th daemon glides to a cell in so many seconds, whatever its variety's own speed (S→C 0x1e0).
    private List<byte[]> GlideDaemon(int k, (int X, int Y) to, double seconds, double now)
    {
        if (!_daemons.Contains(k) || _dormant[k]) return [];
        _monsterStates[k].Walk.Place(to, now);
        return [InstanceMovementPoe2.MoveTo(MonsterId(k), to.X, to.Y, (float)seconds)];
    }
}
