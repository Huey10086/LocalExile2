using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The ground under the force field of a boss's arena (InstanceSessionPoe2.ArenaDoors.cs), in a hall that a wall at x 250 parts in two, with a
/// doorway of 21 cells.</summary>
public partial class BossEndsPoe2Tests
{
    const int Side = 400, DoorX = 250, DoorY = 200;
    static readonly byte[] ResurrectAtCheckpoint = Convert.FromHexString("006C0000");

    sealed class Hall
    {
        public required byte[] Walk, Shots;
        public required InstanceSessionPoe2 Session;
        public int Value(int x, int y) => Walk[y * Side + x];
        public bool Up => Session.ServerObjects[0].Shut;

        // Whether a way leads from one side of the doorway to the other.
        public bool Joined()
        {
            var seen = new HashSet<int> { DoorY * Side + 200 };
            var next = new Stack<int>(seen);
            while (next.TryPop(out int at))
                foreach (int n in new[] { at - 1, at + 1, at - Side, at + Side })
                    if (n >= 0 && n < Walk.Length && Math.Abs(n % Side - at % Side) <= 1 && Walk[n] > 0 && seen.Add(n)) next.Push(n);
            return seen.Contains(DoorY * Side + 300);
        }

        public void Hold(int dx, double now)
        {
            var w = new LoginWriter().U16(0x63).U8(0);
            foreach (int v in new[] { dx, 0, 0, 0 }) InstanceProtocol.CompactInt(w, v);
            Session.Handle(w.U8(0).ToArray(), now);
        }
    }

    // As a Hull is laid: 0 under the strip, then 1 to 4 away from it.
    static Poe2FieldGround Field(IReadOnlyList<byte[]> grids, int y = DoorY) => Poe2FieldGround.Of((DoorX, y), -MathF.PI / 2, 36, Side, grids, shut =>
    {
        foreach (var grid in shut)
            for (int cy = y - 14; cy <= y + 14; cy++)
                for (int x = DoorX - 7; x <= DoorX + 7; x++)
                    grid[cy * Side + x] = Math.Min(grid[cy * Side + x], (byte)Math.Max(0, Math.Abs(x - DoorX) - 3));
    });

