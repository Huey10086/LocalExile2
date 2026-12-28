using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A direction held towards walls and monsters (PORTING-POE2.md, "A held direction"): the client's path search decides, round
/// both together, whether the player goes round or stands.</summary>
public sealed class HeldDirectionPoe2Tests
{
    const int Size = 5, Reach = 4 + Size;

    static InstanceSessionPoe2 InWorld(Func<int, int, bool> open, params (int X, int Y)[] monsters)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 70, ObjectSize: Size);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkSpeed: 36.7, walkable: open,
            monsters: [.. monsters.Select(m => new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(m.X, m.Y, 20, MonsterObjectPoe2.BaseComponents),
                variety, null, null))]) { PlayerBodiesEnabled = true, SearchesRoundWalls = true, WalkArea = new(460, 460, (x, y) => open(x, y) ? 255 : 0) };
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

    static List<(int X, int Y)> Cells(InstanceSessionPoe2 session, double until, double from = 0)
    {
        var cells = new List<(int X, int Y)>();
        for (double t = from + 0.02; t <= until; t += 0.02) { session.Tick(t); cells.Add(session.Walk.Cell(t)); }
        return cells;
    }

    static bool In((int X, int Y) a, (int X, int Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) < Reach * Reach;

    // The film's 09:02 walk: the server stood behind an obstacle that she went round.
    [Theory]
    [InlineData(180, 0)]
    [InlineData(127, 127)]
    public void A_pillar_is_gone_round_at_full_speed(int dx, int dy)
    {
        (int X, int Y) middle = dy == 0 ? (212, 200) : (209, 209);
        bool Open(int x, int y) => Math.Abs(x - middle.X) > 4 || Math.Abs(y - middle.Y) > 4;
        var session = InWorld(Open);
        session.Handle(Move(dx, dy), 0);
        var cells = Cells(session, 1.5);
        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"{c} is in the wall"));
        double far = (cells[^1].X - 200) * dx / 180.0 + (cells[^1].Y - 200) * dy / 180.0;
        Assert.True(far > 44, $"{cells[^1]}: {far}");     // 55 cells of walk, less the way round

        if (dy != 0) return;                              // aslant the old slide came round a pillar, too
        var sliding = InWorld(Open);
        sliding.SearchesRoundWalls = false;
        sliding.Handle(Move(dx, dy), 0);
        var old = Cells(sliding, 1.5)[^1];
        Assert.True(old.X < 212, $"{old}");
    }

    // The film's 08:51 walk: a wall ahead and a monster beside it. The old slide took him along the wall into the monster.
    [Fact]
    public void Between_a_wall_and_a_monster_he_stands()
    {
        // The strip's right edge is x = 200; the monster stands below, close to it.
        static bool Open(int x, int y) => x is > 185 and <= 200;
        var session = InWorld(Open, (197, 209));
        session.Handle(Move(127, 127), 0);
        var cells = Cells(session, 1.5);
        Assert.All(cells, c => Assert.False(In(c, (197, 209)), $"{c} is in the monster"));
        Assert.Equal(cells[^1], cells[^30]);
        Assert.InRange(cells[^1].Y, 200, 201);
        session.Handle(Move(-127, -127), 1.5);            // away from both he walks
        Assert.True(Cells(session, 2, 1.5)[^1].Y < 190);
    }

    [Fact]
    public void In_a_corner_he_stands_and_does_not_slide()
    {
        static bool Open(int x, int y) => x <= 200 && y <= 200;
        var session = InWorld(Open);
        session.Handle(Move(127, 127), 0);
        Assert.Equal((200, 200), Cells(session, 1)[^1]);
    }

    // The lab's walk of 2026-12-26 09:59:32 in G2_3: she held straight up with a wall over her that ended two cells to her left. The server
    // stood there for a second and she was 53 cells further; with one axis held there is no other to slide on.
    [Fact]
    public void Held_straight_at_a_walls_end_the_walk_goes_past_it()
    {
        static bool Open(int x, int y) => y is < 188 or > 197 || x < 199;
        var session = InWorld(Open);
        session.Handle(Move(0, -180), 0);
        var cells = Cells(session, 1);
        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"{c} is in the wall"));
        Assert.True(cells[^1].Y < 168, $"{cells[^1]}");      // 36.7 cells of walk, less the way round
        var sliding = InWorld(Open);
        sliding.SearchesRoundWalls = false;
        sliding.Handle(Move(0, -180), 0);
        Assert.InRange(Cells(sliding, 1)[^1].Y, 198, 200);
    }

    // The lab's walk of 2026-12-26 10:19:17 in G2_3: seven seconds held at (-22, 179) over open ground, along (-3, 16) to the cell.
    [Theory]
    [InlineData(-22, 179, -3, 16)]
    [InlineData(127, -127, 11, -12)]
    [InlineData(127, 127, 11, 11)]
    [InlineData(0, -180, 0, -17)]
    public void In_the_open_the_walk_goes_to_the_whole_cells_the_client_aims_at(int dx, int dy, int x, int y)
    {
        var session = InWorld((_, _) => true);
        session.Handle(Move(dx, dy), 0);
        var at = Cells(session, 4)[^1];
        double walked = 36.7 * 4, length = Math.Sqrt(x * x + y * y);
        Assert.InRange(at.X, 200 + walked * x / length - 2, 200 + walked * x / length + 2);
        Assert.InRange(at.Y, 200 + walked * y / length - 2, 200 + walked * y / length + 2);
    }

    // The film's 09:02 walk began inside a monster's body: the client's search leads out of it.
    [Fact]
    public void A_walk_begun_inside_a_monster_leads_out_of_it()
    {
        var session = InWorld((_, _) => true, (201, 198));
        session.Handle(Move(127, 127), 0);
        var cells = Cells(session, 1);
        Assert.True(cells[^1].X - 200 + cells[^1].Y - 200 > 36, $"{cells[^1]}");
        Assert.All(cells.SkipWhile(c => In(c, (201, 198))), c => Assert.False(In(c, (201, 198)), $"{c}"));
    }

    [Fact]
    public void The_walk_does_not_depend_on_how_often_it_is_asked()
    {
        static bool Open(int x, int y) => Math.Abs(x - 214) > 5 || y < 195 || y > 209;
        var often = InWorld(Open, (226, 190));
        often.Handle(Move(180, 0), 0);
        var last = Cells(often, 1.4)[^1];
        var once = InWorld(Open, (226, 190));
        once.Handle(Move(180, 0), 0);
        once.Tick(0.02);
        var seldom = once.Walk.Cell(1.4);
        Assert.InRange(seldom.X - last.X, -1, 1);
        Assert.InRange(seldom.Y - last.Y, -1, 1);
    }

    // The 1.0 client joins each corner of the player's path to the furthest of the next five its line reaches; a monster's keeps them.
    [Fact]
    public void The_players_path_has_no_corner_its_lines_can_do_without()
    {
        var random = new Random(7);
        int shorter = 0;
        for (int round = 0; round < 40; round++)
        {
            var walls = new HashSet<(int X, int Y)>();
            for (int k = 0; k < 45; k++)
            {
                int left = random.Next(66, 130), top = random.Next(66, 130), wide = random.Next(1, 9), high = random.Next(1, 9);
                for (int x = left; x < left + wide; x++) for (int y = top; y < top + high; y++) walls.Add((x, y));
            }
            walls.Remove((100, 100));
            var area = new Poe2Pathfinder.Area(230, 230, (x, y) => walls.Contains((x, y)) ? 0 : 5);
            var goal = Poe2HeldWay.Goal((100, 100), (Math.Cos(round), Math.Sin(round)));
            var player = Poe2HeldWay.Path(area, null, (100, 100), goal, []).Waypoints;
            var other = Poe2Pathfinder.Find(area, (100, 100), goal, 0, 4, [], monster: false).Waypoints;
            for (int i = 0; i < player.Count && other.Count <= 6; i++)      // of a longer way each corner saw only five
                for (int j = i + 2; j < Math.Min(i + 6, player.Count); j++)
                    Assert.True(ClientPathfinder.Line(player[i], player[j]).Any(walls.Contains), $"round {round}: {player[i]} sees {player[j]}");
            if (player.Count < other.Count) shorter++;
        }
        Assert.True(shorter > 0, "no path had a corner to spare");
    }

    // While he walks, the line from his own cell starts where he is inside it, so the same cell can give another first corner.
    [Fact]
    public void Where_he_is_inside_his_cell_can_change_the_way()
    {
        int Ways((int X, int Y) corner) => Enumerable.Range(0, 81).Select(k => string.Join(" ", Poe2HeldWay.Path(
                new(230, 230, (x, y) => (x, y) == corner || x == corner.X && y > corner.Y && y < corner.Y + 9 ? 0 : 5), null, (100, 100), (116, 104), [],
                (100 + (k % 9 - 4) / 9.0, 100 + (k / 9 - 4) / 9.0)).Waypoints)).Distinct().Count();
        Assert.Contains(Enumerable.Range(101, 12).SelectMany(x => Enumerable.Range(98, 8).Select(y => (x, y))), c => Ways(c) > 1);
        Assert.Equal(1, Ways((30, 30)));
    }

    // The lab's walk of 2026-12-26 11:11:40: begun inside one monster's body with the next one's behind it. The client walked straight
    // through (its older search, 17 waypoints a time); the server stood after four cells and never walked again.
    [Fact]
    public void A_walk_begun_inside_a_body_goes_on_through_the_next()
    {
        var area = new Poe2Pathfinder.Area(1173, 1500, (_, _) => 9, 6);
        Poe2Pathfinder.Body[] bodies = [new(536, 817, 5), new(536, 826, 4), new(527, 824, 5), new(534, 808, 4), new(549, 816, 4), new(536, 824, 4)];
        var told = new List<string>();
        for (int only = 0; only < 3; only++)
            for (int y = 811; y < 832; y++)
            {
                var some = only == 0 ? bodies[..5] : only == 1 ? [bodies[0], bodies[5], .. bodies[2..5]] : bodies[..1];
                var way = Poe2HeldWay.From(area, null, (535, y), (0, 1), some);
                if (way is { Count: 0 }) told.Add($"{only}: none from {y}, {Poe2HeldWay.Path(area, null, (535, y), (535, y + 16), some)}");
            }
        Assert.True(told.Count == 0, string.Join("; ", told));
    }
}
