using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Prisoner (G4_5_2) kneels at 50, 25 and 10 % of his life and only a ballista's bolt lets the fight go on
/// (InstanceSessionPoe2.BallistaKneel.cs).</summary>
public class PrisonerBallistasPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);
    const string Prisoner = "Metadata/Monsters/PrisonerBoss/PrisonerBoss", Killed = "G4_5_2PrisonerBossKilled";
    const int Life = 1000;

    static readonly Poe2Bosses Table = Poe2Bosses.Parse("""
        {"bosses": [
         {"id":"Metadata/Monsters/PrisonerBoss/PrisonerBoss","row":900,"name":"The Prisoner","areas":[{"area":"G4_5_2","level":47}],
          "killFlag":"G4_5_2PrisonerBossKilled","bar":true,
          "skills":[{"effect":1198,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]}]}
        ]}
        """);

    static readonly BossScriptPoe2 Script = new()
    {
        Phases =
        [
            new BossPhasePoe2("one"), new BossPhasePoe2("spear", 0.50) { NeedsBallista = true },
            new BossPhasePoe2("blood tendrils", 0.25) { NeedsBallista = true }, new BossPhasePoe2("third ballista", 0.10) { NeedsBallista = true },
        ],
    };

    static ServerObjectPoe2 Object(string type, int x, params (string Name, int Value)[] states) => Poe2ServerObjects.Of(new(type,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine"],
        SharedStates: [.. states.Select(s => new[] { JsonSerializer.SerializeToElement(s.Name), JsonSerializer.SerializeToElement(s.Value) })]), x, 200);

    static ServerObjectPoe2 Lever(int x) => Object(Poe2QuestObjects.BallistaLever, x, ("fired", 0), ("glowup", 0), ("leverwarning", 0));
    static ServerObjectPoe2 Ballista(int x) => Object(Poe2QuestObjects.ArenaBallista, x, ("reload", 1), ("boss_aim_point", 0));

    // The player at 212, a lever at 210 with its ballista at 206, him at 230.
    static InstanceSessionPoe2 Fight(params ServerObjectPoe2[] objects)
    {
        string[] states = ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "kneeling", "locked_orientation", "arm_regrowth"];
        var v = new Poe2Monsters.Variety(Prisoner, 900, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(v, Level2);
        var him = new Poe2Monster(Prisoner, 900, 2, new MonsterObjectPoe2(230, 200, Life, v.Components, SharedStates: states,
            Skills: Poe2Bosses.SkillsFor(Table.Find(Prisoner)!, 2, attack)), v, Level2, attack);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 212, GridY: 200, Life: 50000), monsters: [him], random: new Random(1),
            serverObjects: objects) { BossTable = Table };
        s.OverrideBoss(Prisoner, Script);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Run(s, 0, 1);
        return s;
    }

    static InstanceSessionPoe2 Fight() => Fight(Lever(210), Ballista(206));

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t <= to + 1e-9; t += 0.05) s.Tick(t); }

    static void Hit(InstanceSessionPoe2 s, int damage, double now) => _ = s.DamageMonsterQuietly(0, damage, now).ToList();

    static void Pull(InstanceSessionPoe2 s, double now)
    {
        byte[] click = Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ServerObjectId(0).ToString("X8") + "000000D2" + "000000C8");
        BinaryPrimitives.WriteUInt16BigEndian(click, InstanceSkillsPoe2.UseSkillId);
        s.Handle(click, now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
    }

    [Fact]
    public void Hits_alone_never_kill_him_and_a_missed_kneel_makes_him_whole()
    {
        var s = Fight();
        Hit(s, 5 * Life, 1);
        Assert.Equal(Life / 2, s.MonsterLife(0));
        Run(s, 1, 2);
        Assert.True(s.BossKneels(0));
        Assert.Contains("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        Assert.Equal((1, 1), (s.ServerObjects[0].State("glowup"), s.ServerObjects[1].State("boss_aim_point")));
        Hit(s, 5 * Life, 2);
        Assert.Equal(Life / 2, s.MonsterLife(0));

        // He waits 10 s, and 2.38 s into standing up (2.733 s) his life is full.
        Run(s, 2, 12.5);
        Assert.False(s.BossKneels(0));
        Assert.DoesNotContain("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        Assert.Equal(Life / 2, s.MonsterLife(0));
        Run(s, 12.5, 14.2);
        Assert.Equal((Life, 0), (s.MonsterLife(0), s.BossPhase(0)));
        Assert.Equal((0, 0), (s.ServerObjects[0].State("glowup"), s.ServerObjects[1].State("boss_aim_point")));
        Assert.DoesNotContain(Killed, s.QuestFlags);

        // The next kneel is at half of it again.
        Hit(s, 5 * Life, 14.5);
        Assert.Equal(Life / 2, s.MonsterLife(0));
        Run(s, 14.5, 15);
        Assert.True(s.BossKneels(0));
        Assert.Contains("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
    }

    [Fact]
    public void Each_bolt_opens_the_next_phase_and_the_third_kills_him()
    {
        var s = Fight();
        double t = 1;
        foreach (var (left, phase) in new[] { (500, 1), (250, 2), (100, 3) })
        {
            Hit(s, 5 * Life, t);
            Assert.Equal(left, s.MonsterLife(0));
            Run(s, t, t + 1);
            Assert.True(s.BossKneels(0));
            Assert.Contains("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
            Assert.Equal((0, 1, phase), (s.ServerObjects[0].State("fired"), s.ServerObjects[0].State("glowup"), s.ServerObjects[1].State("boss_aim_point")));
            Assert.Equal(phase - 1, s.BossPhase(0));
            Assert.DoesNotContain(Killed, s.QuestFlags);
            Pull(s, t + 1);
            Run(s, t + 1, t + 3);
            Assert.False(s.BossKneels(0));
            Assert.DoesNotContain("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
            Assert.Equal(phase, s.BossPhase(0));
            Assert.Equal((1, 0), (s.ServerObjects[0].State("fired"), s.ServerObjects[0].State("glowup")));
            Assert.Equal(phase < 3 ? left : 0, s.MonsterLife(0));
            t += 10;
            Run(s, t - 7, t);
        }
        Assert.Contains(Killed, s.QuestFlags);
    }

    [Fact]
    public void A_lever_does_nothing_while_he_stands()
    {
        var s = Fight();
        Pull(s, 1);
        Run(s, 1, 4);
        Assert.Equal((0, 0, 0), (s.ServerObjects[0].State("fired"), s.ServerObjects[0].State("leverwarning"), s.BossPhase(0)));
        Assert.Equal(Life, s.MonsterLife(0));
    }

    [Fact]
    public void A_reset_ends_the_kneel()
    {
        var s = Fight();
        Hit(s, 5 * Life, 1);
        Run(s, 1, 2);
        Assert.True(s.BossKneels(0));
        Assert.Contains("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ResetBosses", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s, [2.0])!).ToList();
        Assert.False(s.BossKneels(0));
        Assert.DoesNotContain("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        Assert.Equal((Life, 0), (s.MonsterLife(0), s.BossPhase(0)));
        Assert.Equal((0, 0), (s.ServerObjects[0].State("glowup"), s.ServerObjects[1].State("boss_aim_point")));

        // The new attempt kneels anew: the old kneel's end does not touch it.
        Run(s, 2, 4);
        Hit(s, 5 * Life, 4);
        Run(s, 4, 13);
        Assert.True(s.BossKneels(0));
        Assert.Contains("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        Assert.Equal(Life / 2, s.MonsterLife(0));
    }

    [Fact]
    public void Without_levers_the_phases_begin_as_any_other()
    {
        var s = Fight([]);
        Hit(s, 5 * Life, 1);
        Run(s, 1, 2);
        Assert.False(s.BossKneels(0));
        Assert.DoesNotContain("Act4SolitaryConfinmentPrisonerKneeling", s.QuestFlags);
        Assert.Equal(1, s.BossPhase(0));
    }

    [Fact]
    public void His_script_waits_for_a_ballista_at_50_25_and_10_percent()
    {
        var skill = new Poe2BossesLate.Skill("MeleeAtAnimationSpeedUnique", 1, "melee", "Melee", "clip", 2000, 900, 0, 0,
            [new Poe2BossesLate.StatSet("MeleeAtAnimationSpeedUnique", 1, 0)]);
        var boss = new Poe2BossesLate.Boss(Prisoner, 900, "The Prisoner", [new("G4_5_2", "Solitary Confinement", 47, "act4")],
            LifeMultiplier: 100, DamageMultiplier: 100, AttackDistance: [5, 16], Skills: [skill]);
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 0, 0, 0, 0)).ToArray();
        Assert.Equal([(1.0, false), (0.85, false), (0.50, true), (0.25, true), (0.10, true)],
            InstanceSessionPoe2.LateScript(boss, levels).Phases.Select(p => (p.EnterBelow, p.NeedsBallista)));
    }
}
