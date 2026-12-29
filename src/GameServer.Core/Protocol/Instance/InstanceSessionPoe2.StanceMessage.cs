namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether an action ordered in the frame of a stance change is told to begin (0x1ca) after the stance (env <c>Game_POE2_BEGINS_AFTER_STANCE</c>, on unless
    /// "0"). Recorded so on the official server (28 Dec 2026, 1.0.1). Our client began none of 88 such orders without it, and none of the 8 helpers' leaps tried with it (29 Dec): not the repair of those.</summary>
    public static bool BeginsAfterStance { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BEGINS_AFTER_STANCE") != "0";

    /// <summary>Whether a stance is told by its own message (env <c>Game_POE2_STANCE_MESSAGE</c>, on unless "0": the monster stays in the one it was created in).</summary>
    public static bool StanceMessages { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STANCE_MESSAGE") != "0";

    // The i-th monster stands in another stance: told, and followed by the clips' clock.
    internal List<byte[]> TellStance(int i, int stance)
    {
        if (!StanceMessages) return [];
        NoteStance(i, $"ChangeToStance{stance}");
        return [InstanceSkillsPoe2.SetStance(MonsterId(i), stance)];
    }

    private sealed partial class BossState
    {
        // How many of his script's life steps have run (BossScriptPoe2.LifeSteps).
        public int LifeStep;
    }
}
