using System.Collections.Concurrent;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>
/// What no single case of the stat ledgers shows, asked of ALL their cases (Data/player-stat-cases.tsv, item-stat-cases*.tsv): that a
/// stat does the same from a ring put on in play as from a node there from the start, that half from each is the whole, that nothing is
/// left once the ring is off, and that it stands in the right group: "increased" adds up with the other increases, "more" multiplies.
/// LE2_AUDIT_OUT=&lt;file&gt; writes every measured case there.
/// </summary>
public class StatAuditPoe2Tests(ITestOutputHelper output)
{
    sealed record Case(string Stat, int Value, string Probe, string Scene, string Without, string Amount, Func<Bench.Scene, IReadOnlyDictionary<string, int>?, double> Measure, double Slack, Func<double, double> Expected);

    static double SlackOf(Type tests, object c) => (double)tests.GetMethod("Slack", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [c])!;

    static double ExpectedOf(Type tests, object c, double plain) => (double)tests.GetMethod("Expected", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [c, plain])!;

    static List<Case> Cases()
    {
        var own = (Dictionary<string, Func<Bench.Scene, IReadOnlyDictionary<string, int>?, double>>)typeof(ItemStatCasesPoe2Tests)
            .GetField("Own", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        IEnumerable<T> Read<T>(Type tests) => (IEnumerable<T>)tests.GetMethod("Cases", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        return
        [
            .. Read<PlayerStatCasesPoe2Tests.Case>(typeof(PlayerStatCasesPoe2Tests)).Select(c => new Case(c.Stat, c.Value, c.Probe, c.Scene, c.Without, c.Amount, ProbeOf(c.Probe), SlackOf(typeof(PlayerStatCasesPoe2Tests), c), plain => ExpectedOf(typeof(PlayerStatCasesPoe2Tests), c, plain))),
            .. Read<ItemStatCasesPoe2Tests.Case>(typeof(ItemStatCasesPoe2Tests)).Select(c => new Case(c.Stat, c.Value, c.Probe, c.Scene, c.Without, c.Amount, own.GetValueOrDefault(c.Probe) ?? ProbeOf(c.Probe), SlackOf(typeof(ItemStatCasesPoe2Tests), c), plain => ExpectedOf(typeof(ItemStatCasesPoe2Tests), c, plain))),
        ];
    }

    // The game's modifiers and one more for each stat, which gives the stat alone.
    static readonly Lazy<(Poe2ModTable Table, Dictionary<string, ushort> Hashes)> Made = new(() =>
    {
        var used = PresetWorldPoe2.Mods.Mods.Select(m => m.Hash).ToHashSet();
        var free = Enumerable.Range(1, ushort.MaxValue).Select(h => (ushort)h).Where(h => !used.Contains(h));
        var hashes = Cases().Select(c => c.Stat).Distinct().Zip(free).ToDictionary(x => x.First, x => x.Second);
        return (new([.. PresetWorldPoe2.Mods.Mods, .. hashes.Select(x => new Poe2ModTable.Mod($"audit {x.Key}", x.Value, "audit", Poe2ModTable.Prefix, 1, 0, ["audit"],
            [new(x.Key, int.MinValue, int.MaxValue)], [("default", 1)]))]), hashes);
    });
    static readonly Lazy<Poe2Items.ItemType> Ring = new(() => PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Ring" && t.DropLevel > 0 && Item.CanSerialize(t.Components)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First());

    // Puts a ring with the stat alone on, by the player's own clicks, in a world that has already been played and asked for its stats.
    static void PutOn(InstanceSessionPoe2 s, double t, string stat, int value)
    {
        WornStats.Set(s, "_modTable", Made.Value.Table);
        var bag = (Poe2Inventory)typeof(InstanceSessionPoe2).GetField("_mainInventory", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
        Assert.NotNull(bag.Add(Poe2Items.Create(Ring.Value) with { Rarity = ItemRarity.Rare, Mods = [new(ModSection.Explicit, Made.Value.Hashes[stat], [value])] }, 1, 1, 1));
        Assert.True(ItemWorldPoe2.PutOn(s, Ring.Value.Hash, Poe2Equipment.Ring1Row, t), "the ring is not worn");
    }

    // Without a tick: that would begin the persistent skills, which the scene's own use then ends, and wake the monsters.
    static void Ask(InstanceSessionPoe2 s, double t)
    {
        _ = s.CombatStats(t);
        _ = s.PlayerAccuracy(t);
    }

    // The scene with something done before its own beginning; whether it was done at all (a probe may bring a beginning of its own).
    static double With(Case c, Bench.Scene scene, IReadOnlyDictionary<string, int>? stats, Action<InstanceSessionPoe2, double>? act, ref bool reached)
    {
        int times = 0;
        double r = c.Measure(scene with { Before = (s, t) => { Interlocked.Increment(ref times); Ask(s, t); act?.Invoke(s, t); return scene.Before?.Invoke(s, t) ?? t; } }, stats);
        reached &= times > 0;
        return r;
    }

    static Dictionary<string, int> One(string stat, int value) => new() { [stat] = value };

    // Faults found by these tests and not mended yet, by the start of their line: take a line out with the fix.
    static readonly string[] Known =
    [
        // EquipmentModifiers gives a worn stat without its client key, and PlayerCooldownRecovery sums the sheet's stats by that key.
        "base_cooldown_speed_+%\t50\tfrost bomb cooldown\t", "base_cooldown_speed_+%\t50\tgrenade cooldown\t", "base_cooldown_speed_+%\t50\twarcry cooldown\t",
        "base_cooldown_speed_+%\t50\trecord of ExplosiveGrenadePlayer\t", "base_cooldown_speed_+%\t50\trecord of SeismicCryPlayer\t",
        // The file's name instead of the class's (SkillSurveyPoe2Tests).
        "SupportDeadeyePoe2Tests.An_increased_knockback_distance_pushes_farther\t",
        // A minion keeps the life it was raised with; the skeletons are there before the ring.
        "minion_maximum_life_+%\t50\tminion life\t", "minions_are_gigantic\t1\tminion life\t",
        // No ring of the game has these: a body armour's own implicit (EquipmentPoe2Tests has it worn) and a node's.
        "ignore_armour_movement_penalties\t1\tmovement\t", "movement_speed_penalty_+%_while_raising_shield\t20\twalk lost raising a shield\t",
        // What it has given the enemies lasts eight seconds, with the ring or without it.
        "inflict_withered_for_x_seconds_on_unwithered_enemies_when_they_enter_your_presence\t8\tWithered near you\t",
    ];

    void Report(string name, List<string> all, List<string> wrong)
    {
        foreach (string k in Known.Where(k => wrong.Any(w => w.StartsWith(k, StringComparison.Ordinal)))) output.WriteLine("known: " + k);
        wrong = [.. wrong.Where(w => !Known.Any(k => w.StartsWith(k, StringComparison.Ordinal)))];
        if (Environment.GetEnvironmentVariable("LE2_AUDIT_OUT") is { Length: > 0 } file) File.WriteAllLines(file + "." + name + ".tsv", all.Order(StringComparer.Ordinal));
        foreach (string w in wrong.Order(StringComparer.Ordinal)) output.WriteLine(w);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {all.Count} wrong:\n" + string.Join("\n", wrong.Order(StringComparer.Ordinal)));
    }

    // The scene without the stat is the same world for every stat that a probe is held against: played once.
    sealed class Played<T>
    {
        readonly ConcurrentDictionary<object, Lazy<T>> _made = new();
        public T Once(object key, Func<T> play) => _made.GetOrAdd(key, _ => new(play)).Value;
    }

    static bool Same(double a, double b, double slack) => double.IsNaN(a) && double.IsNaN(b) || Math.Abs(a - b) <= slack;

    [Theory]
    [InParts(17)]
    [Trait("Speed", "Slow")]
    public void A_ring_put_on_in_play_does_what_a_node_does_and_nothing_once_it_is_off(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        bool whole = Environment.GetEnvironmentVariable("LE2_AUDIT_OUT") is { Length: > 0 };
        if (whole && part > 0) return;                   // the first part writes the whole
        ConcurrentBag<string> all = [], wrong = [];
        var without = new Played<(double Value, bool Reached)>();
        Parallel.ForEach(InPartsAttribute.Of(Cases(), part, parts, whole), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
        {
            string name = $"{c.Stat}\t{c.Value}\t{c.Probe}\t{c.Scene}";
            string step = "without it";
            try
            {
                var scene = Bench.Scenes[c.Scene];
                var (plain, reached) = without.Once((c.Measure, c.Scene), () => { bool r = true; return (With(c, scene, null, null, ref r), r); });
                step = "from a node";
                double node = With(c, scene, One(c.Stat, c.Value), null, ref reached);
                // A probe that brings a beginning of its own, or measures itself against a second world (which would wear the ring too).
                if (!reached || c.Probe == "slam and its aftershocks") { all.Add($"{name}\tnot reached"); return; }
                // Else the three below agree about nothing.
                if (Same(node, plain, 1e-9) && !Same(c.Expected(plain), plain, c.Slack)) { wrong.Add(FormattableString.Invariant($"{name}: {plain} with the node as without it, expected {c.Expected(plain)}")); return; }
                // One stat takes as long as fifty others: its worlds are played side by side.
                step = "from a ring, after it was taken off, or from half of each";
                int half = c.Value / 2;
                double ring = 0, off = 0, split = node;
                bool ringThere = true, offThere = true, splitThere = true;
                Parallel.Invoke(() => ring = With(c, scene, null, (s, t) => PutOn(s, t, c.Stat, c.Value), ref ringThere),
                    () => off = With(c, scene, null, (s, t) => { PutOn(s, t, c.Stat, c.Value); Ask(s, t); ItemWorldPoe2.TakeOff(s, Poe2Equipment.Ring1Row, t); }, ref offThere),
                    () => { if (half != 0) split = With(c, scene, One(c.Stat, half), (s, t) => PutOn(s, t, c.Stat, c.Value - half), ref splitThere); });
                all.Add(FormattableString.Invariant($"{name}\tplain {plain}\tnode {node}\tring {ring}\tsplit {split}\toff {off}\tslack {c.Slack}"));
                if (!Same(ring, node, c.Slack)) wrong.Add(FormattableString.Invariant($"{name}: {plain} -> {node} from a node, {ring} from a ring"));
                if (!Same(split, node, c.Slack)) wrong.Add(FormattableString.Invariant($"{name}: {plain} -> {node} from a node, {split} from half of each"));
                if (!Same(off, plain, c.Slack)) wrong.Add(FormattableString.Invariant($"{name}: {plain}, but {off} after the ring was taken off"));
            }
            catch (Exception e) { wrong.Add($"{name}, {step}: {(e.InnerException ?? e).Message} {(e.InnerException ?? e).StackTrace?.Split('\n')[0].Trim()}"); }
        });
        Report("ring", [.. all], [.. wrong]);
    }

    // The stat that the text's group is known by, for what a probe measures.
    static string? Companion(Case c) => c.Probe switch
    {
        "minion damage" => "minion_damage_+%", "totem damage" => "totem_damage_+%", "minion life" => "minion_maximum_life_+%", "totem life" => "totem_life_+%",
        "armour" => "physical_damage_reduction_rating_+%", "evasion" => "evasion_rating_+%", "energy shield" => "maximum_energy_shield_+%", "life" => "maximum_life_+%", "mana" => "maximum_mana_+%",
        "stun threshold" => "stun_threshold_+%", "ailment threshold" => "ailment_threshold_+%", "accuracy" => "accuracy_rating_+%", "block" => "block_chance_+%", "deflection" => "deflection_rating_+%",
        "life in a second" => "life_regeneration_rate_+%", "mana in a second" => "mana_regeneration_rate_+%", "critical chance" => "critical_strike_chance_+%",
        "strength" or "dexterity" or "intelligence" => "all_attributes_+%", "stun build-up" or "arrow stun build-up" => "hit_damage_stun_multiplier_+%", "freeze build-up" or "staff freeze build-up" or "fragment freeze build-up" => "hit_damage_freeze_multiplier_+%",
        "electrocute build-up" => "hit_damage_electrocute_multiplier_+%", "flammability" => "ignite_chance_+%", "shock chance" or "arrow shock chance" => "shock_chance_+%",
        "chill" => "chill_effect_+%", "shock" or "shock from a critical hit" => "shock_effect_+%", "ignite a second" => "base_ignite_effect_+%", "poison a second" => "base_poison_effect_+%", "bleeding a second" => "base_bleeding_effect_+%",
        "shock seconds" => "shock_duration_+%", "ignite seconds" => "ignite_duration_+%", "chill seconds" => "chill_duration_+%", "poison seconds" => "base_poison_duration_+%", "bleeding seconds" => "base_bleed_duration_+%",
        "curse seconds" => "base_curse_duration_+%", "enfeebled" or "despaired" or "slowed by a curse" => "curse_effect_+%", "curse reach" or "nova reach" or "slam reach" or "grenade reach" or "fragment reach" or "warcry reach" => "base_skill_area_of_effect_+%",
        "warcry cooldown" or "grenade cooldown" or "trap cooldown" or "frost bomb cooldown" => "base_cooldown_speed_+%", "fireball's flight" => "base_projectile_speed_+%",
        "attack seconds" or "mace seconds" or "bow seconds" or "spell seconds" or "spark seconds" or "ice nova seconds" or "lightning arrow seconds" or "flameblast seconds" => "skill_speed_+%",
        "fireball cost" or "lightning arrow cost" => c.Amount == "faster" ? "base_mana_cost_efficiency_+%" : null,
        "flask charges from a rare kill" or "mana flask charges from a rare kill" => "charges_gained_+%", "life from a flask" => "flask_life_to_recover_+%",
        "thorns" => "thorns_damage_+%", "armour broken" => "armour_break_amount_+%", "energy from a critical hit" => "energy_generated_+%", "life leech a second" or "mana leech a second" => "leech_rate_+%",
        "endurance charge seconds" or "frenzy charge seconds" or "power charge seconds" => "charge_duration_+%", "life leeched" => "base_life_leech_amount_+%", "mana leeched" => "base_mana_leech_amount_+%",
        "totem's first hit" => "totem_damage_+%", "a minion's walk after a critical hit" => "minion_movement_speed_+%",
        _ when c.Amount.StartsWith("increasedby 0.5", StringComparison.Ordinal) => "base_critical_strike_multiplier_+",
        _ when c.Probe.EndsWith(" hit", StringComparison.Ordinal) => "damage_+%",
        _ => null,
    };

    // More: its own factor by its text or name. What is gained as extra is a portion of the base, which the increases multiply; what the
    // enemy takes more is the enemy's.
    static bool Multiplies(string stat, string probe) => probe == "mana in a second" && stat.Contains("arcane_surge", StringComparison.Ordinal)   // arcane_surge_mana_regeneration_+%_final
        || stat.Contains("_final", StringComparison.Ordinal) || stat.Contains("_to_gain_as_", StringComparison.Ordinal)
        // The effect of a buff scales what the buff gives, and these two give more and less damage: elemental_damage_with_spell_skills_+%_final_from_archon_buff,
        // damage_+%_final_from_enfeeble (their BuffDefinitions rows).
        || stat is "archon_effect_on_you_+%" or "curse_effect_on_self_+%" && probe.EndsWith(" hit", StringComparison.Ordinal)
        // Arcane Surge's part of the regeneration is arcane_surge_mana_regeneration_+%_final (its BuffDefinitions row).
        || probe == "mana in a second" && stat.Contains("arcane_surge", StringComparison.Ordinal)
        // How fast a damaging ailment deals what it deals is its own factor beside its magnitude and its duration, as is the recovery rate beside a flask's amount and the daze's magnitude beside the build-up.
        || stat.StartsWith("faster_", StringComparison.Ordinal) || stat is "damaging_ailments_deal_damage_+%_faster" or "daze_magnitude_+%" or "broken_armour_and_sundered_armour_debuff_effect_+%"
        // What the one hit takes more and what its resistance lets through: factors beside the hitter's increases.
        || stat is "enemies_in_chilled_ground_take_+%_fire_damage" or "enemies_in_ignited_ground_take_+%_cold_damage"
            or "freeze_applies_cold_damage_taken_+%" or "hits_ignore_elemental_resistances_vs_frozen_enemies" or "treat_enemy_resistances_as_negated_on_elemental_damage_hit_%_chance" or "marked_enemy_damage_taken_+%" or "minions_are_gigantic" or "jagged_ground_enemy_damage_taken_+%"
        // Of a flask, a leech and a recoup; the regeneration has it in the one sum with its increases (0x142651890, poe2-passive-tree.md).
        || stat == "life_recovery_rate_+%" && probe == "life from a flask" || stat.StartsWith("electrocuted_enemy_damage_taken", StringComparison.Ordinal);

    // The probes of a branch that keeps some of them apart (PlayerStatBenchPoe2.ProbeOf), else the one table.
    internal static Func<Bench.Scene, IReadOnlyDictionary<string, int>?, double> ProbeOf(string name) =>
        typeof(Bench).GetMethod("ProbeOf", [typeof(string)])?.Invoke(null, [name]) as Func<Bench.Scene, IReadOnlyDictionary<string, int>?, double> ?? Bench.Probes[name];

    // Hits of a few points hide a percentage behind their rounding.
    static Bench.Scene Large(Case c, Bench.Scene scene, string type = "physical", int added = 10_000)
    {
        if (!c.Probe.EndsWith(" hit", StringComparison.Ordinal)) return scene;
        var stats = new Dictionary<string, int>(scene.Stats ?? new Dictionary<string, int>());
        foreach (string id in new[] { "attack_minimum", "attack_maximum", "spell_minimum", "spell_maximum" }.Select(x => $"{x}_added_{type}_damage"))
            stats[id] = stats.GetValueOrDefault(id) + added;
        return scene with { Stats = stats };
    }

    /// <summary>The marks that name a test (item-stat-marks*.tsv) name one that there is.</summary>
    [Fact]
    public void Every_mark_names_a_test_that_exists()
    {
        var classes = typeof(StatAuditPoe2Tests).Assembly.GetTypes().Where(t => t.IsClass && !t.IsNested).ToLookup(t => t.Name);
        List<string> all = [], wrong = [];
        foreach (string file in Directory.GetFiles(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data"), "item-stat-marks*.tsv"))
            foreach (string line in File.ReadLines(file).Where(l => l.Length > 0 && l[0] != '#'))
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(line, @"\b(\w+Tests)\.(\w+)"))
                {
                    all.Add($"{Path.GetFileName(file)}\t{m.Value}");
                    if (!classes[m.Groups[1].Value].SelectMany(t => t.GetNestedTypes().Prepend(t)).Any(t => t.GetMethod(m.Groups[2].Value) is not null)) wrong.Add($"{m.Value}\tin {Path.GetFileName(file)}: {line.Split('\t')[0]}");
                }
        Assert.NotEmpty(all);
        Report("marks", all, wrong);
    }

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void Increases_add_up_and_more_multiplies(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        bool file = Environment.GetEnvironmentVariable("LE2_AUDIT_OUT") is { Length: > 0 };
        if (file && part > 0) return;                   // the first part writes the whole
        ConcurrentBag<string> all = [], wrong = [];
        var without = new Played<double>();
        Parallel.ForEach(InPartsAttribute.Of(Cases(), part, parts, file), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
        {
            string kind = c.Amount.Split(' ')[0], name = $"{c.Stat}\t{c.Value}\t{c.Probe}\t{c.Scene}";
            if (kind is not ("increased" or "increasedby" or "faster" or "fasterby" or "area") || Companion(c) is not { } other || other == c.Stat) return;
            // At a limit already with the companion alone: a flask full of charges, a monster slowed or chilled as far as it can be. And the bear's
            // scene strikes once before it is measured: with large hits that strike's ignite is what the probe sees first.
            if (c.Stat == "mana_flask_charges_gained_+%" || c.Stat == "base_debuff_slow_magnitude_+%" && c.Probe == "slowed by a curse" || c.Stat == "spell_elemental_ailment_magnitude_+%" && c.Probe == "chill" || c.Scene == "as a bear, the middle roll") return;
            try
            {
                // A grenade thrown before the measured one would burn.
                bool grenade = c.Probe == "grenade hit";
                var scene = grenade ? Large(c, Bench.Scenes[c.Scene], "physical", 1_000) with { Roll = 0.99 } : Large(c, Bench.Scenes[c.Scene]);
                // Small beside a cap, large where nothing stops it. A poison ends with one of its half seconds, so the sum and the product have to lie seconds apart.
                int beside = c.Probe is "chill" or "slowed by a curse" or "block" or "life in a second" || c.Probe.Contains("flask charges") ? 20 : c.Probe is "poison seconds" ? 300 : 60;
                // What the increases act on: a speed is one over the time, an area the square of the reach.
                double Of(params (string Id, int Value)[] stats)
                {
                    double r = c.Measure(scene, stats.Length == 0 ? null : stats.ToDictionary(s => s.Id, s => s.Value));
                    return kind.StartsWith("faster", StringComparison.Ordinal) ? 1 / r : kind == "area" ? r * r : r;
                }
                double a = without.Once((c.Measure, c.Scene, c.Probe, kind), () => Of()), b = Of((c.Stat, c.Value)),
                    with = without.Once((c.Measure, c.Scene, c.Probe, kind, other), () => Of((other, beside))), both = Of((c.Stat, c.Value), (other, beside));
                // The cases' own hits of six points take half of an increase for the whole (25 % of 6 and 50 % of 6 are a point and a half apart).
                // A poison ends with one of its half seconds, which is more than the difference looked for.
                if (c.Probe != "poison seconds" && (c.Probe.EndsWith(" hit", StringComparison.Ordinal) || c.Probe.EndsWith(" seconds", StringComparison.Ordinal)))
                {
                    // The added damage of the type the probe's spell deals: an increase of that type has nothing in added physical damage.
                    string first = c.Probe.Split(' ')[0], type = first is "fire" or "cold" or "lightning" or "chaos" ? first : first is "arc" or "spark" ? "lightning" : "physical";
                    var large = grenade ? scene : Large(c, Bench.Scenes[c.Scene], type);
                    // Several scenes strike once before it is measured. With large fire hits that strike ignites, and the probe would see the burn first: less is added, and the roll is high.
                    if (type == "fire" && !c.Scene.Contains("ignite", StringComparison.Ordinal) && !c.Stat.Contains("ignite", StringComparison.Ordinal))
                        large = Large(c, Bench.Scenes[c.Scene], type, 1_000) with { Roll = 0.99 };
                    double plain = without.Once((c.Measure, c.Scene, c.Probe, large.Roll, type, large.Stats?.GetValueOrDefault($"attack_minimum_added_{type}_damage")), () => c.Measure(large, null)), whole = c.Measure(large, One(c.Stat, c.Value)), expected = c.Expected(plain);
                    // The Infernal Cry before this hit, of level 20, gives 49 % as fire already: gains add up, so this one is its share of the hit without that.
                    if (c.Scene == "after a warcry" && c.Stat.Contains("_to_gain_as_", StringComparison.Ordinal)) expected = plain + (expected - plain) / 1.49;
                    if (Math.Abs(whole - expected) > Math.Abs(expected - plain) / 4) wrong.Add(FormattableString.Invariant($"{name}: {plain} -> {whole}, expected {expected}"));
                }
                double adds = with + b - a, multiplies = with * b / a;
                string found = Math.Abs(both - adds) <= Math.Abs(both - multiplies) ? "adds" : "multiplies";
                double near = found == "adds" ? adds : multiplies;
                // The middle between the two is as far as rounding may take it, else it is neither.
                // A reach is counted in whole cells, and some have a part that no area changes.
                bool clear = kind == "area" ? Math.Abs(Math.Sqrt(both) - Math.Sqrt(near)) <= 1.5 : Math.Abs(both - near) < Math.Abs(adds - multiplies) / 4;
                all.Add(FormattableString.Invariant($"{name}\t{other}\t{a}\t{b}\t{with}\t{both}\t{(clear ? found : "unclear")}"));
                if (!clear || found == "multiplies" != Multiplies(c.Stat, c.Probe)) wrong.Add(FormattableString.Invariant($"{name} beside {other}: {a}, {b}, {with}, both {both}: {(clear ? found : "neither adds nor multiplies")}"));
            }
            catch (Exception e) { wrong.Add($"{name}: {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}"); }
        });
        Report("groups", [.. all], [.. wrong]);
    }

    // A support with the very stat in the gem's own socket: the node's and the ring's share join its increase in one sum, each once.
    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void A_supports_a_nodes_and_a_rings_increase_are_one_sum(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        bool whole = Environment.GetEnvironmentVariable("LE2_AUDIT_OUT") is { Length: > 0 };
        if (whole && part > 0) return;                   // the first part writes the whole
        var pairs = Cases().SelectMany(c => PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && SupportStats(g.Effect.Id).GetValueOrDefault(c.Stat) != 0)
            .Select(g => (Case: c, g.Name, Own: SupportStats(g.Effect.Id)[c.Stat], Maximum: SupportStats(g.Effect.Id).GetValueOrDefault("totem_maximum_all_elemental_resistances_%")))).ToList();
        ConcurrentBag<string> all = [], wrong = [];
        Parallel.ForEach(InPartsAttribute.Of(pairs, part, parts, whole), new ParallelOptions { MaxDegreeOfParallelism = 4 }, pair =>
        {
            var (c, support, own, maximum) = pair;
            string kind = c.Amount.Split(' ')[0], name = $"{c.Stat}\t{c.Value}\t{c.Probe}\t{c.Scene}\t{support}";
            if (kind is not ("increased" or "faster" or "area" or "add") || c.Probe == "slam and its aftershocks") return;
            if (support == "Overreach" && (c.Probe is "nova reach" or "curse reach")) return;      // it supports attacks alone
            try
            {
                var scene = Large(c, Bench.Scenes[c.Scene]);
                bool reached = true;
                double Of(bool supported, int node, int ring) => With(c, supported ? scene with { Supports = [support] } : scene, node == 0 ? null : One(c.Stat, node), ring == 0 ? null : (s, t) => PutOn(s, t, c.Stat, ring), ref reached) is var r
                    && kind == "faster" ? 1 / r : kind == "area" ? r * r : r;
                double plain = Of(false, 0, 0), alone = Of(true, 0, 0), node = Of(true, c.Value, 0), ring = Of(true, 0, c.Value), both = Of(true, c.Value, c.Value);
                if (!reached || Math.Abs(alone - plain) < 1e-9) { all.Add($"{name}\tdoes not reach the probe"); return; }
                // No chance is above 100 %, nothing is slowed by more than three quarters, and a resistance ends at 75 % and what the support adds to that.
                double most = c.Probe == "maim chance" ? 100 : c.Probe == "slowed by a curse" ? 0.75 : c.Stat == "totem_elemental_resistance_%" ? 75 + maximum : double.PositiveInfinity;
                double By(int v) => Math.Min(most, kind == "add" ? alone + v
                    // What is gained as extra is a share of the hit itself, whatever else the support does to it.
                    : c.Stat.Contains("_to_gain_as_", StringComparison.Ordinal) ? alone + plain * v / 100.0 : alone * (100 + own + v) / (100.0 + own));
                // As the probe gives it: seconds by the frame, a reach by the whole cell (the supported one is measured by it, too).
                bool Is(double got, int v) => kind == "faster" ? Same(1 / got, 1 / By(v), c.Slack + 1e-9) : kind == "area" ? Same(Math.Sqrt(got), Math.Sqrt(By(v)), 2.5) : Same(got, By(v), c.Slack * 2 + 1e-6);
                all.Add(FormattableString.Invariant($"{name}\t{own}\tplain {plain}\tsupport {alone}\tnode {node}\tring {ring}\tboth {both}\texpected {By(c.Value)} {By(2 * c.Value)}"));
                if (!Is(node, c.Value) || !Is(ring, c.Value) || !Is(both, 2 * c.Value))
                    wrong.Add(FormattableString.Invariant($"{name}: {plain}, {alone} with the support's {own}, {node} with a node, {ring} with a ring (not {By(c.Value)}), {both} with both (not {By(2 * c.Value)})"));
            }
            catch (Exception e) { wrong.Add($"{name}: {(e.InnerException ?? e).Message}"); }
        });
        Report("supports", [.. all], [.. wrong]);
    }

    static readonly Lazy<Dictionary<string, Dictionary<string, int>>> Supports = new(() =>
    {
        using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PresetWorldPoe2.Table("supports.json")));
        var rows = file.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array ? file.RootElement : file.RootElement.EnumerateObject().First(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.Array).Value;
        // The bench's supports are of level 1, the first entry of each.
        return rows.EnumerateArray().GroupBy(r => r.GetProperty("effect").GetString()!).ToDictionary(g => g.Key, g => g.First().GetProperty("levels")[0][2].EnumerateObject().Where(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.Number).ToDictionary(p => p.Name, p => (int)p.Value.GetDouble()));
    });
    static Dictionary<string, int> SupportStats(string effect) => Supports.Value.GetValueOrDefault(effect) ?? [];

    // What the client is told of each skill (its record: speed, cost, cooldown, area ...) is the same whether a stat comes from a node or from a ring.
    [Theory]
    [InParts(6)]
    [Trait("Speed", "Slow")]
    public void A_skills_record_is_the_same_from_a_ring_as_from_a_node(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        bool whole = Environment.GetEnvironmentVariable("LE2_AUDIT_OUT") is { Length: > 0 };
        if (whole && part > 0) return;                   // the first part writes the whole
        ConcurrentBag<string> all = [], wrong = [];
        Parallel.ForEach(InPartsAttribute.Of(Cases().GroupBy(c => c.Stat).Select(g => g.First()), part, parts, whole), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
        {
            foreach (var (gem, weapon) in new[] { ("LightningArrowPlayer", 6), ("SparkPlayer", 5), ("SeismicCryPlayer", 5), ("ExplosiveGrenadePlayer", 18) })
            {
                var scene = Bench.Plain with { Weapon = Bench.BaseOf(weapon) };
                Dictionary<string, int> Told(bool ring)
                {
                    var s = Bench.Enter(scene with { Before = ring ? (w, t) => { w.Arrange("mana", t, "off"); Ask(w, t); PutOn(w, t, c.Stat, c.Value); return t; } : null }, ring ? null : One(c.Stat, c.Value), gem).Session;
                    var told = new Dictionary<string, int>();
                    foreach (var k in s.PlayerSkills)
                    {
                        foreach (var (key, v) in (k.RecordStats ?? []).Concat(k.Stats ?? []).Where(x => x.Value != 0)) told[$"skill {k.Id:x} stat {key:x}"] = v;
                        told[$"skill {k.Id:x} cooldown"] = (int)k.CooldownMs;
                    }
                    return told;
                }
                var (node, worn) = (Told(false), Told(true));
                var differ = node.Keys.Union(worn.Keys).Where(k => node.GetValueOrDefault(k) != worn.GetValueOrDefault(k)).Order(StringComparer.Ordinal).ToList();
                string name = $"{c.Stat}\t{c.Value}\trecord of {gem}\t";
                all.Add(name + differ.Count);
                if (differ.Count > 0) wrong.Add(name + string.Join(", ", differ.Take(4).Select(k => $"{k}: {node.GetValueOrDefault(k)} from a node, {worn.GetValueOrDefault(k)} from a ring")));
            }
        });
        Report("records", [.. all], [.. wrong]);
    }

    // Conditions of a stat's text whose cases only show them met: the same stat where they are not.
    [Theory]
    [InlineData("bow_attack_speed_+%", "mace seconds", "plain")]
    [InlineData("bow_damage_+%", "attack hit", "with a mace")]
    [InlineData("damage_+%_with_bow_skills", "attack hit", "with a mace")]
    [InlineData("crossbow_damage_+%", "bow hit", "plain")]
    [InlineData("plant_skill_damage_+%", "fire spell hit", "plain")]
    [InlineData("damage_+%_with_shield_skills", "attack hit", "with a mace")]
    [InlineData("warcry_damage_+%", "attack hit", "with a mace")]
    [InlineData("trap_damage_+%", "attack hit", "with a mace")]
    [InlineData("elemental_damage_with_attack_skills_+%", "fire spell hit", "plain")]
    [InlineData("melee_damage_+%_at_close_range", "bow hit", "plain")]
    [InlineData("attack_and_cast_speed_+%_with_lightning_skills", "ice nova seconds", "plain")]
    [InlineData("attack_and_cast_speed_+%_with_elemental_skills", "mace seconds", "plain")]
    [InlineData("cast_speed_for_cold_skills_+%", "spark seconds", "plain")]
    [InlineData("skill_speed_+%_with_channelling_skills", "spark seconds", "plain")]
    [InlineData("life_recovery_+%_from_flasks_while_on_low_life", "life from a flask", "plain")]
    [InlineData("stun_threshold_+%_when_not_stunned_recently", "stun threshold", "stunned")]
    public void Nothing_happens_where_the_texts_condition_is_not_met(string stat, string probe, string where)
    {
        if (!PresetWorldPoe2.Ready) return;
        var scene = where != "stunned" ? Bench.Scenes[where] : Bench.Plain with { Before = (s, t) =>
        {
            var attack = new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777);
            // With the monster that struck first, or without it as in older builds.
            bool striker = typeof(InstanceSessionPoe2).GetMethod("StunPlayer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetParameters().Length >= 4;
            object?[] hit = striker ? [-1, 1_000_000, attack, t] : [1_000_000, attack, t];
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "StunPlayer", hit)!) { }
            Assert.True(s.PlayerStunned(t + 0.05));
            return Bench.Play(s, t, t + 2);
        } };
        var c = new Case(stat, 50, probe, where, "-", "unchanged", ProbeOf(probe), 0, same => same);
        scene = Large(c, scene);
        double plain = c.Measure(scene, null), with = c.Measure(scene, One(stat, 50));
        Assert.True(plain > 0, $"{plain}");
        Assert.Equal(plain, with, 1e-6);
    }

