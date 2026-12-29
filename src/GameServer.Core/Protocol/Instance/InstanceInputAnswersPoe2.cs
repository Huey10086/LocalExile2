using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// S→C 0x1ae to 0x1b2 (wire 0x1c0 to 0x1c4 on 1.0.1): the server's confirmation of the client's own skill keys, to the Player component (handlers
/// 0x1420fa410, 0x1420fa580, 0x1420fa6f0 and 0x1420fa7e0, build 27643583). Bodies and order recorded on the official server, 28 Dec, 1.0.1: each of
/// 3016 uses, 12451 aims and 3031 releases has its answer. The object header's last three fields are filled there; no handler reads them.
/// </summary>
public static class InstanceInputAnswersPoe2
{
    public const ushort UsedId = 0x1ae, AimedId = 0x1af, AimedAtId = 0x1b0, LetGoId = 0x1b1, LetGoOneId = 0x1b2;

    /// <summary>The option of 0x1ae without which the client starts the action itself; the server's 0x1c8 does that. Always set (2903 of 2903).</summary>
    public const byte StartedByServer = 4;

    /// <summary>The option of 0x1a5 and 0x1ae with which the client drops its waiting action of the same skill.</summary>
    public const byte DropsWaiting = 2;

    /// <summary>A use confirmed: the client has the skill as held from now. The cell is absolute.</summary>
    public static byte[] Used(uint player, UseSkillPoe2 use, int x, int y)
    {
        var w = Head(UsedId, player).U32(use.SkillId).U16(use.Flags).U8(use.Sequence).U8((byte)(use.Options | StartedByServer));
        if ((use.Options & InstanceSkillsPoe2.TargetOption) != 0) w.U32(use.TargetId ?? 0);
        return w.U32((uint)x).U32((uint)y).ToArray();
    }

    /// <summary>An aim confirmed: at an absolute cell, and at an object when it names one.</summary>
    public static byte[] Aimed(uint player, uint skill, int x, int y, uint? target = null) =>
        (target is uint t ? Head(AimedAtId, player).U32(t) : Head(AimedId, player)).U32((uint)x).U32((uint)y).U32(skill).ToArray();

    /// <summary>The held key let go: nothing is held.</summary>
    public static byte[] LetGo(uint player) => Head(LetGoId, player).ToArray();

    /// <summary>One skill's key let go, the answer to 0x1ad. By its layout, that of 0x1ad: the recording has it for other players only.</summary>
    public static byte[] LetGo(uint player, uint skill, byte option) => Head(LetGoOneId, player).U32(skill).U8(option).ToArray();

    private static LoginWriter Head(ushort id, uint player) => new LoginWriter().U16(id).U32(player).U32(0).U8(0).U16(0);
}
