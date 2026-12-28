using GameServer.Core.Protocol;

namespace GameServer.Core.World;

/// <summary>
/// The client's offence stats computed from a table of base stats, as its stat calculators compute them
/// (Agents/docs/poe2-offence-calc.md): the sums and "_final" combiners of <see cref="Poe2StatCalculatorTable"/>, the 30
/// hit damage calculators of <see cref="Poe2OffenceLayouts"/>, and the hand-ported ones below (<see cref="Poe2OffenceCalc"/>:
/// conversion, the weapon or unarmed base, critical chance and bonus, accuracy, attack and cast speed). Any other stat is
/// its base value. Each value is worked out once per instance. The tables are the client build's: 1.0 has its own
/// (<see cref="Poe2StatCalculatorTable100"/>, <see cref="Poe2OffenceLayouts100"/>: a hit's damage is there the scaled damage
/// plus the unscalable one). The inputs that need a condition are 1.0's only (<see cref="Poe2OffenceConditions100"/>).
/// </summary>
public sealed class Poe2OffenceStats(Func<string, int> baseStat, bool? build100 = null)
{
    private readonly bool _is100 = build100 ?? Poe2Build.Is100;

    private IReadOnlyDictionary<string, Poe2OffenceCalc.DamageLayout> Layouts => _is100 ? Poe2OffenceLayouts100.ByName : Poe2OffenceLayouts.ByName;
    private IReadOnlyDictionary<string, (string Stat, int Weight)[]> Sums => _is100 ? Poe2StatCalculatorTable100.Sums : Poe2StatCalculatorTable.Sums;
    private IReadOnlyDictionary<string, (string Stat, int Offset)[]> PerLevel => _is100 ? Poe2StatCalculatorTable100.PerLevel : Poe2StatCalculatorTable.PerLevel;
    private IReadOnlyDictionary<string, string[]> Mores => _is100 ? Poe2StatCalculatorTable100.Mores : Poe2StatCalculatorTable.Mores;
    private IReadOnlySet<string> PermyriadMores => _is100 ? Poe2StatCalculatorTable100.PermyriadMores : Poe2StatCalculatorTable.PermyriadMores;

    private readonly Dictionary<string, int> _memo = new(StringComparer.Ordinal);
    private readonly HashSet<string> _busy = new(StringComparer.Ordinal);

    /// <summary>A stat's value: computed when the client computes it, else its base value.</summary>
    public int this[string name] => Get(name);

    /// <summary>A stat's base value (the table's), never computed.</summary>
    public int Base(string name) => baseStat(name);

    /// <summary>One calculator on its own, its inputs taken as they are in <paramref name="table"/> (as the client's
    /// calculator reads the stored values of its inputs): what the emulator's vectors test.</summary>
    public static int Single(string name, Func<string, int> table, bool? build100 = null)
    {
        var s = new Poe2OffenceStats(table, build100) { _only = name };
        return s.Get(name);
    }

    private string? _only;

    /// <summary>Whether a stat was asked for in its own calculation: its value then hangs on what was asked first, and the table serves
    /// nobody else (<see cref="SharedOffencePoe2"/>).</summary>
    internal bool Cyclic { get; private set; }

    // All that is worked out in this table against one of its own (KeptCheck).
    internal void CheckKept()
    {
        var fresh = new Poe2OffenceStats(baseStat, _is100);
        Protocol.Instance.KeptCheck.Same("offence", _memo, _memo.Keys.ToList().ToDictionary(name => name, fresh.Get, StringComparer.Ordinal));
    }

    private Dictionary<(int Chance, int Bonus, int ExcessBase), Poe2OffenceStats>? _criticals;

    /// <summary>The same table with more critical chance, critical damage bonus and base chance of attacks; one for each such triple.</summary>
    internal Poe2OffenceStats WithCriticals(int chance, int bonus, int excessBase)
    {
        if (chance == 0 && bonus == 0 && excessBase == 0) return this;
        if ((_criticals ??= []).TryGetValue((chance, bonus, excessBase), out var kept) && !kept.Cyclic)
        {
            if (Protocol.Instance.KeptCheck.Now) kept.CheckKept();
            return kept;
        }
        return _criticals[(chance, bonus, excessBase)] = new(n => baseStat(n) + n switch
        {
            "critical_strike_chance_+%" => chance, "base_critical_strike_multiplier_+" => bonus,
            "attack_additional_critical_strike_chance_permyriad" => excessBase, _ => 0,
        }, _is100);
    }

