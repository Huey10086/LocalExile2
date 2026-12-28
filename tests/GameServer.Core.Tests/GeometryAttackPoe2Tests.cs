using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// GeometryAttack and GeometrySpell (PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape";
/// Steam build 26744644): a geometry skill's record carries its stat set and skill_behaviour_variation (the client's
/// Geometry action finds its row by it, 0x141999054), and the server hits in the shape the client collects its targets in
/// (Poe2GeometryAttack: 0x14199ead0 places it, 0x14199c890 collects).
/// </summary>
[Collection(SharedState.Name)]
public class GeometryAttackPoe2Tests : SharedState
{
    // Client stat keys (Stats.datc64 row + 1), as the client's code passes them.
    static uint SkillBehaviourVariation => Poe2Build.Is101 ? 0x16e8u : Poe2Build.Is100 ? 0x16e7u : 0x1733u;
    static uint GeometryAttackArcAngle => Poe2Build.Is101 ? 0x1915u : Poe2Build.Is100 ? 0x1914u : 0x1962u;
    static uint TotalAreaRadius => Poe2Build.Is101 ? 0x1408u : Poe2Build.Is100 ? 0x1407u : 0x1450u;
    static uint TotalArea => Poe2Build.Is101 ? 0x14d0u : Poe2Build.Is100 ? 0x14cfu : 0x151au;
    static uint IsAreaDamage => Poe2Build.Is100 ? 0x25fu : 0x260u;
    const int Player = 3;                                // Character.ot object_targeting_size

    static Dictionary<uint, int> AsMap(IReadOnlyList<(uint Key, int Value)>? stats) =>
        (stats ?? []).ToDictionary(s => s.Key, s => s.Value);

    // Rows as geometry_attacks.py prints them.
    static GeometryAttackData Circle(int radius, int origin = 2) => new(1945, Shape: 1, Origin: origin, From: 13, To: 13, Ahead: 0,
        Radius: radius, Width: 0, Arc: 0, AreaScales: true, LengthScales: true, SizeScales: false);

    // BitterGuySwipe (row 983): a 180° sector of 26 cells from the caster towards its target, swept round its arc in
    // 200 ms by 50 ms steps.
    static readonly GeometryAttackData Swipe = new(983, Shape: 2, Origin: 2, From: 2, To: 3, Ahead: 3, Radius: 26, Width: 0, Arc: 180,
        AreaScales: true, LengthScales: true, SizeScales: false, ExpandMs: 200, StepMs: 50, Sweep: 3);

    // CrowbellBellSlamTriggerGA1 (row 10011's shape): a 103-cell rectangle 35 wide, growing over 800 ms by 100 ms steps.
    static readonly GeometryAttackData Wave = new(437, Shape: 3, Origin: 2, From: 2, To: 4, Ahead: 0, Radius: 103, Width: 35, Arc: 0,
        AreaScales: true, LengthScales: true, SizeScales: false, ExpandMs: 800, StepMs: 100, Sweep: 1);

    [Fact]
    public void Stat_keys_are_the_ones_the_clients_geometry_code_passes()
    {
        var keys = Poe2SkillStatKeys.ByName;
        Assert.Equal(SkillBehaviourVariation, keys["skill_behaviour_variation"]);
        Assert.Equal(GeometryAttackArcAngle, keys["geometry_attack_arc_angle"]);
        Assert.Equal(TotalAreaRadius, keys["total_skill_area_of_effect_radius_+%_including_final"]);
        Assert.Equal(TotalArea, keys["total_skill_area_of_effect_+%_including_final"]);
        Assert.Equal(Poe2Build.Is101 ? 0x1548u : Poe2Build.Is100 ? 0x1547u : 0x1592u, keys["active_skill_area_of_effect_radius_+%_final"]);
        Assert.Equal(Poe2Build.Is101 ? 0x14cfu : Poe2Build.Is100 ? 0x14ceu : 0x1519u, keys["skill_area_of_effect_+%_final"]);
        Assert.Equal(0x1a9u, keys["base_skill_area_of_effect_+%"]);                  // 0x1422e67c1
        Assert.Equal(Poe2Build.Is101 ? 0x24c8u : Poe2Build.Is100 ? 0x24c7u : 0x2573u, keys["blight_tower_skill_area_of_effect_radius_+%_final"]);
    }

