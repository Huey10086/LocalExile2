namespace GameServer.Core.Protocol;

/// <summary>The one client build this server supports: PoE2 1.0.1, Steam build 27643583 (Agents/ClientBuild.md).</summary>
public static class Poe2Build
{
    public static bool AcceptsClient(string? client) =>
        string.IsNullOrWhiteSpace(client) || client.Trim().Equals("poe2", StringComparison.OrdinalIgnoreCase);

    /// <summary>The client's version, for the stage manifest and diagnostic output, and its Steam build.</summary>
    public const string Profile = "1.0.1", SteamBuild = "27643583";

    /// <summary>Why a start with this Game_POE2_BUILD is refused; null when it is not set or names the supported build.</summary>
    public static string? Refusal(string? setting) => setting?.Trim() is null or "" or Profile ? null
        : $"Game_POE2_BUILD={setting.Trim()}: only client {Profile} (Steam build {SteamBuild}) is supported. Set it to {Profile} or leave it unset.";

    /// <summary>1.0.0 inserted two login ids between 0x05 and 0x0b: every later id is 2 higher than the code's (0x13 → 0x15,
    /// 0x14 → 0x16, 0x1b → 0x1d; the client's character list request 0x18 comes as 0x1a).</summary>
    private const ushort LoginFrom = 0x06, LoginShift = 2;

    /// <summary>The Life component's (reader 0x1421e4dd0) seventh pool, a short one (14 bytes) at +0x2e0, after rage and before the two
    /// long ones at +0x330 and +0x380. Every object sends it empty.</summary>
    public const int LifeExtra = 14;

    /// <summary>InteractionAction's creation byte of an object the player can use. On 1.0.1 (reader 0x1421ee190) bit 0 is the
    /// component's +0x50, without which its check (0x1421ee490) refuses the player, bit 1 +0x51 and bit 2 +0x52 (not
    /// targetable). With a gamepad the client forgot its target on the next frame (0x1401b42e0): no NPC, stash or item
    /// could be used. A type with no_dynamic_serialisation (the checkpoints) reads no byte and starts usable.</summary>
    public const byte CanInteract = 1;

    /// <summary>The wire ids of the plaintext opening (0x0e, 0x0f) and its answer 0x11, seen live: 5 higher than the code's.</summary>
    public static ushort Opening(ushort id) => (ushort)(id + 5);

    public static ushort LoginToWire(ushort id) => id >= LoginFrom ? checked((ushort)(id + LoginShift)) : id;

    /// <summary>The two inserted ids have no number in the code. Do not treat either as a ticket message.</summary>
    public static ushort? LoginFromWire(ushort wire) =>
        wire < LoginFrom ? wire : wire < LoginFrom + LoginShift ? null : (ushort)(wire - LoginShift);
}
