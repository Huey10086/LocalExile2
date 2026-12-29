using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client's body rule (<see cref="Poe2Bodies"/>; PORTING-POE2.md, "Monster bodies on the client"): a step
/// into a cell closer to a body than the two sizes is refused. The other monsters are bodies to a monster as in client 1.0;
/// Game_POE2_MONSTER_BODIES=0 turns that off.</summary>
public class MonsterBodiesPoe2Tests
{
    [Fact]
    public void A_step_is_refused_closer_than_the_two_sizes_in_whole_cells()
    {
        // 0x141e00b30: d² < (max(body + mover + 1, 1) − 1)².
        var guard = new Poe2Pathfinder.Body(10, 0, 3);
        Assert.False(Poe2Bodies.Blocks((4, 0), 3, guard));     // 6 apart: touching is allowed
        Assert.True(Poe2Bodies.Blocks((5, 0), 3, guard));
        Assert.True(Poe2Bodies.Blocks((6, 4), 3, guard));      // 16 + 16 < 36
        Assert.True(Poe2Bodies.Blocks((5, 3), 3, guard));      // 25 + 9 < 36
        Assert.False(Poe2Bodies.Blocks((4, 3), 3, guard));     // 36 + 9
        Assert.True(Poe2Bodies.Blocks((4, 3), 4, guard));      // 45 < 49
        // Sizes 0 against 0: nothing blocks, not even the same cell.
        Assert.False(Poe2Bodies.Blocks((0, 0), 0, new(0, 0, 0)));
    }