    [Fact]
    public void A_geometry_record_names_its_row_and_carries_its_stat_set()
    {
        var stats = AsMap(Poe2SkillRecordStats.For("geometry_spell", new Dictionary<string, int> { ["active_skill_shock_chance_+%_final"] = 100 },
            ["is_area_damage"], skillId: 10524));
        Assert.Equal(10524, stats[SkillBehaviourVariation]);       // was absent: every slam drew the row whose Id is 0
        Assert.False(stats.ContainsKey(IsAreaDamage));             // the stat set stays off a non-shot record
        Assert.False(stats.ContainsKey(TotalAreaRadius));          // no area modifier: (100 + 0) / 100
        // The arc stat the class reads goes on; the keys in order.
        var arc = Poe2SkillRecordStats.For("geometry_attack", new Dictionary<string, int> { ["geometry_attack_arc_angle"] = 30 }, null, skillId: 10466);
        Assert.Equal([(SkillBehaviourVariation, 10466), (GeometryAttackArcAngle, 30)], arc);
        // A GeometryTrigger and a GeometryProjectiles kind find their rows the same way.
        Assert.Equal(1066, AsMap(Poe2SkillRecordStats.For("geometry_trigger", null, null, skillId: 1066))[SkillBehaviourVariation]);
        Assert.Equal(1009, AsMap(Poe2SkillRecordStats.For("geometry_projectiles_spell", null, ["base_is_projectile"], skillId: 1009))[SkillBehaviourVariation]);
    }

    // The Burdened Wretch's slam, row 988: 68 cells long, 11 wide. Without the two stats the client draws it as long as the way from the
    // action's start to its aim: filmed at (650, 1652) to (663, 1646), sqrt(13 x 13 + 6 x 6) = 14.3 cells. "Of Giants", 100 % more area:
    // isqrt(200 x 100) = 141, so 41 % more radius; the sizes stay the row's and the client multiplies, 68 x 1.41 = 95.
    [Fact]
    public void A_geometry_record_carries_its_shapes_length_and_width()
    {
        var keys = Poe2SkillStatKeys.ByName;
        uint length = keys["active_skill_base_area_of_effect_radius"], width = keys["active_skill_base_secondary_area_of_effect_radius"];
        var slam = new GeometryAttackData(988, 3, 3, 2, 6, 100, 68, 11, 0, true, true, false, 0, [0, 0], 560, 66, false, false, 1);
        IReadOnlyList<(uint Key, int Value)> Record(GeometryAttackData? shape) => Poe2SkillRecordStats.For("geometry_attack", null, ["is_area_damage"], skillId: 10012, shape: shape);
        bool was = Poe2SkillRecordStats.GeometrySizes;
        try
        {
            Poe2SkillRecordStats.GeometrySizes = false;
            Assert.Equal([(SkillBehaviourVariation, 10012)], Record(slam));
            Poe2SkillRecordStats.GeometrySizes = true;
            Assert.Equal([(SkillBehaviourVariation, 10012), (length, 68), (width, 11)], Record(slam));
            Assert.Equal([(SkillBehaviourVariation, 10012), (length, 68)], Record(slam with { Width = 0 }));   // a circle has no width
            Assert.Equal([(SkillBehaviourVariation, 10012), (width, 11)], Record(slam with { Radius = 0 }));   // as long as the way to its aim
            var giant = AsMap(Poe2SkillRecordStats.WithMonsterModifiers(Record(slam), projectiles: 0, area: 100)!);
            Assert.Equal((41, 68, 11), (giant[TotalAreaRadius], giant[length], giant[width]));
        }
        finally { Poe2SkillRecordStats.GeometrySizes = was; }
    }

