namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    /// <summary>A monster gets the task SkillRequirementIcon once, as its life is first lowered or its first hit lands on her, whichever comes first (env
    /// <c>Game_POE2_FIGHT_TASK</c>, on unless "0"). Recorded on the official server (28 Dec 2026, 1.0.1): 1,121 monsters had it, 1,015 of them in just that frame,
    /// none twice; breakable things and helpers had none.</summary>
    public static bool FightTask { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FIGHT_TASK") != "0";

    private readonly HashSet<int> _fought = [];

    private byte[]? JoinsFight(int i) => FightTask && !_daemons.Contains(i) && _fought.Add(i) ? InstanceTasksPoe2.AddRequirementIcon(MonsterId(i)) : null;

    // The monster whose hit (0x1cd) this is.
    private byte[]? JoinsFight(byte[] hit) => hit.Length >= 6 && MonsterIndex(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(hit.AsSpan(2))) is int i ? JoinsFight(i) : null;
}