    [Fact]
    public void A_walk_stands_on_the_cell_before_the_first_refused_step()
    {
        IReadOnlyList<(int X, int Y)> path = [(0, 0), (20, 0)];
        var walked = Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 0, 3)]);
        // (7, 0) is 5 from the body: refused; it stands on (6, 0).
        Assert.Equal([(0, 0), (6, 0)], walked);
        // Nothing in the way: the path itself.
        Assert.Same(path, Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 10, 3)]));
        // A turn: the first segment is walked whole, the second up to its refused step.
        Assert.Equal([(0, 0), (10, 0), (10, 5)], Poe2Bodies.WalkUntilBlocked([(0, 0), (10, 0), (10, 20)], 2, [new(10, 9, 2)]));
    }

    [Fact]
    public void A_walker_inside_a_body_cannot_step_while_every_next_cell_is_inside_too()
    {
        Assert.Equal([(10, 0)], Poe2Bodies.WalkUntilBlocked([(10, 0), (20, 0)], 3, [new(12, 0, 3)]));
        // Walking away it is free once the next cell is outside: from (8, 0) the next, (7, 0), is 5 from (12, 0); from
        // (7, 0) the next, (6, 0), is 6.
        Assert.Equal([(8, 0)], Poe2Bodies.WalkUntilBlocked([(8, 0), (0, 0)], 3, [new(12, 0, 3)]));
        IReadOnlyList<(int X, int Y)> away = [(7, 0), (0, 0)];
        Assert.Same(away, Poe2Bodies.WalkUntilBlocked(away, 3, [new(12, 0, 3)]));
    }

    [Fact]
    public void A_walk_begun_inside_a_body_steps_out_of_it_and_into_no_other()
    {
        // The client's way out (0x1420f4fd1): through every body until the first cell that is free of them all.
        IReadOnlyList<(int X, int Y)> path = [(10, 0), (30, 0)];
        Assert.Same(path, Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 0, 3)], wayOut: true));
        // Free from (18, 0) on; the next body refuses (25, 0).
        Assert.Equal([(10, 0), (24, 0)], Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 0, 3), new(30, 0, 3)], wayOut: true));
        // Two bodies that touch are one: the first free cell is behind both.
        Assert.Same(path, Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 0, 3), new(20, 0, 3)], wayOut: true));
        // Never on a free cell: it walks its whole path.
        Assert.Same(path, Poe2Bodies.WalkUntilBlocked(path, 3, [new(12, 0, 3), new(20, 0, 3), new(29, 0, 3)], wayOut: true));
    }

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // A Rotting Guard (ObjectSize 3) at (20, 46) chasing the player at (80, 46), and a second guard without an attack (it
    // never moves) standing at (45, 46) on the straight line, on 4 × 4 tiles of open ground.
    static InstanceSessionPoe2 Chase(bool bodies, int size = 3, int secondary = 0, bool narrow = false, bool checkpoint = false)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 70,
            ObjectSize: size, SecondarySize: secondary);
        var attack = new Poe2Monsters.Attack(10, 10, 2000, 7, 21391, 26777);
        Poe2Monster Guard(int x, int y, Poe2Monsters.Attack? a) =>
            new(variety.Id, 1736, 2, new MonsterObjectPoe2(x, y, 20, MonsterObjectPoe2.BaseComponents), variety, null, a);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 80, GridY: 46, Life: 5800,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))), walkable: (_, _) => true,
            serverObjects: checkpoint ? [new(ServerObjectPoe2.CheckpointPath, 45, 46, ["Positioned"])] : null,
            monsters: narrow || checkpoint ? [Guard(20, 46, attack)] : [Guard(20, 46, attack), Guard(45, 46, null)])
        {
            MonsterBodiesEnabled = bodies,
        };
        int w = 4 * 23;
        var cells = new byte[w * w];
        Array.Fill(cells, (byte)5);
        if (narrow) for (int y = 0; y < w; y++) Array.Fill(cells, (byte)2, y * w + 35, 25);
        session.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, w, w);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Fact]
    public void Walls_ask_only_the_object_size()
    {
        // Ground of walk value 2 between the two: an object size of 1 passes, its body of 5 only concerns other bodies.
        var session = Chase(bodies: true, size: 1, secondary: 5, narrow: true);
        for (double t = 0; t <= 8; t += 0.05) session.Tick(t);
        Assert.True(Apart(session.MonsterPosition(0, 8), (80, 46)) < 14, $"{session.MonsterPosition(0, 8)}");
        session = Chase(bodies: true, size: 2, narrow: true);
        for (double t = 0; t <= 8; t += 0.05) session.Tick(t);
        Assert.True(session.MonsterPosition(0, 8).X < 36, $"{session.MonsterPosition(0, 8)}");
    }

    static double Apart((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monster_walks_round_another_one(bool bodies)
    {
        var session = Chase(bodies);
        double closest = double.MaxValue;
        for (double t = 0; t <= 8; t += 0.05)
        {
            session.Tick(t);
            closest = Math.Min(closest, Apart(session.MonsterPosition(0, t), (45, 46)));
        }

        if (bodies)
        {
            // Round the standing guard's ring (the walk is whole cells; between two waypoints the estimate is on the line).
            Assert.True(closest >= 5, $"closest {closest}");
            Assert.True(Apart(session.MonsterPosition(0, 8), (80, 46)) < 12, $"{session.MonsterPosition(0, 8)}");
        }
        // As build 0.5.5 drew them: straight through.
        else Assert.True(closest < 1.5, $"closest {closest}");
    }

    [Fact]
    public void A_monster_walks_round_a_checkpoint()
    {
        // Checkpoint.ot: blocking, object_size 2. Its body and the guard's touch at 5 cells.
        var session = Chase(bodies: true, checkpoint: true);
        double closest = double.MaxValue;
        for (double t = 0; t <= 8; t += 0.05)
        {
            session.Tick(t);
            var at = session.MonsterCell(0, t);
            closest = Math.Min(closest, Apart((at.X, at.Y), (45, 46)));
        }
        Assert.InRange(closest, 5, 8);
        Assert.True(Apart(session.MonsterPosition(0, 8), (80, 46)) < 12, $"{session.MonsterPosition(0, 8)}");
    }

    // Monsters on 6 × 6 tiles of open ground, every one with a melee attack, the player at (60, 46).
    static InstanceSessionPoe2 Crowd(params (int X, int Y, int Size, int Reach)[] monsters)
    {
        Poe2Monster Of((int X, int Y, int Size, int Reach) m)
        {
            var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
                [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: m.Reach, MovementSpeed: 7,
                MaxAgroRange: 105, ObjectSize: 2, SecondarySize: m.Size);
            return new(variety.Id, 1736, 2, new MonsterObjectPoe2(m.X, m.Y, 20, MonsterObjectPoe2.BaseComponents), variety, null,
                new Poe2Monsters.Attack(1, 1, 2000, m.Reach, 21391, 26777));
        }
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 60, GridY: 46, Life: 580000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))), walkable: (x, y) => x is >= 0 and < 138 && y is >= 0 and < 138,
            monsters: [.. monsters.Select(Of)])
        {
            MonsterBodiesEnabled = true,
        };
        var cells = new byte[138 * 138];
        Array.Fill(cells, (byte)5);
        session.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, 138, 138);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // Ticks from `from` to `to`; how often each monster changed its cell, and how near two bodies came (cells beyond touching).
    static (int[] Changes, double Closest) Run(InstanceSessionPoe2 session, (int X, int Y, int Size, int Reach)[] monsters, double from, double to)
    {
        var changes = new int[monsters.Length];
        var last = monsters.Select((_, i) => session.MonsterCell(i, from)).ToArray();
        double closest = double.MaxValue;
        for (int k = 1; from + k * 0.033 <= to; k++)
        {
            double t = from + k * 0.033;
            session.Tick(t);
            for (int i = 0; i < monsters.Length; i++)
            {
                var c = session.MonsterCell(i, t);
                if (c != last[i]) changes[i]++;
                last[i] = c;
                for (int j = 0; j < i; j++)
                    closest = Math.Min(closest, Apart(c, last[j]) - Math.Max(2, monsters[i].Size) - Math.Max(2, monsters[j].Size));
            }
        }
        return (changes, closest);
    }

    [Fact]
    public void Monsters_behind_a_full_front_stand_and_come_on_when_there_is_room()
    {
        // The crowd of G1_2 that twitched (melee-speed-roll, seed 2): two Urchin Hags and a Melee Urchin at the player, two
        // Drowned behind them.
        (int X, int Y, int Size, int Reach)[] crowd = [(47, 53, 3, 7), (44, 39, 3, 7), (55, 56, 5, 10), (53, 37, 5, 10), (53, 47, 3, 6)];
        var session = Crowd(crowd);
        Run(session, crowd, 0, 6);
        var (changes, closest) = Run(session, crowd, 6, 23);
        Assert.True(changes[0] <= 10 && changes[1] <= 10, $"cell changes in 17 s: {string.Join(", ", changes)}");
        Assert.True(closest >= 0, $"{closest}");

        // The player goes 30 cells on: everyone comes after it and at least one of the two reaches it.
        session.Walk.Place(95, 80, 23);
        Run(session, crowd, 23, 40);
        var near = Enumerable.Range(0, crowd.Length).Select(i => Math.Round(Apart(session.MonsterPosition(i, 40), (95, 80)), 1)).ToArray();
        Assert.True(near.All(d => d < 22), string.Join(", ", near));
    }

    [Fact]
    public void Two_monsters_that_cross_do_not_walk_into_each_other()
    {
        // The two Drowned of the same area that came 5 cells apart (sizes 3 and 3) and could not take a step from there.
        (int X, int Y, int Size, int Reach)[] pair = [(10, 46, 3, 7), (12, 55, 3, 7), (10, 38, 3, 7), (3, 47, 3, 7)];
        var session = Crowd(pair);
        var (_, closest) = Run(session, pair, 0, 15);
        Assert.True(closest >= 0, $"{closest}");
        for (int i = 0; i < pair.Length; i++)
            Assert.True(Apart(session.MonsterPosition(i, 15), (60, 46)) < 15, $"{i}: {session.MonsterPosition(i, 15)}");
    }

    [Theory]
    [InlineData(6)]
    [InlineData(10)]
    public void A_pack_surrounds_the_player_and_nobody_freezes(int count)
    {
        var pack = Enumerable.Range(0, count).Select(k => (X: 12 + k % 3 * 7, Y: 35 + k / 3 * 7, Size: 3, Reach: 7)).ToArray();
        var session = Crowd(pack);
        var (_, closest) = Run(session, pack, 0, 20);
        var (changes, _) = Run(session, pack, 20, 37);
        var at = Enumerable.Range(0, count).Select(i => session.MonsterPosition(i, 37)).ToArray();
        string where = string.Join(" ", at.Select(p => $"({p.X:0},{p.Y:0}) {Apart(p, (60, 46)):0.0}")) + $" closest {closest:0.0} changes {string.Join(",", changes)}";
        Assert.True(closest >= 0, where);
        Assert.True(at.Count(p => Apart(p, (60, 46)) <= 14) >= Math.Min(count, 6), where);
        Assert.True(at.All(p => Apart(p, (60, 46)) < 26), where);
        Assert.True(changes.All(c => c <= 10), where);
    }

    // A pack at 40 cells a second, every one with a melee attack, on 8 x 8 tiles (`open`: where the ground is), the player walked
    // along `route` at 45 cells a second from `leaves` on. How near two bodies came (cells beyond touching), once each was out of the others, and the
    // walking orders sent about the monsters.
    static (double Closest, int Orders, InstanceSessionPoe2 Session) Watch((int X, int Y, int Size)[] pack, (int X, int Y)[] route,
        double seconds, Func<int, int, bool>? open = null, double from = 0, double leaves = 0, int reach = 9, bool line = false, List<(int Monster, (int X, int Y) At)>? starts = null,
        bool? byOrder = null, List<double>? blows = null)
    {
        const int W = 8 * 23;
        bool Open(int x, int y) => x is >= 0 and < W && y is >= 0 and < W && (open?.Invoke(x, y) ?? true);
        var cells = new byte[W * W];
        for (int i = 0; i < cells.Length; i++) cells[i] = (byte)(Open(i % W, i / W) ? 7 : 0);
        Poe2Monster Of((int X, int Y, int Size) m)
        {
            var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
                [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: reach, MovementSpeed: 40,
                MaxAgroRange: 200, ObjectSize: 2, SecondarySize: m.Size);
            return new(variety.Id, 1736, 2, new MonsterObjectPoe2(m.X, m.Y, 20, MonsterObjectPoe2.BaseComponents), variety, null,
                new Poe2Monsters.Attack(1, 1, 1500, reach, 21391, 26777));
        }
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: route[0].X, GridY: route[0].Y, Life: 580000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))), walkable: Open, monsters: [.. pack.Select(Of)])
        { MonsterBodiesEnabled = true, MonsterWayOut = true, WalkArea = Poe2Pathfinder.Area.FromGrid(cells, W, W), ShotGrid = (cells, W, W), MonsterStartLine = line };
        if (byOrder is { } chosen) session.ChaseByOrder = chosen;
        // An order she is chased with begins later (0x1ca); after direction moves the order (0x1c8) is the attack itself.
        byte begins = (byte)(session.ChaseByOrder ? 0xca : 0xc8);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double life = session.PlayerLife;
        double closest = double.MaxValue;
        int orders = 0;
        var (x, y, leg) = ((double)route[0].X, (double)route[0].Y, 1);
        for (int k = 1; k * 0.033 <= seconds; k++)
        {
            double t = k * 0.033;
            for (double left = 45 * 0.033; t >= leaves && left > 0 && leg < route.Length;)
            {
                double dx = route[leg].X - x, dy = route[leg].Y - y, far = Math.Sqrt(dx * dx + dy * dy), go = Math.Min(left, far);
                if (far < 1e-9) { leg++; continue; }
                (x, y, left) = (x + dx * go / far, y + dy * go / far, left - go);
            }
            session.Walk.Place((int)Math.Round(x), (int)Math.Round(y), t);
            var sent = session.Tick(t);
            orders += sent.Count(m => m[0] == 1 && m[1] == 0xc8);
            if (session.PlayerLife < life) blows?.Add(t);
            life = session.PlayerLife;
            for (int i = 0; i < pack.Length; i++)
                if (sent.Any(m => m.Length > 6 && m[0] == 1 && m[1] == begins && (uint)(m[2] << 24 | m[3] << 16 | m[4] << 8 | m[5]) == session.MonsterId(i))) starts?.Add((i, session.MonsterCell(i, t)));
            for (int i = 0; t >= from && i < pack.Length; i++)
                for (int j = 0; j < i; j++)
                    closest = Math.Min(closest, Apart(session.MonsterCell(i, t), session.MonsterCell(j, t)) - pack[i].Size - pack[j].Size);
        }
        return (closest, orders, session);
    }

    static (int X, int Y, int Size)[] Pack(int count, int size) =>
        [.. Enumerable.Range(0, count).Select(k => (10 + k % 5 * (2 * size + 1), 40 + k / 5 * (2 * size + 1), size))];

    // Every monster is within `far` cells of the player.
    static void AssertAllCame(InstanceSessionPoe2 session, int count, (int X, int Y) player, double at, double far)
    {
        var left = Enumerable.Range(0, count).Select(i => Math.Round(Apart(session.MonsterCell(i, at), player), 1)).ToArray();
        Assert.True(left.All(d => d <= far), string.Join(", ", left));
    }

    [Theory]
    [InlineData(6, 3)]
    [InlineData(12, 4)]
    [InlineData(6, 8)]    // large bodies
    public void A_pack_round_a_walking_player_keeps_apart_and_nobody_is_left_behind(int count, int size)
    {
        // Forth and back past the pack, then she stands for 6 seconds.
        var (closest, _, session) = Watch(Pack(count, size), [(90, 80), (150, 80), (150, 130), (60, 130), (60, 60), (150, 60), (100, 100)], 16);
        Assert.True(closest > -1, $"{closest}");
        AssertAllCame(session, count, (100, 100), 15.98, 4 + 5 * size + 10);
    }

    // The client starts an attack on a clear line only and walks the monster first (0x141c1d3a0). A long reach over a wall: without the line test
    // they strike through it from where they come to; with it they all go round to the door. The first strike from in it, the others wait behind them.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void A_pack_strikes_on_a_clear_line_only_and_comes_round_the_wall(bool line, bool byOrder)
    {
        bool Open(int x, int y) => x is < 80 or > 84 || y is >= 100 and <= 120;
        var starts = new List<(int Monster, (int X, int Y) At)>();
        List<double> blows = [];
        var (_, _, session) = Watch(Pack(6, 3), [(94, 50)], 14, Open, reach: 60, line: line, starts: starts, byOrder: byOrder, blows: blows);
        // (A closed cell within the target's own size, 4, is none.)
        var barred = starts.Where(s => Poe2Projectiles.LineCells(s.At, (94, 50)).Any(c => !Open(c.X, c.Y) && Apart(c, (94, 50)) > 4)).ToList();
        string text = $"{starts.Count} starts of {starts.Select(s => s.Monster).Distinct().Count()}, {barred.Count} barred, {blows.Count} blows landed, at {string.Join(" ", Enumerable.Range(0, 6).Select(i => session.MonsterCell(i, 13.98)))}";
        if (!line)
        {
            Assert.True(barred.Count > 0, text);
            return;
        }
        Assert.True(barred.Count == 0, text);
        Assert.True(Enumerable.Range(0, 6).All(i => session.MonsterCell(i, 13.98) is var c && (c.X > 84 || Apart(c, (82, 110)) < 25)), text);
        Assert.True(starts.Count > 0 && blows.Count > 0, text);
    }

    [Theory]
    [InlineData(2, 9)]
    [InlineData(3, 13)]
    [InlineData(4, 17)]
    public void A_pack_held_in_a_doorway_goes_on_when_the_way_is_free(int size, int width)
    {
        // She stands behind a door: some get through and the rest wait. Then she goes on and all come through. (Bodies of 4 and
        // more can lock in a narrower door, three abreast with no way for any of them: PORTING-POE2.md, "The way out".)
        bool Door(int x, int y) => x is < 80 or > 84 || y >= 67 - width / 2 && y <= 67 + width / 2;
        var pack = Pack(8, size);
        var held = Watch(pack, [(94, 67)], 8, Door);
        Assert.True(held.Closest > -1, $"{held.Closest}");
        Assert.Contains(Enumerable.Range(0, 8), i => held.Session.MonsterCell(i, 7.98).X < 80);
        var (closest, _, session) = Watch(pack, [(94, 67), (150, 120)], 18, Door, leaves: 8);
        Assert.True(closest > -1, $"{closest}");
        AssertAllCame(session, 8, (150, 120), 17.98, 4 + 5 * size + 10);
    }

    [Fact]
    public void Monsters_that_stand_inside_each_other_walk_apart()
    {
        // 4 cells apart with sizes 4 and 4: the two of the lab's walk that stood for 37 s.
        var (closest, _, session) = Watch([(40, 80, 4), (44, 80, 4)], [(130, 80)], 5, from: 2);
        AssertAllCame(session, 2, (130, 80), 4.98, 20);
        Assert.True(closest > -1, $"{closest}");
    }

    // Recorded on the official server, 28 Dec, 1.0.1: a chasing monster gets 5.0 orders a second with up to 3 together, 6.0 up to 8, 5.7 up to 15 and 6.9 up to 25 (that one
    // in 2 s only), and 4 to 21 % of them in the very next frame. Ours are blocked more often and get 8.6 here, 11.0 in the lab: red until that is repaired.
    [Fact]
    public void A_pack_of_thirty_sends_no_more_orders_each_than_one_of_six()
    {
        (int, int)[] walk = [(90, 80), (150, 80), (150, 130), (60, 130), (60, 60), (150, 60), (100, 100)];
        double six = Watch(Pack(6, 3), walk, 14, byOrder: true).Orders / 14.0 / 6, thirty = Watch(Pack(30, 3), walk, 14, byOrder: true).Orders / 14.0 / 30;
        Assert.True(six > 0.5 && thirty <= 1000.0 / (6 * InstanceSessionPoe2.FrameMs) + 2, $"{six:0.0} and {thirty:0.0} a second and monster");
    }

    [Fact]
    public void A_pursuer_goes_on_when_the_body_in_a_corridor_leaves()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7,
            MaxAgroRange: 90, ObjectSize: 3);
        Poe2Monster Guard(int x, Poe2Monsters.Attack? a) => new(variety.Id, 1736, 2, new MonsterObjectPoe2(x, 46, 20, MonsterObjectPoe2.BaseComponents), variety, null, a);
        const int w = 4 * 23;
        var cells = new byte[w * w];
        for (int y = 0; y < w; y++) for (int x = 0; x < w; x++) cells[y * w + x] = (byte)(x is > 60 or < 24 || Math.Abs(y - 46) <= 5 ? 5 : 0);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 75, GridY: 46, Life: 5800, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))),
            walkable: (x, y) => x is >= 0 and < w && y is >= 0 and < w && cells[y * w + x] > 0, monsters: [Guard(12, new(10, 10, 2000, 7, 21391, 26777)), Guard(45, null)]) { MonsterBodiesEnabled = true };
        session.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, w, w);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double closest = double.MaxValue, t = 0;
        for (; t <= 12; t += 0.05)
        {
            session.Tick(t);
            var at = session.MonsterCell(0, t);
            closest = Math.Min(closest, Apart((at.X, at.Y), (45, 46)));
            Assert.True(at.X < 45, $"past the blocker at {t}");
        }
        var stood = session.MonsterCell(0, t);
        Assert.InRange(closest, 6, 12);
        Assert.Equal(stood, session.MonsterCell(0, t - 1));
        session.MonsterWalkOf(1).Anchor((85, 85), t);
        double from = t, passed = 0;
        for (; t <= from + 10; t += 0.05)
        {
            session.Tick(t);
            if (passed == 0 && session.MonsterCell(0, t).X >= 46) passed = t - from;
        }
        Assert.InRange(passed, 0.1, 4);                                 // over the very place the body stood on, without a long wait
        Assert.True(Apart(session.MonsterPosition(0, t), (75, 46)) < 12);
    }
}
