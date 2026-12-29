using System.Buffers.Binary;
using System.Globalization;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The instance message ids of the client build in use, as shifts from the ids this code is written with: PoE2 0.5.5e's,
/// the ones in PORTING-POE2.md. A game update inserts message ids, which moves every id above them up while the
/// messages themselves keep their layouts (PORTING-POE2.md, wave 36). An entry (From, Delta) says that the ids from
/// <c>From</c> up, until the next entry, are <c>Delta</c> higher on the wire. Applied where bytes leave and arrive, so
/// the rest of the code keeps one numbering.
/// </summary>
public sealed class Poe2WireIds
{
    /// <summary>Wire ids are the code's ids (tests).</summary>
    public static readonly Poe2WireIds Identity = new([]);

    /// <summary>PoE2 1.0.1 (Steam build 27643583): ids were only inserted, none was removed. The table is static: the messages the
    /// client builds and reads, paired in order and by layout with 0.5.5's (Agents/docs/poe2-client-messages.md, "The 1.0
    /// boundaries", of build 27491293). 1.0.1 inserted one more, wire 0x331, a server message of two u8 (constructor 0x1425699a0,
    /// reader 0x141821c20), so everything from the code's 0x30b up is one higher than on 27491293: from wire 0x2f0 to 0x3a0 the readers and
    /// writers of both clients are the same code at the same id up to 0x32f and one id higher from 0x331 on; only 0x327, 0x329,
    /// 0x32c and 0x330 changed theirs. Seen live on 1.0.1: the code's 0x324, 0x351 and 0x357 as 0x352, 0x381 and 0x387.
    /// <para>Seen live on 27491293: 0xa3 as 0xb0, what the client sends on entering (0xbc, 0x13d, 0x14c, 0x17a, 0x23d, 0x357), and
    /// a click on a shop item, 0xa9, as 0xb6 with a cell (2026-12-20). The same message picks a quest reward. An earlier note
    /// here had "the buy came as 0xb8", with no date and no bytes; 0xb8 is the purchase of a quantity, 0xab, by its writer
    /// (0x1421643f0), and has the same length, so that may be what was seen: not proven, and 0xb8 is not seen live since.</para>
    /// </summary>
    public static readonly Poe2WireIds Client = new([(0x0d, 5), (0x55, 11), (0x92, 12), (0xa3, 13), (0xe9, 14), (0x113, 18),
        (0x1c9, 19), (0x1d8, 21), (0x1fc, 24), (0x1ff, 25), (0x200, 27), (0x238, 28), (0x23e, 29), (0x248, 30), (0x24f, 32), (0x2bb, 33),
        (0x2f1, 36), (0x30b, 39), (0x30f, 40), (0x317, 46), (0x351, 48), (0x358, 49), (0x36c, 50)]);

    // The ids no pair pins: 0.5.5 has no message 0xa2 (wire 0xae or 0xaf) and none from 0x34b to 0x350.
    private static readonly (ushort From, ushort To)[] Unpinned = [(0xa2, 0xa2), (0x34b, 0x350)];

    /// <summary>Whether the client id of this code id is known: false for the client's ids at the uncertain boundaries, whose
    /// shift is only the range's below them.</summary>
    public bool IsPinned(ushort id) => !ReferenceEquals(this, Client) || !Unpinned.Any(r => id >= r.From && id <= r.To);

    /// <summary>A message that 1.0 added has no id in this code's numbering: it is written as this plus its wire id.</summary>
    public const ushort OwnIds = 0xf000;

    private readonly (ushort From, int Delta)[] _shifts;

    public Poe2WireIds(IEnumerable<(ushort From, int Delta)> shifts)
    {
        _shifts = [.. shifts.OrderBy(s => s.From)];
        for (int i = 0; i < _shifts.Length; i++)
        {
            int previous = i == 0 ? 0 : _shifts[i - 1].Delta;
            if (_shifts[i].Delta < previous || (i > 0 && _shifts[i].From == _shifts[i - 1].From))
                throw new ArgumentException("id shifts must grow with the id: an update only inserts ids", nameof(shifts));
        }
    }

    /// <summary>Parses "9b:1,2f0:6": hexadecimal first id, decimal shift.</summary>
    public static Poe2WireIds Parse(string text) =>
        new(text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part =>
        {
            string[] pair = part.Split(':');
            if (pair.Length != 2) throw new FormatException($"id shift '{part}' is not <hex id>:<shift>");
            return (ushort.Parse(pair[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(pair[1], CultureInfo.InvariantCulture));
        }));

    /// <summary>The id the client knows this message by.</summary>
    public ushort ToWire(ushort id)
    {
        if (id >= OwnIds) return (ushort)(id - OwnIds);
        int delta = 0;
        foreach (var (from, shift) in _shifts)
        {
            if (id < from) break;
            delta = shift;
        }
        return checked((ushort)(id + delta));
    }

    /// <summary>The code's id for a client id; false for an id the update added, which the code has no number for.</summary>
    public bool TryFromWire(ushort wire, out ushort id)
    {
        int from = 0, delta = 0;
        for (int i = 0; i <= _shifts.Length; i++)
        {
            int end = i < _shifts.Length ? _shifts[i].From : 0x10000;
            if (wire - delta >= from && wire - delta < end)
            {
                id = (ushort)(wire - delta);
                return true;
            }
            if (i < _shifts.Length) (from, delta) = _shifts[i];
        }
        id = 0;
        return false;
    }

    /// <summary>A copy of an outgoing message with its id as the client knows it. The entry's inventories are one buffer of
    /// messages (<see cref="InstanceInventoriesPoe2.AddInventory"/>): each one's id is rewritten, and nothing between.</summary>
    public byte[] ToWire(ReadOnlySpan<byte> message)
    {
        byte[] wire = message.ToArray();
        for (int at = 0; at + 2 <= wire.Length;)
        {
            ushort id = BinaryPrimitives.ReadUInt16BigEndian(wire.AsSpan(at));
            BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(at), ToWire(id));
            if (id != InstanceInventoriesPoe2.AddInventoryId) break;
            at += InstanceInventoriesPoe2.LengthOfAddInventory(wire.AsSpan(at));
        }
        return wire;
    }
}
