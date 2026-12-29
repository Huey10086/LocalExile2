using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>The part of a boss's move that strikes is sent as a triggered action, so that the client draws it (BossShownPartsPoe2). The fights need
/// data/poe2, which is not in git: without it they check nothing.</summary>
[Collection(SharedState.Name)]
public class BossShownPartsPoe2Tests : IDisposable
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string MapKing = "Metadata/Monsters/VoodooKing/VoodooKingBoss2MAP", King = "Metadata/Monsters/VoodooKing/VoodooKingBoss2";

    readonly bool _before = BossShownPartsPoe2.Enabled;
    public BossShownPartsPoe2Tests() => BossShownPartsPoe2.Enabled = true;
    public void Dispose() => BossShownPartsPoe2.Enabled = _before;

    static Poe2Bosses.Skill Skill(string id, string active, string? animation = null, bool shaped = false) => new(1, id, active, 1000, [[1, 1, 1]], animation)
        { Geometry = shaped ? new GeometryAttackData(1, 1, 3, 13, 13, 0, 25, 0, 0, true, true, false) : null };

    static Poe2Bosses.Boss Boss(params Poe2Bosses.Skill[] skills) => new("Metadata/Monsters/CrowBell/CrowBellBoss_", 1, "The Crowbell", [], null, true, 100, 100, skills);

    [Fact]
    public void An_action_s_part_is_the_shaped_skill_with_all_its_own_words()
    {
        var slam = Skill("CrowbellDoubleSlamEAA", "empty_action_attack", "GroundSlam");
        var boss = Boss(slam, Skill("CrowbellLeapSlamTriggerGA", "geometry_attack", shaped: true), Skill("CrowbellDoubleSlamTriggerGA2", "geometry_attack", shaped: true),
            Skill("CrowbellDoubleSlamTriggerGA1", "geometry_attack", shaped: true), Skill("CrowbellMeleeSwipe", "melee", "Melee"), Skill("CrowbellMeleeSlash", "melee", "OffMelee"), Skill("CrowbellMeleeCombo", "melee", "Flurry"),
            Skill("CrowbellRoar", "empty_action_attack", "Roar"), Skill("CrowbellBellHeal", "empty_action_spell", "Cast"));
        var part = BossShownPartsPoe2.PartOf(boss, slam);
        Assert.Equal("CrowbellDoubleSlamTriggerGA1", part?.Id);
        Assert.Equal("CrowbellDoubleSlamTriggerGA2", BossShownPartsPoe2.Blow(boss, part!, 1).Id);
        Assert.Equal("CrowbellDoubleSlamTriggerGA1", BossShownPartsPoe2.Blow(boss, part!, 2).Id);
        Assert.Null(BossShownPartsPoe2.PartOf(boss, Skill("CrowbellBellThrowEAA", "empty_action_attack", "Throw")));
    }

    /// <summary>A hit that a late boss's move has only by his name keeps its damage, but the other skill's art is not sent for it; one with a word of its
    /// own in common, or named by a trigger's row, is.</summary>
    [Fact]
    public void A_part_known_by_the_boss_s_name_alone_is_not_shown()
    {
        if (Root() is not { } data) return;
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var late = TablesPoe2.Late(Path.Combine(data, "bosses-late.json"));
        var table = TablesPoe2.Bosses(Path.Combine(data, "bosses.json"));
        string? Part(string id, string effect) => BossShownPartsPoe2.Of(table.Find(id)!,
            InstanceSessionPoe2.LateScript(late[id], levels).Phases.SelectMany(p => p.Moves).First(m => m.Effect == effect))?.Id;
        Assert.Null(Part("Metadata/Monsters/VaalMonsters/ViperNapuatzi/ViperNapuatziMAP", "EASViperNapuatziProjectileBarrage"));
        Assert.Equal("GAVoodooKingVineCascadeSmall", Part(MapKing, "GTVoodooKingVineCascade"));
    }

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    // Every roll its lowest: each hit lands.
    sealed class Low() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    sealed record Seen(double At, string Kind, string Skill, (int X, int Y) Cell);

    // One use of a move of a boss's script against a player so many cells away who stands still: the actions sent and when he was hit.
    static (List<Seen> Sent, List<double> Hits)? Use(string id, string effect, int cells, bool mayWait = false, string? stance = null, BossScriptPoe2? of = null)
    {
        if (Root() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        var table = TablesPoe2.Bosses(In("bosses.json"));
        if (table.Find(id) is not { } boss) return null;
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var script = of ?? InstanceSessionPoe2.BossScripts.Find(id) ?? (TablesPoe2.Late(In("bosses-late.json")).TryGetValue(id, out var late)
            ? InstanceSessionPoe2.Act5(late, InstanceSessionPoe2.LateScript(late, levels)) : BossScriptPoe2.FromData(boss));
        var move = script.Phases.SelectMany(p => p.Moves).First(m => m.Effect == effect) with { CooldownSeconds = 1000, FollowUp = null };
        var kind = ((string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"]).Where(f => File.Exists(In(f)))
            .Select(f => TablesPoe2.Varieties(In(f)).GetValueOrDefault(id)).OfType<Poe2Monsters.Variety>().First();
        var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 1, 1);
        var monster = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(400, 400, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 10, attack)),
            kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, levels[9], attack);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Low()) { AreaPushes = false, AnimationClips = TablesPoe2.Clips(In("animation-clips.json")), BossTable = table };
        s.OverrideBoss(id, script with { Phases = [new BossPhasePoe2("one") { Moves = [move with { OpensBelow = 1 }], EnterBasicAction = of is null ? null : stance }], OnAggro = null, Intro = null });
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var (sent, hits, life, start) = (new List<Seen>(), new List<double>(), s.PlayerLife, -1.0);
        for (double t = 0; t < (start < 0 ? 60 : start + 8); t += 0.02)
        {
            if (stance is not null && start < 0) s.NoteStance(0, stance);
            foreach (var m in s.Tick(t))
            {
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(m);
                // (Not his entrance or stance change, which are actions too.)
                if (type == InstanceSkillsPoe2.ActionStartedId && start < 0 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == boss.SkillId(effect)) start = t;
                if (type == 0x2f7 && start >= 0) sent.Add(new(Math.Round(t - start, 2), "object", "", default));
                if (type != InstanceSkillsPoe2.TriggeredActionId) continue;
                int at = 21 + 4;     // id, object header, skill, sequence, flags (no target object, no start)
                Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int x) & InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int y));
                sent.Add(new(Math.Round(t - start, 2), "triggered", boss.Skills[(int)(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)) - ActorSkillsPoe2.FirstSkillId)].Id, (x, y)));
            }
            if (s.PlayerLife < life && start >= 0) hits.Add(Math.Round(t - start, 2));
            life = s.PlayerLife;
        }
        if (mayWait && start < 0) return null;
        Assert.True(start >= 0, $"{effect} never started");
        return (sent, hits);
    }

    /// <summary>His vine cascade hit without anything to see (films of 2026-12-27). Its row fires thirty waves in 1.2 s along a line and names no part:
    /// the vines go up at each of them, the big ones at the last, and he who stands on the line is hit once, by one that is shown.</summary>
    [Theory]
    [InlineData(MapKing)]   // the campaign's runs in five bursts, as recorded: KingRecordedPoe2Tests
    public void The_King_s_vine_cascade_runs_along_its_line_and_strikes_where_it_is_shown(string king)
    {
        if (Use(king, "GTVoodooKingVineCascade", 20) is not var (sent, hits)) return;
        Assert.Equal(30, sent.Count);
        Assert.All(sent.SkipLast(1), p => Assert.Equal("GAVoodooKingVineCascadeSmall", p.Skill));
        Assert.Equal("GAVoodooKingVineCascadeBig", sent[^1].Skill);
        Assert.InRange(sent[^1].At - sent[0].At, 1.1, 1.25);
        Assert.All(sent, p => Assert.InRange(p.Cell.X, 400 - 72, 400));
        Assert.True(sent[^1].Cell.X < sent[0].Cell.X - 50, "the waves run away from him");
        double hit = Assert.Single(hits);
        Assert.Contains(sent, p => Math.Abs(p.At - hit) <= 0.05 && Math.Abs(p.Cell.X - 380) <= 16);
    }

    /// <summary>An empty action whose part strikes: the part is sent when it strikes, or as long before as its shape takes to grow (Jamanra's
    /// explosion: 760 ms).</summary>
    [Theory]
    [InlineData("Metadata/Monsters/PerennialKingHumanBossMAP", "MDPerennialKingObsidianBall", "GSPerennialKingCorruptionBallExplode", 0.76)]
    [InlineData("Metadata/Monsters/CrowBell/CrowBellBoss_", "CrowbellDoubleSlamEAA", "CrowbellDoubleSlamTriggerGA1", 0)]
    public void The_part_that_strikes_is_sent_with_its_hit(string boss, string move, string part, double grows)
    {
        if (Use(boss, move, 8) is not var (sent, hits)) return;
        Assert.NotEmpty(hits);
        Assert.Contains(sent, p => p.Skill == part && Math.Abs(p.At + grows - hits[0]) <= 0.05);
    }

    /// <summary>Jamanra, the Abomination: the portal of his obsidian minigun is an object that the server creates (SpawnObject row 68).</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(20)]
    public void Jamanra_s_portal_stands_where_his_minigun_strikes(int cells)
    {
        if (Use("Metadata/Monsters/PerennialKingStage2/PerennialKing", "SOPerennialKingObsidianMinigun", cells) is not var (sent, hits)) return;
        Assert.True(hits.Count > 0, $"no hit; sent {string.Join(" ", sent)}");
        Assert.Contains(sent, p => p.Kind == "object" && Math.Abs(p.At - hits[0]) <= 0.05);
    }

    /// <summary>The ten skills whose parts missed who stands still (bug 141), and the Arbiter's clones, which had struck her by luck of the lot: the part is sent and she is hit by it, once.</summary>
    [Theory]
    [InlineData("AtlasBosses/ArbiterOfDivinityBoss/ArbiterofDivinity_", "GTAoDP1_CloneBoltArea", "GAAoDP1_CloneBoltDetonate", 25)]
    [InlineData("Conquerors/Bosses/SentinelUnarmedConquerorsBoss", "EAAMarakethSentinelUnarmedBossFootSlam", "GASMarakethSentinelUnarmedBossFootSlamImpact", 12)]
    [InlineData("Goblins/Beast/ArenaBeastBoss", "EASArenaBeastBossFissureSlams", "GAArenaBeastBossFissureExplosion", 15)]
    [InlineData("Goblins/Beast/ArenaBeastBossMAP_", "EASArenaBeastBossFissureSlams", "GAArenaBeastBossFissureExplosion", 15)]
    [InlineData("HusbandMonster/BloodKnightBossMAP_", "GTBloodKnightBloodFall", "GSBloodKnightBloodFallSingle", 25)]
    [InlineData("HusbandMonster/BloodKnightBossMAP2_", "GTBloodKnightBloodFall", "GSBloodKnightBloodFallSingle", 25)]
    [InlineData("Pirates/CaptainRothBoss", "GTCaptainHartlinGhostCannonBarrage", "GACaptainRothGhostCannonImpact", 25)]
    [InlineData("Pirates/CaptainRothBossMAP", "GTCaptainHartlinGhostCannonBarrage", "GACaptainRothGhostCannonImpact", 25)]
    [InlineData("Pirates/CaptainRothBossCASTAWAY_", "GTCaptainHartlinGhostCannonBarrage", "GACaptainRothGhostCannonImpact", 25)]
    [InlineData("ChaosGodOwlBoss/ChaosGodOwlBoss__", "GTChaosGodOwlBossLightningCascade", "GSChaosGodOwlBossLightningCascade", 25)]
    [InlineData("ChaosGodOwlBoss/ChaosGodOwlBossMAP_", "GTChaosGodOwlBossLightningCascade", "GSChaosGodOwlBossLightningCascade", 25)]
    [InlineData("CyclopsSpiderBoss/CyclopsSpiderBoss", "GTCyclopsSpiderSpawnVerisium", "GSCyclopsSpiderVerisiumStormImpact", 25)]
    [InlineData("IgnagdukBogWitch/IgnagdukBogWitchMap", "GTIgnagdukBoneWall1", "GSIgnagdukBoneSmashUpwards", 25)]
    [InlineData("IgnagdukBogWitch/IgnagdukBogWitchMap", "GTIgnagdukBoneWall2", "GSIgnagdukBoneSmashUpwards", 25)]
    [InlineData("SerpentClanMonster/SerpentClanCasterBossMap", "GTSerpentClanBossDeceleratingProjectiles", "GSSerpentClanSpellNovaBoss", 25)]
    [InlineData("SerpentClanMonster/SerpentClanCasterBossMapSpring", "GTSerpentClanBossDeceleratingProjectiles", "GSSerpentClanSpellNovaBoss", 25)]
    [InlineData("TwilightOrder/TwilightOrderExcavationOverlord/TwilightOrderOverlordMAP_", "GTTwilightOverlordRockStorm", "GSTwilightOverlordRockStormImpact", 25)]
    public void The_ten_that_missed_strike_her_with_a_part_she_sees(string boss, string move, string part, int cells)
    {
        if (Use("Metadata/Monsters/" + boss, move, cells) is not var (sent, hits)) return;
        string told = $"hits {string.Join(" ", hits)}; sent {string.Join(" ", sent)}";
        Assert.True(hits.Count == 1, told);
        Assert.True(sent.Any(p => p.Skill == part && hits[0] - p.At is >= -0.03 and <= 1.05 && (part.StartsWith("GAS", StringComparison.Ordinal) || Math.Abs(p.Cell.X - (400 - cells)) <= 2 && Math.Abs(p.Cell.Y - 400) <= 2)), told);
    }

    /// <summary>The Queen of Filth stops 30 cells from who stands still, and her slams take her from 13 or 20: she comes nearer for them.</summary>
    [Theory]
    [InlineData("QueenofFilfthBoss_", "EASQueenOfFilthDoubleSlam", "GAQueenOfFilthDoubleSlam1", 12)]
    [InlineData("QueenofFilfthBoss_", "EASQueenOfFilthDoubleSlam", "GAQueenOfFilthDoubleSlam1", 38)]
    [InlineData("QueenofFilfthBoss_", "EASQueenOfFilthRollSlam", "GAQueenOfFilthRollSlam1", 38)]
    [InlineData("QueenofFilfthBossMap", "EASQueenOfFilthDoubleSlam", "GAQueenOfFilthDoubleSlam1", 38)]
    [InlineData("QueenofFilfthBossMap", "EASQueenOfFilthRollSlam", "GAQueenOfFilthRollSlam1", 38)]
    public void The_Queen_of_Filth_comes_near_enough_for_her_slams(string boss, string move, string part, int cells)
    {
        if (Use("Metadata/Monsters/QueenOfFilth/" + boss, move, cells) is not var (sent, hits)) return;
        Assert.NotEmpty(hits);
        Assert.Contains(sent, p => p.Skill == part && Math.Abs(p.At - hits[0]) <= 0.05);
    }

    /// <summary>Lumerius's rings close on her: the two outer ones spare who stands in the middle, the innermost takes her.</summary>
    [Fact]
    public void Lumerius_s_innermost_ring_strikes_who_stands_still()
    {
        if (Use("Metadata/Monsters/Domerius/LumeriusBoss", "EAALumeriusBossInwardsDonutSlam", 25) is not var (sent, hits)) return;
        Assert.InRange(Assert.Single(hits), 1.9, 2.05);
        Assert.Equal((string[])["GALumeriusBossInwardDonut1", "GALumeriusBossInwardDonut2", "GALumeriusBossInwardDonut3"], sent.Select(p => p.Skill).Order(StringComparer.Ordinal));
    }

    const string RisenKing = "Metadata/Monsters/PerennialKingHumanBoss";

    /// <summary>Jamanra's beam deals nothing itself and fires the blast of its trigger id: sent as the beam goes off, it strikes when it has charged up, 760 ms
    /// later. Without the switch the blow is the same and nothing is sent.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Jamanra_s_beam_ends_in_a_blast(bool shown)
    {
        BossShownPartsPoe2.Enabled = shown;
        if (Use(RisenKing, "TBPerennialKingBall", 12) is not var (sent, hits)) return;
        Assert.InRange(Assert.Single(hits), 0.74, 0.84);
        if (!shown) Assert.Empty(sent);
        else
        {
            var blast = Assert.Single(sent);
            Assert.Equal("GSPerennialKingCorruptionBallExplode", blast.Skill);
            Assert.InRange(blast.At, 0, 0.05);
            Assert.InRange(blast.Cell.X, 386, 390);
        }
    }

    /// <summary>His dash cuts twice, at the clip's slash (697 ms) and slash2 (1310 ms); the parts grow over 132 ms. Each is a half circle before the
    /// place of its event, slash2's 65 units ahead of him: who stands nearer than that is behind it.</summary>
    [Theory]
    [InlineData(6, 1)]
    [InlineData(10, 2)]
    public void Jamanra_s_dash_cuts_twice(int cells, int cuts)
    {
        if (Use(RisenKing, "DTTPerennialKingDash", cells) is not var (sent, hits)) return;
        Assert.True(hits.Count == cuts, $"hits {string.Join(" ", hits)}");
        Assert.InRange(hits[0], 0.68, 0.86);
        if (cuts == 1) return;
        Assert.InRange(hits[1], 1.29, 1.47);
        Assert.Empty(sent);
    }

    /// <summary>Each of his three slashes strikes a player who stays: the sweeps of triple_slash_01 begin at 1.83, 3.44 and 4.61 s.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(10)]
    public void Jamanra_s_three_slashes_strike_three_times(int cells)
    {
        if (Use(RisenKing, "MAASPerennialKingTripleSlash", cells) is not var (_, hits)) return;
        Assert.True(hits.Count == 3, $"hits {string.Join(" ", hits)}");
        Assert.InRange(hits[0], 1.8, 1.95);
        Assert.InRange(hits[1], 3.4, 3.6);
        Assert.InRange(hits[2], 4.58, 4.75);
    }

    /// <summary>Rathbreaker's cut to each side and his overhead slam: the events of axe_slam_01 are at 2.496, 3.224 and 5.5 s, and each strikes who stays.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    public void Rathbreaker_s_two_cuts_and_his_slam_strike_three_times(int cells)
    {
        if (Use("Metadata/Monsters/HyenaMonster/RathbreakerBoss", "EAARathbreakerLacerateSlam", cells, mayWait: true) is not var (_, hits)) return;
        Assert.True(hits.Count == 3, $"hits {string.Join(" ", hits)}");
        Assert.InRange(hits[0], 2.45, 2.8);
        Assert.InRange(hits[1], 3.2, 3.55);
        Assert.InRange(hits[2], 5.45, 5.9);
    }

    /// <summary>The Crowbell's ground slams strike at the events of their clips: groundslam_01 at 0.803 and 1.267 s, enraged_groundslam_01 five times from
    /// 1.734 to 3.6 s (recorded 2026-12-27: two hits at 1.0 and 1.6 s in both, enraged before the first slam was seen).</summary>
    [Theory]
    [InlineData("CrowbellDoubleSlamEAA", null, new[] { 0.803, 1.267 })]
    [InlineData("CrowbellDoubleSlamEAAEnraged", "ChangeToStance2", new[] { 1.734, 2.216, 2.674, 3.121, 3.6 })]
    public void The_Crowbell_s_slams_strike_with_their_clips(string effect, string? stance, double[] slams)
    {
        if (Use("Metadata/Monsters/CrowBell/CrowBellBoss_", effect, 6, mayWait: true, stance: stance) is not var (_, hits)) return;
        Assert.True(hits.Count == slams.Length, $"hits {string.Join(" ", hits)}");
        for (int n = 0; n < slams.Length; n++) Assert.InRange(hits[n], slams[n] - 0.05, slams[n] + 0.3);
    }

    /// <summary>In his own arenas each of the Crowbell's slams sets off the parts recorded on the official server (28 Dec, 1.0.1), at its clip's events:
    /// the bell's one blow has both of its parts, each of the five enraged ones the second slam's and a wave.</summary>
    [Theory]
    [InlineData("CrowbellDoubleSlamEAA", null, new[] { 0.803, 1.267 }, new[] { "CrowbellDoubleSlamTriggerGA1", "CrowbellDoubleSlamTriggerGA2" }, false)]
    [InlineData("CrowbellSlamWaveEAA", "ChangeToStance2", new[] { 1.009 }, new[] { "CrowbellLeapSlamTriggerGA" }, false)]
    [InlineData("CrowbellDoubleSlamEAAEnraged", "ChangeToStance2", new[] { 1.734, 2.216, 2.674, 3.121, 3.6 }, new[] { "CrowbellDoubleSlamTriggerGA2", "CrowbellSlamWave" }, true)]
    [InlineData("CrowbellBellSlamEAA", "ChangeToStance3", new[] { 0.9 }, new[] { "CrowbellBellSlamTriggerGA1", "CrowbellBellSlamTriggerGA2" }, true)]
    [InlineData("CrowbellMeleeBellCombo", "ChangeToStance3", new[] { 1.804 }, new[] { "CrowbellBellSlamTriggerGA1", "CrowbellBellSlamTriggerGA2" }, true)]
    public void The_Crowbell_s_arena_slams_have_the_recorded_parts(string effect, string? stance, double[] times, string[] parts, bool together)
    {
        if (Use("Metadata/Monsters/CrowBell/CrowBellBoss_", effect, 12, stance: stance, of: Act1BossScripts.CrowbellArenaScript) is not var (sent, _)) return;
        var expected = together ? times.SelectMany(t => parts.Select(p => (t, p))).ToList() : [.. times.Zip(parts)];
        var seen = sent.Where(p => p.Kind == "triggered").OrderBy(p => p.At).ThenBy(p => p.Skill, StringComparer.Ordinal).ToList();
        Assert.True(seen.Select(p => p.Skill).SequenceEqual(expected.Select(e => e.Item2)), $"{effect}: {string.Join(", ", seen)}");
        for (int n = 0; n < seen.Count; n++) Assert.InRange(seen[n].At, expected[n].Item1 - 0.03, expected[n].Item1 + 0.05);
    }

    /// <summary>The combos of the campaign's bosses strike with each blow their clips give them, by when those begin (ms). Not shown here, and open: of a
    /// player who stands before them the Crowbell's second blow, the Forsaken Son's turns, Zalmarath's sweeps and two of the Husband's five miss
    /// (he is struck once, as before, or by the other three), and Viper Napuatzi does not begin hers in this scene.</summary>
    [Fact]
    public void The_campaign_s_combos_strike_with_each_blow()
    {
        if (Root() is null) return;
        var wrong = new List<string>();
        foreach (var (id, effect, blows) in ((string, string, int[])[])
        [
            ("Baron/BaronBossCorruptedWolfForm", "MAASBaronBossSword", [428, 930]), ("BitterGuy/BitterGuyBoss", "BitterGuySweepMelee", [714, 1298]),
            ("GuillotineExecutioner/GuillotineExecutioner", "MAASExecutionerBoss", [1131, 2117]),
            ("HusbandMonster/HusbandMonster", "HusbandMonsterComboAttack", [559, 1924, 2305]), ("WifeMonster/WifeMonster", "WifeMonsterComboAttack", [528, 1022, 1612, 2003]),
            ("QuadrillaBoss/QuadrillaBoss", "EAAQuadrillaBossSpin", [1384, 2384]),
        ])
        {
            var table = InstanceSessionPoe2.BossScripts.Keys.Where(k => k == "Metadata/Monsters/" + id || k.EndsWith("/" + id.Split('/')[^1], StringComparison.Ordinal)).ToList();
            if (table.Count == 0) { wrong.Add($"{effect}: no boss {id}"); continue; }
            // Each blow reaches its own ground (the clip carries most of them on): somewhere it strikes a player who stands still.
            var struck = new bool[blows.Length];
            var seen = new List<string>();
            foreach (int cells in (int[])[4, 6, 8, 12, 17, 24, 32, 45, 60])
            {
                if (struck.All(x => x)) break;
                if (Use(table[0], effect, cells, mayWait: true) is not var (_, hits)) { seen.Add($"{cells}: not begun"); continue; }
                seen.Add($"{cells}: {string.Join(" ", hits)}");
                for (int n = 0; n < blows.Length; n++) struck[n] |= hits.Any(h => h * 1000 >= blows[n] - 60 && h * 1000 <= blows[n] + 400);
                Assert.True(hits.Count <= blows.Length, $"{effect} at {cells}: {string.Join(" ", hits)}");
            }
            if (!struck.All(x => x)) wrong.Add($"{effect} for {string.Join(" ", blows)}: {string.Join(", ", seen)}");
        }
        Assert.True(wrong.Count == 0, string.Join(" | ", wrong));
    }

    /// <summary>Iktab's bone storms: four objects, 1.5 s apart at the most, and no blow but a storm's, 1.06 s after it stands.</summary>
    [Fact]
    public void Iktab_s_bone_storms_stand_and_strike_where_they_stand()
    {
        if (Use("Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBoss", "GTBoneStorm", 12) is not var (sent, hits)) return;
        var storms = sent.Where(x => x.Kind == "object").Select(x => x.At).ToList();
        Assert.True(storms.Count == 4, $"objects {string.Join(" ", storms)}, hits {string.Join(" ", hits)}");
        Assert.All(hits, h => Assert.Contains(storms, s => h - s is > 1.0 and < 1.2));
    }

    /// <summary>Kabala's nova: a shot of its own at each of the row's fifteen waves, over a second.</summary>
    [Fact]
    public void Kabala_fires_fifteen_shots()
    {
        if (Use("Metadata/Monsters/SerpentClanMonster/SerpentClanCasterBoss", "GTSerpentClanBossDeceleratingProjectiles", 20) is not var (sent, _)) return;
        var shots = sent.Where(x => x.Skill == "DeceleratingProjectileSerpentClanBossIdleForImpact").ToList();
        Assert.True(shots.Count == 15, $"shots {string.Join(" ", sent)}");
        Assert.InRange(shots[^1].At - shots[0].At, 0.8, 1.1);
        Assert.True(shots.Select(x => x.Cell).Distinct().Count() > 5);
    }

    /// <summary>The Devourer's barrage: a ball at each of the clip's fourteen contacts, and no blow before the first has flown.</summary>
    [Fact]
    public void The_Devourer_spits_fourteen_balls()
    {
        if (Use("Metadata/Monsters/MudBurrower/MudBurrowerHeadBoss", "MudBurrowerGoopGT", 30) is not var (sent, hits)) return;
        var balls = sent.Where(x => x.Skill == "MPAMudBurrowerGoopSmallBall").Select(x => x.At).ToList();
        Assert.True(balls.Count == 14, $"balls {string.Join(" ", balls)}, hits {string.Join(" ", hits)}");
        Assert.InRange(balls[0], 1.95, 2.15);
        Assert.InRange(balls[^1], 2.5, 2.75);
        Assert.All(hits, h => Assert.True(h > balls[0], $"{h}"));
    }

    /// <summary>A trigger whose row names its part: Ignagduk's bone blast goes off at the row's points.</summary>
    [Fact]
    public void A_trigger_s_named_part_is_sent_at_its_points()
    {
        if (Use("Metadata/Monsters/IgnagdukBogWitch/IgnagdukBogWitchMap", "GTIgnagdukBoneBlast", 10) is not var (sent, _)) return;
        Assert.NotEmpty(sent);
        Assert.All(sent, p => Assert.Equal("GSIgnagdukBoneBlast", p.Skill));
    }

    /// <summary>The King in the Mists never walks, so what he may do hangs on where his teleports and dashes leave him: teleported away from the
    /// player time after time he ran out of moves (13 in two minutes; the real client's recording of 2026-12-27 has 31 in one). The player stands, or
    /// goes round him. Each fight is written to the file that Game_POE2_KING_FIGHT names.</summary>
    [Theory]
    [InlineData(MapKing)]
    [InlineData(Act1BossScripts.KingInTheMists)]
    public void The_King_goes_on_fighting(string king)
    {
        BossShownPartsPoe2.Enabled = false;
        if (Root() is not { } data) return;
        string In(string file) => Path.Combine(data, file);
        var table = TablesPoe2.Bosses(In("bosses.json"));
        var boss = table.Find(king)!;
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var script = king == MapKing ? InstanceSessionPoe2.LateScript(TablesPoe2.Late(In("bosses-late.json"))[king], levels)
            : Act1BossScripts.KingInTheMistsScript;
        var clips = TablesPoe2.Clips(In("animation-clips.json"));
        var kind = ((string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"]).Where(f => File.Exists(In(f)))
            .Select(f => TablesPoe2.Varieties(In(f)).GetValueOrDefault(king)).OfType<Poe2Monsters.Variety>().First();
        var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 1, 1);
        var log = new List<string> { "moves: " + string.Join(" ", script.Phases.SelectMany(p => p.Moves).Select(m => $"{m.Effect}[{m.MinCells}-{m.MaxCells},cd{m.CooldownSeconds},w{m.Weight}]")) };
        var slow = new List<string>();
        foreach (int cells in (int[])[10, 25, 45])
            foreach (bool circles in (bool[])[false, true])
            {
                var monster = new Poe2Monster(king, 1, 10, new MonsterObjectPoe2(400, 400, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                    SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "emerge"], Skills: Poe2Bosses.SkillsFor(boss, 10, attack)),
                    kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, levels[9], attack);
                var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                    monsters: [monster], random: new Random(1)) { AreaPushes = false, AnimationClips = clips, BossTable = table, MonsterSkillsEnabled = true };
                s.OverrideBoss(king, script);
                s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
                var did = new List<string>();
                double angle = Math.PI, turned = 0;
                for (int n = 0; n < 240 * 20; n++)
                {
                    double t = n * 0.05;
                    var him = s.MonsterCell(0, t);
                    if (circles && t - turned >= 0.5)
                    {
                        turned = t;
                        angle += 15.0 * 0.5 / cells;     // about 15 cells a second
                        s.Arrange("tp", t, $"{him.X + (int)Math.Round(cells * Math.Cos(angle))}", $"{him.Y + (int)Math.Round(cells * Math.Sin(angle))}");
                    }
                    foreach (var m in s.Tick(t))
                        if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0))
                        {
                            var her = s.Walk.Cell(t);
                            did.Add($"{t:0.0} {boss.Skills[(int)(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId)].Id} far {Math.Sqrt(Math.Pow(her.X - him.X, 2) + Math.Pow(her.Y - him.Y, 2)):0}");
                        }
                }
                string line = $"{cells} cells, {(circles ? "circling" : "standing")}: {did.Count / 4.0:0.0} moves a minute";
                log.Add(line);
                log.AddRange(did.Select(x => "   " + x));
                if (did.Count / 4.0 < 15) slow.Add(line);
            }
        if (Environment.GetEnvironmentVariable("Game_POE2_KING_FIGHT") is { Length: > 0 } to) File.AppendAllLines(to, [king, .. log]);
        Assert.True(slow.Count == 0, string.Join("; ", slow));
    }

    /// <summary>With the switch off nothing new is sent, and the moves strike as they did.</summary>
    [Fact]
    public void Off_the_moves_are_as_they_were()
    {
        BossShownPartsPoe2.Enabled = false;
        if (Use(MapKing, "GTVoodooKingVineCascade", 10) is not var (sent, hits)) return;
        Assert.Empty(sent);
        Assert.Single(hits);
    }
}
