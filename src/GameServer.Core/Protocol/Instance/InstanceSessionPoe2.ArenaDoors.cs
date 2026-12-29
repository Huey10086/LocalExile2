using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The force field of a boss's arena (Metadata/MiscellaneousObjects/BossForceFieldDoor, placed by the arena's room).
/// BossBase.ot, door_type 1: "force field door, forcefield blocks entrance on boss aggro, is removed on boss death". The
/// object is created untransitioned (Transitionable 1, no field); a 0x2f9 to 2 raises the field (BossForceFieldDoorVisuals.ot
/// on_transition), one back to 1 lowers it (the reader 0x14256ad10 steps both ways).
/// <para>Which bosses use it is in their .ots, which the client lacks: a door belongs to the boss of the area that stands
/// nearest to it. A later form of a fight (Tavakai, the Fallen) closes none: the player follows it out of the arena.</para>
/// <para>That is the picture. The ground under it is the TriggerableBlockage's, which takes no component update (its +0xb0 is a bare ret):
/// 0x1f1 (<see cref="ChestObjectPoe2.BlockageMessage"/>) closes the cells of the model's Hull and gives them back, and the session does the
/// same with its own grids (<see cref="FieldGrounds"/>), so that nobody walks or shoots through on either side. A door whose Hull is not
/// known here stays a picture on both.</para>
/// <para>Who stands in the doorway is put beside the field (BossForceFieldDoor.ot: shunt_objects_away). The client does it itself only where it
/// runs the world alone, not in lockstep (<c>0x142245470</c>, build 27643583: world +0x68c), so the server says where (0x1dd).</para>
/// <para>The fight begins, and the field shuts, with the player inside: recorded five of five (<see cref="World.Poe2ArenaDoors.ShutsInside"/>). OURS: a boss
/// hit from outside fights at once and his field waits for the player, and it goes down for one who has left the arena without his feet (a checkpoint's travel).</para>
/// <para>The way out behind the Executioner (<see cref="World.Poe2ArenaDoors.StageBlocking"/>) is a door of its own, shut from the start until he falls.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string BossForceFieldDoor = "Metadata/MiscellaneousObjects/BossForceFieldDoor";
    private const byte DoorOpen = 1, DoorClosed = 2;

    // The arena doors (indices of _objects) of each boss that waits in the area.
    private readonly Dictionary<int, List<int>> _arenaDoors = [];

    // The fights whose doors are to be shut, and the cells on the boss's side of them and on the other.
    private readonly Dictionary<int, (bool[] In, bool[] Out)?> _arenaFights = [];

    /// <summary>The ground of the area's force fields, in the grids this session walks and shoots on (the Gateway lays them out).</summary>
    public IReadOnlyList<Poe2FieldGround> FieldGrounds { get; init; } = [];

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

    // How often the ground is searched while she stands outside (ours).
    private const double OutsideAgainAfter = 0.25;

    // Whether the player is still on the other side of the i-th boss's field: then his fight does not begin by itself (World.Poe2ArenaDoors.ShutsInside).
    private bool OutsideArena(int i, BossState b, (int X, int Y) player, double now)
    {
        if (!World.Poe2ArenaDoors.ShutsInside || !World.Poe2ArenaDoors.Enabled || !_arenaDoors.TryGetValue(i, out var doors)) return false;
        if (now < b.OutsideUntil) return true;
        bool outside = SidesOf(i, [.. doors.Select(FieldOf).OfType<Poe2FieldGround>()]) is { } sides && On(sides.Out, player);
        b.OutsideUntil = outside ? now + OutsideAgainAfter : double.NegativeInfinity;
        return outside;
    }

    private Poe2FieldGround? FieldOf(int o) => World.Poe2ArenaDoors.Enabled ? FieldGrounds.FirstOrDefault(f => f.At == (_objects[o].GridX, _objects[o].GridY)) : null;

    private List<byte[]> CloseArenaDoors(int boss, BossContextPoe2 ctx)
    {
        if (!_arenaDoors.TryGetValue(boss, out var doors)) return [];
        _arenaFights[boss] = SidesOf(boss, [.. doors.Select(FieldOf).OfType<Poe2FieldGround>()]);
        return RaiseArenaDoors(boss, ctx, observationTime);
    }

    internal List<byte[]> OpenArenaDoors(int boss, BossContextPoe2 ctx)
    {
        _arenaFights.Remove(boss);
        return SetArenaDoors(boss, ctx, DoorOpen);
    }

    // The doors of the fights that go on: shut once the player is in, open again when he has come out.
    private List<byte[]> ArenaDoorsTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var (boss, sides) in _arenaFights.ToList())
        {
            if (sides is not { } known || _playerLife <= 0) continue;
            if (!FieldUp(boss)) sent.AddRange(RaiseArenaDoors(boss, Context(boss), now));
            else if (On(known.Out, Walk.Cell(now))) sent.AddRange(SetArenaDoors(boss, Context(boss), DoorOpen));
        }
        return sent;
    }

    private bool FieldUp(int boss) => _objects[_arenaDoors[boss][0]].TransitionState == DoorClosed;

    // Whether the raised field of a boss's fight holds a player at this cell in with him: then no distance is out of the arena (Draven's door is
    // 105 cells from him, BossArenaPoe2's radius 75). Not with a field that is down, or that is a picture only.
    private bool HeldInArena(int boss, (int X, int Y) player) =>
        _arenaFights.GetValueOrDefault(boss) is { } sides && FieldUp(boss) && On(sides.In, player);

    private bool On(bool[] cells, (int X, int Y) at)
    {
        int width = FieldGrounds[0].Width, i = at.Y * width + at.X;
        return at.X >= 0 && at.X < width && i >= 0 && i < cells.Length && cells[i];
    }

    // The two sides of a boss's fields: his own (from the open cell nearest to him: some wait in a pool or a pit), and what only the
    // fields part from it. Null without fields that close anything.
    private (bool[] In, bool[] Out)? SidesOf(int boss, List<Poe2FieldGround> fields)
    {
        if (fields.Count == 0) return null;
        var spawn = _bosses.TryGetValue(boss, out var b) ? StandsForField(boss, b) : BossSpawnOf(boss);     // the Vermin Lord: where his entrance ends
        var ground = fields[0];
        bool Open(int x, int y) => x >= 0 && y >= 0 && x < ground.Width && y < ground.Walk.Length / ground.Width && ground.Walk[y * ground.Width + x] != 0;
        if ((Open(spawn.X, spawn.Y) ? spawn : NearestOpen(spawn, Open)) is not { } from) return null;
        var whole = ground.Joined(from);
        foreach (var f in fields) f.Set(true, FieldGrounds);
        var inside = ground.Joined(from);
        for (int i = 0; i < whole.Length; i++) whole[i] &= !inside[i] && ground.Walk[i] != 0;
        foreach (var f in fields) f.Set(false, FieldGrounds);
        return (inside, whole);
    }

    private List<byte[]> RaiseArenaDoors(int boss, BossContextPoe2 ctx, double now)
    {
        var fields = _arenaDoors[boss].Select(FieldOf).OfType<Poe2FieldGround>().ToList();
        if (_arenaFights[boss] is not { } sides) return SetArenaDoors(boss, ctx, DoorClosed);   // nothing known of the ground: a picture
        var player = Walk.Cell(now);
        if (!On(sides.In, player) && !fields.Any(f => f.Covers(player.X, player.Y))) return [];     // still outside
        if (StillEnters(boss, sides.In, now)) return [];
        foreach (var f in fields) f.Set(true, FieldGrounds);
        var aside = Aside(fields, player, Poe2ClientReach.Player.ObjectSize);
        if (!On(sides.In, aside ?? player))
        {
            foreach (var f in fields) f.Set(false, FieldGrounds);
            return [];
        }
        var sent = SetArenaDoors(boss, ctx, DoorClosed);
        if (aside is { } beside)
        {
            EndPlayerActions(now);
            PlaceFar(beside.X, beside.Y, now);
            sent.Add(InstanceMovementPoe2.Teleport(PlayerId, beside.X, beside.Y));
        }
        else if (_roll is { Motion: null, Stands: false } roll && now < roll.End)
        {
            // A roll under way meets the field as it meets a wall.
            var at = RollPlace(roll, now);
            RollTravelled(roll, now);
            _roll = Tracked(roll, at, now);
        }
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && !_dormant[i] && !IsDaemon(i) && Aside(fields, MonsterCell(i, now), MonsterBody(i).ObjectSize) is { } to)
                sent.AddRange(PutWalkerAt(MonsterId(i), _monsterStates[i].Walk, to, now));
        foreach (var m in _minions)
            if (m.Life > 0 && !m.Ridden && Aside(fields, MinionCell(m, now), BodyOf(m.Monster.Variety).ObjectSize) is { } to)
                sent.AddRange(PutWalkerAt(m.Id, m.Walk, to, now));
        // His minions that did not make it are brought to him: no way leads there any more.
        _minionsLeftBehind |= _minions.Any(m => m.Life > 0 && On(sides.Out, MinionCell(m, now)));
        return sent;
    }

    // Where a body on ground that a field has taken is put (0x142245270 → 0x142245470): on the line across the field, towards its nearer end first, the
    // first cell with room for it. Null when it stands well, or when there is none either way.
    private static (int X, int Y)? Aside(List<Poe2FieldGround> fields, (int X, int Y) at, int objectSize)
    {
        bool Room((int X, int Y) c, Poe2FieldGround f) => c.X >= 0 && c.Y >= 0 && c.X < f.Width && c.Y < f.Walk.Length / f.Width
            && f.Walk[c.Y * f.Width + c.X] is var v && (v >= 5 || v > objectSize);
        foreach (var f in fields)
        {
            if (!f.Covers(at.X, at.Y) || Room(at, f)) continue;
            foreach (int way in Distance(at, (f.At.X + f.Across.X, f.At.Y + f.Across.Y)) <= Distance(at, (f.At.X - f.Across.X, f.At.Y - f.Across.Y)) ? (int[])[1, -1] : [-1, 1])
                foreach (var cell in LineCells(at, (at.X + way * f.Across.X, at.Y + way * f.Across.Y)))
                    if (Room(cell, f)) return cell;
        }
        return null;
    }

    private List<byte[]> SetArenaDoors(int boss, BossContextPoe2 ctx, byte state)
    {
        var sent = new List<byte[]>();
        if (!_arenaDoors.TryGetValue(boss, out var doors)) return sent;
        if (state == DoorClosed) sent.AddRange(ctx.SetState("door_type", 1));
        foreach (int o in doors)
        {
            var field = _arenaFights.GetValueOrDefault(boss) is null && state == DoorClosed ? null : FieldOf(o);
            var after = _objects[o] with { TransitionState = state, Shut = field is not null && state == DoorClosed };
            // The ground before the picture, as the official server sends them (the Executioner's field at the start and at his death, 2026-12-28).
            if (after.Shut != _objects[o].Shut) sent.Add(ChestObjectPoe2.BlockageMessage(ServerObjectId(o), after.Shut));
            sent.AddRange(InPlaceUpdates(o, _objects[o], after));
            field?.Set(after.Shut, FieldGrounds);
            _objects[o] = after;
        }
        return sent;
    }

    // As recorded: first the ground, then the look.
    private List<byte[]> SetArenaDoor(int o, byte state, bool shut)
    {
        var sent = new List<byte[]>();
        var before = _objects[o];
        var after = before with { TransitionState = state };
        var grounds = !World.Poe2ArenaDoors.Enabled ? [] : DoorGrounds.Where(g => g.At == (before.GridX, before.GridY)
            && string.Equals(g.Door, before.TypePath, StringComparison.OrdinalIgnoreCase)).ToList();
        if (grounds.Count > 0 && before.Shut != shut)
        {
            foreach (var g in grounds) if (shut) g.Shut(); else g.Open();
            sent.Add(ChestObjectPoe2.BlockageMessage(ServerObjectId(o), shut));
            after = after with { Shut = shut };
        }
        _objects[o] = after;
        sent.AddRange(InPlaceUpdates(o, before, after));
        return sent;
    }

    // The way out behind the Executioner opens as he falls.
    private List<byte[]> OpenStage(int boss) => _monsters[boss].VarietyId != Act1BossScripts.Executioner ? []
        : [.. Enumerable.Range(0, _objects.Length).Where(o => string.Equals(_objects[o].TypePath, World.Poe2ArenaDoors.StageBlocking, StringComparison.OrdinalIgnoreCase))
            .SelectMany(o => SetArenaDoor(o, 2, shut: false))];
}
