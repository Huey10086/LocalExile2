using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    static Poe2Gems.Gem QualitySkill((string Name, int Permille)[] bonuses, int[]? sets = null, string id = "TestPlayer")
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "client-tables")).FullName;
            void Write(string name, object rows) =>
                File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(rows));
            Write("Stats", bonuses.Select((b, i) => new { _row = i + 10, Id = b.Name }));
            Write("GrantedEffects", new[] { new { _row = 36, Id = id } });
            Write("GrantedEffectQualityStats", new[] { new
            {
                GrantedEffect = 36, Stats = Enumerable.Range(10, bonuses.Length),
                StatsValuesPermille = bonuses.Select(b => b.Permille), ApplyToStatSets = sets ?? [],
                AddTypes = Array.Empty<int>(), AddMinionTypes = Array.Empty<int>(),
                AltStats = new[] { 10 }, AltStatValuesPermille = new[] { 9999000 }
            } });
            File.WriteAllText(Path.Combine(root, "client-tables.json"),
                JsonSerializer.Serialize(new { rows = new { Stats = bonuses.Length, GrantedEffects = 1, GrantedEffectQualityStats = 1 } }));
            var bare = Spell();
            var gem = bare with
            {
                Levels = [.. bare.Levels.Select(l => l with
                {
                    Combat = l.Combat! with { DurationMs = 4000, Hits = [new(0, 20), new(0, 0)] }
                })]
            };
            var result = new Poe2Gems([gem], []).WithClientTables(Poe2ClientTables.Load(root)).FindRow(gem.Row)!;
            _ = result.QualityIndex!.Value;
            return result;
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Quality_support_resolves_default_stats_per_effect_with_level_and_radius_before_area()
    {
        var skill = QualitySkill([("active_skill_base_area_of_effect_radius", 200), ("base_skill_effect_duration", 250000)]);
        var quality = Support(801, new() { [Poe2GemQuality.Key] = 5, ["supported_active_skill_gem_level_+"] = 1 });
        var area = Support(802, new() { ["base_skill_area_of_effect_+%"] = 300 });
        var changed = InstanceGemsPoe2.SupportedCombat(skill, 1, [(quality, 1), (area, 1)], out int level)!;
        Assert.Equal(2, level);
        Assert.Equal(42, changed.Hits[0].Radius);
        Assert.Equal(0, changed.Hits[1].Radius);
        Assert.Equal(5250, changed.DurationMs);
        var mods = SupportsPoe2.Modifiers(skill, [(quality, 1)]);
        var original = new Dictionary<string, int> { ["base_skill_effect_duration"] = 4000 };
        var withSets = changed with { Sets = [new(0, original, new Dictionary<string, (int, int)>(), new Dictionary<string, int>())] };
        var adjustedSet = Poe2GemQuality.ApplySets(skill, withSets, mods)!.Sets!.Single();
        Assert.Equal(5250, adjustedSet.Stats["base_skill_effect_duration"]);
        Assert.False(adjustedSet.Stats.ContainsKey("active_skill_base_area_of_effect_radius"));
        Assert.Equal(4000, original["base_skill_effect_duration"]);
        var bare = InstanceGemsPoe2.SupportedCombat(skill, 1, [])!;
        Assert.Equal(20, bare.Hits[0].Radius);
        Assert.Equal(4000, bare.DurationMs);
    }

    [Fact]
    public void Quality_scales_once_per_combined_total_and_uses_the_existing_timing_rules()
    {
        var skill = QualitySkill([("base_cast_speed_+%", 1500), ("base_cooldown_speed_+%", 1000)]);
        var left = Support(801, new() { [Poe2GemQuality.Key] = 3 });
        var right = Support(802, new() { [Poe2GemQuality.Key] = 3 });
        var m = SupportsPoe2.Modifiers(skill, [(left, 1), (right, 1)]);
        Assert.Empty(m.Unapplied);
        Assert.Equal(1 / 1.06, m.CooldownMultiplier, 7);
        Assert.Equal(1 / 1.09, InstanceGemsPoe2.SupportedCombat(skill, 1, [(left, 1), (right, 1)])!.ActionTimeMultiplier, 7);
    }

    [Fact]
    public void Quality_combines_projectiles_with_speed_once_and_never_creates_a_fractional_shot()
    {
        var skill = QualitySkill([("base_number_of_projectiles", 200), ("base_projectile_speed_+%", 1500)]);
        var quality = Support(801, new() { [Poe2GemQuality.Key] = 5 });
        var fraction = Support(802, new() { [Poe2GemQuality.Key] = 4 });
        var regular = Support(803, new() { ["number_of_additional_projectiles"] = 2, ["base_projectile_speed_+%"] = 20 });
        var full = SupportsPoe2.Modifiers(skill, [(quality, 1), (regular, 1)]);
        Assert.Equal(3, full.AdditionalProjectiles);
        Assert.Equal(1.27, full.ProjectileSpeedMultiplier, 7);
        Assert.Equal(0, SupportsPoe2.Modifiers(skill, [(fraction, 1)]).AdditionalProjectiles);
    }

    [Fact]
    public void Quality_scales_ailments_but_does_not_multiply_the_same_innate_final_stat_twice()
    {
        const string id = "active_skill_bleeding_effect_+%_final";
        var skill = QualitySkill([(id, 2000), ("active_skill_ignite_chance_+%_final", 1000)]);
        var quality = Support(801, new() { [Poe2GemQuality.Key] = 5 });
        var m = SupportsPoe2.Modifiers(skill, [(quality, 1)]);
        Assert.Equal(1.1, m.AilmentEffectOf(AilmentPoe2.Bleed), 7);
        Assert.Equal(21, m.AilmentChanceOf(AilmentPoe2.Ignite, 20), 7);
        var innate = skill with { Effect = skill.Effect with
        {
            Sets = [new("test", [], new Dictionary<string, int> { [id] = 50 })]
        } };
        var guarded = SupportsPoe2.Modifiers(innate, [(quality, 1)]);
        Assert.Equal(1, guarded.AilmentEffectOf(AilmentPoe2.Bleed));
        Assert.Contains(Poe2GemQuality.Key, guarded.Unapplied);
        Assert.Equal(21, guarded.AilmentChanceOf(AilmentPoe2.Ignite, 20), 7);
    }

    [Fact]
    public void Unknown_partial_or_mismatched_quality_keeps_the_gap_and_does_not_leak_into_other_sets()
    {
        var quality = Support(801, new() { [Poe2GemQuality.Key] = 5 });
        (string Name, int Permille)[] bonus = [("base_cast_speed_+%", 1000)];
        foreach (var skill in new[] { Spell(), QualitySkill(bonus, [1]), QualitySkill(bonus, id: "Other") })
        {
            var m = SupportsPoe2.Modifiers(skill, [(quality, 1)]);
            Assert.Contains(Poe2GemQuality.Key, m.Unapplied);
            Assert.Equal(0, m.CastSpeedIncrease);
        }
        var mixed = QualitySkill([.. bonus, ("not_yet_modelled", 100)]);
        var applied = SupportsPoe2.Modifiers(mixed, [(quality, 1)]);
        Assert.Contains(Poe2GemQuality.Key, applied.Unapplied);
        Assert.Equal(5, applied.CastSpeedIncrease);
    }
}
