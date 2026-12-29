namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Rust King's fight as two recordings of the official server show it (27 and 28 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Rust King as
/// recorded"). <c>Game_POE2_RUST_KING_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class RustKingRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RUST_KING_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    static BossScriptPoe2 RustKingRecorded => RustKingByGuides with
    {
        // Recorded: beside her one action follows the other at once; else he walks first (0.03 to 1.02 s).
        Rest = _ => 0,
        WalksToMoves = true,
        // He went on with her 70 cells off.
        Arena = new BossArenaPoe2 { RadiusCells = 85, ResetAfterSeconds = 8 },
        // Two armies of seventeen, whatever the mix (kept back until they are raised).
        Adds = [(RustKingSoldier, 34), (RustKingShield, 34)],
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = RustKingRecordedMoves },
            // The army came twice in the whole fight and never again in the last 65 s: once for each threshold. The first is the one the script had (0.65; seen at 52 %, as the
            // rain before it ended); the second was seen at 28 %, after his heavy stun: at the latest from there.
            new BossPhasePoe2("army", EnterBelow: 0.65) { Moves = [.. RustKingRecordedMoves, RustKingArmy()] },
            new BossPhasePoe2("last army", EnterBelow: 0.28) { Moves = [.. RustKingRecordedMoves, RustKingArmy()] },
        ],
    };

    // Of the 34 he raised 22 had a shield, in no order (13 of the first army, 9 of the second); by chance is ours: the data names an alternate_minion (1011), no weight.
    static string RustKingSoldierOf(BossContextPoe2 b, string variety) =>
        RustKingRecordedPoe2.Enabled && variety == RustKingSoldier && KeepsShields(b) && b.Random.NextDouble() < 22 / 34.0 ? RustKingShield : variety;

    // The map copy's reserve has soldiers only.
    static bool KeepsShields(BossContextPoe2 b) => InstanceSessionPoe2.BossScripts.Find(b.Monster.VarietyId)?.Adds.Any(a => a.Variety == RustKingShield) == true;

    // Recorded: at each of the four thresholds it was the next action once the running one, or his heavy stun, was over. So the weight leaves nothing else a chance.
    static BossMovePoe2 RustKingArmy() =>
        BossMovePoe2.Summon("RustKingBossSummonSkeletonsGT", RustKingSoldier, count: 3, cooldown: 3, weight: 100_000).Triggered() with { OncePerPhase = true };

    /// <summary>Whether each of the nine swords falls at its own event of the clip (env <c>Game_POE2_RUST_KING_SWORDS</c>, on unless "0": one circle at her).</summary>
    public static bool RustKingNineSwords { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RUST_KING_SWORDS") != "0";

    // Recorded on the official server, 28 Dec, 1.0.1, two rains: nine 0x1fa of the part, one at each of geotrigger1 to 9 (their times and places are the clip's), along
    // the way he faced. The swords stand in a row before him, 16 to 23 cells off, whether she is there or not: those up to 10.8 cells from her hit her (six of six, each
    // a hit of its own), of the twelve from 13.2 cells on one did (the nearest, in a stall of the recording: her place then is not sure). His facing held through all nine
    // (277 and 261 degrees, 1 and 2 to either side): the clip's StartFaceEventType, 0.314 to 0.978 s at 100 degrees a second, turns him to her before them. Her bearing at its end
    // was 279 in the one; in the other the 66 degrees it allows end at 264.
    static BossMovePoe2 RustKingSwords(BossMovePoe2 rain)
    {
        if (!RustKingNineSwords) return rain;
        (float Seconds, float X, float Y)[] swords = [(1.341f, -151.31f, -146.16f), (1.365f, -106.1f, -146.42f), (1.398f, -66.24f, -140.55f), (1.436f, -38.17f, -150.33f), (1.467f, 5.61f, -145.6f), (1.494f, 42.78f, -151.83f), (1.534f, 73.93f, -147.5f), (1.575f, 114.24f, -147.47f), (1.612f, 164.19f, -139.77f)];
        return rain.Striking(besides: false, [.. swords.Select((s, n) => new BossPartPoe2("RustKingSwordRainTriggerGS", $"geotrigger{n + 1}")
            { Drawn = true, AlongMove = true, Places = [new World.StrikePlace(s.X, s.Y)], Told = new ClipEventPoe2(23, s.Seconds, (ushort)(0x88b9 + n), (s.X, s.Y, 0)) })]);
    }

    // The weights are the counts of both fights: slash twelve, claw eleven, rain eight, each time it was ready soon, combo and hurricane three each. Slash and claw take turns, but
    // once in twelve one followed its own kind. By distance: from 25 to 38 cells the cascade, five of the six times it was ready there (first at 67.5 % life; the blow at 1.62 s);
    // from farther the hurricane, two of two (59 and 69 cells), and once from 14. The rain's nine swords
    // strike at the clip's own times and places (1.34 to 1.61 s; three to six of them hit her), the combo's two sweeps at theirs (hit at 1.36 and 1.76 s).
    static BossMovePoe2[] RustKingRecordedMoves =>
    [
        BossMovePoe2.Melee("RustKingMeleeClawSwipe", weight: 11) with { RepeatWeight = 1 },
        BossMovePoe2.Melee("RustKingMeleeWeaponSlash", weight: 11) with { RepeatWeight = 1 },
        // By the clip: two blows on the ground at 3.76 and 3.91 s, 31 and 54 cells ahead of him, 20 cells wide each (never recorded: she was gone by then all three times).
        BossMovePoe2.Melee("RustKingMeleeCombo", weight: 7, cooldown: 20)
            .Striking(besides: true, new BossPartPoe2("RustKingMeleeComboTriggerGA", "gatrigger1"), new BossPartPoe2("RustKingMeleeComboTriggerGA", "gatrigger2")),
        RustKingSwords(BossMovePoe2.Circle("RustKingSwordRainEAA", radiusCells: 7, delaySeconds: 1.34, weight: 18, cooldown: 7, at: BossAim.Target, damageMore: 0.35)),
        BossMovePoe2.Cone("RustKingHurricaneProjectile", rangeCells: 90, halfAngle: 25, delaySeconds: 1.2, weight: 4, cooldown: 15) with { WeightAt = cells => cells > 40 ? 200 : 4 },
        BossMovePoe2.Line("RustKingClawCascadeEAA", lengthCells: 40, widthCells: 5, delaySeconds: 1.62, weight: 4, cooldown: 10, damageMore: 1.4).Tune(min: 20)
            with { WeightAt = cells => cells is >= 25 and <= 40 ? 200 : 4 },
    ];
}
