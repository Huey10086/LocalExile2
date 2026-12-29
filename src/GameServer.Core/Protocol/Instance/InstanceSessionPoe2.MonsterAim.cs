namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An ordinary monster's aim follows its target while its clip turns it, as a boss's does (InstanceSessionPoe2.BossAim.cs; PORTING-POE2.md,
/// "The ordinary monsters' aim"). The client does this for every actor whose action names a target object; a shot, a shell or an area
/// named none, so the switch names it as well.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether it does (env <c>Game_POE2_MONSTER_AIM_FOLLOWS</c>, on unless "0"). Recorded on the official server, 28 Dec, 1.0.1: every one of its monsters'
    /// 353 spells, 241 weapon shots and 15 mortars names its target object, and ten volleys of the Quill Crab fell within 2 degrees of its clip's windows
    /// (up to 90 off the start's direction).</summary>
    public static bool MonsterAimFollows { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_AIM_FOLLOWS") != "0";

    // Where such an action aims by now.
    private sealed class FollowedAim((int X, int Y) cell)
    {
        public (int X, int Y) Cell = cell;
    }

    // Starts it for an action just begun; null when the clip takes no aim along before its last hit, or carries the monster (its way would turn
    // with it in the client: not followed, so nobody is named and it goes as before).
    private FollowedAim? FollowMonsterAim(int i, string? key, double attackSeconds, double slow, (int X, int Y) at, (int X, int Y) aim,
        uint? target, ushort sequence, IReadOnlyCollection<double> hits, double now, bool named = false)
    {
        // (`named`: its order names the target already.)
        if (!MonsterAimFollows && !named || !World.Poe2AnimationClips.Enabled || key is null || slow <= 0 || at == aim || hits.Count == 0 || _bosses.ContainsKey(i)
            || _monsters[i].Variety is not { } v || _monsterStates[i].MovesIn == sequence || _monsterStates[i].ClipMove?.Sequence == sequence
            || AnimationClips.PlayedClip(Stanced(i, key), key, sequence, _monsters[i].Object.Model, attackSeconds) is not ({ Aims: { Length: > 0 } aims } clip, var seconds)
            || FollowedMoves(clip).Count > 0) return null;
        double rate = slow * (seconds > 0 ? clip.Length / 1000.0 / seconds : 1);
        if (aims.All(a => now + a[0] / 1000 / rate >= hits.Max())) return null;
        var followed = new FollowedAim(aim);
        FollowTarget(i, aims, rate, at, aim, now, hits, _ => _monsterStates[i].SwingSequence == sequence,
            t => target is not uint minion ? Walk.Cell(t) : FindMinion(minion) is { } found ? MinionCell(found, t) : null, (t, run) => Schedule(t, run), cell =>
            {
                followed.Cell = cell;
                TurnsTo(i, cell.X - at.X, cell.Y - at.Y);
            });
        return followed;
    }
}
