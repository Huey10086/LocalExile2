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
        Assert.Equal((stance, number, 30), (s.Stance, s.Number, s.RisesAt));
    }
}
