using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>When and where a boss's scripted move hits (PORTING-POE2.md, "Where a monster's shape starts"), and that who steps
/// away after a combo's first strike is spared the rest. The figures are worked out by hand.</summary>
[Collection(SharedState.Name)]
public class BossClipTimesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Boss = "Metadata/Monsters/GuillotineExecutioner/GuillotineExecutioner";

    // A slam in a circle of 22 round a contact 256 units (23.55 cells) ahead at 2.968 s of a 4.366 s clip; what an action with a
    // contact at 1.2 s triggers; a curse whose contact is at 0.
    static readonly string TableJson = "{\"bosses\":[{\"id\":\"" + Boss + """
        ","row":1,"name":"Boss","areas":[{"area":"G1_1","level":5}],"killFlag":null,"bar":true,"skills":[
         {"effect":1199,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,500,600]]},
         {"effect":1,"id":"Slam","active":"geometry_attack","castMs":1000,"levels":[[1,500,600]],"animation":"GroundSlam",
          "geometry":{"row":1685,"shape":1,"origin":3,"from":3,"to":3,"ahead":0,"radius":22,"width":0,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"sweep":1}},
         {"effect":2,"id":"Trigger","active":"empty_action_attack","castMs":1000,"levels":[[1,500,600]],"animation":"LeapSlam"},
         {"effect":3,"id":"Curse","active":"empty_action_attack","castMs":1000,"levels":[[1,500,600]],"animation":"SpellBuff"}]}]}
        """;
    static readonly Poe2Bosses Table = Poe2Bosses.Parse(TableJson);

    static readonly string ClipsJson = """
        {"animations":{"GroundSlam":[2,false],"LeapSlam":[3,false],"SpellBuff":[4,false]},"fallbacks":{},"gaps":[],
         "rigs":{"b.ao":{"amd":"b.amd","clips":{
          "slam":{"length":4366,"events":{"contact":[2968]},"contactAt":[[0,-256]]},
          "leap":{"length":2766,"events":{"contact":[1200]},"contactAt":[[0,-208]]},
          "curse":{"length":2000,"events":{"contact":[0]},"contactAt":[[0,0]]}}}},
         "varieties":{"
        """.TrimEnd() + Boss + """
        ":{"aos":["b.ao"],"skills":{"1":"GroundSlam","2":"LeapSlam","3":"SpellBuff"},"slowToIdle":false,"usesAnimationLength":true,
          "acts":{"GroundSlam":{"pool":[{"clip":"slam"}]},"LeapSlam":{"pool":[{"clip":"leap"}]},"SpellBuff":{"pool":[{"clip":"curse"}]}}}}}
        """;
    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse(ClipsJson);

    // The boss at (215, 200) with one move, the player at (200, 200).
    static InstanceSessionPoe2 Fight(Poe2Bosses table, string id, BossMovePoe2 move, Poe2AnimationClips clips, int x = 215, int reach = 6, double cooldown = 1000, int speed = 30)
    {
        var v = new Poe2Monsters.Variety(id, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], AttackSpeed: 1500, MaximumAttackDistance: reach,
            MovementSpeed: speed, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = new Poe2Monsters.Attack(1000, 1000, 1500, reach, 500, 600);
        var monster = new Poe2Monster(id, 1, 5, new MonsterObjectPoe2(x, 200, 100000, v.Components, SharedStates: v.SharedStates!,
            Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 5, attack)), v, new Poe2Monsters.LevelStats(5, 40, 10, 10, 0, 0, 0), attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(3)) { BossTable = table, AnimationClips = clips };
        session.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = cooldown }] }] });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // Each loss of the player (a share of the boss's hit of 1000) with its time from the first action's start (its 0x1c8). After
    // `leaves` seconds, or after the first loss when that is 0, the player stands far off.
    static List<(double T, double Share)> Losses(InstanceSessionPoe2 s, double? leaves = null, double? hit = null)
    {
        var losses = new List<(double, double)>();
        double start = double.NaN;
        int life = s.PlayerLife;
        for (int k = 0; k < 700; k++)
        {
            double t = k * 0.01;
            if (s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xc8) && double.IsNaN(start)) start = t;
            if (s.PlayerLife < life) losses.Add((Math.Round(t - start, 2), Math.Round((life - s.PlayerLife) / (hit ?? 1000 * Poe2Bosses.HitRescale), 2)));
            life = s.PlayerLife;
            if (leaves is { } after && (after > 0 ? t - start >= after : losses.Count > 0)) { s.Walk.Place(200, 280, t); leaves = null; }
        }
        return losses;
    }

    static BossMovePoe2 Circle(string effect, double delay, double radius = 10) =>
        new(effect) { Effect = effect, Shape = BossShape.Circle, RadiusCells = radius, DelaySeconds = delay };

    // A map copy's dash has no time in its script and no contact in its clip: it strikes when the clip lands (Brakka's flame_dash_01).
    [Fact]
    public void A_dash_without_a_script_s_time_strikes_where_its_clip_lands()
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"id\":\"Trigger\",\"active\":\"empty_action_attack\"", "\"id\":\"Trigger\",\"active\":\"dash_to_target\""));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("\"events\":{\"contact\":[1200]},\"contactAt\":[[0,-208]]", "\"events\":{\"leave_ground\":[1385],\"hit_ground\":[1603]}"));
        var (t, _) = Losses(Fight(table, Boss, Circle("Trigger", 0, radius: 30) with { DelaySeconds = null }, clips))[0];
        Assert.InRange(t, 1.6, 1.65);
    }

    // The client's action of a channelled skill loops until 0x1cc ends it (0x142533785): one end, naming that action, when its first
    // clip (1.733 s) is over, and the next action only after the end clip (1 s). Off, none is sent.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_boss_ends_its_channel(bool on)
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"active\":\"geometry_attack\"", "\"active\":\"geometry_attack_channelled\"").Replace("\"GroundSlam\"", "\"ChannelUnleash\""));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("GroundSlam", "ChannelUnleash").Replace("\"LeapSlam\":[3,false]", "\"LeapSlam\":[3,false],\"ChannelEnd\":[5,false]")
            .Replace("\"slam\":{\"length\":4366,\"events\":{\"contact\":[2968]}", "\"end\":{\"length\":1000},\"slam\":{\"length\":1733,\"events\":{\"contact\":[900]}")
            .Replace("\"acts\":{", "\"acts\":{\"ChannelEnd\":{\"pool\":[{\"clip\":\"end\"}]},"));
        InstanceSessionPoe2.MonsterChannelEnds = on;
        try
        {
            var s = Fight(table, Boss, Circle("Slam", 0.9), clips, cooldown: 0);
            var starts = new List<(double T, byte[] Sent)>();
            var ends = new List<(double T, byte[] Sent)>();
            for (int k = 0; k < 1000 && starts.Count < 2; k++)
                foreach (var m in s.Tick(k * 0.01))
                    if (m[0] == 0x01 && m[1] == 0xc8) starts.Add((k * 0.01, m));
                    else if (m[0] == 0x01 && m[1] == 0xcc) ends.Add((k * 0.01, m));
            Assert.Equal(2, starts.Count);
            if (!on) { Assert.Empty(ends); return; }
            var (at, end) = Assert.Single(ends);
            Assert.InRange(at - starts[0].T, 1.72, 1.76);
            Assert.True(starts[1].T - starts[0].T >= 2.72, $"the next action {starts[1].T - starts[0].T:0.00} s after the first");
            // The sequence stands after the object's header (11 bytes), and is the one its start named.
            Assert.True(starts[0].Sent.AsSpan().IndexOf(end.AsSpan(13, 2)) > 0);
        }
        finally { InstanceSessionPoe2.MonsterChannelEnds = true; }
    }

    // Yama's cloud: a cone of 80 degrees from the staff's tip outwards at each contact. At 0.4 s it points to his side and misses her, 15 cells
    // ahead; at 0.5, 0.6 and 0.7 s it points at her: one hit, at the first of them, by either way a script deals it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_shape_that_sweeps_takes_her_once_when_it_comes_to_her(bool own)
    {
        const string cloud = "GSYamaChaosCloud";
        var table = Poe2Bosses.Parse(TableJson.Replace("\"id\":\"Slam\",\"active\":\"geometry_attack\"", $"\"id\":\"{cloud}\",\"active\":\"geometry_spell\"")
            .Replace("\"shape\":1,\"origin\":3,\"from\":3,\"to\":3,\"ahead\":0,\"radius\":22,\"width\":0,\"arc\":0", "\"shape\":2,\"origin\":3,\"from\":10,\"to\":3,\"ahead\":0,\"radius\":45,\"width\":0,\"arc\":80"));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("{\"length\":4366,\"events\":{\"contact\":[2968]},\"contactAt\":[[0,-256]]}",
            "{\"length\":2000,\"events\":{\"contact\":[400,500,600,700]},\"contactAt\":[[-150,0],[0,-80],[0,-80],[0,-80]],\"contactRef\":[[-50,0],[0,-20],[0,-20],[0,-20]]}"));
        var move = own ? BossMovePoe2.Custom(cloud, (b, cast) => { Assert.True(b.HitGeometry(b.SkillData(cloud), cast, cast.Damage)); return []; }) with { OwnShape = true, DelaySeconds = 0.4 }
            : Circle(cloud, 0.4);
        var (t, _) = Assert.Single(Losses(Fight(table, Boss, move, clips)));
        Assert.InRange(t, 0.499, 0.521);
    }

    // Jamanra's beam: from him towards the action's aim, at 1.0 s. In a target update of the clip the client turns him, and takes the aim along, to
    // where she is then (recorded, 27491293): she has gone to his side at 0.3 s. One that ends before, or that turns too slowly, leaves her out.
    [Theory]
    [InlineData(1200, 180, true, true)]
    [InlineData(1200, 180, false, true)]
    [InlineData(1200, 0, true, true)]          // no rate: at once
    [InlineData(1200, 60, true, true)]         // 42 of the 90 degrees: 11.1 cells beside its middle, its half width and her size are 11.5
    [InlineData(1200, 30, true, false)]        // 21 degrees: 14 cells beside it
    [InlineData(250, 180, true, false)]
    [InlineData(250, 180, false, false)]
    public void A_boss_s_aim_follows_her_while_his_clip_turns_him(int until, int rate, bool own, bool hits)
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"active\":\"geometry_attack\"", "\"active\":\"geometry_spell\"")
            .Replace("\"shape\":1,\"origin\":3,\"from\":3,\"to\":3,\"ahead\":0,\"radius\":22,\"width\":0", "\"shape\":3,\"origin\":2,\"from\":2,\"to\":4,\"ahead\":0,\"radius\":60,\"width\":17"));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("{\"length\":4366,\"events\":{\"contact\":[2968]},\"contactAt\":[[0,-256]]}",
            "{\"length\":2000,\"events\":{\"contact\":[1000]},\"aims\":[[0," + until + "," + rate + ",0]]}"));
        var move = own ? BossMovePoe2.Custom("Slam", (b, cast) => { Assert.True(b.HitGeometry(b.SkillData("Slam"), cast, cast.Damage)); return []; }) with { OwnShape = true, DelaySeconds = 1 }
            : Circle("Slam", 1);
        var s = Fight(table, Boss, move, clips);
        double start = double.NaN;
        for (int k = 0; k < 300; k++)
        {
            double t = k * 0.01;
            if (s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xc8) && double.IsNaN(start)) start = t;
            if (k * 0.01 - start is >= 0.3 and < 0.305) s.Walk.Place(215, 215, t);
        }
        Assert.False(double.IsNaN(start));
        Assert.Equal(hits, s.PlayerLife < 500000);
    }

    // What a trigger sets off, what a ground skill lays: where he aims at the contact (1.0 s), not where he aimed as the action began. She stands
    // 15 cells before him and has gone to (215, 215), 15 to his side, at 0.3 s; the update turns him at once until 0.9 s, or ends before she goes.
    [Theory]
    [InlineData(900, true)]
    [InlineData(250, false)]
    public void What_a_boss_places_at_his_contact_goes_where_he_aims_by_then(int until, bool follows)
    {
        // One wave of one point at the action's target.
        var one = new GeometryTriggerGenerator(2, false, 1, 0, 0);
        var data = new GeometryTriggerData(1, 1, "Melee", 1, 0, 1, 4, 0, 0, 0, 4, 0, 1, one, one, 1, 0, false, 0, false, true, false, null, 0, false);
        var run = new GeometryTriggerRun(data, (215, 200), (200, 200), (-15, 0), new Random(1));
        Assert.Equal((200, 200), run.Origin);
        run.Aim((215, 200), (215, 215), (0, 15));
        Assert.Equal((215, 215), run.Origin);

        var table = Poe2Bosses.Parse(TableJson.Replace("\"active\":\"geometry_attack\"", "\"active\":\"monster_cast_ground_effect_location\",\"stats\":{\"ground_fire_art_variation\":1}"));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("{\"length\":4366,\"events\":{\"contact\":[2968]},\"contactAt\":[[0,-256]]}",
            "{\"length\":2000,\"events\":{\"contact\":[1000]},\"aims\":[[0," + until + ",0,0]]}"));
        var s = Fight(table, Boss, Circle("Slam", 1), clips);
        s.GroundEffectsEnabled = true;
        double start = double.NaN;
        for (int k = 0; k < 200 && s.GroundEffectsNow.Count == 0; k++)
        {
            double t = k * 0.01;
            if (s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xc8) && double.IsNaN(start)) start = t;
            if (t - start is >= 0.3 and < 0.305) s.Walk.Place(215, 215, t);
        }
        Assert.Equal(follows ? (215.0, 215.0) : (200.0, 200.0), Assert.Single(s.GroundEffectsNow).Centre);
    }

    // The client begins an attack at the ground within the hand's maximum - 1 of its aim (0x1421feeb0) and walks the boss there first; one that
    // cannot walk does nothing (the King in the Mists, 15 at most, at 20 cells). Here he stands 15 cells off.
    [Theory]
    [InlineData(16, 0, true)]
    [InlineData(15, 0, false)]
    [InlineData(15, 30, true)]
    public void A_boss_that_never_walks_begins_a_slam_only_from_where_the_client_does(int reach, int speed, bool begins)
    {
        var s = Fight(Table, Boss, Circle("Slam", 1.8), Clips, reach: reach, speed: speed);
        Assert.Equal(begins, Enumerable.Range(0, 500).Any(k => s.Tick(k * 0.01).Any(m => m[0] == 0x01 && m[1] == 0xc8)));
        if (!begins) Assert.Equal(500000, s.PlayerLife);
    }

    // The slam's script says 1.8 s: the clip's 2.968 counts, late or early. What the action only triggers keeps a later time
    // (2.2 s after a contact at 1.2 s) and waits for the contact otherwise; a contact at 0 says nothing.
    [Theory]
    [InlineData("Slam", 1.8, true, 2.97)]
    [InlineData("Slam", 3.5, true, 2.97)]
    [InlineData("Slam", 1.8, false, 1.8)]
    [InlineData("Trigger", 2.2, true, 2.2)]
    [InlineData("Trigger", 0.8, true, 1.2)]
    [InlineData("Trigger", 0.8, false, 0.8)]
    [InlineData("Curse", 0.8, true, 0.8)]
    public void A_boss_strikes_when_its_clip_does(string effect, double scripted, bool on, double at)
    {
        InstanceSessionPoe2.BossClipTimes = on;
        try
        {
            var (t, _) = Assert.Single(Losses(Fight(Table, Boss, Circle(effect, scripted), Clips)));
            Assert.InRange(t, at - 0.001, at + 0.021);
        }
        finally { InstanceSessionPoe2.BossClipTimes = true; }
    }

    // A boss whose Slam clip (2 s) has the given events, 15 cells from the player: his cells, seconds from the action's start, and the messages.
    static (List<(double T, int X, int Y)> Cells, List<byte[]> Sent) Moved(string clip, bool on = true)
    {
        var clips = Poe2AnimationClips.Parse("""
            {"animations":{"GroundSlam":[2,false]},"fallbacks":{},"gaps":[],"rigs":{"b.ao":{"amd":"b.amd","clips":{"slam":{"length":2000,
            """.TrimEnd() + clip + """
            }}}},"varieties":{"
            """.Trim() + Boss + """
            ":{"aos":["b.ao"],"skills":{"1":"GroundSlam"},"slowToIdle":false,"usesAnimationLength":true,"acts":{"GroundSlam":{"pool":[{"clip":"slam"}]}}}}}
            """.Trim());
        var s = Fight(Table, Boss, Circle("Slam", 1.8), clips, reach: 16);
        s.BossClipMovesEnabled = on;
        var cells = new List<(double, int, int)>();
        var sent = new List<byte[]>();
        double? start = null;
        for (int k = 0; k < 600 && (start is null || k * 0.01 < start + 1.95); k++)
        {
            double t = k * 0.01;
            var messages = s.Tick(t);
            if (start is null && messages.Any(m => m[0] == 0x01 && m[1] == 0xc8)) start = t;
            if (start is not { } began) continue;
            sent.AddRange(messages);
            var (x, y) = s.MonsterCell(0, t);
            cells.Add((t - began, x, y));
        }
        return (cells, sent);
    }

    // 217.39 units are 20 cells. The client makes these moves by itself, so the server's boss makes them too: an event's vector, an event
    // along the root motion (more than two points; from 0.5 s, three quarters of it in the first half), a root motion alone; ahead only to
    // her body (3 + 4 cells: (207, 200)), also one that goes to the target. One to the target that no body stops is not known, and one of less
    // than a cell is none.
    [Theory]
    [InlineData("\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[1000,-217.39]]}]", 225, 235)]
    [InlineData("\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[750,-163.04],[1000,-217.39]]}],\"root\":[0,0,0,0]", 230, 235)]
    [InlineData("\"root\":[0,-54.35,-217.39,-217.39,-217.39]", 220, 235, 0.5)]
    [InlineData("\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[750,200],[1000,326]]}]", 207, 207)]
    [InlineData("\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[1000,326]],\"toTarget\":true}]", 207, 207)]
    [InlineData("\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Terrain\",\"path\":[[500,0],[1000,326]],\"toTarget\":true}]", 215, 215)]
    [InlineData("\"root\":[0,5,0,5,0]", 215, 215)]
    public void A_boss_goes_where_his_clip_takes_him(string clip, int middle, int end, double at = 0.75)
    {
        var (cells, sent) = Moved(clip);
        var half = cells.MinBy(c => Math.Abs(c.T - at));
        Assert.True(Math.Abs(half.X - middle) <= 1 && half.Y == 200, $"{half}");
        Assert.Equal((end, 200), (cells[^1].X, cells[^1].Y));
        // Nothing is said of it: no turn, no glide, no placing, no walk; the action names the player.
        Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] is 0xcb or 0xe0 or 0xdd || m[0] == 0x00 && m[1] == 0x64);
        Assert.True((sent.First(m => m[0] == 0x01 && m[1] == 0xc8)[14] & 0x80) != 0);
        // Switched off he stands, as before.
        Assert.All(Moved(clip, on: false).Cells, c => Assert.Equal((215, 200), (c.X, c.Y)));
    }

    // The client's dodge goes by the direction in its skill's record, and to the left when there is none (0x141c61010). At her, west of him, his left
    // is where y falls; back is east.
    [Theory]
    [InlineData(false, 215, 180)]
    [InlineData(true, 235, 200)]
    public void A_dodge_goes_where_the_client_makes_it(bool directions, int x, int y)
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"id\":\"Trigger\",\"active\":\"empty_action_attack\"", "\"id\":\"Trigger\",\"active\":\"monster_dodge\"")
            .Replace("\"animation\":\"LeapSlam\"", "\"animation\":\"DodgeBack\",\"stats\":{\"monster_dodge_direction\":3}"));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("\"LeapSlam\":[3,false]", "\"DodgeLeft\":[127,false],\"DodgeBack\":[130,false]")
            .Replace("\"2\":\"LeapSlam\"", "\"2\":\"DodgeBack\"")
            .Replace("\"LeapSlam\":{\"pool\":[{\"clip\":\"leap\"}]}", "\"DodgeLeft\":{\"pool\":[{\"clip\":\"left\"}]},\"DodgeBack\":{\"pool\":[{\"clip\":\"back\"}]}")
            .Replace("\"leap\":{\"length\":2766,\"events\":{\"contact\":[1200]},\"contactAt\":[[0,-208]]}",
                "\"left\":{\"length\":1166,\"moves\":[{\"from\":130,\"to\":560,\"mode\":\"Everything\",\"path\":[[130,0],[560,0]],\"side\":217.39}]},"
                + "\"back\":{\"length\":1166,\"moves\":[{\"from\":130,\"to\":560,\"mode\":\"Everything\",\"path\":[[130,0],[560,-217.39]]}]}"));
        bool before = Poe2SkillRecordStats.DodgeDirections;
        try
        {
            Poe2SkillRecordStats.DodgeDirections = directions;
            var s = Fight(table, Boss, Circle("Trigger", 0.8), clips, reach: 16);
            double? start = null;
            for (int k = 0; k < 600 && (start is null || k * 0.01 < start + 1); k++)
                if (s.Tick(k * 0.01).Any(m => m[0] == 0x01 && m[1] == 0xc8)) start ??= k * 0.01;
            Assert.NotNull(start);
            Assert.Equal((x, y), s.MonsterCell(0, start.Value + 1));
            (uint, int)[] sent = directions ? [(Poe2SkillStatKeys.ByName["monster_dodge_direction"], 3)] : [];
            Assert.Equal(sent, table.Find(Boss)!.Skills.Single(k => k.Id == "Trigger").RecordStats());
        }
        finally { Poe2SkillRecordStats.DodgeDirections = before; }
    }

    // Carried 20 cells back before his contact at 1.5 s, he still strikes the cell he aimed at with a shape round his target (origin 4,
    // 10 cells), and with one round himself (origin 2, 35 cells off by then) nobody.
    [Theory]
    [InlineData(4, 1)]
    [InlineData(2, 0)]
    public void A_shape_round_the_target_stays_there_when_the_clip_carries_the_boss_off(int origin, int hits)
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"origin\":3", $"\"origin\":{origin}").Replace("\"radius\":22", "\"radius\":10"));
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("\"slam\":{\"length\":4366,\"events\":{\"contact\":[2968]},\"contactAt\":[[0,-256]]}",
            "\"slam\":{\"length\":2000,\"events\":{\"contact\":[1500]},\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[1000,-217.39]]}]}"));
        Assert.Equal(hits, Losses(Fight(table, Boss, Circle("Slam", 1.8), clips, reach: 16)).Count);
    }

    // An actor whose .ot puts action_attack_or_cast_time_uses_animation_length back to 0 (Count Geonor): an attack lasts the attack time (1.5 s),
    // an empty_action_attack its cast time (1 s), and the contact falls where the squeezed clip has it: 2968 / 4366 of the one, 1200 / 2766 of the other.
    [Theory]
    [InlineData("Slam", 1.0197)]
    [InlineData("Trigger", 0.4338)]
    public void Without_the_clips_length_an_action_lasts_the_attack_or_cast_time(string effect, double at)
    {
        var clips = Poe2AnimationClips.Parse(ClipsJson.Replace("\"usesAnimationLength\":true", "\"usesAnimationLength\":false"));
        var (t, _) = Assert.Single(Losses(Fight(Table, Boss, Circle(effect, 0.1), clips)));
        Assert.InRange(t, at - 0.001, at + 0.021);
    }

    // Without a scripted time a contact at 0 strikes at once, but not for the Queen of Filth's six moves (open until the client has been
    // seen): they keep the time of a move whose clip has no contact, 0.6 of its 1 s.
    [Theory]
    [InlineData("Curse", 0)]
    [InlineData("GSAntiAttackDebuff", 0.6)]
    [InlineData("GSAntiCasterDebuff", 0.6)]
    [InlineData("GSAntiMinionDebuff", 0.6)]
    [InlineData("SSMQueenOfFilthVulnerability", 0.6)]
    [InlineData("SSMQueenOfFilthEnfeeble", 0.6)]
    [InlineData("SSMQueenOfFilthTempChains", 0.6)]
    public void The_Queen_of_Filth_does_not_strike_as_she_starts(string effect, double at)
    {
        var table = Poe2Bosses.Parse(TableJson.Replace("\"Curse\"", $"\"{effect}\""));
        var (t, _) = Assert.Single(Losses(Fight(table, Boss, Circle(effect, 0), Clips)));
        Assert.InRange(t, at - 0.001, at + 0.021);
    }

    // Who leaves after 2 s was struck at 1.8 s before, and is not now. And the circle lies round (floor(215.5 − 23.55), 200) =
    // (191, 200), 22 + 3 cells wide (his hand reaches 16, so that he slams from where he stands, 15 cells off): (170, 200), 45 ahead of the boss, is in it, and (170, 225) is √(21² + 25²) = 32.6 off.
    [Fact]
    public void A_slam_seen_coming_can_be_left()
    {
        Assert.Empty(Losses(Fight(Table, Boss, Circle("Slam", 1.8), Clips, reach: 16), leaves: 2));
        foreach (var (x, y, struck) in new[] { (170, 200, true), (170, 225, false) })
        {
            var s = Fight(Table, Boss, Circle("Slam", 1.8), Clips, reach: 16);
            for (double t = 0; t < 1; t += 0.01) s.Tick(t);
            s.Walk.Place(x, y, 1);
            for (double t = 1; t < 5; t += 0.01) s.Tick(t);
            Assert.Equal(struck, s.PlayerLife < 500000);
        }
    }

    static bool Ready => PresetWorldPoe2.Ready && GameServer.Core.Protocol.Poe2Build.Is100 && Poe2AnimationClips.Enabled;

    static string Data(string file)
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", file))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "data", "poe2", file);
    }

    static readonly Lazy<JsonNode> ClipFile = new(() => JsonNode.Parse(File.ReadAllText(Data("animation-clips.json")))!);

    // The game's clips, the variety's melee always the one named.
    static Poe2AnimationClips Always(string variety, string clip)
    {
        var all = ClipFile.Value;
        var one = all["varieties"]![variety]!.DeepClone();
        one["acts"]!["Melee"]!["pool"] = new JsonArray(new JsonObject { ["clip"] = clip });
        var file = new JsonObject { ["varieties"] = new JsonObject { [variety] = one }, ["rigs"] = new JsonObject() };
        foreach (string part in (string[])["animations", "fallbacks", "gaps", "strikeShares"]) file[part] = all[part]!.DeepClone();
        foreach (var ao in one["aos"]!.AsArray()) file["rigs"]![(string)ao!] = all["rigs"]![(string)ao!]!.DeepClone();
        return Poe2AnimationClips.Parse(file.ToJsonString(), sweepHits: true);
    }

    // Count Geonor's combo_01: four strikes, each naming the 80 % set (its GrantedEffectStatSets shares), from 0.36, 0.93, 1.56 and 2.15 s.
    [Fact]
    public void Who_steps_away_after_Geonors_first_strike_is_spared_the_other_three()
    {
        if (!Ready) return;
        const string geonor = "Metadata/Monsters/Baron/BaronBossHumanForm";
        var move = new BossMovePoe2("combo") { Effect = "MeleeAtAnimationSpeedBoss", Shape = BossShape.Melee };
        InstanceSessionPoe2 Combo() => Fight(Poe2Bosses.Load(Data("bosses.json")), geonor, move, Always(geonor, "combo_01"), x: 208, reach: 10);
        var stays = Losses(Combo());
        Assert.Equal([0.8, 0.8, 0.8, 0.8], stays.Select(l => l.Share));
        Assert.Equal([0.8], Losses(Combo(), leaves: 0).Select(l => l.Share));
    }

    // The Cultist Warrior's attack_01 (Act 1, G1_12): 70 % and 60 % of the hit, from 0.34 and 0.78 s.
    [Fact]
    public void Who_steps_away_after_a_Cultist_Warriors_first_strike_is_spared_the_second()
    {
        if (!Ready) return;
        const string warrior = "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxeAxe";
        InstanceSessionPoe2 Combo()
        {
            var v = new Poe2Monsters.Variety(warrior, 1, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: 8,
                MovementSpeed: 10, ObjectSize: 2, MaxAgroRange: 105, AttackEffect: GameServer.Core.Protocol.Poe2Build.Is101 ? 1614 : 1611);
            var m = new Poe2Monster(warrior, 1, 4, new MonsterObjectPoe2(206, 200, 20, MonsterObjectPoe2.BaseComponents), v, null,
                new Poe2Monsters.Attack(100, 100, 1500, 8, 1, 1));
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000), monsters: [m], random: new Random(1))
                { AnimationClips = Always(warrior, "attack_01") };
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        Assert.Equal([0.7, 0.6], Losses(Combo(), hit: 100).Take(2).Select(l => l.Share));
        Assert.Equal([0.7], Losses(Combo(), leaves: 0, hit: 100).Where(l => l.T < 1.5).Select(l => l.Share));
    }

    // Update 0.5.2 (the official notes): "Azmadi, the Faridun Prince's dashes can no longer hit twice".
    [Theory]
    [InlineData("GAChronoPrinceDash1")]
    [InlineData("GAChronoPrinceDash2")]
    [InlineData("GAChronoPrinceDashLong")]
    public void One_dash_of_Azmadi_hits_a_player_who_stays_in_it_once(string dash)
    {
        if (!Ready) return;
        var s = Fight(Poe2Bosses.Load(Data("bosses.json")), "Metadata/Monsters/Conquerors/Bosses/FaridunOlrothConquerorsBoss",
            Circle(dash, 1), Poe2AnimationClips.Load(Data("animation-clips.json")), x: 206);
        Assert.Single(Losses(s));
    }

    /// <summary>Over the game's data: every scripted move that hits in its own shape can strike a player straight ahead somewhere
    /// within the distance the boss uses it from.</summary>
    [Fact]
    public void Every_scripted_shape_can_strike_a_player_ahead()
    {
        if (!Ready) return;
        var (table, clips) = (Poe2Bosses.Load(Data("bosses.json")), Poe2AnimationClips.Load(Data("animation-clips.json")));
        var never = new SortedSet<string>(StringComparer.Ordinal);
        int measured = 0;
        foreach (string id in JsonNode.Parse(File.ReadAllText(Data("bosses.json")))!["bosses"]!.AsArray().Select(b => (string)b!["id"]!).Distinct())
        {
            if (table.Find(id) is not { } boss || InstanceSessionPoe2.BossScripts.Find(id) is not { } script) continue;
            foreach (var move in script.Phases.SelectMany(p => p.Moves))
            {
                if (boss.Skills.FirstOrDefault(k => k.Id == move.Effect) is not { GeometryShape: { } shape, Animation: { } key } skill) continue;
                if (clips.Swing(id, key, 1, null, (1, 0), (10, 0), 1, melee: false).Timing?.ContactAt is not { } strike) continue;
                measured++;
                int near = (int)Math.Max(6, move.MinCells), far = (int)Math.Min(60, move.MaxCells);
                var contact = Poe2GeometryAttack.StrikeAt(skill.Id, shape, null, 1, strike, near, far);
                if (!Enumerable.Range(near, Math.Max(1, far - near + 1)).Any(x => shape.Place((0, 0), (x, 0), 1, contact) is { } cast
                    && Poe2GeometryAttack.Contains(cast, (x, 0), Poe2ClientReach.Player.TargetingSize))) never.Add($"{boss.Name}:{skill.Id}");
            }
        }
        Assert.True(measured > 40, $"{measured} shapes measured");
        Assert.True(never.Count == 0, string.Join(" ", never));
    }
}