    public int Get(string name)
    {
        if (_only is { } only && name != only) return baseStat(name);
        if (_memo.TryGetValue(name, out int v)) return v;
        if (!_busy.Add(name)) { Cyclic = true; return baseStat(name); }   // a cycle: the client's order would read the stored value
        try { v = Compute(name); }
        finally { _busy.Remove(name); }
        _memo[name] = v;
        return v;
    }

    /// <summary>The hit damage range of one type for a hand ("main_hand", "off_hand") or "spell".</summary>
    public (int Min, int Max) Damage(string hand, string type) => (Get($"{hand}_minimum_{type}_damage"), Get($"{hand}_maximum_{type}_damage"));

    /// <summary>The same with the supports' "more" for the type in it, before the rounding; the unscalable damage stays as it is.</summary>
    public (int Min, int Max) Damage(string hand, string type, double supports)
    {
        if (supports <= 0) return (0, 0);
        int Of(string end)
        {
            string whole = $"{hand}_{end}_{type}_damage", scaled = _is100 ? $"{hand}_{end}_{type}_scaled_damage" : whole;
            return Get(whole) - Get(scaled) + Poe2OffenceCalc.Damage(Layouts[scaled], Get, supports);
        }
        return (Of("minimum"), Of("maximum"));
    }

    // 0x142740818, 0x142741ef6: asked for skill_is_herald_skill, in the base with the other additional chances.
    private int HeraldCritical => _is100 && Get("skill_is_herald_skill") != 0 ? Get("additional_critical_strike_chance_permyriad_with_herald_skills") : 0;

    private int Compute(string name)
    {
        if (Layouts.TryGetValue(name, out var layout)) return Poe2OffenceCalc.Damage(layout, Get);
        // The attack speed is in the skill's own already (InstanceSessionPoe2.AddRageSpeed).
        if (name != "attack_speed_+%_from_rage" && Protocol.Instance.RagePoe2.FromRage(name, Get) is int raging) return raging;
        if (Custom(name) is int custom) return custom;
        if (Sum(name) is int sum) return sum;
        if (Mores.TryGetValue(name, out var mores) || _is100 && Poe2OffenceConditions100.Mores.TryGetValue(name, out mores))
            return Poe2OffenceCalc.More(mores.Select(m => (m, Counted(name, m))).Concat(Conditional(name)), PermyriadMores.Contains(name));
        return baseStat(name);
    }

    // A sum calculator of the table: its weighted inputs and per-level inputs; null when it has none.
    private int? Sum(string name)
    {
        if (!Sums.TryGetValue(name, out var terms) && !(_is100 && Poe2OffenceConditions100.Sums.TryGetValue(name, out terms))) return null;
        if (_is100 && Poe2OffenceConditions100.Multiplied.Contains(name))
            return Poe2OffenceCalc.More(terms.Select(t => (t.Stat, Counted(name, t.Stat))).Concat(Conditional(name)), permyriad: false);
        int sum = 0;
        foreach (var (_, value) in Conditional(name)) sum += value;
        foreach (var (stat, weight) in terms) sum += weight * Counted(name, stat);
        if (PerLevel.TryGetValue(name, out var perLevel))
        {
            int level = Get("level");
            foreach (var (stat, offset) in perLevel) sum += Get(stat) * (level + offset);
        }
        return sum;
    }

    // Read in 0x142660b20 by hand: the generator leaves this calculator out. Not here: unarmed, Lunaris, imbuements, "revived recently".
    private static readonly (string Stat, Poe2OffenceConditions100.When[] When)[] GainedAsCold =
    [
        .. new[]
        {
            ("with_attacks", "skill_is_attack"), ("with_strike_skills", "skill_is_strike_skill"), ("with_spells", "casting_spell"),
            ("while_on_ground_ice_chill", "is_on_ground_ice_chill"), ("if_youve_reverted_recently", "have_reverted_recently"),
            ("while_shapeshifted", "is_shapeshifted"), ("with_empowered_attacks", "is_empowered_attack"), ("while_missing_ward", "missing_ward"),
            ("while_totem_active", "number_of_active_totems"), ("with_skills_that_have_consumed_frenzy_charges", "skill_has_consumed_frenzy_charge"),
        }.Select(r => ($"non_skill_base_all_damage_%_to_gain_as_cold_{r.Item1}", new[] { new Poe2OffenceConditions100.When(r.Item2, Poe2OffenceConditions100.Need.Flag) })),
    ];

