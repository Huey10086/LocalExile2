using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The client's own actions for what a skill sets off apart from its use: the copy of a player (Lingering Illusion) and the
/// explosion of an engulfed enemy (Grasp of Darkness). Read statically on build 27491293.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told to give an illusion the player's look: <c>Game_POE2_ILLUSION_LOOK=0</c> turns it off. Seen in the
    /// real client on 2026-12-27: a blue copy in human shape stands where the roll began.</summary>
    public static bool IllusionLookShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ILLUSION_LOOK") != "0";

    /// <summary>Whether the client is told of Engulf in Darkness: on unless <c>Game_POE2_ENGULF_ACTION=0</c>. In the films
    /// of 2026-12-27 the trap's own burst covered it.</summary>
    public static bool EngulfShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ENGULF_ACTION") != "0";

    // The records the client was given for skills set off this way, by their id.
    private readonly Dictionary<uint, (uint Row, int Radius)> _shownRecords = [];

    // The Actor's record of a set off skill, sent when it is new or changed. `number` is the skill's among its gem's further ones
    // (bits 12 to 15 of the id; 1 is FurtherRecord's own).
    private (uint Id, byte[]? Message)? SetOffSkill(uint skill, Poe2Gems.Gem setOff, uint number)
    {
        if (FurtherRecord(skill, setOff) is not var (record, radius)) return null;
        record = record with { Id = skill | number << 12 };
        if (_shownRecords.TryGetValue(record.Id, out var had) && had == (record.EffectsPerLevelRow, radius)) return (record.Id, null);
        _shownRecords[record.Id] = (record.EffectsPerLevelRow, radius);
        return (record.Id, InstanceGemsPoe2.ActorSkills(PlayerId, [record]));
    }

    // CreateIllusion (0x1417313e0): the action's data is the object id of the copy, one raw u32. The client dresses that object with the
    // actor's look and plays the skill's effect; an object it does not have yet it waits for. So the object goes first. For any
    // object that shows the player: `made` is the effect that creates it.
    internal IEnumerable<byte[]> ShowIllusion(uint skill, Poe2Gems.Gem made, uint illusion)
    {
        if (!IllusionLookShown || SetOffSkill(skill, made, 1) is not var (id, record)) yield break;
        if (record is not null) yield return record;
        yield return InstanceSkillsPoe2.DetachedAction(PlayerId, (ushort)made.Effect.Action, id, NextActionSequence(PlayerId), 0, BitConverter.GetBytes(illusion));
    }

    // Engulf in Darkness: a triggered action on the enemy. The client detaches it as number 1 (0x1425356c6).
    private const byte TriggeredDetachIndex = 1;

    private (byte[][] Messages, uint Skill, ushort Sequence)? StartEngulf(AttackUse use, int i, double now)
    {
        // Number 2: the trap's own detonation is number 1, and may still be drawn.
        if (!EngulfShown || SetOffSkill(use.SkillId, use.Gem, 2) is not var (id, record)) return null;
        ushort sequence = NextActionSequence(PlayerId);
        var (x, y) = MonsterCell(i, now);
        byte[] start = InstanceSkillsPoe2.TriggeredAction(PlayerId, id, sequence, x, y, TriggeredPartFlags, targetObjectId: MonsterId(i));
        return (record is null ? [start] : [record, start], id, sequence);
    }

    // 0x141fc8b70: one raw float. Above 0 the action explodes at its target and ends (0x141fc8770), else it only ends.
    private byte[] EndEngulf(AttackUse use, uint skill, ushort sequence, bool explodes) =>
        InstanceSkillsPoe2.ActionData(PlayerId, (ushort)use.Gem.Effect.Action, skill, sequence, BitConverter.GetBytes(explodes ? 1f : 0f), TriggeredDetachIndex);
}