    static ServerObjectPoe2 FieldDoor(int y = DoorY) => new(InstanceSessionPoe2.BossForceFieldDoor, DoorX, y, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"]);

    static Hall Enter(int player, int boss, int? pack = null, bool ground = true, int[]? doors = null, byte[]? level = null, bool next = false,
        BossArenaPoe2? arena = null)
    {
        byte[] walk = [.. level ?? Enumerable.Repeat((byte)5, Side * Side)];
        for (int y = 0; y < Side; y++)
            if (Math.Abs(y - DoorY) > 10) for (int x = DoorX - 1; x <= DoorX + 1; x++) walk[y * Side + x] = 0;
        byte[] shots = [.. walk];
        doors ??= [DoorY];
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{Rootdredge}}","row":1,"name":"B","areas":[],"killFlag":"BossKilled","bar":true,"skills":[]}]}""");
        var monsters = new List<Poe2Monster> { Monster(Rootdredge, 1, boss, 1000, 30, ["door_type"], table) };
        if (pack is { } x0) monsters.Add(Monster(Corpse, 2, x0, 40, 30, [], table));
        if (next) monsters.Add(Monster(Beetle, 2, boss, 40, 30, [], table, dormant: true));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player, GridY: DoorY, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkable: InstanceSessionPoe2.Walkable(walk, Side, Side), monsters: monsters, random: new Random(3), serverObjects: [.. doors.Select(FieldDoor)])
        {
            BossTable = table, FieldGrounds = ground ? [.. doors.Select(y => Field([walk, shots], y))] : [],
            WalkArea = Poe2Pathfinder.Area.FromGrid(walk, Side, Side), ShotGrid = (shots, Side, Side),
        };
        session.OverrideBoss(Rootdredge, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }], Arena = arena });
        var hall = new Hall { Walk = walk, Shots = shots, Session = session };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return hall;
    }

    static List<bool> Blockages(IEnumerable<byte[]> sent) =>
        [.. sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == ChestObjectPoe2.BlockageId).Select(m => m[13] == 1)];

    static void Reset(InstanceSessionPoe2 s, double now) => _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ResetBosses",
        BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [now])!).ToList();

    [Fact]
    public void The_field_closes_walk_and_shots_for_the_fight_and_the_client_hears_of_it()
    {
        var hall = Enter(player: 290, boss: 320);
        byte[] walk = [.. hall.Walk], shots = [.. hall.Shots];
        Assert.True(hall.Joined());
        var sent = Run(hall.Session, 0, 1);
        Assert.Equal([true], Blockages(sent));
        uint door = hall.Session.ServerObjectId(0);
        Assert.Contains(sent, m => m.AsSpan().SequenceEqual(new LoginWriter().U16(0x1f1).U32(door).U32(0).U8(0).U16(0).U8(1).U8(0).ToArray()));
        Assert.False(hall.Joined());
        Assert.Equal(0, hall.Shots[DoorY * Side + DoorX]);
        // Who gets the door now gets it shut.
        var blob = hall.Session.ServerObjects[0].Blob();
        Assert.Equal([1, 0, 0], blob[^3..]);

        // Dead: every cell is back.
        sent = Damage(hall.Session, 1_000_000, 1.1);
        Assert.Equal([false], Blockages(sent));
        Assert.Equal(walk, hall.Walk);
        Assert.Equal(shots, hall.Shots);
        Assert.Empty(Blockages(Run(hall.Session, 1.15, 3)));
        Assert.True(hall.Joined());
    }

    [Fact]
    public void A_reset_opens_the_field_and_the_next_fight_closes_it()
    {
        var hall = Enter(player: 290, boss: 320);
        byte[] walk = [.. hall.Walk];
        Run(hall.Session, 0, 1);
        Reset(hall.Session, 1.1);
        Assert.False(hall.Up);
        Assert.Equal(walk, hall.Walk);
        Run(hall.Session, 1.15, 4);
        Assert.True(hall.Up);
        Assert.False(hall.Joined());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_player_cannot_walk_out_of_the_fight(bool ground)
    {
        var hall = Enter(player: 290, boss: 320, ground: ground);
        Run(hall.Session, 0, 1);
        Assert.Equal(2, hall.Session.ServerObjects[0].TransitionState);
        hall.Hold(-127, 1.05);
        Run(hall.Session, 1.1, 5);
        int x = hall.Session.PlayerCellAt(5).X;
        if (ground) Assert.InRange(x, DoorX + 4, DoorX + 8);
        else Assert.True(x < DoorX - 10, $"{x}");       // the picture alone holds nobody

        // Won: the same way is free.
        Damage(hall.Session, 1_000_000, 5.05);
        hall.Hold(-127, 5.1);
        Run(hall.Session, 5.15, 9);
        Assert.True(hall.Session.PlayerCellAt(9).X < DoorX - 10);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monster_outside_does_not_come_through(bool ground)
    {
        var hall = Enter(player: 290, boss: 320, pack: 225, ground: ground);
        int nearest = 0;
        for (double t = 0; t < 8; t += 0.05)
        {
            hall.Session.Tick(t);
            if (hall.Session.MonsterLife(1) > 0) nearest = Math.Max(nearest, hall.Session.MonsterCell(1, t).X);
        }
        if (ground) Assert.True(nearest < DoorX, $"{nearest}");
        else Assert.True(nearest > DoorX + 10, $"{nearest}");
    }

    [Theory]
    [InlineData(252)]
    [InlineData(250)]
    public void Who_stands_in_the_doorway_is_put_inside_and_walks_on(int x)
    {
        var hall = Enter(player: x, boss: 320);
        var sent = Run(hall.Session, 0, 0.3);
        Assert.True(hall.Up);
        var at = hall.Session.PlayerCellAt(0.3);
        Assert.Equal((DoorX + 4, DoorY), at);
        Assert.Contains(sent, m => m.AsSpan().SequenceEqual(InstanceMovementPoe2.Teleport(0x1000, at.X, at.Y)));
        hall.Hold(127, 0.35);
        Run(hall.Session, 0.4, 1.5);
        Assert.True(hall.Session.PlayerCellAt(1.5).X > at.X + 10);
    }

    [Fact]
    public void A_monster_in_the_doorway_is_put_where_it_has_room()
    {
        var hall = Enter(player: 290, boss: 320, pack: 247);
        // It hunts the player as soon as he is there: the fight starts in the same tick as its first step.
        var sent = new List<byte[]>();
        double t = 0;
        for (; t < 2 && !hall.Up; t += 0.05) sent.AddRange(hall.Session.Tick(t));
        Assert.True(hall.Up);
        var at = hall.Session.MonsterCell(1, t);
        Assert.True(hall.Value(at.X, at.Y) >= 4, $"{at} {hall.Value(at.X, at.Y)}");
    }

    // Most bosses past Act 1 notice the player from outside their door. Recorded five of five: the fight begins with the player inside (Poe2ArenaDoors.ShutsInside).
    [Fact]
    public void The_fight_and_the_field_wait_for_a_player_who_is_still_outside()
    {
        var hall = Enter(player: 225, boss: 310);
        var sent = Run(hall.Session, 0, 1);
        Assert.False(hall.Session.BossFighting(0));
        Assert.False(hall.Up);
        Assert.Equal(1, hall.Session.ServerObjects[0].TransitionState);
        Assert.Empty(Blockages(sent));
        Assert.True(hall.Joined());

        hall.Hold(127, 1.05);
        var ends = Run(hall.Session, 1.1, 4);
        Assert.Equal([true], Blockages(ends));
        Assert.True(hall.Up);
        Assert.True(hall.Session.PlayerCellAt(4).X > DoorX + 3);
    }

    [Fact]
    public void The_field_goes_down_for_a_player_who_was_put_outside()
    {
        var hall = Enter(player: 290, boss: 320);
        Run(hall.Session, 0, 1);
        Assert.True(hall.Up);
        hall.Session.PlaceFar(200, DoorY, 1.1);     // as a checkpoint's travel does
        Assert.Equal([false], Blockages(Run(hall.Session, 1.15, 2)));
        Assert.True(hall.Joined());
        hall.Session.PlaceFar(290, DoorY, 2.1);
        Assert.Equal([true], Blockages(Run(hall.Session, 2.15, 3)));
    }

    // Seen live on 2026-12-28: Draven's door is farther from him than the radius that ends his fight.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_player_held_at_the_field_is_not_out_of_the_arena(bool ground)
    {
        var hall = Enter(player: 290, boss: 320, ground: ground, arena: new() { RadiusCells = 40, ResetAfterSeconds = 2 });
        Run(hall.Session, 0, 1);
        Damage(hall.Session, 300, 1.05);
        int life = hall.Session.MonsterLife(0);
        Assert.InRange(life, 1, 999);
        if (ground) hall.Hold(-127, 1.1);
        else hall.Session.PlaceFar(DoorX + 5, DoorY, 1.1);      // nothing known of the ground: the radius alone
        var sent = new List<byte[]>();
        bool fights = true;
        for (double t = 1.15; t < 12; t += 0.05)
        {
            sent.AddRange(hall.Session.Tick(t));
            fights &= hall.Session.BossFighting(0);
        }
        Assert.InRange(hall.Session.PlayerCellAt(12).X, DoorX + 4, DoorX + 8);
        Assert.Equal(ground, fights);
        if (!ground) return;
        Assert.Empty(Blockages(sent));
        Assert.True(hall.Up);
        Assert.False(hall.Joined());
        Assert.InRange(hall.Session.MonsterLife(0), 1, life);
    }

    [Fact]
    public void The_radius_still_ends_the_fight_of_a_player_who_was_put_outside()
    {
        var hall = Enter(player: 290, boss: 320, arena: new() { RadiusCells = 40, ResetAfterSeconds = 2 });
        Run(hall.Session, 0, 1);
        Damage(hall.Session, 300, 1.05);
        hall.Session.PlaceFar(200, DoorY, 1.1);
        Run(hall.Session, 1.15, 2.5);
        Assert.True(hall.Session.BossFighting(0));
        Assert.False(hall.Up);
        Run(hall.Session, 2.55, 6);
        Assert.False(hall.Session.BossFighting(0));
        Assert.Equal(1000, hall.Session.MonsterLife(0));
        Assert.True(hall.Joined());
    }

    [Fact]
    public void A_player_who_dies_inside_and_revives_outside_can_walk_in_again()
    {
        var hall = Enter(player: 290, boss: 320);
        Run(hall.Session, 0, 1);
        hall.Session.PlaceFar(290, DoorY, 1.05);
        typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hall.Session, 0);
        Run(hall.Session, 1.1, 1.5);
        Assert.True(hall.Up);
        hall.Session.Handle(ResurrectAtCheckpoint, 1.6);
        Assert.False(hall.Up);
        Assert.True(hall.Joined());
    }

    [Fact]
    public void Who_leaves_the_area_finds_the_doorway_open_again()
    {
        byte[] level = [.. Enumerable.Repeat((byte)5, Side * Side)];
        var first = Enter(player: 290, boss: 320, level: level);
        Run(first.Session, 0, 1);
        Assert.False(first.Joined());
        var second = Enter(player: 200, boss: 320, level: level);
        Assert.True(second.Joined());
        Assert.False(second.Up);
        Assert.All(level, c => Assert.Equal(5, c));
    }

    [Fact]
    public void Doors_that_overlap_close_and_open_together()
    {
        var hall = Enter(player: 290, boss: 320, doors: [DoorY - 8, DoorY + 8]);
        byte[] walk = [.. hall.Walk];
        Assert.Equal([true, true], Blockages(Run(hall.Session, 0, 1)));
        Assert.False(hall.Joined());
        Damage(hall.Session, 1_000_000, 1.1);
        Assert.Equal(walk, hall.Walk);
        Assert.All(hall.Session.ServerObjects, o => Assert.False(o.Shut));
    }

    [Fact]
    public void A_later_form_closes_none()
    {
        var hall = Enter(player: 290, boss: 320, next: true);
        hall.Session.OverrideBoss(Beetle, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        Run(hall.Session, 0, 1);
        Assert.True(hall.Up);
        var sent = new BossContextPoe2(hall.Session, 0).HandOver(1.1, Beetle).ToList();
        Assert.Equal([false], Blockages(sent));
        Assert.Empty(Blockages(Run(hall.Session, 1.15, 4)));
        Assert.True(hall.Joined());
    }

    // Without the game files nothing is known of the ground: the picture, as before, and the client's ground stays open too.
    [Fact]
    public void A_door_of_unknown_ground_stays_a_picture()
    {
        var hall = Enter(player: 290, boss: 320, ground: false);
        Assert.Empty(Blockages(Run(hall.Session, 0, 1)));
        Assert.Equal(2, hall.Session.ServerObjects[0].TransitionState);
        Assert.False(hall.Up);
        Assert.True(hall.Joined());
    }

    [Fact]
    public void His_minions_left_outside_are_brought_to_him()
    {
        var hall = Enter(player: 290, boss: 320);
        var table = Poe2Bosses.Parse("""{"bosses":[]}""");
        var beast = Monster(Beetle, 2, 220, 40, 30, [], table);
        var minion = new InstanceSessionPoe2.Minion { Id = 0x7001, Monster = beast, Life = 40, Expires = double.PositiveInfinity, Walk = new MonsterWalk(220, DoorY, 30) };
        ((List<InstanceSessionPoe2.Minion>)typeof(InstanceSessionPoe2).GetField("_minions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hall.Session)!).Add(minion);
        Run(hall.Session, 0, 0.5);
        Assert.True(hall.Up);
        Assert.True(minion.Walk.Cell(0.5).X > DoorX + 3, $"{minion.Walk.Cell(0.5)}");
    }
}
