using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Knight-Gaunt comes on unseen (PORTING-POE2.md, "The Knight-Gaunt's hidden approach"). Recorded on the official server (28 Dec 2026, 1.0.1; eight of
/// them, eleven times): its Submerge from 41 cells or more, at the clip's `start` the second stance, hidden_monster and four times its walk speed, the order to
/// its Reap as the clip ends, and all of it back in the frame in which the Reap begins. The Reap was never used otherwise.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether it does (env <c>Game_POE2_HIDDEN_APPROACH</c>, on unless "0": both are moves like any other and Submerge does nothing).</summary>
    public static bool HiddenApproach { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIDDEN_APPROACH") != "0";

    private const string Submerge = "EASSkeletalReaperSubmerge", EmergeReap = "GASkeletalReaperEmergeReap", HiddenBuff = "hidden_monster";
    private const double SubmergeCells = 41;            // the nearest recorded
    private const double SubmergedSeconds = 0.303;      // phase_out_01's event `start`; recorded in the tenth frame
    private const double HiddenHaste = 2;               // stat 237 says 30000 where its second stance alone is 10000

    private readonly HashSet<int> _hidden = [];

    /// <summary>Whether the i-th monster is under the ground (tests).</summary>
    internal bool Hidden(int i) { lock (_lock) return _hidden.Contains(i); }

    private IEnumerable<byte[]> Hide(int i, double now)
    {
        if (!MonsterAlive(i) || !_hidden.Add(i)) return [];
        NoteStance(i, "ChangeToStance2");
        // Recorded: under the ground they went through others' bodies, by up to five cells; on their feet by one at most.
        _monsterStates[i].NoBody = (now, double.PositiveInfinity);
        return [InstanceSkillsPoe2.SetStance(MonsterId(i), 2), .. TellMonsterSpeed(i, now), .. ApplyBuff(MonsterId(i), HiddenBuff, double.PositiveInfinity, now, sourceless: true)];
    }

    private IEnumerable<byte[]> ComesUp(int i, double now)
    {
        if (!_hidden.Remove(i)) return [];
        NoteStance(i, "ChangeToStance1");
        _monsterStates[i].NoBody = (double.PositiveInfinity, double.NegativeInfinity);
        return [.. RemoveBuff(MonsterId(i), HiddenBuff), InstanceSkillsPoe2.SetStance(MonsterId(i), 1), .. TellMonsterSpeed(i, now)];
    }
}
