namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Bloated Miller's fight as one recording of the official server shows it (one fight of 77 s, 27 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Miller as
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
            // He called the Drowned twice in the whole fight, at 77 and at 37 % life: once for each threshold, as the Rust King his armies; at the latest from there. (As one
            // move among eight he went without it for a whole fight, our client, and so never came to run.)
            new BossPhasePoe2("first call", EnterBelow: 0.77) { Moves = [.. MillerCalm, MillerRaisesDrownedAngry] },
            // The enraged charge was seen first at 60 % life: at the latest from there, the threshold itself is not known. No ChangeToStance2 was sent in the whole
            // fight (his 2.6 s clip at 40 % was the heavy stun).
            new BossPhasePoe2("enraged", EnterBelow: 0.6) { Moves = MillerEnraged },
            new BossPhasePoe2("last call", EnterBelow: 0.37) { Moves = [.. MillerEnraged, MillerRaisesDrownedAngry] },
        ],
    };

    // (The same moves in both phases, so that a new phase does not start their cooldowns anew.)
    static readonly BossMovePoe2[] MillerCalm = MillerRecordedMoves("TCSwollenMillerCharge", 10), MillerEnraged = MillerRecordedMoves("TCSwollenMillerChargeEnraged", 8);

    // The weights are the recorded counts: trample four, slap three, backhand two, slam five, charge six. Each was chosen near and far alike (he runs to her for
    // the first three, from up to 67 cells: WalksToMoves).
    // The combo (MeleeCombo2) never came in those nine; that a boss has a skill he used not once in nine is no proof against it, so it stays, as the rarest.
    // His three shield charges never came in eleven far choices either and are left out.
    static BossMovePoe2[] MillerRecordedMoves(string charge, double cooldown) =>
    [
        BossMovePoe2.Melee("SwollenMillerMeleeCombo2", weight: 1),
        BossMovePoe2.Melee("SwollenMillerMeleeSlap", weight: 3),
        BossMovePoe2.Melee("SwollenMillerMeleeBackhand", weight: 2),
        // Its clip combo_01 swings twice (the middles of its two damage patterns: 1.03 and 1.94 s). Recorded: it took life twice, at 0.80 and 1.92 s, and 0.93 s apart
        // in another recording; why the first came before its pattern begins (0.93 s) is not known.
        MillerTrample(weight: 4),
        // From 25 to 53 cells; 58 is what his data allows (hand 14, melee_range_+ 45, less 1).
        BossMovePoe2.Line("SwollenMillerSlam", lengthCells: 58, widthCells: 6, delaySeconds: 1.1, weight: 5, cooldown: 9),
        // Begun from 12 to 56 cells.
        BossMovePoe2.Line(charge, lengthCells: 60, widthCells: 7, delaySeconds: 1.0, weight: 6, cooldown: cooldown).Tune(min: 12) with { ChargeLine = true },
    ];

    // Recorded: up to his first call of the Drowned (get_angry_01) he walks, 16 cells a second; from its end on every way of his is run_01 at 35, his second
    // stance (movement +120 %). The client changes nothing by itself there (our own recordings: still walk_01). How the official server tells it was not seen:
    // no action of its own in 77 s. Ours: the immediate change goes out right before the call. It plays the very clip of the call (get_angry_01), which then
    // plays over it. (As a skill of his: he declares no such basic action, and the client drops one without a word. Our client: after the call it was a
    // roar of 2.5 s on top of it; our client: as a triggered part beside his action the client left him in his first stance.)
    static BossMovePoe2 MillerRaisesDrownedAngry => MillerRaisesDrowned with
    {
        OncePerPhase = true, Weight = 1000,
        Before = (b, t) => b.Session.StanceOf(b.Index) == "stance2" || b.SkillData("ChangeToStance2Immediate") is null ? [] : b.Action("ChangeToStance2Immediate", b.Cell(t), t, 0),
    };

    static BossMovePoe2 MillerTrample(int weight) =>
        BossMovePoe2.Circle("SwollenMillerMeleeTrampleCombo", radiusCells: 15, delaySeconds: 1.03, weight: weight, cooldown: 6, at: BossAim.Self) with { Hits = 2, RepeatSeconds = 0.91 };
}
