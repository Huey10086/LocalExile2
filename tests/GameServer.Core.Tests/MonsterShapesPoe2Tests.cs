using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Where a regular monster's shaped attack strikes (PORTING-POE2.md, "Where a monster's shape starts"). The places
/// are worked out by hand.</summary>
[Collection(SharedState.Name)]
public class MonsterShapesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // The Burdened Wretch's slam and a circle like the Quake Golem's, each the variety's own attack (effect 1).
    // {STRIP}: rectangle 68 × 11 from the contact, 245.2 units (22.56 cells) ahead and 10.5 aside; its close part 24 × 14 from
    // 5 cells before the monster (offset 0, -5: ahead is -y). {CIRCLE}: radius 5, 108.7 units (10 cells) ahead.
    static readonly Poe2MonsterSkills Table = Poe2MonsterSkills.Parse("""
        {"monsters":[
         {"id":"STRIP","name":"Strip","tags":["melee"],"skills":[
          {"effect":1,"id":"Slam","active":"geometry_attack","castMs":4800,"levels":[[1,40752,48565]],"animation":"GroundSlam","multiplier":20000,"stats":{"melee_range_+":40},
           "geometry":{"row":988,"shape":3,"origin":3,"from":2,"to":6,"ahead":100,"radius":68,"width":11,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":560,"stepMs":66,"sweep":1},
           "role":"move","parts":["SlamCloseRange"]},
          {"effect":2,"id":"SlamCloseRange","active":"geometry_attack","castMs":1000,"levels":[[1,40753,48566]],"multiplier":20000,
           "geometry":{"row":1148,"shape":3,"origin":2,"from":2,"to":3,"ahead":0,"radius":24,"width":14,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,-5],"expandMs":90,"stepMs":90,"sweep":1},
           "role":"part"}]},
         {"id":"CIRCLE","name":"Circle","tags":["melee"],"skills":[
          {"effect":1,"id":"Pound","active":"geometry_attack","castMs":2000,"levels":[[1,40752,48565]],"animation":"GroundSlam",
           "geometry":{"row":1,"shape":1,"origin":3,"from":13,"to":13,"ahead":0,"radius":5,"width":0,"arc":0,"areaScales":true,"lengthScales":false,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"sweep":1},
           "role":"move"}]},
         {"id":"LEAP","name":"Leap","tags":["melee"],"skills":[
          {"effect":2,"id":"Leap","active":"empty_action_attack","castMs":2000,"levels":[[1,1,1]],"animation":"GroundSlam","role":"move","parts":["Emerge","Land","Stab"]},
          {"effect":3,"id":"Emerge","active":"walk_emerge","castMs":1000,"levels":[[1,2,2]],"role":"part"},
          {"effect":4,"id":"Land","active":"geometry_attack","castMs":1000,"levels":[[1,3,3]],"role":"part","geometry":{GEO}},
          {"effect":5,"id":"Stab","active":"geometry_attack","castMs":1000,"levels":[[1,4,4]],"multiplier":-5000,"role":"part","geometry":{GEO}}]},
         {"id":"STOMP","name":"Stomp","tags":["melee"],"skills":[
          {"effect":2,"id":"Stomp","active":"geometry_attack","castMs":2000,"levels":[[1,1,1]],"animation":"GroundSlam","role":"move","parts":["Quake"],"geometry":{GEO}},
          {"effect":3,"id":"Quake","active":"geometry_attack","castMs":1000,"levels":[[1,2,2]],"multiplier":6000,"role":"part","geometry":{GEO}}]},
         {"id":"SPIT","name":"Spit","tags":["ranged"],"skills":[
          {"effect":2,"id":"Spit","active":"monster_projectile_weapon","castMs":2000,"levels":[[1,1,1]],"flags":["base_deal_no_damage"],"role":"move","parts":["Splash"]},
          {"effect":3,"id":"Splash","active":"geometry_attack","castMs":1000,"levels":[[1,2,2]],"role":"part","geometry":{GEO}}]},
         {"id":"PLAIN","name":"Plain","tags":["melee"],"skills":[
          {"effect":1,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"}]}]}
        """.Replace("{GEO}", """{"row":1,"shape":1,"origin":2,"from":2,"to":2,"ahead":0,"radius":5,"width":0,"arc":0,"areaScales":true,"lengthScales":false,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"sweep":1}"""));

    // The monster's hit is 100. A shape without a multiplier deals 100 % of it: the leap's landing 100, not the later stab's 50; the
    // stomp its own 100, not the 160 of the quake it triggers; the spit, which deals none itself, its splash's 100, not 0.
    [Theory]
    [InlineData("LEAP")]
    [InlineData("STOMP")]
    [InlineData("SPIT")]
    public void A_shape_without_a_multiplier_deals_the_whole_hit(string id)
    {
        var move = Assert.Single(Monster(id, 220).Kit!.Moves);
        Assert.Equal((100, 100), move.Damage);
    }

    const string ClipsJson = """
        {"animations":{"GroundSlam":[2,false],"Melee":[1,false]},"fallbacks":{},"gaps":[],
         "rigs":{"strip.ao":{"amd":"s.amd","clips":{"slam":{"length":4800,"events":{"contact":[2401]},"contactAt":[[-10.5,-245.2]]}}},
                 "circle.ao":{"amd":"c.amd","clips":{"slam":{"length":2000,"events":{"contact":[1000]},"contactAt":[[0,-108.7]]}}},
                 "plain.ao":{"amd":"p.amd","clips":{"swing":{"length":4800,"events":{"contact":[2401]},"contactAt":[[0,-20]]}}}},
         "varieties":{
          "STRIP":{"aos":["strip.ao"],"skills":{"1":"GroundSlam"},"slowToIdle":false,"usesAnimationLength":true,"acts":{"GroundSlam":{"pool":[{"clip":"slam"}]}}},
          "PLAIN":{"aos":["plain.ao"],"skills":{"1":"Melee"},"slowToIdle":false,"usesAnimationLength":true,"acts":{"Melee":{"pool":[{"clip":"swing"}]}}},
          "CIRCLE":{"aos":["circle.ao"],"skills":{"1":"GroundSlam"},"slowToIdle":false,"usesAnimationLength":true,"acts":{"GroundSlam":{"pool":[{"clip":"slam"}]}}}}}
        """;
    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse(ClipsJson);

    static Poe2Monster Monster(string id, int x)
    {
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 18,
            MovementSpeed: 10, MaxAgroRange: 200, AttackEffect: 1, AttackLevels: [[1, 21391, 26777]]);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents), variety,
            new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(100, 100, 1000, 18, 21391, 26777));
        return m with { Kit = Poe2MonsterSkills.Build(Table.Find(id), m) };
    }

    // What the first attack of a monster at (220, 200) deals the player, who stands 16 cells before it as it begins and at
    // (x, y) from then on: both start from 17 at most, the maximum 18 - 1.
    static int Dealt(string id, int x, int y)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 204, GridY: 200, Life: 5000), monsters: [Monster(id, 220)], random: new Random(1))
            { AnimationClips = Clips, MonsterSkillsEnabled = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int before = session.PlayerLife;
        session.Tick(0);
        session.Walk.Place(x, y, 0.05);
        double until = id == "STRIP" ? 3.2 : 1.5;
        for (double t = 0.1; t < until; t += 0.05) session.Tick(t);
        return before - session.PlayerLife;
    }

    // The monster at (220, 200) faces −x. The contact is the cell (floor(220.5 − 22.56), floor(200.5 + 0.97)) = (197, 201): the strip
    // covers x 197.5 down to 129.5 and y 196 to 207, and takes the player's square of ± 3. The close part starts at (215, 200)
    // and runs 24 cells towards the contact, x 215 to 191, y 193 to 207. A hit is 3 × 100.
    [Theory]
    [InlineData("STRIP", 200, 200, 300)]     // in front, where the strip begins
    [InlineData("STRIP", 212, 200, 300)]     // in front, close by: the close part
    [InlineData("STRIP", 135, 200, 300)]     // 85 cells ahead: the strip ends 90 ahead
    [InlineData("STRIP", 208, 192, 300)]     // a little to the right: his square reaches up to y 195, into the close part
    [InlineData("STRIP", 212, 214, 0)]       // as far to the left: his square ends at 211, 4 beside it
    [InlineData("STRIP", 212, 188, 0)]       // beside
    [InlineData("STRIP", 220, 218, 0)]       // beside, on the other side
    [InlineData("STRIP", 228, 200, 0)]       // behind
    [InlineData("CIRCLE", 206, 200, 100)]    // centre (210, 200), reach 5 + 3
    [InlineData("CIRCLE", 220, 212, 0)]      // √(10² + 12²) = 15.6 from it
    [InlineData("CIRCLE", 228, 200, 0)]      // behind: 18 from it
    public void A_shape_strikes_from_its_clips_contact_and_nobody_beside_or_behind(string id, int x, int y, int dealt) =>
        Assert.Equal(dealt, Dealt(id, x, y));

    // The Burdened Wretch's two actions at a player 14 cells before it, at (206, 200), who walks from the start (dx, dy) cells a second. Both
    // clips strike at 2.401 s, and the place is looked at then, not at the start. The swing's hit is sent two frames of 33 ms before that, at
    // 2.401 - 0.066 = 2.335 s, for the client to play at its own contact (QueuedHitLeadSeconds); the wave's steps are not sent ahead.
    // The plain swing (0x1c8 flags 0x0488: it names its target) reaches 18 and a little: at 20 cells a second he is 62 away.
    // The slam (0x0408) is a wave: from x 197.5 its front runs 68 cells in 0.56 s, in steps of 66 ms. Straight away at 20 cells a second he
    // is at 206 - 20 x 2.401 = 158 as it starts, and the front 121.4 s has come to his near edge (x + 3) after s = 0.36: the sixth step,
    // 2.401 + 0.396 = 2.797 s. At 32 a second he is at x 111 when the wave ends at 129.5. Sideways he is out of its 11 cells long before.
    [Theory]
    [InlineData("PLAIN", 0, 0, 2.335, 100)]
    [InlineData("PLAIN", -20, 0, 0, 0)]
    [InlineData("PLAIN", 0, 20, 0, 0)]
    [InlineData("STRIP", -20, 0, 2.797, 300)]
    [InlineData("STRIP", -32, 0, 0, 0)]
    [InlineData("STRIP", 0, 20, 0, 0)]
    public void Who_walks_away_is_struck_only_where_the_strike_is_when_it_comes(string id, int dx, int dy, double at, int dealt)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 206, GridY: 200, Life: 5000), monsters: [Monster(id, 220)], random: new Random(1))
            { AnimationClips = Clips, MonsterSkillsEnabled = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int life = s.PlayerLife;
        double struck = 0;
        for (int k = 0; k < 320; k++)
        {
            double t = k * 0.01;
            if (dx != 0 || dy != 0) s.Walk.Place((int)Math.Floor(206 + dx * t), (int)Math.Floor(200 + dy * t), t);
            s.PlaceMonster(0, (220, 200), t);
            s.Tick(t);
            if (struck == 0 && s.PlayerLife < life) struck = t;
        }
        Assert.Equal(dealt, life - s.PlayerLife);
        // The server is asked every 10 ms: the first time at or after the moment.
        Assert.True(struck >= at - 0.0001 && struck <= at + 0.0101, $"struck at {struck:0.000} s, not {at:0.000}");
    }

    // The circle's clip strikes at 1 s, 10 cells ahead of the monster at (220, 200). The player before it goes a quarter round it at 0.3 s, to
    // (220, 186). With a target update from 0 to 0.9 s at once, or 0.6 x 200 degrees, the monster has turned to him: centre (220, 190), 4 from him.
    // At 30 degrees a second it has turned 18: (210, 197), 15 from him. Without an update, or with the switch off, it strikes where he was.
    [Theory]
    [InlineData(true, "[[0,900,0,0]]", 100, true)]
    [InlineData(true, "[[0,900,200,0]]", 100, true)]
    [InlineData(true, "[[0,900,30,0]]", 0, true)]
    [InlineData(true, "[[1100,1500,0,0]]", 0, true)]       // after the strike
    [InlineData(true, null, 0, true)]
    [InlineData(false, "[[0,900,0,0]]", 0, true)]
    [InlineData(true, "[[0,900,0,0]]", 100, false)]
    [InlineData(true, "[[0,900,200,0]]", 100, false)]
    [InlineData(true, "[[0,900,30,0]]", 0, false)]
    [InlineData(true, "[[1100,1500,0,0]]", 0, false)]       // after the strike
    [InlineData(true, null, 0, false)]
    [InlineData(false, "[[0,900,0,0]]", 0, false)]
    public void A_shape_strikes_where_its_clip_has_turned_it_by_then(bool on, string? aims, int dealt, bool byOrder)
    {
        var clips = aims is null ? Clips : Poe2AnimationClips.Parse(ClipsJson.Replace("\"slam\":{\"length\":2000,", "\"slam\":{\"length\":2000,\"aims\":" + aims + ","));
        InstanceSessionPoe2.MonsterAimFollows = on;
        try
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 206, GridY: 200, Life: 5000), monsters: [Monster("CIRCLE", 220)], random: new Random(1))
                { AnimationClips = clips, MonsterSkillsEnabled = true, ChaseByOrder = byOrder };
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            int life = s.PlayerLife;
            bool? named = null;
            for (int k = 0; k < 150; k++)
            {
                double t = k * 0.01;
                if (k == 30) s.Walk.Place(220, 186, t);
                s.PlaceMonster(0, (220, 200), t);
                foreach (byte[] m in s.Tick(t))
                    if (m[0] == 0x01 && m[1] == 0xc8) named ??= (m[14] & 0x80) != 0;
            }
            Assert.Equal(dealt, life - s.PlayerLife);
            // By orders he is named as recorded (Game_POE2_ORDERS_AS_RECORDED), but not where the client would turn it and this server not; without them
            // only by an action that follows him. The blow is the same in both.
            Assert.Equal(on && (byOrder || aims?.StartsWith("[[0,", StringComparison.Ordinal) == true), named);
        }
        finally { InstanceSessionPoe2.MonsterAimFollows = true; }
    }

    // Before: from the monster's own cell, 68 cells long.
    [Theory]
    [InlineData("STRIP", 135, 200, 0)]
    [InlineData("STRIP", 212, 200, 300)]
    [InlineData("CIRCLE", 206, 200, 0)]
    [InlineData("CIRCLE", 226, 200, 100)]    // behind it
    public void With_the_switch_off_it_strikes_from_the_monsters_cell(string id, int x, int y, int dealt)
    {
        Poe2GeometryAttack.StrikePoint = false;
        try { Assert.Equal(dealt, Dealt(id, x, y)); }
        finally { Poe2GeometryAttack.StrikePoint = true; }
    }

    // Ten attacks at a player who steps behind it each time. The plain swing, a circle round the monster, struck him in about half.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monster_with_a_shape_of_its_own_never_swings_round_itself(bool own)
    {
        Poe2MonsterSkills.OwnShape = own;
        try
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000), monsters: [Monster("CIRCLE", 210)], random: new Random(1))
                { AnimationClips = Clips, MonsterSkillsEnabled = true };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            int before = session.PlayerLife;
            // It stays at (210, 200) and is free every 2 s: the player before it as it begins, 8 cells behind it at the contact.
            for (int k = 0; k < 200; k++)
            {
                double t = k * 0.1;
                if (k % 20 == 0) session.Walk.Place(200, 200, t);
                session.PlaceMonster(0, (210, 200), t);
                session.Tick(t);
                if (k % 20 == 5) session.Walk.Place(218, 200, t);
            }
            Assert.Equal(own, session.PlayerLife == before);
        }
        finally { Poe2MonsterSkills.OwnShape = true; }
    }

    [Fact]
    public void Only_a_monster_with_a_shape_gives_up_the_swing_and_only_a_skill_with_range_reaches_farther()
    {
        Assert.True(Monster("STRIP", 220).Kit!.BasicShape);
        Assert.True(Monster("CIRCLE", 220).Kit!.BasicShape);
        Assert.False(Monster("PLAIN", 220).Kit!.BasicShape);
        bool before = Poe2SkillRecordStats.SendsDistanceBonus;
        try
        {
            Poe2SkillRecordStats.SendsDistanceBonus = true;
            Assert.Equal((40, 0), (Monster("STRIP", 220).Kit!.Moves[0].MaxCells, Monster("CIRCLE", 220).Kit!.Moves[0].MaxCells));
            Poe2SkillRecordStats.SendsDistanceBonus = false;
            Assert.Equal(0, Monster("STRIP", 220).Kit!.Moves[0].MaxCells);
        }
        finally { Poe2SkillRecordStats.SendsDistanceBonus = before; }
    }

    // A shape from the contact towards point 10, which is not known, goes the way the monster faces: 21 cells on from 7 ahead.
    [Fact]
    public void A_shape_towards_an_unknown_point_goes_forward()
    {
        var data = new GeometryAttackData(1, Shape: 3, Origin: 3, From: 3, To: 10, Ahead: 0, Radius: 21, Width: 8, Arc: 0,
            AreaScales: false, LengthScales: false, SizeScales: false);
        var cast = Poe2GeometryAttack.Place(data, (100, 100), (120, 100), (1, 0), contactAt: new(0, -76.1f))!;
        Assert.Equal((107, 100), cast.Centre);
        Assert.True(Poe2GeometryAttack.Contains(cast, (125, 100), 3));
        Assert.False(Poe2GeometryAttack.Contains(cast, (98, 100), 3));
    }

    /// <summary>Over the game's data: every monster's shape strikes a player straight ahead somewhere between touching it and
    /// the distance it attacks from.</summary>
    [Fact]
    public void Every_shape_can_strike_a_player_ahead()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "monster-skills.json"))) root = Path.GetDirectoryName(root)!;
        string At(string file) => Path.Combine(root, "data", "poe2", file);
        if (!File.Exists(At("monster-skills.json")) || !File.Exists(At("animation-clips.json"))) return;
        var (skills, clips) = (TablesPoe2.Skills(At("monster-skills.json")), TablesPoe2.Clips(At("animation-clips.json")));
        int measured = 0;
        // Siro's right side step is no exception with StartDistance: its first strike takes nobody ahead, so the shape starts at his own cell
        // (StrikeAt). The shape is 40 cells long from 20 behind the strike point and 10 wide, so with the player's 3 it takes who is up to 8
        // cells aside of it. The clip strikes 13 times (0.6 to 1.2 s) while it slides the monster 46 cells sideways. The server leaves the
        // monster where it is and takes the first strike: the left step's is 3.5 cells aside, the right one's 9.2.
        var aside = new HashSet<string>(Poe2GeometryAttack.StartDistance ? [] : ["GAGemlingBossSlipAttackRight"], StringComparer.Ordinal);
        var never = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, v) in File.Exists(At(file)) ? TablesPoe2.Varieties(At(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (skills.Find(id) is not { } entry) continue;
                var m = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(0, 0, 100, MonsterObjectPoe2.BaseComponents), v,
                    new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(100, 100, 1000, v.MaximumAttackDistance, 1, 1));
                foreach (var move in Poe2MonsterSkills.Build(entry, m)?.Moves ?? [])
                {
                    if (move is not { Kind: MonsterMoveKind.Area, Geometry.Data.Origin: 3, Released: null, Animation: { } key }) continue;
                    if (clips.Swing(id, key, 1, null, (1, 0), (10, 0), 1, melee: false).Timing?.ContactAt is not { } strike) continue;
                    measured++;
                    int near = v.Body.Size + Poe2ClientReach.Player.Size;
                    double far = (move.FromReach ? Poe2ClientReach.Reach(Poe2ClientReach.MeleeMaximumDistance(v.MaximumAttackDistance, 0, v.Body,
                        Poe2ClientReach.Player), v.Body, Poe2ClientReach.Player) : 0) + move.MaxCells;
                    var contact = Poe2GeometryAttack.StrikeAt(move.Effect, move.Geometry, move.CloseRange, move.ActorScale, strike, near, (int)far);
                    bool Strikes(GeometrySkill? g, int x) => g?.Place((0, 0), (x, 0), move.ActorScale, contact) is { } cast
                        && Poe2GeometryAttack.Contains(cast, (x, 0), Poe2ClientReach.Player.TargetingSize);
                    if (!Enumerable.Range(near, Math.Max(1, (int)far - near + 1)).Any(x => Strikes(move.Geometry, x) || Strikes(move.CloseRange, x))) never.Add(move.Effect);
                    else Assert.False(aside.Contains(move.Effect), $"{move.Effect} strikes ahead now: take it off the list");
                }
            }
        Assert.True(measured > 100, $"{measured} shapes measured");
        never.ExceptWith(aside);
        Assert.True(never.Count == 0, string.Join(" ", never));
    }
}
