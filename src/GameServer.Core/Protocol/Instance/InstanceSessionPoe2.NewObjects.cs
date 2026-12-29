using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // When each object was made that is still so new that its creation may wait in the client's frame.
    private readonly Dictionary<uint, double> _newObjects = [];
    private const double CreationWaits = 0.25;     // ours: a slow frame of the client's, and one while it loads
    private double _clock;      // of the last tick or message

    /// <summary>
    /// An object is made at the end of the client's frame (<see cref="InstanceProtocolPoe2.ObjectsAtEnd"/>). What names it just after that and would be done
    /// before the frame's first update finds none: it goes to the end too, where the messages keep their order. In the batch of the creation itself that is so of
    /// every cause, also of "during its own update". Recorded, 28 Dec 2026, 1.0.1: of 19,730 creations none was followed in its own batch by anything about
    /// the object but its removal (5), and that with 0xffffffff; the headers that name the object itself come in later batches. Seen in our client (29 Dec): a boss
    /// made anew with 0xffffffff on all that is about him walks, with 0 he stands.
    /// </summary>
    private IReadOnlyList<byte[]> BehindTheirCreation(IReadOnlyList<byte[]> batch)
    {
        if (!InstanceProtocolPoe2.ObjectsAtEnd) return batch;
        double now = _clock;
        if (_newObjects.Count > 0)
            foreach (var (id, _) in _newObjects.Where(o => now - o.Value > CreationWaits).ToList()) _newObjects.Remove(id);
        List<byte[]>? changed = null;
        for (int n = 0; n < batch.Count; n++)
        {
            var m = batch[n];
            if (m.Length < 13 || BinaryPrimitives.ReadUInt16BigEndian(m) is var kind && !NamesItsObject(kind)) continue;
            uint id = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
            if (kind == InstanceProtocolPoe2.CreateObjectId) _newObjects[id] = now;
            else if (_newObjects.TryGetValue(id, out double born) && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6)) is var cause && cause != uint.MaxValue
                && (cause == 0 || born == now))
                (changed ??= [.. batch])[n] = InFrame(m, uint.MaxValue, 0);
        }
        return changed ?? batch;
    }

    // The messages that begin with the object they are about and when in the client's frame they are done (Agents/docs/poe2-client-messages.md).
    private static bool NamesItsObject(ushort id) => id is InstanceProtocolPoe2.CreateObjectId or InstanceProtocolPoe2.RemoveObjectId
        or InstanceMovementPoe2.DirectionMoveEchoId or (>= 0x1c5 and <= 0x1ee) or 0x1f1 or 0x1f2 or (>= 0x1f8 and <= 0x1fc) or 0x295 or 0x2a6 or 0x2e7
        or InstanceProgressionPoe2.ComponentUpdateId or (>= 0x2fe and <= 0x300) or 0x30e or 0x318 or 0x319 or InstanceSkillsPoe2.WeaponRecordsId;

    // Where in the client's frame a world message is played: the header's three fields after the object id. The client runs those with 0 before its
    // objects, those with an object's number while it updates that object, before the component of that index (255: after all), 0xffffffff after the last.
    internal static byte[] InFrame(byte[] message, uint updating, byte component, ushort step = 0)
    {
        var m = (byte[])message.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(6), updating);
        m[10] = component;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(11), step);
        return m;
    }
}
