using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the bosses recorded on the official server (27 and 28 Dec 2026, 1.0.1) have in common: no pauses, a quarter of the damage at first, and the
/// stats of their heavy stun.</summary>
[Collection(SharedState.Name)]
public sealed class BossSharedPoe2Tests : SharedState
{
    const string Miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss", Wife = "Metadata/Monsters/WifeMonster/WifeMonster", Other = "Metadata/Monsters/Test/NotRecorded";
    const int Life = 100_000;

    static string? Data(string file)
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        string path = Path.Combine(root, "data", "poe2", file);
        return File.Exists(path) ? path : null;
    }

    static Poe2Bosses Table(string id) => Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + id + "\",\"row\":1,\"name\":\"Boss\",\"areas\":[{\"area\":\"G1_2\",\"level\":2}],\"skills\":["
        + "{\"effect\":7000,\"id\":\"Loud\",\"active\":\"execute_geal\",\"castMs\":1000,\"levels\":[[1,1,1]]}]}]}");

    // One boss ten cells from her, who strikes for a second with a line of five.
    static InstanceSessionPoe2 World(string id, Poe2Buffs? buffs = null, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        var attack = new Poe2Monsters.Attack(10, 10, 1000, 6, 1, 1);
        var variety = new Poe2Monsters.Variety(id, 1, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 1000);
        var table = Table(id);
        var boss = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(400, 400, Life, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 10, attack)) { Rarity = rarity }, variety, level, attack);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 390, GridY: 400, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [boss], random: new Random(1)) { BossTable = table, Buffs = buffs ?? Poe2Buffs.Empty };
        s.OverrideBoss(id, RecordedBossesPoe2.Apply(id, new BossScriptPoe2 { Phases = [new("one") { Moves = [BossMovePoe2.Circle("Loud", 10, 0.5) with { ActionSeconds = 1 }] }] }));
        s.VoiceLines = Poe2VoiceLines.Parse("{\"varieties\":{\"" + id + "\":{\"effects\":{\"Loud\":{\"ms\":5000,\"longest\":5000,\"priority\":1,\"chance\":100}}}}}");
        s.BossVoicePause = true;
        return s;
    }

    static void Arrive(InstanceSessionPoe2 s) => s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);

    static List<double> Starts(InstanceSessionPoe2 s, double seconds)
    {
        Arrive(s);
        var at = new List<double>();
        for (int n = 0; n <= seconds * 50; n++)
            foreach (var m in s.Tick(n * 0.02))
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0)) at.Add(n * 0.02);
        return at;
    }

    [Theory]
    [InlineData(Miller, true, false)]
    [InlineData(Miller, false, true)]
    [InlineData(Other, true, true)]
    public void A_recorded_boss_strikes_again_as_his_action_ends(string id, bool on, bool waits)
    {
        RecordedBossesPoe2.NoPauses = on;
        var at = Starts(World(id), 30);
        var gaps = at.Zip(at.Skip(1), (a, b) => b - a).ToList();
        Assert.True(gaps.Count > 4);
        if (waits) Assert.All(gaps, g => Assert.InRange(g, 4.9, 6));
        else Assert.All(gaps, g => Assert.InRange(g, 1 - 1e-6, 1 + 0.04 + 1e-6));      // (recorded: at most 0.04 s)
    }

    [Fact]
    public void Every_recorded_boss_of_the_registry_goes_without_pauses()
    {
        foreach (string name in (string[])["SwollenMiller/SwollenMillerBoss", "Hags/UrchinHagBoss", "MudBurrower/MudBurrowerHeadBoss", "RustKing/TheRustKingBoss", "BeehiveBehemoth/FungusBehemoth",
            "HusbandMonster/HusbandMonster", "WifeMonster/WifeMonster", "BitterGuy/BitterGuyBoss", "CrowBell/CrowBellBoss_", "VoodooKing/VoodooKingBoss2", "VoodooKing/VoodooKingBoss3",
            "GuillotineExecutioner/GuillotineExecutioner"])
        {
            var script = InstanceSessionPoe2.BossScripts.Find("Metadata/Monsters/" + name);
            Assert.True(script is { NeverWaits: true, Rest: not null }, name);
        }
    }

    // Recorded in 12 fights: 25 % at first, evenly to all of it in 6.0 s.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_boss_takes_a_quarter_of_the_damage_as_the_fight_begins(bool on)
    {
        RecordedBossesPoe2.Taper = on;
        var s = World(Miller);
        Arrive(s);
        double began = double.NaN;
        for (int n = 0; double.IsNaN(began); n++)
        {
            Assert.True(n < 200);
            if (s.Tick(n * 0.02).Any(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId)) began = n * 0.02;
        }
        int Taken(double after)
        {
            int before = s.MonsterLife(0);
            foreach (var _ in s.DamageMonster(0, 1000, began + after, mitigated: true)) { }
            return before - s.MonsterLife(0);
        }
        // (The fight begins up to a decision before the first action.)
        foreach (var (after, share) in ((double, double)[])[(0, 0.25), (3, 0.625), (5.9, 0.9875), (6.5, 1)])
            Assert.InRange(Taken(after), (on ? share : 1) * 1000 - 1, Math.Min(1000, (on ? share : 1) * 1000 + 40));
    }

    [Fact]
    public void The_client_is_told_the_hidden_buff()
    {
        if (Data("buffs.json") is not { } file) return;
        var buffs = Poe2Buffs.Load(file);
        var s = World(Miller, buffs);
        Arrive(s);
        var sent = Enumerable.Range(0, 100).SelectMany(n => s.Tick(n * 0.02)).Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceBuffsPoe2.AddBuffId).ToList();
        uint boss = s.MonsterId(0);
        int row = buffs.Find(RecordedBossesPoe2.TaperBuff)!.Row;
        var told = Assert.Single(sent, m => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == boss);
        ushort instance = BinaryPrimitives.ReadUInt16BigEndian(told.AsSpan(13));
        Assert.Equal(InstanceBuffsPoe2.AddBuff(boss, instance, (ushort)row, boss, seconds: 6, data: [25]), told);
        Assert.False(s.HasBuff(boss, RecordedBossesPoe2.TaperBuff, 20));
    }

    // Recorded: the bar of the Miller gains twice what the byte says alone, that of the Wife no more than it.
    [Theory]
    [InlineData(Miller, true, 2.0)]
    [InlineData(Miller, false, 1.0)]
    [InlineData(Wife, true, 1.0)]
    public void A_boss_has_his_own_part_of_the_heavy_stun_threshold(string id, bool on, double times)
    {
        double Share(string of, bool stats)
        {
            (RecordedBossesPoe2.StunStats, RecordedBossesPoe2.Taper) = (stats, false);
            var s = World(of);
            (s.StunBar, s.StunMessages) = (true, true);
            Arrive(s);
            s.Tick(0);
            foreach (var _ in s.DamageMonster(0, 500, 0.1, mitigated: true)) { }
            return s.MonsterStunShare(0);
        }
        double plain = Share(Other, false), own = Share(id, on);
        Assert.True(plain > 0);
        Assert.Equal(times, own / plain, 1e-6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_client_is_told_the_stats_of_the_heavy_stun(bool on)
    {
        if (Data("animation-clips.json") is not { } clips || Data("monster-hit-types.json") is not { } types) return;
        RecordedBossesPoe2.StunStats = on;
        var s = World(Miller);
        (s.StunBar, s.AnimationClips, s.HitTypes) = (true, Poe2AnimationClips.Load(clips), Poe2HitTypes.Load(types));
        var sent = s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds).Concat(s.Tick(0)).ToList();
        // One after the other in the object: both thresholds, the length of his clip (2.6 s), his own percent (-50).
        int threshold = (int)Math.Floor(s.HitTypes.PoiseThreshold(10) * (s.HitTypes.Of(Miller)?.PoisePercent ?? 100) / 100.0);
        var stats = new BlobWriter().Stats([(StunPoe2.PoiseThresholdKey, threshold), (StunPoe2.IntermediaryPoiseThresholdKey, threshold), (StunPoe2.BaseHeavyStunDurationKey, 2600),
            (StunPoe2.VirtualHeavyStunThresholdKey, -50)]).ToArray()[1..];      // (without their count)
        Assert.Equal(on, sent.Any(m => m.AsSpan().IndexOf(stats) >= 0));
    }
}
