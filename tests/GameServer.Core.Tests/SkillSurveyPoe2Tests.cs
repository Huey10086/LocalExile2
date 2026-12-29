using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>
/// What the server does with every player skill gem, measured and not read: each gem is used in the same seeded fights by a
/// character that has nothing else, and what happens is compared with the same fights without a use. With
/// Game_POE2_SURVEY_OUT=&lt;file&gt; every stat its data names is then taken away in turn and the fights are played again: a stat
/// whose absence changes nothing is one the server does not play. scripts/re/poe2/skill_survey.py makes
/// Agents/docs/poe2-skill-survey.md of the file.
/// </summary>
public partial class SkillSurveyPoe2Tests(ITestOutputHelper output) : SkillSurveyKitPoe2
{




    // ---- Taking a stat away ------------------------------------------------------------------------------------------------

    // The damage of one stat set gone: its base damage, its damage over time, or half of its share of the weapon's.
    static Poe2Gems.Combat WithoutDamage(Poe2Gems.Combat c, int set)
    {
        // A spell's main damage stands beside the sets too.
        if (set == 0) c = c with { BaseMinimum = 0, BaseMaximum = 0 };
        int multiplier = c.Sets?.FirstOrDefault(l => l.Set == set)?.Multiplier ?? 0;
        return c with
        {
            Sets = c.Sets?.Select(l => l.Set != set ? l : l with { Damage = new Dictionary<string, (int, int)>(), Dot = new Dictionary<string, int>(), Multiplier = -5000 + l.Multiplier / 2 }).ToList(),
            Hits = [.. c.Hits.Select(h => h.Multiplier == multiplier ? h with { Multiplier = -5000 + h.Multiplier / 2 } : h)],
        };
    }

    // The same damage twice: a part that shares its damage with another shows only so whether the server reads it.
    static Poe2Gems.Combat Doubled(Poe2Gems.Combat c, int set)
    {
        if (set == 0) c = c with { BaseMinimum = 2 * c.BaseMinimum, BaseMaximum = 2 * c.BaseMaximum };
        int multiplier = c.Sets?.FirstOrDefault(l => l.Set == set)?.Multiplier ?? 0;
        return c with
        {
            Sets = c.Sets?.Select(l => l.Set != set ? l : l with
            {
                Damage = l.Damage.ToDictionary(p => p.Key, p => (2 * p.Value.Item1, 2 * p.Value.Item2)),
                Dot = l.Dot.ToDictionary(p => p.Key, p => 2 * p.Value), Multiplier = 10000 + 2 * l.Multiplier,
            }).ToList(),
            Hits = [.. c.Hits.Select(h => h.Multiplier == multiplier ? h with { Multiplier = 10000 + 2 * h.Multiplier } : h)],
        };
    }

    static Poe2Gems.Gem WithDamage(Poe2Gems.Gem g, int set, bool shot, Func<Poe2Gems.Combat, int, Poe2Gems.Combat> change) => g with
    {
        Levels = [.. g.Levels.Select(l => l with { Combat = l.Combat is not { } c ? null : !shot ? change(c, set) : c.Shot is { } s ? c with { Shot = s with { Combat = change(s.Combat, set) } } : c })],
    };

    static string Record(Poe2Gems table, Poe2Gems.Gem g, int level) => string.Join(";", InstanceGemsPoe2.Skill(g, level, 0)?.RecordStats?.Select(r => $"{r.Key:x}={r.Value}") ?? []);

