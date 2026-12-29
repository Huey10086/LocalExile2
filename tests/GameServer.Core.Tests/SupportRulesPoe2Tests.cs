using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The character's limits for support gems (InstanceSessionPoe2.SupportRules.cs), with the client's own tables.
public class SupportRulesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // A character of a level with these supports in Mace Strike, and 10 points of each attribute more than nothing.
    static string? RefusedBecause(string support, string[] socketed, int points = 1000, IReadOnlyDictionary<string, int>? stats = null, int level = 1)
    {
        var gem = GemNamed("Mace Strike");
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [new(gem.Hash, 1, 0), .. socketed.Select((n, k) => new SavedGem(GemNamed(n).Hash, 1, (byte)0, k))], [Still(205, 200, Many)], new Middle());
        typeof(InstanceSessionPoe2).GetField("_level", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, Convert.ChangeType(level, Hidden(s, "_level")!.GetType()));
        // Its attributes, on the sheet that is kept within a tick.
        WornStats.Set(s, "_keepSheet", true);
        WornStats.Call(s, "CurrentSheet");
        var sheet = (Poe2CharacterStats.Sheet)Hidden(s, "_sheet")!;
        WornStats.Set(s, "_sheet", sheet with { Strength = points, Dexterity = points, Intelligence = points });
        foreach (var (id, value) in stats ?? new Dictionary<string, int>()) s.BonusPlayerStats[id] = value;
        return (string?)WornStats.Call(s, "SupportRefused", GemNamed(support), socketed.Select(GemNamed));
    }

    // The file itself, whatever else is there: without the key the server lets Ignite I and II into one skill and says nothing.
    [Fact]
    public void The_supports_file_names_each_supports_category()
    {
        string gems = PresetWorldPoe2.Table("gems.json"), file = PresetWorldPoe2.Table("supports.json");
        if (!File.Exists(gems) && !File.Exists(file)) return;       // no game data here at all
        const string Old = "supports.json is missing or older than its generator: run scripts/re/poe2/supports.py again";
        Assert.True(File.Exists(file), Old);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        var families = doc.RootElement.GetProperty("supports").EnumerateArray().Where(s => s.TryGetProperty("family", out _))
            .GroupBy(s => s.GetProperty("name").GetString()!).ToDictionary(g => g.Key, g => g.First().GetProperty("family").EnumerateArray().Select(f => f.GetString()!).ToArray());
        Assert.True(families.Count > 0, Old);
        foreach (var (one, two) in new[] { ("Ignite I", "Ignite II"), ("Rage I", "Rage II"), ("Rage I", "Bloodthirst"), ("Fan The Flames I", "Fan The Flames II") })
            Assert.True(families.GetValueOrDefault(one)?.Intersect(families.GetValueOrDefault(two) ?? []).Any() == true, $"{one} and {two}: {Old}");
    }

    [Fact]
    public void A_skill_takes_one_support_of_a_category()
    {
        if (!HitSupports) return;
        Assert.Null(RefusedBecause("Rage II", []));
        Assert.Equal("ItemErrorSupportGemFamilyLimitReached", RefusedBecause("Rage II", ["Rage I"]));
        Assert.Equal("ItemErrorSupportGemFamilyLimitReached", RefusedBecause("Ignite II", ["Ignite I"]));
        Assert.Equal("ItemErrorSupportGemFamilyLimitReached", RefusedBecause("Bloodthirst", ["Rage I"]));   // another name, the same category
        Assert.Null(RefusedBecause("Brutality I", ["Rage I"]));
    }

    [Fact]
    public void Supports_ask_for_five_points_of_their_attribute_each()
    {
        if (!HitSupports) return;
        // With a lot of the attribute all are taken; without any more than the class has, one less for each five points.
        var gem = GemNamed("Brutality I");
        Assert.Equal(1, gem.SupportData!.Attribute);
        string[] red = ["Rage I", "Bleed I", "Stun I", "Fist of War I"];
        Assert.Null(RefusedBecause("Brutality I", red));
        Assert.Equal("StrRequirementError", RefusedBecause("Brutality I", red, points: -1000));
        int first = Enumerable.Range(0, 200).First(p => RefusedBecause("Brutality I", [], p) is null);
        Assert.Equal("StrRequirementError", RefusedBecause("Brutality I", [], first - 1));
        Assert.Equal(first + 5, Enumerable.Range(first, 100).First(p => RefusedBecause("Brutality I", ["Rage I"], p) is null));
        Assert.Equal(first + 20, Enumerable.Range(first, 100).First(p => RefusedBecause("Brutality I", red, p) is null));
        // Another colour's supports do not count.
        Assert.Equal(first, Enumerable.Range(first - 1, 100).First(p => RefusedBecause("Brutality I", ["Pierce I"], p) is null));
    }

    [Fact]
    public void Lineage_supports_are_one_to_a_character()
    {
        if (!HitSupports) return;
        const string One = "Uhtred's Augury";
        Assert.True(GemNamed(One).SupportData!.Lineage);
        Assert.Null(RefusedBecause(One, []));
        Assert.Equal("ItemErrorSupportGemLimitReached", RefusedBecause(One, [One]));
        Assert.NotEqual("ItemErrorSupportGemLimitReached", RefusedBecause(One, [One], stats: new Dictionary<string, int> { ["lineage_support_gem_limit_+"] = 1 }));
        Assert.Equal("ItemErrorSupportGemLimitReached", RefusedBecause("Precision I", ["Precision I"], stats: new Dictionary<string, int> { ["lineage_support_gem_limit_+"] = 1 }));
        Assert.Equal("ItemErrorSupportGemFamilyLimitReached", RefusedBecause("Brutality I", ["Brutality I"]));       // a common one: only this skill's category
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(16, 1)]
    [InlineData(17, 2)]
    [InlineData(33, 3)]
    [InlineData(100, 6)]
    public void Kalguuran_supports_are_limited_by_the_level_alone(int level, int most)
    {
        if (!HitSupports) return;
        Assert.Equal(most, PresetWorldPoe2.Gems.KalguuranLimit(level));
        string[] runes = ["Runic Infusion", "Healing Runes", "Runic Extraction", "Concussive Runes"];
        if (most >= runes.Length) return;
        Assert.Null(RefusedBecause(runes[most - 1], runes[..(most - 1)], points: 0, level: level));
        Assert.Equal("KalRequirementErrorSupports", RefusedBecause(runes[most], runes[..most], points: 0, level: level));
    }

    // SkillGemSupports is what the client itself recommends for each skill gem. The pairs its own types refuse, build 27491293.
    [Fact]
    public void Every_skill_gem_takes_the_supports_the_client_recommends_for_it()
    {
        if (!HitSupports) return;
        string file = Path.Combine("data", "poe2", "client-tables", "SkillGemSupports.json");
        if (!File.Exists(file)) return;
        var bySkillGem = PresetWorldPoe2.Gems.Gems.GroupBy(g => g.SkillGemsRow).ToDictionary(g => g.Key, g => g.First());
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        int pairs = 0;
        var refused = new List<string>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!bySkillGem.TryGetValue(row.GetProperty("SkillGem").GetInt32(), out var skill) || skill.SkillData is null) continue;
            foreach (var s in row.GetProperty("Supports").EnumerateArray())
            {
                if (!bySkillGem.TryGetValue(s.GetInt32(), out var support) || support.SupportData is null) continue;
                pairs++;
                if (SupportsPoe2.Taken(skill, [(support, 1)]).Count == 0) refused.Add($"{skill.Name}: {support.Name}");
            }
        }
        output.WriteLine($"{pairs} pairs, refused: {string.Join("; ", refused)}");
        Assert.True(pairs > 7000, $"{pairs}");
        Assert.Subset(new HashSet<string> { "Ice-Tipped Arrows: Frozen Spite", "Apocalypse: Mana Flare", "Apocalypse: Avowed Inexorable Critical", "Ancestral Cry: Burst Nova",
            "Scapegoat: Second Wind I", "Herald of Chayula: Expanse", "Herald of Chayula: Defy I" }, refused.ToHashSet());
    }

    // Magma Barrier's own effect is a buff; its counter-attack is the gem's second effect.
    [Fact]
    public void A_support_of_a_gems_second_effect_leaves_the_first_alone()
    {
        if (!HitSupports) return;
        var barrier = GemNamed("Magma Barrier");
        var fire = GemNamed("Fire Attunement");
        Assert.Single(SupportsPoe2.Taken(barrier, [(fire, 1)]));
        Assert.Empty(SupportsPoe2.Compatible(barrier, [(fire, 1)]));
        Assert.Empty(SupportsPoe2.Taken(barrier, [(GemNamed("Feeding Frenzy I"), 1)]));
    }

    [Theory]
    [InlineData("Uhtred's Exodus", 3, 0)]
    [InlineData("Uhtred's Omen", 2, 1)]
    [InlineData("Uhtred's Augury", 2, 2)]
    public void Uhtreds_supports_add_levels_beside_just_so_many_others(string support, int levels, int others)
    {
        if (!HitSupports) return;
        string[] more = ["Rage I", "Bleed I", "Stun I"];
        for (int n = 0; n <= more.Length; n++)
            Assert.Equal(20 + (n == others ? levels : 0), LevelWith("Mace Strike", [support, .. more[..n]]));
        // A support that does not support the skill is not "modifying" it.
        Assert.Equal(20 + levels, LevelWith("Mace Strike", [support, .. more[..others], "Feeding Frenzy I"]));
        SupportProof.Of(support, GemNamed(support).SupportData!.At(1)!.Stats.Keys.Single(k => k.StartsWith("supported_active_skill_gem_level_+", StringComparison.Ordinal)));
    }

    [Fact]
    public void Diallas_Desire_adds_a_level_and_quality()
    {
        if (!HitSupports) return;
        Assert.Equal((20, 21), (LevelWith("Mace Strike"), LevelWith("Mace Strike", "Dialla's Desire")));
        Assert.Equal((20, 21), (LevelWith("Skeletal Sniper"), LevelWith("Skeletal Sniper", "Dialla's Desire")));
        int Quality(params string[] supports)
        {
            var s = EquippedWith("Mace Strike", supports, 1, Still(205, 200, Many));
            return (((Poe2Gems.Gem Gem, int Level, byte Slot)?)WornStats.Call(s, "GemOf", First))!.Value.Gem.Quality;
        }
        Assert.Equal((0, 5), (Quality(), Quality("Dialla's Desire")));
        // An attack hits with it: Boneshatter's quality is 1 % more physical damage for each 1 %.
        int Physical(params string[] supports) => EquippedWith("Boneshatter", supports, 1, Still(205, 200, Many)).GemAttackOf(First)!.Value.Gem.Effect.Sets![0].Stats.GetValueOrDefault("active_skill_physical_damage_+%_final");
        Assert.Equal(Physical() + 5, Physical("Dialla's Desire"));
        SupportProof.Of("Dialla's Desire", "supported_active_skill_gem_level_+", "supported_active_skill_gem_quality_%");
    }

    [Fact]
    public void A_support_does_not_see_the_types_it_adds_itself_but_those_of_the_others()
    {
        if (!HitSupports) return;
        IReadOnlyList<string> Of(string skill, params string[] supports) => [.. SupportsPoe2.Compatible(GemNamed(skill), supports.Select(s => (GemNamed(s), 1))).Select(s => s.Gem.Name)];
        Assert.Equal(["Blade Eruption"], Of("Mace Strike", "Blade Eruption"));       // it adds the type it excludes
        Assert.Equal(["Expanse"], Of("Ice Nova", "Expanse"));
        Assert.Equal(["Excise"], Of("Ice Nova", "Excise"));
        Assert.Equal(["Expanse"], Of("Ice Nova", "Expanse", "Excise"));              // one cooldown, the first one's
        // For some weapons only: a bow's support on a mace's skill.
        Assert.Equal([6], GemNamed("Hyrri's Draw").SupportData!.Weapons);
        Assert.Empty(Of("Mace Strike", "Hyrri's Draw"));
        Assert.Empty(Of("Mace Strike", "Sharpened Blades"));
    }
}
