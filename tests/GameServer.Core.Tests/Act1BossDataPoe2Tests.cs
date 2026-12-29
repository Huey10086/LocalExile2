using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the 1.0 data says of the Act 1 bosses beyond their moves' names (Agents/docs/poe2-act1-bosses.md): when
/// their drops fall, that a boss of MovementSpeed 0 never walks, that the King in the Mists is hidden before his fight, and
/// the Devourer's tail's own skills.</summary>
[Collection(SharedState.Name)]
public class Act1BossDataPoe2Tests : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level = new(3, 134, 30, 10, 0, 0, 0);
    const string Melee = """{"effect":1600,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]}""";

    static Poe2Bosses Table(string id, string skills, string more = "") => Poe2Bosses.Parse(
        $$"""{"bosses":[{"id":"{{id}}","row":1,"name":"B","areas":[],"killFlag":null,"bar":true,"skills":[{{skills}}]{{more}}}]}""");

    static Poe2Monsters.Variety Variety(string id, int speed = 30, string[]? states = null) =>
        new(id, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "first_aggro", "dead", .. states ?? []],
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: speed, ObjectSize: 3, MaxAgroRange: 100, AttackEffect: 1,
            AttackLevels: [[1, 500, 600]]);

    static InstanceSessionPoe2 Fight(Poe2Bosses table, string id, int x, int speed = 30, string[]? states = null, BossScriptPoe2? script = null,
        Poe2AnimationClips? clips = null, IReadOnlyDictionary<string, Poe2Items.ItemType>? items = null, int seed = 3)
    {
        var v = Variety(id, speed, states);
        var attack = Poe2Monsters.AttackOf(v, Level);
        var monster = new Poe2Monster(id, 1, 3, new MonsterObjectPoe2(x, 200, 1000, v.Components, SharedStates: v.SharedStates,
            Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 3, attack)), v, Level, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000, Skills: WarriorSkills),
            monsters: [monster], itemTypes: items, random: new Random(seed))
        { BossTable = table, AnimationClips = clips ?? Poe2AnimationClips.Empty };
        if (script is not null) session.OverrideBoss(id, script);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static List<(double T, byte[] M)> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t <= to + 1e-9; t += 0.02) foreach (var m in s.Tick(t)) sent.Add((t, m));
        return sent;
    }

    static void Damage(InstanceSessionPoe2 s, int amount, double now) =>
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [0, amount, now])!).ToList();

    static uint SkillOf(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));

    [Fact]
    public void A_bosss_drops_fall_after_its_object_types_delay()
    {
        // BitterGuyBoss.ot: set_monster_delay_item_drops_millis = 5500.
        const string Ring = "Metadata/Items/QuestItems/Gallows/Act1/RingOfTheCount";
        var session = Fight(Table(Act1BossScripts.Lachlann, Melee, ",\"dropDelayMs\":5500"), Act1BossScripts.Lachlann, 260,
            items: new Dictionary<string, Poe2Items.ItemType> { [Ring] = new(Ring, 7001, "Count Lachlann's Ring", 0x70000001, 1, 1, 1, 1, ["Base", "Quest"]) });
        Damage(session, 1_000_000, 0.1);
        Assert.Contains("BitterGuyDestroyed", session.QuestFlags);   // the kill counts at once

        Run(session, 0.12, 5.5);
        Assert.Empty(session.GroundItems);
        Assert.DoesNotContain("RingOfTheCountDropped", session.QuestFlags);
        Run(session, 5.52, 5.7);
        Assert.Contains(session.GroundItems.Values, g => g.Item.TypeHash == 0x70000001);
        Assert.Contains("RingOfTheCountDropped", session.QuestFlags);
    }

    [Fact]
    public void The_Putrid_Wolfs_drops_do_not_wait_for_the_scene_that_is_not_served()
    {
        // A normal monster drops gold at 25 %: one of twenty seeds must.
        const string Gold = Poe2Items.GoldCoin;
        var types = new Dictionary<string, Poe2Items.ItemType> { [Gold] = new(Gold, 7002, "Gold", 0x70000002, 1, 1, 1, 5000, ["Base", "Stack"]) };
        var table = Table(Act1BossScripts.PutridWolf, Melee, ",\"dropDelayMs\":50000");
        Assert.Contains(Enumerable.Range(0, 20), seed =>
        {
            var session = Fight(table, Act1BossScripts.PutridWolf, 260, items: types, seed: seed,
                script: new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
            Damage(session, 1_000_000, 0.1);
            return session.GroundItems.Count > 0;
        });
    }

    [Fact]
    public void A_boss_of_movement_speed_0_never_walks()
    {
        // The King in the Mists: MonsterVarieties row 2010, MovementSpeed 0.
        const string king = Act1BossScripts.KingInTheMists;
        var script = new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] };
        foreach (var (speed, walks) in new[] { (0, false), (30, true) })
        {
            var session = Fight(Table(king, Melee), king, 240, speed, script: script);
            Run(session, 0, 5);
            Assert.True(session.BossFighting(0));
            Assert.Equal(walks, session.MonsterCell(0, 5) != (240, 200));
        }
    }

    [Fact]
    public void The_King_in_the_Mists_is_drawn_from_his_creation_and_his_light_comes_with_the_fight_and_goes_with_a_reset()
    {
        // VoodooKingBoss2.ot: on_or_create_state_emerge_0 DisableRendering, on_state_emerge_1 EnableRendering. Recorded on the official server
        // (28 Dec, 1.0.1, once): emerge 1 in his first state message, light 1 as his start clip ends.
        const string king = Act1BossScripts.KingInTheMists;
        var session = Fight(Table(king, Melee), king, 260, speed: 0, states: ["emerge", "light"]);
        Run(session, 0, 1);
        Assert.False(session.BossFighting(0));
        Assert.Equal((1, 0), (session.BossStateValue(0, "emerge"), session.BossStateValue(0, "light")));

        session = Fight(Table(king, Melee), king, 240, speed: 0, states: ["emerge", "light"]);
        Assert.Equal((1, 0), (session.BossStateValue(0, "emerge"), session.BossStateValue(0, "light")));
        Run(session, 0, 1);
        Assert.True(session.BossFighting(0));
        Assert.Equal((1, 1), (session.BossStateValue(0, "emerge"), session.BossStateValue(0, "light")));
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ResetBosses",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [1.1])!).ToList();
        Assert.Equal((1, 0), (session.BossStateValue(0, "emerge"), session.BossStateValue(0, "light")));
    }

    // The tail's attacks as bosses.py writes them (GrantedEffects 1934, 1936, 1938; GeometryAttack rows 1013, 1015, 1029).
    const string TailSkills = """
        {"effect":1934,"id":"MudBurrowerTailSlamGA","active":"geometry_attack","castMs":1000,"levels":[[1,34571,42696]],"animation":"Melee","cooldownMs":12000,"multiplier":3000,"flags":["is_area_damage"],"skillId":10037,
         "geometry":{"row":1013,"shape":1,"origin":3,"from":13,"to":13,"ahead":0,"radius":30,"width":0,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"expandMs":150,"stepMs":33}},
        {"effect":1936,"id":"MudBurrowerTailSweepGA","active":"geometry_attack","castMs":1000,"levels":[[1,34573,42698]],"animation":"OffMelee","flags":["is_area_damage"],"skillId":10039,
         "geometry":{"row":1015,"shape":2,"origin":2,"from":2,"to":3,"ahead":0,"radius":51,"width":0,"arc":142,"areaScales":true,"lengthScales":true,"sizeScales":false,"expandMs":250,"stepMs":33,"sweep":3}},
        {"effect":1938,"id":"MudBurrowerTailSlamFarGA","active":"geometry_attack","castMs":1000,"levels":[[1,34575,42700]],"animation":"Melee","cooldownMs":12000,"multiplier":3000,"flags":["is_area_damage"],"skillId":10053,
         "geometry":{"row":1029,"shape":3,"origin":3,"from":2,"to":3,"ahead":0,"radius":69,"width":20,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"expandMs":1000,"stepMs":33}}
        """;

    [Theory]
    [InlineData("MudBurrowerTailSweepGA", 45, 0.702, 0.26, 1.0)]     // attack_02's contact, swept in 250 ms
    [InlineData("MudBurrowerTailSlamGA", 28, 0.497, 0.16, 1.3)]      // attack_01's contact, 150 ms outwards
    [InlineData("MudBurrowerTailSlamGA", 57, 0.497, 0.16, 1.3)]      // the circle's far side: its centre is 30 cells ahead
    [InlineData("MudBurrowerTailSlamFarGA", 65, 0.497, 1.01, 1.3)]   // the same clip, 69 cells on from there in 1 s
    [InlineData("MudBurrowerTailSlamFarGA", 95, 0.497, 1.01, 1.3)]
    public void The_Devourers_tail_hits_with_each_attacks_own_skill_shape_time_and_damage(string effect, int cells, double contact, double expand, double more)
    {
        const string tail = Act1BossScripts.DevourerTail;
        var table = Table(tail, TailSkills);
        var move = Act1BossScripts.DevourerTailByGuides.Phases[0].Moves.First(m => m.Effect == effect);
        Assert.InRange(cells, move.MinCells, move.MaxCells);
        var session = Fight(table, tail, 200 + cells, clips: TailClips,
            script: Act1BossScripts.DevourerTailByGuides with { Phases = [new BossPhasePoe2("tail") { Moves = [move with { CooldownSeconds = 1000 }] }] });
        int before = session.PlayerLife;

        // (From where he uses it is not asked here: a boss that never walks begins one only within his hand's reach.)
        Poe2GeometryAttack.StartDistance = false;
        List<(double T, byte[] M)> sent;
        try { sent = Run(session, 0, 4); }
        finally { Poe2GeometryAttack.StartDistance = true; }

        var (start, action) = sent.First(x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionStartedId);
        Assert.Equal(table.Find(tail)!.SkillId(effect), SkillOf(action));
        var hit = Assert.Single(sent, x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionHitId);
        Assert.InRange(hit.T - start, contact - 0.02, contact + expand + 0.03);
        var attack = Poe2Monsters.AttackOf(Variety(tail), Level)!;
        double scale = more * Poe2Bosses.HitRescale;
        Assert.InRange(before - session.PlayerLife, (int)Math.Round(attack.MinimumDamage * scale), (int)Math.Round(attack.MaximumDamage * scale));
    }

    // The tail's clips as animation_clips.py writes them (MudBurrowerTail.ao: attack_01's contact 323 units ahead).
    static Poe2AnimationClips TailClips
    {
        get
        {
            const string ao = "Metadata/Monsters/MudBurrower/MudBurrowerTail.ao";
            static Poe2AnimationClips.Key Play(string clip) => new([new Poe2AnimationClips.Entry(clip)]);
            return new(
                new() { [Act1BossScripts.DevourerTail] = new([ao], false, true, new() { ["Melee"] = Play("attack_01"), ["OffMelee"] = Play("attack_02") }) },
                new()
                {
                    [ao] = new(null, new()
                    {
                        ["attack_01"] = new(1500, new() { ["contact"] = [497] }, ContactAt: [[0f, -323.271f]]),
                        ["attack_02"] = new(1500, new() { ["contact"] = [702] }, ContactAt: [[0f, -120.476f]]),
                    }),
                },
                []);
        }
    }

    [Fact]
    public void The_Devourers_tails_far_slam_starts_at_its_contact_point_not_at_the_tail()
    {
        // 22 cells ahead is short of the rectangle, which starts 30 cells ahead (the player's size reaches 3 of them): it does not start there,
        // and with that rule off it starts and misses.
        const string tail = Act1BossScripts.DevourerTail;
        var move = Act1BossScripts.DevourerTailByGuides.Phases[0].Moves.First(m => m.Effect == "MudBurrowerTailSlamFarGA");
        Assert.Equal((30, 99), (move.MinCells, move.MaxCells));
        var alone = Act1BossScripts.DevourerTailByGuides with { Phases = [new BossPhasePoe2("tail") { Moves = [move with { CooldownSeconds = 1000, MinCells = 0 }] }] };
        Assert.DoesNotContain(Run(Fight(Table(tail, TailSkills), tail, 222, clips: TailClips, script: alone), 0, 4),
            x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionStartedId);
        Poe2GeometryAttack.StartDistance = false;
        try
        {
            var sent = Run(Fight(Table(tail, TailSkills), tail, 222, clips: TailClips, script: alone), 0, 4);
            Assert.Contains(sent, x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionStartedId);
            Assert.DoesNotContain(sent, x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionHitId);
        }
        finally { Poe2GeometryAttack.StartDistance = true; }
    }

    [Fact]
    public void The_Devourers_tail_slam_does_not_hit_beside_or_behind_the_tail()
    {
        var slam = Table(Act1BossScripts.DevourerTail, TailSkills).Find(Act1BossScripts.DevourerTail)!.Skills
            .First(s => s.Id == "MudBurrowerTailSlamGA").GeometryShape!;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            var cast = slam.Place((200, 200), (200 + 28 * dx, 200 + 28 * dy), 1, (0f, -323.271f))!;
            Assert.Equal((200 + 30 * dx, 200 + 30 * dy), cast.Centre);
            bool Hits(int ahead, int side) => Poe2GeometryAttack.Contains(cast, (200 + ahead * dx - side * dy, 200 + ahead * dy + side * dx), 3);
            Assert.True(Hits(60, 0));
            Assert.True(Hits(30, 28));
            Assert.False(Hits(0, 28));
            Assert.False(Hits(0, -28));
            Assert.False(Hits(-10, 0));
        }
    }
}