    [Fact]
    public void The_geometry_switch_sends_nothing_and_leaves_the_projectiles()
    {
        bool was = Poe2SkillRecordStats.GeometryEnabled, variations = Poe2SkillRecordStats.VariationStats;
        var area = new Dictionary<string, int> { ["active_skill_area_of_effect_radius_+%_final"] = 20 };
        try
        {
            Poe2SkillRecordStats.GeometryEnabled = false;
            // The row stays with the variation stats (Game_POE2_SKILL_VARIATION_STATS); the area factor goes.
            Assert.Equal([(SkillBehaviourVariation, 10006)], Poe2SkillRecordStats.For("geometry_attack", area, ["is_area_damage"], skillId: 10006));
            Poe2SkillRecordStats.VariationStats = false;
            Assert.Empty(Poe2SkillRecordStats.For("geometry_attack", area, ["is_area_damage"], skillId: 10006));
            Assert.Contains(Poe2SkillRecordStats.For("monster_projectile_spell", null, ["base_is_projectile"], skillId: 0),
                s => s.Key == Poe2SkillStatKeys.ByName["skill_fires_projectiles"]);
        }
        finally { (Poe2SkillRecordStats.GeometryEnabled, Poe2SkillRecordStats.VariationStats) = (was, variations); }
    }

    [Fact]
    public void The_area_factor_follows_the_clients_calculators()
    {
        static Dictionary<string, int> S(params (string, int)[] s) => s.ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(0, Poe2SkillRecordStats.TotalAreaRadiusPercent(null, null));
        // active_skill_area_of_effect_radius_+%_final is a final radius multiplier: isqrt(100 × 100) × 1.2 − 100.
        Assert.Equal(20, Poe2SkillRecordStats.TotalAreaRadiusPercent(S(("active_skill_area_of_effect_radius_+%_final", 20)), null));
        Assert.Equal(-25, Poe2SkillRecordStats.TotalAreaRadiusPercent(S(("active_skill_area_of_effect_radius_+%_final", -25)), null));
        // An area +% goes through the square root: 44 % more area is 20 % more radius, 50 % is isqrt(15000) = 122.
        Assert.Equal(44, Poe2SkillRecordStats.TotalAreaPercent(S(("base_skill_area_of_effect_+%", 44)), null));
        Assert.Equal(20, Poe2SkillRecordStats.TotalAreaRadiusPercent(S(("base_skill_area_of_effect_+%", 44)), null));
        Assert.Equal(22, Poe2SkillRecordStats.TotalAreaRadiusPercent(S(("base_skill_area_of_effect_+%", 50)), null));
        // Both: 122 × 0.8 − 100 = −2.4, rounded away from zero.
        Assert.Equal(-2, Poe2SkillRecordStats.TotalAreaRadiusPercent(S(("base_skill_area_of_effect_+%", 50), ("active_skill_area_of_effect_radius_+%_final", -20)), null));
        var stats = AsMap(Poe2SkillRecordStats.For("geometry_spell", S(("active_skill_area_of_effect_radius_+%_final", 20)), null, skillId: 1));
        Assert.Equal(20, stats[TotalAreaRadius]);
    }

    [Fact]
    public void A_circle_takes_the_player_within_its_radius_plus_the_players_targeting_size()
    {
        var cast = Poe2GeometryAttack.Place(Circle(15), caster: (100, 100), target: (130, 100), facing: (30, 0))!;
        Assert.Equal((100, 100), cast.Centre);                      // origin 2: the caster, not the target
        Assert.True(Poe2GeometryAttack.Contains(cast, (118, 100), Player));   // 18² ≤ (15 + 3)²
        Assert.False(Poe2GeometryAttack.Contains(cast, (119, 100), Player));
        Assert.True(Poe2GeometryAttack.Contains(cast, (112, 112), Player));   // 288 ≤ 324
        // The area factor scales a +0x45 radius (truncated: 15 × 1.2 = 18).
        var bigger = Poe2GeometryAttack.Place(Circle(15), (100, 100), (130, 100), (30, 0), areaFactor: 1.2)!;
        Assert.True(Poe2GeometryAttack.Contains(bigger, (121, 100), Player));
        Assert.False(Poe2GeometryAttack.Contains(bigger, (122, 100), Player));
        // Origin 4: the action's target location.
        Assert.Equal((130, 100), Poe2GeometryAttack.Place(Circle(15, origin: 4), (100, 100), (130, 100), (30, 0))!.Centre);
        // One step, at the contact.
        Assert.Equal([(0.0, ((double, double)?)null)], Poe2GeometryAttack.Steps(cast));
    }

