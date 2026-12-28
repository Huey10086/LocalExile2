using System.Collections.Concurrent;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class SkillSurveyPoe2Tests
{
    static Poe2Gems.Gem WithoutSupportStat(Poe2Gems.Gem g, string stat) => g with
    {
        SupportData = g.SupportData! with { Levels = [.. g.SupportData.Levels.Select(l => l with { Stats = l.Stats.Where(p => p.Key != stat).ToDictionary(p => p.Key, p => p.Value) })] },
    };

    /// <summary>
    /// Game_POE2_SUPPORT_SURVEY_OUT=&lt;file&gt;: every support gem that can be cut (Game_POE2_SURVEY_ONLY: a part of the name;
    /// Game_POE2_SURVEY_TIER: one level of uncut gem) in up to six skills it fits, in the fights of the skill survey, against
    /// the same skill without it; then without each of its stats.
    /// </summary>
    [Fact]
    public void Every_support_gem_that_can_be_cut_is_measured()
    {
        if (!PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100 || Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_SURVEY_OUT") is not { } file) return;
        string? only = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_ONLY"), tier = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_TIER");
        var table = PresetWorldPoe2.Gems;
        var skills = Player().Where(g => !Refused.Contains(g.Name)).ToList();
        var supports = table.Gems.Where(g => g is { Kind: Poe2Gems.SupportKind, SupportData: { CraftingLevel: > 0 } data } && !g.Name.Contains("DNT") && g.Name != "Coming Soon"
            && (only is null || g.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) && (tier is null || data.CraftingLevel == int.Parse(tier)))
            .OrderBy(g => g.SupportData!.CraftingLevel).ThenBy(g => g.Row).ToList();
        var scenes = Enum.GetValues<Scene>();
        var alone = new ConcurrentDictionary<string, Lazy<Fight[]>>();
        Fight[] Fights(Poe2Gems t, Poe2Gems.Gem skill, IReadOnlyList<SavedGem> gems) =>
            [.. scenes.Select(s => Play(t, skill, skill.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), s, true, gems))];
        bool Same(Fight[] a, Fight[] b) => a.Zip(b).All(p => p.First.World == p.Second.World);
        var results = new ConcurrentDictionary<int, Dictionary<string, object?>>();
        Parallel.For(0, supports.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
        {
            var support = supports[k];
            var tried = SkillsFor(support, skills);
            var stats = support.SupportData!.At(1)?.Stats.Keys.Order(StringComparer.Ordinal).ToList() ?? [];
            var seen = stats.ToDictionary(s => s, _ => new List<string>());
            List<string> changed = [], errors = [];
            foreach (var skill in tried)
            {
                var beside = Socketed(skill);
                var idle = alone.GetOrAdd(skill.Effect.Id, _ => new(() => Fights(table, skill, beside))).Value;
                IReadOnlyList<SavedGem> gems = [.. beside, new SavedGem(support.Hash, 1, 0, beside.Count(g => g.Slot == 0))];
                var with = Fights(table, skill, gems);
                errors.AddRange(with.Select(f => f.Error).OfType<string>());
                if (Same(with, idle)) continue;
                changed.Add(skill.Name);
                foreach (string stat in stats)
                    if (!Same(Fights(table.With(WithoutSupportStat(support, stat)), skill, gems), with)) seen[stat].Add(skill.Name);
            }
            results[k] = new()
            {
                ["row"] = support.Row, ["name"] = support.Name, ["effect"] = support.Effect.Id, ["tier"] = support.SupportData.CraftingLevel,
                ["skills"] = tried.Select(s => s.Name).ToList(), ["changed"] = changed, ["stats"] = seen,
                ["buckets"] = stats.ToDictionary(s => s, s => SupportsPoe2.Bucket(s)), ["errors"] = errors.Distinct().ToList(),
            };
        });
        var rows = Enumerable.Range(0, supports.Count).Select(k => results[k]).ToList();
        File.WriteAllText(file, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"{rows.Count} supports, {rows.Count(r => ((List<string>)r["changed"]!).Count == 0)} change nothing");
        Assert.All(rows, r => Assert.Empty((List<string>)r["errors"]!));
    }
}
