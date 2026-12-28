using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// The client's projectile count and the monster projectiles' flight (PORTING-POE2.md, "Projectile count and monster
/// projectile flight"). The count vectors come from the client's own code (Steam build 26744644) run under an emulator:
/// scripts/re/poe2/projectile_count_vectors.py (the calculator 0x142338b80, the additional projectiles 0x141b1b230, the
/// volley's count 0x141b1b390, each fed its stats through hooks on the stat lookups).
/// </summary>
public class ProjectileCountPoe2Tests
{
    // "name=value,name=value" (theory data that serializes).
    static Func<string, int> Parse(string stats) =>
        Table([.. stats.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).Select(p => (p[0], int.Parse(p[1])))]);

    static Func<string, int> Table(params (string Name, int Value)[] stats)
    {
        var d = stats.ToDictionary(s => s.Name, s => s.Value);
        return n => d.TryGetValue(n, out int v) ? v : 0;
    }

    // ---- the client's numbers (projectile_count_vectors.py) -------------------------------------------------------

    public static TheoryData<string, int> CalculatorVectors => new()
    {
        { "", 0 },
        { "number_of_additional_projectiles=2", 2 },
        { "number_of_additional_projectiles=20,base_number_of_projectiles_in_spiral_nova=5", 24 },
        { "casting_spell=1,spells_number_of_additional_projectiles=3,attacks_number_of_additional_projectiles=7", 3 },
        { "skill_is_attack=1,attacks_number_of_additional_projectiles=7,spells_number_of_additional_projectiles=3,skill_is_melee_skill=1,melee_attacks_number_of_additional_projectiles=2", 9 },
        { "casting_spell=1,skill_is_projectile_skill=1,spell_projectile_skills_fire_X_additional_projectiles_in_a_circle=4,additional_1_projectile=1,number_of_additional_projectiles=1", 6 },
        { "skill_is_totemified=1,totem_number_of_additional_projectiles=2", 2 },
        { "skill_used_by_totem=1,totem_number_of_additional_projectiles=2", 2 },   // 1.0, 0x14278e11b
        { "last_movement_skill_index=534,number_of_additional_projectiles_if_last_movement_skill_was_retreating_throw=2,number_of_times_have_been_hit_recently=1,number_of_additional_projectiles_if_you_have_been_hit_recently=1", 3 },
    };

    [Theory]
    [MemberData(nameof(CalculatorVectors))]
    public void Unscaled_additional_projectiles_as_the_clients_calculator(string stats, int expected) =>
        Assert.Equal(expected, Poe2ProjectileCount.UnscaledAdditionalProjectiles(Parse(stats)));

    public static TheoryData<string, int, int> CountVectors => new()
    {
        { "", 1, 0 },
        { "virtual_base_number_of_projectiles=1", 1, 1 },
        { "virtual_base_number_of_projectiles=1,unscaled_number_of_additional_projectiles=20", 1, 21 },
        { "virtual_base_number_of_projectiles=3,unscaled_number_of_additional_projectiles=2,object_innate_minimum_number_of_projectiles_to_fire_is_1=1", 1, 5 },
        { "virtual_base_number_of_projectiles=3,unscaled_number_of_additional_projectiles=2,combined_projectile_count_+permyriad_final=-5000", 1, 2 },
        { "virtual_base_number_of_projectiles=3,unscaled_number_of_additional_projectiles=2,combined_projectile_count_+permyriad_final=3333", 2, 6 },
        { "virtual_base_number_of_projectiles=5,unscaled_number_of_additional_projectiles=4,modifiers_to_projectile_count_do_not_apply=1", 1, 5 },
        { "virtual_base_number_of_projectiles=5,unscaled_number_of_additional_projectiles=4,number_of_projectiles_does_not_get_modified=1", 1, 5 },
        { "virtual_base_number_of_projectiles=5,unscaled_number_of_additional_projectiles=4,virtual_maximum_number_of_projectiles=6", 1, 6 },
        { "virtual_base_number_of_projectiles=0,object_innate_minimum_number_of_projectiles_to_fire_is_1=1,virtual_maximum_number_of_projectiles=3", 2, 1 },
        { "skill_projectiles_are_arrows=1,base_number_of_arrows=1,virtual_base_number_of_projectiles=1,unscaled_number_of_additional_arrows=2,unscaled_number_of_additional_projectiles=9", 0, 4 },
        { "skill_projectiles_are_arrows=1,base_number_of_arrows=1,virtual_base_number_of_projectiles=1,unscaled_number_of_additional_arrows=2,unscaled_number_of_additional_projectiles=9", 1, 10 },
        { "virtual_base_number_of_projectiles=2,unscaled_number_of_additional_projectiles=-5", 2, 0 },
    };

    [Theory]
    [MemberData(nameof(CountVectors))]
    public void The_volleys_count_as_the_clients(string stats, int kind, int expected) =>
        Assert.Equal(expected, Poe2ProjectileCount.Count(Parse(stats), (Poe2ProjectileCount.ActionKind)kind));

    public static TheoryData<string, int, int, bool, int, int> AdditionalVectors => new()
    {
        { "unscaled_number_of_additional_projectiles=2", 2, 3, true, 0, 5 },
        { "unscaled_number_of_additional_projectiles=2,modifiers_to_projectile_count_do_not_apply=1", 2, 3, true, 0, 3 },
        { "unscaled_number_of_additional_projectiles=2,modifiers_to_projectile_count_do_not_apply=1", 2, 3, true, 50, 4 },
        { "unscaled_number_of_additional_projectiles=2", 2, 3, false, 0, 3 },
        { "unscaled_number_of_additional_projectiles=2", 2, 3, false, 25, 3 },
        { "unscaled_number_of_additional_projectiles=1,combined_projectile_count_+permyriad_final=2500", 1, 7, true, 30, 13 },
    };

    [Theory]
    [MemberData(nameof(AdditionalVectors))]
    public void The_additional_projectiles_as_the_clients(string stats, int kind, int baseCount, bool apply, int extraPercent, int expected) =>
        Assert.Equal(expected, Poe2ProjectileCount.Scaled(Parse(stats), (Poe2ProjectileCount.ActionKind)kind, baseCount, apply, extraPercent));

    [Fact]
    public void The_override_wins_and_a_single_mortar_fires_one()
    {
        var stat = Table(("virtual_base_number_of_projectiles", 1), ("unscaled_number_of_additional_projectiles", 4));
        Assert.Equal(5, Poe2ProjectileCount.Volley(stat, Poe2ProjectileCount.ActionKind.Spell));
        Assert.Equal(1, Poe2ProjectileCount.Volley(stat, Poe2ProjectileCount.ActionKind.Spell, mortarSingle: true));
        Assert.Equal(13, Poe2ProjectileCount.Volley(Table(("number_of_projectiles_override", 13)), Poe2ProjectileCount.ActionKind.Spell, mortarSingle: true));
    }

    [Fact]
    public void A_skills_types_become_the_flags_the_calculator_reads()
    {
        var stats = new Dictionary<string, int> { ["spells_number_of_additional_projectiles"] = 2, ["attacks_number_of_additional_projectiles"] = 5 };
        Assert.Equal(2, Poe2ProjectileCount.UnscaledAdditionalProjectiles(Poe2ProjectileCount.Stats(stats, null, ["Spell", "Projectile"])));
        Assert.Equal(5, Poe2ProjectileCount.UnscaledAdditionalProjectiles(Poe2ProjectileCount.Stats(stats, null, ["Attack", "Projectile"])));
        Assert.Equal(Poe2ProjectileCount.ActionKind.Attack, Poe2ProjectileCount.KindOf(["Spell", "Attack"]));   // type 1 first
        Assert.Equal(Poe2ProjectileCount.ActionKind.Other, Poe2ProjectileCount.KindOf(["Projectile"]));
    }

    // ---- the records -------------------------------------------------------------------------------------------

    [Fact]
    public void A_monster_skills_record_carries_its_additional_projectiles()
    {
        // MMSFungusBehemothProjectile: number_of_additional_projectiles 2, base_is_projectile: three shells.
        var stats = new Dictionary<string, int> { ["projectile_spread_radius"] = 15, ["number_of_additional_projectiles"] = 2 };
        var record = Poe2SkillRecordStats.For("monster_mortar", stats, ["is_area_damage", "base_is_projectile"], skillId: 1079,
            types: ["Spell", "Projectile"]);

        Assert.Contains((Poe2SkillStatKeys.ByName["unscaled_number_of_additional_projectiles"], 2), record);
        Assert.Contains((Poe2SkillStatKeys.ByName["virtual_base_number_of_projectiles"], 1), record);
        var view = Poe2ProjectileCount.RecordView(Poe2ProjectileCount.Stats(stats, ["base_is_projectile"], ["Spell"]), innateMinimum: false);
        Assert.Equal(3, Poe2ProjectileCount.Volley(view, Poe2ProjectileCount.ActionKind.Spell));
        // None: nothing added (the record as before).
        Assert.DoesNotContain(Poe2SkillRecordStats.For("monster_mortar", new Dictionary<string, int>(), ["base_is_projectile"]),
            s => s.Key == Poe2SkillStatKeys.ByName["unscaled_number_of_additional_projectiles"]);
    }

    [Fact]
    public void A_players_projectile_gem_record_carries_the_count_its_supports_give()
    {
        var stats = new Dictionary<string, int> { ["base_number_of_projectiles"] = 3, ["fixed_projectile_spread"] = 30 };
        var record = Poe2SkillRecordStats.PlayerProjectileStats(stats, ["base_is_projectile"], ["Spell", "Projectile"], supportAdditional: 2);

        uint K(string n) => Poe2SkillStatKeys.ByName[n];
        Assert.Contains((K("skill_fires_projectiles"), 1), record);
        Assert.Contains((K("virtual_base_number_of_projectiles"), 3), record);
        Assert.Contains((K("unscaled_number_of_additional_projectiles"), 2), record);
        Assert.Contains((K("fixed_projectile_spread"), 30), record);
        Assert.Empty(Poe2SkillRecordStats.PlayerProjectileStats(stats, [], ["Spell"], 2));     // not a projectile skill
    }

    // ---- the monster volley ------------------------------------------------------------------------------------

    static Poe2MonsterVolley Volley(int additional, bool useTarget, params (string, int)[] more)
    {
        var stats = more.ToDictionary(s => s.Item1, s => s.Item2);
        if (additional != 0) stats["number_of_additional_projectiles"] = additional;
        return Poe2MonsterVolley.Of(stats, ["base_is_projectile"], ["Spell", "Projectile"], 2250, 2, useTarget)!;
    }

    [Fact]
    public void A_volley_fans_its_projectiles_each_its_own_clone_over_the_clients_range()
    {
        var volley = Volley(2, useTarget: false);
        Assert.Equal(3, volley.Count);
        Assert.Equal(150f, volley.RangeCells);
        Assert.Equal(2250 * Poe2Projectiles.CellsPerUnit, volley.CellsPerSecond);

        var flights = volley.Fly((220, 200), (200, 200));

        Assert.Equal([2, 3, 4], flights.Select(f => (int)f.CloneIndex));
        // The spawn 30 units ahead of the cell centre: (220.5 × 250/23 − 30) × 0.092 = 217.7.
        Assert.All(flights, f => Assert.Equal((217, 200), f.Start));
        var middle = flights[1];
        Assert.Equal(200, middle.End.Y);
        Assert.InRange(middle.Start.X - middle.End.X, 149, 150);           // 150 cells along the aim
        Assert.InRange((flights[0].End.Y - 200) + (flights[2].End.Y - 200), -1, 1);   // symmetric but for the floor
        Assert.True(flights[0].End.Y != 200 && flights[2].End.Y != 200);    // fanned either side
        Assert.Equal(middle.Seconds, middle.Times[^1], 9);
        Assert.Equal(middle.Cells.Count, middle.Times.Count);
        Assert.True(middle.Times.Zip(middle.Times.Skip(1)).All(p => p.First < p.Second));
        Assert.Equal(Poe2Projectiles.LineCells(middle.Start, middle.End), middle.Cells);
    }

    // GraveSkeletonBow's attack_bow_01: its contact is at (-10.9, -74.6) in model space, 75 units ahead and one cell aside.
    [Fact]
    public void With_projectile_uses_contact_position_it_starts_where_the_clips_contact_is()
    {
        var volley = Volley(0, useTarget: false, ("projectile_uses_contact_position", 1));
        Assert.True(volley.NeedsContact);
        var f = Assert.Single(volley.Fly((220, 200), (180, 200), contact: (-10.9f, -74.6f)));
        Assert.Equal(213, f.Start.X);
        Assert.Equal(1, Math.Abs(f.Start.Y - 200));
        // Walls stop the walk from the monster to that place.
        f = Assert.Single(volley.Fly((220, 200), (180, 200), contact: (-10.9f, -74.6f), passable: (x, _) => x > 216));
        Assert.Equal(217, f.Start.X);
        // A skill that does not use it starts 30 units ahead.
        f = Assert.Single(Volley(0, useTarget: false).Fly((220, 200), (180, 200), contact: (-10.9f, -74.6f)));
        Assert.Equal((217, 200), f.Start);
    }

    [Fact]
    public void With_use_target_location_it_stops_at_its_fan_point()
    {
        var flights = Volley(0, useTarget: true).Fly((220, 200), (200, 200));

        var f = Assert.Single(flights);
        Assert.Equal((200, 200), f.End);     // the target cell's centre, in the fan's one direction
        Assert.Equal(Math.Sqrt(17 * 17) / (2250 * Poe2Projectiles.CellsPerUnit), f.Seconds, 6);
    }

    [Fact]
    public void The_range_rules_of_the_client()
    {
        var spell = Poe2ProjectileCount.ActionKind.Spell;
        float speed = 2250 * Poe2Projectiles.CellsPerUnit;
        Assert.Equal(40f, Poe2MonsterVolley.RangeCellsOf(Table(("projectile_maximum_range_override", 40)), spell, speed));
        Assert.Equal(speed * 500 / 1000f, Poe2MonsterVolley.RangeCellsOf(Table(("projectile_maximum_duration_override_ms", 500)), spell, speed));
        Assert.Equal(150f, Poe2MonsterVolley.RangeCellsOf(Table(("projectile_attack_range_+%", 50)), spell, speed));    // not an attack
        Assert.Equal(225f, Poe2MonsterVolley.RangeCellsOf(Table(("projectile_attack_range_+%", 50)), Poe2ProjectileCount.ActionKind.Attack, speed));
        Assert.Equal(0f, Poe2MonsterVolley.RangeCellsOf(Table(("projectile_attack_range_+%", -150)), Poe2ProjectileCount.ActionKind.Attack, speed));
    }

    [Fact]
    public void Without_use_target_in_the_file_the_earlier_line_is_kept()
    {
        Assert.Null(Poe2MonsterVolley.Of(null, null, null, 2250, 2, useTarget: null));
        Assert.Equal(1, Poe2MonsterVolley.Of(null, null, null, 2250, 2, useTarget: false)!.Count);   // no record stats: one
    }

    // ---- in the session: the damage when the projectile arrives, a dodge misses -----------------------------------

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level1 = new(1, 20, 10, 10, 0, 0, 0);

    // The Vile Imp's sling (RangedMonstersPoe2Tests), its row's UseTargetLocation false as monster_varieties.py writes it.
    static readonly Poe2Monsters.Variety SlingImp = new("Metadata/Monsters/Urchins/SlingUrchin1", 234,
        [.. MonsterObjectPoe2.BaseComponents], Name: "Vile Imp", AttackSpeed: 1320, MinimumAttackDistance: 4,
        MaximumAttackDistance: 6, MovementSpeed: 37, ObjectSize: 2, MaxAgroRange: 105, AttackEffect: 1204,
        AttackLevels: [[1, 21399, 26781, 26782, 26783, 26784, 26785, 26786]],
        Ranged: new(1732, [[1, 22044, 27480]], "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, ActionDistance: -40, ReleaseMs: 896,
            UseTarget: false));

    static InstanceSessionPoe2 InWorld(int x)
    {
        var imp = new Poe2Monster(SlingImp.Id, SlingImp.Row, 1, new MonsterObjectPoe2(x, 200, 20, MonsterObjectPoe2.BaseComponents), SlingImp,
            Level1, Poe2Monsters.AttackOf(SlingImp, Level1), Poe2Monsters.RangedOf(SlingImp, Level1));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [imp], random: new Random(1));
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static bool IsPlayerLife(byte[] m) => m[0] == 0x01 && m[1] == 0xcf;

    [Fact]
    public void The_stone_strikes_when_its_cell_touches_the_player_not_at_its_release()
    {
        var session = InWorld(220);
        session.Tick(0);
        Assert.Empty(session.Tick(0.9));                                  // released at 0.896 s: nothing yet
        var flight = Assert.Single(session.LastMonsterVolley);
        // The cell 5 cells from the player is the first whose touch holds (d² < (4 + 3 − 1)²): 12 cells from the spawn.
        int k = flight.Cells.ToList().FindIndex(c => Poe2Projectiles.Touches(c, 2, (200, 200), Poe2MonsterVolley.PlayerSize));
        Assert.Equal((205, 200), flight.Cells[k]);
        double strike = 0.896 + flight.Times[k];
        Assert.Empty(session.Tick(Math.Floor(strike * 100) / 100 - 0.001));
        Assert.Contains(session.Tick(strike + 0.01), IsPlayerLife);
        Assert.True(session.PlayerLife < 58);
    }

    [Fact]
    public void A_player_who_walks_off_the_line_is_missed()
    {
        var session = InWorld(220);
        session.Tick(0);

        var sent = new List<byte[]>(session.Handle(Convert.FromHexString("00630000BF4C000000"), 0.1));   // walk north
        for (double t = 0.2; t <= 1.3; t += 0.05) sent.AddRange(session.Tick(t));

        Assert.DoesNotContain(sent, IsPlayerLife);
        Assert.Equal(58, session.PlayerLife);
    }

    // A Flesh Larva whose mortar has two additional shells (the Fungus Behemoth's numbers), as monster_skills.py now writes it.
    const string LarvaJson = """
    {"monsters": [
     {"id":"Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1","name":"Flesh Larva","immobile":true,"tags":["ranged"],"skills":[
      {"effect":5610,"id":"HuhuGrubLarvaeMortar","active":"monster_mortar","castMs":1300,"levels":[[1,25641,30911]],"animation":"SpellProjectile","cooldownMs":2500,"stats":{"number_of_additional_projectiles":2},"flags":["is_area_damage","base_is_projectile"],"types":["Spell","Projectile","Area"],"projectile":{"id":"Metadata/Projectiles/HuhuGrubLarvaeMortar","speed":750,"radius":2,"mortar":1000,"useTarget":true,"single":false},"spell":{"be":2.5,"inc":0.0175,"min":0.8,"max":1.2},"role":"move"}]}
    ]}
    """;

    [Fact]
    public void A_mortar_volley_lands_each_shell_at_its_fan_point_after_its_flight_naming_its_clone()
    {
        const string id = "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1";
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 10, MaxAgroRange: 60, AttackEffect: 1195, AttackLevels: [[1, 21391, 26777]]);
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(225, 200, 100, MonsterObjectPoe2.BaseComponents), variety, level,
            Poe2Monsters.AttackOf(variety, level), null);
        m = m with { Kit = Poe2MonsterSkills.Build(Poe2MonsterSkills.Parse(LarvaJson).Find(id), m) };
        var mortar = Assert.Single(m.Kit!.Moves, x => x.Kind == MonsterMoveKind.Mortar);
        Assert.Equal(3, mortar.Shot!.Volley!.Count);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: [m], random: new Random(1)) { MonsterSkillsEnabled = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);

        var sent = new List<(double At, byte[] Message)>();
        for (double t = 0; t <= 4 + 1e-9; t += 0.05) sent.AddRange(session.Tick(t).Select(x => (t, x)));

        var flights = session.LastMonsterVolley;
        Assert.Equal([2, 3, 4], flights.Select(f => (int)f.CloneIndex));
        Assert.Equal((200, 200), flights[1].End);                           // the middle shell at the aimed cell
        Assert.All(flights, f => Assert.True(f.Seconds > 0));
        // Each landing's 0x1cd names its own shell: kind 0x31, the mortar's sequence, the clone 2, 3 or 4 (0x20 then the
        // index after the sequence, byte 18).
        var clones = sent.Where(s => s.Message[0] == 0x01 && s.Message[1] == 0xcd).Select(s => (int)s.Message[18]).Distinct().ToList();
        Assert.Contains(3, clones);
        Assert.True(session.PlayerLife < 5000);
    }

    // The Iron Sharpshooter's spikes and the Iron Thaumaturgist's fireball (monster-skills.json, build 27491293).
    const string SharpshooterId = "Metadata/Monsters/TheCountsEliteGuardCorrupted/Ranged/CorruptedEliteRanger_",
        ThaumaturgistId = "Metadata/Monsters/TheCountsGuardEliteCorruptedMageLessCorrupted/CorruptedEliteGuard";
    const string ContactsJson = """
    {"monsters": [
     {"id":"Metadata/Monsters/TheCountsEliteGuardCorrupted/Ranged/CorruptedEliteRanger_","name":"Iron Sharpshooter","tags":["ranged"],"skills":[
      {"effect":2558,"id":"MPACountsGuardSpike","active":"monster_projectile_weapon","castMs":1000,"levels":[[1,33822,41900]],"types":["Attack","Projectile","Hit","Triggerable","RangedAttack","ProjectilesFromUser"],"animation":"SpellProjectile","cooldownMs":7000,"multiplier":-1500,"stats":{"number_of_additional_projectiles":6},"flags":["base_is_projectile","projectile_uses_contact_position","distribute_projectiles_over_contact_points"],"skillId":1119,"projectile":{"id":"Metadata/Projectiles/CountsGuardRangedSpike","speed":1200,"radius":2,"useTarget":true},"role":"move"}]},
     {"id":"Metadata/Monsters/TheCountsGuardEliteCorruptedMageLessCorrupted/CorruptedEliteGuard","name":"Iron Thaumaturgist","tags":["ranged"],"skills":[
      {"effect":2549,"id":"MPSCorruptedCourtGuardFireball","active":"monster_projectile_spell","castMs":1000,"levels":[[1,33812,41890]],"types":["Spell","Projectile","Hit","Triggerable","ProjectilesFromUser"],"animation":"SpellProjectile","cooldownMs":7000,"flags":["base_is_projectile","projectile_uses_contact_position"],"skillId":1107,"projectile":{"id":"Metadata/Projectiles/CorruptedMageFireBallCountGuard","speed":1600,"radius":2,"useTarget":false},"spell":{"be":3.3,"inc":0.0175,"min":0.8,"max":1.2},"role":"move"}]},
     {"id":"Metadata/Monsters/Mercenary/Infected/InfectedMercenaryCrossbowIncin","name":"Decrepit Mercenary","tags":["ranged"],"skills":[
      {"effect":2458,"id":"MPWInfectedMercenarySnipeIncin","active":"monster_projectile_weapon","castMs":1000,"levels":[[1,33721,41799]],"types":["Attack","Projectile","Hit","Triggerable","RangedAttack","ProjectilesFromUser"],"animation":"SpellProjectile","cooldownMs":6700,"flags":["base_is_projectile","projectile_uses_contact_position","base_deal_no_damage"],"skillId":1124,"projectile":{"id":"Metadata/Projectiles/InfectedMercenarySnipeIncin","speed":3000,"radius":2,"useTarget":true},"role":"move"}]},
     {"id":"Metadata/Monsters/TwigMonsters/DredgeFiendShamanBossCampaignSTANDALONE","name":"Rootdredge","tags":["caster","ranged"],"skills":[
      {"effect":2963,"id":"MMSDredgeFiendShamanBossMortar","active":"monster_projectile_spell","castMs":1000,"levels":[[1,35067,43186]],"types":["Spell","Projectile","Hit","Triggerable","ProjectilesFromUser","AttackInPlace"],"animation":"SpellProjectile","stats":{"projectile_spread_radius":15,"number_of_additional_projectiles":2,"spell_maximum_action_distance_+%":-30},"flags":["base_is_projectile","projectile_uses_contact_position","projectile_uses_contact_direction","action_attack_or_cast_time_uses_animation_length","projectile_ballistic_angle_from_reference_event","distribute_projectiles_over_contact_points"],"skillId":1136,"projectile":{"id":"Metadata/Projectiles/DredgeFiendShamanBossMortar","speed":950,"radius":2,"useTarget":false},"spell":{"be":1.0,"inc":0.0,"min":0.8,"max":1.2},"cooldownMs":7000,"role":"move"}]},
     {"id":"Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierBow","name":"Ancient Ezomyte","tags":["ranged"],"skills":[
      {"effect":2641,"id":"MPWMonsterLightningArrow","active":"monster_projectile_weapon","castMs":1000,"levels":[[1,33905,41983]],"types":["Attack","Projectile","Hit","Triggerable","RangedAttack","ProjectilesFromUser"],"animation":"SpellProjectile","cooldownMs":7000,"flags":["base_is_projectile","projectile_uses_contact_position","base_deal_no_damage"],"skillId":1145,"projectile":{"id":"Metadata/Projectiles/MonsterLightningArrowMock","speed":1800,"radius":2,"useTarget":false},"role":"move","parts":["GSMonsterLightningArrow"]},
      {"effect":4449,"id":"GSMonsterLightningArrow","active":"geometry_attack","castMs":1000,"levels":[[1,36830,44978]],"types":["Attack","Hit","Triggerable"],"multiplier":3000,"flags":["is_area_damage","base_is_projectile"],"role":"part"}]}
    ]}
    """;

    // Runs the monster's one move with its clip (contacts in ms) and gives each release's time (the tick it came in) and
    // its clones, and the clones the hits on the player named.
    static (List<(double At, int[] Clones)> Releases, List<int> Hits) Fire(string id, string clip, int length, int[] contacts)
    {
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 10, MaxAgroRange: 60, AttackEffect: 1195, AttackLevels: [[1, 21391, 26777]]);
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(220, 200, 100, MonsterObjectPoe2.BaseComponents), variety, level,
            Poe2Monsters.AttackOf(variety, level), null);
        m = m with { Kit = Poe2MonsterSkills.Build(Poe2MonsterSkills.Parse(ContactsJson).Find(id), m) };
        var clips = new Poe2AnimationClips(
            new Dictionary<string, Poe2AnimationClips.Variety>
            {
                [id] = new(["m.ao"], false, true, new Dictionary<string, Poe2AnimationClips.Key>
                {
                    ["SpellProjectile"] = new([new Poe2AnimationClips.Entry(clip)]),
                }),
            },
            new Dictionary<string, Poe2AnimationClips.Rig>
            {
                ["m.ao"] = new(null, new() { [clip] = new(length, new() { ["contact"] = contacts }) }),
            }, []);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: [m], random: new Random(1)) { MonsterSkillsEnabled = true, AnimationClips = clips };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var releases = new List<(double, int[])>();
        var hits = new List<int>();
        double now = 0;
        session.MonsterVolleyReleased = (_, flights) => releases.Add((now, [.. flights.Select(f => (int)f.CloneIndex)]));
        for (int n = 0; n <= 600; n++)
        {
            now = n / 100.0;
            foreach (byte[] x in session.Tick(now))
                if (x[0] == 0x01 && x[1] == 0xcd) hits.Add(x[18]);
        }
        return (releases, hits);
    }

    [Fact]
    public void Projectiles_distributed_over_the_contacts_leave_one_share_at_each()
    {
        int[] contacts = [1122, 1613, 2074, 2397, 2655, 2923, 3072];           // barrage_01

        var (releases, hits) = Fire(SharpshooterId, "barrage_01", 4000, contacts);

        // Seven spikes, one at each contact, the action's clones counted on over them.
        Assert.Equal([[2], [3], [4], [5], [6], [7], [8]], releases.Select(r => r.Clones));
        Assert.All(releases.Zip(contacts), x => Assert.InRange(x.First.At - releases[0].At, (x.Second - 1122) / 1000.0 - 0.011, (x.Second - 1122) / 1000.0 + 0.011));
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], hits);
    }

    // Rootdredge's spell_projectile_01 has five contacts at one moment: each is a release of its own (0x141cf5650 to 0x141d07710, which
    // begins a new hit list at 0x141d078e7), so his three shells may each hit.
    [Fact]
    public void Contacts_of_one_moment_are_releases_of_their_own()
    {
        var (releases, hits) = Fire("Metadata/Monsters/TwigMonsters/DredgeFiendShamanBossCampaignSTANDALONE", "spell_projectile_01", 1900, [1178, 1178, 1178, 1178, 1178]);

        Assert.Equal([[2], [3], [4], [], []], releases.Select(r => r.Clones));
        Assert.Single(releases.Select(r => r.At).Distinct());
        Assert.Equal([2, 3, 4], hits.Order());
    }

    [Fact]
    public void Without_the_distribution_every_contact_releases_the_whole_volley()
    {
        var (releases, hits) = Fire(ThaumaturgistId, "attack_02", 1666, [494, 918]);

        Assert.Equal([[2], [3]], releases.Select(r => r.Clones));
        Assert.InRange(releases[1].At - releases[0].At, 0.41, 0.44);
        Assert.Equal([2, 3], hits);
    }

    [Fact]
    public void A_projectile_whose_skill_deals_no_damage_hits_nobody()
    {
        var (releases, hits) = Fire("Metadata/Monsters/Mercenary/Infected/InfectedMercenaryCrossbowIncin", "snipe_01", 2000, [900]);

        Assert.Equal([[2]], releases.Select(r => r.Clones));                    // it flies
        Assert.Empty(hits);                                                     // base_deal_no_damage
    }

    [Fact]
    public void Its_explosions_part_still_deals_that_parts_damage()
    {
        var (_, hits) = Fire("Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierBow", "attack_bow_01", 2000, [900]);
        Assert.Equal([2], hits);
    }

    [Fact]
    public void The_share_of_a_contact_is_the_clients()
    {
        Poe2MonsterVolley Of(int more, params string[] flags) => Poe2MonsterVolley.Of(
            new Dictionary<string, int> { ["number_of_additional_projectiles"] = more }, ["base_is_projectile", .. flags], ["Spell", "Projectile"], 1000, 2, true)!;
        int[] Shares(Poe2MonsterVolley v, int contacts)
        {
            var shares = new int[contacts];
            for (int c = 0, fired = 0; c < contacts; fired += shares[c++]) shares[c] = v.CountAt(contacts, fired);
            return shares;
        }
        var shared = Of(12, "distribute_projectiles_over_contact_points");
        Assert.Equal([13], Shares(shared, 1));
        Assert.Equal([5, 4, 4], Shares(shared, 3));                             // 13 = 3 x 4 + 1
        Assert.Equal([13, 13], Shares(Of(12), 2));
        // number_of_projectiles_override is read before the share.
        var over = Poe2MonsterVolley.Of(new Dictionary<string, int> { ["number_of_projectiles_override"] = 4 },
            ["base_is_projectile", "distribute_projectiles_over_contact_points"], ["Spell", "Projectile"], 1000, 2, true)!;
        Assert.Equal([4, 4], Shares(over, 2));
    }
}
