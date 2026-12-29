using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The ordinary monsters a room places by a plain named point (Poe2RoomMonsters).</summary>
public class RoomMonstersPoe2Tests
{
    const string M = "Metadata/Monsters/";
    const string Cannibal = M + "Test/Cannibal", Vulture = M + "Test/Vulture", Ally = M + "Test/Ally", Boss = M + "Test/Boss",
        Statue = M + "Test/Statue", Buried = M + "Test/Buried";
    const uint First = 0x1001;

    static readonly Poe2RoomMonsters Table = new(new Dictionary<string, Poe2RoomMonsters.Entry>
    {
        [Cannibal] = new(Via: "aggro", OnTransition: true),
        [Vulture] = new(Action: "ChangeToStance1", Hash16: 5831, SkillId: 5831, Via: "pose"),
        [Statue] = new(Action: "Emerge", Hash16: 16641, SkillId: 16641, Via: "transitionable"),
        [Buried] = new(Action: "Emerge", Hash16: 16641, SkillId: 16641, Hidden: true, Via: "transitionable"),
        [Ally] = new(LeftOut: "team 1: no enemy of the player"),
        [Boss] = new(),
    });

    static Poe2Bosses.RoomPoint At(string name, int x) => new(name, x, 200, 1.5f, "room.arm");

    static (IReadOnlyList<Poe2Areas.PlacedObject> Placed, IReadOnlyList<Poe2RoomMonsters.Dropped> Dropped) In(Poe2RoomMonsters.Sleeping sleepers, params Poe2Bosses.RoomPoint[] points) =>
        Table.In(points, [(Cannibal, 5, 200)], v => v == Boss, sleepers);

    [Fact]
    public void A_plain_and_a_forced_point_place_their_monster_once_on_a_cell()
    {
        var (placed, dropped) = In(Poe2RoomMonsters.Sleeping.None, At(Cannibal, 10), At("force:" + Cannibal, 11), At(Cannibal, 10), At(Cannibal, 5));

        Assert.Equal([(Cannibal, 10), (Cannibal, 11)], placed.Select(o => (o.Type, o.X)));
        Assert.All(placed, o => Assert.Equal(1.5f, o.Rotation));
        Assert.Empty(dropped);
    }

    [Theory]
    [InlineData("rare:" + Cannibal)]
    [InlineData("force:rare:" + Cannibal)]
    [InlineData("rarenoname:" + Cannibal)]
    [InlineData("mapboss")]
    public void A_rares_or_another_point_is_not_read(string name)
    {
        var (placed, dropped) = In(Poe2RoomMonsters.Sleeping.All, At(name, 10));

        Assert.Empty(placed);
        Assert.Empty(dropped);
    }

    [Fact]
    public void Allies_bosses_and_unknown_names_are_dropped_with_their_reason()
    {
        var (placed, dropped) = In(Poe2RoomMonsters.Sleeping.All, At(Ally, 10), At(Boss, 11), At(M + "Test/New", 12));

        Assert.Empty(placed);
        Assert.Equal([Ally, Boss, M + "Test/New"], dropped.Select(d => d.Variety));
        Assert.All(dropped, d => Assert.NotEmpty(d.Reason));
    }

    // "seen": only the statues that stand in sight, the first the client was seen waking.
    [Theory]
    [InlineData("0")]
    [InlineData("seen", Statue)]
    [InlineData(null, Statue, Vulture, Buried)]
    [InlineData("1", Statue, Vulture, Buried)]
    [InlineData("all", Statue, Vulture, Buried)]
    public void The_switch_says_which_sleepers_are_placed(string? value, params string[] expected)
    {
        var (placed, dropped) = In(Poe2RoomMonsters.SleepersOf(value), At(Statue, 10), At(Vulture, 11), At(Buried, 12), At(Cannibal, 13));

        Assert.Equal([.. expected, Cannibal], placed.Select(o => o.Type));
        Assert.Equal(3 - expected.Length, dropped.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void One_in_a_pose_waits_until_it_notices_the_player_and_then_changes_its_stance(bool transitions)
    {
        string[] components = [.. MonsterObjectPoe2.BaseComponents, "Transitionable"];
        var variety = new Poe2Monsters.Variety(Vulture, 260, components, null, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 7, MaxAgroRange: 40);
        Poe2Monster Waiting(int x) => new(Vulture, 260, 3, new MonsterObjectPoe2(x, 200, 20, components), variety, null, new Poe2Monsters.Attack(5, 5, 1000, 4, 21391, 26777))
        {
            Emerge = Table.Find(Vulture)!.Wait! with { OnTransition = transitions },
        };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [Waiting(215), Waiting(260)], random: new Random(1));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);

        Assert.True(session.IsWaitingToEmerge(0));
        Assert.Equal(20, session.MonsterLife(0));   // in sight, so it can be hit
        List<byte[]> woken = [];
        for (double t = 0; t < 2 && !session.HasEmerged(0); t += 0.05) woken = [.. session.Tick(t)];

        var stance = InstanceSkillsPoe2.ActionStarted(First, 215, 200, 215, 200, 0x20000000 | 5831, InstanceSessionPoe2.MonsterActionFlags);
        Assert.Equal(transitions ? [stance, InstanceProgressionPoe2.ComponentUpdate(First, 12, [2])] : [stance], woken);
        Assert.True(session.HasEmerged(0));
        Assert.True(session.IsWaitingToEmerge(1));
        for (double t = 2; t < 3; t += 0.05) _ = session.Tick(t).ToList();
        Assert.True(session.HasEmerged(1));     // alerted: it stands 45 cells from the first
    }

