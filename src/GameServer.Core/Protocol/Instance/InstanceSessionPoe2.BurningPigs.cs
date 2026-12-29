using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The burning pigs' way from their coming on (<see cref="Poe2RoomSpawners.Pigs"/>). Recorded once on the official server (28 Dec 2026, 1.0.1), one pig from its
/// creation to its death:
/// <list type="bullet">
/// <item>created in WalkEmergeExplodingPig, 99.97 cells from her as it begins to walk in; at its place 0.81 s later;</item>
/// <item>from there MoveForced at her (basic action 0x3f1f; flags 0x80, her id, last byte 0xff) at 0.81, 1.01 and 1.21 s: every six frames, 50 to 53 cells a second.
/// Never its charge (TCExplodingPigCharge), never a bite;</item>
/// <item>with the next one due, at 1.40 s and 31.8 cells from her, its burst (GSExplodingPigExplode), an order of the same form, and 0x1ca in the same frame;</item>
/// <item>her hit at 1.77 s made it flinch for 0.53 s: the burst ordered again in that frame, told again every six frames under the same number, begun (0x1ca) as the
/// flinch ended. It still lived: its first burst had not ended it. She killed it at 2.59 s.</item>
/// </list>
/// Ours: what comes after a burst that nobody breaks off was not recorded; it goes on by the same two rules.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Env <c>Game_POE2_PIG_RECORDED</c>, on unless "0": then it charges, bursts and bites by its kit.</summary>
    public static bool PigRecorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PIG_RECORDED") != "0";

    /// <summary>From how near it bursts. Recorded once: not yet at 38.5 cells, at 31.8.</summary>
    internal const int PigBurstsWithin = 32;

    // How fast its clip charge_01 ran, walking in and after it (recorded once).
    private const double PigClipSpeed = 1.445;

    private const string PigBurst = "GSExplodingPigExplode";

    // The client's MoveForced (ActionTypes 16159) as an order.
    internal const uint MoveForcedSkillId = 0x20003f1f;
    private static readonly MonsterMove PigRuns = new("MoveForced", MoveForcedSkillId, MonsterMoveKind.Action, 0, 0, 0, 0, 1, 0, (0, 0), false) { StartCells = 1, NeedsNoLine = true };

    // Its burst, when it is one that goes the recorded way.
    private MonsterMove? RunsBurning(int i) =>
        PigRecorded && _monsters[i].ComesWith is not null && _monsterStates[i].Walk.ByOrder && string.Equals(_monsters[i].VarietyId, Poe2RoomSpawners.Pig, StringComparison.OrdinalIgnoreCase)
            ? KitOf(i)?.Moves.FirstOrDefault(m => m.Effect == PigBurst) : null;

    private MonsterMove PigMove(int i, MonsterMove burst, double now) => Distance(MonsterCell(i, now), Walk.Cell(now)) <= PigBurstsWithin ? burst : PigRuns;

    private IEnumerable<byte[]> PigDecides(int i, MonsterMove burst, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        if (now < s.FreeAt) return [];
        var sent = new List<byte[]>();
        // (An order that waited through a flinch is told already and begins now.)
        if (!HoldsOrderTo(s, burst))
        {
            var move = PigMove(i, burst, now);
            sent.Add(OrderAttack(i, s, player, now, move: move));
            if (move != burst)
            {
                s.NextDecision = now + OrderSeconds - HalfAFrame;
                return sent;
            }
        }
        sent.AddRange(KitUse(i, KitOf(i)!, KitStateOf(i), burst, MonsterCell(i, now), player, player, now));
        return sent;
    }
}