    [Fact]
    public void A_shape_waits_after_the_contact_and_grows_in_steps_of_33_ms_when_its_row_names_none()
    {
        List<double> At(GeometryAttackData g, double speed = 1) =>
            [.. Poe2GeometryAttack.Steps(Poe2GeometryAttack.Place(g, (100, 100), (130, 100), (30, 0))!, speed).Select(s => Math.Round(s.Seconds, 6))];
        Assert.Equal([1.5], At(Circle(15) with { DelayMs = 1500 }));                                    // Lumerius' donuts
        Assert.Equal([1.066, 1.099, 1.132], At(Circle(15) with { DelayMs = 1033, ExpandMs = 99, StepMs = 33 }));
        Assert.Equal([0.033, 0.066, 0.099, 0.1], At(Circle(15) with { ExpandMs = 100 }));               // no step in the row
        Assert.Equal([1.8], At(Circle(15) with { ExpandMs = 1800, StepMs = 1800 }));                    // one step: at its end
        Assert.Equal([0.0], At(Circle(15) with { ExpandMs = 10, DelayMs = 10 }));                       // at most 10 ms is none
        Assert.Equal([0.5], At(Circle(15) with { DelayMs = 1000, FollowsSpeed = true }, speed: 2));
        Assert.Equal([1.0], At(Circle(15) with { DelayMs = 1000 }, speed: 2));
    }

    [Fact]
    public void A_sector_takes_what_lies_within_its_arc_and_sweeps_round_it()
    {
        var cast = Poe2GeometryAttack.Place(Swipe, caster: (100, 100), target: (100, 120), facing: (0, 20))!;
        Assert.Equal(Math.PI, cast.Arc, 5);
        Assert.True(Poe2GeometryAttack.Contains(cast, (100, 128), Player));    // ahead, 28 ≤ 26 + 3
        Assert.True(Poe2GeometryAttack.Contains(cast, (120, 101), Player));    // beside, just ahead
        Assert.False(Poe2GeometryAttack.Contains(cast, (100, 90), Player));    // behind
        Assert.False(Poe2GeometryAttack.Contains(cast, (100, 130), Player));   // too far
        // Four bands of 50 ms; the first covers the quarter of the arc at −90°…−45° of the direction, the last +45°…+90°.
        var steps = Poe2GeometryAttack.Steps(cast).ToList();
        Assert.Equal([0.05, 0.1, 0.15, 0.2], steps.Select(s => Math.Round(s.Seconds, 9)));
        var right = (100 + 20, 100 + 8);   // 68° to one side of the direction (0, 1)
        var left = (100 - 20, 100 + 8);
        int Band((int, int) p) => steps.FindIndex(s => Poe2GeometryAttack.Contains(cast, p, Player, s.Band));
        Assert.NotEqual(Band(right), Band(left));
        Assert.Contains(Band(right), new[] { 0, 3 });
        Assert.Equal(3 - Band(right), Band(left));
        // Sweep 4 goes round the other way.
        var other = Poe2GeometryAttack.Place(Swipe with { Sweep = 4 }, (100, 100), (100, 120), (0, 20))!;
        var otherSteps = Poe2GeometryAttack.Steps(other).ToList();
        Assert.Equal(3 - Band(right), otherSteps.FindIndex(s => Poe2GeometryAttack.Contains(other, right, Player, s.Band)));
    }

