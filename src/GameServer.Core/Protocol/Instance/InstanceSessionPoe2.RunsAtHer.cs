namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The male Picts with axes run at her (PORTING-POE2.md, "The axe Picts and the prowlers run"). Recorded on the official server (28 Dec 2026, 1.0.1; 88 of them, 143 runs): with the first
/// attack order the second stance (0x1da, stat 237 = 26600: 49 cells a second and not 13), the first again in the frame in which a blow or a flinch begins, and
/// the second with an order after it. The werewolf prowlers (10000) as well: eight of the eleven that chased, five of them at once and three 2.0 s later.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether they do (env <c>Game_POE2_RUNS_AT_HER</c>, on unless "0": they walk).</summary>
    public static bool RunsAtHer { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RUNS_AT_HER") != "0";

    private readonly HashSet<int> _running = [];

    private static bool Runs(string id) => id.Contains("CrazedCannibalPicts/PictMaleAxe", StringComparison.Ordinal) || id.EndsWith("/WerewolfProwler1", StringComparison.Ordinal);

    // Before the order of this frame, which is told anew for it.
    private IEnumerable<byte[]> StartsToRun(int i, MonsterState s, double now)
    {
        if (!RunsAtHer || !StanceMessages || !s.Aggro || _running.Contains(i) || !s.Walk.HoldsOrder || now < s.FreeAt || _playerLife <= 0
            || !Runs(_monsters[i].VarietyId) || MonsterStunned(i, now)) return [];
        _running.Add(i);
        s.OrderAt = double.NegativeInfinity;
        return [.. TellStance(i, 2), .. TellMonsterSpeed(i, now)];
    }

    private IEnumerable<byte[]> StopsRunning(int i, double now) => _running.Remove(i) ? [.. TellStance(i, 1), .. TellMonsterSpeed(i, now)] : [];
}
