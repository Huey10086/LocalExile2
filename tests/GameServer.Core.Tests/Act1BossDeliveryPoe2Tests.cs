using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Only these switch writers need exclusive access. Other boss and monster tests
// read the process-wide flags while ticking or constructing their sessions.

/// <summary>
/// How the Act 1 bosses' GeometryTrigger skills reach the client (Agents/docs/poe2-act1-bosses.md): the line shape, the
/// random direction, the jitter and the retrying placement of the client's GeometryTrigger action (0x141a0bc61,
/// 0x141a0ac06, 0x141a0b4ba, 0x141a0b042), and per boss what the server does at the trigger points: the Miller's Drowned,
/// the Brambleghast's vine cascade (S→C 0x1f9) and volatile trees (the spawner object, then the tree), the Rust King's
/// ring of soldiers and Candlemass's candle barrage. The rows are bosses.json's (spawned_objects.py, build 26744644).
/// </summary>
[Collection(SharedState.Name)]
public class Act1BossDeliveryPoe2Tests : SharedState
{
    static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    static GeometryTriggerData Row(int row, int waves, int durationMs, int shape, int origin, int outer, int inner, int arc, int direction,
        int mode, GeometryTriggerGenerator angle, GeometryTriggerGenerator distance, float exponent = 0, bool addOuter = false,
        int jitter = 0, bool noReach = false, bool retry = false, int effect = 1, string? effectId = "Part") =>
        new(row, effect, effectId, waves, durationMs, shape, origin, outer, inner, arc, direction, 0, mode, angle, distance, exponent, 0,
            addOuter, jitter, false, noReach, retry, [0, 0], 0, false);

    // GTAzmeriCarnivorousPlantVineCascade (530), GTManorGargoyleProjectileBarrage (500), GTSwollenMillerZombieSummon (492),
    // GTCarnivorousPlantBossVolatileTrees (533), RustKingBossSummonSkeletonsGT (357).
    static readonly GeometryTriggerData VineCascade = Row(530, 5, 1500, 3, 3, 106, 6, 0, 6, 2, new(1, false, 1, 0, 0), new(2, false, 1, 0, 0), addOuter: true);
    static readonly GeometryTriggerData CandleBarrage = Row(500, 100, 0, 3, 4, 140, 100, 0, 4, 3, new(1, false, 4, 0, 0), new(1, false, 1, 0, 0),
        exponent: 2, jitter: 15, noReach: true);
    static readonly GeometryTriggerData Drowned = Row(492, 10, 2000, 4, 2, 70, 25, 0, 7, 2, new(2, false, 1, 0, 0), new(1, false, 1, 0, 0), retry: true);
    static readonly GeometryTriggerData VolatileTrees = Row(533, 9, 0, 4, 4, 27, 7, 260, 6, 3, new(1, false, 1, 0, 0), new(2, false, 1, 0, 0),
        noReach: true, retry: true);
    static readonly GeometryTriggerData Soldiers = Row(357, 17, 0, 4, 2, 60, 55, 360, 2, 3, new(2, false, 1, 0, 0), new(3, false, 1, 0, 0), noReach: true);

    [Fact]
    public void The_vine_cascade_is_a_line_ahead_of_the_Brambleghast_a_fifth_of_its_length_a_wave()
    {
        Assert.True(VineCascade.Supported);
        // Origin 3 (his contact locator) stands at his cell; direction 6, his facing (+x).
        var run = new GeometryTriggerRun(VineCascade, caster: (100, 100), target: (130, 100), facing: (1, 0), new Random(2));
        for (int w = 0; w < 5; w++)
        {
            var p = Assert.Single(run.Wave(w));
            Assert.Equal(100 + (int)Math.Floor(w / 5.0 * 106 + 0.5), p.X);   // the wave's share × the length (no ½: +0x87 clear)
            Assert.InRange(p.Y, 97, 103);                                   // (a − ½) × the width 6 across
        }
    }

    [Fact]
    public void The_candle_barrage_is_centred_on_the_player_with_its_jitter()
    {
        Assert.True(CandleBarrage.Supported);
        var run = new GeometryTriggerRun(CandleBarrage, caster: (100, 100), target: (150, 100), facing: (1, 0), new Random(4));
        for (int w = 0; w < 20; w++)
        {
            var points = run.Wave(w);
            Assert.Equal(4, points.Count);                                  // the angle generator's count
            foreach (var p in points)
            {
                Assert.InRange(p.X, 150 - 70 - 4, 150 + 70 + 4);             // (√b − ½) × 140 along, ±√15 of jitter
                Assert.InRange(p.Y, 100 - 50 - 4, 100 + 50 + 4);             // (a − ½) × 100 across
            }
        }
    }

    [Fact]
    public void The_retrying_placement_draws_a_refused_point_again_and_keeps_only_reachable_ones()
    {
        Assert.True(Drowned.Supported);
        // Only 50 cells round the Miller are reachable: the random distance is drawn again (the angle, the wave's share,
        // is not random and stays), so every Drowned lands 25 to 50 cells out.
        var run = new GeometryTriggerRun(Drowned, caster: (100, 100), target: (120, 100), facing: (1, 0), new Random(7));
        int placed = 0;
        for (int w = 0; w < 10; w++)
        {
            foreach (var p in run.Wave(w, q => Distance(q, (100, 100)) <= 50))
            {
                placed++;
                Assert.InRange(Distance(p, (100, 100)), 24, 50);
            }
        }
        Assert.Equal(10, placed);
        // Nothing reachable: no point (the reachability test is kept: +0x92 clear).
        var none = new GeometryTriggerRun(Drowned, (100, 100), (120, 100), (1, 0), new Random(7));
        Assert.Empty(none.Wave(0, _ => false));
        // A row that skips the test takes every point on its last try (VolatileTrees, +0x92 set).
        var forced = new GeometryTriggerRun(VolatileTrees, (100, 100), (120, 100), (1, 0), new Random(7));
        Assert.Single(forced.Wave(0, _ => false));
    }