    private static (string Stat, Poe2OffenceConditions100.When[] When)[]? RulesOf(string name) =>
        name == "non_skill_all_damage_%_to_gain_as_cold" ? GainedAsCold : Poe2OffenceConditions100.Rules.GetValueOrDefault(name);

    // An input of a calculator, 0 while something holds that turns it off ("if you have not been hit recently").
    private int Counted(string name, string stat)
    {
        int value = Get(stat);
        if (value == 0 || !_is100) return value;
        if (Poe2OffenceConditions100.Unless.TryGetValue((name, stat), out var states) && states.Any(s => Get(s) != 0)) return 0;
        return Poe2OffenceConditions100.WhileEqual.TryGetValue((name, stat), out var pairs) && pairs.Any(p => Get(p.A) != Get(p.B)) ? 0 : value;
    }

    // The inputs of a calculator that count only under a condition (a projectile's increases, those for each charge), with what
    // they come to now. The conditions are read first: one that is not met does not work out its input.
    // Several rules of one input that hold are one value: added, also where the calculator multiplies its inputs, or the one of them.
    private IEnumerable<(string Name, int Value)> Conditional(string name) => !_is100 || RulesOf(name) is null ? [] : Met(name).GroupBy(m => m.Name)
        .Select(g => (g.Key, Poe2OffenceConditions100.Once.Contains((name, g.Key)) ? g.Max(m => m.Value) : g.Sum(m => m.Value)));

    private IEnumerable<(string Name, int Value)> Met(string name)
    {
        if (!_is100 || RulesOf(name) is not { } rules) yield break;
        foreach (var (stat, when) in rules)
        {
            bool met = true;
            foreach (var need in when)
            {
                int k = Get(need.Stat);
                met = need.How switch
                {
                    Poe2OffenceConditions100.Need.Flag => k != 0,
                    Poe2OffenceConditions100.Need.Least => k >= need.Values[0],
                    Poe2OffenceConditions100.Need.In => Array.IndexOf(need.Values, k) >= 0,
                    _ => k > 0,
                };
                if (!met) break;
            }
            if (!met || Counted(name, stat) is not (not 0 and var own)) continue;
            double value = own;
            foreach (var need in when)
            {
                int k = Get(need.Stat);
                value = need.How switch
                {
                    Poe2OffenceConditions100.Need.Per => value * (k / need.Values[0]),
                    Poe2OffenceConditions100.Need.Share => value * k / need.Values[0],
                    Poe2OffenceConditions100.Need.Upto => Math.Min(need.Values[1], value * (k / need.Values[0])),
                    Poe2OffenceConditions100.Need.Part => Math.Round(value * k / 100, MidpointRounding.AwayFromZero),
                    Poe2OffenceConditions100.Need.Over => own > 0 ? k / own : 0,
                    _ => value,
                };
            }
            yield return (stat, (int)value);
        }
    }

    private static readonly string[] Types = Poe2OffenceCalc.Types;

    // The calculators made for each damage type (conversion, a weapon's base), by the stat they give. Their names are put
    // together once: a hit asks for hundreds of stats, and matching each against all of them took most of its time.
    private static readonly Dictionary<string, Func<Poe2OffenceStats, int>> Typed = MakeTyped();

