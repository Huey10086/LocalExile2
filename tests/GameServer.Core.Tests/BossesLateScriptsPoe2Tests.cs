using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The late bosses' scripts on wave 75's framework (PORTING-POE2.md, wave 78): what <c>RegisterLateBosses</c>
/// makes of data/poe2/bosses-late.json.</summary>
public class BossesLateScriptsPoe2Tests
{
    static readonly Poe2Monsters.LevelStats[] Levels =
        [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100 + l * 10, l == 47 ? 116.57 : 10 + l * 2.5, 0, 0, 0, 0))];

    static Poe2BossesLate.Skill Skill(string effect, string active, string? animation = "Melee", int? clip = 2000, int? hit = 900,
        int cooldown = 0, params Poe2BossesLate.StatSet[] sets) =>
        new(effect, 1, active, animation, "clip", clip, hit, cooldown, cooldown > 0 ? 1 : 0,
            sets.Length > 0 ? sets : [new Poe2BossesLate.StatSet(effect, 1, 0)]);

    static Poe2BossesLate.Boss Yama() => new("Metadata/Monsters/YamaBoss/YamaBoss", 1488, "Yama The White",
        [new("G4_4_2", "Halls of the Dead", 47, "act4")], LifeMultiplier: 263, DamageMultiplier: 338, AttackDistance: [5, 16],
        Skills:
        [
            Skill("MeleeAtAnimationSpeedChaos", "melee", clip: null, hit: null),
            Skill("GSYamaChaosCloud", "geometry_spell", "SpellAreaOfEffectChaos", 3800, 1400, 20000,
                new Poe2BossesLate.StatSet("GSYamaChaosCloud", 4.75, 0.0175, new() { ["chaos"] = [0.8, 1.2] })),
            Skill("DTTYamaJumpBackwards", "monster_dodge_target", "DodgeBack", 4100, 940, 15000),
            Skill("EAAYamaTotemRelocate", "empty_action_attack", "SpellProjectileLightning", 1700, null, 10000),
            Skill("GAYamaTotemRelocate", "geometry_attack", null, null, null, 0,
                new Poe2BossesLate.StatSet("GAYamaTotemRelocate", 1, 0, MoreDamagePermyriad: 5000)),
            Skill("YamaTimestopFutureKill", "empty_action_spell", "GroundSlam", 7821, 1531, 40000),
            Skill("GSYamaSummon", "summon_specific_monsters_on_target", "Summon", 2000, 800, 30000,
                new Poe2BossesLate.StatSet("x", 1, 0, Summons: ["Metadata/Monsters/Clone"])),
        ]);

    [Fact]
    public void A_late_boss_gets_its_phases_moves_and_adds()
    {
        var script = InstanceSessionPoe2.LateScript(Yama(), Levels);
        Assert.Equal(["one", "retreating bolts", "clones", "premonition"], script.Phases.Select(p => p.Name));
        Assert.Equal([1.0, 0.85, 0.75, 0.65], script.Phases.Select(p => p.EnterBelow));
        Assert.Equal([("Metadata/Monsters/Clone", 1)], script.Adds);
        var first = script.Phases[0].Moves.ToDictionary(m => m.Effect!);
        Assert.Equal(BossShape.Melee, first["MeleeAtAnimationSpeedChaos"].Shape);
        Assert.Equal(4, first["MeleeAtAnimationSpeedChaos"].Weight);
        Assert.Null(first["MeleeAtAnimationSpeedChaos"].DelaySeconds);      // no clip event: the framework's contact
        var cloud = first["GSYamaChaosCloud"];
        Assert.Equal(BossShape.Custom, cloud.Shape);
        Assert.Equal((20.0, 1.4, 3.8), (cloud.CooldownSeconds, cloud.DelaySeconds!.Value, cloud.ActionSeconds!.Value));
        Assert.DoesNotContain("DTTYamaJumpBackwards", first.Keys);              // the 85 % phase's
        Assert.Contains("DTTYamaJumpBackwards", script.Phases[1].Moves.Select(m => m.Effect));
        Assert.DoesNotContain("YamaTimestopFutureKill", script.Phases[2].Moves.Select(m => m.Effect));
        Assert.Contains("YamaTimestopFutureKill", script.Phases[3].Moves.Select(m => m.Effect));
        var summon = first["GSYamaSummon"];
        Assert.Equal((BossShape.Summon, "Metadata/Monsters/Clone", 30.0), (summon.Shape, summon.Variety, summon.CooldownSeconds));
    }

    // The client refuses every walk of Connal until his state fight is 1 (lab, 2026-12-27: 87 of 87), while the server walked him.
    [Theory]
    [InlineData(InstanceSessionPoe2.Connal, 1)]
    [InlineData("Metadata/Monsters/YamaBoss/YamaBoss", 0)]
    public void Connals_fight_sets_him_free_to_walk(string id, int fight)
    {
        string[] states = ["boss_life_bar", "first_aggro", "dead", "fight"];
        var variety = new Poe2Monsters.Variety(id, 210, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 24, MaxAgroRange: 60, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
        var monster = new Poe2Monster(id, 210, 2, new MonsterObjectPoe2(230, 200, 1000, variety.Components, SharedStates: states), variety, Levels[1],
            Poe2Monsters.AttackOf(variety, Levels[1]));
        var table = Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + id + "\",\"row\":210,\"name\":\"Boss\",\"areas\":[{\"area\":\"MapWillow\",\"level\":2}],\"bar\":true,\"skills\":[]}]}");
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { BossTable = table };
        session.OverrideBoss(id, InstanceSessionPoe2.LateScript(Yama() with { Id = id }, Levels));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        Assert.Equal(0, session.CurrentObject(0).State("fight"));
        for (int k = 0; k < 40; k++) session.Tick(k * 0.05);
        Assert.Equal(1, session.CurrentObject(0).State("first_aggro"));
        Assert.Equal(fight, session.CurrentObject(0).State("fight"));
    }

    [Fact]
    public void An_action_deals_the_hit_it_triggers()
    {
        var script = InstanceSessionPoe2.LateScript(Yama(), Levels);
        var relocate = script.Phases[2].Moves.Single(m => m.Effect == "EAAYamaTotemRelocate");
        Assert.Equal(BossShape.Circle, relocate.Shape);
        Assert.Equal(1.5, relocate.DamageMore);
        var dodge = script.Phases[1].Moves.Single(m => m.Effect == "DTTYamaJumpBackwards");
        Assert.Equal(BossShape.Custom, dodge.Shape);                       // the action alone
    }

    [Fact]
    public void Registration_leaves_other_agents_bosses_alone()
    {
        var r = new BossRegistryPoe2();
        var mine = new BossScriptPoe2();
        r.Add("Metadata/Monsters/YamaBoss/YamaBoss", mine);
        var bosses = new Dictionary<string, Poe2BossesLate.Boss>
        {
            [Yama().Id] = Yama(),
            ["Metadata/Monsters/YamaBoss/YamaBossMAP_"] = Yama() with { Id = "Metadata/Monsters/YamaBoss/YamaBossMAP_" },
        };
        Assert.Equal(1, InstanceSessionPoe2.RegisterLate(r, bosses));
        Assert.Same(mine, r.Find("Metadata/Monsters/YamaBoss/YamaBoss"));
        Assert.Equal(4, r.Find("Metadata/Monsters/YamaBoss/YamaBossMAP_")!.Phases.Count);
    }

    // Their rooms hide a way of the area until they are dead (Poe2BossesLate.EndArenaSector); another boss's states stay as they were.
    [Fact]
    public void The_bosses_whose_arena_hides_a_way_end_its_sector()
    {
        var r = new BossRegistryPoe2();
        string[] ids = ["Metadata/Monsters/YamaBoss/YamaBossMAP_", .. Poe2BossesLate.EndArenaSector];
        Assert.Equal(ids.Length, InstanceSessionPoe2.RegisterLate(r, ids.ToDictionary(id => id, id => Yama() with { Id = id })));
        Assert.Empty(r.Find(ids[0])!.FixedStates);
        Assert.Equal(5, Poe2BossesLate.EndArenaSector.Count);
        Assert.All(ids[1..], id => Assert.Equal([("arena_sector_id", 1), ("am_final_boss_in_fight", 1)], r.Find(id)!.FixedStates));
    }

    // A session as wave 75's tests set one up: a boss (Beira's variety, level 2) 30 cells from the player.
    const string Beira = "Metadata/Monsters/Hags/UrchinHagBoss";
    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);
    static readonly Poe2Bosses Table = Poe2Bosses.Parse("""
        {"bosses": [{"id":"Metadata/Monsters/Hags/UrchinHagBoss","row":237,"name":"Beira","areas":[{"area":"G1_2","level":2}],
          "bar":true,"lifeMultiplier":98,"damageMultiplier":133,
          "skills":[{"effect":100,"id":"MeleeAtAnimationSpeedCarrionCrone","active":"melee","castMs":1000,"levels":[[1,500,600]]},
                    {"effect":101,"id":"GSHagFrostCloud","active":"geometry_spell","castMs":1000,"levels":[[1,510,610]],"cooldownMs":20000,"animation":"Spell"}]}]}
        """);
    static readonly Poe2Monsters.Variety BeiraVariety = new(Beira, 237, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
        SharedStates: ["boss_life_bar", "first_aggro", "dead"], Name: "Beira", AttackSpeed: 1500, MaximumAttackDistance: 6,
        MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, DamageMultiplier: 133, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);

    [Fact]
    public void A_spell_move_hits_at_its_landing_with_its_level_s_damage()
    {
        var boss = new Poe2BossesLate.Boss(Beira, 237, "Beira", [new("G1_2", "Clearfell", 2, "act4")], DamageMultiplier: 133,
            AttackDistance: [0, 6],
            Skills: [Skill("GSHagFrostCloud", "geometry_spell", "Spell", 3000, 1400, 20000,
                new Poe2BossesLate.StatSet("GSHagFrostCloud", 40, 0.0175, new() { ["cold"] = [0.8, 1.2] }))]);
        var move = Poe2BossesLate.Moves(boss)[0];
        var cloud = InstanceSessionPoe2.LateMove(boss, move, [move], [Level2, Level2 with { Level = 2 }]);
        Assert.NotNull(cloud);

        var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2)!;
        var monster = new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(230, 200, 1000, BeiraVariety.Components,
            SharedStates: BeiraVariety.SharedStates, Skills: Poe2Bosses.SkillsFor(Table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1)) { BossTable = Table };
        session.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [cloud!] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);

        for (double t = 0; t <= 1.3; t += 0.05) session.Tick(t);
        Assert.Equal(5000, session.PlayerLife);                              // the telegraph: nothing yet
        for (double t = 1.35; t <= 2.0; t += 0.05) session.Tick(t);
        var expected = Poe2BossesLate.SpellHit(move, boss, Level2, (attack.MinimumDamage, attack.MaximumDamage))!.Value;
        Assert.InRange(5000 - session.PlayerLife, expected.Min, expected.Max);
    }

    // Yama's Soulrend has no hit, only a damage over time for 4 s, which an ordinary monster's leaves too.
    [Fact]
    public void A_boss_s_soulrend_leaves_its_damage_over_time()
    {
        var boss = new Poe2BossesLate.Boss(Beira, 237, "Beira", [new("G1_2", "Clearfell", 2, "act4")], DamageMultiplier: 133, AttackDistance: [0, 6],
            Skills: [Skill("YamaSoulrend", "monster_soulrend", "Spell", 2000, 1000, 20000,
                new Poe2BossesLate.StatSet("YamaSoulrend", 40, 0.0175, DotPerMinute: new() { ["chaos"] = 1 }, Shape: new() { ["base_skill_effect_duration"] = 4000 }))]);
        var move = Poe2BossesLate.Moves(boss)[0];
        var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2)!;
        var monster = new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(215, 200, 1000, BeiraVariety.Components,
            SharedStates: BeiraVariety.SharedStates, Skills: Poe2Bosses.SkillsFor(Table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { BossTable = Table };
        session.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [InstanceSessionPoe2.LateMove(boss, move, [move], [Level2, Level2])!] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t <= 0.95; t += 0.05) session.Tick(t);
        Assert.Equal(5000, session.PlayerLife);
        for (double t = 1.0; t <= 6.5; t += 0.05) session.Tick(t);
        double hit = (attack.MinimumDamage + attack.MaximumDamage) / 2.0 / (Level2.Damage * 1.33);
        double expected = Poe2BossesLate.SpellAt(move, 2).Single().PerSecond * hit * 4;
        Assert.InRange(5000 - session.PlayerLife, expected * 0.9 - 2, expected * 1.1 + 2);
    }

    // Yama's Soulrend: four more projectiles than one, 700 units a second, not to the target only (data: YamaSoulrend, VoidMageSoulrend's row).
    [Fact]
    public void A_boss_s_soulrend_flies_as_the_fan_its_data_has()
    {
        var table = Poe2Bosses.Parse("""
            {"bosses": [{"id":"Metadata/Monsters/Hags/UrchinHagBoss","row":237,"name":"Beira","areas":[{"area":"G1_2","level":2}],
              "bar":true,"lifeMultiplier":98,"damageMultiplier":133,
              "skills":[{"effect":100,"id":"MeleeAtAnimationSpeedCarrionCrone","active":"melee","castMs":1000,"levels":[[1,500,600]]},
                        {"effect":101,"id":"YamaSoulrend","active":"monster_soulrend","castMs":1000,"levels":[[1,510,610]],"cooldownMs":12500,
                         "stats":{"base_skill_effect_duration":4000,"number_of_additional_projectiles":4},
                         "flags":["base_is_projectile","projectile_uses_contact_position","projectile_uses_contact_direction","projectiles_not_offset"],
                         "projectile":{"id":"Metadata/Projectiles/YamaSoulrend","speed":700,"radius":2,"useTarget":false},"types":["Spell","Projectile"]}]}]}
            """);
        var boss = new Poe2BossesLate.Boss(Beira, 237, "Beira", [new("G1_2", "Clearfell", 2, "act4")], DamageMultiplier: 133, AttackDistance: [0, 6],
            Skills: [Skill("YamaSoulrend", "monster_soulrend", "Spell", 2000, 1000, 20000,
                new Poe2BossesLate.StatSet("YamaSoulrend", 40, 0.0175, DotPerMinute: new() { ["chaos"] = 1 }, Shape: new() { ["base_skill_effect_duration"] = 4000 }))]);
        var move = Poe2BossesLate.Moves(boss)[0];
        var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2)!;
        var monster = new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(230, 200, 1000, BeiraVariety.Components,
            SharedStates: BeiraVariety.SharedStates, Skills: Poe2Bosses.SkillsFor(table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { BossTable = table };
        session.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [InstanceSessionPoe2.LateMove(boss, move, [move], [Level2, Level2])!] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t < 3 && session.MonsterShotsFlying.Count == 0; t += 0.02) session.Tick(t);
        var shots = session.MonsterShotsFlying;
        Assert.Equal(5, shots.Count);
        Assert.All(shots, s => Assert.Equal("Metadata/Projectiles/YamaSoulrend", s.Projectile));
        Assert.Equal(5, shots.Select(s => s.Flight!.End).Distinct().Count());
        Assert.All(shots, s => Assert.InRange(Math.Sqrt(Math.Pow(s.Flight!.End.X - s.Flight.Start.X, 2) + Math.Pow(s.Flight.End.Y - s.Flight.Start.Y, 2)) / s.Flight.Seconds,
            700 * Poe2Projectiles.CellsPerUnit * 0.97, 700 * Poe2Projectiles.CellsPerUnit * 1.03));
    }

    [Fact]
    public void Every_boss_of_the_data_file_gets_a_script_with_moves()
    {
        string root = AppContext.BaseDirectory;
        for (var d = new DirectoryInfo(root); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GameServer.slnx"))) { root = d.FullName; break; }
        var bosses = Poe2BossesLate.Load(Path.Combine(root, "data", "poe2", "bosses-late.json"));
        if (bosses.Count == 0) return;   // data/ not generated on this machine
        var r = new BossRegistryPoe2();
        int added = InstanceSessionPoe2.RegisterLate(r, bosses);
        Assert.True(added >= bosses.Count * 95 / 100, $"{added} of {bosses.Count}");
        Assert.All(r.Keys, id => Assert.Contains(r.Find(id)!.Phases, p => p.Moves.Count > 0));
        Assert.NotNull(r.Find("Metadata/Monsters/AtlasBosses/DemonClawBoss/DemonClawBoss"));
        var pit = r.RewardsOf("Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBossMAP")!;   // MapSulphuricCaverns
        Assert.Equal((25, 7500), (pit.MapKeyChance, pit.ExperiencePercent));
    }

    [Fact]
    public void A_boss_is_registered_once_it_has_a_move_to_pick_and_then_kept()
    {
        var r = new BossRegistryPoe2();
        const string id = "Metadata/Monsters/Test/Trap";
        var trap = new Poe2BossesLate.Boss(id, 1, "Trap", [new("G4_4_2", "Halls", 47, "act4")], AttackDistance: [5, 16], Skills: [Skill("GATrapBurst", "geometry_attack", null, null, null)]);
        Assert.Equal(0, InstanceSessionPoe2.RegisterLate(r, new Dictionary<string, Poe2BossesLate.Boss> { [id] = trap }));
        Assert.Null(r.Find(id));
        var whole = new Dictionary<string, Poe2BossesLate.Boss> { [id] = trap with { Skills = [.. trap.Skills!, Skill("GATrapSwing", "geometry_attack", "GroundSlam")] } };
        Assert.Equal(1, InstanceSessionPoe2.RegisterLate(r, whole));
        var script = r.Find(id);
        Assert.Equal(["GATrapSwing"], script!.Phases.SelectMany(p => p.Moves).Select(m => m.Effect));
        Assert.Equal(0, InstanceSessionPoe2.RegisterLate(r, whole));
        Assert.Same(script, r.Find(id));
    }

    [Fact]
    public void A_payload_without_an_action_strikes_only_with_the_move_that_triggers_it()
    {
        var boss = new Poe2BossesLate.Boss(Beira, 237, "Beira", [new("G1_2", "Clearfell", 2, "act4")], DamageMultiplier: 133, AttackDistance: [0, 6],
            Skills: [Skill("EAAYamaTotemRelocate", "empty_action_attack", "Spell", 1000, 500, 5000), Skill("GAYamaTotemRelocate", "geometry_attack", null, null, null, 0, new Poe2BossesLate.StatSet("GAYamaTotemRelocate", 1, 0, MoreDamagePermyriad: 5000))]);
        var script = InstanceSessionPoe2.LateScript(boss, Levels);
        Assert.Equal(["EAAYamaTotemRelocate"], script.Phases[0].Moves.Select(m => m.Effect));
        var used = new List<string>();
        var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2)!;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(205, 200, 1000, BeiraVariety.Components, SharedStates: BeiraVariety.SharedStates, Skills: Poe2Bosses.SkillsFor(Table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack)],
            random: new Random(1)) { BossTable = Table };
        session.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [.. script.Phases[0].Moves.Select(m => m with { Effect = "GSHagFrostCloud", MinCells = 0 })] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var actions = new List<double>();
        var hurt = new List<double>();
        for (int k = 0; k < 230; k++)
        {
            double t = k * 0.05;
            int life = session.PlayerLife;
            actions.AddRange(session.Tick(t).Where(m => m[0] == 0x01 && m[1] == 0xc8 && Convert.ToHexString(m).Contains("00000103")).Select(_ => t));
            if (session.PlayerLife != life) hurt.Add(t);
        }
        Assert.Equal(3, actions.Count);                                 // the cooldown passed twice
        Assert.Equal(3, hurt.Count);
        Assert.All(actions.Zip(hurt), p => Assert.InRange(p.Second - p.First, 0.45, 0.6));
    }
}