    [Fact]
    public void The_Rust_Kings_soldiers_stand_evenly_round_him_at_the_arenas_edge()
    {
        Assert.True(Soldiers.Supported);
        var run = new GeometryTriggerRun(Soldiers, caster: (300, 300), target: (320, 300), facing: (1, 0), new Random(1));
        var angles = new List<double>();
        for (int w = 0; w < 17; w++)
        {
            var p = Assert.Single(run.Wave(w));
            Assert.InRange(Distance(p, (300, 300)), 54, 61);                 // 60 down to 55 cells (distance type 3: 1 − t)
            angles.Add(Math.Atan2(p.Y - 300, p.X - 300));
        }
        Assert.Equal(17, angles.Select(a => Math.Round(a, 1)).Distinct().Count());   // a full turn, w / 17 apart
    }

    [Fact]
    public void Rows_with_what_is_not_decoded_stay_unplaced()
    {
        Assert.False((VineCascade with { Origin = 6 }).Supported);       // ahead by row +0x40: not without the row's +0x40
        Assert.True((VineCascade with { Origin = 6, Ahead = 9 }).Supported);
        Assert.False((VineCascade with { StatScaled = true }).Supported); // the Rust King's cascades
        Assert.False((VineCascade with { FollowsSpeed = true }).Supported); // the Putrid Wolf's icicles
        Assert.False((VineCascade with { Mode = 4 }).Supported);
        Assert.False((VineCascade with { Effect = -16843010, EffectId = null }).HasPart);   // Geonor's frost walls
    }

    // ---- The fights ---------------------------------------------------------------------------------------------------

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level = new(5, 40, 10, 10, 0, 0, 0);

    const string Generators = "\"angle\":{\"type\":%AT%,\"mirror\":false,\"count\":%AC%,\"growth\":0.0,\"step\":0},\"distance\":{\"type\":%DT%,\"mirror\":false,\"count\":1,\"growth\":0.0,\"step\":0}";

    static string Trigger(int row, int effect, string effectId, int waves, int durationMs, int shape, int origin, int outer, int inner, int arc,
        int direction, int mode, int angleType, int angleCount, int distanceType, float exponent = 0, bool addOuter = false, int jitter = 0,
        bool noReach = false, bool retry = false) =>
        $"{{\"row\":{row},\"effect\":{effect},\"effectId\":\"{effectId}\",\"waves\":{waves},\"durationMs\":{durationMs},\"shape\":{shape},"
        + $"\"origin\":{origin},\"outer\":{outer},\"inner\":{inner},\"arc\":{arc},\"direction\":{direction},\"turn\":0,\"mode\":{mode},"
        + Generators.Replace("%AT%", $"{angleType}").Replace("%AC%", $"{angleCount}").Replace("%DT%", $"{distanceType}")
        + $",\"exponent\":{exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"delayMs\":0,\"addOuter\":{(addOuter ? "true" : "false")},"
        + $"\"jitter\":{jitter},\"statScaled\":false,\"noReachCheck\":{(noReach ? "true" : "false")},\"retry\":{(retry ? "true" : "false")},"
        + "\"offset\":[0,0],\"randomOffset\":0,\"followsSpeed\":false}";

    static string Boss(string id, int row, string name, string skills) =>
        $"{{\"id\":\"{id}\",\"row\":{row},\"name\":\"{name}\",\"areas\":[{{\"area\":\"G1_1\",\"level\":5}}],\"killFlag\":null,\"bar\":true,\"skills\":[{skills}]}}";

    const string Melee = "{\"effect\":1199,\"id\":\"MeleeAtAnimationSpeedBoss\",\"active\":\"melee\",\"castMs\":1000,\"levels\":[[1,500,600]]}";

    static Poe2AnimationClips Clips(string variety, string ao, string key, string clip, int length, int[] contacts) => new(
        new Dictionary<string, Poe2AnimationClips.Variety>
        {
            [variety] = new([ao], false, true, new Dictionary<string, Poe2AnimationClips.Key> { [key] = new([new Poe2AnimationClips.Entry(clip)]) }),
        },
        new Dictionary<string, Poe2AnimationClips.Rig>
        {
            [ao] = new(null, new() { [clip] = new(length, new() { ["contact"] = contacts }) }),
        },
        []);

