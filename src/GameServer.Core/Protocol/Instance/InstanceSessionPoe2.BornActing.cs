namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a monster that comes in the middle of an action is created in it (env <c>Game_POE2_BORN_ACTING=0</c> turns it off).
    /// Recorded on the official server (28 Dec 2026, 1.0.1): the Executioner's 49 helpers rose and the King in the Mists began his fight from their creation with no 0x1c8, and a helper
    /// that came back into sight 0.63 s into its taunt went on from there. Our client begins no Emerge ordered of a helper created in a stance (0 of 90); created in it, 28 of 28 rose
    /// (29 Dec 2026).</summary>
    public static bool BornActingOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BORN_ACTING") != "0";

    /// <summary>What the k-th monster is to be in when <see cref="WakeDormant"/> creates it at a cell, aimed at itself; null while the switch is off, or without the skill: the caller then
    /// orders the action with a 0x1c8 as before, and else must not.</summary>
    /// <param name="row">The action's row of Animation.dat (Emerge 66, ChangeToStance1 100); the monster's ACT must have a clip for it.</param>
    /// <param name="emergeDelay">For the Emerge action only, which must have it.</param>
    /// <param name="walked">For a walk_emerge skill only, which must have it.</param>
    internal ActingPoe2? BornActing(int k, (int X, int Y) cell, uint? skill, ushort row, float? emergeDelay = null, float? walked = null, float speed = 1) =>
        BornActingOn && skill is { } id
            ? new(id, NextActionSequence(MonsterId(k)), MonsterId(k), cell.X, cell.Y, ActingPoe2.RiseFlags, row, Speed: speed, EmergeDelay: emergeDelay, Walked: walked) : null;

    private static bool IsActionStart(byte[] m) => m.Length > 1 && (m[0] << 8 | m[1]) == InstanceSkillsPoe2.ActionStartedId;
}