    [Fact]
    public void A_rectangle_runs_from_the_caster_towards_its_target_and_grows_along_it()
    {
        var cast = Poe2GeometryAttack.Place(Wave, caster: (100, 100), target: (100, 140), facing: (0, 40))!;
        Assert.True(Poe2GeometryAttack.Contains(cast, (100, 150), Player));    // 50 cells ahead
        Assert.True(Poe2GeometryAttack.Contains(cast, (118, 150), Player));    // 17.5 + ½ beside, the body overlapping
        Assert.False(Poe2GeometryAttack.Contains(cast, (122, 150), Player));
        Assert.False(Poe2GeometryAttack.Contains(cast, (100, 95), Player));    // behind
        Assert.False(Poe2GeometryAttack.Contains(cast, (100, 208), Player));   // past 103 + ½ + 3
        // The 800 ms expansion in eight 100 ms steps: 50 cells ahead is in the band [0.375, 0.5], taken at 0.4 s.
        var steps = Poe2GeometryAttack.Steps(cast);
        Assert.Equal(8, steps.Count);
        var at = steps.First(s => Poe2GeometryAttack.Contains(cast, (100, 150), Player, s.Band));
        Assert.Equal(0.4, at.Seconds, 9);
    }

    [Fact]
    public void A_ring_spares_what_is_inside_its_inner_radius()
    {
        var ring = new GeometryAttackData(1, Shape: 4, Origin: 2, From: 13, To: 13, Ahead: 0, Radius: 30, Width: 15, Arc: 0,
            AreaScales: true, LengthScales: true, SizeScales: false);
        var cast = Poe2GeometryAttack.Place(ring, (100, 100), (120, 100), (20, 0))!;
        Assert.False(Poe2GeometryAttack.Contains(cast, (111, 100), Player));   // 11 < 15 − 3
        Assert.True(Poe2GeometryAttack.Contains(cast, (112, 100), Player));
        Assert.True(Poe2GeometryAttack.Contains(cast, (133, 100), Player));
        Assert.False(Poe2GeometryAttack.Contains(cast, (134, 100), Player));
    }

    [Fact]
    public void The_actor_scale_and_an_offset_move_the_shape()
    {
        var scaled = Circle(10) with { SizeScales = true };
        Assert.True(Poe2GeometryAttack.Contains(Poe2GeometryAttack.Place(scaled, (0, 0), (10, 0), (10, 0), actorScale: 1.5)!, (18, 0), Player));
        Assert.False(Poe2GeometryAttack.Contains(Poe2GeometryAttack.Place(scaled, (0, 0), (10, 0), (10, 0))!, (18, 0), Player));
        // +0xf8 / +0xfc turned by the facing's angle a: (cos a·f8 − sin a·fc, cos a·fc + sin a·f8), 0x141c34b52 of build
        // 27491293, whose facing vector is (sin a, −cos a), 0x14018cc10. So −fc is ahead of the caster and f8 beside it.
        var offset = Circle(5) with { Offset = [10, 0] };
        Assert.Equal((0, 10), Poe2GeometryAttack.Place(offset, (0, 0), (30, 0), (30, 0))!.Centre);
        Assert.Equal((-10, 0), Poe2GeometryAttack.Place(offset, (0, 0), (0, 30), (0, 30))!.Centre);
        var ahead = Circle(5) with { Offset = [0, -20] };
        Assert.Equal((20, 0), Poe2GeometryAttack.Place(ahead, (0, 0), (30, 0), (30, 0))!.Centre);
        Assert.Equal((0, 20), Poe2GeometryAttack.Place(ahead, (0, 0), (0, 30), (0, 30))!.Centre);
        // Point 6: the caster plus its facing × +0x41 cells.
        Assert.Equal((0, 9), Poe2GeometryAttack.Place(Circle(5, origin: 6) with { Ahead = 9 }, (0, 0), (0, 30), (0, 30))!.Centre);
    }

    // The Volatile Scarab's explosion (monster-skills.json, build 26744644): GeometryAttack row 1945, a 15-cell circle
    // round the scarab (origin 2).
    const string ScarabJson = """
    {"monsters": [
     {"id":"Metadata/Monsters/EtchedBeetles/MediumEtchedBeetleSummon","name":"Volatile Scarab","tags":["melee"],"skills":[
      {"effect":3804,"id":"GSVolatileScarabExplode","active":"geometry_spell","castMs":1000,"levels":[[1,23836,29301]],"animation":"GroundSlam","flags":["is_area_damage","action_attack_or_cast_time_uses_animation_length"],"skillId":11007,"spell":{"be":1.0,"inc":0.0,"min":0.5,"max":1.5},
       "geometry":{"row":1945,"shape":1,"origin":2,"from":13,"to":13,"ahead":0,"radius":15,"width":0,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"expandIsSpeed":false,"followsSpeed":false,"sweep":1},"role":"move"}]}
    ]}
    """;

