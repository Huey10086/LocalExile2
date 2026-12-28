using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The bosses' heights from their rooms' markers (PORTING-POE2.md, "A boss off the ground").</summary>
public class BossHeightPoe2Tests
{
    const string Rat = "Metadata/Monsters/RatKing/RatKing", Snake = "Metadata/Monsters/GiantSnakeSkeletonBoss/GiantSkeletonSnakeBossMap";
    const string Melee = """{"effect":1600,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]}""";
    static readonly Poe2Monsters.LevelStats Level = new(3, 134, 30, 10, 0, 0, 0);

    static (Poe2Bosses Table, Poe2Monster Boss) Placed(string id, string marker, float height, string[] states)
    {
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{id}}","row":1,"name":"B","areas":[{"area":"A","order":0}],"killFlag":null,"bar":true,"skills":[{{Melee}}]}]}""");
        var variety = new Poe2Monsters.Variety(id, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "first_aggro", .. states],
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 16, ObjectSize: 3, MaxAgroRange: 100, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var objects = table.Place("A", [new(marker, null, null, 230, 200, 0, height)], [(240, 200, 0f)], new HashSet<string>());
        var boss = Assert.Single(Poe2Monsters.InArea(objects, new Dictionary<string, Poe2Monsters.Variety> { [id] = variety }, 3,
            [Level, Level, Level], []));
        return (table, boss with { Object = boss.Object with { Skills = Poe2Bosses.SkillsFor(table.Find(id)!, 3, boss.Attack) } });
    }

    [Fact]
    public void A_boss_with_a_marker_stands_at_its_height()
    {
        var (_, boss) = Placed(Snake, "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/GiantSnakeArenaMiddleMap", 54.6875f, []);
        Assert.Equal((54.6875f, null), (boss.Object.Height, boss.Object.StateHeight));
    }

    // RatKing.ot: on_change_state_height = { LockHeight( GetState( height ) ); }, its default -100: the change has to be sent.
    // In the Septic Tank the marker is at 0, which is not what an unset state stands for.
    [Theory]
    [InlineData(-500)]
    [InlineData(0)]
    public void The_rat_kings_height_is_his_state_and_is_set_when_the_fight_starts(int height)
    {
        var (table, boss) = Placed(Rat, "Metadata/Monsters/RatKing/Objects/BossHeightGetter", height, ["height"]);
        Assert.Equal((null, (float)height), (boss.Object.Height, boss.Object.StateHeight));

        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [boss], random: new Random(3)) { BossTable = table };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        Assert.Equal(0, session.BossStateValue(0, "height"));   // not set by the server: the type's default holds
        var sent = new List<string>();
        for (double t = 0; t < 2; t += 0.02) sent.AddRange(session.Tick(t).Select(Convert.ToHexString));
        Assert.Equal(height, session.BossStateValue(0, "height"));
        string states = Convert.ToHexString(boss.Object.WithState("boss_life_bar", 1).WithState("first_aggro", 1).WithState("height", height).StateMachineData());
        Assert.Contains(sent, m => m.Contains(states));
    }
}
