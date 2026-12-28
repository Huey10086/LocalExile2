namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An item that drops flies up and lands (poe2-items-crafting.md, "The flight of a drop"): its object is created with
/// <see cref="WorldItemObjectPoe2.Falling"/>, and the client does the rest. What lies there when an area is entered
/// (<see cref="GroundItemMessages"/>) is created without it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>On: the real client has shown it for monster drops (2026-12-26). Game_POE2_DROP_FLIGHT=0 turns it off; the default of each session's
    /// <see cref="DropFlight"/>.</summary>
    public static bool DropFlightDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DROP_FLIGHT") != "0";

    /// <summary>This session's switch (<see cref="DropFlightDefault"/>).</summary>
    public bool DropFlight { get; set; } = DropFlightDefault;

    // An item that comes to the ground now, or (not falls) one the client only gets to know now.
    private byte[] GroundItemCreated(uint id, WorldItemObjectPoe2 ground, bool falls = true) =>
        InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath), ground.Blob(falls && DropFlight));
}
