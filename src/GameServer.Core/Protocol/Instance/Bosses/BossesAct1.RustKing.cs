namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Rust King's fight as one recording of the official server shows it (one fight of 92 s, 27 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Rust King as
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
            new BossPhasePoe2("last army", EnterBelow: 0.28)
            {
                Moves =
                [
                    .. RustKingRecordedMoves, RustKingArmy(),
                    // Three times, from 25 to 38 cells, first at 20 % life; the blow at 1.62 s.
                    BossMovePoe2.Line("RustKingClawCascadeEAA", lengthCells: 40, widthCells: 5, delaySeconds: 1.62, weight: 4, cooldown: 10, damageMore: 1.4).Tune(min: 20),
                ],
            },
        ],
    };

    // Of the 34 he raised 22 had a shield, in no order (13 of the first army, 9 of the second); by chance is ours: the data names an alternate_minion (1011), no weight.
    static string RustKingSoldierOf(BossContextPoe2 b, string variety) =>
        RustKingRecordedPoe2.Enabled && variety == RustKingSoldier && KeepsShields(b) && b.Random.NextDouble() < 22 / 34.0 ? RustKingShield : variety;

    // The map copy's reserve has soldiers only.
    static bool KeepsShields(BossContextPoe2 b) => InstanceSessionPoe2.BossScripts.Find(b.Monster.VarietyId)?.Adds.Any(a => a.Variety == RustKingShield) == true;

    static BossMovePoe2 RustKingArmy() =>
        BossMovePoe2.Summon("RustKingBossSummonSkeletonsGT", RustKingSoldier, count: 3, cooldown: 3, weight: 1000).Triggered() with { OncePerPhase = true };

    // Beside her slash and claw take turns: of 17 none followed its own kind (a cooldown just over their 1.31 s). The rain's nine swords
    // strike at the clip's own times and places (1.34 to 1.61 s; four or five of them hit her), the combo's two sweeps at theirs (hit at 1.36 and 1.76 s).
    static BossMovePoe2[] RustKingRecordedMoves =>
    [
        BossMovePoe2.Melee("RustKingMeleeClawSwipe", weight: 3, cooldown: 1.4),
        BossMovePoe2.Melee("RustKingMeleeWeaponSlash", weight: 3, cooldown: 1.4),
        BossMovePoe2.Melee("RustKingMeleeCombo", weight: 2, cooldown: 20),
        BossMovePoe2.Circle("RustKingSwordRainEAA", radiusCells: 7, delaySeconds: 1.34, weight: 5, cooldown: 7, at: BossAim.Target, damageMore: 0.35),
        BossMovePoe2.Cone("RustKingHurricaneProjectile", rangeCells: 90, halfAngle: 25, delaySeconds: 1.2, weight: 1, cooldown: 15),
    ];
}
