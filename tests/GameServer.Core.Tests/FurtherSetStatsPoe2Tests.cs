using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The stats lists of a skill record's further stat sets (Poe2FurtherSetStats), read as the client reads them: a list's
/// own value, else the main list's (0x142b60d80).</summary>
[Collection(SharedState.Name)]
public class FurtherSetStatsPoe2Tests(ITestOutputHelper output)
{
    static bool Ready => PresetWorldPoe2.Ready;
    static IEnumerable<Poe2Gems.Gem> Further => PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && g.Effect.Sets is { Count: > 1 });
    static readonly Dictionary<uint, string> Names = Poe2StatSetKeys100.ByName.ToDictionary(k => k.Value, k => k.Key);

    static GrantedSkillPoe2? Record(Poe2Gems.Gem gem, int level) => gem.At(level) is null ? null : InstanceGemsPoe2.Skill(gem, level, 0);

    // What the client gets for a stat of a set; the main set is 0.
    static int Read(GrantedSkillPoe2 s, int set, uint key)
    {
        if (set > 0) foreach (var x in s.FurtherSetStats![set - 1]) if (x.Key == key) return x.Value;
        foreach (var x in s.RecordStats ?? []) if (x.Key == key) return x.Value;
        return 0;
    }

    static int Read(GrantedSkillPoe2 s, int set, string stat) => Read(s, set, Poe2FurtherSetStats.KeyOf(stat)!.Value);

    static int Last(Poe2Gems.Gem gem) => gem.At(20) is null ? 1 : 20;

    [Fact]
    public void Every_further_set_reads_its_own_stats_and_none_it_ignores()
    {
        if (!Ready) return;
        int checkedSets = 0;
        var wrong = new List<string>();
        foreach (var gem in Further)
            foreach (int level in new[] { 1, Last(gem) }.Distinct())
            {
                if (Record(gem, level) is not { } record) continue;
                var combat = gem.At(level)!.Combat;
                Assert.Equal(gem.Effect.Sets!.Count - 1, record.AdditionalStatSetRows!.Count);
                Assert.Equal(gem.Effect.Sets.Count - 1, record.FurtherSetStats!.Count);
                for (int k = 1; k < gem.Effect.Sets.Count; k++, checkedSets++)
                {
                    var set = gem.Effect.Sets[k];
                    foreach (string flag in set.Flags)
                        if (Read(record, k, flag) == 0) wrong.Add($"{gem.Effect.Id}#{k} {flag}");
                    foreach (string stat in set.Stats.Keys)
                        if (Read(record, k, stat) != gem.Effect.Stat(combat, k, stat)) wrong.Add($"{gem.Effect.Id}#{k} {stat}");
                    foreach (string stat in set.Ignores)
                        if (gem.Effect.Own(combat, k, stat) is null && !set.Flags.Contains(stat) && Read(record, k, stat) != 0) wrong.Add($"{gem.Effect.Id}#{k} ignores {stat}");
                }
            }
        Assert.Empty(wrong);
        Assert.True(checkedSets > 300, $"{checkedSets} sets");
    }

    // The storm's stages and its radius by them are read from the storm's own set (0x141db8960, 0x141db9320): without the final it has none.
    [Theory]
    [InlineData("WhirlingSlashPlayer")]
    [InlineData("WhirlwindLancePlayer")]
    public void A_whirlwinds_storm_says_its_most_stages(string effect)
    {
        if (!Ready) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        int most = gem.Effect.Stat(gem.At(1)!.Combat, 1, "sandstorm_swipe_max_stages");
        Assert.True(most > 1);
        Assert.Equal((0, most), (Read(Record(gem, 1)!, 0, "virtual_sandstorm_swipe_max_stages"), Read(Record(gem, 1)!, 1, "virtual_sandstorm_swipe_max_stages")));
    }

    // The client's action starts set 1 when the grenade's flight ends, unless the set says it is a small one (0x141d3f0b0).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Cluster_Grenades_small_grenades_say_what_they_are(int level)
    {
        if (!Ready) return;
        var gem = SkillsEastWorldPoe2.Gem("ClusterGrenadePlayer");
        var record = Record(gem, level)!;
        int count = gem.Effect.Stat(gem.At(level)!.Combat, 1, "base_number_of_projectiles");
        Assert.True(count > 1);
        Assert.Equal((0, 1), (Read(record, 0, "is_cluster_grenade_bomblet"), Read(record, 1, "is_cluster_grenade_bomblet")));
        Assert.Equal((0, 1), (Read(record, 0, "virtual_projectiles_nova"), Read(record, 1, "virtual_projectiles_nova")));
        uint made = Poe2SkillStatKeys.ByName["virtual_base_number_of_projectiles"];
        Assert.Equal((1, count), (Read(record, 0, made), Read(record, 1, made)));
        Assert.Equal(gem.Effect.Stat(gem.At(level)!.Combat, 1, "base_skill_detonation_time"), Read(record, 1, "grenade_fuse_duration"));
    }

    [Fact]
    public void The_record_carries_the_lists_and_only_what_differs()
    {
        if (!Ready) return;
        foreach (var gem in Further)
        {
            if (Record(gem, 1) is not { } record) continue;
            Assert.All(record.FurtherSetStats!, (list, k) => Assert.All(list, s => Assert.NotEqual(Read(record, 0, s.Key), s.Value)));
            byte[] full = Written(record), empty = Written(record with { FurtherSetStats = null });
            int lists = record.FurtherSetStats!.Sum(list => Lists(list) - Lists(null));
            Assert.Equal(empty.Length + lists, full.Length);
        }

        static byte[] Written(GrantedSkillPoe2 s) { var w = new BlobWriter(); ActorSkillsPoe2.WriteRecord(w, s); return w.ToArray(); }
        static int Lists(IReadOnlyList<(uint, int)>? list) { var w = new BlobWriter(); w.Stats(list); return w.ToArray().Length; }
    }

    // The client takes a grenade's fuse from the record alone (0x141d3f800); the numbers are the gems' base_skill_detonation_time.
    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 3000)]
    [InlineData("FlashGrenadePlayer", 850)]
    [InlineData("OilGrenadePlayer", 1600)]
    [InlineData("ToxicGrenadePlayer", 2000)]
    [InlineData("ShockGrenadePlayer", 2500)]
    [InlineData("SulphiteGrenadePlayer", 2500)]
    public void A_grenades_record_says_when_it_goes_off(string id, int ms)
    {
        if (!Ready) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id);
        var slower = new Dictionary<string, int> { ["grenade_fuse_duration_+%"] = 30, ["skill_detonation_time_+%"] = 20 };
        foreach (int level in new[] { 1, Last(gem) }.Distinct())
        {
            Assert.Equal(ms, Read(InstanceGemsPoe2.Skill(gem, level, 0)!, 0, "grenade_fuse_duration"));
            Assert.Equal(ms * 3 / 2, Read(InstanceGemsPoe2.Skill(gem, level, 0, playerStats: slower)!, 0, "grenade_fuse_duration"));
        }
        // Short Fuse: the support's own factor.
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && SupportsPoe2.Compatible(gem, [(g, 1)]).Count == 1
            && SupportsPoe2.Modifiers(gem, [(g, 1)], null).Stat("support_fast_forward_detonation_time_+%_final") < 0);
        int less = SupportsPoe2.Modifiers(gem, [(support, 1)], null).Stat("support_fast_forward_detonation_time_+%_final");
        Assert.Equal(ms * (100 + less) / 100, Read(InstanceGemsPoe2.Skill(gem, 1, 0, supports: [(support, 1)])!, 0, "grenade_fuse_duration"));
    }

    // What the client's projectile asks at each touch (0x141d13d80, 0x141d162c0), by the keys of 1.0.1's stat table.
    [Theory]
    [InlineData("ExplosiveGrenadePlayer")]
    [InlineData("FlashGrenadePlayer")]
    [InlineData("OilGrenadePlayer")]
    [InlineData("ToxicGrenadePlayer")]
    [InlineData("ShockGrenadePlayer")]
    [InlineData("SulphiteGrenadePlayer")]
    public void A_grenades_record_says_that_it_bounces_and_Adhesive_Grenades_that_it_does_not_off_the_ground(string id)
    {
        if (!Ready) return;
        const uint grenade = 0x4c11, bounces = 0x4550, sticks = 0x5018;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id);
        var alone = InstanceGemsPoe2.Skill(gem, 1, 0)!;
        Assert.Equal((1, 1, 0), (Read(alone, 0, grenade), Read(alone, 0, bounces), Read(alone, 0, sticks)));
        var adhesive = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Adhesive Grenades I");
        Assert.Equal(1, Read(InstanceGemsPoe2.Skill(gem, 1, 0, supports: [(adhesive, 1)])!, 0, sticks));
        Assert.Equal(0, Read(InstanceGemsPoe2.Skill(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "LightningArrowPlayer"), 1, 0)!, 0, grenade));
        try
        {
            Poe2SkillRecordStats.GrenadeBounce = false;
            Assert.Equal(0, Read(InstanceGemsPoe2.Skill(gem, 1, 0)!, 0, bounces));
        }
        finally { Poe2SkillRecordStats.GrenadeBounce = true; }
    }

    [Fact]
    public void Every_grenade_has_a_fuse_in_its_record_but_the_refused_ones()
    {
        if (!Ready) return;
        var grenades = PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Is("Grenade") && g.Effect.Stat(g.At(1)?.Combat, 0, "base_skill_detonation_time") > 0).DistinctBy(g => g.Effect.Id).ToList();
        Assert.Equal(8, grenades.Count);
        Assert.All(grenades, g => Assert.Equal(!InstanceSessionPoe2.HangsTheClient.Contains(g.Effect.Id), Read(InstanceGemsPoe2.Skill(g, 1, 0)!, 0, "grenade_fuse_duration") > 0));
        // The small grenades of Cluster Grenade keep theirs, with the player's: it is in their own set's list.
        var cluster = grenades.First(g => g.Effect.Id == "ClusterGrenadePlayer");
        Assert.Equal(4500, Read(InstanceGemsPoe2.Skill(cluster, 1, 0, playerStats: new Dictionary<string, int> { ["skill_detonation_time_+%"] = 50 })!, 1, "grenade_fuse_duration"));
    }

    // The lab opens them by name: then their record is what it would be without the refusal.
    [Theory]
    [InlineData("ClusterGrenadePlayer", 2000)]
    [InlineData("MeleeGrenadeLauncherPlayer", 1500)]
    public void A_refused_grenade_has_its_fuse_once_it_is_opened_by_name(string id, int ms)
    {
        if (!Ready) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id);
        int Fuse(int level) => Read(InstanceGemsPoe2.Skill(gem, level, 0)!, 0, "grenade_fuse_duration");
        var before = InstanceSessionPoe2.UntriedDefault;
        try
        {
            foreach (int level in new[] { 1, Last(gem) }.Distinct())
            {
                InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("all");
                Assert.Equal(0, Fuse(level));
                InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(id);
                Assert.Equal(ms, Fuse(level));
            }
        }
        finally { InstanceSessionPoe2.UntriedDefault = before; }
    }

    // The client's lists of a monster's skill: what a set has of its own adds to the main set's, what it ignores is 0.
    [Fact]
    public void Every_monster_skill_with_a_further_set_says_what_it_has()
    {
        if (!Ready) return;
        var records = MonsterRecords(all: true);
        Assert.True(records.Count >= 60, $"{records.Count} skills");
        var wrong = new List<string>();
        foreach (var (id, record) in records)
        {
            if (record.FurtherSetStats is not { } lists) { wrong.Add($"{id} has no lists"); continue; }
            var effect = Poe2MonsterSetStats100.ByRow[record.EffectsPerLevelRow];
            Assert.Equal((id, record.AdditionalStatSetRows!.Count), (effect.Id, lists.Count));
            var main = effect.Sets![0];
            for (int k = 1; k < effect.Sets.Count; k++)
            {
                var set = effect.Sets[k];
                foreach (var (stat, own) in set.Stats)
                {
                    int want = own + (set.Ignores.Contains(stat) ? 0 : main.Stats.GetValueOrDefault(stat));
                    if (Read(record, k, stat) != want) wrong.Add($"{id}#{k} {stat} {Read(record, k, stat)}, not {want}");
                }
                foreach (string flag in set.Flags) if (Read(record, k, flag) == 0) wrong.Add($"{id}#{k} {flag}");
                foreach (string stat in set.Ignores)
                    if (!set.Stats.ContainsKey(stat) && !set.Flags.Contains(stat) && Read(record, k, stat) != 0) wrong.Add($"{id}#{k} ignores {stat}");
                Assert.All(lists[k - 1], s => Assert.NotEqual(Read(record, 0, s.Key), s.Value));
            }
        }
        Assert.Empty(wrong);
    }

    // The skills a weapon brings itself (Sword Slash, a wand's bolt) are made from the gem table, but not as a gem's.
    [Fact]
    public void A_weapons_own_attack_has_the_lists_of_its_further_sets()
    {
        if (!Ready) return;
        int with = 0;
        foreach (var weapon in PresetWorldPoe2.Items.Values.Where(i => i.Weapon is not null))
            foreach (var record in Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior), weapon, null, PresetWorldPoe2.Gems).Where(r => r.AdditionalStatSetRows is { Count: > 0 }))
            {
                with++;
                Assert.Equal(record.AdditionalStatSetRows!.Count, record.FurtherSetStats?.Count);
                var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Levels.Any(l => l.EffectsPerLevelRow == record.EffectsPerLevelRow));
                for (int k = 1; k < gem.Effect.Sets!.Count; k++)
                    foreach (string flag in gem.Effect.Sets[k].Flags) Assert.NotEqual(0, Read(record, k, flag));
            }
        Assert.True(with > 0);
    }

    // GrantedEffectStatSets: 40 % of the main set and 20, 60 and 80 of the further ones, none ignored.
    [Fact]
    public void A_fire_melees_further_sets_convert_more()
    {
        if (!Ready) return;
        var record = MonsterRecords(all: true)["CentipedeReactorGuardianFireCombo"];
        Assert.Equal([60, 100, 120], Enumerable.Range(1, 3).Select(k => Read(record, k, "active_skill_base_physical_damage_%_to_convert_to_fire")));
    }

    // A set with a value of its own for a stat of the main set waits for a proof that the two add up for a monster.
    [Fact]
    public void A_monsters_set_that_repeats_a_main_value_is_left_empty_by_default()
    {
        if (!Ready) return;
        SortedDictionary<string, GrantedSkillPoe2> some = MonsterRecords(), all = MonsterRecords(all: true);
        int left = 0, sent = 0;
        foreach (var (id, record) in some)
            for (int k = 1; k <= record.FurtherSetStats!.Count; k++)
            {
                bool repeats = Poe2FurtherSetStats.Repeats(Poe2MonsterSetStats100.ByRow[record.EffectsPerLevelRow], k);
                Assert.Equal(repeats ? [] : all[id].FurtherSetStats![k - 1], record.FurtherSetStats[k - 1]);
                if (repeats) left++; else sent++;
            }
        output.WriteLine($"{sent} sets sent, {left} left empty");
        Assert.True(left > 0 && sent > 0);
        // Blazing Lance's wall: 4 s in both of its sets. The sniper's cloud has its 8 s in the further one alone.
        Assert.Equal((0, 8000), (Read(some["BloodKnightBlazingLance"], 2, "skill_effect_duration"), Read(all["BloodKnightBlazingLance"], 2, "skill_effect_duration")));
        Assert.Equal(8000, Read(some["GasShotSkeletonSniperMinion"], 1, "skill_effect_duration"));
    }

    // Every monster and boss skill of the data with a further set, as its record is made.
    static SortedDictionary<string, GrantedSkillPoe2> MonsterRecords(bool all = false)
    {
        bool before = Poe2FurtherSetStats.RepeatedMonsterSets;
        Poe2FurtherSetStats.RepeatedMonsterSets = all;
        try { return MakeMonsterRecords(); }
        finally { Poe2FurtherSetStats.RepeatedMonsterSets = before; }
    }

    static SortedDictionary<string, GrantedSkillPoe2> MakeMonsterRecords()
    {
        var made = new SortedDictionary<string, GrantedSkillPoe2>(StringComparer.Ordinal);
        void Add(string id, int[][] levels, IReadOnlyList<(uint Key, int Value)> stats)
        {
            if (levels.FirstOrDefault() is { Length: > 3 } row)
                made[id] = Poe2FurtherSetStats.ForMonster(new(ActorSkillsPoe2.FirstSkillId, (uint)row[1], (uint)row[2], AdditionalStatSetRows: [.. row.Skip(3).Select(r => (uint)r)], SkillStats: stats));
        }
        foreach (var s in Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).All.SelectMany(m => m.Skills)) Add(s.Id, s.Levels, s.RecordStats());
        foreach (var s in Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")).All.SelectMany(b => b.Skills)) Add(s.Id, s.Levels, s.RecordStats());
        return made;
    }

    /// <summary>For the live lab: the same of the monsters' and bosses' skills.</summary>
    [Fact]
    public void What_the_client_sees_differently_of_monsters()
    {
        if (!Ready) return;
        foreach (var (id, record) in MonsterRecords(all: true))
            for (int k = 1; k <= (record.FurtherSetStats?.Count ?? 0); k++)
                output.WriteLine($"{id}#{k}\t{(Poe2FurtherSetStats.Repeats(Poe2MonsterSetStats100.ByRow[record.EffectsPerLevelRow], k) ? "only =all" : "default")}\t" + string.Join(", ", record.FurtherSetStats![k - 1].Select(s =>
                    $"{Names.GetValueOrDefault(s.Key) ?? Poe2SkillStatKeys.ByName.FirstOrDefault(n => n.Value == s.Key).Key ?? $"0x{s.Key:x}"} {Read(record, 0, s.Key)}>{s.Value}")));
    }

    /// <summary>For the live lab: every stat the client reads of a further set otherwise than from the main list.</summary>
    [Fact]
    public void What_the_client_sees_differently()
    {
        if (!Ready) return;
        foreach (var gem in Further.OrderBy(g => g.Effect.Id, StringComparer.Ordinal))
        {
            if (Record(gem, Last(gem)) is not { } record) continue;
            for (int k = 1; k <= record.FurtherSetStats!.Count; k++)
                output.WriteLine($"{gem.Effect.Id}#{k}\t{gem.Name}\t" + string.Join(", ", record.FurtherSetStats[k - 1].Select(s =>
                    $"{Names.GetValueOrDefault(s.Key) ?? Poe2SkillStatKeys.ByName.FirstOrDefault(n => n.Value == s.Key).Key ?? $"0x{s.Key:x}"} {Read(record, 0, s.Key)}>{s.Value}")));
        }
    }
}
