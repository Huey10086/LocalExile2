using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Count Geonor's and Tavakai's skills play their clips at the clips' own length by a flag of each skill (<see cref="Poe2SkillClipLength"/>).</summary>
[Collection(SharedState.Name)]
public class SkillClipLengthPoe2Tests : IDisposable
{
    readonly (bool Length, bool Shown, bool Steps) _before = (Poe2SkillClipLength.Enabled, BossShownPartsPoe2.Enabled, BossAttackStepsPoe2.Enabled);
    public SkillClipLengthPoe2Tests() => (Poe2SkillClipLength.Enabled, BossShownPartsPoe2.Enabled, BossAttackStepsPoe2.Enabled) = (true, true, false);
    public void Dispose() => (Poe2SkillClipLength.Enabled, BossShownPartsPoe2.Enabled, BossAttackStepsPoe2.Enabled) = _before;

    const string Geonor = "Metadata/Monsters/Baron/BaronBossHumanForm", GeonorMap = "Metadata/Monsters/Baron/BaronBossHumanFormMap",
        Tavakai = "Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss", Consumed = "Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3";
    const string Slam = "EAABaronHumanLacerateSlam";
    static readonly uint Own = InstanceSessionPoe2.UsesAnimationLengthStat, Virtual = InstanceSessionPoe2.VirtualUsesAnimationLengthStat;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static string? In(string file)
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", file)) ? Path.Combine(root, "data", "poe2", file) : null;
    }

    static (Poe2Bosses Table, Poe2AnimationClips Clips)? Load() => In("bosses.json") is { } b && In("animation-clips.json") is { } c ? (Poe2Bosses.Load(b), Poe2AnimationClips.Load(c)) : null;

    // The list in the code is the data's: every boss whose monster does not play its clips at their length, and of his skills with a clip those with the flag.
    [Fact]
    public void The_bosses_and_their_skills_are_those_of_the_data()
    {
        if (Load() is not var (table, clips)) return;
        int seen = 0;
        foreach (var boss in table.All)
        {
            Assert.Equal(!clips.TimesByClip(boss.Id), Poe2SkillClipLength.Has(boss.Id));
            if (!Poe2SkillClipLength.Has(boss.Id)) continue;
            foreach (var key in boss.Skills.Where(s => s.Played is { } k && s.Active != "transform" && clips.ClipNames(boss.Id, k).Any()).GroupBy(s => s.Played!))
            {
                seen++;
                Assert.All(key, s => Assert.True(Poe2SkillClipLength.Of(boss.Id, key.Key) == (s.Flags?.Contains(Poe2SkillClipLength.Flag) == true)
                    || s.Animation is null, $"{boss.Id} {s.Id} {key.Key}"));
            }
        }
        Assert.True(seen > 30, $"{seen}");
    }

    [Fact]
    public void Their_records_carry_the_length_in_ascending_order_and_no_other_bosss_do()
    {
        if (Load() is not var (table, _)) return;
        IReadOnlyList<(uint Key, int Value)> Record(string id, string skill) =>
            Poe2Bosses.SkillsFor(table.Find(id)!, 20, null).First(s => s.Id == table.Find(id)!.SkillId(skill)).SkillStats ?? [];
        foreach (var (id, skill) in new[] { (Geonor, Slam), (GeonorMap, Slam), (GeonorMap, "MAASBaronEndgameBasic"), (Tavakai, "MeleeAtAnimationSpeedBoss") }.Where(p => table.Find(p.Item1)?.SkillId(p.Item2) is not null))
        {
            var stats = Record(id, skill);
            Assert.Contains((Own, 1), stats);
            Assert.Contains((Virtual, 1), stats);
            Assert.Equal(stats.OrderBy(s => s.Key), stats);
        }
        Assert.DoesNotContain(Record(Geonor, "EASBaronBossHumanShapeshiftFromWolf"), s => s.Key == Own || s.Key == Virtual);
        Assert.All(table.All.Where(b => !Poe2SkillClipLength.Has(b.Id)), b => Assert.DoesNotContain(Poe2Bosses.SkillsFor(b, 20, null).SelectMany(s => s.SkillStats ?? []), s => s.Key == Virtual));
        Poe2SkillClipLength.Enabled = false;
        Assert.DoesNotContain(Record(Geonor, Slam), s => s.Key == Own || s.Key == Virtual);
    }

    sealed record Began(double At, string Skill, ushort Sequence, List<(double At, ushort Id)> Then, List<double> Hits);

    // His whole script against a player so many cells away who stands still.
    static List<Began>? Fight(string id, int cells, double seconds)
    {
        if (Load() is not var (table, clips) || table.Find(id) is not { } boss) return null;
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var script = InstanceSessionPoe2.BossScripts.Find(id) ?? InstanceSessionPoe2.LateScript(Poe2BossesLate.Load(In("bosses-late.json")!)[id], levels);
        var kind = new[] { "monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json" }.Select(In).OfType<string>()
            .Select(f => Poe2Monsters.Load(f).GetValueOrDefault(id)).OfType<Poe2Monsters.Variety>().First();
        var attack = new Poe2Monsters.Attack(1000, 1000, 1500, kind.MaximumAttackDistance, 1, 1);
        var monster = new Poe2Monster(id, 1, 20, new MonsterObjectPoe2(400, 400, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: Poe2Bosses.SkillsFor(boss, 20, attack)),
            kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, levels[19], attack);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 500_000_000), monsters: [monster], random: new Random(4))
            { AreaPushes = false, AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table };
        s.OverrideBoss(id, script with { OnAggro = null, Intro = null });
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var (began, life) = (new List<Began>(), s.PlayerLife);
        for (double t = 0; t < seconds; t += 0.02)
        {
            foreach (var m in s.Tick(t))
            {
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (type == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) - ActorSkillsPoe2.FirstSkillId is var k && k < boss.Skills.Count)
                    began.Add(new(t, boss.Skills[(int)k].Id, BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 3)), [], []));
                else if (began.Count > 0) began[^1].Then.Add((Math.Round(t - began[^1].At, 2), type));
            }
            if (s.PlayerLife < life && began.Count > 0) began[^1].Hits.Add(Math.Round(t - began[^1].At, 2));
            life = s.PlayerLife;
        }
        return began;
    }

    // He begins nothing before the clip of what he does has ended on the client.
    [Theory]
    [InlineData(Geonor)]
    [InlineData(GeonorMap)]
    [InlineData(Tavakai)]
    [InlineData(Consumed)]
    public void The_next_action_waits_for_the_end_of_the_clip(string id)
    {
        if (Fight(id, 12, 120) is not { } began || Load() is not var (table, clips)) return;
        Assert.True(began.Count > 10, $"{began.Count} actions: {string.Join(" ", began.Select(b => $"{b.At:0.0}:{b.Skill}"))}");
        Assert.True(began.Select(b => b.Skill).Distinct().Count() > 2);
        var boss = table.Find(id)!;
        foreach (var (a, next) in began.Zip(began.Skip(1)))
        {
            var key = boss.Skills.First(k => k.Id == a.Skill).Played ?? "Melee";
            double length = clips.ActionSeconds(id, key, a.Sequence, null, 1.5) ?? 0;
            Assert.True(next.At - a.At >= length - 0.03, $"{a.Skill} lasts {length:0.00} s, then {next.Skill} after {next.At - a.At:0.00}");
        }
    }

    /// <summary>The ice slam (the user, 2026-12-27: its ice "weirdly rotates back and forth"): the cuts and the slam strike when the clip shows them, and
    /// nothing turns or moves him before the clip is over, as the crack hangs on him.</summary>
    [Theory]
    [InlineData(Geonor, 10)]
    [InlineData(GeonorMap, 10)]
    [InlineData(GeonorMap, 25)]
    public void The_ice_slam_strikes_when_it_is_seen_and_leaves_him_standing(string id, int cells)
    {
        if (Fight(id, cells, 60) is not { } began) return;
        var slams = began.SkipLast(1).Where(b => b.Skill == Slam).ToList();
        Assert.NotEmpty(slams);
        foreach (var slam in slams)
        {
            string told = $"hits {string.Join(" ", slam.Hits)}; sent {string.Join(" ", slam.Then.Select(m => $"{m.At}:{m.Id:x}"))}";
            Assert.True(slam.Hits.Any(h => h is >= 3.58 and <= 3.70), told);
            Assert.All(slam.Hits, h => Assert.True(h is >= 1.24 and <= 1.90 or >= 3.58 and <= 3.70, told));
            var cuts = slam.Then.Where(m => m.Id == InstanceSkillsPoe2.TriggeredActionId).Select(m => m.At).ToList();
            Assert.Equal(2, cuts.Count);
            Assert.InRange(cuts[0], 1.24, 1.30);
            Assert.InRange(cuts[1], 1.63, 1.69);
            Assert.DoesNotContain(slam.Then, m => m.At is > 0.02 and < 5.1 && (m.Id is 0x1cb or 0x1dd or 0x1e0));
        }
    }
}
