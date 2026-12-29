namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The order for an action an ordinary monster begins where it stands. Recorded on the official server, 28 Dec 2026, 1.0.1: none of 27,428 orders of monsters has
/// bit 0x400 (begin at once); 24,673 have the flags 0x80 and a target, and 0x1ca begins the action. By skill: every shot, spell, slam and cry of an ordinary monster in that
/// recording is so, but for the wolves' howls (<see cref="HowlsAsRecorded"/>), those aimed at the monster itself (<see cref="AtItself"/>) and a charge taken along by a
/// fellow's (flags 0, nobody named). Derived, not recorded: the same form for every other skill.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether they are told so (env <c>Game_POE2_ORDERS_AS_RECORDED</c>, on unless "0": flags 0x408 or 0x488, often nobody named). Bosses keep what their own files
    /// say, and so does an action whose clip turns AND carries its monster: with a target named the client bends its way, which this server does not follow.</summary>
    public static bool OrdersAsRecorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ORDERS_AS_RECORDED") != "0";

    // Recorded: at itself 164 of 165 and 4 of 4 times.
    private static bool AtItself(string effect) => effect is "EASInfectedMercArenaTaunt" or "BrambleHulkAllyEnrage";

    private bool TellsAsRecorded(MonsterState s) => OrdersAsRecorded && s.Walk.ByOrder;

    // Whether a target named would turn the action in the client and not here (FollowMonsterAim returned nothing for it).
    private bool BendsWhenNamed(int i, string? key, double attackSeconds, ushort sequence) =>
        World.Poe2AnimationClips.Enabled && key is not null
        && AnimationClips.PlayedClip(Stanced(i, key), key, sequence, _monsters[i].Object.Model, attackSeconds) is ({ Aims.Length: > 0 } clip, _)
        && (!MonsterAimFollows || _monsterStates[i].MovesIn == sequence || _monsterStates[i].ClipMove?.Sequence == sequence || FollowedMoves(clip).Count > 0);

    // The order and, in its frame, the begin. target null: nobody, flags 0.
    private byte[][] ToldAsRecorded(int i, (int X, int Y) at, (int X, int Y) aim, uint skill, uint? target, ushort sequence, ushort flags = AttackOrderFlags) =>
    [
        Decided(MonsterId(i), InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, aim.X, aim.Y, skill, target is null ? (ushort)0 : flags, target, sequence, OrderLast)),
        OrderBegins(MonsterId(i), true),
    ];
}