    // The cases of these two take the least time between any two blows of a whole group, which can be those of two minions:
    // what a group deals in half a minute tells the speed. Those who cast get nothing from attack speed.
    [Theory]
    [InlineData("minion_attack_speed_+%", "SummonSkeletalWarriorsPlayer", 2)]
    [InlineData("minion_attack_and_cast_speed_+%", "SummonSkeletalWarriorsPlayer", 2)]
    [InlineData("minion_attack_speed_+%", "SummonSkeletalFrostMagesPlayer", 1)]
    [InlineData("minion_attack_and_cast_speed_+%", "SummonSkeletalFrostMagesPlayer", 2)]
    public void Minions_deal_as_much_more_as_they_are_faster(string stat, string gem, double more)
    {
        if (!PresetWorldPoe2.Ready) return;
        double Dealt(IReadOnlyDictionary<string, int>? stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, stats, gem);
            t = Bench.Play(s, t, t + 5);
            Assert.NotEmpty(s.MinionIds);
            int life = s.MonsterLife(0);
            Bench.Play(s, t, t + 30);
            return life - s.MonsterLife(0);
        }
        double plain = Dealt(null), with = Dealt(One(stat, 100));
        Assert.True(plain > 0, $"{plain}");
        Assert.True(Math.Abs(with / plain - more) < 0.12, $"{plain} -> {with}: {with / plain:0.###}, not {more}");
    }
}
