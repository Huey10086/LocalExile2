using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the bosses past Act 1 do beside their moves: where they stand, their quest items, the boss that cannot die,
/// the groups a GeometryTrigger summons one by one, and the force field of an arena.</summary>
// (BossTapers = false: these scenes count the life each hit leaves, or kill in one blow, within a fight's first six seconds; the taper has its own tests, BossSharedPoe2Tests.)
[Collection(SharedState.Name)]
public partial class BossEndsPoe2Tests : SharedState
{
    const string M = "Metadata/Monsters/", RisenKing = M + "PerennialKingHumanBoss", Rootdredge = M + "TwigMonsters/DredgeFiendShamanBoss",
        TorGul = M + "GiantSnakeSkeletonBoss/GiantSkeletonSnakeBoss_", Beetle = M + "EtchedBeetles/MediumEtchedBeetleSummon",
        Corpse = M + "BogBodies/BogCorpseDefensiveSummon", Q4 = "Metadata/Items/QuestItems/Gallows/Act4/";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Monsters.LevelStats Level = new(3, 134, 30, 10, 0, 0, 0);

    // GeometryTrigger rows 564 and 483 as bosses.py writes them (GrantedEffects 7462 and 7144, 7301 and 2284).
    const string Beetles = """
        {"effect":7462,"id":"GTPerennialKingVolatileBeetles","active":"geometry_trigger","castMs":1000,"levels":[[1,39903,47742]],"skillId":1221,
         "trigger":{"row":564,"effect":7144,"effectId":"SSMPerennialKingVolatileBeetle","waves":30,"durationMs":15000,"shape":1,"origin":4,"outer":50,"inner":0,"arc":0,"direction":4,"turn":0,"mode":2,"angle":{"type":1,"mirror":false,"count":1,"growth":0.0,"step":0},"distance":{"type":1,"mirror":false,"count":1,"growth":0.0,"step":0},"exponent":1.0,"delayMs":0,"addOuter":false,"jitter":0,"statScaled":false,"noReachCheck":true,"retry":true,"offset":[0,0],"randomOffset":0,"followsSpeed":false,"ahead":0}},
        {"effect":7144,"id":"SSMPerennialKingVolatileBeetle","active":"summon_specific_monsters_on_target","castMs":1000,"levels":[[1,39580,47486]]}
        """;
    const string ZombieLeft = """
        {"effect":7301,"id":"GTDredgeFiendShamanBossZombieLeft","active":"geometry_trigger","castMs":1000,"levels":[[1,39743,47638]],"animation":"SpellBuffFire","cooldownMs":10000,"skillId":1139,
         "trigger":{"row":483,"effect":2284,"effectId":"SSMDredgeFiendShamanBossZombieDefense","waves":5,"durationMs":500,"shape":4,"origin":2,"outer":25,"inner":30,"arc":120,"direction":2,"turn":75,"mode":2,"angle":{"type":2,"mirror":false,"count":1,"growth":0.0,"step":0},"distance":{"type":2,"mirror":false,"count":1,"growth":0.0,"step":0},"exponent":0.0,"delayMs":0,"addOuter":false,"jitter":0,"statScaled":false,"noReachCheck":false,"retry":false,"offset":[0,0],"randomOffset":0,"followsSpeed":false,"ahead":0}},
        {"effect":2284,"id":"SSMDredgeFiendShamanBossZombieDefense","active":"summon_specific_monsters_on_target","castMs":1000,"levels":[[1,35222,43346]],"flags":["summoned_monsters_are_minions","monster_no_drops_or_experience"]}
        """;

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int speed, string[] states, Poe2Bosses table, bool dormant = false)
    {
        var v = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "first_aggro", "dead", .. states], AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: speed,
            ObjectSize: 3, MaxAgroRange: 100, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(v, Level);
        IReadOnlyList<GrantedSkillPoe2> skills = table.Find(id) is { } data ? Poe2Bosses.SkillsFor(data, 3, attack) : [Poe2Monsters.Skill(attack!)];
        return new(id, row, 3, new MonsterObjectPoe2(x, 200, life, v.Components, SharedStates: v.SharedStates, Skills: skills), v, Level, attack) { Dormant = dormant };
    }

    static InstanceSessionPoe2 Fight(string boss, string skills, int x = 215, string? add = null, int adds = 0, int speed = 30, string[]? states = null,
        string[]? flags = null, IReadOnlyDictionary<string, Poe2Items.ItemType>? items = null, BossScriptPoe2? script = null,
        IReadOnlyList<ServerObjectPoe2>? objects = null, List<string>? kills = null, int dropDelay = 0, bool unique = false, IReadOnlyList<Poe2DoorGround>? grounds = null,
        IReadOnlyList<Poe2FieldGround>? fields = null)
    {
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{boss}}","row":1,"name":"B","areas":[],"killFlag":"BossKilled","bar":true,"skills":[{{skills}}]}]}""");
        if (dropDelay > 0) table = new([table.Find(boss)! with { DropDelayMs = dropDelay }]);
        var monsters = new List<Poe2Monster> { Monster(boss, 1, x, 1000, speed, states ?? [], table) };
        if (unique) monsters[0] = monsters[0] with { Object = monsters[0].Object with { Rarity = MonsterRarity.Unique } };
        for (int n = 0; n < adds; n++) monsters.Add(Monster(add!, 2, x, 40, 30, [], table, dormant: true));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: monsters, itemTypes: items, random: new Random(3),
            questFlags: flags, serverObjects: objects)
        { BossTapers = false, BossTable = table, LaterActsTravel = true, OnBossKilled = id => kills?.Add(id), DoorGrounds = grounds ?? [], FieldGrounds = fields ?? [] };
        if (script is not null) session.OverrideBoss(boss, script);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<byte[]>();
        for (double t = from; t <= to + 1e-9; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    static List<byte[]> Damage(InstanceSessionPoe2 s, int amount, double now, int monster = 0) =>
        [.. (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [monster, amount, now])!];

    static int Awake(InstanceSessionPoe2 s, int adds) => Enumerable.Range(1, adds).Count(i => !s.IsDormant(i));

    static BossMovePoe2 Move(string boss, string effect) =>
        InstanceSessionPoe2.BossScripts.Find(boss)!.Phases.SelectMany(p => p.Moves).First(m => m.Effect == effect);

    [Theory]
    [InlineData("force:mapboss")]   // the Queen of Filth's and Diamora's rooms
    [InlineData("mapbossWG")]       // Tavakai's
    public void An_unnumbered_room_point_is_any_boss_s(string point)
    {
        var table = new Poe2Bosses([new("Boss", 1, "Boss", [new("G3_9", 1)], null, true, 100, 100, [])]);
        Assert.Equal([(100, 10, 1f)], table.SpotsOf("G3_9", ["Boss"], [], [new(point, 100, 10, 1, "boss.arm")]).Shared);
    }

    [Theory]
    [InlineData("Pirates/CaptainRothBoss", Q4 + "Verisium")]                                                            // QuestStates 460
    [InlineData("GreatWhiteOne/GreatWhiteOne", Q4 + "GreatWhiteOneDrop")]                                               // 442: held though nobody asked for it
    [InlineData("YamaBoss/YamaBoss", Q4 + "BlankTattoo4")]                                                              // 527
    [InlineData("CyclopsMiniBoss/CyclopsBoss_", "Metadata/Items/QuestItems/Gallows/Act5/CyclopsBossDrop")]              // 634
    [InlineData("DwarvenPipeCaster/DwarvenPipeBoss", "Metadata/Items/QuestItems/Gallows/Act5/DwarvenPipeBossSkillBook")] // 643
    [InlineData("TwilightCountessOrder/CountessDreamBoss", "Metadata/Items/QuestItems/Gallows/Act6/OrianaSkillBook")]
    public void A_later_quest_boss_drops_its_item_without_being_asked_for_it(string boss, string item)
    {
        var types = new Dictionary<string, Poe2Items.ItemType> { [item] = new(item, 7001, "Quest item", 0x70000001, 1, 1, 1, 1, ["Base", "Quest"]) };
        var session = Fight(M + boss, "", x: 260, items: types);
        Damage(session, 1_000_000, 0.1);
        Run(session, 0.15, 8);
        Assert.Contains(session.GroundItems.Values, g => g.Item.TypeHash == 0x70000001);
    }

    // A boss's drops fall late in its death clip: who leaves before finds them on the next entry.
    [Fact]
    public void The_drops_of_a_boss_that_have_not_fallen_when_the_player_leaves_are_kept()
    {
        const string item = Q4 + "BlankTattoo4";
        var types = new Dictionary<string, Poe2Items.ItemType> { [item] = new(item, 7001, "Quest item", 0x70000001, 1, 1, 1, 1, ["Base", "Quest"]) };
        var session = Fight(M + "YamaBoss/YamaBoss", "", x: 260, items: types, dropDelay: 6399);
        Damage(session, 1_000_000, 0.1);
        Run(session, 0.15, 2);
        Assert.Empty(session.GroundItems);

        Assert.Single(session.TakeGroundItems(), g => g.Item.TypeHash == 0x70000001);
        Run(session, 2.05, 8);
        Assert.Empty(session.GroundItems);           // not a second time
        Assert.Empty(session.TakeGroundItems());
    }

    // So do those of one that flies away first.
    [Fact]
    public void The_drops_of_a_boss_that_still_flies_away_when_the_player_leaves_are_kept()
    {
        const string item = Q4 + "BlankTattoo4";
        const string yama = M + "YamaBoss/YamaBoss";
        var types = new Dictionary<string, Poe2Items.ItemType> { [item] = new(item, 7001, "Quest item", 0x70000001, 1, 1, 1, 1, ["Base", "Quest"]) };
        var real = InstanceSessionPoe2.BossScripts.Find(RisenKing)!;
        var session = Fight(yama, "", x: 260, items: types, states: ["end_fight", "hide_me"],
            script: real with { Adds = [], Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        Damage(session, 1_000_000, 0.1);
        Run(session, 0.15, 2);
        Assert.Contains("BossKilled", session.QuestFlags);
        Assert.Empty(session.GroundItems);

        Assert.Single(session.TakeGroundItems(), g => g.Item.TypeHash == 0x70000001);
        Run(session, 2.05, 8);
        Assert.Equal(1, session.BossStateValue(0, "hide_me"));
        Assert.Empty(session.GroundItems);           // not a second time
        Assert.Empty(session.TakeGroundItems());
    }

    [Fact]
    public void Tor_Gul_never_walks_though_his_movement_speed_is_1()
    {
        var script = InstanceSessionPoe2.BossScripts.Find(TorGul)! with { Phases = [new BossPhasePoe2("one") { Moves = [] }] };
        foreach (var (s, walks) in new[] { (script, false), (script with { Immobile = false }, true) })
        {
            var session = Fight(TorGul, "", x: 240, speed: 1, script: s);
            Run(session, 0, 30);
            Assert.True(session.BossFighting(0));
            Assert.Equal(walks, session.MonsterCell(0, 30) != (240, 200));
        }
    }

    [Fact]
    public void The_Risen_King_is_beaten_at_his_last_point_of_life_and_leaves()
    {
        var kills = new List<string>();
        var session = Fight(RisenKing, "", states: ["end_fight", "hide_me", "retreat_caravan", "arena_sector_id"], kills: kills);
        Run(session, 0, 1);
        for (double t = 1; t < 40 && !session.QuestFlags.Contains("BossKilled"); t += 1) { Damage(session, 1_000_000, t); Run(session, t, t + 1); }

        Assert.Contains("BossKilled", session.QuestFlags);
        Assert.Equal([RisenKing], kills);
        // Alive until his flight, but the instance does not place him again.
        Assert.Equal((false, true), (session.MonsterDead(0), session.MonsterBeaten(0)));
        Run(session, 40, 44.9);
        Assert.Equal(0, session.MonsterLife(0));   // his flight is his stance's Death (below)
        Assert.Equal((0, 1, 1), (session.BossStateValue(0, "dead"), session.BossStateValue(0, "end_fight"), session.BossStateValue(0, "hide_me")));
        // The two with which his .ot shows the way into the canyon (retreat_caravan 1 deletes the sector arena_sector_id names).
        Assert.Equal((1, 1), (session.BossStateValue(0, "retreat_caravan"), session.BossStateValue(0, "arena_sector_id")));
        // Out of the fight: nothing hurts him, he hurts nobody, and he is not beaten twice.
        int life = session.PlayerLife;
        Damage(session, 1_000_000, 45);
        Run(session, 45, 60);
        Assert.Equal((0, life), (session.MonsterLife(0), session.PlayerLife));
        Assert.Single(kills);
        Assert.True(session.MonsterBeaten(0));
    }

    [Theory]
    [InlineData(true, 1.5)]    // out of the sandstorm's stance3: corruption_end_01 first
    [InlineData(false, 0)]
    public void The_Risen_King_flies_away_before_he_is_gone_and_leaves_his_items_then(bool storm, double stanceSeconds)
    {
        var real = InstanceSessionPoe2.BossScripts.Find(RisenKing)!;
        var one = new BossPhasePoe2("one") { Moves = [] };
        string table = PresetWorldPoe2.Table("item-types.json");
        var items = File.Exists(table) ? Poe2Items.Load(table) : null;
        var session = Fight(RisenKing, "", states: ["end_fight", "hide_me"], items: items, unique: true,
            script: real with { Phases = storm ? [one, new BossPhasePoe2("Sandstorm", 0.3) { Moves = [] }] : [one] });
        Run(session, 0, 1);
        if (storm) { Damage(session, 900, 1); Run(session, 1, 10); Assert.Equal(1, session.BossPhase(0)); }
        const double T = 12;
        Run(session, 10, T);
        uint id = session.MonsterId(0), stance = BossBasicActionsPoe2.SkillId("ChangeToStance4")!.Value;
        var seen = new List<(double At, string What)>();
        (int? End, int? Hide, int Life) last = (0, 0, session.MonsterLife(0));
        void Look(double t, IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m[0] == 0x01 && m[1] == 0xc8 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == stance) seen.Add((t, "stance"));
                if (m[0] == 0x02 && m[1] == 0xf7) seen.Add((t, "item"));
            }
            var is_ = (End: session.BossStateValue(0, "end_fight"), Hide: session.BossStateValue(0, "hide_me"), Life: session.MonsterLife(0));
            if (is_.End != last.End) seen.Add((t, "end_fight"));
            if (is_.Life == 0 && last.Life != 0) seen.Add((t, "flight"));
            if (is_.Hide != last.Hide) seen.Add((t, "hide_me"));
            last = is_;
        }
        Look(T, Damage(session, 1_000_000, T));
        for (double t = T + 0.05; t < T + 8; t += 0.05) { Look(t, session.Tick(t)); Damage(session, 1_000_000, t); }

        double At(string what) => seen.First(s => s.What == what).At - T;
        Assert.Single(seen, s => s.What == "stance");
        Assert.Equal(0, At("end_fight"));
        Assert.InRange(At("stance"), 0, 0.11);
        Assert.InRange(At("flight"), stanceSeconds, stanceSeconds + 0.11);
        Assert.InRange(At("hide_me"), stanceSeconds + 4, stanceSeconds + 4.11);
        Assert.All(seen.Where(s => s.What == "item"), s => Assert.True(s.At - T >= At("hide_me") - 1e-6));
        if (items is not null) Assert.Contains(seen, s => s.What == "item");
    }

    [Fact]
    public void Rootdredge_calls_a_whole_group_wave_by_wave_or_none()
    {
        const string Left = "GTDredgeFiendShamanBossZombieLeft";
        BossScriptPoe2 script = new() { Phases = [new BossPhasePoe2("one") { Moves = [Move(Rootdredge, Left) with { MinCells = 0, MaxCells = 100 }] }] };
        var session = Fight(Rootdredge, ZombieLeft, add: Corpse, adds: 5, script: script);
        int most = 0;
        var seen = new HashSet<int>();
        for (double t = 0; t < 6; t += 0.05) { Run(session, t, t); seen.Add(most = Awake(session, 5)); }
        Assert.Equal(5, most);
        Assert.Contains(seen, n => n is > 0 and < 5);   // 5 waves over 500 ms

        session = Fight(Rootdredge, ZombieLeft, add: Corpse, adds: 4, script: script);
        Run(session, 0, 6);
        Assert.Equal(0, Awake(session, 4));
        // The parts alone are no moves of his.
        Assert.DoesNotContain(InstanceSessionPoe2.BossScripts.Find(Rootdredge)!.Phases.SelectMany(p => p.Moves), m => m.Effect!.StartsWith("SSM"));
    }

    [Fact]
    public void Rootdredge_calls_his_dead_corpses_again_and_a_player_s_death_gives_him_all_of_them_back()
    {
        BossScriptPoe2 script = new() { Phases = [new BossPhasePoe2("one") { Moves = [Move(Rootdredge, "GTDredgeFiendShamanBossZombieLeft") with { MinCells = 0, MaxCells = 100 }] }] };
        var session = Fight(Rootdredge, ZombieLeft, add: Corpse, adds: 7, script: script);
        uint experience = session.Experience;
        // Runs until the corpses of a call are up, kills them, and returns how many objects were created and removed.
        (double Now, int Created, int Removed) Call(double from)
        {
            int Alive() => Enumerable.Range(1, 7).Count(i => session.MonsterLife(i) > 0);
            var sent = new List<byte[]>();
            double t = from;
            for (; t < from + 15 && Alive() < 5; t += 0.05) sent.AddRange(Run(session, t, t));
            Assert.Equal(5, Alive());
            for (int i = 1; i <= 7; i++)
                if (session.MonsterLife(i) > 0) Damage(session, 1000, t, i);
            int Of(Func<int, byte[], bool> is_) => sent.Count(m => Enumerable.Range(1, 7).Any(i => is_(i, m)));
            return (t + 0.05, Of((i, m) => m[0] == 0x02 && m[1] == 0xf7 && m.AsSpan(2, 4).SequenceEqual(InstanceProtocolPoe2.RemoveObject(session.MonsterId(i)).AsSpan(2, 4))),
                Of((i, m) => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(session.MonsterId(i)))));
        }
        double now = 0;
        foreach (int removed in new[] { 0, 3, 5, 5 })   // two of the seven were never called: the second call needs three dead ones
        {
            (now, int created, int gone) = Call(now);
            Assert.Equal((5, removed), (created, gone));
        }
        Assert.Equal(experience, session.Experience);               // monster_no_drops_or_experience
        Assert.Empty(session.GroundItems);

        typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, 0);
        session.Handle(Convert.FromHexString("006C0000"), now);    // Resurrect at Checkpoint
        Assert.All(Enumerable.Range(1, 7), i => Assert.True(session.IsDormant(i)));
        Assert.Equal((5, 0), (Call(now + 0.05).Created, 0));
    }

    [Theory]
    [InlineData(true)]    // the Risen King, beaten at his last point of life
    [InlineData(false)]   // a form that gave way to the next one, at half life
    public void Minions_leave_a_boss_that_is_out_of_the_fight_alone(bool beaten)
    {
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{RisenKing}}","row":1,"name":"B","areas":[],"killFlag":"BossKilled","bar":true,"skills":[]}]}""");
        Poe2Monster zombie = Monster(M + "Zombies/Live", 2, 235, 100_000, 30, [], table), corpse = Monster(M + "Zombies/Corpse", 3, 210, 0, 30, [], table);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: [new(0x105, 1, 1, Minion: true)]),
            monsters: [Monster(RisenKing, 1, 215, 1000, 30, ["end_fight", "hide_me"], table), zombie, corpse],
            minion: Monster(Poe2Monsters.UnearthMinion, 1706, 0, 100_000, 30, [], table), random: new Random(3)) { BossTable = table };
        var one = new BossPhasePoe2("one") { Moves = [] };
        session.OverrideBoss(RisenKing, new()
        {
            CannotDie = beaten, BeatenStates = [("hide_me", 1)],
            Phases = beaten ? [one] : [one, new BossPhasePoe2("gives way", 0.5) { Moves = [], OnEnter = (b, now) => { b.Untargetable(1e6, now); b.Busy(1e6); return []; } }],
        });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Run(session, 0, 1);
        Damage(session, 1_000_000, 1);
        Run(session, 1, 2);
        Assert.Equal(beaten ? 1 : 500, session.MonsterLife(0));

        session.Handle(MinionsPoe2Tests.CastEast, 2);
        Run(session, 2.05, 3);
        uint minion = session.MinionIds.Single();
        static uint U32(byte[] m, int at) => (uint)(m[at] << 24 | m[at + 1] << 16 | m[at + 2] << 8 | m[at + 3]);
        var targets = Run(session, 3.05, 9).Where(m => m[0] == 0x01 && m[1] == 0xc8 && U32(m, 2) == minion && (m[14] & 0x80) != 0).Select(m => U32(m, 15)).ToList();
        Assert.NotEmpty(targets);
        Assert.All(targets, t => Assert.Equal(session.MonsterId(1), t));
    }

    [Fact]
    public void The_Risen_King_s_sandstorm_brings_thirty_beetles_over_fifteen_seconds()
    {
        var real = InstanceSessionPoe2.BossScripts.Find(RisenKing)!;
        var storm = real.Phases.Single(p => p.Name == "Sandstorm");
        var session = Fight(RisenKing, Beetles, add: Beetle, adds: 60,
            script: real with { Phases = [new BossPhasePoe2("one") { Moves = [] }, storm with { Moves = [], EnterEffect = null }] });
        Run(session, 0, 1);
        Damage(session, 900, 1);
        double start = 1;
        for (; start < 10 && Awake(session, 60) == 0; start += 0.05) Run(session, start, start);
        Run(session, start, start + 7);
        Assert.InRange(Awake(session, 60), 12, 18);
        Run(session, start + 7, start + 20);
        Assert.Equal(30, Awake(session, 60));
    }

    [Fact]
    public void The_arena_s_force_field_closes_at_aggro_and_opens_at_the_boss_s_death_or_reset()
    {
        // BossForceFieldDoor.ot with BossBase.ot's door_type 1.
        var door = new ServerObjectPoe2(InstanceSessionPoe2.BossForceFieldDoor, 230, 200,
            ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"]);
        var script = new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] };
        InstanceSessionPoe2 Start()
        {
            var s = Fight(Rootdredge, "", states: ["door_type"], script: script, objects: [door]);
            Assert.Equal(1, s.ServerObjects[0].TransitionState);
            Run(s, 0, 1);
            Assert.Equal(2, s.ServerObjects[0].TransitionState);
            Assert.Equal(1, s.BossStateValue(0, "door_type"));
            return s;
        }
        var session = Start();
        Damage(session, 1_000_000, 1.1);
        Assert.Equal(1, session.ServerObjects[0].TransitionState);

        session = Start();
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ResetBosses",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [1.1])!).ToList();
        Assert.Equal(1, session.ServerObjects[0].TransitionState);

        // TriggerableBlockage is one byte, 0: not blocked (client reader 0x142236b30).
        var without = door with { Components = [.. door.Components.SkipLast(1)] };
        Assert.Equal([.. without.Blob(), 0], door.Blob());
    }

    // Recorded five of five (28 Dec, 1.0.1): fight and field begin with the player inside. Without the rule he fights at once and only the field waits.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_field_shuts_only_behind_the_player(bool on, bool hitFromOutside)
    {
        // As in G4_1_2: he notices her at 135 cells, the field stands 86 from him. She stands 100 away, before it.
        Poe2ArenaDoors.ShutsInside = on;
        const int wide = 340, high = 220;
        var cells = new byte[wide * high];
        for (int y = 195; y <= 205; y++) for (int x = 150; x <= 330; x++) cells[y * wide + x] = 5;
        string[] parts = ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"];
        var field = Poe2FieldGround.Of((214, 200), -MathF.PI / 2, 20, wide, [cells], shut =>
        {
            for (int y = 195; y <= 205; y++) for (int x = 212; x <= 216; x++) shut[0][y * wide + x] = 0;
        });
        var s = Fight(Rootdredge, "", x: 300, speed: 0, states: ["door_type"], script: new BossScriptPoe2 { Intro = new() { TriggerCells = 135 }, Phases = [new BossPhasePoe2("one") { Moves = [] }] },
            objects: [new(InstanceSessionPoe2.BossForceFieldDoor, 214, 200, parts)], fields: [field]);
        s.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, wide, high);
        Run(s, 0, 1);
        Assert.Equal((!on, 1, false), (s.BossFighting(0), s.ServerObjects[0].TransitionState, field.Closed));
        if (hitFromOutside)
        {
            typeof(InstanceSessionPoe2).GetMethod("Provoke", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, null]);   // (as every hit does)
            Run(s, 1, 2);
            Assert.True(s.BossFighting(0));
            Assert.False(field.Closed);      // he fights, the way in stays open
        }
        s.Walk.Place(225, 200, 3);
        Run(s, 3, 4);
        Assert.Equal((true, 2, true), (s.BossFighting(0), s.ServerObjects[0].TransitionState, field.Closed));
        Damage(s, 1_000_000, 4.1);
        Assert.False(field.Closed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_doors_of_an_arena_close_the_ground_on_both_sides(bool on)
    {
        // Recorded, 28 Dec, 1.0.1: 0x1f1 "09 01 00" for the field at the start, "0e 00" for it and for StageBlocking at his death, each before the 0x2f9.
        bool before = Poe2ArenaDoors.Enabled;
        try
        {
            Poe2ArenaDoors.Enabled = on;
            string[] parts = ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"];
            const int wide = 320;
            byte[] cells = [.. Enumerable.Repeat((byte)5, wide * 220)];
            int fieldCell = 200 * wide + 230, stageCell = 200 * wide + 240, otherCell = 10 * wide + 10;
            cells[stageCell] = 0;       // (StageBlocking stands shut)
            Poe2FieldGround Field(int x, int y, int cell) => Poe2FieldGround.Of((x, y), 0, 10, wide, [cells], shut => shut[0][cell] = 0);
            var (field, other) = (Field(230, 200, fieldCell), Field(10, 10, otherCell));
            var stage = new Poe2DoorGround(Poe2ArenaDoors.StageBlocking, [(cells, stageCell, 5, 0)]) { At = (240, 200) };
            (int, int, int) Now() => (cells[fieldCell], cells[stageCell], cells[otherCell]);
            var s = Fight(Act1BossScripts.Executioner, "", states: ["door_type"], script: new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] },
                objects: [new(InstanceSessionPoe2.BossForceFieldDoor, 230, 200, parts), new(Poe2ArenaDoors.StageBlocking, 240, 200, parts) { Shut = true, TransitionState = 1 }], grounds: [stage], fields: [field, other]);
            List<string> Blockages(IEnumerable<byte[]> sent) => [.. sent.Where(m => m[0] == 0x01 && m[1] == 0xf1).Select(Convert.ToHexString)];
            string Told(int o, bool shut) => Convert.ToHexString(ChestObjectPoe2.BlockageMessage(s.ServerObjectId(o), shut));
            var sent = Run(s, 0, 1);
            Assert.Equal(on ? [Told(0, true)] : [], Blockages(sent));
            Assert.Equal(on ? (0, 0, 5) : (5, 0, 5), Now());
            sent = Damage(s, 1_000_000, 1.1);
            Assert.Equal(on ? [Told(0, false), Told(1, false)] : [], Blockages(sent));
            Assert.Equal(on ? (5, 5, 5) : (5, 0, 5), Now());
        }
        finally { Poe2ArenaDoors.Enabled = before; }
    }
}