    private static Dictionary<string, Func<Poe2OffenceStats, int>> MakeTyped()
    {
        var made = new Dictionary<string, Func<Poe2OffenceStats, int>>(StringComparer.Ordinal);
        // ---- conversion (0x1422265a0 … 0x142231200) -------------------------------------------------------------
        foreach (string x in Types)
        {
            string lostToSkill = $"{x}_damage_%_lost_to_active_skill_conversion", lostToOther = $"{x}_damage_%_lost_to_non_skill_conversion";
            string[] others = [.. Types.Where(t => t != x)];
            string[] skillAs = [.. others.Select(z => $"active_skill_{x}_damage_%_as_{z}")], otherAs = [.. others.Select(z => $"non_skill_{z}_damage_%_as_{x}")];
            made.Add($"total_{x}_damage_permyriad_lost_to_conversion", s =>
                Poe2OffenceCalc.TotalLost(s.Get(lostToSkill), s.Get(lostToOther), s.All(skillAs), s.All(otherAs)));
            foreach (string y in others)
            {
                string[] rest = [.. others.Where(z => z != y)];
                string skill = $"active_skill_{x}_damage_%_as_{y}", yLost = $"{y}_damage_%_lost_to_non_skill_conversion", other = $"non_skill_{x}_damage_%_as_{y}";
                string[] skillRest = [.. rest.Select(z => $"active_skill_{x}_damage_%_as_{z}")], otherRest = [.. rest.Select(z => $"non_skill_{z}_damage_%_as_{y}")];
                made.Add($"total_{x}_damage_permyriad_as_{y}", s =>
                    Poe2OffenceCalc.TotalAs(s.Get(skill), s.Get(yLost), s.Get(lostToSkill), s.Get(other), s.All(skillRest), s.All(otherRest)));
                foreach (string stage in new[] { "active_skill", "non_skill" })
                {
                    string convert = $"{stage}_{x}_damage_%_to_convert_to_{y}", gain = $"{stage}_{x}_damage_%_to_gain_as_{y}";
                    string input = ConvertInput(stage, x, y), unscaled = $"{stage}_unscaled_damage_%_converted_from_{x}";
                    string sum = $"{stage}_{x}_damage_%_as_{y}";
                    made.Add(sum, s => s.Get(convert) + s.Counted(sum, gain));
                    made.Add(convert, s => Poe2OffenceCalc.ConversionScaled(s.Get(input), s.Get(unscaled)));
                }
                // 0x1422252d0 …: the inputs summed (the table's sum when it has one), at least 0.
                string own = $"non_skill_unscaled_{x}_damage_%_to_convert_to_{y}", plain = $"non_skill_base_{x}_damage_%_to_convert_to_{y}";
                string? elemental = x is "fire" or "cold" or "lightning" ? $"non_skill_base_elemental_damage_%_to_convert_to_{y}" : null;
                made.Add(own, s => Math.Max(0, s.Sum(own) ?? s.Get(plain) + (elemental is null ? 0 : s.Get(elemental))));
            }
            string[] skillInputs = [.. others.Select(y => ConvertInput("active_skill", x, y))];
            string[] otherInputs = [.. others.Select(y => $"non_skill_unscaled_{x}_damage_%_to_convert_to_{y}")];
            string skillFrom = $"active_skill_unscaled_damage_%_converted_from_{x}", otherFrom = $"non_skill_unscaled_damage_%_converted_from_{x}";
            string skillOwn = $"active_skill_{x}_damage_%_to_gain_as_{x}", otherOwn = $"non_skill_{x}_damage_%_to_gain_as_{x}";
            made.Add(skillFrom, s => Poe2OffenceCalc.ConversionUnscaled(s.All(skillInputs)));
            made.Add(otherFrom, s => s.All(otherInputs).Sum());
            made.Add(lostToSkill, s => Poe2OffenceCalc.ConversionLost(s.Get(skillFrom), s.Counted(lostToSkill, skillOwn)));
            made.Add(lostToOther, s => Poe2OffenceCalc.ConversionLost(s.Get(otherFrom), s.Counted(lostToOther, otherOwn)));
        }
        // ---- the weapon or unarmed base (0x142259a00 …, 0x1422eeb20) --------------------------------------------
        foreach (string hand in new[] { "main_hand", "off_hand" })
            foreach (string m in new[] { "minimum", "maximum" })
                foreach (string t in Types)
                {
                    string armed = $"has_{hand}_weapon_stats", weapon = $"{hand}_weapon_{m}_{t}_damage";
                    string? fromDexterity = t == "physical" ? $"{hand}_base_physical_damage_from_%_dex" : null, unarmed = t == "physical" ? $"virtual_unarmed_base_{m}_physical_damage" : null;
                    made.Add($"{hand}_total_{m}_base_{t}_damage", s => s.Get(armed) != 0
                        ? s.Get(weapon) + (fromDexterity is not null && s.Get(fromDexterity) is int pct and not 0 ? Poe2OffenceCalc.Round((float)pct * s.Get("dexterity") / 100f) : 0)
                        : unarmed is null ? 0 : s.Get(unarmed));
                }
        return made;
    }

