using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>
/// What the client is sent and what a target loses when a skill is used by a character that has nothing else: every skill gem, spirit gem and
/// skill that an item or an ascendancy grants, at a target 4 cells away and one 30 away, first as it is and then with what a skill may ask
/// for (charges, Glory, Combo, Rage, corpses, ailments, a cursed, stunned or Parried enemy). Game_POE2_SILENT_OUT=&lt;file&gt; writes all of it down.
/// </summary>
public class SilentSkillsPoe2Tests(ITestOutputHelper output) : SkillSurveyKitPoe2
{
    internal sealed record Outcome(bool Answered, bool On, long Lost, double FirstLoss, SortedDictionary<string, int> Messages, SortedDictionary<string, int> Objects, SortedSet<string> Effects, int Minions, bool Moved, string? Error, string? Worn);

    static readonly Lazy<Dictionary<uint, string>> TypeNames = new(() => Poe2SkillObjects100.ByPath.Keys.ToDictionary(InstanceEntities.ObjectTypeHash, p => p[(p.LastIndexOf('/') + 1)..]));

    /// <summary>Every skill that is no support, once for each effect.</summary>
    internal static List<Poe2Gems.Gem> Every() => [.. PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && !g.Name.Contains("DNT") && g.Name != "Coming Soon" && g.Levels.Count > 0)
        .DistinctBy(g => g.Effect.Id).OrderBy(g => g.Row)];

    static string? Weapon(Poe2Gems.Gem gem) => WeaponFor(gem) is not { } w ? null : w.Contains("/Shields/") && BaseOf(5) is { } mace ? $"{mace} + {w}" : w;

    static readonly Lazy<uint> Curse = new(() => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EnfeeblePlayer").Hash);
    static readonly (byte[] Cells, int Width, int Height) Open = ([.. Enumerable.Repeat((byte)255, 600 * 600)], 600, 600);

    // One fight: the skill tapped at 2 s and held from 5 s to 6.6 s, both at the target.
    internal static Outcome Play(Poe2Gems.Gem gem, int cells, bool helped, bool use)
    {
        SortedDictionary<string, int> messages = new(StringComparer.Ordinal), objects = new(StringComparer.Ordinal);
        SortedSet<string> effects = new(StringComparer.Ordinal);
        bool answered = false, on = false, moved = false;
        long lost = 0;
        double first = double.NaN;
        int minions = 0;
        string? worn = null;
        try
        {
            int level = gem.Levels.Where(l => l.GemLevel <= 20).Select(l => l.GemLevel).DefaultIfEmpty(gem.Levels[0].GemLevel).Max();
            List<Poe2Monster> monsters = [Still(200 + cells, 200, Many) with { Variety = ItemWorldPoe2.ZombieBody }];   // without a body its size is 0, and what starts ahead flies past
            if (helped) monsters.AddRange([Still(200 + cells + 3, 202, 50), Still(200 + cells - 2, 203, 50), Still(203, 197, 50)]);
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [.. use ? [new SavedGem(gem.Hash, level, 0)] : Array.Empty<SavedGem>(), .. Socketed(gem).Where(g => use || g.Slot != 0),
                .. helped ? [new SavedGem(Curse.Value, 20, 6)] : Array.Empty<SavedGem>()], monsters);
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.ShotGrid = Open;
            if (Weapon(gem) is { } weapon) worn = s.Arrange("wear", 0.01, weapon).Result.Text;
            s.Arrange("mana", 0.01, "on");
            uint id = InstanceGemsPoe2.GemSkillId(0);
            void Note(IEnumerable<byte[]> sent, bool answer)
            {
                foreach (var m in sent.Where(m => m.Length > 6))
                {
                    ushort kind = BinaryPrimitives.ReadUInt16BigEndian(m);
                    messages[$"{kind:x3}"] = messages.GetValueOrDefault($"{kind:x3}") + 1;
                    if (answer && kind == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId) answered = true;
                    if (kind != InstanceProtocolPoe2.CreateObjectId || m.Length < 17) continue;
                    uint type = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13));
                    string name = TypeNames.Value.GetValueOrDefault(type) ?? $"{type:x8}";
                    objects[name] = objects.GetValueOrDefault(name) + 1;
                }
            }
            double t = 0.02;
            for (; t < 0.4; t += Frame) Note(s.Tick(t), false);
            if (helped) for (int i = 1; i < monsters.Count; i++) KillNow(s, i, t);
            if (helped)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(6), s.MonsterId(0), 200 + cells, 200), t);
                s.Handle(Release, t + 0.01);
            }
            messages.Clear();
            double[] taps = [2, 5];
            int done = 0;
            double release = double.NaN, life = double.NaN;
            var place = s.Walk.Cell(t);
            for (; t < 10; t += Frame)
            {
                if (done < taps.Length && t >= taps[done])
                {
                    if (helped)
                    {
                        foreach (var scene in new[] { Scene.Frozen, Scene.Shocked, Scene.Parried }) Prepare(s, scene, 1, t);
                        if (done == 1) Prepare(s, Scene.Stunned, 1, t);
                        s.FillGlory(t);
                        s.GainRageNow(30, t);
                        Fuel.Invoke(s, [1_000]);
                        SkillsEastWorldPoe2.GiveCombo(s, id, 20, t);
                    }
                    if (double.IsNaN(life)) life = s.MonsterLife(0);
                    var c = s.MonsterCell(0, t);
                    if (use && !s.ActivePersistent.Contains(id))
                        foreach (uint skill in s.PlayerSkills.Select(p => p.Id).Where(k => k == id || InstanceGemsPoe2.IsFurtherSkill(k)).ToList())
                        {
                            var sent = s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), c.X, c.Y), t);
                            Note(sent, true);
                            if (s.LastPlayerAction is { } a && a.SkillId == skill) answered = true;
                        }
                    release = t + (done++ == 0 ? 0.1 : 1.6);
                }
                if (t >= release) { Note(s.Handle(Release, t), false); release = double.NaN; }
                Note(s.Tick(t), false);
                on |= s.ActivePersistent.Contains(id);
                if (!double.IsNaN(life) && double.IsNaN(first) && s.MonsterLife(0) < life) first = t - taps[Math.Max(0, done - 1)];
                moved |= s.Walk.Cell(t) != place;
                minions = Math.Max(minions, s.MinionIds.Count);
                foreach (var e in JsonSerializer.Deserialize<List<JsonElement>>(JsonSerializer.Serialize(s.Arrange("effects", t).Result.Data))!)
                    effects.Add((e.GetProperty("on").GetUInt32() == s.PlayerId ? "player: " : "") + e.GetProperty("kind").GetString());
                if (s.SpellGroundEffects > 0) effects.Add("ground effect");
                if (s.EmpoweredAttacks > 0) effects.Add("empowered attacks");
            }
            lost = (long)(life - s.MonsterLife(0));
        }
        catch (Exception e) { return new(answered, on, lost, first, messages, objects, effects, minions, moved, $"{(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message} {(e.InnerException ?? e).StackTrace?.Split('\n').FirstOrDefault()?.Trim()}", worn); }
        return new(answered, on, lost, first, messages, objects, effects, minions, moved, null, worn);
    }

    // What the fight without the skill has too is not the skill's.
    static object Beyond(Outcome with, Outcome idle) => new
    {
        answered = with.Answered, on = with.On, lost = with.Lost - idle.Lost, first = double.IsNaN(with.FirstLoss) ? (double?)null : Math.Round(with.FirstLoss, 2),
        messages = with.Messages.Where(m => m.Value > idle.Messages.GetValueOrDefault(m.Key)).ToDictionary(m => m.Key, m => m.Value - idle.Messages.GetValueOrDefault(m.Key)),
        objects = with.Objects.Where(m => m.Value > idle.Objects.GetValueOrDefault(m.Key)).ToDictionary(m => m.Key, m => m.Value - idle.Objects.GetValueOrDefault(m.Key)),
        effects = with.Effects.Except(idle.Effects).ToList(), minions = with.Minions - idle.Minions, moved = with.Moved && !idle.Moved, error = with.Error, worn = with.Worn,
    };

    // Whether the data give the skill damage of its own that the player deals.
    internal static bool Hurts(Poe2Gems.Gem g)
    {
        if (g.Effect.Minion || g.Is("Minion") || g.Effect.Sets?.Any(s => s.Flags.Contains("base_deal_no_damage")) == true) return false;
        var c = g.Levels.Where(l => l.GemLevel <= 20).MaxBy(l => l.GemLevel)?.Combat;
        bool Of(Poe2Gems.Combat? x) => x is not null && (x.BaseMaximum > 0 || x.Hits.Count > 0 && g.Is("Attack") || x.Sets?.Any(s => s.Damage.Count > 0 || s.Dot.Count > 0) == true);
        return Of(c) || Of(c?.Shot?.Combat);
    }

    [Theory]
    [InParts(14)]
    [Trait("Speed", "Slow")]
    public void No_skill_that_is_used_stays_silent(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        string? file = Environment.GetEnvironmentVariable("Game_POE2_SILENT_OUT"), only = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_ONLY");
        if (file is not null && part > 0) return;        // the first part writes the whole
        var gems = InPartsAttribute.Of(Every().Where(g => only is null || g.Effect.Id.Contains(only, StringComparison.OrdinalIgnoreCase)), part, parts, whole: file is not null);
        var rows = new ConcurrentDictionary<int, (Poe2Gems.Gem Gem, Dictionary<string, object?> Row, List<string> Errors)>();
        var idle = new ConcurrentDictionary<string, Lazy<Outcome>>();
        (string Name, int Cells, bool Helped)[] fights = [("near", 4, false), ("nearHelped", 4, true), ("far", 30, false), ("farHelped", 30, true)];
        Parallel.For(0, gems.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var g = gems[i];
            var row = new Dictionary<string, object?>
            {
                ["effect"] = g.Effect.Id, ["name"] = g.Name, ["id"] = g.Id, ["kind"] = g.Kind, ["tier"] = g.CraftingLevel, ["active"] = g.Effect.ActiveSkill, ["types"] = g.Effect.Types, ["weapon"] = Weapon(g),
                ["code"] = GemCoveragePoe2.HandlerOf(g), ["fallback"] = GemCoveragePoe2.FallbackOf(g), ["refusedByDefault"] = GemCoveragePoe2.RefusedByDefault(g), ["hurts"] = Hurts(g),
                ["record"] = InstanceGemsPoe2.Skill(g, g.Levels.Where(l => l.GemLevel <= 20).Select(l => l.GemLevel).DefaultIfEmpty(g.Levels[0].GemLevel).Max(), 0)?.RecordStats?.Select(r => r.Key).Distinct().ToList(),
                ["stats"] = (g.Effect.Sets ?? []).Select(s => new { s.Id, s.Flags, s.Stats }).ToList(),
            };
            var errors = new List<string>();
            foreach (var (name, cells, helped) in fights)
            {
                var with = Play(g, cells, helped, true);
                var without = idle.GetOrAdd($"{ClassOf(g)} {Weapon(g)} {string.Join(",", Socketed(g).Where(x => x.Slot != 0))} {name}", _ => new(() => Play(g, cells, helped, false))).Value;
                row[name] = Beyond(with, without);
                if (with.Error is { } e) errors.Add($"{name}: {e}");
            }
            rows[i] = (g, row, errors);
        });
        if (file is not null) File.WriteAllText(file, JsonSerializer.Serialize(Enumerable.Range(0, gems.Count).Select(i => rows[i].Row), new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"{gems.Count} skills");
        Assert.True(rows.Values.All(r => r.Errors.Count == 0), string.Join('\n', rows.Values.Where(r => r.Errors.Count > 0).Select(r => $"{r.Gem.Effect.Id}: {r.Errors[0]}")));
    }
}
