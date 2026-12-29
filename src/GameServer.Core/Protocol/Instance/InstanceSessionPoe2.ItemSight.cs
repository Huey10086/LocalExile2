using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The client knows the items on the ground only round the player. Its names need that (build 27491293, read from its code): a name
/// that covers another when it is first placed joins its group (label manager +0x2e8; 0x1401f7450), and from then on a group follows
/// the place of ONE of its items while the others keep their offsets in pixels (0x1401f7820 passes over their own places). The offsets
/// are worked out again only when a name was not shown for a frame or its object went (0x1401f81c0). Seen from far away everything lies
/// near one point of the picture, and beyond the camera's back the places are nonsense (0x1413cabc0 divides by a negative depth): items
/// made there are one heap for good, metres from their beams when the player comes, and groups left behind run into each other
/// (0x1401f7f80). So an item out of sight is not created, one the player leaves behind is removed, and both come, lying, when she is there.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>On; Game_POE2_ITEMS_IN_SIGHT=0 sends every item at once and leaves it, as before. The default of each session's <see cref="ItemsInSight"/>.</summary>
    public static bool ItemsInSightDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ITEMS_IN_SIGHT") != "0";

    /// <summary>This session's switch (<see cref="ItemsInSightDefault"/>).</summary>
    public bool ItemsInSight { get; set; } = ItemsInSightDefault;

    /// <summary>How far away (cells) an item is made known: all the ground a 16:9 picture shows. Measured, not a number of the client's: its
    /// camera worked out from 131 places of names in the real client (middle error 2 pixels, 2026-12-27) has the picture's farthest
    /// corners 150 and 151 cells away, the top 87, the sides 94. The official server's distance is not known.</summary>
    public const int ItemSightCells = 152;

    /// <summary>How far away a known one is taken from the client again; the 12 cells between are ours, against a coming and going at the edge.</summary>
    public const int ItemOutOfSightCells = 164;

    /// <summary>How long (s) the player is near before an item is made known, so that after a jump the camera has followed (ours).</summary>
    public const double ItemSightSeconds = 0.25;

    // The items the client does not have, each with the time since when the player is near it (null: she is not).
    private readonly Dictionary<uint, double?> _unseenItems = [];

    private double ItemDistance(WorldItemObjectPoe2 ground, double now) => Distance(Walk.Cell(now), (ground.GridX, ground.GridY));

    // An item that comes to the ground now (or, not falls, lies there at the entry): its creation, or nothing while it is out of sight.
    private IEnumerable<byte[]> GroundItemMessage(uint id, WorldItemObjectPoe2 ground, bool falls = true)
    {
        if (ItemsInSight && ItemDistance(ground, observationTime) > ItemSightCells)
        {
            _unseenItems[id] = null;
            return [];
        }
        return [GroundItemCreated(id, ground, falls)];
    }

    // An item taken off the ground: the client is told of those it has.
    private IEnumerable<byte[]> GroundItemGone(uint id)
    {
        _groundItems.Remove(id);
        if (_falling.Remove(id)) return [];
        return _unseenItems.Remove(id) ? [] : [InstanceProtocolPoe2.RemoveObject(id)];
    }

    // Each tick: what has come into sight is made known where it lies, what is left behind is taken from the client. Not the one she walks to.
    private List<byte[]> ItemSightTick(double now)
    {
        List<byte[]> sent = [];
        if (!ItemsInSight)      // switched off meanwhile: what was held back comes
        {
            foreach (uint id in _unseenItems.Keys) sent.AddRange(GroundItemSeen(id));
            return sent;
        }
        foreach (var (id, ground) in _groundItems)
        {
            if (_falling.Contains(id)) continue;
            double distance = ItemDistance(ground, now);
            if (!_unseenItems.TryGetValue(id, out var since))
            {
                if (distance <= ItemOutOfSightCells || _pickup?.Item == id) continue;
                _unseenItems[id] = null;
                sent.Add(InstanceProtocolPoe2.RemoveObject(id));
            }
            else if (distance > ItemSightCells) _unseenItems[id] = null;
            else if (since is not { } near) _unseenItems[id] = now;
            else if (now - near >= ItemSightSeconds) sent.AddRange(GroundItemSeen(id));
        }
        return sent;
    }

    // An item the client does not have yet is made known, lying there.
    private IEnumerable<byte[]> GroundItemSeen(uint id) =>
        _unseenItems.Remove(id) ? [GroundItemCreated(id, _groundItems[id], falls: false)] : [];
}
