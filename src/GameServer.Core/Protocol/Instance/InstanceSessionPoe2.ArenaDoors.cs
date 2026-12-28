namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The force field of a boss's arena (Metadata/MiscellaneousObjects/BossForceFieldDoor, placed by the arena's room).
/// BossBase.ot, door_type 1: "force field door, forcefield blocks entrance on boss aggro, is removed on boss death". The
/// object is created untransitioned (Transitionable 1, no field); a 0x2f9 to 2 raises the field (BossForceFieldDoorVisuals.ot
/// on_transition), one back to 1 lowers it (the reader 0x14256ad10 steps both ways).
/// <para>Which bosses use it is in their .ots, which the client lacks: a door belongs to the boss of the area that stands
/// nearest to it. A later form of a fight (Tavakai, the Fallen) closes none: the player follows it out of the arena.</para>
/// <para>The field is a picture only: the client's TriggerableBlockage takes no component update (vtable 0x143a96730 +0xb0
/// is a bare ret); the message that blocks the terrain under it is 0x1f1 (<see cref="ChestObjectPoe2.BlockageMessage"/>), not sent here
/// yet, for the server's walk map has to close the same cells.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string BossForceFieldDoor = "Metadata/MiscellaneousObjects/BossForceFieldDoor";
    private const byte DoorOpen = 1, DoorClosed = 2;

    // The arena doors (indices of _objects) of each boss that waits in the area.
    private readonly Dictionary<int, List<int>> _arenaDoors = [];

    private void FindArenaDoors()
    {
        _arenaDoors.Clear();
        for (int o = 0; o < _objects.Length; o++)
        {
            if (!string.Equals(_objects[o].TypePath, BossForceFieldDoor, StringComparison.OrdinalIgnoreCase)) continue;
            var waiting = _bosses.Where(b => !_dormant[b.Key]).ToList();
            if (waiting.Count == 0) return;
            int boss = waiting.MinBy(b => Distance(b.Value.Spawn, (_objects[o].GridX, _objects[o].GridY))).Key;
            (_arenaDoors.TryGetValue(boss, out var doors) ? doors : _arenaDoors[boss] = []).Add(o);
        }
    }

    private List<byte[]> CloseArenaDoors(int boss, BossContextPoe2 ctx) => SetArenaDoors(boss, ctx, DoorClosed);

    internal List<byte[]> OpenArenaDoors(int boss, BossContextPoe2 ctx) => SetArenaDoors(boss, ctx, DoorOpen);

    private List<byte[]> SetArenaDoors(int boss, BossContextPoe2 ctx, byte state)
    {
        var sent = new List<byte[]>();
        if (!_arenaDoors.TryGetValue(boss, out var doors)) return sent;
        if (state == DoorClosed) sent.AddRange(ctx.SetState("door_type", 1));
        foreach (int o in doors)
        {
            var after = _objects[o] with { TransitionState = state };
            sent.AddRange(InPlaceUpdates(o, _objects[o], after));
            _objects[o] = after;
        }
        return sent;
    }
}
