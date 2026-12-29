namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Devourer's fight as one recording of the official server shows it (one fight, 27 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Devourer as
/// recorded"). Every number marked "recorded" comes from that single fight; what it leaves open is said where it is used.
/// <c>Game_POE2_DEVOURER_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class DevourerRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DEVOURER_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    const string BurrowSpam = "MudBurrowerBurrowSpam", EpicBurrow = "MudBurrowerEpicBurrowNoRetarget", EpicSlam = "MudBurrowerEpicBurrowTriggerGA",
        Goop = "MudBurrowerGoopGT", Spray = "MPAMudBurrowerSprayProj", SpraySplash = "GAMudBurrowerSpraySmallImpact",
        TailSlam = "MudBurrowerTailSlamGA", TailSlamFar = "MudBurrowerTailSlamFarGA";

    // The whole arena is in reach of a boss that cannot walk (its far side is 137 cells from where he waits).
    const double DevourerArena = 155;

    // The game's room file places these: 28 points on the arena's edge, three in its middle. Recorded: each of his 16 burrows ended on one of them.
    const string EdgePoint = "MarkerSerialized", MiddlePoint = "MarkerSerialized2";

    // Recorded: no burrow was shorter (54 to 118 cells).
    const double LeastBurrowCells = 54;

    // The farthest the client lets him go: MinotaurBurrow's longest distance (1.0.1 client, table 0x1438917c0, slot +0x278, 0x141d6ed10) is 125 cells for the
    // skill's art variation 6, else 100, less the one cell a place needs. His is the 125: officially the longest of 16 was 118. Told 130 the client drops the action and
    // he slides over in his idle clip (our client, 29 Dec).
    const double MostBurrowCells = 124;

    /// <summary>Whether his burrow stays within what the client plays (env <c>Game_POE2_BURROW_REACH</c>, on unless "0").</summary>
    public static bool BurrowReach { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BURROW_REACH") != "0";

    // What a fight has had so far.
    sealed class DevourerFight
    {
        /// <summary>Where the bodies of his burrows stick out of the ground, the oldest first.</summary>
        public readonly Queue<((int X, int Y) At, uint Id, double Made)> Bodies = new();
        /// <summary>The holes in the ground.</summary>
        public readonly List<((int X, int Y) At, uint Id)> Holes = [];
        public double NextTail = double.NaN;
        public IReadOnlyList<(int X, int Y)>? Edge, Middle;
    }

    static DevourerFight PlacesOf(BossContextPoe2 b)
    {
        var fight = b.Keeps<DevourerFight>();
        fight.Edge ??= b.Markers(EdgePoint, DevourerArena);
        fight.Middle ??= b.Markers(MiddlePoint, DevourerArena);
        return fight;
    }

    // Without the arena's points (another arena, a test) he burrows to her, as before.
    static bool HasPlaces(BossContextPoe2 b) => PlacesOf(b) is { Edge.Count: > 0, Middle.Count: > 0 };
    static bool InTheMiddle(BossContextPoe2 b, (int X, int Y) at) => HasPlaces(b) && PlacesOf(b).Middle!.Any(m => CellsBetween(m, at) <= 3);

    static double CellsBetween((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // One of the points at random. (Recorded: neither the nearest to her nor to him; that it is a plain draw is ours.)
    static (int X, int Y)? BurrowsTo(BossContextPoe2 b, (int X, int Y) at, bool middle)
    {
        if (!HasPlaces(b)) return null;
        var all = middle ? PlacesOf(b).Middle! : PlacesOf(b).Edge!;
        var near = BurrowReach && all.Where(p => CellsBetween(p, at) <= MostBurrowCells).ToList() is { Count: > 0 } played ? played : all;
        var far = near.Where(p => CellsBetween(p, at) >= LeastBurrowCells).ToList();
        return far.Count > 0 ? far[b.Random.Next(far.Count)] : near.MaxBy(p => CellsBetween(p, at));
    }

    static BossScriptPoe2 DevourerRecorded => DevourerByGuides with
    {
        // Recorded: clip after clip (within 0.04 s), but for four of 48 times, when he stood for 0.56 to 0.76 s.
        Rest = random => random.Next(12) == 0 ? 0.56 + 0.2 * random.NextDouble() : 0,
        // Recorded: one tail at a time, at most eleven grubs alive.
        Adds = [(DevourerTail, 1), (DevourerGrub, 16)],
        // Recorded: 522 life at level 3, which is 24 x its 75 % x the 29 of MonsterUnique2.
        UniqueAdds = [DevourerTail],
        // Recorded: the first hole is there as he comes up for the fight.
        OnAggro = (b, now) => Hole(b, b.Cell(now), DevourerHole, HoleClears, now),
        // From the body's type file: on_or_create_state_dead_1.
        OnDeath = (b, _) => [.. PlacesOf(b).Bodies.SelectMany(p => b.PropState(p.Id, "dead", 1))],
        Phases = [new BossPhasePoe2("head") { Moves = DevourerRecordedMoves }],
    };

    // The weights are ours, set so that the shares come out as recorded: at the edge, with all of them ready, the burrow in a quarter to a third of his
    // choices, the Eruption in half, the spray in half. Never recorded and as they were: the bite, the left cleave and the head's slam (she stayed away).
    static BossMovePoe2[] DevourerRecordedMoves =>
    [
        BossMovePoe2.Melee("MeleeMudBurrowerBite", weight: 3) with { Use = (b, cast) => BodiesPlay(b, "bite", BiteSeconds, cast.Start) },
        BossMovePoe2.Melee("MeleeMudBurrowerLeftCleave", weight: 2),
        BossMovePoe2.Melee("MeleeMudBurrowerRightCleave", weight: 2),
        // His main attack (33 of 57): from 39 to 93 cells, the shot 120 to 130 cells a second.
        BossMovePoe2.Projectile("MPAMudBurrowerBloodProj", rangeCells: DevourerArena, speedCells: 130, weight: 3),
        // From the edge only (nine of nine), to another point of the edge; the first action after each return to the edge (three of three).
        BossMovePoe2.Circle(BurrowSpam, radiusCells: 10, delaySeconds: 1.4, weight: 1, cooldown: 3, at: BossAim.Target)
            .Striking(besides: true, new BossPartPoe2("GAMudBurrowerDivePush", "dive_push") { Damage = _ => InstanceSessionPoe2.PlayerKnockback ? (0, 0) : null })
            .Tune(max: DevourerArena).Body().LeavingBody() with
            {
                Submerges = true,
                Goes = (b, at) => BurrowsTo(b, at, middle: false),
                When = (b, now) => !InTheMiddle(b, b.Cell(now)),
            },
        // By turns to the middle and back to the edge (seven of seven); in the middle the barrage follows (four of four), at the edge the burrow.
        Eruption(toMiddle: true, then: Goop),
        Eruption(toMiddle: false, then: BurrowSpam),
        BossMovePoe2.Cone("GAMudBurrowerHeadSlam", rangeCells: 25, halfAngle: 35, delaySeconds: 1.6, weight: 1, cooldown: 12).Tune(max: 30),
        // From the middle only, at 35 to 64 cells (its row's points: 10 to 70); each ball that meets her strikes (recorded: eight to twelve of the 14).
        (BossMovePoe2.Cone(Goop, rangeCells: 45, halfAngle: 60, delaySeconds: 1.2, weight: 1, cooldown: 16) with { DamageMore = 0.35 })
            .Triggered(radiusCells: 8, explosion: "GAMudBurrowerGoopSmallImpact").Tune(max: 70) with
            {
                EachPointStrikes = true, When = (b, now) => !HasPlaces(b) || InTheMiddle(b, b.Cell(now)),
            },
        // Recorded three times, first at 31 % life; a guide names his "Poison Barrage" at 30 %. That it needs low life is open.
        BossMovePoe2.Custom(Spray, SpraysAcid, weight: 3, cooldown: 16, maxCells: DevourerArena) with { OpensBelow = 0.32 },
    ];

    // Under the ground to a point of the arena, up again with a slam round him 3.0 s after he began (his clip's geotrigger; the slam's own row: 30 cells)
    // and four grubs with it (recorded: at each of the seven, 12 to 28 cells from him). In the same moment who stands over him is put out to his edge
    // (recorded once; Game_POE2_PLAYER_KNOCKBACK), where until then he was in nobody's way.
    static BossMovePoe2 Eruption(bool toMiddle, string then) =>
        BossMovePoe2.Circle(EpicBurrow, radiusCells: 30, delaySeconds: 3.0, weight: 4, cooldown: 14, at: BossAim.Target, damageMore: 3.0 /* MudBurrowerEpicBurrowTriggerGA */)
            .Tune(max: DevourerArena).Body() with
            {
                Submerges = true,
                Goes = (b, at) => BurrowsTo(b, at, toMiddle),
                When = (b, now) => InTheMiddle(b, b.Cell(now)) != toMiddle,
                FollowUp = then,
                Use = (b, cast) =>
                {
                    b.Schedule(cast.HitAt, t => b.MonsterAlive(b.Index)
                        ? [.. Hole(b, b.Cell(t), DevourerHole, HoleClears, t), .. b.Session.BossPutsPlayerOut(b.Index, t), .. Grubs(b, b.Cell(t), "MudBurrowerMaggotSummon", t)] : []);
                    return BodiesPlay(b, "submerge_emerge", EruptionSeconds, cast.Start);
                },
            };

    static IEnumerable<byte[]> Grubs(BossContextPoe2 b, (int X, int Y) round, string summons, double now) =>
        b.Summon(DevourerGrub, 4, round, 12 + b.Random.NextDouble() * 16, now, again: true, skill: b.SkillData(summons));

    // The acid spray: 49 balls in 1.6 s, one a contact of the clip, each the way its contact lies from him (projectile_uses_contact_direction), from
    // 55 degrees on one side of her to 63 on the other. Inferred: a ball comes down as far off as she is (projectile_ballistic_angle_from_target_distance)
    // and bursts there (GAMudBurrowerSpraySmallImpact, 8 cells). The client draws the balls with the action. Recorded: 150 cells a second.
    // One spray hurts who stands in it once: of 9 balls that touched her and of 2 (28 Dec, 1.0.1, the two sprays that reached her) only the first
    // burst on her with a hit; all are clones of one action, where each ball of the Goop is its own. SPRAY_ONCE off: every ball strikes.
    /// <summary>Env <c>Game_POE2_SPRAY_ONCE</c>, on unless "0".</summary>
    public static bool SprayOnce { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPRAY_ONCE") != "0";

    static IEnumerable<byte[]> SpraysAcid(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        if (b.SkillData(SpraySplash) is not { } splash || b.SkillEventSeconds(Spray, BossBodyMovesPoe2.Contact) is not { } times
            || b.SkillEventPlaces(Spray, BossBodyMovesPoe2.Contact) is not { } places) return [];
        double rate = b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect), more = 1 + splash.Multiplier / 10000.0;
        (int, int) damage = ((int)Math.Round(b.Hit.Min * more), (int)Math.Round(b.Hit.Max * more));
        var goesOn = b.Session.StillActs(b.Index, cast.Start);
        bool struck = false;
        for (int n = 0; n < times.Count; n++)
        {
            if (places[n] is not { } place) continue;
            var from = BossPartsPoe2.OnBoss(b, cast.From, cast.At, place);
            double out_ = CellsBetween(cast.From, from);
            if (out_ < 1) continue;
            b.Schedule(cast.Start + times[n] / (rate > 0 ? rate : 1), t =>
            {
                if (!goesOn(t)) return [];
                double cells = CellsBetween(cast.From, b.PlayerCell(t));
                (int X, int Y) down = ((int)Math.Round(cast.From.X + (from.X - cast.From.X) / out_ * cells), (int)Math.Round(cast.From.Y + (from.Y - cast.From.Y) / out_ * cells));
                b.HitAs(splash.Id, () => { b.HitGeometry(splash, down, down, damage, t + Math.Max(0, cells - out_) / 150, takes: _ => { bool first = !struck || !SprayOnce; struck = true; return first; }); return []; });
                return [];
            });
        }
        return [];
    }

    // ---- What his burrows leave ----

    /// <summary>The holes he comes and goes by and the stretch of his body between two of them (env <c>Game_POE2_DEVOURER_BODIES=0</c>: not shown).</summary>
    public static bool DevourerBodies { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DEVOURER_BODIES") != "0";

    // MiscObjects MudBurrowerHole, MudBurrowerBodyHole and MudBurrowerBodyBoss (1.0.1), their components from their .ot files.
    const string DevourerEffects = "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/MudBurrower/";
    internal const string DevourerHole = DevourerEffects + "mudburrower_chasm", DevourerBodyHole = DevourerEffects + "mudburrower_chasm_body",
        DevourerBody = "Metadata/Monsters/MudBurrower/MudBurrowerBodyBoss";
    static readonly string[] HoleComponents = ["Positioned", "Animated", "Transitionable", "StateMachine"],
        BodyComponents = ["Positioned", "BaseEvents", "Animated", "StateMachine", "TriggerableBlockage", "Transitionable", "Preload"],
        BodyStates = ["forward", "fight", "bite", "emerge", "emerge_epic", "submerge_emerge", "dead", "ritual_melt"];

    // Recorded at each of the nine dives: 0.60 to 0.63 s after its start the body's middle is 20.6 to 21.4 cells on from him and its far hole 22.5 to 23.3.
    const double BodyComesAfter = 0.617, BodyCells = 21, BodyHoleCells = 23;

    // Recorded over 26 holes: one goes 1.0 s (its clip "fadeout") after another opened near it. Where he comes up himself: up to 22.5 cells off it went,
    // from 25.8 on it stayed; at a body's hole: up to 18.4 it went, from 21.9 on it stayed. The numbers between are ours.
    internal const double HoleClears = 25, BodyHoleClears = 20, HoleFades = 1.0;

    // The clips' places in the body's rig.ast; rotate_forward_01 takes 2 s.
    const int BodyStands = 10, BodyTurns = 13;
    const double BodyTurnSeconds = 2;

    static IEnumerable<byte[]> Hole(BossContextPoe2 b, (int X, int Y) at, string type, double clears, double now)
    {
        if (!DevourerBodies) return [];
        var fight = PlacesOf(b);
        var near = fight.Holes.Where(h => CellsBetween(h.At, at) <= clears).ToList();
        fight.Holes.RemoveAll(near.Contains);
        var (id, made) = b.StandProp(new ServerObjectPoe2(type, at.X, at.Y, HoleComponents, SharedStates: [0]), now);
        fight.Holes.Add((at, id));
        return [made, .. near.SelectMany(h => b.PropFades(h.Id, now, HoleFades))];
    }

    // The body lies from its middle back to where he dived: its model's far end is ahead of it (aux_offset_02, 21 cells). It turns as long as he is under way
    // and lies still then. Its type file says so (state "forward": the time to his destination, always the whole clip); with DevourerBodyStates off the
    // server gives it with the clips instead of the state.
    static (uint Id, IEnumerable<byte[]> Sent) Body(BossContextPoe2 b, (int X, int Y) at, (int X, int Y) dived, double seconds, double now)
    {
        if (!DevourerBodies) return (0, []);
        var (id, made) = b.StandProp(new ServerObjectPoe2(DevourerBody, at.X, at.Y, BodyComponents,
            Rotation: (float)(Math.Atan2(dived.Y - at.Y, dived.X - at.X) + Math.PI / 2), SharedStates: new int[BodyStates.Length])
        {
            StateDefaults = [.. BodyStates.Select(s => (s, 0))], Clip = DevourerBodyStates ? null : (BodyTurns, 0, (float)(BodyTurnSeconds / Math.Max(0.5, seconds))), ClipThen = DevourerBodyStates ? null : BodyStands,
        }, now);
        return (id, [made]);
    }

    /// <summary>His bodies move by their states and stand in the way, as recorded (env <c>Game_POE2_DEVOURER_BODY_STATES=0</c>: by clips given with the creation, and
    /// she walks through them).</summary>
    public static bool DevourerBodyStates { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DEVOURER_BODY_STATES") != "0";

    // Recorded on the official server (28 Dec 2026, 1.0.1; seven bodies, seven burrows): 0.03 to 0.07 s after a body is made it and every older one get the variable
    // its type file turns it by, 2 s (the clip) over the time under way, and "forward"; 0.07 to 0.10 s after it was made its blockage goes on; as he comes up "forward" ends
    // and "emerge" begins, for 1.02 s. "submerge_emerge" is on in all of them for the Eruption (three of three, 4.5 s), "bite" for his bite (once, 1.49 s).
    const string TurnSpeed = "forward_loop_anim_speed", BodyModel = "Metadata/Monsters/MudBurrower/MudBurrowerBodyBoss.ao";
    const double BodyTurnsAfter = 0.067, BodyBlocksAfter = 0.1, BodyEmergeSeconds = 1.02, EruptionSeconds = 4.5, BiteSeconds = 1.49;

    // The tail takes a body: its blockage off and over into its transition, removed 0.03 to 0.06 s later (five of five).
    const double BodyGoesAfter = 0.034;

    static IEnumerable<byte[]> BodiesBecome(BossContextPoe2 b, string state, int value) => PlacesOf(b).Bodies.SelectMany(p => b.PropState(p.Id, state, value)).ToList();

    static IEnumerable<byte[]> BodiesPlay(BossContextPoe2 b, string state, double seconds, double now)
    {
        if (!DevourerBodyStates || PlacesOf(b).Bodies.Count == 0) return [];
        b.Schedule(now + seconds, _ => BodiesBecome(b, state, 0));
        // (An Eruption begins as the rising of the burrow before ends: recorded in one update, 991.615.)
        return PlacesOf(b).Bodies.SelectMany(p => b.PropStates(p.Id, ("emerge", 0), (state, 1))).ToList();
    }

    static void BodiesTurn(BossContextPoe2 b, uint made, double underWay, double up, double now)
    {
        b.Schedule(now + BodyTurnsAfter, _ => b.MonsterAlive(b.Index) ? [.. PlacesOf(b).Bodies.SelectMany(p => (IEnumerable<byte[]>)
            [InstanceGealPoe2.SetValues(p.Id, (TurnSpeed, InstanceGealPoe2.Value.Number((float)(BodyTurnSeconds / Math.Max(0.1, underWay))))), .. b.PropState(p.Id, "forward", 1)])] : []);
        b.Schedule(now + BodyBlocksAfter, t => b.PropBlocks(made, BodyModel, t));
        b.Schedule(up, _ => PlacesOf(b).Bodies.SelectMany(p => b.PropStates(p.Id, ("forward", 0), ("emerge", 1))).ToList());
        b.Schedule(up + BodyEmergeSeconds, _ => BodiesBecome(b, "emerge", 0));
    }

    // ---- The tail ----

    // Recorded: each of the six tails came up where the oldest stretch of his body was, which went in the same moment. WHAT BRINGS A TAIL IS OPEN: the first came 25.4 s after the first body, the others 10.4 to 31.4 s after the one before.
    // The second fight: the first 28.5 s after the first body, the other four 9.2 to 14.0 s after the one before. Of all eleven five came in the very moment a burrow began.
    const double FirstTailAfter = 25.4, TailLeast = 9.2, TailMost = 31.4;

    // The stretch it took had lain there 19.0 to 63.6 s (all eleven): none younger is taken.
    const double BodyLiesLeast = 19;

    // Recorded: down again 5.6 to 9.3 s after it came up, never before its one slam was over. How long it waits for her is open: ours 12 s, its slams' cooldown.
    const double TailStaysLeast = 5.6, TailStaysMost = 8.0, TailWaitsAtMost = 12, TailLooks = 0.1;

    static BossMovePoe2 LeavingBody(this BossMovePoe2 m) => m with
    {
        Use = (b, cast) =>
        {
            var sent = m.Use?.Invoke(b, cast) ?? [];
            if (cast.Body is not { Kind: BossBodyMoveKind.Burrow }) return sent;
            var fight = PlacesOf(b);
            double cells = Math.Max(1, CellsBetween(cast.From, cast.At)), up = Math.Max(cast.Body.LandAt, cast.Start + BodyComesAfter + 0.5);
            (int X, int Y) On(double far) => ((int)Math.Round(cast.From.X + (cast.At.X - cast.From.X) * far / cells), (int)Math.Round(cast.From.Y + (cast.At.Y - cast.From.Y) * far / cells));
            b.Schedule(cast.Start + BodyComesAfter, t =>
            {
                if (!b.MonsterAlive(b.Index)) return [];
                var (made, shown) = Body(b, On(BodyCells), cast.From, up - t, t);
                fight.Bodies.Enqueue((On(BodyCells), made, t));
                if (DevourerBodyStates && made != 0) BodiesTurn(b, made, up - cast.Start - InstanceSessionPoe2.BurrowDiveSeconds, up, t);
                return [.. Hole(b, On(BodyHoleCells), DevourerBodyHole, BodyHoleClears, t), .. shown];
            });
            b.Schedule(up + InstanceSessionPoe2.BurrowContactSeconds, t => b.MonsterAlive(b.Index) ? Hole(b, cast.At, DevourerHole, HoleClears, t) : []);
            if (!double.IsNaN(fight.NextTail)) return sent;
            fight.NextTail = cast.Start + FirstTailAfter;
            b.Schedule(fight.NextTail, t => TailComes(b, fight, t));
            return sent;
        },
    };

    static IEnumerable<byte[]> TailComes(BossContextPoe2 b, DevourerFight fight, double now)
    {
        if (!b.MonsterAlive(b.Index)) return [];
        if (fight.Bodies.Count == 0 || now < fight.Bodies.Peek().Made + BodyLiesLeast)
        {
            b.Schedule(now + TailLooks, t => TailComes(b, fight, t));
            return [];
        }
        fight.NextTail = now + TailLeast + (TailMost - TailLeast) * b.Random.NextDouble();
        double leaves = now + TailStaysLeast + (TailStaysMost - TailStaysLeast) * b.Random.NextDouble();
        var body = fight.Bodies.Dequeue();
        return [.. b.Summon(DevourerTail, 1, body.At, 0, now, again: true, onWoken: (k, t) =>
        {
            b.Session.BossAnew(k);
            b.Schedule(t + TailLooks, at => TailGoes(b, fight, k, t, leaves, at));
            return b.BasicAction(k, "Emerge", t, b.KeySeconds(k, "Emerge") ?? 1);
        }), .. BodyGoes(b, body.Id, now)];
    }

    static IEnumerable<byte[]> BodyGoes(BossContextPoe2 b, uint id, double now)
    {
        if (DevourerBodyStates) return [.. b.PropOpens(id) is { } open ? new[] { open } : [], .. b.PropFades(id, now, BodyGoesAfter)];
        return b.PropGone(id) is { } gone ? [gone] : [];
    }

    static IEnumerable<byte[]> TailGoes(BossContextPoe2 b, DevourerFight fight, int k, double came, double leaves, double now)
    {
        if (!b.MonsterAlive(k)) return Next();
        var (slam, free) = b.LastOf(k, now);
        bool alone = !b.MonsterAlive(b.Index);
        if (!free || !alone && !(slam is not null && now >= leaves) && now < came + TailWaitsAtMost)
        {
            b.Schedule(now + TailLooks, t => TailGoes(b, fight, k, came, leaves, t));
            return [];
        }
        double down = b.KeySeconds(k, "Emerge3") ?? 1;   // (its type's name for going down: submerge_01)
        b.MonsterBusy(k, now + down + 1);
        b.Schedule(now + down, t => [.. b.KeepBack(k, t), .. Next()]);
        return b.BasicAction(k, "Emerge3", now, down);

        IEnumerable<byte[]> Next()
        {
            b.Schedule(Math.Max(fight.NextTail, now + TailLooks), t => TailComes(b, fight, t));
            return [];
        }
    }

    // One slam a visit, as soon as she is near enough: recorded within 46 cells the round one, else the long one as she came within 70 to 76 of it
    // (at 78 to 120 it waited). In eleven visits one sweep, 4.65 s after the slam with her at 36 cells
    // (she stood within its 46 cells after four of the slams): what brings it is open, so it is left out.
    static BossScriptPoe2 DevourerTailRecorded => new()
    {
        ShowBar = false,
        Immobile = true,
        Rest = _ => 0,
        Phases =
        [
            new BossPhasePoe2("tail")
            {
                Moves =
                [
                    WithGrubs(BossMovePoe2.Cone(TailSlam, rangeCells: 30, halfAngle: 180, delaySeconds: 0, weight: 1, cooldown: 12).Tune(max: 46)),
                    WithGrubs(BossMovePoe2.Line(TailSlamFar, lengthCells: 69, widthCells: 10, delaySeconds: 0, weight: 1, cooldown: 12).Tune(min: 45, max: 75)),     // (the round one ends at 45: its hand)
                ],
            },
        ],
    };

    // Four grubs with each slam (recorded: six of six, 0.5 s after it began, 8 to 27 cells from where the tail strikes the ground): the clip's bug_trigger.
    static BossMovePoe2 WithGrubs(BossMovePoe2 m) => m with
    {
        Use = (b, cast) =>
        {
            double at = b.SkillEventSeconds(cast.Move.Effect!, "bug_trigger") is [var first, ..] ? first : 0.516;
            var spot = b.SkillEventPlaces(cast.Move.Effect!, "bug_trigger") is [{ } place, ..] ? BossPartsPoe2.OnBoss(b, cast.From, cast.At, place) : cast.At;
            b.Schedule(cast.Start + at, t => b.MonsterAlive(b.Index) ? Grubs(b, spot, "SSMMudBurrowerGrubs", t) : []);
            return [];
        },
    };
}
