using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Where a hit's knockback leaves a monster (PORTING-POE2.md, "Where a knockback ends").</summary>
public class KnockbackPoe2Tests
{
    const byte Right = 64;   // 90.35 degrees of the client's 255

    static InstanceSessionPoe2 World(int size, Func<int, int, int> walk, params (int X, int Y)[] monsters)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1, [], ObjectSize: size);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 180, GridY: 200, Life: 1000), walkable: (x, y) => walk(x, y) >= 1, random: new Random(1),
            monsters: [.. monsters.Select(m => new Poe2Monster(variety.Id, 1, 2, new MonsterObjectPoe2(m.X, m.Y, 1000, MonsterObjectPoe2.BaseComponents), variety))])
        { WalkArea = new Poe2Pathfinder.Area(400, 400, (x, y) => (byte)walk(x, y)) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static double Pushed(InstanceSessionPoe2 s, short percent)
    {
        typeof(InstanceSessionPoe2).GetMethod("PushMonster", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, Right, percent, 0.0]);
        for (int ms = 0; ms <= 200; ms++)
        {
            s.Tick(ms / 1000.0);
            if (s.MonsterCell(0, ms / 1000.0) != (200, 200)) return ms / 1000.0;
        }
        return double.NaN;
    }

    [Fact]
    public void On_open_ground_it_goes_the_whole_way()
    {
        Assert.Equal((6, 0), Poe2Knockback.Offset(Right, 0));
        Assert.Equal((0, -6), Poe2Knockback.Offset(0, 0));
        Assert.Equal((0, -6), Poe2Knockback.Offset(255, 0));   // the byte is of 255, so the last is a full turn
        var s = World(2, (_, _) => 255, (200, 200));
        Assert.Equal(Poe2Knockback.Seconds, Pushed(s, 0), 0.002);
        Assert.Equal((206, 200), s.MonsterCell(0, 0.2));
    }

    // The lab's Titan with mid9 (2026-12-27, 16:09:36, legionnaire 4199): the client walked on after a push, the server's stood until its next decision.
    [Fact]
    public void One_that_walks_goes_on_from_where_the_push_left_it()
    {
        var s = World(2, (_, _) => 255, (200, 200));
        var states = (Array)typeof(InstanceSessionPoe2).GetField("_monsterStates", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        object state = states.GetValue(0)!;
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var walk = (MonsterWalk)(state.GetType().GetField("Walk", Any)?.GetValue(state) ?? state.GetType().GetProperty("Walk", Any)!.GetValue(state))!;
        walk.Speed = 30;
        Assert.NotNull(walk.Go((200, 240), 0));
        typeof(InstanceSessionPoe2).GetMethod("PushMonster", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, Right, (short)0, 0.0]);
        for (int ms = 0; ms <= 320; ms++) s.Tick(ms / 1000.0);
        Assert.True(walk.Walking);
        var (x, y) = s.MonsterCell(0, 0.32);
        Assert.InRange(x, 204, 206);
        Assert.InRange(y, 204, 208);        // 0.2 s at 30 cells a second from (206, 200)
    }

    [Fact]
    public void One_that_stands_stays_where_the_push_left_it()
    {
        var walk = new MonsterWalk(200, 200, 30);
        walk.PushedTo((206, 200), 0.12);
        Assert.False(walk.Walking);
        Assert.Equal((206, 200), walk.Cell(1));
    }

    // Open cells whose value is not above the object size are the wall's foot: a body of 2 stops at the last 3.
    [Fact]
    public void A_wall_stops_it_an_object_size_off_and_sooner()
    {
        var s = World(2, (x, _) => x < 204 ? 255 : x < 206 ? 2 : 0, (200, 200));
        Assert.Equal(Poe2Knockback.Seconds / 2, Pushed(s, 0), 0.002);
        Assert.Equal((203, 200), s.MonsterCell(0, 0.2));
    }

    // Two bodies of 2 keep 4 cells apart.
    [Fact]
    public void Another_monster_stops_it()
    {
        var s = World(2, (_, _) => 255, (200, 200), (208, 200));
        Pushed(s, 0);
        Assert.Equal((204, 200), s.MonsterCell(0, 0.2));
    }

    // The lab's record look-join-mid4-serpent14 (real client, build 27491293): an enemy of pushiness 50 (ViperLegionnaireShield_, sizes 3 and 5)
    // straight ahead on the diagonal goes (2, 2) cells by the client's 4. The server had it go as one of pushiness 0.
    [Fact]
    public void A_heavy_enemy_goes_less_far()
    {
        byte ahead = InstanceSkillsPoe2.HitAngle(1, 1);
        Assert.Equal((2, 2), Poe2Knockback.Offset(ahead, 0, 50));
        Assert.Equal((4, 4), Poe2Knockback.Offset(ahead, 0));
        Assert.Equal((6, 6), Poe2Knockback.Offset(ahead, 275, 50));     // the thrust's own 15 cells
        Assert.Equal((2, 2), Poe2Knockback.Offset(ahead, 25, 50));      // a serpent's 5
    }

    // The client's skill record lacks base_knockback_distance, so that a push of the skill's own length is told as percent of 4 cells.
    [Fact]
    public void A_skills_own_distance_is_told_as_percent_and_knocks_back_by_itself()
    {
        var s = World(2, (_, _) => 255, (200, 200));
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        object? none = typeof(InstanceSessionPoe2).GetField("NoSupports", Any)!.GetValue(null);
        short? Percent(int own, int quality = 0) => (short?)typeof(InstanceSessionPoe2).GetMethod("KnockbackPercent", Any)!.Invoke(s, [(Func<string, int>)(n =>
            n == "base_knockback_distance" ? own : n == "active_skill_knockback_distance_+%_final" ? quality : 0), false, none, (200, 200), (180.0, 200.0), 1.0, null, true, false]);
        Assert.Null(Percent(0));
        Assert.Equal((short)275, Percent(1500));
        Assert.Equal((short)25, Percent(500));
        Assert.Equal((short)125, Percent(900));
        Assert.Equal((short)0, Percent(400));
        Assert.Equal((short)50, Percent(500, 20));
    }

    // Engage: 200 % more, and with a sword in each hand half of that (its data's -50).
    [Theory]
    [InlineData(1, 3.0)]
    [InlineData(2, 1.5)]
    public void Engage_knocks_back_half_as_far_with_two_weapons(int swords, double factor)
    {
        if (!PresetWorldPoe2.Ready) return;
        string sword = SkillsWestWorldPoe2.Base(3);
        var s = SkillsWestWorldPoe2.Fight("EngagePlayer", 1, [SkillsWestWorldPoe2.Still(205, 200, 1000, level: 1)], wear: [.. Enumerable.Repeat(sword, swords)]);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var stats = SkillsWestWorldPoe2.Gem("EngagePlayer").Effect.Sets![0].Stats;
        Assert.Equal(factor, (double)typeof(InstanceSessionPoe2).GetMethod("KnockbackFactor", Any)!.Invoke(s, [(Func<string, int>)(n => stats.GetValueOrDefault(n)), true,
            typeof(InstanceSessionPoe2).GetField("NoSupports", Any)!.GetValue(null), (205, 200), (200.0, 200.0), 1.0, null, true, false])!, 6);
    }

    // One of the lab's enemies at its place there, pushed by a hit of the player, who stands inside it.
    static InstanceSessionPoe2 Inside(int pushiness, Func<int, int, int> walk)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1, [], ObjectSize: 3, SecondarySize: 5, Pushiness: pushiness);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 891, GridY: 473, Life: 1000), walkable: (x, y) => walk(x, y) >= 1, random: new Random(1),
            monsters: [new Poe2Monster(variety.Id, 1, 2, new MonsterObjectPoe2(893, 475, 1000, MonsterObjectPoe2.BaseComponents), variety)])
        { WalkArea = new Poe2Pathfinder.Area(1000, 1000, (x, y) => (byte)walk(x, y)) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        typeof(InstanceSessionPoe2).GetMethod("PushMonster", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, InstanceSkillsPoe2.HitAngle(2, 2), (short)0, 0.0]);
        for (int ms = 0; ms <= 1000; ms++) s.Tick(ms / 1000.0);
        return s;
    }

    // The same record's held Shield Charge: the client pushed the enemy (2, 2) and put the player, who stood in it, aside to (884, 480). The server
    // moved neither.
    [Fact]
    public void The_player_inside_the_one_pushed_is_shoved_aside()
    {
        var s = Inside(50, (_, _) => 255);
        Assert.Equal((895, 477), s.MonsterCell(0, 1));
        Assert.Equal((884, 480), s.PlayerCellAt(1));
    }

    // The player's pushiness is 30, and a shove needs more than 9 above it.
    [Theory]
    [InlineData(39, false)]
    [InlineData(40, true)]
    public void Only_one_heavy_enough_shoves_him(int pushiness, bool shoves)
    {
        var s = Inside(pushiness, (_, _) => 255);
        Assert.Equal(shoves, s.MonsterCell(0, 1) != (893, 475));
        Assert.Equal(shoves, s.PlayerCellAt(1) != (891, 473));
    }

    // Walls on both sides of the way: he cannot step out of the whole of it. The first cell of it alone (shorter than two cells) puts him straight
    // away along the corridor, and nobody ends in a wall.
    [Fact]
    public void Nobody_is_shoved_into_a_wall()
    {
        var s = Inside(50, (x, y) => Math.Abs(x - y - 418) <= 4 ? 255 : 0);
        Assert.Equal((894, 476), s.MonsterCell(0, 1));
        var (x, y) = s.PlayerCellAt(1);
        Assert.True(x < 891 && y < 473 && Math.Abs(x - y - 418) <= 4, $"{x},{y}");
    }

    // A lighter body steps out of the way, and one behind it out of its own.
    [Fact]
    public void One_that_steps_aside_shoves_the_next()
    {
        var pushed = new Poe2Shove.Body(0, (200, 200), 3, 50);
        Poe2Shove.Body near = new(1, (208, 201), 3, 20), behind = new(2, (208, 208), 3, 20);
        var moved = Poe2Shove.Aside(pushed, (206, 200), [near, behind])!.ToDictionary(m => m.Id, m => m.Cell);
        Assert.Equal([1, 2], moved.Keys.Order());
        double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        Assert.True(Apart(moved[1], (206, 200)) >= 6 && Apart(moved[1], moved[2]) >= 6);
        Assert.Null(Poe2Shove.Aside(pushed, (206, 200), [near, behind with { Pushiness = 41 }]));    // the last one too heavy
        Assert.Null(Poe2Shove.Aside(pushed, (206, 200), [near with { Pushiness = 0 }]));
        Assert.Empty(Poe2Shove.Aside(pushed, (206, 200), [behind])!);
    }

    // Rathbreaker pushed one cell away from the player he overlaps (look-join-mid12-hitsrath, 2026-12-27, 19:10:56): the client put her straight away
    // from him, from (1034, 766) to (1039, 772). The server had put her across his way, on (1042, 758).
    [Fact]
    public void A_push_shorter_than_two_cells_shoves_straight_away()
    {
        var pushed = new Poe2Shove.Body(0, (1031, 763), 9, 70);
        var (_, cell) = Assert.Single(Poe2Shove.Aside(pushed, (1030, 762), [new(1, (1034, 766), 3, Poe2Shove.PlayerPushiness)])!);
        Assert.InRange(cell.X, 1038, 1040);
        Assert.InRange(cell.Y, 771, 773);
    }
}
