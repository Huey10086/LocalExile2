namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Bloated Miller's fight as two recordings of the official server show it (27 and 28 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Miller as
/// recorded"). <c>Game_POE2_MILLER_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class MillerRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MILLER_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    static BossScriptPoe2 MillerRecorded => MillerByGuides with
    {
        // Recorded: he begins with SwollenMillerEmptyActionEngage, 2.03 s. (How near she must come is ours, as before: the recording has her shoot first, from 58 cells.)
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 2.03, Effect = "SwollenMillerEmptyActionEngage" },
        // Recorded: no pause of his own between two actions; only walks of 0.15 to 1.52 s.
        Rest = _ => 0,
        WalksToMoves = true,
        // No arena, as MillerByGuides. Recorded: he fought on with her up to 139 cells from where he began.
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = MillerCalm },
            // He called the Drowned twice in each fight, once for each threshold, as the Rust King his armies. The first: at 77.0 and 78.4 % life, when the action before had begun at
            // 80.7 and 82.3 %, so between 78.4 and 80.7. From its end on he runs and charges in the enraged way alone (nine charges in two fights, no plain one after it).
            // (As one move among eight he went without it for a whole fight, our client, and so never came to run.) No ChangeToStance2 was sent in either fight.
            new BossPhasePoe2("first call", EnterBelow: 0.80) { Moves = [.. MillerEnraged, MillerRaisesDrownedAngry with { Kinds = MillerCalls(0) }] },
            // The second at 37.2 and 33.3 %, both times right after his heavy stun, which had begun at 40 and 41 %: at the latest from there.
            new BossPhasePoe2("last call", EnterBelow: 0.37) { Moves = [.. MillerEnraged, MillerRaisesDrownedAngry with { Kinds = MillerCalls(1) }] },
        ],
    };

    /// <summary>Whether his calls bring the four kinds of Drowned as recorded (env <c>Game_POE2_MILLER_DROWNED_KINDS</c>, on unless "0": the unarmed one alone).</summary>
    public static bool MillerDrownedKinds { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MILLER_DROWNED_KINDS") != "0";

    const string DrownedPhysics = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedUnarmedPhysicsHighAggroRangeMiller",
        DrownedAxe = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedOneHandAxeHighAggroRangeMiller",
        DrownedAxePhysics = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedOneHandAxePhysicsHighAggroRangeMiller";

    /// <summary>The four calls recorded on the official server (1.0.1), each kind in the order it came: [first or second call][28 Dec, 27 Dec]. Each order was recorded
    /// once. What draws them is on the server and not known (over all forty: 11 unarmed, 12 with Physics, 9 with an axe, 8 with both); so a call is one of the two recorded for it.</summary>
    internal static readonly string[][][] MillerRecordedCalls =
    [
        [
            [DrownedAxePhysics, DrownedAxe, DrownedPhysics, DrownedAxe, MillerDrowned, DrownedPhysics, DrownedPhysics, MillerDrowned, MillerDrowned, MillerDrowned],
            [DrownedAxe, DrownedAxe, DrownedAxe, MillerDrowned, DrownedAxePhysics, DrownedPhysics, DrownedPhysics, DrownedPhysics, DrownedAxe, DrownedAxe],
        ],
        [
            [DrownedAxePhysics, DrownedPhysics, DrownedAxePhysics, DrownedPhysics, MillerDrowned, DrownedAxePhysics, DrownedAxePhysics, DrownedAxePhysics, DrownedPhysics, DrownedPhysics],
            [MillerDrowned, MillerDrowned, MillerDrowned, DrownedAxe, DrownedPhysics, MillerDrowned, DrownedAxe, DrownedAxePhysics, MillerDrowned, DrownedPhysics],
        ],
    ];

    static IEnumerable<(string Variety, int Count)> MillerDrownedReserve =>
        new[] { DrownedPhysics, DrownedAxe, DrownedAxePhysics }.Select(kind => (kind, MillerRecordedCalls.Sum(call => call.Max(order => order.Count(k => k == kind)))));

    static Func<BossContextPoe2, Func<string?>> MillerCalls(int call) => b =>
    {
        if (!MillerDrownedKinds) return () => null;
        var order = MillerRecordedCalls[call][b.Random.Next(2)];
        int n = 0;
        return () => n < order.Length ? order[n++] : null;
    };

    // (The same moves in both phases, so that a new phase does not start their cooldowns anew.)
    static readonly BossMovePoe2[] MillerCalm = MillerRecordedMoves("TCSwollenMillerCharge", 10), MillerEnraged = MillerRecordedMoves("TCSwollenMillerChargeEnraged", 8);

    // The weights are the counts of the first fight: trample four, slap three, backhand two, slam five, charge six. From farther than 25 cells he slams or charges when
    // either is ready (in both fights but once, a trample from 45): there the blows weigh a tenth. With neither ready he runs to her for them, from up to 83 cells (WalksToMoves).
    // The combo (MeleeCombo2) came once in fourteen close actions of both fights.
    // His three shield charges never came in eleven far choices either and are left out.
    static BossMovePoe2[] MillerRecordedMoves(string charge, double cooldown) =>
    [
        BossMovePoe2.Melee("SwollenMillerMeleeCombo2") with { WeightAt = Blow(1) },
        BossMovePoe2.Melee("SwollenMillerMeleeSlap") with { WeightAt = Blow(3) },
        BossMovePoe2.Melee("SwollenMillerMeleeBackhand") with { WeightAt = Blow(2) },
        // Its clip combo_01 swings twice (the middles of its two damage patterns: 1.03 and 1.94 s). Recorded: it took life twice, at 0.80 and 1.92 s, and 0.93 s apart
        // in another recording; why the first came before its pattern begins (0.93 s) is not known.
        MillerTrample(weight: 4) with { WeightAt = Blow(4) },
        // From 25 to 53 cells; 58 is what his data allows (hand 14, melee_range_+ 45, less 1).
        BossMovePoe2.Line("SwollenMillerSlam", lengthCells: 58, widthCells: 6, delaySeconds: 1.1, weight: 50, cooldown: 9),
        // Begun from 12 to 56 cells.
        BossMovePoe2.Line(charge, lengthCells: 60, widthCells: 7, delaySeconds: 1.0, weight: 60, cooldown: cooldown).Tune(min: 12) with { ChargeLine = true },
    ];

    static Func<double, int> Blow(int weight) => cells => cells > 25 ? weight : 10 * weight;

    // Recorded: up to his first call of the Drowned (get_angry_01) he walks, 16 cells a second; from its end on every way of his is run_01 at 35, his second
    // stance (movement +120 %). The client changes nothing by itself there (our own recordings: still walk_01). How the official server tells it was not seen:
    // no action of its own in 77 s. Ours: the immediate change goes out right before the call. It plays the very clip of the call (get_angry_01), which then
    // plays over it. (As a skill of his: he declares no such basic action, and the client drops one without a word. Our client: after the call it was a
    // roar of 2.5 s on top of it; our client: as a triggered part beside his action the client left him in his first stance.)
    static BossMovePoe2 MillerRaisesDrownedAngry => MillerRaisesDrowned with
    {
        OncePerPhase = true, Weight = 100_000,   // the first action below the threshold, four of four; at 1000 against 120 it could lose the draw
        Before = (b, t) => b.Session.StanceOf(b.Index) == "stance2" || b.SkillData("ChangeToStance2Immediate") is null ? [] : b.Action("ChangeToStance2Immediate", b.Cell(t), t, 0),
    };

    static BossMovePoe2 MillerTrample(int weight) =>
        BossMovePoe2.Circle("SwollenMillerMeleeTrampleCombo", radiusCells: 15, delaySeconds: 1.03, weight: weight, cooldown: 6, at: BossAim.Self) with { Hits = 2, RepeatSeconds = 0.91 };
}
