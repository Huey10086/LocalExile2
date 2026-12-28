using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol;

/// <summary>
/// The 1.0.1 profile is the default: the client build everybody works on, Steam 27643583 (Agents/ClientBuild.md).
/// Game_POE2_BUILD=1.0 selects the build before it, which is no longer tested.
/// Game_POE2_BUILD=0.5.5 explicitly selects the archived protocol for compatibility testing.
/// </summary>
public static class Poe2Build
{
    public static bool AcceptsClient(string? client) =>
        string.IsNullOrWhiteSpace(client) || client.Trim().Equals("poe2", StringComparison.OrdinalIgnoreCase);

    /// <summary>Canonical name for the selected server profile, stage manifest and diagnostic output.</summary>
    public static readonly string Profile = SelectProfile(Environment.GetEnvironmentVariable("Game_POE2_BUILD"));

    internal static string SelectProfile(string? value) => value?.Trim() switch
    {
        null or "" or "1.0.1" => "1.0.1",
        "1.0" or "1.0.0" => "1.0",
        "0.5.5" => "0.5.5",
        _ => throw new ArgumentException("Unknown Game_POE2_BUILD. Use 1.0, 1.0.1 or 0.5.5.")
    };

    /// <summary>Shared 1.0-family layouts, including 1.0.1.</summary>
    public static readonly bool Is100 = Profile is "1.0" or "1.0.1";
    public static readonly bool Is101 = Profile == "1.0.1";

    // Where 1.0.1's Stats rows move, from 1.0.0's keys: both whole tables (30151 rows of build 27491293, 30201 of 27643583)
    // compared by the stats' Ids. From each start on every stat is that much higher.
    private static readonly (uint From, uint Shift)[] Stats101 =
        [(0x3fb, 1), (0x4bf3, 2), (0x521c, 3), (0x56d0, 1), (0x5ead, 3), (0x62e6, 4), (0x7155, 5), (0x725e, 4), (0x730f, 5),
            (0x732f, 6), (0x7478, 9), (0x7582, 6)];

    /// <summary>The last key of 1.0.0's table.</summary>
    internal const uint LastStat100 = 0x75c7;

    /// <summary>1.0.0's stats that 1.0.1 has no longer, by their 1.0.0 keys.</summary>
    internal static readonly IReadOnlyDictionary<uint, string> StatsGone101 = new Dictionary<uint, string>
    {
        [0x56ce] = "virtual_gameplay_number_of_active_companions", [0x56cf] = "virtual_gameplay_max_companions_allowed",
        [0x725d] = "can_have_unlimited_pack_companions", [0x7447] = "enemies_in_presence_are_haunted",
        [0x7538] = "map_azmeri_resource_type_spawned_override", [0x757f] = "local_repeatable_attacks_repeat_chance_%",
        [0x7580] = "main_hand_repeatable_attacks_repeat_chance_%", [0x7581] = "off_hand_repeatable_attacks_repeat_chance_%"
    };

    /// <summary>The client's key of a stat given by its 1.0.0 key; 0, which is no stat, for one 1.0.1 has no longer
    /// (<see cref="StatsGone101"/>).</summary>
    public static uint Stat(uint key100) => Is101 ? Stat101(key100) : key100;

    internal static uint Stat101(uint key100) =>
        StatsGone101.ContainsKey(key100) ? 0 : key100 + Stats101.LastOrDefault(s => s.From <= key100).Shift;

    /// <summary>The client's Animation row of a 1.0.0 row. By Id over all 1376 rows, none gone: 1.0.1 put in CycloneEndHalf (113) and
    /// SoulTemperingEnd (972), and four more at the end.</summary>
    public static ushort Animation(ushort row100) => Is101 ? Animation101(row100) : row100;

    internal static ushort Animation101(ushort row100) => (ushort)(row100 + (row100 >= 971 ? 2 : row100 >= 113 ? 1 : 0));

    // GrantedEffectsPerLevel of 1.0.0 against 1.0.1, by effect and level over all 50025 rows (none is gone): from this row on, how many
    // rows later 1.0.1 has it.
    private static readonly (uint From, uint Shift)[] EffectsPerLevel101 =
        [(30522, 40), (33633, 42), (34856, 44), (37843, 46), (38898, 47), (39001, 48), (39492, 49), (40165, 50)];

    /// <summary>The client's GrantedEffectsPerLevel row of a 1.0.0 row.</summary>
    public static uint EffectsPerLevelRow(uint row100) => Is101 ? EffectsPerLevelRow101(row100) : row100;

    internal static uint EffectsPerLevelRow101(uint row100) => row100 + EffectsPerLevel101.LastOrDefault(s => s.From <= row100).Shift;

    /// <summary>Selected once per PoE2 connection.</summary>
    public static LoginDialect Login => Is100 ? LoginDialect.Poe2V100 : LoginDialect.Poe2;

    /// <summary>1.0.0 inserted two login ids between 0x05 and 0x0b: every later id is 2 higher (0x13 → 0x15,
    /// 0x14 → 0x16, 0x1b → 0x1d; the client's character list request 0x18 came as 0x1a).</summary>
    private const ushort LoginFrom = 0x06, LoginShift = 2;

    /// <summary>1.0.0's Life component (reader 0x1421e4dd0) has a seventh pool, a short one (14 bytes) at +0x2e0, after
    /// rage; the two long ones after it moved to +0x330 and +0x380. Every object sends it empty.</summary>
    public static int LifeExtra => Is100 ? 14 : 0;

    /// <summary>InteractionAction's creation byte of an object the player can use. On 1.0.1 (reader 0x1421ee190) bit 0 is the
    /// component's +0x50, without which its check (0x1421ee490) refuses the player, bit 1 +0x51 and bit 2 +0x52 (not
    /// targetable). With a gamepad the client forgot its target on the next frame (0x1401b42e0): no NPC, stash or item
    /// could be used. A type with no_dynamic_serialisation (the checkpoints) reads no byte and starts usable. Earlier
    /// builds were sent 0 and are kept so.</summary>
    public static byte CanInteract => Is101 ? (byte)1 : (byte)0;

    /// <summary>1.0.0's shift of the plaintext opening (0x0e, 0x0f) and its answer 0x11, seen live: 5.</summary>
    public static ushort Opening(ushort id) => Is100 ? (ushort)(id + 5) : id;

    public static ushort LoginToWire(ushort id, LoginDialect dialect) =>
        dialect == LoginDialect.Poe2V100 && id >= LoginFrom ? checked((ushort)(id + LoginShift)) : id;

    /// <summary>The two inserted ids have no legacy counterpart. Do not treat either as a ticket message.</summary>
    public static ushort? LoginFromWire(ushort wire, LoginDialect dialect)
    {
        if (dialect != LoginDialect.Poe2V100 || wire < LoginFrom) return wire;
        return wire < LoginFrom + LoginShift ? null : (ushort)(wire - LoginShift);
    }
}
