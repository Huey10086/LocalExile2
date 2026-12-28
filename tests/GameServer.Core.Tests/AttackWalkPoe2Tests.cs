using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The walk up to an attacked enemy or cell (PORTING-POE2.md, "The walk to a clicked object", "An attack").</summary>
public class AttackWalkPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181"), Release = Convert.FromHexString("01AC00");
    static readonly IReadOnlyList<GrantedSkillPoe2> Skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly (int X, int Y) Player = (200, 200), At = (240, 200);

    // Punch (0x102, maximum distance 8) on a monster, or at the ground (relative to the player).
    static readonly byte[] Punch = Convert.FromHexString("01A500000001020400FF08" + "00001001" + At.X.ToString("X8") + At.Y.ToString("X8"));
    static byte[] PunchGround(int x, int y) => Convert.FromHexString("01A500000001020400FF00" + x.ToString("X8") + y.ToString("X8"));

    static InstanceSessionPoe2 Session(Func<int, int, bool> open, (int X, int Y)? from = null)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(At.X, At.Y, 20, MonsterObjectPoe2.BaseComponents));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: (from ?? Player).X, GridY: (from ?? Player).Y, Life: 58, Skills: Skills), walkSpeed: 10,
            monsters: [zombie], random: new Random(1), walkable: open)
            { WalkArea = new Poe2Pathfinder.Area(400, 400, (x, y) => open(x, y) ? 255 : 0) };
        s.Handle(AreaGenerated, 0);
        return s;
    }

    static List<(int X, int Y)> Run(InstanceSessionPoe2 s, byte[] attack, double until)
    {
        s.Handle(attack, 0);
        s.Handle(Release, 0);
        List<(int X, int Y)> cells = [];
        for (double t = 0; t <= until; t += 1 / 30.0)
        {
            s.Tick(t);
            var cell = s.Walk.Cell(t);
            if (cells.Count == 0 || cells[^1] != cell) cells.Add(cell);
        }
        return cells;
    }

    [Fact]
    public void The_walk_up_to_an_enemy_goes_round_closed_ground()
    {
        static bool Open(int x, int y) => x is < 215 or > 219 || y > 225;
        var s = Session(Open);

        var cells = Run(s, Punch, 10);

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"{c} is closed"));
        Assert.Contains(cells, c => c.Y > 225);
        Assert.True(s.MonsterLife(0) < 20);
    }

    // Zalmarath and Tor Gul (MonsterVarieties: object size, secondary, targeting) stand 14 cells inside closed ground: the
    // range test and the hit count the target's size, so the edge is near enough for bare fists.
    [Theory]
    [InlineData(4, 25, 25, 14)]
    [InlineData(12, 27, 0, 14)]
    public void A_colossus_is_hit_from_the_edge_of_its_pit(int size, int secondary, int targeting, int pit)
    {
        static int Square(int x, int y) => (x - 300) * (x - 300) + (y - 200) * (y - 200);
        bool Open(int x, int y) => Square(x, y) > pit * pit;
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/TitanBoss/TitanBoss", 429, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 6000, MaximumAttackDistance: 80, MovementSpeed: 0, MaxAgroRange: 300, ObjectSize: size, SecondarySize: secondary, TargetingSize: targeting);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: Skills), walkSpeed: 10,
            monsters: [new Poe2Monster(variety.Id, 429, 2, new MonsterObjectPoe2(300, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null, null)],
            random: new Random(1), walkable: Open)
            { WalkArea = new Poe2Pathfinder.Area(400, 400, (x, y) => Open(x, y) ? 255 : 0) };
        s.Handle(AreaGenerated, 0);

        var cells = Run(s, Convert.FromHexString("01A500000001020400FF08" + "00001001" + 300.ToString("X8") + 200.ToString("X8")), 14);

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y) && Square(c.X, c.Y) >= (4 + secondary) * (4 + secondary), $"{c}"));
        Assert.True(s.MonsterLife(0) < 20);
        // An area reaches it by the same size.
        Assert.True(s.InArea(0, (300 - secondary - 10, 200), 10, 14));
        Assert.False(s.InArea(0, (300 - secondary - 11, 200), 10, 14));
    }

    [Fact]
    public void An_enemy_that_cannot_be_reached_is_not_hit()
    {
        var s = Session((x, _) => x < 220);

        var cells = Run(s, Punch, 10);

        Assert.All(cells, c => Assert.True(c.X < 220, $"{c} is closed"));
        Assert.Equal(20, s.MonsterLife(0));
    }

    [Fact]
    public void An_attack_at_the_ground_walks_to_one_less_than_the_maximum_distance()
    {
        Assert.Equal((200, 200 + 50 - 7), Run(Session((_, _) => true), PunchGround(0, 50), 8)[^1]);
        Assert.Equal([Player], Run(Session((_, _) => true), PunchGround(0, 7), 8));
    }

    // No way into range: the client walks to the way's end and drops the attack there (0x14221f400), it does not swing.
    [Fact]
    public void An_attack_without_a_way_into_range_ends_with_the_walk()
    {
        static bool Open(int x, int y) => y < 210;
        var s = Session(Open);
        s.Handle(PunchGround(0, 40), 0);
        double t = 0;
        while (t < 8 && s.Walk.Cell(t) is { Y: < 209 }) s.Tick(t += 1 / 30.0);
        var end = s.Walk.Cell(t);
        Assert.Equal(209, end.Y);
        t += 0.1;
        s.Tick(t);

        // Free at once: the next one starts now instead of waiting for a swing's end.
        Assert.Contains(s.Handle(PunchGround(0, -40), t), m => m[0] == 1 && m[1] == 0xc8);
        Assert.Null(s.QueuedSkillId);
        for (int i = 0; i < 9; i++) s.Tick(t += 1 / 30.0);
        Assert.True(s.Walk.Cell(t).Y < end.Y);
    }

    static int Starts(IEnumerable<byte[]> sent) => sent.Count(m => m[0] == 1 && m[1] == 0xc8
        && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == InstanceSessionPoe2.DefaultPlayerId);

    static int Ticks(InstanceSessionPoe2 s, ref double t, double seconds)
    {
        int starts = 0;
        for (double end = t + seconds; t < end;) starts += Starts(s.Tick(t += 1 / 30.0));
        return starts;
    }

    static byte[] AimGround(int x, int y, uint skill = 0x102) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + skill.ToString("X8"));

    // Held at a wall, the client would drop every further attack: none is sent until the aim has a way again.
    [Fact]
    public void A_held_attack_at_a_wall_waits_for_another_aim()
    {
        var s = Session((_, y) => y < 210);
        s.Handle(PunchGround(0, 40), 0);
        double t = 0;
        while (t < 8 && s.Walk.Cell(t) is { Y: < 209 }) s.Tick(t += 1 / 30.0);
        Assert.Equal(209, s.Walk.Cell(t).Y);
        Ticks(s, ref t, 1);

        Assert.Equal(0, Ticks(s, ref t, 3));

        s.Handle(AimGround(0, -40), t);
        Assert.InRange(Ticks(s, ref t, 1), 1, 3);
        Assert.True(s.Walk.Cell(t).Y < 209);
    }

    // The same with a staff's own attack: held into a wall it went out 30 times a second (G2_3, 2026-12-26).
    [Fact]
    public void A_held_staff_attack_at_a_wall_does_not_flood()
    {
        if (PresetWorldPoe2.Items.Values.FirstOrDefault(i => i is { Wieldable: 16, Weapon: not null, Attack: not null }) is not { } staff) return;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Monk), staff)),
            walkSpeed: 10, random: new Random(1), walkable: (_, y) => y < 210) { WalkArea = new Poe2Pathfinder.Area(400, 400, (_, y) => y < 210 ? 255 : 0) };
        s.Handle(AreaGenerated, 0);
        int starts = Starts(s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 0, 60), 0));
        double t = 0;
        starts += Ticks(s, ref t, 8);
        Assert.Equal(209, s.Walk.Cell(t).Y);
        Assert.Equal(Poe2StartingSkills.WeaponAttackId, s.HeldSkillId);
        Assert.InRange(starts, 1, 16);
        Assert.InRange(Ticks(s, ref t, 3), 0, 6);
        s.Handle(AimGround(0, -40, Poe2StartingSkills.WeaponAttackId), t);
        Assert.InRange(Ticks(s, ref t, 1), 1, 3);
    }

    // WASD along the wall, the key down before the attack (a key pressed later ends a held melee attack): his own walk opens
    // another cell all the time.
    [Theory]
    [InlineData("00630080B400000000", true)]    // east, along the wall
    [InlineData("0063000080B4000000", false)]   // north, into it
    public void A_held_attack_at_a_wall_does_not_flood_while_the_player_walks_by_the_keys(string key, bool along)
    {
        var s = Session((_, y) => y < 210, (200, 209));
        s.Handle(Convert.FromHexString(key), 0);
        s.Handle(PunchGround(6, 40), 0.02);
        double t = 0.02;
        int starts = 0;
        for (int i = 0; i < 40; i++)
        {
            s.Handle(AimGround(6 + i % 2, 40), t);
            starts += Ticks(s, ref t, 0.1);
        }
        Assert.Equal(0x102u, s.HeldSkillId);
        Assert.InRange(starts, 0, 8);    // 4 s, at most the attack's own rate
        if (along) Assert.True(s.Walk.Cell(t).X > 210, $"he stands at {s.Walk.Cell(t)}");
    }

    // A monster fills the passage: no way to the ground behind it.
    [Fact]
    public void A_held_attack_past_a_monsters_body_in_a_passage_waits()
    {
        var s = Session((_, y) => y is > 196 and < 204);
        s.Handle(PunchGround(80, 0), 0);
        double t = 0;
        Ticks(s, ref t, 6);
        var stands = s.Walk.Cell(t);
        Assert.True(stands.X < At.X, $"{stands}");

        Assert.InRange(Ticks(s, ref t, 3), 0, 6);
    }

    // The monster itself, behind a wall without a way round.
    [Fact]
    public void A_held_attack_on_a_monster_behind_a_wall_does_not_flood()
    {
        var s = Session((x, _) => x < 220);
        s.Handle(Punch, 0);
        double t = 0;
        Ticks(s, ref t, 4);
        Assert.InRange(Ticks(s, ref t, 3), 0, 6);
        Assert.Equal(20, s.MonsterLife(0));
    }

    // In reach nothing changes: it strikes at its own rate.
    [Fact]
    public void A_held_attack_in_reach_keeps_its_rate_beside_a_wall()
    {
        var s = Session((_, y) => y < 210, (200, 209));
        s.Handle(PunchGround(0, -4), 0);
        double t = 0;
        Assert.InRange(Ticks(s, ref t, 4), 2, 8);
    }

    [Fact]
    public void A_click_during_the_walk_into_range_replaces_the_attack()
    {
        var s = Session((_, _) => true);
        s.Handle(PunchGround(0, 60), 0);
        for (double t = 0; t < 0.5; t += 1 / 30.0) s.Tick(t);
        var turned = s.Walk.Cell(0.5);
        Assert.True(turned.Y > Player.Y);

        Assert.Contains(s.Handle(PunchGround(0, -60), 0.5), m => m[0] == 1 && m[1] == 0xc8);
        Assert.Null(s.QueuedSkillId);
        for (double t = 0.5; t < 1; t += 1 / 30.0) s.Tick(t);
        Assert.True(s.Walk.Cell(1).Y < turned.Y);
    }

    [Theory]
    [InlineData(true)]    // where the client last saw him
    [InlineData(false)]   // never seen on open ground: the nearest
    public void A_use_from_closed_ground_starts_on_open_ground(bool seen)
    {
        static bool Open(int x, int y) => y < 210;
        var s = Session(Open, seen ? null : (230, 224));
        if (seen) s.Walk.Place(230, 224, 0.2);

        var answers = s.Handle(Punch, 0.3);

        var back = seen ? Player : (230, 209);
        Assert.Equal(InstanceMovementPoe2.Teleport(s.PlayerId, back.Item1, back.Item2), answers[0]);
        Assert.Contains(answers.Skip(1), m => m[0] == 1 && m[1] == 0xc8);
        for (double t = 0.3; t < 8; t += 1 / 30.0) s.Tick(t);
        Assert.True(s.MonsterLife(0) < 20);
    }

    [Fact]
    public void The_step_needs_open_ground_up_to_the_point_it_ends_at()
    {
        // Maximum 8, size 3, step 4: from 14 cells away the step ends 10 cells from the target, at x = 4.
        var guard = Poe2ClientReach.Body.Monster(3);
        bool Holds(Func<int, bool> closed) => Poe2ClientReach.InRange((0, 0), (14, 0), 0, 8, Poe2ClientReach.Player, guard, step: 4,
            lineBlockedAt: (a, b) => Enumerable.Range(a.X, b.X - a.X + 1).Where(closed).Select(x => ((int, int)?)(x, 0)).FirstOrDefault());
        Assert.True(Holds(_ => false));
        Assert.False(Holds(x => x == 2));     // on the step
        Assert.False(Holds(x => x == 8));     // between its end and the target
        Assert.True(Holds(x => x == 12));     // within the target's size
    }

    [Fact]
    public void A_walking_monster_is_looked_for_where_its_present_walk_has_it()
    {
        var walk = new MonsterWalk(100, 100, 10) { ClientPath = (_, from, aim) => [from, aim] };
        walk.Go((112, 100), 0);
        Assert.Equal((105, 100), walk.CellAhead(0.1, 0.5));
        Assert.Equal((112, 100), walk.CellAhead(0.1, 3));     // the server stops it at the leg's end
        Assert.Equal((102, 100), walk.Cell(0.2));
    }
}
