using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// What closes the ground of a boss's arena: its force field (BossForceFieldDoor.ot: start_blocked = false) from the start of the fight until he falls,
/// and behind the Executioner the way out (StageBlocking.ot: start_blocked = true) until then. Recorded on the official server, 28 Dec, 1.0.1, one fight:
/// 0x1f1 for the field in the frame the fight began (6458.116), for both in the frame he died (6557.618), each before its Transitionable.
/// </summary>
public static class Poe2ArenaDoors
{
    /// <summary>On unless <c>Game_POE2_ARENA_DOORS_BLOCK=0</c>: the fields are a picture only then and the way behind the Executioner is open, as before.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ARENA_DOORS_BLOCK") != "0";

    public const string StageBlocking = "Metadata/Monsters/GuillotineExecutioner/Objects/StageBlocking";

    static bool Is(string type, string other) => string.Equals(type, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>The objects as they stand on entering: the way behind the Executioner is shut while he lives. The fields are open until a fight begins
    /// (<see cref="Poe2FieldGround"/> has their ground).</summary>
    public static IReadOnlyList<ServerObjectPoe2> Served(IReadOnlyList<ServerObjectPoe2> objects, bool executionerDead)
    {
        if (!Enabled) return [.. objects.Where(o => !Is(o.TypePath, StageBlocking))];
        return [.. objects.Select(o => Is(o.TypePath, StageBlocking) ? o with { TransitionState = (byte)(executionerDead ? 2 : 1), Shut = !executionerDead } : o)];
    }

    /// <summary>On unless <c>Game_POE2_ARENA_SHUTS_INSIDE=0</c>: a fight behind a field begins only with the player on the boss's side of it. Recorded on the
    /// official server, 28 Dec, 1.0.1, five of five (G1_6, G1_7, G1_8, G1_9, G1_13_2): the field shut 46 to 155 cells behind her. Before, his notice range
    /// alone counted, and where it reaches past the field (G4_1_2, G5_3_1) she was shut out for good.</summary>
    public static bool ShutsInside { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ARENA_SHUTS_INSIDE") != "0";
}
