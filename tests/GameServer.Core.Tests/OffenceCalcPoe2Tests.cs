using System.Text.Json;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// The client's offence formulas (Agents/docs/poe2-offence-calc.md) against the client's own code: every vector in
/// Data/poe2-offence-vectors.json (scripts/re/poe2/offence_models.py) and Data/poe2-stat-sum-vectors.json
/// (scripts/re/poe2/offence_calcs.py) is the value the client's calculator or function returned for those stats when
/// run under an emulator (Steam build 26744644; the "-100" files 1.0's, 27491293).
/// </summary>
public class OffenceCalcPoe2Tests
{
    sealed record Case(string Kind, string Name, string Calculator, Dictionary<string, JsonElement> Stats, JsonElement Value);

    static IEnumerable<Case> Load(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", file);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            yield return new Case(c.GetProperty("kind").GetString()!, c.GetProperty("name").GetString()!, c.GetProperty("calculator").GetString()!,
                c.GetProperty("stats").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()), c.GetProperty("value").Clone());
    }

    static Func<string, int> Table(Case c) => n => c.Stats.TryGetValue(n, out var v) ? v.GetInt32() : 0;

    static string Describe(Case c) => $"{c.Kind} {c.Name} ({c.Calculator}) {string.Join(",", c.Stats.Select(s => $"{s.Key}={s.Value}"))}";

    [Theory]
    [InlineData("poe2-offence-vectors.json", false, 200)]
    [InlineData("poe2-offence-vectors-100.json", true, 160)]
    public void Every_hand_ported_formula_matches_the_clients_code(string file, bool build100, int atLeast)
    {
        var cases = Load(file).ToList();
        Assert.True(cases.Count > atLeast);
        var failures = new List<string>();
        foreach (var c in cases)
        {
            var t = Table(c);
            if (c.Kind is "hit_chance" or "armour")
            {
                float want = (float)c.Value.GetDouble();
                float got = c.Kind == "hit_chance"
                    ? Poe2OffenceCalc.HitChance(t("accuracy"), t("evasion"), t("maxEvade"), againstPlayer: c.Name == "player", uncapped: t("uncapped") != 0)
                    : Poe2OffenceCalc.ArmourReduction(t("armour"), t("additional"), t("maximum"), t("penalty"), t("damage"));
                if (BitConverter.SingleToInt32Bits(got) != BitConverter.SingleToInt32Bits(want)) failures.Add($"{Describe(c)}: {got:R} != {want:R}");
                continue;
            }
            int expected = c.Value.GetInt32();
            int actual = Poe2OffenceStats.Single(c.Name, t, build100);
            if (actual != expected) failures.Add($"{Describe(c)}: {actual} != {expected}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    [Theory]
    [InlineData("poe2-stat-sum-vectors.json", false)]
    [InlineData("poe2-stat-sum-vectors-100.json", true)]
    [InlineData("poe2-condition-vectors-100.json", true)]
    public void Every_generated_sum_and_combiner_matches_the_clients_calculator(string file, bool build100)
    {
        var cases = Load(file).ToList();
        Assert.True(cases.Count > 500);
        var failures = new List<string>();
        foreach (var c in cases)
        {
            if (c.Name.EndsWith("_from_rage", StringComparison.Ordinal)) continue;   // RagePoe2 works them out of the Rage itself (RagePoe2Tests)
            int actual = Poe2OffenceStats.Single(c.Name, Table(c), build100);
            if (actual != c.Value.GetInt32()) failures.Add($"{Describe(c)}: {actual} != {c.Value.GetInt32()}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    [Fact]
    public void All_thirty_damage_calculators_are_laid_out()
    {
        Assert.Equal(30, Poe2OffenceLayouts.ByName.Count);
        var mh = Poe2OffenceLayouts.ByName["main_hand_minimum_physical_damage"];
        Assert.Equal("0x142247d40", mh.Calculator);
        Assert.Equal("active_skill_base_attack_damage_final_+permyriad", mh.BaseEffectiveness);
        Assert.Null(Poe2OffenceLayouts.ByName["spell_minimum_fire_damage"].BaseEffectiveness);
    }

    [Fact]
    public void The_1_0_damage_is_scaled_plus_unscalable_and_every_input_it_combines_has_a_calculator()
    {
        Assert.Equal(30, Poe2OffenceLayouts100.ByName.Count);
        // 100 physical, 50 % more from the active skill, and 7 that nothing scales.
        var table = new Dictionary<string, int>
        {
            ["has_main_hand_weapon_stats"] = 1, ["main_hand_weapon_minimum_physical_damage"] = 100,
            ["active_skill_physical_damage_+%_final"] = 50, ["unscalable_main_hand_minimum_base_physical_damage"] = 7,
        };
        var s = new Poe2OffenceStats(n => table.GetValueOrDefault(n), build100: true);
        Assert.Equal(150, s["main_hand_minimum_physical_scaled_damage"]);
        Assert.Equal(157, s["main_hand_minimum_physical_damage"]);

        // A combined_ stat with no calculator would read as 0 and lose its modifiers silently.
        foreach (var layout in Poe2OffenceLayouts100.ByName.Values)
            Assert.All(layout.Increases.Concat(layout.Mores).Append(layout.AddedEffectiveness).Where(n => n.StartsWith("combined_", StringComparison.Ordinal)),
                n => Assert.True(Poe2StatCalculatorTable100.Sums.ContainsKey(n) || Poe2StatCalculatorTable100.Mores.ContainsKey(n), $"{layout.Name}: {n}"));
    }

    [Fact]
    public void A_weapon_hit_through_the_whole_chain()
    {
        // A 10–20 physical weapon, a skill at 125 % of base attack damage, 5 added physical at 50 % effectiveness,
        // 50 % increased physical, 20 % more damage (decoded 0x142247d40: (10 × 1.25 + 5 × 0.5) × 1.5 × 1.2 = 27).
        var table = new Dictionary<string, int>
        {
            ["has_main_hand_weapon_stats"] = 1, ["main_hand_weapon_minimum_physical_damage"] = 10, ["main_hand_weapon_maximum_physical_damage"] = 20,
            ["attack_minimum_added_physical_damage"] = 5, ["attack_maximum_added_physical_damage"] = 5,
            ["active_skill_base_attack_damage_final_+permyriad"] = 2500, ["active_skill_gem_added_damage_effectiveness_+%_final"] = -50,
            ["physical_damage_+%"] = 50, ["active_skill_damage_+%_final"] = 20,
        };
        var s = new Poe2OffenceStats(n => table.GetValueOrDefault(n));
        Assert.Equal(-50, s["combined_all_added_damage_+%_final"]);
        Assert.Equal(50, s["combined_physical_damage_+%"]);
        Assert.Equal(27, s["main_hand_minimum_physical_damage"]);
        Assert.Equal((int)Math.Round((20 * 1.25 + 5 * 0.5) * 1.5 * 1.2, MidpointRounding.AwayFromZero), s["main_hand_maximum_physical_damage"]);
    }

    [Fact]
    public void Skill_conversion_moves_physical_damage_to_lightning()
    {
        var table = new Dictionary<string, int>
        {
            ["has_main_hand_weapon_stats"] = 1, ["main_hand_weapon_minimum_physical_damage"] = 100, ["main_hand_weapon_maximum_physical_damage"] = 100,
            ["active_skill_base_physical_damage_%_to_convert_to_lightning"] = 60,
        };
        var s = new Poe2OffenceStats(n => table.GetValueOrDefault(n));
        Assert.Equal(6000, s["total_physical_damage_permyriad_lost_to_conversion"]);
        Assert.Equal(6000, s["total_physical_damage_permyriad_as_lightning"]);
        Assert.Equal(40, s["main_hand_minimum_physical_damage"]);
        Assert.Equal(60, s["main_hand_minimum_lightning_damage"]);
    }

    [Fact]
    public void A_players_accuracy_and_crit_from_the_character_ot()
    {
        // Character.ot: accuracy_rating_per_level 6, unarmed_base_critical_strike_chance 500, base_critical_hit_damage_bonus 100.
        var table = new Dictionary<string, int>
        {
            ["level"] = 10, ["dexterity"] = 20, ["accuracy_rating_per_level"] = 6, ["unarmed_base_critical_strike_chance"] = 500,
            ["base_critical_hit_damage_bonus"] = 100, ["critical_strike_chance_+%"] = 50,
        };
        var s = new Poe2OffenceStats(n => table.GetValueOrDefault(n));
        Assert.Equal(6 * 9 + 6 * 20, s["combined_global_accuracy_rating_+"]);
        Assert.Equal(174, s["main_hand_accuracy_rating"]);
        Assert.Equal(750, s["main_hand_critical_strike_chance"]);
        Assert.Equal(100, s["main_hand_critical_hit_damage_bonus"]);
    }

    // 0x1422be230 and 0x14235f600: "Accuracy Rating is Doubled" is a factor 2 of virtual_accuracy_rating_+%_final's
    // product, from accuracy_rating_is_doubled or the Resolute Technique keystone (its own stat, a map's, or the grant
    // "while you do not have Elemental Overload").
    [Theory]
    [InlineData("resolute_technique", 0, 348)]
    [InlineData("map_resolute_technique", 0, 348)]
    [InlineData("accuracy_rating_is_doubled", 0, 348)]
    [InlineData("gain_resolute_technique_while_do_not_have_elemental_overload", 0, 348)]
    [InlineData("gain_resolute_technique_while_do_not_have_elemental_overload", 1, 174)]   // with Elemental Overload: no grant
    [InlineData("resolute_technique", 1, 348)]
    public void Doubled_accuracy_is_one_more_factor_of_the_final_multiplier(string stat, int elementalOverload, int expected)
    {
        var table = new Dictionary<string, int>
        {
            ["level"] = 10, ["dexterity"] = 20, ["accuracy_rating_per_level"] = 6, [stat] = 1,
            ["keystone_elemental_overload"] = elementalOverload,
        };
        var s = new Poe2OffenceStats(n => table.GetValueOrDefault(n));
        Assert.Equal(expected == 348 ? 100 : 0, s["virtual_accuracy_rating_+%_final"]);
        Assert.Equal(expected, s["main_hand_accuracy_rating"]);
    }

    [Fact]
    public void Doubled_accuracy_multiplies_with_the_other_final_modifiers()
    {
        // 2 × (1 − 0.2) = 1.6: +60 % final, not +80 %.
        var table = new Dictionary<string, int> { ["accuracy_rating_is_doubled"] = 1, ["accuracy_rating_+%_final_from_blinded"] = -20 };
        Assert.Equal(60, new Poe2OffenceStats(n => table.GetValueOrDefault(n))["virtual_accuracy_rating_+%_final"]);
    }

    // 0x1423c4810: the attack time scales the base only without monster_base_disable_attack_time_scaling, which the
    // monsters carry (Poe2Monsters.HitOf).
    [Fact]
    public void Monster_base_damage_is_scaled_by_the_attack_time_only_without_the_disable_flag()
    {
        Assert.Equal((10, 14), Poe2OffenceCalc.MonsterBaseDamage(10.26f, 2505, 120, 20, scaleByAttackTime: false));
        Assert.Equal((24, 36), Poe2OffenceCalc.MonsterBaseDamage(10.26f, 2505, 120, 20));
    }

    [Theory]
    [InlineData(1000, 1000, 95, false, 0.961538f)]

    [InlineData(1000, 1000, 95, true, 0.81f)]
    [InlineData(10, 100000, 95, false, 0.05f)]
    [InlineData(0, 0, 95, false, 0.75f)]
    public void Hit_chance(int accuracy, int evasion, int maxEvade, bool againstPlayer, float expected) =>
        Assert.Equal(expected, Poe2OffenceCalc.HitChance(accuracy, evasion, maxEvade, againstPlayer), 5);

    [Theory]
    [InlineData(1000, -90, 0, 1000)]          // at the player
    [InlineData(1000, -90, 400, 1000)]        // 20 cells: no falloff yet
    [InlineData(1000, -90, 70 * 70, 550)]     // 70 cells: 50 % of the way, −45 %
    [InlineData(1000, -90, 200 * 200, 100)]   // past 120 cells: the full −90 %
    [InlineData(1000, 0, 200 * 200, 1000)]
    public void Accuracy_falls_off_with_grid_distance(int accuracy, int scaled, long d2, int expected) =>
        Assert.Equal(expected, Poe2OffenceCalc.AccuracyAtDistance(accuracy, scaled, d2));
}