    // Where the world with the skill first departs from the one without it.
    static string? Difference(Fight with, Fight without)
    {
        for (int k = 0; k < Math.Min(with.Looks?.Count ?? 0, without.Looks?.Count ?? 0); k++)
        {
            string a = with.Looks![k], b = without.Looks![k];
            if (a == b) continue;
            int at = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], Math.Min(a.Length, b.Length)), from = Math.Max(0, at - 60);
            return $"{k * 0.2:0.0} s: {a[from..Math.Min(a.Length, at + 80)]} | {b[from..Math.Min(b.Length, at + 80)]}";
        }
        return null;
    }

    // A fight without a use knows the gem only by its class, its weapon, the gems of the other slots and the corpse it needs: played once for each.
    static Fight IdleFight(ConcurrentDictionary<string, Lazy<Fight>> played, Poe2Gems.Gem gem, int level, Scene scene, IReadOnlyList<SavedGem> socketed, int monsterLevel, bool strike, bool told) =>
        played.GetOrAdd($"{ClassOf(gem)} {WeaponFor(gem)} {string.Join(",", socketed.Where(g => g.Slot != 0))} {scene} {monsterLevel} {strike} {NeedsSpectre(gem)}",
            _ => new(() => Play(PresetWorldPoe2.Gems, gem, level, scene, false, socketed, monsterLevel, strike, told))).Value;

    // Without `stats` nobody reads the digests and what each moment looked like, so the fights do not write them down.
    static Dictionary<string, object?> Survey(Poe2Gems.Gem gem, bool stats, ConcurrentDictionary<string, Lazy<Fight>> idleFights)
    {
        var table = PresetWorldPoe2.Gems;
        int level = gem.Levels.Where(l => l.GemLevel <= 20).Select(l => l.GemLevel).DefaultIfEmpty(1).Max();
        var socketed = Socketed(gem);
        var scenes = Enum.GetValues<Scene>();
        Fight[] All(Poe2Gems t, Poe2Gems.Gem g) => [.. scenes.Select(s => Play(t, g, level, s, true, socketed, told: stats))];
        Fight Idle(Scene s, int monsters, bool strike) => IdleFight(idleFights, gem, level, s, socketed, monsters, strike, stats);
        var idle = scenes.Select(s => Idle(s, HighLevel, true)).ToArray();
        var full = All(table, gem);
        // Without the player's own attacks between the uses: what the skill does by itself, at its first and its last level.
        Fight[] Alone(int at, int monsters) => [.. scenes.Select(s => Play(table, gem, at, s, true, socketed, monsters, strike: false, told: stats))];
        Fight[] AloneIdle(int monsters) => [.. scenes.Select(s => Idle(s, monsters, false))];
        var (firstIdle, first) = (AloneIdle(LowLevel), Alone(gem.Levels[0].GemLevel, LowLevel));
        var (lastIdle, last) = (AloneIdle(HighLevel), Alone(level, HighLevel));
        var seen = new SortedSet<string>(scenes.SelectMany((_, k) => full[k].Seen.Except(idle[k].Seen).Concat(first[k].Seen.Except(firstIdle[k].Seen))), StringComparer.Ordinal);
        var result = new Dictionary<string, object?>
        {
            ["row"] = gem.Row, ["id"] = gem.Id, ["name"] = gem.Name, ["effect"] = gem.Effect.Id, ["kind"] = gem.Kind, ["tier"] = gem.CraftingLevel, ["weapon"] = WeaponFor(gem),
            ["class"] = ClassOf(gem).ToString(), ["weapons"] = gem.Weapons, ["requires"] = new[] { gem.Strength, gem.Dexterity, gem.Intelligence }, ["path"] = GemCoveragePoe2.HandlerOf(gem), ["fallback"] = GemCoveragePoe2.FallbackOf(gem),
            ["answered"] = first.Any(f => f.Answered), ["answeredHigh"] = full.Any(f => f.Answered),
            ["damage"] = scenes.Select((s, k) => (s, Lost: Math.Round(first[k].Lost - firstIdle[k].Lost))).ToDictionary(x => x.s.ToString(), x => x.Lost),
            ["damageHigh"] = scenes.Select((s, k) => (s, Lost: Math.Round(last[k].Lost - lastIdle[k].Lost))).ToDictionary(x => x.s.ToString(), x => x.Lost),
            ["seen"] = seen, ["errors"] = full.Concat(first).Concat(idle).Concat(last).Concat(firstIdle).Concat(lastIdle).Select(f => f.Error).OfType<string>().Distinct().ToList(),
            ["changes"] = scenes.Any(s => last[(int)s].Around != lastIdle[(int)s].Around || first[(int)s].Around != firstIdle[(int)s].Around),
            ["differs"] = scenes.Select(s => Difference(last[(int)s], lastIdle[(int)s])).FirstOrDefault(d => d is not null),
            ["hits"] = (last[0].Hits ?? []).Take(12).ToList(),
            ["taken"] = new[] { idle[(int)Scene.Attacked].Taken, full[(int)Scene.Attacked].Taken },
            ["withAttacks"] = scenes.ToDictionary(s => s.ToString(), s => Math.Round(full[(int)s].Lost - idle[(int)s].Lost)),
            ["record"] = InstanceGemsPoe2.Skill(gem, level, 0)?.RecordStats?.Select(r => r.Key).Distinct().ToList(),
        };
        if (!stats) return result;
        string record = Record(table, gem, level);
        result["repeatable"] = All(table, gem).Zip(full).All(p => p.First.World == p.Second.World);
        string Effect(Poe2Gems.Gem changed)
        {
            var other = table.With(changed);
            bool sent = false;
            foreach (var s in scenes)
            {
                var fight = Play(other, changed, level, s, true, socketed);
                if (fight.World != full[(int)s].World || fight.Error != full[(int)s].Error) return "world";
                sent |= fight.Sent != full[(int)s].Sent;
            }
            return Record(table, changed, level) != record ? "record" : sent ? "sent" : "nothing";
        }
        result["stats"] = Stats(gem, level).ToDictionary(s => s, s => Effect(Without(gem, s)));
        var combat = gem.At(level)?.Combat;
        var parts = new Dictionary<string, string>();
        string Damaged(int set, bool shot) => Effect(WithDamage(gem, set, shot, WithoutDamage)) is not "world" and var how
            && Effect(WithDamage(gem, set, shot, Doubled)) != "world" ? how : "world";
        foreach (var (c, shot) in new[] { (combat, false), (combat?.Shot?.Combat, true) })
            foreach (var set in c?.Sets ?? [])
                if (set.Damage.Count > 0 || set.Dot.Count > 0 || set.Multiplier != 0 || shot)
                    parts[shot ? $"shot {set.Set}" : gem.Effect.Sets is { } own && set.Set < own.Count ? own[set.Set].Id : $"set {set.Set}"] = Damaged(set.Set, shot);
        result["parts"] = parts;
        return result;
    }

    /// <summary>A class of its own, so that this long one runs beside the others of the survey.</summary>
    public class EverySkillPoe2Tests(ITestOutputHelper output)
    {
        [Theory]
        [InParts(26)]
        [Trait("Speed", "Slow")]
        public void Every_skill_that_can_be_cut_is_answered_but_the_known_ones(int part, int parts) => EverySkill(output, part, parts);
    }

    // The fights without a use that the parts in one test program share.
    static readonly ConcurrentDictionary<string, Lazy<Fight>> IdleFights = new();

    static void EverySkill(ITestOutputHelper output, int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        string? file = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_OUT");
        string? only = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_ONLY");
        if (file is not null && part > 0) return;        // the first part writes the whole
        var gems = InPartsAttribute.Of(Player().Where(g => only is null || g.Name.Contains(only, StringComparison.OrdinalIgnoreCase)), part, parts, whole: file is not null);
        var results = new ConcurrentDictionary<int, Dictionary<string, object?>>();
        Parallel.For(0, gems.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => results[i] = Survey(gems[i], file is not null, IdleFights));
        var rows = Enumerable.Range(0, gems.Count).Select(i => results[i]).ToList();
        if (file is not null) File.WriteAllText(file, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        var refused = rows.Where(r => r["answered"] is false).Select(r => r["name"]).ToList();
        output.WriteLine($"{rows.Count} skills, {refused.Count} not answered: {string.Join(", ", refused)}");
        Assert.All(rows, r => Assert.Empty((List<string>)r["errors"]!));
        Assert.Equal(Refused.Where(n => gems.Any(g => g.Name == n)), refused.Cast<string>().Order(StringComparer.Ordinal));
    }
}