    private static readonly (string As, int Type)[] BareHandsAs = [("two_handed_mace", 10), ("quarterstaff", 16), ("crossbow", 18), ("nothing", 23)];

    private int[] All(string[] names) => Array.ConvertAll(names, Get);

    private int? Custom(string name)
    {
        if (Typed.TryGetValue(name, out var typed)) return typed(this);
        switch (name)
        {
            // States that the client works out from the hands or from the action in progress (main_hand_base_weapon_type in 0x1427cae30,
            // skill_uses_main_hand and _off_hand in 0x142642b10); here the session puts them among the stats.
            case "main_hand_weapon_type" or "attack_is_dual_wielding" or "interum_has_consumed_enough_heat" or "is_empowered_attack"
                when baseStat(name) is var state and not 0:
                return state;
            // 0x1427cae30: what a skill or an item makes of bare hands. Which of two counts first is not known: nothing has two.
            case "main_hand_weapon_type" when _is100 && Get("has_main_hand_weapon") == 0
                    && BareHandsAs.FirstOrDefault(r => Get($"replace_main_hand_unarmed_attack_stats_with_{r.As}_type") != 0) is { Type: not 0 } bare:
                return bare.Type;
            case "main_hand_base_crit_chance_from_weapon":
                return Get("has_main_hand_weapon_stats") != 0 ? Get("main_hand_weapon_critical_strike_chance") : Get("unarmed_base_critical_strike_chance");
            case "intermediary_main_hand_critical_strike_chance":
                if (Get("attack_crit_chance_override_%") is int o and not 0) return o * 100;
                return Poe2OffenceCalc.CriticalChance(Get("main_hand_base_crit_chance_from_weapon"),
                    Get("additional_base_critical_strike_chance") + Get("attack_additional_critical_strike_chance_permyriad") + HeraldCritical,
                    Get("combined_main_hand_crit_chance_+%"), Get("combined_main_hand_crit_chance_+%_final"), Get("virtual_maximum_critical_strike_chance"));
            case "main_hand_critical_strike_chance":
                return Get("override_main_hand_critical_strike_chance_%_from_critical_link") is int c and not 0 ? c : Get("intermediary_main_hand_critical_strike_chance");
            case "spell_critical_strike_chance":
                return Poe2OffenceCalc.CriticalChance(Get("base_spell_critical_strike_chance"),
                    Get("additional_base_critical_strike_chance") + Get("spell_additional_critical_strike_chance_permyriad") + HeraldCritical
                        + (Get("skill_is_fire_skill") != 0 ? Get("fire_spell_additional_critical_strike_chance_permyriad") : 0),   // 0x142742045
                    Get("virtual_spell_critical_strike_chance_+%") + Get("combined_critical_strike_chance_+%"),
                    Get("combined_critical_strike_chance_+%_final"), Get("virtual_maximum_critical_strike_chance"));
            case "virtual_no_critical_strike_multiplier" when Get("no_critical_strike_multiplier") != 0:   // 0x14274c6a0
                return 1;
            case "main_hand_critical_hit_damage_bonus":
                if (Get("virtual_no_critical_strike_multiplier") != 0 || Get("main_hand_no_critical_strike_multiplier") != 0) return 0;
                if (Get("critical_strike_multiplier_is_250") != 0) return 250;
                return Poe2OffenceCalc.CriticalBonus(Get("base_critical_hit_damage_bonus"), Get("main_hand_local_critical_strike_multiplier_+"),
                    Get("main_hand_critical_strike_multiplier_+"), Get("combined_critical_strike_multiplier_+%_final"));
            case "spell_critical_hit_damage_bonus":
                if (Get("virtual_no_critical_strike_multiplier") != 0 || Get("critical_strikes_from_spells_have_no_multiplier") != 0) return 0;
                if (Get("critical_strike_multiplier_is_250") != 0) return 250;
                return Poe2OffenceCalc.CriticalBonus(Get("base_critical_hit_damage_bonus"), 0, Get("spell_critical_strike_multiplier_+"),
                    Get("combined_critical_strike_multiplier_+%_final"));
            case "main_hand_accuracy_rating":
                if (Get("main_hand_accuracy_override_from_minion_parent") is int a and not 0) return a;
                return Poe2OffenceCalc.Accuracy(0,
                    Get("has_main_hand_weapon_stats") != 0 ? Get("main_hand_weapon_accuracy_rating") : Get("unarmed_base_accuracy_rating"),
                    Get("combined_global_accuracy_rating_+"), Get("virtual_main_hand_accuracy_rating_+%"), Get("virtual_accuracy_rating_+%_final"));
            case "virtual_keystone_resolute_technique":
                // 0x14235f600: the keystone, a map's, or the "while you do not have Elemental Overload" grant.
                return Get("resolute_technique") != 0 || Get("map_resolute_technique") != 0
                    || (Get("keystone_elemental_overload") == 0 && Get("gain_resolute_technique_while_do_not_have_elemental_overload") != 0) ? 1 : 0;
            case "virtual_accuracy_rating_+%_final"
                when (Get("accuracy_rating_is_doubled") != 0 || Get("virtual_keystone_resolute_technique") != 0)
                    && Mores.TryGetValue(name, out var accuracyMores):
                // 0x1422be230: "Accuracy Rating is Doubled" is a factor 2 of the product (edi at 0x1422be3ed), the
                // other mores as the table has them, rounded once.
                return Poe2OffenceCalc.More(accuracyMores.Select(m => (m, Get(m))), permyriad: false, factor: 2f);
            case "virtual_accuracy_rating_+%_final_at_max_distance_scaled":

                return Poe2OffenceCalc.DistanceScaled(Get("accuracy_rating_+%_final_at_max_distance_scaled"), Get("accuracy_range_penalty_+%"),
                    Get("distance_scaled_accuracy_rating_penalty_+%"));
            case "main_hand_attack_speed_+%":
                if (Get("attack_speed_cannot_be_modified") != 0) return 0;
                return Poe2OffenceCalc.AttackSpeed(Get("combined_main_hand_attack_speed_+%"), Get("combined_attack_speed_+%_final"),
                    Get("main_hand_attack_speed_+%_final"));
            case "base_skill_attack_time_main_hand":
                return Poe2OffenceCalc.AttackTime(Get("has_main_hand_weapon_stats") != 0 ? Get("main_hand_base_weapon_attack_duration_ms") : Get("unarmed_base_attack_duration_ms"),
                    Get("active_skill_attack_speed_+%_final"));
            case "cast_speed_+%_for_scaling_and_display":
                return Poe2OffenceCalc.CastSpeed(Get("combined_cast_speed_+%"), Get("combined_cast_speed_+%_final"));
            case "spell_cast_time_ms":
                if (Get("spell_cast_time_cannot_be_modified") != 0) return Get("virtual_base_spell_cast_time_ms");
                return Poe2OffenceCalc.CastTime(Get("virtual_base_spell_cast_time_ms"), Get("cast_speed_+%_for_scaling_and_display"), Get("total_cast_time_+_ms"));
            case "virtual_ignite_faster_burn_%" when _is100:
                // 0x1427b01a0 (1.0; a sum before): rounded before the 100 is taken off.
                return Poe2OffenceCalc.Round(100f * Poe2OffenceCalc.Factor(Get("faster_burn_%") + Get("damaging_ailments_deal_damage_+%_faster"))
                    * Poe2OffenceCalc.Factor(Get("active_skill_faster_burn_%_final"))) - 100;
            case "virtual_base_spell_cast_time_ms":
                // 0x14236a000: the override when set, else base_spell_cast_time_ms.
                return Get("base_spell_cast_time_ms_override") is int ov and not 0 ? ov : Get("base_spell_cast_time_ms");
        }
        return null;
    }

    // The input of a conversion: the active skill's physical one is a virtual (it adds the skill's), the others' plain.
    private static string ConvertInput(string stage, string x, string y) => stage == "active_skill"
        ? x == "physical" ? $"virtual_active_skill_base_physical_damage_%_to_convert_to_{y}" : $"active_skill_base_{x}_damage_%_to_convert_to_{y}"
        : $"non_skill_unscaled_{x}_damage_%_to_convert_to_{y}";
}
