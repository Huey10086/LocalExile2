using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The monsters' bodies in the player's way (PORTING-POE2.md, "Bodies in the player's way"): the walk goes round them on
/// the client's path, stands where there is no way, and a roll is stopped by a body's own disc alone.</summary>
public sealed class PlayerBodiesPoe2Tests
{
    const int Size = 3, Reach = 4 + Size;   // the player's body and the monster's

    // The Warrior at (200, 200), open ground of 20 x 20 tiles, and monsters without an attack: they stand.
    static InstanceSessionPoe2 InWorld(bool bodies, Func<int, int, bool>? walkable, params (int X, int Y)[] monsters) => InWorld(bodies, walkable, Size, 0, monsters);

    static InstanceSessionPoe2 InWorld(bool bodies, Func<int, int, bool>? walkable, int size, int secondary, params (int X, int Y)[] monsters)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 70, ObjectSize: size, SecondarySize: secondary);
        walkable ??= (_, _) => true;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: walkable,
            monsters: [.. monsters.Select(m => new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(m.X, m.Y, 20, MonsterObjectPoe2.BaseComponents),
                variety, null, null))]) { PlayerBodiesEnabled = bodies };
        session.WalkArea = new(460, 460, (x, y) => walkable(x, y) ? 255 : 0);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static byte[] Move(int dx, int dy)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        InstanceProtocol.CompactInt(w, dx); InstanceProtocol.CompactInt(w, dy);
        InstanceProtocol.CompactInt(w, 0); InstanceProtocol.CompactInt(w, 0);
        return w.U8(0).ToArray();
    }

    static byte[] Roll(int x, int y) =>
        new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(Poe2StartingSkills.DodgeRollId).U16(0x0400).U8(0xff).U8(0).U32((uint)x).U32((uint)y).ToArray();

    static List<(int X, int Y)> Cells(InstanceSessionPoe2 session, double until)
    {
        var cells = new List<(int X, int Y)>();
        for (double t = 0.02; t <= until; t += 0.02) { session.Tick(t); cells.Add(session.Walk.Cell(t)); }
        return cells;
    }

    static int Square((int X, int Y) a, (int X, int Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    [Fact]
    public void A_held_direction_goes_round_a_monster()
    {
        var session = InWorld(true, null, (220, 200));
        session.Handle(Move(180, 0), 0);
        var cells = Cells(session, 1.5);
        Assert.All(cells, c => Assert.True(Square(c, (220, 200)) >= Reach * Reach, $"{c} is in the monster"));
        Assert.True(cells[^1].X > 235, $"{cells[^1]}");          // past it: 55 cells of walk

        var through = InWorld(false, null, (220, 200));
        through.Handle(Move(180, 0), 0);
        Assert.Contains((220, 200), Cells(through, 1.5));
    }

    [Fact]
    public void A_monster_that_fills_the_way_stops_the_walk()
    {
        // A lane five cells wide: no way past.
        var session = InWorld(true, (_, y) => y is >= 198 and <= 202, (220, 200));
        session.Handle(Move(180, 0), 0);
        var cells = Cells(session, 1.5);
        Assert.All(cells, c => Assert.True(Square(c, (220, 200)) >= Reach * Reach, $"{c} is in the monster"));
        Assert.InRange(cells[^1].X, 208, 213);                    // up to it
        Assert.Equal(cells[^1], cells[^20]);                      // and stands there
        session.Handle(Move(-180, 0), 1.5);                       // the way back is free
        session.Tick(2);
        Assert.InRange(session.Walk.Cell(2).X, 188, 197);
    }

    [Fact]
    public void A_player_inside_a_body_walks_and_rolls_out_of_it()
    {
        var session = InWorld(true, null, (203, 200));
        session.Handle(Move(-180, 0), 0);
        Assert.True(Cells(session, 0.5)[^1].X < 190);
        var roll = InWorld(true, null, (205, 200));   // 5 apart: closer than 7, outside the monster's own disc
        roll.Handle(Roll(30, 0), 0);
        Assert.All(Cells(roll, 1), c => Assert.True(Square(c, (205, 200)) >= Size * Size, $"{c} is in the monster"));
        roll = InWorld(true, null, (205, 200));
        roll.Handle(Roll(-30, 0), 0);
        Assert.True(Cells(roll, 1)[^1].X < 160);
    }

    [Fact]
    public void A_walk_does_not_depend_on_how_often_it_is_asked()
    {
        var often = InWorld(true, null, (220, 202), (232, 195));
        often.Handle(Move(180, 0), 0);
        var last = Cells(often, 1.4)[^1];
        var once = InWorld(true, null, (220, 202), (232, 195));
        once.Handle(Move(180, 0), 0);
        once.Tick(0.02);                                          // takes the player's own speed
        var at = once.Walk.Cell(1.4);
        Assert.True(Square(last, at) <= 2, $"{last} {at}");
    }

    [Fact]
    public void A_roll_is_stopped_by_a_bodys_own_disc_only()
    {
        // In the lane the path ends before the monster, and the roll goes on straight at it.
        var session = InWorld(true, (_, y) => y is >= 198 and <= 202, (225, 200));
        session.Handle(Roll(30, 0), 0);
        var cells = Cells(session, 1);
        Assert.All(cells, c => Assert.True(Square(c, (225, 200)) >= Size * Size, $"{c} is in the monster"));
        Assert.True(cells[^1].X < 225);

        var open = InWorld(true, null, (225, 200));
        open.Handle(Roll(30, 0), 0);
        cells = Cells(open, 1);
        Assert.All(cells, c => Assert.True(Square(c, (225, 200)) >= Size * Size, $"{c} is in the monster"));
        Assert.True(cells[^1].X > 235, $"{cells[^1]}");          // round it on open ground
    }

    // Two rolls of the real client beside the Miller (2026-12-27, records 32780 and 32797; object_size 5, secondary 8), here from
    // (200, 200): where he stood, the aim, and a cell the client's roll came to. It went straight past him, 7 to 8 cells from his middle; by a
    // walk's rule (8 + 4 cells) the server's went round him or stood, and was up to 32 cells off.
    [Theory]
    [InlineData(-2, -12, -2, -2, -34, -33)]
    [InlineData(-11, 0, -2, 2, -26, 27)]
    public void A_roll_goes_past_a_large_body_by_its_object_size(int bossX, int bossY, int aimX, int aimY, int toX, int toY)
    {
        double Off(bool byObjectSize)
        {
            var session = InWorld(true, null, 5, 8, (200 + bossX, 200 + bossY));
            session.RollBodiesByObjectSize = byObjectSize;
            session.Handle(Roll(aimX, aimY), 0);
            return Cells(session, 1).Min(c => Math.Sqrt(Square(c, (200 + toX, 200 + toY))));
        }
        Assert.InRange(Off(true), 0, 2);
        Assert.True(Off(false) > 4, $"{Off(false)}: the case does not tell the two rules apart");
    }

    // The walk keeps the larger size: 8 and the player's 4.
    [Fact]
    public void A_walk_keeps_off_a_large_body_by_its_larger_size()
    {
        var session = InWorld(true, null, 5, 8, (225, 200));
        session.Handle(Move(180, 0), 0);
        double nearest = Cells(session, 1.5).Min(c => Math.Sqrt(Square(c, (225, 200))));
        Assert.True(nearest >= 11.5 && nearest < 13, $"{nearest}");   // (between two corners of the path half a cell nearer than 12)
    }
}
