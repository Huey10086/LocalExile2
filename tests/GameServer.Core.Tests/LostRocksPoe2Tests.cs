using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Boulder Ant's boulder is gone with its first clip that is made for an ant without it (Game_POE2_LOST_ROCKS).</summary>
public class LostRocksPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly string[] Components = [.. MonsterObjectPoe2.BaseComponents, "StateMachine"];
    const string Ant = "Metadata/Monsters/RockSlider";

    // The ant at (200 + away, 200), the player at (200, 200); it acts from time 0.
    static (InstanceSessionPoe2 Session, byte[] Lost) InWorld(int away, bool shown, params string[] states)
    {
        var variety = new Poe2Monsters.Variety(Ant, 260, Components, states, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 7, MaxAgroRange: 40);
        var ant = new MonsterObjectPoe2(200 + away, 200, 20, Components, SharedStates: states);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: [new Poe2Monster(Ant, 260, 3, ant, variety, null, new Poe2Monsters.Attack(5, 5, 1000, 4, 21391, 26777))], random: new Random(1))
            { LostRocksShown = shown };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return (session, InstanceProgressionPoe2.ComponentUpdate(session.MonsterId(0), (byte)ant.ComponentIndex("StateMachine"),
            ant.WithState("no_rocks", 1).StateMachineData()));
    }

    static List<byte[]> Stun(InstanceSessionPoe2 s, StunPoe2.Outcome outcome, double now) =>
        [.. (IEnumerable<byte[]>)WornStats.Call(s, "HoldStunned", 0, outcome, now)!];

    [Fact]
    public void A_heavy_stun_takes_the_boulder_once_and_a_light_one_leaves_it()
    {
        var (s, lost) = InWorld(100, true, "no_rocks", "no_collision");

        Assert.DoesNotContain(Stun(s, StunPoe2.Outcome.Light, 1), m => m.SequenceEqual(lost));
        Assert.Single(Stun(s, StunPoe2.Outcome.Heavy, 2), m => m.SequenceEqual(lost));
        Assert.DoesNotContain(Stun(s, StunPoe2.Outcome.Heavy, 9), m => m.SequenceEqual(lost));
    }

    [Fact]
    public void It_is_gone_before_the_first_blow_and_told_once()
    {
        var (s, lost) = InWorld(3, true, "no_rocks", "no_collision");
        var sent = new List<byte[]>();
        for (double t = 0; t < 6; t += 0.05) sent.AddRange(s.Tick(t));

        byte[] start = InstanceSkillsPoe2.ActionStarted(s.MonsterId(0), 0, 0, 0, 0, 21391, InstanceSessionPoe2.MonsterActionFlags)[..6];
        int blow = sent.FindIndex(m => m.Take(6).SequenceEqual(start));
        Assert.True(blow > 0);
        Assert.Equal(blow - 1, sent.FindIndex(m => m.SequenceEqual(lost)));
        Assert.Single(sent, m => m.SequenceEqual(lost));
    }

    // Its kit in monster-skills.json, trimmed: the charge's run keeps the boulder on in the clips, the kit's own blow does not.
    [Fact]
    public void Its_charge_leaves_the_boulder_and_the_kits_blow_takes_it()
    {
        var table = Poe2MonsterSkills.Parse("""
            {"monsters":[{"id":"Metadata/Monsters/RockSlider","name":"Boulder Ant","tags":["melee"],"skills":[
             {"effect":1586,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,34214,42286]],"types":["Attack","Hit","Melee","Strike"],"role":"move"},
             {"effect":8519,"id":"RockSliderShieldCharge","active":"table_charge","castMs":1000,"levels":[[1,40967,48780]],"types":["Attack","Hit","Melee","Strike","Movement","Travel"],
              "animation":"ChargeStart","skillId":25,"role":"move"}]}]}
            """);
        string[] states = ["no_rocks", "no_collision"];
        Poe2Monsters.LevelStats level = new(10, 100, 10, 10, 10, 10, 10);
        var variety = new Poe2Monsters.Variety(Ant, 260, Components, states, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 10, MaxAgroRange: 60,
            AttackEffect: 1586, AttackLevels: [[1, 34214, 42286]]);
        var o = new MonsterObjectPoe2(235, 200, 100, Components, SharedStates: states);
        var bare = new Poe2Monster(Ant, 260, 10, o, variety, level, Poe2Monsters.AttackOf(variety, level));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Skills: WarriorSkills),
            monsters: [bare with { Kit = Poe2MonsterSkills.Build(table.Find(Ant), bare) }], random: new Random(1)) { MonsterSkillsEnabled = true, LostRocksShown = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        byte[] lost = InstanceProgressionPoe2.ComponentUpdate(s.MonsterId(0), (byte)o.ComponentIndex("StateMachine"), o.WithState("no_rocks", 1).StateMachineData());
        uint blowId = s.KitMoves(0).First(m => m.Kind == MonsterMoveKind.Melee).SkillId, chargeId = s.KitMoves(0).First(m => m.Kind != MonsterMoveKind.Melee).SkillId;
        var sent = new List<byte[]>();
        for (double t = 0; t < 12; t += 0.05) sent.AddRange(s.Tick(t));

        int charge = sent.FindIndex(m => Starts(m, chargeId)), blow = sent.FindIndex(m => Starts(m, blowId)), gone = sent.FindIndex(m => m.SequenceEqual(lost));
        Assert.True(charge >= 0 && blow > charge, $"charge {charge}, blow {blow}");
        Assert.Equal(blow - 1, gone);

        bool Starts(byte[] m, uint skill) => m.Length >= 17
            && m.Take(6).SequenceEqual(InstanceSkillsPoe2.ActionStarted(s.MonsterId(0), 0, 0, 0, 0, skill, 0)[..6])
            && m.AsSpan(m.Length - 7, 4).SequenceEqual((byte[])[(byte)(skill >> 24), (byte)(skill >> 16), (byte)(skill >> 8), (byte)skill]);
    }

    [Theory]
    [InlineData(false, "no_rocks")]
    [InlineData(true, "burrowed")]
    public void Nothing_is_told_with_the_switch_off_or_of_a_type_without_the_state(bool shown, string state)
    {
        var (s, _) = InWorld(100, shown, state);
        byte[] update = InstanceProgressionPoe2.ComponentUpdate(s.MonsterId(0), 0, [])[..6];
        Assert.DoesNotContain(Stun(s, StunPoe2.Outcome.Heavy, 1), m => m.Take(6).SequenceEqual(update));
    }
}