    static Poe2Monster Monster(Poe2Bosses table, string id, ushort row, int x, uint life, bool dormant = false)
    {
        string[] states = ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"];
        var v = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1,
            AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(v, Level);
        IReadOnlyList<GrantedSkillPoe2> skills = table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 5, attack) : [Poe2Monsters.Skill(attack!)];
        return new Poe2Monster(id, row, 5, new MonsterObjectPoe2(x, 200, life, v.Components, SharedStates: states, Skills: skills),
            v, Level, attack) { Dormant = dormant };
    }

    // A boss at (215, 200), the player at (200, 200), the boss using only `move`, with `adds` dormant monsters.
    static InstanceSessionPoe2 Fight(string json, string boss, BossMovePoe2 move, Poe2AnimationClips clips, string? add = null, int adds = 0,
        Func<int, int, bool>? walkable = null, BossMovePoe2? then = null)
    {
        var table = Poe2Bosses.Parse(json);
        var monsters = new List<Poe2Monster> { Monster(table, boss, 1, 215, 100000) };
        for (int n = 0; n < adds; n++) monsters.Add(Monster(table, add!, 2, 215, 50, dormant: true));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000, Skills: WarriorSkills),
            monsters: monsters, random: new Random(3), walkable: walkable, area: Poe2Areas.ById("G1_13_2")) { BossTable = table, AnimationClips = clips };
        session.OverrideBoss(boss, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = then is null ? [move with { CooldownSeconds = 1000 }] : [move with { CooldownSeconds = 1000 }, then] }] });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static List<(double T, byte[] M)> Run(InstanceSessionPoe2 s, double from, double to, double step = 0.01)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t <= to + 1e-9; t += step) foreach (var m in s.Tick(t)) sent.Add((t, m));
        return sent;
    }

    // The monsters 1..n woken between the times: when, and the cell they were woken at (before they walk).
    static Dictionary<int, (double T, (int X, int Y) Cell)> Woken(InstanceSessionPoe2 s, int n, double from, double to, double step = 0.01)
    {
        var woken = new Dictionary<int, (double, (int, int))>();
        for (double t = from; t <= to + 1e-9; t += step)
        {
            s.Tick(t).ToList();
            for (int k = 1; k <= n; k++)
                if (!woken.ContainsKey(k) && !s.IsDormant(k)) woken[k] = (t, s.MonsterCell(k, t));
        }
        return woken;
    }

    // The time of the boss's first action (its move's 0x1c8; the fight starts at the first tick, the move at the next decision).
    static double ActionAt(List<(double T, byte[] M)> sent) => sent.First(x => Is(x.M, 0x1c8)).T;

    static bool Is(byte[] m, ushort id) => BinaryPrimitives.ReadUInt16BigEndian(m) == id;
    // A 0x1f9's skill id (after the 13-byte object header).
    static uint TriggeredSkill(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13));

    static BossMovePoe2 MoveOf(BossScriptPoe2 script, string effect) => script.Phases.SelectMany(p => p.Moves).First(m => m.Effect == effect);

    [Fact]
    public void The_Miller_raises_ten_Drowned_round_him_over_two_seconds_from_his_roar()
    {
        string json = "{\"bosses\":[" + Boss(Act1BossScripts.Miller, 1, "The Bloated Miller", Melee
            + ",{\"effect\":1848,\"id\":\"SSMMillerZombieHoardSpawn\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6212,\"id\":\"GTSwollenMillerZombieSummon\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SummonMinion\",\"trigger\":"
            + Trigger(492, 1848, "SSMMillerZombieHoardSpawn", 10, 2000, 4, 2, 70, 25, 0, 7, 2, 2, 1, 1, retry: true) + "}") + "]}";
        var clips = Clips(Act1BossScripts.Miller, "Metadata/Monsters/SwollenMiller/SwollenMiller.ao", "SummonMinion", "get_angry_01", 2500, [928]);
        var move = MoveOf(Act1BossScripts.MillerScript, "GTSwollenMillerZombieSummon");
        Assert.Equal(20, Act1BossScripts.MillerScript.Adds.Single(a => a.Variety == Act1BossScripts.MillerDrowned).Count);           // two calls of ten
        var session = Fight(json, Act1BossScripts.Miller, move, clips, Act1BossScripts.MillerDrowned, adds: 12);
        Run(session, 0, 0.9);
        Assert.All(Enumerable.Range(1, 12), k => Assert.True(session.IsDormant(k)));   // none before the contact (928 ms)
        var woken = Woken(session, 12, 0.91, 3.5);
        Assert.Equal(10, woken.Count);                                                  // ten waves of one
        // From the roar's action (0.25 s) the contact at 928 ms, then one every 0.2 s.
        Assert.InRange(woken.Values.Min(w => w.T), 1.17, 1.19);
        Assert.InRange(woken.Values.Max(w => w.T), 2.97, 2.99);
        foreach (var (_, cell) in woken.Values) Assert.InRange(Distance(cell, (215, 200)), 24, 71);
    }

    // Two of the Miller's Drowned (object_size 2) were put at a wall's foot, walk value 1, and stood there for the whole
    // fight: the client's path search opens no cell whose value is not above the size.
    [Fact]
    public void A_summoned_monster_stands_where_it_has_room_to_walk()
    {
        string json = "{\"bosses\":[" + Boss(Act1BossScripts.Miller, 1, "The Bloated Miller", Melee
            + ",{\"effect\":1848,\"id\":\"SSMMillerZombieHoardSpawn\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6212,\"id\":\"GTSwollenMillerZombieSummon\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SummonMinion\",\"trigger\":"
            + Trigger(492, 1848, "SSMMillerZombieHoardSpawn", 10, 2000, 4, 2, 70, 25, 0, 7, 2, 2, 1, 1, retry: true) + "}") + "]}";
        var clips = Clips(Act1BossScripts.Miller, "Metadata/Monsters/SwollenMiller/SwollenMiller.ao", "SummonMinion", "get_angry_01", 2500, [928]);
        var session = Fight(json, Act1BossScripts.Miller, MoveOf(Act1BossScripts.MillerScript, "GTSwollenMillerZombieSummon"), clips,
            Act1BossScripts.MillerDrowned, adds: 12);
        // Stripes of five cells: room for size 3 (the value above it), then 3, which is walkable but too narrow.
        session.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, _) => x % 10 < 5 ? 3 : 4);

        var woken = Woken(session, 12, 0, 3.5);

        Assert.Equal(10, woken.Count);
        Assert.All(woken.Values, w => Assert.InRange(w.Cell.X % 10, 5, 9));
    }

    // look-join5, the Miller behind his own Drowned: the server's search found no way, yet he was told to walk four times a second. The
    // client's object, a cell beside the estimate, did find one and walked off alone, up to 11 cells, until the settle drew it back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_boss_without_a_way_is_not_told_to_walk(bool way)
    {
        string json = "{\"bosses\":[" + Boss(Act1BossScripts.Miller, 1, "The Bloated Miller", Melee
            + ",{\"effect\":1848,\"id\":\"SSMMillerZombieHoardSpawn\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6212,\"id\":\"GTSwollenMillerZombieSummon\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SummonMinion\",\"trigger\":"
            + Trigger(492, 1848, "SSMMillerZombieHoardSpawn", 10, 2000, 4, 2, 70, 25, 0, 7, 2, 2, 1, 1, retry: true) + "}") + "]}";
        var clips = Clips(Act1BossScripts.Miller, "Metadata/Monsters/SwollenMiller/SwollenMiller.ao", "SummonMinion", "get_angry_01", 2500, [928]);
        var session = Fight(json, Act1BossScripts.Miller, MoveOf(Act1BossScripts.MillerScript, "GTSwollenMillerZombieSummon"), clips, walkable: (_, _) => true);
        // The server's own way is free either way; the client's search has room only on the cell he stands on.
        session.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => way || (x, y) == (215, 200) ? 30 : 1);
        var walks = new List<string>();
        session.MonsterTrace = line => { if (line.StartsWith("move ") && line.Split(' ')[2] != "0,0") walks.Add(line); };

        Run(session, 0, 12);

        if (way) Assert.NotEmpty(walks);
        else Assert.Empty(walks);
        Assert.Equal(way, session.MonsterCell(0, 12) != (215, 200));
    }

    // The client places a trigger's point only where every cell of the straight line from the origin is walkable
    // (0x141d1d070): not on the ground behind a wall.
    [Fact]
    public void No_Drowned_rises_behind_a_wall()
    {
        string json = "{\"bosses\":[" + Boss(Act1BossScripts.Miller, 1, "The Bloated Miller", Melee
            + ",{\"effect\":1848,\"id\":\"SSMMillerZombieHoardSpawn\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6212,\"id\":\"GTSwollenMillerZombieSummon\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SummonMinion\",\"trigger\":"
            + Trigger(492, 1848, "SSMMillerZombieHoardSpawn", 10, 2000, 4, 2, 70, 25, 0, 7, 2, 2, 1, 1, retry: true) + "}") + "]}";
        var clips = Clips(Act1BossScripts.Miller, "Metadata/Monsters/SwollenMiller/SwollenMiller.ao", "SummonMinion", "get_angry_01", 2500, [928]);
        // He stands at x 215; the wall is three cells thick, with open ground behind it.
        var session = Fight(json, Act1BossScripts.Miller, MoveOf(Act1BossScripts.MillerScript, "GTSwollenMillerZombieSummon"), clips,
            Act1BossScripts.MillerDrowned, adds: 12, walkable: (x, _) => x is < 230 or > 232);

        var woken = Woken(session, 12, 0, 3.5);

        Assert.InRange(woken.Count, 5, 9);   // the waves that turn towards the wall find no point
        Assert.All(woken.Values, w => Assert.InRange(w.Cell.X, 145, 229));
    }

    const string Brambleghast = Act1BossScripts.Brambleghast;

    [Fact]
    public void The_Brambleghasts_vine_cascade_runs_its_part_on_the_client_at_five_points_ahead_of_him()
    {
        string json = "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
            + ",{\"effect\":6242,\"id\":\"GTAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectFire\",\"cooldownMs\":16500,\"trigger\":"
            + Trigger(530, 3577, "GAAzmeriCarnivorousPlantVineCascade", 5, 1500, 3, 3, 106, 6, 0, 6, 2, 1, 1, 2, addOuter: true) + "}"
            + ",{\"effect\":3577,\"id\":\"GAAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_attack\",\"castMs\":1000,\"levels\":[[1,0,0]],\"multiplier\":2500}") + "]}";
        var clips = Clips(Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/CarnivorousPlantEater.ao", "SpellAreaOfEffectFire",
            "root_cascade_01", 4166, [921]);
        var move = MoveOf(Act1BossScripts.BrambleghastScript, "GTAzmeriCarnivorousPlantVineCascade");
        var session = Fight(json, Brambleghast, move, clips);
        var sent = Run(session, 0, 3);
        var parts = sent.Where(x => Is(x.M, InstanceSkillsPoe2.TriggeredActionId)).ToList();
        Assert.Equal(5, parts.Count);                                    // five waves of one vine eruption
        Assert.All(parts, x => Assert.Equal(0x104u, TriggeredSkill(x.M)));   // the GA's Actor skill id (third skill)
        double start = ActionAt(sent);
        Assert.InRange(parts[0].T - start, 0.91, 0.94);                  // the clip's contact, then every 0.3 s
        Assert.InRange(parts[4].T - start, 2.11, 2.14);
        // The first vine erupts at his cell, next to the player: it hits.
        Assert.Contains(sent, x => Is(x.M, InstanceSkillsPoe2.ActionHitId));
    }

    [Fact]
    public void Without_the_switch_the_cascade_sends_no_triggered_action_but_still_hits()
    {
        bool previous = Act1BossScripts.TriggeredPartActions;
        try
        {
            Act1BossScripts.TriggeredPartActions = false;
            string json = "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
                + ",{\"effect\":6242,\"id\":\"GTAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectFire\",\"trigger\":"
                + Trigger(530, 3577, "GAAzmeriCarnivorousPlantVineCascade", 5, 1500, 3, 3, 106, 6, 0, 6, 2, 1, 1, 2, addOuter: true) + "}"
                + ",{\"effect\":3577,\"id\":\"GAAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_attack\",\"castMs\":1000,\"levels\":[[1,0,0]]}") + "]}";
            var clips = Clips(Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/CarnivorousPlantEater.ao", "SpellAreaOfEffectFire",
                "root_cascade_01", 4166, [921]);
            var sent = Run(Fight(json, Brambleghast, MoveOf(Act1BossScripts.BrambleghastScript, "GTAzmeriCarnivorousPlantVineCascade"), clips), 0, 3);
            Assert.DoesNotContain(sent, x => Is(x.M, InstanceSkillsPoe2.TriggeredActionId));
            Assert.Contains(sent, x => Is(x.M, InstanceSkillsPoe2.ActionHitId));
        }
        finally { Act1BossScripts.TriggeredPartActions = previous; }
    }

    const string Spawner = "Metadata/Monsters/CarnivorousPlantEater/OldForest/TreeVolatileSpawner";

    [Fact]
    public void The_Brambleghasts_volatile_trees_grow_from_a_server_spawner_and_stand_up_when_its_clip_ends()
    {
        string json = "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
            + ",{\"effect\":6246,\"id\":\"GTCarnivorousPlantBossVolatileTrees\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectLightning\",\"trigger\":"
            + Trigger(533, 5943, "SOCarnivorousPlantBossVolatileTrees", 9, 0, 4, 4, 27, 7, 260, 6, 3, 1, 1, 2, noReach: true, retry: true) + "}"
            + ",{\"effect\":5943,\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"active\":\"spawn_object\",\"castMs\":1000,\"levels\":[[1,0,0]],\"spawn\":"
            + "{\"row\":74,\"placement\":4,\"orientation\":7,\"serverSpawns\":true,\"objects\":[{\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"type\":\"" + Spawner
            + "\",\"components\":[\"Positioned\",\"Animated\",\"Preload\"],\"sharedStates\":[],\"sharedTimers\":0,"
            + "\"model\":\"Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarnivorousPlantEater/volatile_root.ao\",\"clip\":\"seed_drop_01\",\"clipMs\":4000,\"contactMs\":[]}]}}") + "]}";
        var clips = Clips(Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/CarnivorousPlantEater.ao", "SpellAreaOfEffectLightning",
            "wall_02", 5766, [2700, 2700, 3600, 3600, 4725, 4725]);
        var move = MoveOf(Act1BossScripts.BrambleghastScript, "GTCarnivorousPlantBossVolatileTrees");
        var session = Fight(json, Brambleghast, move, clips, Act1BossScripts.VolatileOrchard, adds: 6);
        var sent = Run(session, 0, 6);
        var spawners = sent.Where(x => Is(x.M, 0x2f7) && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(13)) == InstanceEntities.ObjectTypeHash(Spawner)).ToList();
        Assert.Equal(6, spawners.Count);                                 // one per contact of wall_02 (mode 3)
        double start = ActionAt(sent);
        Assert.InRange(spawners[0].T - start, 2.69, 2.72);
        Assert.All(Enumerable.Range(1, 6), k => Assert.True(session.IsDormant(k)));   // the trees wait for seed_drop_01 (4 s)
        var trees = Woken(session, 6, 6.01, 10);
        Assert.Equal(6, trees.Count);
        Assert.InRange(trees.Values.Min(w => w.T) - start, 6.69, 6.72);  // the first spawner's clip over
        foreach (var (_, cell) in trees.Values) Assert.InRange(Distance(cell, (200, 200)), 6, 28);   // 7–27 cells from the player
    }

    [Fact]
    public void The_Rust_King_raises_a_soldier_at_each_contact_of_his_summon_on_a_ring_round_him()
    {
        bool recorded = RustKingRecordedPoe2.Enabled;      // the guides' script: one army of soldiers only (the recorded one: BossesRecordedPoe2Tests)
        RustKingRecordedPoe2.Enabled = false;
        using var back = new After(() => RustKingRecordedPoe2.Enabled = recorded);
        const string king = Act1BossScripts.RustKing;
        string json = "{\"bosses\":[" + Boss(king, 1, "The Rust King", Melee
            + ",{\"effect\":1920,\"id\":\"RustKingBossSummonSkeleton\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6905,\"id\":\"RustKingBossSummonSkeletonsGT\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"RainOfArrows\",\"trigger\":"
            + Trigger(357, 1920, "RustKingBossSummonSkeleton", 17, 0, 4, 2, 60, 55, 360, 2, 3, 2, 1, 3, noReach: true) + "}") + "]}";
        int[] contacts = [690, 690, 800, 910, 1020, 1130, 1240, 1360, 1470, 1580, 1690, 1800, 1910, 2030, 2140, 2250, 2360, 2470];
        var clips = Clips(king, "Metadata/Monsters/RustKing/TheRustKing.ao", "RainOfArrows", "sword_summon_01", 3000, contacts);
        var move = MoveOf(Act1BossScripts.RustKingScript, "RustKingBossSummonSkeletonsGT");
        Assert.Equal(17, Act1BossScripts.RustKingScript.Adds.First().Count);
        var session = Fight(json, king, move, clips, Act1BossScripts.RustKingSoldier, adds: 20);
        var woken = Woken(session, 20, 0, 3);
        Assert.Equal(17, woken.Count);                                   // 17 waves on the clip's first 17 contacts
        foreach (var (_, cell) in woken.Values) Assert.InRange(Distance(cell, (215, 200)), 54, 61);
    }

    [Fact]
    public void A_soldier_placed_in_a_wall_stands_on_the_nearest_walkable_cell()
    {
        const string king = Act1BossScripts.RustKing;
        string json = "{\"bosses\":[" + Boss(king, 1, "The Rust King", Melee
            + ",{\"effect\":1920,\"id\":\"RustKingBossSummonSkeleton\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6905,\"id\":\"RustKingBossSummonSkeletonsGT\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"RainOfArrows\",\"trigger\":"
            + Trigger(357, 1920, "RustKingBossSummonSkeleton", 17, 0, 4, 2, 60, 55, 360, 2, 3, 2, 1, 3, noReach: true) + "}") + "]}";
        var clips = Clips(king, "Metadata/Monsters/RustKing/TheRustKing.ao", "RainOfArrows", "sword_summon_01", 3000, [690]);
        // Walkable within 58 cells of the king: the ring at 55–60 is partly in the wall.
        var session = Fight(json, king, MoveOf(Act1BossScripts.RustKingScript, "RustKingBossSummonSkeletonsGT"), clips,
            Act1BossScripts.RustKingSoldier, adds: 2, walkable: (x, y) => Distance((x, y), (215, 200)) <= 58);
        Run(session, 0, 1.5);
        int k = Assert.Single(Enumerable.Range(1, 2), j => !session.IsDormant(j));
        Assert.True(Distance(session.MonsterCell(k, 1.5), (215, 200)) <= 58);
    }

    [Fact]
    public void Candlemass_fires_four_candles_at_each_contact_of_his_barrage_and_they_hit_where_they_land()
    {
        const string boss = Act1BossScripts.Candlemass;
        string json = "{\"bosses\":[" + Boss(boss, 1, "Candlemass", Melee
            + ",{\"effect\":2395,\"id\":\"MMSManorGargoyleCandleProjectile\",\"active\":\"monster_mortar\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6106,\"id\":\"GTManorGargoyleProjectileBarrage\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectFire\",\"trigger\":"
            + Trigger(500, 2395, "MMSManorGargoyleCandleProjectile", 100, 0, 3, 4, 140, 100, 0, 4, 3, 1, 4, 1, exponent: 2, jitter: 15, noReach: true) + "}") + "]}";
        int[] contacts = [.. Enumerable.Range(0, 20).Select(n => 2067 + 100 * n)];
        var clips = Clips(boss, "Metadata/Monsters/Gargoyle/GargoyleBoss/ManorGargoyleBoss.ao", "SpellAreaOfEffectFire", "crouch_forward_01", 5066, contacts);
        var move = MoveOf(Act1BossScripts.CandlemassScript, "GTManorGargoyleProjectileBarrage");
        var session = Fight(json, boss, move, clips);
        var sent = Run(session, 0, 9);
        var candles = sent.Where(x => Is(x.M, InstanceSkillsPoe2.TriggeredActionId)).ToList();
        Assert.Equal(80, candles.Count);                                 // 20 contacts × 4
        Assert.All(candles, x => Assert.Equal(0x103u, TriggeredSkill(x.M)));   // MMSManorGargoyleCandleProjectile
        Assert.InRange(candles[0].T - ActionAt(sent), 2.05, 2.08);
    }

    static string TreesJson() => "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
        + ",{\"effect\":6246,\"id\":\"GTCarnivorousPlantBossVolatileTrees\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectLightning\",\"trigger\":"
        + Trigger(533, 5943, "SOCarnivorousPlantBossVolatileTrees", 9, 0, 4, 4, 27, 7, 260, 6, 3, 1, 1, 2, noReach: true, retry: true) + "}"
        + ",{\"effect\":5943,\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"active\":\"spawn_object\",\"castMs\":1000,\"levels\":[[1,0,0]],\"spawn\":"
        + "{\"row\":74,\"placement\":4,\"orientation\":7,\"serverSpawns\":true,\"objects\":[{\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"type\":\"" + Spawner
        + "\",\"components\":[\"Positioned\",\"Animated\",\"Preload\"],\"sharedStates\":[],\"sharedTimers\":0,"
        + "\"model\":\"Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarnivorousPlantEater/volatile_root.ao\",\"clip\":\"seed_drop_01\",\"clipMs\":4000,\"contactMs\":[]}]}}") + "]}";

    [Fact]
    public void A_vine_cascade_keeps_the_way_it_began_with_when_the_player_goes_round_him()
    {
        string json = "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
            + ",{\"effect\":6242,\"id\":\"GTAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectFire\",\"cooldownMs\":16500,\"trigger\":"
            + Trigger(530, 3577, "GAAzmeriCarnivorousPlantVineCascade", 5, 1500, 3, 3, 106, 6, 0, 6, 2, 1, 1, 2, addOuter: true) + "}"
            + ",{\"effect\":3577,\"id\":\"GAAzmeriCarnivorousPlantVineCascade\",\"active\":\"geometry_attack\",\"castMs\":1000,\"levels\":[[1,0,0]],\"multiplier\":2500}") + "]}";
        var clips = Clips(Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/CarnivorousPlantEater.ao", "SpellAreaOfEffectFire", "root_cascade_01", 4166, [921]);
        // The player goes to a cell at a time; what is emitted when and where, and when the player is hurt.
        (string[] Waves, double[] Hurt) Run(double at, int x, int y)
        {
            var s = Fight(json, Brambleghast, MoveOf(Act1BossScripts.BrambleghastScript, "GTAzmeriCarnivorousPlantVineCascade"), clips);
            var waves = new List<string>();
            var hurt = new List<double>();
            for (int k = 0; k < 300; k++)
            {
                double t = k * 0.01;
                int life = s.PlayerLife;
                if (Math.Abs(t - at) < 0.005) s.Walk.Place(x, y, t);
                foreach (var m in s.Tick(t)) if (Is(m, InstanceSkillsPoe2.TriggeredActionId)) waves.Add($"{t:0.00} {Convert.ToHexString(m.AsSpan(17))}");
                if (s.PlayerLife != life) hurt.Add(Math.Round(t, 2));
            }
            return ([.. waves], [.. hurt]);
        }
        var stands = Run(9, 0, 0);
        Assert.Equal(5, stands.Waves.Length);
        // Behind him or beside him after the first wave, and already during the windup: the points stay in the old line.
        foreach (var (at, x, y) in new[] { (1.3, 230, 200), (1.3, 215, 230), (0.6, 215, 230) })
        {
            var round = Run(at, x, y);
            Assert.Equal(stands.Waves, round.Waves);
            Assert.Empty(round.Hurt);
        }
        // The third, fourth and fifth point of the line, 21 cells apart: the wave strikes whoever stands on its own.
        foreach (var (x, wave) in new[] { (173, 2), (151, 3), (130, 4) })
        {
            var on = Run(1.3, x, 200);
            Assert.Equal(stands.Waves, on.Waves);
            Assert.Equal([double.Parse(stands.Waves[wave].Split(' ')[0], System.Globalization.CultureInfo.CurrentCulture)], on.Hurt);
        }
    }

    [Theory]
    [InlineData(99, 0, "AAAAAA", 6)]
    [InlineData(4.5, 1, "AAAAAA", 6)]                                    // a tree not grown yet cannot be struck
    [InlineData(7.5, 1, "xAAAAA", 6)]                                    // a grown one dies alone
    [InlineData(4.5, 0, "......", 4)]                                    // his death ends the growth, and the last two never start
    [InlineData(7.5, 0, "AA....", 6)]                                    // the two grown stay, the four growing never stand up
    public void The_growing_trees_hang_on_the_Brambleghast_and_the_grown_ones_on_themselves(double at, int struck, string after, int spawners)
    {
        var clips = Clips(Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/CarnivorousPlantEater.ao", "SpellAreaOfEffectLightning", "wall_02", 5766, [2700, 2700, 3600, 3600, 4725, 4725]);
        string json = "{\"bosses\":[" + Boss(Brambleghast, 1, "The Brambleghast", Melee
            + ",{\"effect\":6246,\"id\":\"GTCarnivorousPlantBossVolatileTrees\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectLightning\",\"trigger\":"
            + Trigger(533, 5943, "SOCarnivorousPlantBossVolatileTrees", 9, 0, 4, 4, 27, 7, 260, 6, 3, 1, 1, 2, noReach: true, retry: true) + "}"
            + ",{\"effect\":5943,\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"active\":\"spawn_object\",\"castMs\":1000,\"levels\":[[1,0,0]],\"spawn\":"
            + "{\"row\":74,\"placement\":4,\"orientation\":7,\"serverSpawns\":true,\"objects\":[{\"id\":\"SOCarnivorousPlantBossVolatileTrees\",\"type\":\"" + Spawner
            + "\",\"components\":[\"Positioned\",\"Animated\",\"Preload\"],\"sharedStates\":[],\"sharedTimers\":0,"
            + "\"model\":\"Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarnivorousPlantEater/volatile_root.ao\",\"clip\":\"seed_drop_01\",\"clipMs\":4000,\"contactMs\":[]}]}}") + "]}";
        var s = Fight(json, Brambleghast, MoveOf(Act1BossScripts.BrambleghastScript, "GTCarnivorousPlantBossVolatileTrees"), clips, Act1BossScripts.VolatileOrchard, adds: 6);
        int made = 0, gone = 0;
        for (int k = 0; k < 1300; k++)
        {
            double t = k * 0.01;
            if (Math.Abs(t - at) < 0.005) s.DamageMonsterQuietly(struck, 10_000_000, t).ToList();
            foreach (var m in s.Tick(t))
            {
                if (Is(m, 0x2f7) && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)) == InstanceEntities.ObjectTypeHash(Spawner)) made++;
                if (Is(m, InstanceProtocolPoe2.RemoveObjectId)) gone++;
            }
        }
        Assert.Equal(after, string.Join("", Enumerable.Range(1, 6).Select(k => s.IsDormant(k) ? '.' : s.MonsterLife(k) == 0 ? 'x' : 'A')));
        Assert.Equal((spawners, spawners), (made, gone));               // no spawner is left standing
    }

    static string KingJson() => "{\"bosses\":[" + Boss(Act1BossScripts.RustKing, 1, "The Rust King", Melee
        + ",{\"effect\":1920,\"id\":\"RustKingBossSummonSkeleton\",\"active\":\"summon_specific_monsters_on_target\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
        + ",{\"effect\":6905,\"id\":\"RustKingBossSummonSkeletonsGT\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"RainOfArrows\",\"trigger\":"
        + Trigger(357, 1920, "RustKingBossSummonSkeleton", 17, 0, 4, 2, 60, 55, 360, 2, 3, 2, 1, 3, noReach: true) + "}") + "]}";

    [Theory]
    [InlineData(5, 0.01, 5)]
    [InlineData(0, 0.01, 0)]
    [InlineData(20, 0.01, 17)]
    [InlineData(20, 0.25, 17)]                                           // two or three contacts in one tick
    [InlineData(20, 1.0, 17)]
    public void The_Rust_King_wakes_each_soldier_once_and_goes_on_to_his_next_move(int soldiers, double step, int woken)
    {
        bool recorded = RustKingRecordedPoe2.Enabled;      // the guides' script, whose one summons wakes a soldier a contact
        RustKingRecordedPoe2.Enabled = false;
        using var back = new After(() => RustKingRecordedPoe2.Enabled = recorded);
        const string king = Act1BossScripts.RustKing;
        int[] contacts = [690, 690, 800, 910, 1020, 1130, 1240, 1360, 1470, 1580, 1690, 1800, 1910, 2030, 2140, 2250, 2360, 2470];
        var summon = MoveOf(Act1BossScripts.RustKingScript, "RustKingBossSummonSkeletonsGT");
        var s = Fight(KingJson(), king, summon, Clips(king, "Metadata/Monsters/RustKing/TheRustKing.ao", "RainOfArrows", "sword_summon_01", 3000, contacts), Act1BossScripts.RustKingSoldier, adds: soldiers,
            then: new("Swing") { Effect = "MeleeAtAnimationSpeedBoss", FirstAfterSeconds = 2, Shape = BossShape.Circle, RadiusCells = 30, MaxCells = 100, ActionSeconds = 1, DelaySeconds = 0.5 });
        var made = new Dictionary<uint, int>();
        var actions = new List<double>();
        for (int k = 0; k * step < 12; k++)
            foreach (var m in s.Tick(k * step))
            {
                uint id = m.Length > 6 ? BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) : 0;
                if (Is(m, 0x2f7) && id > 0x1001) made[id] = made.GetValueOrDefault(id) + 1;
                if (Is(m, 0x1c8) && id == 0x1001) actions.Add(k * step);
            }
        Assert.Equal(woken, made.Count);
        Assert.All(made.Values, n => Assert.Equal(1, n));
        Assert.Equal(woken, Enumerable.Range(1, soldiers).Count(k => !s.IsDormant(k)));
        Assert.True(actions.Count > 2, string.Join(' ', actions));
        Assert.True(actions[1] - actions[0] >= (soldiers == 0 ? 1 : 3) - 1e-6);     // the summon's clip first; with nobody to call he swings at once
    }

    [Fact]
    public void Every_candle_lands_where_it_was_sent_though_the_player_moves_between_the_groups()
    {
        const string boss = Act1BossScripts.Candlemass;
        string json = "{\"bosses\":[" + Boss(boss, 1, "Candlemass", Melee
            + ",{\"effect\":2395,\"id\":\"MMSManorGargoyleCandleProjectile\",\"active\":\"monster_mortar\",\"castMs\":1000,\"levels\":[[1,0,0]]}"
            + ",{\"effect\":6106,\"id\":\"GTManorGargoyleProjectileBarrage\",\"active\":\"geometry_trigger\",\"castMs\":1000,\"levels\":[[1,0,0]],\"animation\":\"SpellAreaOfEffectFire\",\"trigger\":"
            + Trigger(500, 2395, "MMSManorGargoyleCandleProjectile", 100, 0, 3, 4, 140, 100, 0, 4, 3, 1, 4, 1, exponent: 2, jitter: 15, noReach: true) + "}") + "]}";
        // Two groups of four, 0.2 s apart; the player goes to a cell between them.
        (List<(double T, int X, int Y)> Sent, List<double> Hurt) Run(int x, int y)
        {
            var s = Fight(json, boss, MoveOf(Act1BossScripts.CandlemassScript, "GTManorGargoyleProjectileBarrage"), Clips(boss, "Metadata/Monsters/Gargoyle/GargoyleBoss/ManorGargoyleBoss.ao", "SpellAreaOfEffectFire", "crouch_forward_01", 5066, [2067, 2267]));
            var sent = new List<(double, int, int)>();
            var hurt = new List<double>();
            for (int k = 0; k < 700; k++)
            {
                double t = k * 0.01;
                int life = s.PlayerLife;
                if (k == 240) s.Walk.Place(x, y, t);
                foreach (var m in s.Tick(t).Where(m => Is(m, InstanceSkillsPoe2.TriggeredActionId))) sent.Add((t, (m[25] & 0x3f) << 8 | m[26], (m[27] & 0x3f) << 8 | m[28]));
                if (s.PlayerLife != life) hurt.Add(t);
            }
            return (sent, hurt);
        }
        var stays = Run(200, 200);
        Assert.Equal([4, 4], stays.Sent.GroupBy(c => Math.Round(c.T, 1)).Select(g => g.Count()));
        var away = Run(260, 260);
        Assert.Equal(stays.Sent, away.Sent);
        Assert.Empty(away.Hurt);
        double second = stays.Sent[^1].T;
        foreach (var c in stays.Sent)
        {
            var under = Run(c.X, c.Y);
            Assert.Equal(stays.Sent, under.Sent);
            Assert.True(under.Hurt.Count > 0, $"{c}");
            Assert.All(under.Hurt, t => Assert.True(t > second));       // the first group is still in the air when the second starts
            Assert.True(under.Hurt.Count <= stays.Sent.Count(o => Distance((o.X, o.Y), (c.X, c.Y)) <= 25), $"{c} {under.Hurt.Count}");
        }
    }
    sealed class After(Action act) : IDisposable { public void Dispose() => act(); }
}
