using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The ledger of the supports: what a stat changes, by how much, against what its text says. Each stat is tried alone, in a
// support that has nothing else, against the same support with no stat, with a random generator that always gives its middle:
// what is left of a difference is the stat's.
public partial class SkillSurveyPoe2Tests
{

    static readonly HashSet<string> Ailing = ["ignited", "chilled", "frozen", "shocked", "poison", "stacking_poison", "bleeding", "bleeding_moving", "electrocuted"];

    static Use Once(Poe2Gems table, Poe2Gems.Gem skill, IReadOnlyList<SavedGem> gems, bool wide, string? condition = null, double share = 0.5, double critical = 0.5, int frail = 0, string? sure = null)
    {
        int level = skill.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel);
        // Wide: a row away from the place of the use, a cell apart; else one monster beside the player.
        const int Row = 45;
        int near = condition == SupportsPoe2.Conditions.FarAway ? 290 : 205;
        List<Poe2Monster> monsters = [Still(near, 200, frail > 0 ? frail : Many), .. wide ? Enumerable.Range(1, Row).Select(k => Still(205, 200 + k, Many)) : []];
        var s = PresetWorldPoe2.Bare(table, ClassOf(skill), [new SavedGem(skill.Hash, level, 0), .. gems], monsters, new Middle(share));
        s.CombatRules = true;
        s.CombatRandom = new Middle(critical);
        if (sure is not null) s.BonusPlayerStats[sure] = 100;
        if (HeldFor(skill) is { } weapon)
        {
            if (weapon.Contains("/Shields/") && Best(5) is { } mace) s.Arrange("wear", 0.01, mace);
            s.Arrange("wear", 0.01, weapon);
        }
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        uint id = InstanceGemsPoe2.GemSkillId(0);
        double at = 0.5;
        // A crossbow's gem only loads, its shot is a skill of its own: loaded first, and the shot is what is measured.
        if (skill.Effect.Is("CrossbowAmmoSkill"))
        {
            s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(0), near, 200), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < 2; t += Frame) s.Tick(t);
            (at, id) = (2, s.NextAmmoUse(id));
            Assert.NotEqual(InstanceGemsPoe2.GemSkillId(0), id);
        }
        if (condition is not null) Meet(s, condition);
        int life = s.MonsterLife(0), mana = (int)Hidden(s, "_playerMana")!;
        s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(0), near, 200), at);
        double seconds = (double)Hidden(s, "_attackFreeAt")! - at;
        mana -= (int)Hidden(s, "_playerMana")!;
        // A channel with a start of its own (Fury of the Mountain) strikes nothing when it is let go before that is over: it is held until it strikes.
        bool held = skill.Effect.Sets is [var main, ..] && main.Stats.ContainsKey("channel_start_duration_as_%_of_use_time");
        if (!held) s.Handle(Release, at + 0.02);
        int hits = 1;
        double damage = 0, hit = double.NaN, over = 0, ending = 0, lasts = 0;
        var ailments = new Dictionary<string, double>();
        for (double t = at + 0.03; t < at + 3.5 && !(t > hit + 1.6 && !wide); t += Frame)
        {
            var messages = s.Tick(t).ToList();
            foreach (var (buff, left) in s.BuffTimes(t))
                if (Ailing.Contains(buff)) ailments[buff] = Math.Max(ailments.GetValueOrDefault(buff), left);
                else if (left < 1000) lasts = Math.Max(lasts, left);
            if (damage == 0 && (damage = life - s.MonsterLife(0)) > 0) (hit, hits) = (t, Math.Max(1, messages.Count(m => m is [0x01, 0xcd, ..])));
            if (held && damage > 0) { held = false; s.Handle(Release, t); }
            if (t < hit + 0.5) over = s.MonsterLife(0);
            else if (t < hit + 1.5) ending = s.MonsterLife(0);
        }
        // Dead before the second is over (Wolf Pack's wolves go on biting): what it lost is its life, not the ailment's damage.
        over = double.IsNaN(hit) ? 0 : ending <= 0 ? double.NaN : over - ending;
        int reach = wide ? Enumerable.Range(0, Row + 1).Where(k => s.MonsterLife(k) < Many).DefaultIfEmpty(-1).Max() : 0;
        return new(damage, seconds, mana, reach, lasts, ailments, over, hits);
    }

    static readonly string[] NotAsWritten = ["Galvanising Blades I: support_buried_blade_fountain_melee_weapon_damage_+%_final", "Galvanising Blades II: support_buried_blade_fountain_melee_weapon_damage_+%_final"];

    // Brings about what a conditional "more" asks for, just before the use.
    static void Meet(InstanceSessionPoe2 s, string condition)
    {
        void Set(string field, object value) => WornStats.Set(s, field, value);
        switch (condition)
        {
            case SupportsPoe2.Conditions.TargetLowLife or SupportsPoe2.Conditions.TargetLessLife: s.LeaveMonsterLife(0, Many / 4); break;
            case SupportsPoe2.Conditions.UserLowLife or SupportsPoe2.Conditions.TargetMoreLife: Set("_playerLife", s.PlayerLife / 4); break;
            case SupportsPoe2.Conditions.ProjectileAttackHit4 or SupportsPoe2.Conditions.ProjectileAttackHit8: Set("_projectileAttackHitAt", 0.3); break;
            case SupportsPoe2.Conditions.MeleeHit4 or SupportsPoe2.Conditions.MeleeHit8: Set("_meleeHitAt", 0.3); break;
            case SupportsPoe2.Conditions.ElementalAilments: _ = s.ApplyBuff(s.MonsterId(0), "chilled", 10, 0.45, values: [-10]).Count(); break;
        }
    }

    // The conditions a use of the ledger can meet (the monster at full life and close, the player's mana full, are so already).
    static readonly HashSet<string> Met =
    [
        SupportsPoe2.Conditions.TargetLowLife, SupportsPoe2.Conditions.TargetFullLife, SupportsPoe2.Conditions.UserLowLife, SupportsPoe2.Conditions.UserHighMana,
        SupportsPoe2.Conditions.TargetMoreLife, SupportsPoe2.Conditions.TargetLessLife, SupportsPoe2.Conditions.ProjectileAttackHit8, SupportsPoe2.Conditions.ProjectileAttackHit4,
        SupportsPoe2.Conditions.MeleeHit8, SupportsPoe2.Conditions.MeleeHit4, SupportsPoe2.Conditions.ElementalAilments, SupportsPoe2.Conditions.FarAway, SupportsPoe2.Conditions.CloseBy,
    ];

    // What a stat of each kind is to do to which measure: the factor of its amount.
    static (string Measure, double Factor)? Expected(string stat, int value)
    {
        double more = 1 + value / 100.0;
        return SupportsPoe2.Bucket(stat) switch
        {
            "More" when SupportsPoe2.ConditionNamed(stat) is not { } condition || Met.Contains(condition) => ("damage", more),
            "Gain" => ("damage", more),
            "AttackSpeedIncrease" or "CastSpeedIncrease" or "AttackSpeedMore" or "CastSpeedMore" => ("seconds", 1 / more),
            "CostMultiplier" => ("mana", more),
            "AreaIncrease" or "AreaMore" => ("reach", Math.Sqrt(more)),
            "DurationIncrease" or "DurationMore" => ("lasts", more),
            "AilmentDurationIncrease" or "AilmentDurationMore" when Ailment(stat) is { } a => ("time of " + a, more),
            "AilmentFaster" => ("time of ignited", 1 / more),
            "AilmentChanceMore" when Ailment(stat) is { } a => ("chance of " + a, more),
            "AilmentEffectMore" when Ailment(stat) is "ignited" or "poison" or "bleeding" => ("over time", more),
            "CriticalChanceMore" => ("chance of a critical hit", more),
            "NeverInflicts" when Ailment(stat) is { } a => ("time of " + a, 0),
            _ => null,
        };
    }

    static string? Ailment(string stat) => new[] { ("ignit", "ignited"), ("shock", "shocked"), ("freeze", "frozen"), ("chill", "chilled"), ("bleed", "bleeding"), ("poison", "poison") }
        .Where(a => stat.Contains(a.Item1)).Select(a => a.Item2).FirstOrDefault();

    /// <summary>
    /// Game_POE2_SUPPORT_LEDGER_OUT=&lt;file&gt; (Game_POE2_SURVEY_ONLY, Game_POE2_SURVEY_TIER as in the survey): each stat of each
    /// support that has a plain amount, measured in up to eight skills it fits. "ok": one skill shows the whole amount and none
    /// more than it; "none": no skill shows any; "wrong": anything else.
    /// </summary>
    public class EveryPlainStatPoe2Tests
    {
        [Theory]
        [InParts(18)]
        [Trait("Speed", "Slow")]
        public void Every_plain_support_stat_changes_what_its_text_says_by_its_amount(int part, int parts) => EveryPlainStat(part, parts);
    }

    static void EveryPlainStat(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready ) return;
        string? only = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_ONLY"), tier = Environment.GetEnvironmentVariable("Game_POE2_SURVEY_TIER");
        var table = PresetWorldPoe2.Gems;
        var skills = Player().Where(g => !Refused.Contains(g.Name)).ToList();
        bool whole = SupportProof.Ledger is not null;
        if (whole && part > 0) return;                   // the first part writes the whole
        var supports = InPartsAttribute.Of(table.Gems.Where(g => g is { Kind: Poe2Gems.SupportKind, SupportData: { Obtainable: true } data } && !g.Name.Contains("DNT") && g.Name != "Coming Soon"
            && (only is null || g.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) && (tier is null || data.CraftingLevel == int.Parse(tier)))
            .OrderBy(g => g.SupportData!.CraftingLevel).ThenBy(g => g.Row), part, parts, whole);
        var plain = new ConcurrentDictionary<string, Lazy<Use>>();
        var rows = new ConcurrentBag<object>();
        var faults = new ConcurrentBag<string>();
        Parallel.ForEach(supports, new ParallelOptions { MaxDegreeOfParallelism = 8 }, support =>
        {
            // The support without a stat is the same for each of its stats, and a use has no dice of its own: each is made once.
            var bare = new Dictionary<(uint, bool, string?, double, double, int, string?), Use>();
            var at = support.SupportData!.At(1)!;
            // Close Combat gives all up to a metre; five cells are less.
            var amounts = at.Stats.Select(p => (Stat: p.Key, p.Value, Expected: Expected(p.Key, p.Value))).ToList();
            if (at.CostMultiplier != 100) amounts.Add(("(cost multiplier)", at.CostMultiplier - 100, ("mana", at.CostMultiplier / 100.0)));
            foreach (var (stat, value, expected) in amounts)
            {
                if (expected is not var (measure, factor) || value == 0) { rows.Add(new { support.Row, support.Name, Tier = support.SupportData.CraftingLevel, Stat = stat, Value = value, Bucket = SupportsPoe2.Bucket(stat), Verdict = "special" }); continue; }
                Poe2Gems With(bool on) => table.With(support with
                {
                    SupportData = support.SupportData with
                    {
                        Levels = [.. support.SupportData.Levels.Select(l => l with { CostMultiplier = on && stat[0] == '(' ? l.CostMultiplier : 100,
                            Stats = l.Stats.Where(p => on && p.Key == stat).ToDictionary(p => p.Key, p => p.Value) })],
                    },
                });
                var (without0, with0) = (new Lazy<Poe2Gems>(() => With(false)), new Lazy<Poe2Gems>(() => With(true)));
                int hits = 1;
                Use Made(bool on, Poe2Gems.Gem skill, IReadOnlyList<SavedGem> gems, bool wide, string? condition, double share = 0.5, double critical = 0.5, int frail = 0, string? sure = null)
                {
                    if (on) return Once(with0.Value, skill, gems, wide, condition, share, critical, frail, sure);
                    var key = (skill.Hash, wide, condition, share, critical, frail, sure);
                    return bare.TryGetValue(key, out var made) ? made : bare[key] = Once(without0.Value, skill, gems, wide, condition, share, critical, frail, sure);
                }
                double Of(bool on, Poe2Gems.Gem skill, IReadOnlyList<SavedGem> gems, bool wide, string? condition)
                {
                    // Ailments need a hit that is a good part of the monster's life: one of three such hits.
                    int frail = measure is "over time" || measure.StartsWith("time of ") || measure.StartsWith("chance of ") && !measure.EndsWith("hit")
                        ? Math.Max(1, (int)(3 * Made(false, skill, gems, wide, condition).Damage)) : 0;
                    Use One(double share = 0.5, double critical = 0.5) => Made(on, skill, gems, wide, condition, share, critical, frail,
                        Ailment(stat) switch { "bleeding" => "base_chance_to_inflict_bleeding_%", "poison" => "base_chance_to_poison_on_hit_%", _ => null });
                    if (measure.StartsWith("time of ")) return One(0).Ailments.GetValueOrDefault(measure["time of ".Length..]);
                    if (measure == "over time") return One(0).OverTime;
                    if (measure.StartsWith("chance of ") && measure != "chance of a critical hit") return Chance(u => One(u).Ailments.ContainsKey(measure["chance of ".Length..]));
                    var u = One();
                    if (!on) hits = u.Hits;
                    if (measure == "chance of a critical hit") return u.Damage < 20 ? 0 : Chance(c => One(critical: c).Damage > u.Damage * 1.2);
                    return measure switch { "damage" => u.Damage, "seconds" => u.Seconds, "mana" => u.Mana, "lasts" => u.Lasts, _ => u.Reach };
                }
                // Eight spheres of Eye of Winter strike in one tick: each hit is rounded for itself (27 + 9.45 = 37, eight times).
                int struck = 1;
                // Firestorm reaches as far as its storm and its bolt together, each cut to a whole unit (30 and 10 with 25 % less area: 25 and 8).
                double cut = 0;
                // Whole points: of damage and mana one, of the reach a cell each way, of the time a millisecond.
                double Slack(double of) => measure switch { "damage" => 2.5 * struck / of + 0.002, "mana" => 1.01 / of, "over time" => 4 / of + 0.01, "lasts" => 0.04 / of, _ when measure.StartsWith("time of ") => 0.04 / of, _ when measure.StartsWith("chance of ") => 0.002 / of + 0.01, "reach" => (1.5 + cut) / of, _ => 0.0025 };
                bool None((string, double Without, double With) x) => x.With == x.Without;
                string? condition = measure == "damage" ? SupportsPoe2.ConditionNamed(stat) : null;
                var seen = new List<(string Skill, double Without, double With)>();
                var fits = new List<(bool Whole, bool Between)>();
                // A share of one element's damage: only a spell of that element shows the whole of it.
                string? element = new[] { "Fire", "Cold", "Lightning" }.FirstOrDefault(e => stat.Contains($"_{e.ToLowerInvariant()}_damage_%_to_gain_as_"));
                foreach (var skill in SkillsFor(support, element is null ? skills : [.. skills.Where(k => k.Is("Spell") && k.Is(element))], 60))
                {
                    var beside = Socketed(skill);
                    IReadOnlyList<SavedGem> gems = [.. beside, new SavedGem(support.Hash, 1, 0, beside.Count(g => g.Slot == 0))];
                    bool wide = measure == "reach";
                    // Each of its strikes falls on one of the monsters not struck a moment ago: how far they reach is that choice, not the area.
                    if (wide && skill.Name == "Thunderstorm") continue;
                    cut = wide && skill.Name == "Firestorm" ? 1 : 0;
                    // Without its stats a support still gives types: compared with itself, not with the bare skill.
                    double without = Of(false, skill, gems, wide, condition);
                    struck = hits;
                    // A measure too coarse to tell the amount from nothing says nothing.
                    if (double.IsNaN(without) || without <= 0 || wide && without is < 6 or > 30 || Slack(without) > Math.Abs(factor - 1) / 2) continue;
                    double with = Of(true, skill, gems, wide, condition);
                    if (double.IsNaN(with)) continue;
                    seen.Add((skill.Name, without, with));
                    fits.Add((Whole(seen[^1]), Between(seen[^1])));
                    if (seen.Count >= 8 && seen.Zip(fits).Any(x => !None(x.First) && x.Second.Whole)) break;
                }
                bool Whole((string, double Without, double With) x) => Math.Abs(x.With / x.Without - factor) <= Slack(x.Without) || ByWholePercent(x);
                bool Between((string, double Without, double With) x) => x.With / x.Without >= Math.Min(1, factor) - Slack(x.Without) && x.With / x.Without <= Math.Max(1, factor) + Slack(x.Without) || ByWholePercent(x);
                // The client takes an attack's speed as one whole percent (AttacksPoe2.AttackSeconds):
                // the time that follows from the one without, exactly.
                bool ByWholePercent((string Skill, double Without, double With) x)
                {
                    if (measure != "seconds" || skills.First(k => k.Name == x.Skill) is not { } gem || !gem.Is("Attack") || gem.At(20)?.Combat is not { } own) return false;
                    double speed = 100 + AttacksPoe2.SpeedPercent(own);
                    double faster = 100 + Poe2AttackTime.SpeedPercent(speed / 100 / factor);
                    return Math.Abs(x.Without * speed / faster - x.With) < 1e-6;
                }
                string verdict = seen.Count == 0 ? "unmeasured" : seen.All(x => None(x)) ? "none" : seen.Zip(fits).Any(x => !None(x.First) && x.Second.Whole) && fits.All(x => x.Between) ? "ok" : "wrong";
                if (verdict is "none" or "wrong") faults.Add($"{support.Name}: {stat}");
                rows.Add(new { support.Row, support.Name, Tier = support.SupportData.CraftingLevel, Stat = stat, Value = value, Bucket = SupportsPoe2.Bucket(stat), Verdict = verdict, Measure = measure, Factor = factor,
                    Seen = seen.Select(x => new { x.Skill, x.Without, x.With, Ratio = x.With / x.Without }).ToList() });
            }
        });
        if (SupportProof.Ledger is { } file)
            File.WriteAllText(file, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        // The amounts that are not as the text says: this list may only become shorter (Agents/docs/poe2-gem-coverage.md).
        Assert.Subset(NotAsWritten.ToHashSet(), faults.ToHashSet());
    }
}
