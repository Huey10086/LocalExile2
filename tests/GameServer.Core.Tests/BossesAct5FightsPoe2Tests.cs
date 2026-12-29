using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The fights of Act 5 (PORTING-POE2.md, "Act 5, boss by boss") on hand-made records: Odyg's opening and the way his
/// charge burns, Ursea's cuts and The Unwanted, the Vermin Lord, who strikes where he faces, and the blows of the others.</summary>
// (BossTapers = false: these scenes count the life each hit leaves, or kill in one blow, within a fight's first six seconds; the taper has its own tests, BossSharedPoe2Tests.)
public class BossesAct5FightsPoe2Tests
{
    const string Odyg = "Metadata/Monsters/TwilightOrder/TwilightOrderHarbourGuard/HarbourGuardBoss";
    const string Ursea = "Metadata/Monsters/MidWifeandBaby/Midwife/MidwifeBoss";
    const string Rat = "Metadata/Monsters/RatKing/RatKing";
    const string Ao = "Metadata/Monsters/Test/Boss.ao";

    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);

    sealed record Skill(string Id, string Active, string? Key = null, int Cooldown = 0, Poe2BossesLate.SkillClip? Clip = null, string? Geometry = null, string[]? Flags = null,
        string? Stats = null, int Number = 0);

    static string Shape(int shape, int origin, int from, int to, int ahead, int radius, int width) =>
        $$"""{"row":1,"shape":{{shape}},"origin":{{origin}},"from":{{from}},"to":{{to}},"ahead":{{ahead}},"radius":{{radius}},"width":{{width}},"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"expandIsSpeed":false,"followsSpeed":false,"sweep":1}""";

    static readonly string[] KeepsFacing = ["action_do_not_face_target"];

    // The boss 1000 units of life, 'reach' cells of attack distance, 'far' cells to the player's right.
    static InstanceSessionPoe2 Fight(string id, int reach, int far, Skill[] skills, Dictionary<string, Poe2AnimationClips.Clip> clips, Dictionary<string, string> acts, bool child = false, int seed = 1, Poe2Monster? daemon = null)
    {
        string Row(Skill s, int n) => $$"""{"effect":{{100 + n}},"id":"{{s.Id}}","active":"{{s.Active}}","castMs":1000,"levels":[[1,{{500 + n}},{{600 + n}}]],"cooldownMs":{{s.Cooldown}}"""
            + (s.Key is null ? "" : $$""","animation":"{{s.Key}}" """) + (s.Number == 0 ? "" : $$""","skillId":{{s.Number}}""") + (s.Geometry is null ? "" : $$""","geometry":{{s.Geometry}}""")
            + (s.Stats is null ? "" : $$""","stats":{{s.Stats}}""") + (s.Flags is null ? "" : $$""","flags":["{{string.Join("\",\"", s.Flags)}}"]""") + "}";
        string Bosses(string who, string rows) => $$"""{"id":"{{who}}","row":2744,"name":"Boss","areas":[{"area":"G5_1","level":2}],"bar":true,"lifeMultiplier":100,"damageMultiplier":100,"skills":[{{rows}}]}""";
        var table = Poe2Bosses.Parse($$"""{"bosses":[{{Bosses(id, string.Join(",", skills.Select(Row)))}}]}""");
        var record = new Poe2BossesLate.Boss(id, 1, id, [new("G5_1", "Act 5", 60, "act5")], AttackDistance: [0, reach],
            Skills: [.. skills.Select(s => new Poe2BossesLate.Skill(s.Id, 1, s.Active, s.Key, s.Clip?.Clip, s.Clip?.Ms, null, s.Cooldown, s.Cooldown > 0 ? 1 : 0,
                [new(s.Id, 1, 0, s.Active == "geometry_spell" ? new() { ["physical"] = [0.8, 1.2] } : null)], s.Clip is { } c ? [c] : null))]);
        string[] states = ["boss_life_bar", "first_aggro", "dead", "belly_epk", "gave_birth"];
        Poe2Monster Made(string who, int x, uint life, bool dormant)
        {
            var variety = new Poe2Monsters.Variety(who, 2744, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states, Name: "Boss", AttackSpeed: 1500,
                MaximumAttackDistance: reach, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 90, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
            var attack = Poe2Monsters.AttackOf(variety, Level2)!;
            return new Poe2Monster(who, 2744, 2, new MonsterObjectPoe2(x, 200, life, variety.Components, SharedStates: states,
                Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 2, attack)), variety, Level2, attack) { Dormant = dormant };
        }
        Poe2Monster[] monsters = child ? [Made(id, 200 + far, 1000, false), Made(InstanceSessionPoe2.Unwanted, 200 + far, 50, true)] : [Made(id, 200 + far, 1000, false)];
        if (daemon is not null) monsters = [.. monsters, daemon];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed))
        {
            BossTapers = false, BossTable = table, GroundEffectsEnabled = true, AllClipMoves = true, LaserSpots = true,
            AnimationClips = new(new Dictionary<string, Poe2AnimationClips.Variety>
                { [id] = new([Ao], false, true, acts.ToDictionary(a => a.Key, a => new Poe2AnimationClips.Key([new Poe2AnimationClips.Entry(a.Value)]))) },
                new Dictionary<string, Poe2AnimationClips.Rig> { [Ao] = new(null, clips) }, [])
                { TableCharges = new Dictionary<string, Poe2AnimationClips.TableCharge> { ["27"] = new(true, 1200, 10) } },
        };
        session.OverrideBoss(id, InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, [Level2, Level2])));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // What the first monster does and when: the place of the skill each of its 0x1c8 names.
    static List<(double At, int Skill)> Watch(InstanceSessionPoe2 s, double from, double to, Action<double>? each = null)
    {
        var seen = new List<(double, int)>();
        uint id = s.MonsterId(0);
        for (double t = from; t <= to + 1e-9; t += 0.05)
        {
            foreach (var m in s.Tick(t))
                if (m.Length > 12 && m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff) && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id)
                    seen.Add((t, (int)(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId)));
            each?.Invoke(t);
        }
        return seen;
    }

    // ---- The Vermin Lord ------------------------------------------------------------------------------------------------

    static Poe2AnimationClips.Clip Swing(float aside) => new(1900, Patterns:
        [new("Rectangle", "Forward", 0, 0, 475, 140, 1, [0, 0], [aside, 0], [[0.4, 0], [0.5, 1]])]);

    static InstanceSessionPoe2 RatFight(int far = 25) => Fight(Rat, 50, far,
        [
            new("MAASRatKingMeleeCentre", "melee", "BossAttack1", Clip: new("attack_06", 1900), Flags: KeepsFacing),
            new("MAASRatKingMeleeLeft", "melee", "BossAttack2", Clip: new("attack_05", 1900), Flags: KeepsFacing),
            new("MAASRatKingMeleeRight", "melee", "BossAttack3", Clip: new("attack_04", 1900), Flags: KeepsFacing),
            new("EASLeftTurn90", "empty_action_spell", "SpellNovaFire", Clip: new("turn_left_90_02", 2500), Flags: KeepsFacing),
            new("EASRightTurn90", "empty_action_spell", "SpellNovaLightning", Clip: new("turn_right_90_02", 2500), Flags: KeepsFacing),
            new("EASLeftTurn180", "empty_action_spell", "SpellNovaCold", Clip: new("slam_turn_180_01", 2566, null, new() { ["contact"] = [1537] },
                new() { ["contact"] = [[-23.5f, 111.6f]] }), Flags: KeepsFacing),
            new("GARatKingTurnSlam", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 36, 0)),
        ],
        new() { ["attack_06"] = Swing(0), ["attack_05"] = Swing(100), ["attack_04"] = Swing(-100), ["turn_left_90_02"] = new(2500), ["turn_right_90_02"] = new(2500),
            ["slam_turn_180_01"] = new(2566, new() { ["contact"] = [1537] }, ContactAt: [[-23.5f, 111.6f]]) },
        new() { ["BossAttack1"] = "attack_06", ["BossAttack2"] = "attack_05", ["BossAttack3"] = "attack_04", ["SpellNovaFire"] = "turn_left_90_02",
            ["SpellNovaLightning"] = "turn_right_90_02", ["SpellNovaCold"] = "slam_turn_180_01" });

    [Fact]
    public void The_Vermin_Lord_strikes_who_stands_before_him()
    {
        var s = RatFight();
        int life = s.PlayerLife;
        var did = Watch(s, 0, 12);
        Assert.NotEmpty(did);
        Assert.All(did, d => Assert.Equal(0, d.Skill));     // the middle lane only: she stands in no other
        Assert.True(s.PlayerLife < life);
        var way = s.BossHeading(0)!.Value;
        Assert.True(way.X < -0.99);
    }

    [Theory]
    [InlineData(0, 25, 4)]      // from (225, 200) facing (-1, 0) his left is (0, -1): she is to his right
    [InlineData(0, -25, 3)]
    [InlineData(25, 0, 5)]
    public void He_turns_to_who_stands_beside_or_behind_him_and_his_swing_meanwhile_misses(int dx, int dy, int turn)
    {
        var s = RatFight();
        var first = Watch(s, 0, 6, null);
        double now = 6.05;
        // She steps aside as a swing begins.
        for (; now < 12; now += 0.05) if (Watch(s, now, now) is [{ Skill: 0 }, ..]) break;
        var at = s.MonsterCell(0, now);
        s.Walk.Place(at.X + dx, at.Y + dy, now + 0.05);
        int life = s.PlayerLife;
        double turned = 0;
        for (double t = now + 0.05; t < now + 6; t += 0.05)
            if (Watch(s, t, t) is [var next, ..]) { Assert.Equal(turn, next.Skill); turned = t; break; }
        Assert.True(turned > 0);
        Assert.Equal(life, s.PlayerLife);       // the swing went where he faced
        Watch(s, turned + 0.05, turned + 3);
        var way = s.BossHeading(0)!.Value;
        double length = Math.Sqrt(dx * dx + dy * dy);
        Assert.True(way.X * dx / length + way.Y * dy / length > 0.99, $"faces {way}");
        // The turn of 180 degrees strikes behind him, the others nobody.
        Assert.Equal(turn == 5, s.PlayerLife < life);
    }

    // ---- Ursea ----------------------------------------------------------------------------------------------------------

    static InstanceSessionPoe2 UrseaFight() => Fight(Ursea, 6, 10,
        [
            new("MeleeAtAnimationSpeedBoss", "melee"),
            new("MAAMidwifeBossScissorCombo1", "melee", "SpellAreaOfEffectFire", 100, new("2h_combo_01", 2900, null,
                new() { ["scissor_combo_chop1"] = [337], ["scissor_combo_chop2"] = [732], ["scissor_combo_chop3"] = [1810] })),
            new("GAMidwifeBossScissorCombo1", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 30, 0)),
            new("GAMidwifeBossScissorCombo2", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 30, 0)),
            new("GAMidwifeBossScissorCombo3", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 30, 0)),
            new("CTS3MidwifeBoss", "change_to_stance3"),
        ],
        new() { ["2h_combo_01"] = new(2900, new() { ["scissor_combo_chop1"] = [337], ["scissor_combo_chop2"] = [732], ["scissor_combo_chop3"] = [1810] }),
            ["swing"] = new(1266, new() { ["contact"] = [600] }),
            ["c_section_01"] = new(8033, new() { ["belly_epk"] = [1945], ["spawn_baby"] = [2000], ["give_birth"] = [3000] }) },
        new() { ["SpellAreaOfEffectFire"] = "2h_combo_01", ["ChangeToStance3"] = "c_section_01", ["Melee"] = "swing" }, child: true);

    [Fact]
    public void Ursea_s_scissors_cut_three_times()
    {
        var s = UrseaFight();
        double start = 0;
        for (double t = 0; t < 30 && start == 0; t += 0.05) if (Watch(s, t, t) is [{ Skill: 1 }, ..]) start = t;
        Assert.True(start > 0);
        var cuts = new List<double>();
        int life = s.PlayerLife;
        Watch(s, start + 0.05, start + 2.8, t => { if (s.PlayerLife < life) cuts.Add(t - start); life = s.PlayerLife; });
        Assert.Equal(3, cuts.Count);
        Assert.InRange(cuts[0], 0.33, 0.45);
        Assert.InRange(cuts[1], 0.73, 0.85);
        Assert.InRange(cuts[2], 1.80, 1.95);
    }

    [Fact]
    public void The_Unwanted_is_born_in_her_change()
    {
        var s = UrseaFight();
        Watch(s, 0, 3);
        Assert.True(s.IsDormant(1));
        _ = s.DamageMonsterQuietly(0, 600, 3).ToList();
        double change = 0;
        for (double t = 3.05; t < 20 && change == 0; t += 0.05) { Watch(s, t, t); if (s.BossPhase(0) == 1) change = t; }
        Watch(s, change + 0.05, change + 1.9);
        Assert.True(s.IsDormant(1));
        Watch(s, change + 1.95, change + 2.2);
        Assert.False(s.IsDormant(1));
    }

    // ---- The blows of the other ten -------------------------------------------------------------------------------------

    // A boss with a plain swing and one move whose clip is given; its parts strike with a circle round the event.
    static InstanceSessionPoe2 BlowFight(string id, string move, int ms, Dictionary<string, int[]> events, Dictionary<string, float[][]>? at, (string Id, int Radius)[] parts, int origin = 3, int far = 6) =>
        Fight(id, 12, far,
        [
            new("MeleeAtAnimationSpeedUnique", "melee"),
            new(move, "empty_action_attack", "BossAttack1", 9000, new("clip", ms, null, events, at)),
            .. parts.Select(p => new Skill(p.Id, "geometry_attack", Geometry: Shape(1, origin, 13, 13, 0, p.Radius, 0))),
        ],
        new() { ["clip"] = new(ms, events), ["swing"] = new(1266, new() { ["contact"] = [600] }) }, new() { ["BossAttack1"] = "clip", ["Melee"] = "swing" });

    // The first use of the move and what the player loses in it, by the time since its start; 'each' sees every tick (the time since the start, and now).
    static List<(double At, int Lost)> Blows(InstanceSessionPoe2 s, double lasts, Action<InstanceSessionPoe2, double, double>? each = null)
    {
        double start = 0;
        for (double t = 0; t < 60 && start == 0; t += 0.05) if (Watch(s, t, t) is [{ Skill: 1 }, ..]) start = t;
        Assert.True(start > 0);
        var lost = new List<(double, int)>();
        int life = s.PlayerLife;
        Watch(s, start + 0.05, start + lasts, t =>
        {
            if (s.PlayerLife < life) lost.Add((t - start, life - s.PlayerLife));
            life = s.PlayerLife;
            each?.Invoke(s, t - start, t);
        });
        return lost;
    }

    [Fact]
    public void The_Colossus_strikes_five_times()
    {
        int[] times = [1873, 2133, 2790, 3934, 5234];
        var hits = Blows(BlowFight("Metadata/Monsters/MinibossFountainStatueMess/FountainStatueBoss", "EAAFountainStatueBossCombo", 6466,
            times.Select((t, n) => (Name: $"combo_hit_{n + 1}", t)).ToDictionary(e => e.Name, e => new[] { e.t }), null,
            [.. Enumerable.Range(1, 5).Select(n => ($"GAFountainStatueBossComboHit{n}", 30))]), 6.4);
        Assert.Equal(5, hits.Count);
        for (int n = 0; n < 5; n++) Assert.InRange(hits[n].At, times[n] / 1000.0 - 0.001, times[n] / 1000.0 + 0.11);
    }

    // The slab bursts where it was raised: who has walked off is safe, though the boss's next aim would find him.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Phanos_s_slab_bursts_where_he_raised_it(bool leaves)
    {
        var hits = Blows(BlowFight("Metadata/Monsters/FallenGodMiniboss/FallenGodMiniboss_", "EDSFallenGodBossGigaSlam", 5000,
            new() { ["spawn_slam"] = [1100], ["slam_explode"] = [4132] }, new() { ["spawn_slam"] = [[0, -60]] }, [("GSFallenGodBossBeamSlam", 20)], origin: 4), 4.9,
            (s, since, now) => { if (leaves && Math.Abs(since - 2) < 0.026) s.Walk.Place(200, 280, now); });
        Assert.Equal(leaves ? 0 : 1, hits.Count);
        if (!leaves) Assert.InRange(hits[0].At, 4.13, 4.25);
    }

    // Twenty places of the ball in two seconds are not twenty hits: one as it goes out, one as it comes back.
    [Fact]
    public void Thrax_s_ball_hits_on_its_way_out_and_on_its_way_back()
    {
        int[] times = [.. Enumerable.Range(0, 20).Select(n => 1500 + n * 80)];
        var hits = Blows(BlowFight("Metadata/Monsters/CyclopsMiniBoss/CyclopsBoss_", "EASCyclopsBossBallThrow", 4466, new() { ["ballsmash"] = times },
            new() { ["ballsmash"] = [.. times.Select(_ => new[] { 0f, -60f })] }, [("GACyclopsBossBallSmack", 20)]), 4.4);
        Assert.Equal(2, hits.Count);
        Assert.InRange(hits[1].At - hits[0].At, 0.95, 1.15);
    }

    [Fact]
    public void Every_blow_finds_its_event_and_its_part_in_the_client_s_records()
    {
        string file = DataFile();
        if (!File.Exists(file)) return;
        var bosses = Poe2BossesLate.Load(file).Values.Where(b => b.Areas.Any(a => a.Area.StartsWith("G5_", StringComparison.Ordinal))
            || b.Id is "Metadata/Monsters/PerennialKingHumanBossMAP" or "Metadata/Monsters/AtlasBosses/ArbiterOfDivinityBoss/ArbiterofDivinity_").ToList();
        foreach (var blow in InstanceSessionPoe2.Blows)
        {
            var b = Assert.Single(bosses, b => b.Skills!.Any(s => s.Effect == blow.Move));
            var clip = b.Skills!.First(s => s.Effect == blow.Move).ClipIn(blow.Stance);
            Assert.True(clip?.Events?.ContainsKey(blow.Event), $"{blow.Move}: {blow.Event}");
            Assert.True(blow.Aim is null || clip!.Events!.ContainsKey(blow.Aim), $"{blow.Move}: {blow.Aim}");
            Assert.Contains(b.Skills!, s => s.Effect == blow.Part);
            var moves = InstanceSessionPoe2.Act5(b, InstanceSessionPoe2.LateScript(b)).Phases.SelectMany(p => p.Moves).Where(m => m.Effect == blow.Move).ToList();
            Assert.NotEmpty(moves);
            Assert.All(moves, m => Assert.True(blow.Besides ? m.Shape != BossShape.Nothing || m.OwnShape : m.Shape == BossShape.Nothing, $"{blow.Move}: {m.Shape}"));
            Assert.All(moves, m => Assert.True(blow.Stance is not null == m.OwnClock, $"{blow.Move}: {m.OwnClock}"));
        }
    }

    // ---- The data file --------------------------------------------------------------------------------------------------

    // On the client's own records: every part found its event, also on the map copies. (Skipped without data/poe2.)
    [Theory]
    [InlineData(Odyg)]
    [InlineData(Ursea)]
    [InlineData(Rat)]
    public void The_boss_and_its_map_copy_have_the_parts_their_clips_name(string id)
    {
        string file = DataFile();
        if (!File.Exists(file)) return;
        var bosses = Poe2BossesLate.Load(file);
        foreach (string who in new[] { id, id + "MAP_" })
        {
            var script = InstanceSessionPoe2.Act5(bosses[who], InstanceSessionPoe2.LateScript(bosses[who]));
            var moves = script.Phases.SelectMany(p => p.Moves).ToList();
            string[] byParts = id == Rat ? ["EAARatKingSlamForward", "EASRatKingCloseRangeVomit", "EASLeftTurn180"]
                : id == Ursea ? ["MAAMidwifeBossScissorCombo1", "EAAMidwifeBossDualWieldCombo1"] : [];
            Assert.All(byParts, e => Assert.Equal(BossShape.Nothing, moves.First(m => m.Effect == e).Shape));
            Assert.Equal(id == Rat, script.KeepsHeading);
            Assert.Equal(id == Rat ? 3 : 0, moves.Count(m => m.TurnsDegrees != 0));
            if (script.Opens is { } opens) Assert.Contains(script.Phases[0].Moves, m => m.Effect == opens);
            Assert.Equal(id == Odyg, script.Opens is not null);
        }
    }

    static string DataFile()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GameServer.slnx"))) return Path.Combine(d.FullName, "data", "poe2", "bosses-late.json");
        return "";
    }

    // ---- Caelus ---------------------------------------------------------------------------------------------------------

    const string Caelus = "Metadata/Monsters/ImperialGraveyardKnight/ImperialGraveyardKnight", Throw = "MDImperialGraveyardKnightTrackingSword";
    static DaemonPathPoe2 Sword => DaemonPathPoe2.Of(Throw).Single();

    // He throws his sword from 40 cells away and does nothing else. The sword's own attack is ten times his, to tell the two apart.
    static InstanceSessionPoe2 SwordFight()
    {
        string[] states = ["move_daemon"];
        var v = new Poe2Monsters.Variety(Sword.Variety, 131, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states, AttackSpeed: 1500,
            MaximumAttackDistance: 6, MovementSpeed: 12, AttackEffect: 1, AttackLevels: [[1, 500, 600]], DamageMultiplier: 1000);
        var attack = Poe2Monsters.AttackOf(v, Level2)!;
        var s = Fight(Caelus, 60, 40, [new(Throw, "move_daemon", "SpellProjectileCold", 20000, new("offhand_chaos_throw_01_TEMP", 2633))],
            new() { ["offhand_chaos_throw_01_TEMP"] = new(2633, new() { ["contact"] = [497], ["move_daemons"] = [1391] }) },
            new() { ["SpellProjectileCold"] = "offhand_chaos_throw_01_TEMP" },
            daemon: new(Sword.Variety, 131, 2, new MonsterObjectPoe2(240, 200, 100, v.Components, SharedStates: states, Skills: [Poe2Monsters.Skill(attack)]), v, Level2, attack) { Dormant = true });
        return s;
    }

    sealed record Flight(double Goes, double Gone, List<double> Hits, List<int> Losses);

    // One throw: when the sword sets out, when it is gone, and each time she loses life. 'each' runs before every tick.
    static Flight Fly(InstanceSessionPoe2 s, Action<double, bool> each, double until = 16)
    {
        uint sword = s.MonsterId(1);
        double goes = 0, gone = 0;
        var (hits, losses) = (new List<double>(), new List<int>());
        for (double t = 0; t <= until; t += 0.05)
        {
            each(t, goes > 0 && gone == 0);
            int life = s.PlayerLife;
            foreach (var m in s.Tick(t))
            {
                if (goes == 0 && m.AsSpan(0, 6).SequenceEqual(InstanceMovementPoe2.MoveTo(sword, 0, 0, 0).AsSpan(0, 6))) goes = t;
                if (m.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(sword))) gone = t;
            }
            if (s.PlayerLife < life) { hits.Add(t); losses.Add(life - s.PlayerLife); }
        }
        return new(goes, gone, hits, losses);
    }

    [Fact]
    public void Caelus_s_sword_turns_after_a_walking_player()
    {
        var s = SwordFight();
        // She walks aside from the moment it sets out: 14 cells away from its first way before it has come to her.
        double y = 200;
        var f = Fly(s, (t, flies) => { if (flies) s.Walk.Place(200, (int)(y += 0.9), t); });
        Assert.True(f.Goes > 0);
        Assert.NotEmpty(f.Hits);
        Assert.All(f.Losses, l => Assert.True(l > 40, $"{l}"));      // the sword's own attack, ten times his
        Assert.All(f.Hits, t => Assert.InRange(t, f.Goes, f.Gone));
    }

    [Fact]
    public void Caelus_s_sword_strikes_no_more_often_than_its_attack_time_and_is_gone_at_its_end()
    {
        var s = SwordFight();
        // She stays where it is, all the way.
        var f = Fly(s, (t, flies) => { if (flies && s.MonsterCell(1, t) is var at) s.Walk.Place(at.X, at.Y, t); });
        Assert.Equal(4, f.Hits.Count);       // 300 cells at 50 a second, a blow every 1.5 s
        Assert.All(f.Hits.Zip(f.Hits.Skip(1)), p => Assert.InRange(p.Second - p.First, 1.5 - 1e-6, 1.75));
        Assert.InRange(f.Gone - f.Goes, 6, 6.5);
        Assert.Single(s.DormantOf(Sword.Variety));       // kept back for his next throw
    }

    [Theory]
    [InlineData("DamageMonster")]
    [InlineData("ResetBosses")]
    public void Caelus_s_sword_is_gone_with_him_and_strikes_no_more(string how)
    {
        var s = SwordFight();
        double ends = 0;
        var f = Fly(s, (t, flies) =>
        {
            if (!flies) return;
            if (s.MonsterCell(1, t) is var at) s.Walk.Place(at.X, at.Y, t);
            if (ends != 0 || s.PlayerLife == 5_000_000) return;
            ends = t;
            object[] args = how == "ResetBosses" ? [t] : [0, 100_000, t, 0, false, true];
            var method = typeof(InstanceSessionPoe2).GetMethod(how, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var given = method.GetParameters();
            foreach (var m in (IEnumerable<byte[]>)method.Invoke(s, [.. given.Select((p, n) => n < args.Length ? args[n] : p.DefaultValue)])!)
                if (m.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(s.MonsterId(1)))) ends = -t;
        }, 8);
        Assert.NotEqual(0, ends);
        if (how == "ResetBosses") Assert.True(ends < 0);     // at once, with the rest of his fight
        else Assert.InRange(f.Gone - ends, 0, 0.75);         // at the next step of its way
        Assert.Single(f.Hits, t => t < Math.Abs(ends) + 1.39);       // (after a reset he fights again; his next throw stands that long before it flies)
    }

    [Fact]
    public void Caelus_s_sword_has_the_numbers_of_the_data()
    {
        string Table(string name) => PresetWorldPoe2.Table(name);
        if (!File.Exists(Table("monster-skills.json"))) return;
        using var skills = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Table("monster-skills.json")));
        var own = skills.RootElement.GetProperty("monsters").EnumerateArray().Single(m => m.GetProperty("id").GetString() == Sword.Variety).GetProperty("skills")[0];
        Assert.Equal(own.GetProperty("id").GetString(), Sword.Own!.Effect);
        var shape = own.GetProperty("geometry");
        int Of(string name) => shape.GetProperty(name).GetInt32();
        var g = Sword.Own.Shape;
        Assert.Equal((Of("row"), Of("shape"), Of("origin"), Of("from"), Of("to"), Of("ahead"), Of("radius"), Of("width")), (g.Row, g.Shape, g.Origin, g.From, g.To, g.Ahead, g.Radius, g.Width));
        Assert.Equal(1500, Poe2Monsters.Load(Table("monster-varieties-later.json"))[Sword.Variety].AttackSpeed);
        var thrown = Poe2Bosses.Load(Table("bosses.json")).Find(Caelus)!.Skills.Single(k => k.Id == Throw).Daemon!;
        Assert.Equal((Sword.Variety, Sword.Count, Sword.Speed, Sword.Cells), (thrown.Variety, thrown.Columns![0], thrown.Columns[1], thrown.Columns[2]));
    }

    // ---- Odyg -----------------------------------------------------------------------------------------------------------

    static InstanceSessionPoe2 OdygFight(int seed = 1) => Fight(Odyg, 6, 40,
        [
            new("MeleeAtAnimationSpeedUnique", "melee"),
            new("GAHarborBossFlailSlam", "geometry_attack", "HeavyStrike", 100, new("flail_slam_01", 4800), Shape(1, 4, 13, 13, 0, 50, 0)),
            new("EASHarborBossFlamewall", "empty_action_spell", "SpellAreaOfEffectCold", 22500, new("flame_wall_01", 2500)),
            new("TCHarborBossCharge", "table_charge", "ChargeStart", 100, new("charge_start", 2133), Number: 27),
            new("GAHarborBossChargeStomp", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 10, 0)),
            new("GAHarborBossChargeBash", "geometry_attack", Geometry: Shape(1, 4, 13, 13, 0, 25, 0)),
            new("CGEHarborBossChargeBurningGround", "monster_cast_ground_effect_location",
                Stats: """{"ground_fire_art_variation":1040,"active_skill_area_of_effect_radius_+%_final":-40,"base_skill_effect_duration":3000}"""),
        ],
        new() { ["flail_slam_01"] = new(4800), ["flame_wall_01"] = new(2500), ["charge_start"] = new(2133), ["swing"] = new(1266, new() { ["contact"] = [600] }),
            ["charge_end"] = new(1333, new() { ["fire_foot"] = [173, 267], ["charge_bash"] = [255] }) },
        new() { ["HeavyStrike"] = "flail_slam_01", ["SpellAreaOfEffectCold"] = "flame_wall_01", ["ChargeStart"] = "charge_start", ["ChargeEnd"] = "charge_end", ["Melee"] = "swing" }, seed: seed);

    [Fact]
    public void Odyg_opens_with_his_flame_wave()
    {
        // (Whatever the dice say: by chance alone he begins with it in some of the fights only.)
        for (int seed = 1; seed <= 12; seed++) Assert.Equal(2, Watch(OdygFight(seed), 0, 8)[0].Skill);
    }

    // (His own ground is 18 % smaller, 16.4 cells; 40 % here, 12 cells, so that two lie on the 18 cells of this charge.)
    [Fact]
    public void His_charge_leaves_burning_ground_on_its_way_for_three_seconds()
    {
        var s = OdygFight();
        double start = 0;
        for (double t = 0; t < 60 && start == 0; t += 0.05) if (Watch(s, t, t) is [{ Skill: 3 }, ..]) start = t;
        Assert.True(start > 0);
        var from = s.MonsterCell(0, start);
        int most = 0;
        Watch(s, start + 0.05, start + 4, t => most = Math.Max(most, s.GroundEffectsNow.Count));
        Assert.True(most >= 2, $"{most} grounds from {from} to {s.MonsterCell(0, start + 4)}");
        Assert.All(s.GroundEffectsNow, g => Assert.Equal("IgnitedGround", g.Type));
    }
}