    // Recorded there: from 45 cells, and what the first alerts is within 60 of it; one that was alerted alerts nobody.
    [Fact]
    public void Those_in_a_pose_notice_her_late_and_alert_their_neighbors_once()
    {
        string[] components = [.. MonsterObjectPoe2.BaseComponents, "Transitionable"];
        var variety = new Poe2Monsters.Variety(Vulture, 260, components, null, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 7, MinAgroRange: 105, MaxAgroRange: 105);
        Poe2Monster Waiting(int x) => new(Vulture, 260, 3, new MonsterObjectPoe2(x, 200, 20, components), variety, null, new Poe2Monsters.Attack(5, 5, 1000, 4, 21391, 26777))
            { Emerge = Table.Find(Vulture)!.Wait! };
        InstanceSessionPoe2 Enter(params int[] at)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [.. at.Select(Waiting)], random: new Random(1));
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            for (double t = 0; t < 2; t += 0.05) _ = s.Tick(t).ToList();
            return s;
        }

        Assert.True(Enter(246).IsWaitingToEmerge(0));
        var group = Enter(244, 303, 340);
        Assert.Equal([true, true, false], Enumerable.Range(0, 3).Select(group.HasEmerged));
    }

    // Recorded on the official server (2026-12-27, 1.0.1): the spawner's name says the clip its golem comes out with, and so its stance.
    [Theory]
    [InlineData("01_02", "stance2", 1)]
    [InlineData("01_06", "stance3", 2)]
    [InlineData("02_011", "stance4", 3)]
    [InlineData("02_03", "stance5", 4)]
    [InlineData("04_01", "stance6", 5)]
    public void A_spawner_in_the_wall_brings_a_golem_in_its_clips_stance(string clip, string stance, byte number)
    {
        var s = Assert.Single(Poe2RoomSpawners.In([new(Poe2RoomSpawners.MudGolemSpawner + clip, null, "room.arm", 700, 400, 1.5f), new(Poe2RoomSpawners.MudGolemSpawner, null, null, 1, 1, 0), new(Cannibal, null, null, 2, 2, 0)]));

        Assert.Equal((Poe2RoomSpawners.MudGolem, 700, 400, 1.5f), (s.Monster.Type, s.Monster.X, s.Monster.Y, s.Monster.Rotation));
        Assert.Equal(((stance, number), 30), (s.Stance!.Value, s.RisesAt));
        Assert.Null(s.ComesAfter);      // in the world from the start
    }

    const string PigSpawner = Poe2RoomSpawners.ExplodingPigSpawner, ScarabSpawner = Poe2RoomSpawners.SmallScarabSpawner;

    // The client's TableMonsterSpawners, rows 114 and 23. Its data names no monster for the Tomb of the Consort's.
    [Theory]
    [InlineData(PigSpawner, Poe2RoomSpawners.ExplodingPig, 1)]
    [InlineData(ScarabSpawner, Poe2RoomSpawners.SmallScarab, 2)]
    [InlineData("Metadata/Terrain/Gallows/Act1/1_9/Objects/TombWallSpawner", null, 0)]
    [InlineData("Metadata/Terrain/Gallows/Act1/1_9/Objects/TombWallCoffin", null, 0)]
    public void Each_spawner_holds_the_monsters_its_table_row_names_at_its_own_cell(string spawner, string? variety, int each)
    {
        var made = Poe2RoomSpawners.In([new(spawner, null, null, 700, 400, 1.5f), new(spawner, null, null, 800, 400, 0), new(spawner, null, null, 900, 500, 0)]);

        Assert.Equal([.. new[] { (700, 400, 1.5f), (800, 400, 0f), (900, 500, 0f) }.SelectMany(c => Enumerable.Repeat(c, each))], made.Select(s => (s.Monster.X, s.Monster.Y, s.Monster.Rotation)));
        Assert.All(made, s => Assert.Equal((variety, spawner == PigSpawner ? 70 : 30, true), (s.Monster.Type, s.RisesAt, s.ComesAfter is not null)));
    }

    const uint PigWalk = 0x105;

    static Poe2Monster[] InSpawners(string spawner, params int[] at)
    {
        var made = Poe2RoomSpawners.In(at.Select(x => new Poe2Areas.PlacedObject(spawner, null, null, x, 200, 0)));
        return [.. Poe2RoomSpawners.Waiting(made, made.Select(s => new Poe2Monster(s.Monster.Type, 260, 3, new MonsterObjectPoe2(s.Monster.X, s.Monster.Y, 20, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety(s.Monster.Type, 260, MonsterObjectPoe2.BaseComponents, null, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 7, MaxAgroRange: 135), null, new Poe2Monsters.Attack(5, 5, 1000, 4, 21391, 26777))
            { Kit = new MonsterKit(s.Monster.Type, false, null, false, false, 0, [], [], [], null, null) { WalksOut = (PigWalk, 800) } }))];
    }

    static (InstanceSessionPoe2 Session, List<byte[]> Entered) EnterAt(int x, IReadOnlyList<Poe2Monster> monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: 200, Life: 5800, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(1));
        return (s, [.. s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds)]);
    }

    // The seconds at which a message of one kind names the i-th monster.
    static List<double> Times(IEnumerable<(double T, byte[] M)> sent, ushort id, int i) =>
        [.. sent.Where(x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == id && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(2)) == First + (uint)i).Select(x => x.T)];

    static List<(double T, byte[] M)> Play(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < to; t += 0.05) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    // She stands 25 cells from the first spawner and far from the two others.
    [Theory]
    [InlineData(PigSpawner, 1)]
    [InlineData(ScarabSpawner, 2)]
    public void A_spawners_monster_is_not_in_the_world_until_she_is_near_and_comes_out_once(string spawner, int each)
    {
        var (session, entered) = EnterAt(200, InSpawners(spawner, 225, 300, 400));

        Assert.All(Enumerable.Range(0, 3 * each), i => Assert.True(session.IsWaitingToEmerge(i) && !session.MonsterDead(i)));
        Assert.DoesNotContain(entered, m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceProtocolPoe2.CreateObjectId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) >= First);
        var sent = Play(session, 0, 5);

        for (int i = 0; i < 3 * each; i++)
        {
            bool near = i < each;
            Assert.Equal((near, !near), (session.HasEmerged(i), session.IsWaitingToEmerge(i)));
            Assert.Equal(near ? 1 : 0, Times(sent, InstanceProtocolPoe2.CreateObjectId, i).Count);
            Assert.Equal(near ? 20 : 0, session.MonsterLife(i));
            if (near) Assert.InRange(session.MonsterCell(i, 0).X, 200, 225 + 10);
        }
    }

    // Recorded on the official server on 2026-12-28: one came at 69 cells, five spawners at 124 cells or more brought none.
    [Theory]
    [InlineData(69, true)]
    [InlineData(124, false)]
    public void A_boar_comes_from_as_far_as_the_recorded_one(int cells, bool comes)
    {
        var (session, _) = EnterAt(200, InSpawners(PigSpawner, 200 + cells));
        Assert.Equal(comes ? 1 : 0, Times(Play(session, 0, 1), InstanceProtocolPoe2.CreateObjectId, 0).Count);
    }

    [Fact]
    public void A_boar_walks_out_by_the_skill_its_row_names()
    {
        var (session, _) = EnterAt(200, InSpawners(PigSpawner, 225));
        List<byte[]> first = [];
        for (double t = 0; t < 2 && first.Count == 0; t += 0.05) first = [.. session.Tick(t)];

        int created = first.FindIndex(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceProtocolPoe2.CreateObjectId);
        int walks = first.FindIndex(m => m.SequenceEqual(InstanceSkillsPoe2.ActionStarted(First, 225, 200, 225, 200, PigWalk, InstanceSessionPoe2.MonsterActionFlags, sequence: 0xffff)));
        Assert.True(created >= 0 && walks > created, $"created {created}, walks out {walks}");
    }

    // Row 23: 0.75 s, then 0.25 to 1.25 s more; by the Emerge of their own .ot.
    [Fact]
    public void A_spawners_two_scarabs_come_one_after_the_other()
    {
        var (session, _) = EnterAt(200, InSpawners(ScarabSpawner, 225));
        double near = 0;
        var sent = Play(session, 0, 5);
        var (one, two) = (Assert.Single(Times(sent, InstanceProtocolPoe2.CreateObjectId, 0)), Assert.Single(Times(sent, InstanceProtocolPoe2.CreateObjectId, 1)));

        Assert.InRange(one - near, 0.75, 0.75 + InstanceSessionPoe2.DecisionSeconds + 0.1);
        Assert.InRange(two - one, 0.2, 1.25 + InstanceSessionPoe2.DecisionSeconds + 0.1);
        Assert.NotEqual(session.MonsterCell(0, one), session.MonsterCell(1, two));
        Assert.Equal(2, sent.Count(x => x.M.AsSpan().IndexOf(Convert.FromHexString("20004101")) >= 0));
    }

    [Theory]
    [InlineData(PigSpawner, 1)]
    [InlineData(ScarabSpawner, 2)]
    public void One_killed_stays_dead_on_the_next_entry_and_one_that_waited_waits_again(string spawner, int each)
    {
        var memory = new Poe2InstanceMonsters(TimeProvider.System);
        IReadOnlyList<Poe2Monster> Roll() => InSpawners(spawner, 225, 300);
        var visit = memory.Enter("7|1", TimeSpan.FromMinutes(8), Roll);
        var (session, _) = EnterAt(200, visit.Monsters);
        _ = Play(session, 0, 4);
        _ = session.DamageMonsterQuietly(0, 1000, 4).ToList();
        Assert.Equal([0], Enumerable.Range(0, 2 * each).Where(session.MonsterBeaten));
        memory.Leave(visit, session.MonsterBeaten);

        var (again, entered) = EnterAt(200, memory.Enter("7|1", TimeSpan.FromMinutes(8), Roll).Monsters);
        Assert.True(again.MonsterDead(0));
        Assert.Equal(Enumerable.Range(1, 2 * each - 1), Enumerable.Range(0, 2 * each).Where(again.IsWaitingToEmerge));
        var sent = Play(again, 0, 5);
        Assert.Empty(Times(sent.Concat(entered.Select(m => (0.0, m))), InstanceProtocolPoe2.CreateObjectId, 0));
        Assert.True(again.IsWaitingToEmerge(each));
        for (int i = 1; i < each; i++) Assert.True(again.HasEmerged(i));
    }

    // As any other of the area: her Resurrect at Checkpoint puts it back where it waited, not into the world.
    [Fact]
    public void Resurrect_puts_a_killed_one_back_into_its_spawner()
    {
        var (session, _) = EnterAt(200, InSpawners(PigSpawner, 225));
        _ = Play(session, 0, 2);
        _ = session.DamageMonsterQuietly(0, 1000, 2).ToList();
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(session, 0);
        _ = Play(session, 2, 2.1);
        var back = session.Handle(Convert.FromHexString("006C0000"), 2.1).Select(m => (2.1, m)).ToList();

        Assert.True(session.IsWaitingToEmerge(0));
        Assert.Empty(Times(back, InstanceProtocolPoe2.CreateObjectId, 0));
        Assert.Single(Times(Play(session, 2.1, 7), InstanceProtocolPoe2.CreateObjectId, 0));
    }

    [Fact]
    public void A_boar_without_its_skill_is_left_out_and_a_level_without_spawners_has_none()
    {
        var boar = Poe2RoomSpawners.In([new(PigSpawner, null, null, 225, 200, 0)]);

        Assert.Empty(Poe2RoomSpawners.Waiting(boar, [new Poe2Monster(Poe2RoomSpawners.ExplodingPig, 260, 3, new MonsterObjectPoe2(225, 200, 20, MonsterObjectPoe2.BaseComponents), null, null, null)]));
        Assert.Empty(Poe2RoomSpawners.In([new(Cannibal, null, null, 2, 2, 0), new(PigSpawner + "2", null, null, 3, 3, 0)]));
    }
}