    static readonly Poe2MonsterSkills ScarabTable = Poe2MonsterSkills.Parse(ScarabJson);
    static readonly Poe2Monsters.LevelStats Level10 = new(10, 100, 10, 10, 10, 10, 10);
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static Poe2Monster Scarab(int x)
    {
        const string id = "Metadata/Monsters/EtchedBeetles/MediumEtchedBeetleSummon";
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 0, MaxAgroRange: 60, AttackEffect: 1195, AttackLevels: [[1, 21391, 26777]]);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents), variety, Level10,
            Poe2Monsters.AttackOf(variety, Level10));
        return m with { Kit = Poe2MonsterSkills.Build(ScarabTable.Find(id), m) };
    }

    [Fact]
    public void The_kit_move_carries_the_rows_shape_and_radius()
    {
        var move = Assert.Single(Scarab(215).Kit!.Moves);
        Assert.Equal(MonsterMoveKind.Area, move.Kind);
        Assert.Equal(1945, move.Geometry!.Data.Row);
        Assert.Equal(15, move.RadiusCells, 9);                     // was 11: the default 12 area units
        var record = Assert.Single(Scarab(215).Kit!.Records);
        Assert.Equal(11007, AsMap(record.RecordStats)[SkillBehaviourVariation]);
    }

    [Fact]
    public void The_scarab_explodes_round_itself_not_round_the_player()
    {
        int Hurt(int x)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [Scarab(x)], random: new Random(1))
            { MonsterSkillsEnabled = true };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            for (double t = 0; t <= 3 + 1e-9; t += 0.05) session.Tick(t);
            return 50000 - session.PlayerLife;
        }
        Assert.True(Hurt(212) > 0);                                // 12 cells: inside 15 + 3
        Assert.Equal(0, Hurt(225));                                // 25 cells: the old circle at the player hit here
    }

    // A boss with BitterGuySlam's skill (bosses.json, build 26744644: row 10006, a 16-cell circle round the boss, origin 2).
    const string BossJson = """
        {"bosses": [
         {"id":"Metadata/Monsters/BitterGuy/BitterGuyBoss","row":7,"name":"Test","areas":[{"area":"G1_1","level":2}],"killFlag":null,"bar":true,
          "lifeMultiplier":100,"damageMultiplier":100,"skills":[
           {"effect":100,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,500,600]]},
           {"effect":101,"id":"BitterGuySlam","active":"geometry_attack","castMs":1000,"levels":[[1,510,610]],"flags":["is_area_damage"],"skillId":10006,
            "geometry":{"row":905,"shape":1,"origin":2,"from":13,"to":13,"ahead":0,"radius":16,"width":0,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"expandIsSpeed":false,"followsSpeed":false,"sweep":1}}]}
        ]}
        """;

    static int BossSlamHurt(int bossX, List<string>? told = null)
    {
        const string id = "Metadata/Monsters/BitterGuy/BitterGuyBoss";
        var table = Poe2Bosses.Parse(BossJson);
        var level = new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0);
        var variety = new Poe2Monsters.Variety(id, 7, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: 6,
            MovementSpeed: 0, MaxAgroRange: 60, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(variety, level);
        var boss = new Poe2Monster(id, 7, 2, new MonsterObjectPoe2(bossX, 200, 1000, variety.Components, Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 2, attack)),
            variety, level, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [boss], random: new Random(1)) { BossTable = table };
        if (told is not null) session.MonsterTrace = told.Add;
        // The script's circle: 5 cells round the target. The skill's own shape decides.
        var slam = BossMovePoe2.Circle("BitterGuySlam", radiusCells: 5, delaySeconds: 0.5, cooldown: 10, maxCells: 60);
        session.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [slam] }] });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        // (From where he uses it is not asked here: a boss that never walks begins one only within his hand's reach.)
        bool was = Poe2GeometryAttack.StartDistance;
        Poe2GeometryAttack.StartDistance = false;
        try { for (double t = 0; t <= 1.5 + 1e-9; t += 0.05) session.Tick(t); }
        finally { Poe2GeometryAttack.StartDistance = was; }
        return 5000 - session.PlayerLife;
    }

    [Theory]
    [InlineData(215, "her=200,200 inside=1 result=hit")]
    [InlineData(225, "her=200,200 inside=0 result=out")]
    public void The_lab_is_told_of_a_boss_shape_whether_it_takes_the_player_or_not(int bossX, string result)
    {
        var told = new List<string>();
        BossSlamHurt(bossX, told);
        var line = told.First(l => l.StartsWith("blow ", StringComparison.Ordinal));
        Assert.Contains($" BitterGuySlam seq=", line);
        Assert.Contains($" kind=shape at={bossX},200 shape=circle r=16 ", line);
        Assert.EndsWith(result, line);
    }

    [Fact]
    public void A_boss_geometry_move_hits_in_its_rows_shape_whatever_its_scripts_radius()
    {
        Assert.True(BossSlamHurt(215) > 0);                        // 15 cells from the boss: inside 16 + 3
        Assert.Equal(0, BossSlamHurt(225));                        // 25 cells: the script's circle at the player hit here
        bool was = Poe2GeometryAttack.HitsEnabled;
        try
        {
            Poe2GeometryAttack.HitsEnabled = false;                // the switch: the script's circle again
            Assert.True(BossSlamHurt(225) > 0);
        }
        finally { Poe2GeometryAttack.HitsEnabled = was; }
    }

    [Fact]
    public void Every_geometry_skill_of_the_data_gets_its_stats_and_shape()
    {
        // POE2_TEST_DATA: another directory with the two files (a generator's output before it replaces data/poe2's).
        string dir = Environment.GetEnvironmentVariable("POE2_TEST_DATA") is { Length: > 0 } other ? other : Path.Combine(RepoRoot(), "data", "poe2");
        var kits = Poe2MonsterSkills.Load(Path.Combine(dir, "monster-skills.json"));
        var bosses = Poe2Bosses.Load(Path.Combine(dir, "bosses.json"));
        var skills = kits.All.SelectMany(e => e.Skills).Select(s => (s.Id, s.Active, s.Stats, s.Flags, s.SkillId, Shape: s.Geometry, s.GeometryShape))
            .Concat(bosses.All.SelectMany(b => b.Skills).Select(s => (s.Id, s.Active, s.Stats, s.Flags, s.SkillId, Shape: s.Geometry, s.GeometryShape)))
            .Where(s => Poe2SkillRecordStats.GeometryKinds.Contains(s.Active)).ToList();
        if (skills.Count == 0) return;                             // data/ not generated on this machine
        // Written with geometry_attacks.py: every Geometry-class skill has its row, and every row but shape 5 is tested.
        bool regenerated = skills.Any(s => s.Shape is not null);
        foreach (var s in skills)
        {
            var stats = AsMap(Poe2SkillRecordStats.For(s.Active, s.Stats, s.Flags, s.SkillId));
            if (s.SkillId != 0) Assert.Equal(s.SkillId, stats[SkillBehaviourVariation]);
            foreach (string name in (s.Stats?.Keys ?? []).Concat(s.Flags ?? []))
                Assert.True(Poe2SkillStatKeys.ByName.ContainsKey(name), $"{s.Id}: {name} has no key (rerun scripts/re/poe2/skill_stat_keys.py)");
            if (!regenerated || s.Active is not ("geometry_attack" or "geometry_spell" or "geometry_spell_channelled" or "geometry_attack_channelled"))
                continue;
            Assert.True(s.Shape is not null, $"{s.Id}: no geometry (rerun bosses.py / monster_skills.py)");
            if (s.Shape!.Shape != 5) Assert.True(s.GeometryShape is not null, $"{s.Id}: row {s.Shape.Row} not supported");
        }
    }

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GameServer.slnx"))) return d.FullName;
        return Directory.GetCurrentDirectory();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_ring_takes_a_body_by_its_nearest_edge(int body)
    {
        var ring = new GeometryAttackData(1, Shape: 4, Origin: 2, From: 13, To: 13, Ahead: 0, Radius: 30, Width: 15, Arc: 0,
            AreaScales: true, LengthScales: true, SizeScales: false);
        var cast = Poe2GeometryAttack.Place(ring, (100, 100), (120, 100), (20, 0))!;
        for (int from = 0; from < 45; from++)
            Assert.Equal((from, from >= 15 - body && from <= 30 + body), (from, Poe2GeometryAttack.Contains(cast, (100 + from, 100), body)));
    }

    [Fact]
    public void A_narrow_sector_is_the_same_on_both_sides_of_its_axis_in_every_direction()
    {
        var narrow = Swipe with { Arc = 40 };
        (int X, int Y)[] ways = [(1, 0), (0, 1), (-1, 0), (0, -1)];
        bool[,] first = new bool[61, 61];
        for (int w = 0; w < 4; w++)
        {
            var (fx, fy) = ways[w];
            var cast = Poe2GeometryAttack.Place(narrow, (500, 500), (500 + 20 * fx, 500 + 20 * fy), (20 * fx, 20 * fy))!;
            for (int along = -30; along <= 30; along++)
                for (int side = -30; side <= 30; side++)
                {
                    bool In(int a, int b) => Poe2GeometryAttack.Contains(cast, (500 + a * fx - b * fy, 500 + a * fy + b * fx), 0);
                    bool hit = In(along, side);
                    if (w == 0) first[along + 30, side + 30] = hit;
                    Assert.Equal((w, along, side, first[along + 30, side + 30]), (w, along, side, hit));
                    if (Math.Abs(along * Math.Tan(20 * Math.PI / 180) - Math.Abs(side)) > 0.75) Assert.Equal((along, side, hit), (along, side, In(along, -side)));
                    if (along < -3) Assert.False(hit);
                }
        }
        Assert.True(first[50, 30] && first[50, 35] && first[50, 25] && !first[50, 45] && !first[50, 15]);
    }

    [Fact]
    public void A_diagonal_rectangle_ends_square_and_a_longer_one_is_no_wider()
    {
        // Along (3, 4) / 5: 50 cells long, 10 wide, for a body of no size.
        foreach (int length in new[] { 50, 90 })
        {
            var cast = Poe2GeometryAttack.Place(Wave with { Radius = length, Width = 10 }, (300, 300), (330, 340), (30, 40))!;
            int inside = 0;
            for (int x = 180; x <= 420; x++)
                for (int y = 180; y <= 420; y++)
                {
                    double along = ((x - 300) * 3 + (y - 300) * 4) / 5.0, side = Math.Abs((y - 300) * 3 - (x - 300) * 4) / 5.0;
                    bool hit = Poe2GeometryAttack.Contains(cast, (x, y), 0);
                    if (along is > 1.5 && along < length - 1.5 && side < 3.5) { inside++; Assert.True(hit, $"{length}: ({x}, {y}) along {along} side {side}"); }
                    if (along < -1.5 || along > length + 1.5 || side > 6.5) Assert.False(hit, $"{length}: ({x}, {y}) along {along} side {side}");
                }
            Assert.True(inside > 6 * (length - 5));
        }
    }

    [Fact]
    public void An_actors_scale_widens_the_shape_and_leaves_its_offset()
    {
        foreach (bool scales in new[] { false, true })
            foreach (int scale in new[] { 1, 2 })
                foreach (int way in new[] { 1, -1 })
                {
                    var c = Poe2GeometryAttack.Place(Circle(10) with { Offset = [10, -20], SizeScales = scales }, (100, 100), (100 + 30 * way, 100), (30 * way, 0), actorScale: scale)!;
                    Assert.Equal((100 + 20 * way, 100 + 10 * way), c.Centre);         // 20 ahead and 10 aside, turned with the facing
                    Assert.Equal(scales ? 10 * scale : 10, c.Radius);
                }
    }
}
