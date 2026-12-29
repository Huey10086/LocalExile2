using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Whole rares in a fight: the critical hits, the penetration, the damage gained as extra and the ailments one hit leaves are what
/// the six modifiers say together. The order is the client's (Agents/docs/poe2-damage-order.md), worked out here from the rolled values.</summary>
public partial class WholeItemsInPlayPoe2Tests
{
    static readonly string[] Elements = ["fire", "cold", "lightning"];
    const int Resist = 40;

    // Of the items those that have one of the stats, each stat at most so many times for a base.
    static IEnumerable<(Poe2Items.ItemType Type, SavedItem Item, SavedItem[] Beside, Dictionary<string, int> Sums)> Having(Func<Poe2Items.ItemType, bool> of, Func<string, bool> stat, int times, ConcurrentDictionary<string, int> seen)
    {
        var had = new Dictionary<(int, string), int>();
        foreach (var (type, item, beside) in Rares(of, int.MaxValue))
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(item, type));
            var wanted = sums.Keys.Where(stat).ToList();
            if (!wanted.Any(id => had.GetValueOrDefault((type.Row, id)) < times)) continue;
            foreach (string id in wanted) { had[(type.Row, id)] = had.GetValueOrDefault((type.Row, id)) + 1; seen.AddOrUpdate(id, 1, (_, n) => n + 1); }
            yield return (type, item, beside, sums);
        }
    }

    void Tell(ConcurrentDictionary<string, int> seen) { foreach (var (id, n) in seen.OrderBy(s => s.Key, StringComparer.Ordinal)) output.WriteLine($"{id} on {n}"); }

    // How often a blow is looked at that only the damage is wanted of; when it falls to the frame matters for what it leaves behind.
    const double Coarse = 0.1;

    // One use at a monster x cells to the east, played until its first hit.
    static (int Dealt, InstanceSessionPoe2 S, double At) Blow(IReadOnlyList<SavedItem> worn, double roll, IReadOnlyDictionary<string, int> besides, int x = 205, int resist = 0, (string Gem, int Level)? cast = null, bool thresholds = false, double step = 1 / 60.0)
    {
        var foes = ItemWorldPoe2.Dummies(null, (x, 200));
        if (resist != 0) foes = [.. foes.Select(m => m with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_resist_all_elements_%"] = resist }) })];
        var s = ItemWorldPoe2.World(worn, cast is null ? CharacterClass.Warrior : CharacterClass.Sorceress, monsters: foes, roll: roll,
            gems: cast is { } c ? [new SavedGem(PlayerStatBenchPoe2.GemOf(c.Gem).Hash, (byte)c.Level, 0)] : null);
        foreach (var (id, v) in besides) s.BonusPlayerStats[id] = v;
        if (thresholds) s.HitTypes = PlayerStatBenchPoe2.HitsOf(new PlayerStatBenchPoe2.Foe(1));
        if (cast is not null) WornStats.Set(s, "_playerMana", 100_000);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(cast is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), x, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        double t = 1.02;
        for (; t < 6 && s.MonsterLife(0) == before; t += step) s.Tick(t);
        return (before - s.MonsterLife(0), s, t - step);
    }

    static bool AttacksWith(Poe2Items.ItemType t) => t.Name != "Trarthan Cannon" && t.ClassName is "One Hand Mace" or "Two Hand Mace" or "One Hand Sword" or "Two Hand Sword" or "Spear" or "Warstaff" or "Bow" or "Crossbow" or "Dagger";

    // The weapon the item is worn with, what is worn and what the hands are.
    static (Poe2Items.ItemType Held, SavedItem[] Worn, WholeItemsPoe2.Hands Hands) Armed(Poe2Items.ItemType type, SavedItem item, SavedItem[] beside, Dictionary<string, int> sums)
    {
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var bow = ItemWorldPoe2.Plain("Bow");
        var held = AttacksWith(type) ? type : type.ClassName == "Quiver" ? bow : mace;
        return (held, held == type || held == bow && beside.Length > 0 ? [.. beside, item] : [Place(ItemWorldPoe2.Item(mace), Poe2Equipment.Weapon1Row), item],
            held == type ? WholeItemsPoe2.Made(item, type, sums).Weapon! : WholeItemsPoe2.Made(ItemWorldPoe2.Item(held), held, new Dictionary<string, int>()).Weapon!);
    }

    // What the attack deals of each type at this roll, before the monster's defences; `flat` is added to each type.
    static Dictionary<string, double> AttackTypes(Dictionary<string, int> sums, Poe2Items.ItemType held, WholeItemsPoe2.Hands hands, double roll, IReadOnlyDictionary<string, int> flat, bool near)
    {
        int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
        bool shoots = held.ClassName is "Bow" or "Crossbow";
        Dictionary<string, int> End(bool most)
        {
            var own = WholeItemsPoe2.Kinds.Select((kind, i) => (kind, Value: (double)(most ? hands.Damage[i].Max : hands.Damage[i].Min) + Of($"attack_{(most ? "maximum" : "minimum")}_added_{kind}_damage") + flat.GetValueOrDefault(kind))).ToDictionary(k => k.kind, k => k.Value);
            return WholeItemsPoe2.Kinds.ToDictionary(kind => kind, kind =>
            {
                double gained = own.Values.Sum() * (Of($"non_skill_base_all_damage_%_to_gain_as_{kind}") + (Elements.Contains(kind) ? Of("non_skill_base_all_damage_%_to_gain_as_cold_fire_lightning") : 0)) + Elements.Sum(e => own[e]) * Of($"non_skill_base_elemental_damage_%_to_gain_as_{kind}") + own["physical"] * Of($"non_skill_base_physical_damage_%_to_gain_as_{kind}");
                int more = Of($"{kind}_damage_+%", "damage_+%", "attack_damage_+%") + (Elements.Contains(kind) ? Of("elemental_damage_+%", "elemental_damage_with_attack_skills_+%") : 0)
                    + (held.ClassName == "Bow" ? Of("damage_+%_with_bow_skills") : 0) + (shoots ? Of("projectile_damage_+%", near ? "projectile_damage_+%_vs_enemies_within_2m_distance" : "projectile_damage_+%_vs_enemies_further_than_6m_distance") : 0);
                return Nearest((own[kind] + gained / 100) * PlainAttackPoe2.Share(held, 100) * ((100 + more) / 100f));
            });
        }
        var (least, highest) = (End(false), End(true));
        return WholeItemsPoe2.Kinds.ToDictionary(k => k, k => (double)Math.Min(highest[k], least[k] + (long)(roll * (highest[k] + 1.0 - least[k]))));
    }

    static bool OfTheHit(string id) => id.Contains("crit", StringComparison.Ordinal) && !id.Contains("self") && !id.Contains("allies") && !id.Contains("minion") && !id.Contains("thorns") || id.Contains("penetration", StringComparison.Ordinal) || id.StartsWith("non_skill_base_", StringComparison.Ordinal)
        || id.Contains("damage_+%", StringComparison.Ordinal) && !id.Contains("allies") && !id.Contains("minion") && !id.Contains("thorns");

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void An_attacks_critical_hits_penetration_and_extra_damage_are_the_rares(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        var flat = WholeItemsPoe2.Kinds.ToDictionary(k => k, _ => 10_000);
        var besides = flat.SelectMany(f => new[] { "minimum", "maximum" }.Select(e => ($"attack_{e}_added_{f.Key}_damage", f.Value))).ToDictionary(f => f.Item1, f => f.Value);
        Parallel.ForEach(InPartsAttribute.Of(Having(t => AttacksWith(t) || t.ClassName is "Quiver" or "Ring" or "Gloves" or "Amulet" or "Helmet" or "Belt", OfTheHit, 2, seen), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            if (c.Sums.ContainsKey("local_chance_to_deal_double_damage_%")) return;
            int Of(params string[] ids) => ids.Sum(id => c.Sums.GetValueOrDefault(id));
            var (held, worn, hands) = Armed(c.Type, c.Item, c.Beside, c.Sums);
            foreach (bool near in held.ClassName is "Bow" or "Crossbow" ? new[] { true, false } : [true])
            {
                Interlocked.Increment(ref n);
                double chance = hands.Critical * (100 + Of("critical_strike_chance_+%", "attack_critical_strike_chance_+%") + (near ? 0 : Of("critical_strike_chance_+%_vs_enemies_further_than_6m_distance", "critical_strike_chance_+%_from_far_combat_distance"))) / 100.0;   // Aimed Shot is whole after 7 metres
                double bonus = Nearest((100 + Of("local_critical_strike_multiplier_+")) * ((100 + Of("base_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+") + (near ? Of("critical_hit_damage_bonus_+%_vs_enemies_within_2m_distance") : 0)) / 100f));
                var wrong = new List<string>();
                foreach (bool critical in new[] { true, false })
                {
                    if (critical && chance <= 0) continue;   // the Dreaming Quarterstaff has none
                    double roll = (chance + (critical ? -2 : 2)) / 10_000;
                    double expected = AttackTypes(c.Sums, held, hands, roll, flat, near).Sum(d => d.Value * (Elements.Contains(d.Key) ? 100 - Math.Max(0, Resist - Of($"local_{d.Key}_penetration_%", $"base_reduce_enemy_{d.Key}_resistance_%", "reduce_enemy_elemental_resistance_%")) : 100) / 100) * (critical ? 1 + bonus / 100 : 1);
                    int dealt = Blow(worn, roll, besides, near ? 205 : Of("critical_strike_chance_+%_from_far_combat_distance") != 0 ? 286 : 272, Resist, step: Coarse).Dealt;
                    if (Math.Abs(dealt - expected) > 15) wrong.Add($"{(near ? "near" : "far")} {(critical ? $"critical (chance {chance}, bonus {bonus})" : "no critical")} {dealt} instead of {expected:f0}");
                }
                if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
            }
        });
        Tell(seen);
        Report(faults, n);
    }

    // What the spell deals of each type: the bare spell's damage of its element is the base.
    static Dictionary<string, double> SpellTypes(Dictionary<string, int> sums, string element, double bare, InstanceSessionPoe2 s)
    {
        int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
        double more = new[] { "wand", "staff", "foci" }.Aggregate(1.0, (f, w) => f * (100 + Of($"{w}_mod_all_spell_damage_+%_final")) / 100);
        return WholeItemsPoe2.Kinds.ToDictionary(k => k, k =>
        {
            double own = k == element ? bare : 0, gained = bare * (Of($"non_skill_base_all_damage_%_to_gain_as_{k}", $"non_skill_base_all_damage_%_to_gain_as_{k}_with_spells") + Of($"non_skill_base_elemental_damage_%_to_gain_as_{k}")) / 100;
            int inc = Of("spell_damage_+%", "damage_+%", $"{k}_damage_+%") + (Elements.Contains(k) ? Of("elemental_damage_+%") : 0) + (k == "physical" ? Of("spell_physical_damage_+%") : 0)
                + (s.Sheet.MaximumEnergyShield > 0 ? Of("spell_damage_+%_while_es_full") : 0) +     // without any it is not full (the server's reading)
                Of("spell_damage_+%_per_100_max_life") * (s.Sheet.MaximumLife / 100) + Of("spell_damage_+%_per_100_maximum_mana") * (s.Sheet.MaximumMana / 100);
            return (own + gained) * (100 + inc) / 100 * more;
        });
    }

    // The spell's level with the item, and what it deals of its element without any, at this roll.
    static int LevelOf(Dictionary<string, int> sums, string element) => 10 + new[] { "spell_skill_gem_level_+", $"{element}_spell_skill_gem_level_+", $"{element}_skill_gem_level_+", "skill_gem_level_+", "all_skill_gem_level_+" }.Concat(element != "cold" ? ["projectile_skill_gem_level_+"] : Array.Empty<string>()).Sum(id => sums.GetValueOrDefault(id));

    static bool MoreShots(string id) => id.Contains("additional_projectiles", StringComparison.Ordinal);

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void A_spells_critical_hits_and_extra_damage_are_the_rares(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        var bares = new ConcurrentDictionary<(string Gem, int Level, double Roll), int>();   // without an item: many items have the same chance
        Parallel.ForEach(InPartsAttribute.Of(Having(t => t.ClassName is "Wand" or "Staff" or "Focus" or "Amulet" or "Ring" or "Gloves" or "Helmet" or "Sceptre", id => OfTheHit(id) && !id.Contains("attack"), 2, seen), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            int Of(params string[] ids) => ids.Sum(id => c.Sums.GetValueOrDefault(id));
            foreach (var (gem, element) in Casts)
            {
                if (element != "cold" && c.Sums.Keys.Any(MoreShots)) continue;
                Interlocked.Increment(ref n);
                var added = new Dictionary<string, int> { [$"spell_minimum_added_{element}_damage"] = 20_000, [$"spell_maximum_added_{element}_damage"] = 20_000 };
                var sure = new Dictionary<string, int>(added) { ["critical_strike_chance_+%"] = -1000 };
                int level = LevelOf(c.Sums, element);
                int own = PlayerStatBenchPoe2.GemOf(gem).At(level)!.Combat!.Sets![0].SpellCritical;
                double chance = (own + (element == "fire" ? Of("fire_spell_additional_critical_strike_chance_permyriad") : 0)) * (100 + Of("spell_critical_strike_chance_+%", "critical_strike_chance_+%")) / 100.0;
                double bonus = Nearest(100 * ((100 + Of("base_critical_strike_multiplier_+", "base_spell_critical_strike_multiplier_+")) / 100f));
                var wrong = new List<string>();
                foreach (bool critical in new[] { true, false })
                {
                    double roll = (chance + (critical ? -2 : 2)) / 10_000;
                    int bare = bares.GetOrAdd((gem, level, roll), _ => Blow([], roll, sure, cast: (gem, level), step: Coarse).Dealt);
                    var (dealt, s, _) = Blow([c.Item], roll, added, cast: (gem, 10), step: Coarse);
                    double expected = SpellTypes(c.Sums, element, bare, s).Values.Sum() * (critical ? 1 + bonus / 100 : 1);
                    if (Math.Abs(dealt - expected) > 15 + expected * 0.0003) wrong.Add($"{(critical ? $"critical (chance {chance}, bonus {bonus})" : "no critical")} {dealt} instead of {expected:f0}");
                }
                if (wrong.Count > 0) faults.Add($"{gem} {string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
            }
        });
        Tell(seen);
        Report(faults, n);
    }

    static bool OfAilments(string id) => (id.Contains("ailment", StringComparison.Ordinal) || id.Contains("ignite", StringComparison.Ordinal) || id.Contains("shock", StringComparison.Ordinal) || id.Contains("chill", StringComparison.Ordinal) || id.Contains("freeze", StringComparison.Ordinal)
        || id.Contains("bleed", StringComparison.Ordinal) || id.Contains("poison", StringComparison.Ordinal)) && !id.Contains("self") && !id.Contains("threshold") && !id.Contains("minion");

    static (double PerSecond, double Seconds)? Dot(InstanceSessionPoe2 s, string key)
    {
        var dots = (IEnumerable)typeof(InstanceSessionPoe2).GetField("_spellDots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
        foreach (object d in dots)
        {
            double Read(string name) => (double)(d.GetType().GetProperty(name)?.GetValue(d) ?? d.GetType().GetField(name)!.GetValue(d)!);
            if (((string)(d.GetType().GetProperty("Key")?.GetValue(d) ?? d.GetType().GetField("Key")!.GetValue(d)!)).StartsWith(key, StringComparison.Ordinal)) return (Read("PerSecond"), Read("Seconds"));
        }
        return null;
    }

    // What the hit of these amounts has to leave: chance, strength and time of each ailment by the client's texts and constants.
    static IEnumerable<string> Ailments(Dictionary<string, int> sums, Func<double, Dictionary<string, double>> hits, Func<double, (InstanceSessionPoe2 S, double At)> blow, double freezeBare, bool physical)
    {
        int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
        const double Near = 0.0021;
        static bool Off(double a, double b, double by = 0.002) => Math.Abs(a - b) > Math.Abs(b) * by + 1e-6;
        var (first, _) = blow(0.5);
        double threshold = first.MonsterAilmentThreshold(0);
        var hit = hits(0.5);
        double Burning(Dictionary<string, double> h) => h["fire"] + (Of("lightning_damage_can_ignite") != 0 ? h["lightning"] : 0);
        double burning = Burning(hit), faster = 1 + Of("faster_burn_%") / 100.0;
        // The roll that decides the ailment decides the damage too.
        double Settled(Func<Dictionary<string, double>, double> chance) { double p = 0.5; for (int k = 0; k < 12; k++) p = Math.Clamp(chance(hits(p)), 0, 0.999); return p; }
        double magnitude = 1 + Of("ailment_effect_+%") / 100.0, damaging = magnitude + Of("base_damaging_ailment_effect_+%") / 100.0;
        double lasts = 1 + Of("base_elemental_status_ailment_duration_+%") / 100.0, burns = lasts + Of("damaging_ailment_duration_+%") / 100.0, wounds = 1 + Of("damaging_ailment_duration_+%") / 100.0;     // 5 s, 8 s and 4 s: GameConstants
        double shock = Settled(h => Math.Min(100, h["lightning"] / threshold * 25) * (1 + Of("shock_chance_+%") / 100.0) / 100), ignite = Settled(h => Math.Min(100, Burning(h) / threshold * 20) * (1 + Of("ignite_chance_+%") / 100.0) / 100);
        if (hit["lightning"] > threshold * 0.01)
        {
            var (none, t0) = blow(shock * (1 + Near));
            if (none.MonsterShockFactor(0, t0 + 0.01) > 1) yield return $"a shock at a chance of {shock:p2}";
            var (s, t) = blow(shock * (1 - Near));
            double expected = 1 + 0.2 * (magnitude + Of("shock_effect_+%") / 100.0), seconds = 8 * lasts;
            if (Off(s.MonsterShockFactor(0, t + 0.01), expected)) yield return $"shock {s.MonsterShockFactor(0, t + 0.01):f4} instead of {expected:f4} (chance {shock:p2})";
            else if (s.MonsterShockFactor(0, t + seconds - 0.05) <= 1 || s.MonsterShockFactor(0, t + seconds + 0.05) > 1) yield return $"no shock of {seconds} s";
        }
        if (burning > threshold * 0.01)
        {
            if (Dot(blow(ignite * (1 + Near)).S, "ignite") is not null) yield return $"an ignite at a chance of {ignite:p2}";
            var dot = Dot(blow(ignite * (1 - Near)).S, "ignite");
            double expected = Burning(hits(ignite * (1 - Near))) * 0.2 * (damaging + Of("base_ignite_effect_+%") / 100.0) * faster, seconds = 5 * burns / faster;
            if (dot is not { } d) yield return $"no ignite at a chance of {ignite:p2}";
            else if (Off(d.PerSecond, expected, 0.004) || Off(d.Seconds, seconds)) yield return $"ignite {d.PerSecond:f1} for {d.Seconds:f2} s instead of {expected:f1} for {seconds:f2} s";
        }
        if (hit["cold"] > threshold * 0.01)
        {
            double slow = Math.Min(50, 100 * hit["cold"] / threshold * magnitude) / 100;
            if (slow < 0.3) slow = 0;     // KeywordPopups Chill: "Chills smaller than 30% will be ignored"
            var (s, t) = blow(0.5);
            if (Off(s.MonsterChillSlow(0, t + 0.01), slow, 0.004)) yield return $"chill {s.MonsterChillSlow(0, t + 0.01):p2} instead of {slow:p2}";
            double bar = Frozen(s), freeze = freezeBare * hit["cold"] * (1 + Of("hit_damage_freeze_multiplier_+%") / 100.0);
            // A full bar freezes and is empty again.
            if (freeze > 1.01 ? !s.IsMonsterFrozen(0, t + 0.01) : freeze < 0.99 && Off(bar, freeze, 0.006)) yield return $"freeze build-up {bar:f5} instead of {freeze:f5}";
        }
        if (!physical) yield break;
        foreach (var (key, base1, seconds) in new[] { ("bleeding", hit["physical"] * 0.3, 8.0), ("poison", (hit["physical"] + hit["chaos"]) * 0.2, 4.0) })
            if (Dot(first, key) is not { } d) yield return "no " + key;
            else if (Off(d.PerSecond, base1 * damaging, 0.004) || Off(d.Seconds, seconds * wounds)) yield return $"{key} {d.PerSecond:f1} for {d.Seconds:f2} s instead of {base1 * damaging:f1} for {seconds * wounds:f2} s";
    }

    static double Frozen(InstanceSessionPoe2 s) => s.MonsterBars(0).Freeze is > 0 and var bar ? bar : s.MonsterFreezeBuildup(0) / s.MonsterAilmentThreshold(0);

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_ailments_of_an_attack_are_the_rares()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        var probe = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
        probe.HitTypes = PlayerStatBenchPoe2.HitsOf(new PlayerStatBenchPoe2.Foe(1));
        int threshold = (int)probe.MonsterAilmentThreshold(0);
        var flat = new Dictionary<string, int> { ["physical"] = threshold, ["fire"] = threshold, ["cold"] = threshold * 35 / 100, ["lightning"] = threshold, ["chaos"] = threshold };
        var besides = flat.SelectMany(f => new[] { "minimum", "maximum" }.Select(e => (Id: $"attack_{e}_added_{f.Key}_damage", f.Value))).Append(("base_chance_to_inflict_bleeding_%", 100)).Append(("base_chance_to_poison_on_hit_%", 100)).Append(("critical_strike_chance_+%", -1000)).ToDictionary(f => f.Item1, f => f.Item2);
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var maceHands = WholeItemsPoe2.Made(ItemWorldPoe2.Item(mace), mace, new Dictionary<string, int>()).Weapon!;
        double freezeBare = Frozen(Blow([Place(ItemWorldPoe2.Item(mace), Poe2Equipment.Weapon1Row)], 0.5, besides, thresholds: true).S) / AttackTypes([], mace, maceHands, 0.5, flat, true)["cold"];
        output.WriteLine($"threshold {threshold}, freeze build-up {freezeBare * threshold * 0.35:f4}");
        Parallel.ForEach(Having(t => AttacksWith(t) || t.ClassName is "Quiver" or "Ring" or "Gloves" or "Amulet" or "Helmet" or "Belt" or "Boots" or "Body Armour", OfAilments, 2, seen), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            if (c.Sums.ContainsKey("local_chance_to_deal_double_damage_%")) return;
            Interlocked.Increment(ref n);
            var (held, worn, hands) = Armed(c.Type, c.Item, c.Beside, c.Sums);
            var wrong = Ailments(c.Sums, roll => AttackTypes(c.Sums, held, hands, roll, flat, true), roll => Blow(worn, roll, besides, thresholds: true) is var b ? (b.S, b.At) : default, freezeBare, true).ToList();
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Tell(seen);
        Report(faults, n);
    }

    [Theory]
    [InParts(2)]
    [Trait("Speed", "Slow")]
    public void The_ailments_of_a_spell_are_the_rares(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        Parallel.ForEach(InPartsAttribute.Of(Having(t => t.ClassName is "Wand" or "Staff" or "Focus" or "Amulet" or "Ring" or "Gloves" or "Helmet", OfAilments, 2, seen), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            foreach (var (gem, element) in Casts)
            {
                if (element != "cold" && c.Sums.Keys.Any(MoreShots)) continue;
                Interlocked.Increment(ref n);
                int amount = element == "cold" ? 300 : 3000;
                var added = new Dictionary<string, int> { [$"spell_minimum_added_{element}_damage"] = amount, [$"spell_maximum_added_{element}_damage"] = amount, ["critical_strike_chance_+%"] = -1000 };
                int level = LevelOf(c.Sums, element);
                var bare = Blow([], 0.5, added, cast: (gem, level), thresholds: true);
                var worn = Blow([c.Item], 0.5, added, cast: (gem, 10), thresholds: true);
                // The gem's own stats give it more chance or magnitude: only what the item adds is asked, by the ratio to the bare spell.
                var wrong = Compared(c.Sums, element, SpellTypes(c.Sums, element, bare.Dealt, worn.S), bare.Dealt, worn, bare,
                    (roll, own) => Blow(own ? [c.Item] : [], roll, added, cast: (gem, own ? 10 : level), thresholds: true) is var b ? (b.S, b.At) : default).ToList();
                // A bare hit too small to chill at all: its chill by a greater one's, which goes with the damage.
                if (element == "cold" && bare.S.MonsterChillSlow(0, bare.At + 0.01) == 0 && worn.S.MonsterChillSlow(0, worn.At + 0.01) is > 0 and var chill)
                {
                    var greater = Blow([], 0.5, new Dictionary<string, int>(added) { [$"spell_minimum_added_{element}_damage"] = 800, [$"spell_maximum_added_{element}_damage"] = 800 }, cast: (gem, level), thresholds: true);
                    double own = greater.S.MonsterChillSlow(0, greater.At + 0.01) / greater.Dealt;
                    double due = Math.Min(0.5, own * SpellTypes(c.Sums, element, bare.Dealt, worn.S)[element] * (1 + (c.Sums.GetValueOrDefault("ailment_effect_+%") + c.Sums.GetValueOrDefault("spell_elemental_ailment_magnitude_+%")) / 100.0));
                    wrong.RemoveAll(w => w.StartsWith("chill "));
                    if (Math.Abs(chill - due) > 0.01 * due) wrong.Add($"chill {chill:p2} instead of {due:p2} by a greater hit's");
                }
                if (wrong.Count > 0) faults.Add($"{gem} {string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
            }
        });
        Tell(seen);
        Report(faults, n);
    }

    // The chance, by halving, at which a use still leaves it.
    static double Least(Func<double, bool> there)
    {
        double low = 0, high = 1;
        for (int k = 0; k < 14; k++) if (there((low + high) / 2)) low = (low + high) / 2; else high = (low + high) / 2;
        return low;
    }

    static readonly ConcurrentDictionary<(string, double), double> Chances = new();

    static IEnumerable<string> Compared(Dictionary<string, int> sums, string element, Dictionary<string, double> hit, double bareHit, (int Dealt, InstanceSessionPoe2 S, double At) worn, (int Dealt, InstanceSessionPoe2 S, double At) bare, Func<double, bool, (InstanceSessionPoe2 S, double At)> blow)
    {
        int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
        double magnitude = 1 + Of("ailment_effect_+%", "spell_elemental_ailment_magnitude_+%") / 100.0, lasts = 1 + Of("base_elemental_status_ailment_duration_+%") / 100.0;
        double more = hit[element] / bareHit;
        if (element == "cold")
        {
            double chill = Math.Min(0.5, bare.S.MonsterChillSlow(0, bare.At + 0.01) * more * magnitude), freeze = Frozen(bare.S) * more * (1 + Of("hit_damage_freeze_multiplier_+%") / 100.0);
            if (Math.Abs(worn.S.MonsterChillSlow(0, worn.At + 0.01) - chill) > 0.01 * chill) yield return $"chill {worn.S.MonsterChillSlow(0, worn.At + 0.01):p2} instead of {chill:p2}";
            if (Math.Abs(Frozen(worn.S) - freeze) > 0.01 * freeze) yield return $"freeze build-up {Frozen(worn.S):f5} instead of {freeze:f5}";
            yield break;
        }
        bool fire = element == "fire";
        // The hit goes by the roll too, a little: its middle one is used for both.
        bool There(InstanceSessionPoe2 s, double at) => fire ? Dot(s, "ignite") is not null : s.MonsterShockFactor(0, at + 0.01) > 1;
        double had = Chances.GetOrAdd((element, bareHit), _ => Least(r => There(blow(r, false).S, blow(r, false).At)));
        double chance = Math.Min(1, had * more * (1 + Of(fire ? "ignite_chance_+%" : "shock_chance_+%") / 100.0) * (fire && Of("lightning_damage_can_ignite") != 0 ? (hit["fire"] + hit["lightning"]) / hit["fire"] : 1));
        if (had == 0) { yield return "the bare spell never does"; yield break; }
        if (chance < 0.97 && There(blow(Math.Min(0.9999, chance * 1.03), true).S, blow(Math.Min(0.9999, chance * 1.03), true).At)) yield return $"{(fire ? "ignite" : "shock")} beyond a chance of {chance:p2}";
        var (s, t) = blow(chance * 0.97, true);
        if (!There(s, t)) { yield return $"no {(fire ? "ignite" : "shock")} at a chance of {chance:p2} (bare {had:p2})"; yield break; }
        var (b, tb) = blow(had * 0.97, false);
        if (fire)
        {
            var (dot, own) = (Dot(s, "ignite")!.Value, Dot(b, "ignite")!.Value);
            double expected = own.PerSecond * more * (magnitude + Of("base_damaging_ailment_effect_+%", "base_ignite_effect_+%") / 100.0) * (Of("lightning_damage_can_ignite") != 0 ? (hit["fire"] + hit["lightning"]) / hit["fire"] : 1), seconds = own.Seconds * (lasts + Of("damaging_ailment_duration_+%") / 100.0);
            if (Math.Abs(dot.PerSecond - expected) > 0.02 * expected || Math.Abs(dot.Seconds - seconds) > 0.01) yield return $"ignite {dot.PerSecond:f1} for {dot.Seconds:f2} s instead of {expected:f1} for {seconds:f2} s";
        }
        else
        {
            double own = b.MonsterShockFactor(0, tb + 0.01) - 1, expected = own * (magnitude + Of("shock_effect_+%") / 100.0), got = s.MonsterShockFactor(0, t + 0.01) - 1;
            if (Math.Abs(got - expected) > 0.002) yield return $"shock {got:p2} instead of {expected:p2}";
        }
    }

    // ---- minions and shapes ----

    static bool OfMinions(string id) => id.StartsWith("minion_", StringComparison.Ordinal) || id.StartsWith("allies_in_presence_", StringComparison.Ordinal);

    // The player's first minion of the gem alone, two seconds after it was summoned, beside a monster of 100 million life.
    static (InstanceSessionPoe2 S, object Minion, double At) Summoned(IReadOnlyList<SavedItem> worn, double roll, string gem, int level)
    {
        var s = ItemWorldPoe2.World(worn, CharacterClass.Witch, monsters: ItemWorldPoe2.Dummies(null, (206, 200)), roll: roll, gems: [new SavedGem(PlayerStatBenchPoe2.GemOf(gem).Hash, (byte)level, 0)]);
        s.BonusSpirit = 1000;
        s.MonsterCriticals = true;
        WornStats.Set(s, "_playerMana", 100_000);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 203, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        double t = 1.02;
        var all = (IList)typeof(InstanceSessionPoe2).GetField("_minions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        for (; t < 5 && all.Count == 0; t += 1 / 60.0) s.Tick(t);
        while (all.Count > 1) all.RemoveAt(all.Count - 1);
        return (s, all[0]!, t);
    }

    // When it hits first and next, and how much its first hit is.
    static (int Dealt, double Between) MinionHits((InstanceSessionPoe2 S, object Minion, double At) of, bool twice)
    {
        var (s, _, t) = of;
        int before = s.MonsterLife(0), first = 0;
        double at = 0;
        for (; t < 14; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) == before) continue;
            if (first != 0) return (first, t - at);
            (first, at, before) = (before - s.MonsterLife(0), t, s.MonsterLife(0));
            if (!twice) break;
        }
        return (first, 0);
    }

    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(o)!;
    static int Resists(InstanceSessionPoe2 s, object minion, Poe2DamageType type, double t) => (int)WornStats.Call(s, "AllyResistance", minion, type, t)!;

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_minion_fights_with_what_the_rares_give_it()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        const string Warriors = "SummonSkeletalWarriorsPlayer", Mages = "SummonSkeletalFrostMagesPlayer";
        Parallel.ForEach(Having(_ => true, OfMinions, 2, seen), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            Interlocked.Increment(ref n);
            int Of(params string[] ids) => ids.Sum(id => c.Sums.GetValueOrDefault(id));
            var wrong = new List<string>();
            int level = 10 + Of("minion_skill_gem_level_+", "skill_gem_level_+", "all_skill_gem_level_+");
            SavedItem[] worn = [.. c.Beside, c.Item];
            const double Usual = 0.6;
            // A sceptre without its modifiers is the measure of one with them: its own aura is there with both.
            SavedItem[] without = c.Type.ClassName == "Sceptre" ? [.. c.Beside, c.Item with { Mods = null, Craft = c.Item.Craft is { } craft ? craft with { Enchants = null } : null }] : [];
            var (bare, with) = (Summoned(without, Usual, Warriors, level), Summoned(worn, Usual, Warriors, 10));
            void Same(string what, double got, double want, double slack) { if (Math.Abs(got - want) > slack) wrong.Add($"{what} {got:f3} instead of {want:f3}"); }
            Same("life", Field<int>(with.Minion, "Life"), Field<int>(bare.Minion, "Life") * (100 + Of("minion_maximum_life_+%")) / 100.0, 0.51);
            foreach (var (type, stat) in new[] { (Poe2DamageType.Fire, "minion_elemental_resistance_%"), (Poe2DamageType.Cold, "minion_elemental_resistance_%"), (Poe2DamageType.Lightning, "minion_elemental_resistance_%"), (Poe2DamageType.Chaos, "minion_chaos_resistance_%") })
                Same($"{type} resistance", Resists(with.S, with.Minion, type, with.At), Math.Min(75, Resists(bare.S, bare.Minion, type, bare.At) + Of(stat) + (type == Poe2DamageType.Chaos ? 0 : Of("allies_in_presence_resist_all_elements_%"))), 0);
            Same("speed of movement", (double)WornStats.Call(with.S, "AllyMoveSpeed", with.Minion, with.At)!, (double)WornStats.Call(bare.S, "AllyMoveSpeed", bare.Minion, bare.At)! + Of("minion_movement_speed_+%") / 100.0, 1e-6);
            int speed = Of("minion_attack_and_cast_speed_+%", "allies_in_presence_attack_speed_+%");
            var (hit, plain) = (MinionHits(with, true), MinionHits(bare, true));
            Same("seconds between two hits", hit.Between, plain.Between * 100 / (100 + speed), 0.05);
            // The attack: its own damage and what is added to it, more by the sum of the increases.
            var kinds = new[] { "physical", "fire", "cold", "lightning" };
            double Dealt(double roll, double own, double critical = 1)
            {
                // The fixed draw applies separately to each damage range. Each type is rounded down once, after everything that changes it
                // (InstanceSessionPoe2.WholeDamage.cs, from the official recording); the warrior's own hit is physical.
                double more = critical * (100 + Of("minion_damage_+%", "allies_in_presence_damage_+%")) / 100;
                return kinds.Sum(k =>
                {
                    int low = Of($"allies_in_presence_attack_minimum_added_{k}_damage");
                    int high = Of($"allies_in_presence_attack_maximum_added_{k}_damage");
                    double added = Math.Min(high, low + Math.Floor(roll * (high - low + 1)));
                    return Math.Floor(((k == "physical" ? own : 0) + added) * more + 1e-6);
                });
            }
            Same("damage", hit.Dealt, Dealt(Usual, plain.Dealt), 0);
            if (Of("minion_critical_strike_chance_+%", "minion_critical_strike_multiplier_+", "allies_in_presence_critical_strike_chance_+%", "allies_in_presence_critical_strike_multiplier_+") != 0)
            {
                double own = Field<Poe2Monster>(bare.Minion, "Monster").Variety!.Critical / 100.0, chance = own * (100 + Of("minion_critical_strike_chance_+%", "allies_in_presence_critical_strike_chance_+%")) / 100;
                double bonus = 1 + (100.0 + Of("minion_critical_strike_multiplier_+", "allies_in_presence_critical_strike_multiplier_+")) / 100;
                foreach (bool critical in new[] { true, false })
                {
                    double roll = chance / 100 + (critical ? -0.0002 : 0.0002);
                    double least = MinionHits(Summoned(without, roll, Warriors, level), false).Dealt;
                    if (roll < own / 100) least /= 2;
                    Same($"{(critical ? "critical" : "not critical")} (chance {chance:f2}, factor {bonus})", MinionHits(Summoned(worn, roll, Warriors, 10), false).Dealt, Dealt(roll, least, critical ? bonus : 1), 0);
                }
            }
            if (Of("minion_attack_and_cast_speed_+%", "allies_in_presence_cast_speed_+%") is var casts and not 0)
            {
                var (slow, fast) = (Summoned(without, Usual, Mages, level), Summoned(worn, Usual, Mages, 10));
                Same("casting speed", (double)WornStats.Call(fast.S, "MinionSpeedMore", fast.Minion, fast.At)!, (double)WornStats.Call(slow.S, "MinionSpeedMore", slow.Minion, slow.At)! + casts / 100.0, 1e-6);
            }
            if (Of("minion_damage_+%", "allies_in_presence_damage_+%", "allies_in_presence_attack_maximum_added_physical_damage", "minion_skill_gem_level_+") != 0)
            {
                // A mage's spell has the increases and none of the damage added to attacks.
                double own = MinionHits(Summoned(without, Usual, Mages, level), false).Dealt;
                Same("a spell's damage", MinionHits(Summoned(worn, Usual, Mages, 10), false).Dealt, own * (100 + Of("minion_damage_+%", "allies_in_presence_damage_+%")) / 100, 1.01 + own * 0.01);
            }
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Tell(seen);
        Report(faults, n);
    }

    // A use of the Druid's gem at the monster next to him, until its first hit.
    static (int Dealt, InstanceSessionPoe2 S, double At) Mauled(IReadOnlyList<SavedItem> worn, double roll, IReadOnlyDictionary<string, int> besides, string gem, int level, int resist)
    {
        IReadOnlyList<Poe2Monster> foes = [.. ItemWorldPoe2.Dummies(null, (205, 200)).Select(m => m with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_resist_all_elements_%"] = resist }) })];
        var s = ItemWorldPoe2.World(worn, CharacterClass.Druid, monsters: foes, roll: roll, gems: [new SavedGem(PlayerStatBenchPoe2.GemOf(gem).Hash, (byte)level, 0)]);
        foreach (var (id, v) in besides) s.BonusPlayerStats[id] = v;
        s.ChooseTalismanFormOf([PlayerStatBenchPoe2.GemOf(gem)]);
        WornStats.Set(s, "_playerMana", 100_000);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        double t = 1.02;
        for (; t < 6 && s.MonsterLife(0) == before; t += 1 / 60.0) s.Tick(t);
        return (before - s.MonsterLife(0), s, t);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("BearMaulPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData("WolfShredPlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData("WyvernRendPlayer", Poe2ShapeShiftForm.Wyvern)]
    public void An_animal_strikes_with_the_rare_talisman(string gem, Poe2ShapeShiftForm form)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        int n = 0;
        var flat = WholeItemsPoe2.Kinds.ToDictionary(k => k, _ => 10_000);
        var besides = flat.SelectMany(f => new[] { "minimum", "maximum" }.Select(e => ($"attack_{e}_added_{f.Key}_damage", f.Value))).ToDictionary(f => f.Item1, f => f.Value);
        var none = new Dictionary<string, int>();
        var bares = new ConcurrentDictionary<(int, int), Lazy<(double, InstanceSessionPoe2, double)>>();
        Parallel.ForEach(Having(t => t.ClassName == "Talisman", id => OfTheHit(id) || id.Contains("shapeshift", StringComparison.Ordinal) || id.StartsWith("local_", StringComparison.Ordinal), 2, seen), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            if (c.Sums.ContainsKey("local_chance_to_deal_double_damage_%")) return;
            Interlocked.Increment(ref n);
            int Of(params string[] ids) => ids.Sum(id => c.Sums.GetValueOrDefault(id));
            var hands = WholeItemsPoe2.Made(c.Item, c.Type, c.Sums).Weapon!;
            // What the skill itself makes of the weapon's hit, at the level the talisman gives it.
            int level = 10 + Of("melee_skill_gem_level_+", "attack_skill_gem_level_+", "physical_skill_gem_level_+", "skill_gem_level_+", "all_skill_gem_level_+");
            var (share, before, then) = bares.GetOrAdd((c.Type.Row, level), _ => new(() =>
            {
                var plain = ItemWorldPoe2.Item(c.Type);
                var own = WholeItemsPoe2.Made(plain, c.Type, none).Weapon!;
                var bare = Mauled([Place(plain, Poe2Equipment.Weapon1Row)], 0.9, besides, gem, level, 0);
                return (bare.Dealt / AttackTypes(none, c.Type, own, 0.9, flat, true).Values.Sum(), bare.S, bare.At);
            })).Value;
            double chance = hands.Critical * (100 + Of("critical_strike_chance_+%", "attack_critical_strike_chance_+%")) / 100.0;
            double bonus = Nearest((100 + Of("local_critical_strike_multiplier_+")) * ((100 + Of("base_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+")) / 100f));
            var wrong = new List<string>();
            foreach (bool critical in new[] { true, false })
            {
                double roll = (chance + (critical ? -2 : 2)) / 10_000;
                var sums = new Dictionary<string, int>(c.Sums) { ["damage_+%"] = Of("damage_+%", "damage_+%_while_shapeshifted") };
                double expected = share * AttackTypes(sums, c.Type, hands, roll, flat, true).Sum(d => d.Value * (Elements.Contains(d.Key) ? 100 - Math.Max(0, Resist - Of($"local_{d.Key}_penetration_%")) : 100) / 100) * (critical ? 1 + bonus / 100 : 1);
                var blow = Mauled([Place(c.Item, Poe2Equipment.Weapon1Row)], roll, besides, gem, 10, Resist);
                if (Math.Abs(blow.Dealt - expected) > 15 + expected * 0.0003) wrong.Add($"{(critical ? $"critical (chance {chance}, bonus {bonus})" : "no critical")} {blow.Dealt} instead of {expected:f0}");
                // What the form gives, more by the talisman's "increased bonuses gained from Shapeshifting forms": the bear's 10 armour a level,
                // the wolf's 30 % faster walk, the wyvern's half as much more stun threshold.
                if (!critical || Of("shapeshift_form_stats_effect_+%") is 0) continue;
                Assert.Equal(form, blow.S.Form);
                double effect = Of("shapeshift_form_stats_effect_+%") / 100.0;
                var (name, got, want) = form switch
                {
                    Poe2ShapeShiftForm.Bear => ("armour", blow.S.PlayerArmour(blow.At), before.PlayerArmour(then) + 1000 * effect),
                    Poe2ShapeShiftForm.Wolf => ("walk", blow.S.Sheet.MovementPermyriad / 100, Math.Floor(30 * (1 + effect) + 1e-6)),
                    _ => ("stun threshold", blow.S.PlayerStunThreshold(blow.At), blow.S.Sheet.MaximumLife * (1 + Math.Floor(50 * (1 + effect) + 1e-6) / 100)),
                };
                if (Math.Abs(got - want) > 0.51) wrong.Add($"{name} {got} instead of {want}");
            }
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Tell(seen);
        Report(faults, n);
    }
}
