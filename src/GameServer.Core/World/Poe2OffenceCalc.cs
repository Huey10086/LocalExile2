namespace GameServer.Core.World;

/// <summary>
/// The client's offence formulas (Steam build 26744644), ported 1:1 from its stat calculators and its hit code and
/// checked against that code run under an emulator (scripts/re/poe2/offence_models.py, offence_calcs.py; the vectors in
/// tests/GameServer.Core.Tests/Data). Agents/docs/poe2-offence-calc.md has every formula with its address.
/// <para>The client works in single precision: an integer stat is converted to float, divided by 100 (or 10000 for a
/// permyriad), floored at 0 (0x1401528b0, a max), multiplied in a fixed order, and rounded by adding ±0.5 and truncating
/// (half away from zero). Every method here keeps that order and precision, so the results match bit for bit.</para>
/// </summary>
public static class Poe2OffenceCalc
{
    /// <summary>max(0, (base + v) / base) in single precision: an increase, a more or an effectiveness.</summary>
    public static float Factor(int v, int @base = 100) => MathF.Max(0f, (float)(@base + v) / @base);

    /// <summary>The calculators' rounding: ±0.5 in single precision, truncated (half away from zero).</summary>
    public static int Round(float x) => x < 0 ? (int)(x - 0.5f) : (int)(x + 0.5f);

    /// <summary>A "_final" combiner (combined_physical_damage_+%_final 0x1422859d0 and the like, Poe2StatCalculatorTable.Mores):
    /// round(100 × Π max(0, (100 + x) / 100) − 100), the factors in the client's order.</summary>
    public static int More(IEnumerable<int> values)
    {
        float p = 100f;
        foreach (int v in values) p *= Factor(v);
        return Round(p - 100f);
    }

    /// <summary>A combiner over named inputs; a permyriad one (combined_attack_all_damage_+permyriad_final 0x142280e50)
    /// starts from 10000 and takes an input named "permyriad" as (10000 + x) / 10000. <paramref name="factor"/> is one
    /// more factor of the product (virtual_accuracy_rating_+%_final's 2 when the accuracy is doubled).</summary>
    public static int More(IEnumerable<(string Name, int Value)> values, bool permyriad, float factor = 1f)
    {
        float one = permyriad ? 10000f : 100f, p = one * factor;

        foreach (var (name, v) in values) p *= name.Contains("permyriad", StringComparison.Ordinal) ? Factor(v, 10000) : Factor(v);
        return Round(p - one);
    }

    // ---- Hit damage ------------------------------------------------------------------------------------------------

    /// <summary>The damage types in the client's order.</summary>
    public static readonly string[] Types = ["physical", "fire", "cold", "lightning", "chaos"];

    /// <summary>One of the 30 hit damage calculators (main_hand_ / off_hand_ / spell_ × minimum / maximum × type,
    /// Poe2OffenceLayouts): the stats it reads, in its order.</summary>
    /// <param name="Type">The calculator's own damage type.</param>
    /// <param name="DealNo">The flag that makes it 0 (deal_no_main_hand_physical_damage ...).</param>
    /// <param name="Lost">total_X_damage_permyriad_lost_to_conversion of its own type: the share kept is 1 − it.</param>
    /// <param name="Conversion">Per other type, total_Y_damage_permyriad_as_X: the share of Y's damage that becomes X.</param>
    /// <param name="Base">The base damages of each type (weapon or spell base), <paramref name="Added"/> the added ones.</param>
    /// <param name="BaseEffectiveness">active_skill_base_attack_damage_final_+permyriad (attacks only): on the base only.</param>
    /// <param name="AddedEffectiveness">combined_all_added_damage_+%_final: on the added damage only.</param>
    /// <param name="Increases">The combined increases, summed; <paramref name="Mores"/> the combined mores, multiplied
    /// in this order (a name with "permyriad" is a permyriad).</param>
    /// <param name="Unscalable">Flat damage added after the rounding.</param>
    public sealed record DamageLayout(string Name, string Calculator, string Type, string DealNo, string Lost,
        IReadOnlyDictionary<string, string> Conversion, string[] Base, string[] Added, string? BaseEffectiveness,
        string AddedEffectiveness, string[] Increases, string[] Mores, string[] Unscalable);

    /// <summary>A hit damage calculator (main_hand_minimum_physical_damage 0x142247d40 and its 29 siblings): the base and
    /// added damage of every type, each × the share of it that is (or becomes) this type; added × the added
    /// effectiveness + base × the base effectiveness; × (1 + Σ increases) × Π mores; rounded; + unscalable; at least 0.</summary>
    /// <param name="supports">The supports' "more" for this type, one more factor before the rounding.</param>
    public static int Damage(DamageLayout l, Func<string, int> stat, double supports = 1)
    {
        if (stat(l.DealNo) != 0) return 0;
        var share = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (type, name) in l.Conversion) share[type] = MathF.Max(0f, (float)stat(name) / 10000f);
        share[l.Type] = MathF.Max(0f, (float)(10000 - stat(l.Lost)) / 10000f);
        float TypedSum(string[] names)
        {
            float acc = 0f;
            bool first = true;
            foreach (var n in names)
            {
                float v = (float)stat(n) * share.GetValueOrDefault(TypeOf(n));
                acc = first ? v : acc + v;
                first = false;
            }
            return acc;
        }
        float @base = TypedSum(l.Base), added = TypedSum(l.Added);
        float baseEff = l.BaseEffectiveness is { } be ? Factor(stat(be), 10000) : 1f;
        float addedEff = Factor(stat(l.AddedEffectiveness));
        float total = added * addedEff + @base * baseEff;
        int increased = 0;
        foreach (var n in l.Increases) increased += stat(n);
        float more = 1f;
        bool any = false;
        foreach (var n in l.Mores)
        {
            float f = n.Contains("permyriad", StringComparison.Ordinal) ? Factor(stat(n), 10000) : Factor(stat(n));
            more = any ? more * f : f;
            any = true;
        }
        total = total * Factor(increased) * more * (float)supports;
        int result = Round(total);
        foreach (var n in l.Unscalable) result += stat(n);
        return Math.Max(0, result);
    }

    static string TypeOf(string stat)
    {
        foreach (var t in Types) if (stat.Contains($"_{t}_damage", StringComparison.Ordinal)) return t;
        return "physical";
    }

    // ---- Conversion ------------------------------------------------------------------------------------------------

    /// <summary>active_skill_unscaled_damage_%_converted_from_X (0x1422265a0): the positive conversions summed.</summary>
    public static int ConversionUnscaled(IEnumerable<int> values) => values.Sum(v => Math.Max(0, v));

    /// <summary>active_skill_X_damage_%_to_convert_to_Y: scaled down so the conversions from X total 100 at most.</summary>
    public static int ConversionScaled(int value, int unscaled) =>
        unscaled <= 100 ? value : Round((float)value * 100f / unscaled);

    /// <summary>X_damage_%_lost_to_{active_skill,non_skill}_conversion (0x142227030): the share converted away (0–100)
    /// less the share gained as X itself.</summary>
    public static int ConversionLost(int unscaled, int gainSame) => Math.Clamp(unscaled, 0, 100) - gainSame;

    /// <summary>total_X_damage_permyriad_lost_to_conversion (0x1422302d0): 10000 + (Ls − 100)(100 − Ln) − Σ skill X→Z
    /// × non-skill Z→X (the skill's conversion first, then the others').</summary>
    public static int TotalLost(int skillLost, int nonSkillLost, IReadOnlyList<int> skillAs, IReadOnlyList<int> nonSkillBack)
    {
        int v = 10000 + (skillLost - 100) * (100 - nonSkillLost);
        for (int i = 0; i < skillAs.Count; i++) v -= skillAs[i] * nonSkillBack[i];
        return v;
    }

    /// <summary>total_X_damage_permyriad_as_Y (0x142231200): skill X→Y × (100 − Ln(Y)) + (100 − Ls(X)) × non-skill X→Y +
    /// Σ over the other types Z of skill X→Z × non-skill Z→Y.</summary>
    public static int TotalAs(int skillXasY, int nonSkillLostY, int skillLostX, int nonSkillXasY, IReadOnlyList<int> skillXasZ,
        IReadOnlyList<int> nonSkillZasY)
    {
        int v = skillXasY * (100 - nonSkillLostY) + (100 - skillLostX) * nonSkillXasY;
        for (int i = 0; i < skillXasZ.Count; i++) v += skillXasZ[i] * nonSkillZasY[i];
        return v;
    }

    // ---- Critical hits ---------------------------------------------------------------------------------------------

    /// <summary>The cap of a critical chance in permyriad without virtual_maximum_critical_strike_chance.</summary>
    public const int MaxCriticalChance = 10000;

    /// <summary>intermediary_main_hand_critical_strike_chance (0x1422eeca0) and spell_critical_strike_chance
    /// (0x1422f01e0), permyriad: (base + the additional chances) × max(0, 1 + inc) × max(0, 1 + more), rounded, at most
    /// the maximum (10000 when 0); 0 when the sum is not positive.</summary>
    public static int CriticalChance(int @base, int additional, int increased, int final, int maximum = 0)
    {
        int total = @base + additional;
        if (total <= 0) return 0;
        int v = Round((float)total * Factor(increased) * Factor(final));
        return Math.Min(v, maximum != 0 ? maximum : MaxCriticalChance);
    }

    /// <summary>main_hand_critical_hit_damage_bonus (0x1422fa580) / spell_critical_hit_damage_bonus (0x1422fa9e0), in
    /// percent: (base_critical_hit_damage_bonus + the local bonus) × max(0, 1 + the bonus +%) × max(0, 1 + the more),
    /// rounded, at least 0. A critical hit deals × (1 + this / 100).</summary>
    public static int CriticalBonus(int @base, int local, int multiplier, int final) =>
        Math.Max(0, Round((float)(@base + local) * Factor(multiplier) * Factor(final)));

    // ---- Accuracy and the chance to hit ----------------------------------------------------------------------------

    /// <summary>main_hand_accuracy_rating (0x1422bf0e0): (the weapon type's flat + the weapon's (or unarmed) accuracy +
    /// combined_global_accuracy_rating_+) × max(0, 1 + inc) × max(0, 1 + more), rounded, at least 0.</summary>
    public static int Accuracy(int weaponTypeFlat, int @base, int globalFlat, int increased, int final)
    {
        float s = (float)weaponTypeFlat + (float)@base + (float)globalFlat;
        return Math.Max(0, Round(Factor(increased) * s * Factor(final)));
    }

    /// <summary>accuracy_+_from_attribute_inherent_bonus (0x1423bc490): 6 accuracy a point of dexterity.</summary>
    public const int AccuracyPerDexterity = 6;

    /// <summary>combined_global_accuracy_rating_+ (0x1422bea40), its unconditional terms: accuracy_rating + per level ×
    /// (level − 1) + accuracy_+_from_attribute_inherent_bonus (+ monster_base_accuracy_rating for a monster).</summary>
    public static int GlobalAccuracyFlat(int accuracyRating, int perLevel, int level, int fromAttributes) =>
        accuracyRating + perLevel * (level - 1) + fromAttributes;

    /// <summary>virtual_accuracy_rating_+%_final_at_max_distance_scaled (0x1422bfcd0): min(0, round((base −
    /// accuracy_range_penalty_+%) × max(0, 1 + distance_scaled_accuracy_rating_penalty_+%))). Character.ot's base: −90.</summary>
    public static int DistanceScaled(int @base, int rangePenalty, int scaledPenalty) =>
        Math.Min(0, Round((float)(@base - rangePenalty) * Factor(scaledPenalty)));

    /// <summary>The distance (grid cells) from which accuracy falls off (0x141e7c675: d² &gt; 400), and its span to the full
    /// penalty (100 cells further).</summary>
    public const float FalloffStartCells = 20f, FalloffSpanCells = 100f;

    /// <summary>The in-game accuracy at a squared grid distance (0x141e7c4c0): as it is within 20 cells; beyond, ×
    /// (1 + scaled × min((√d² − 20) / 100, 1) / 100), floor(x + 0.5) (0x1405258b0), at least 0.</summary>
    public static int AccuracyAtDistance(int accuracy, int scaled, long distanceSquared)
    {
        if (distanceSquared <= 400 || scaled == 0) return accuracy;
        float t = MathF.Min((MathF.Sqrt(distanceSquared) - FalloffStartCells) / FalloffSpanCells, 1f);
        float f = (float)scaled * t * 0.01f + 1f;
        return Math.Max(0, (int)MathF.Floor((float)accuracy * f + 0.5f));
    }

    /// <summary>GameConstants' default maximum chance to evade (maximum_chance_to_evade_% 0x142304a10 reads it, 50 with
    /// maximum_chance_to_evade_is_50%).</summary>
    public const int DefaultMaxEvadeChance = 95;

    /// <summary>The chance to hit, 0–1 (0x1426fe180 against a monster; 0x1426fe260 when the defender is a player or a
    /// player's minion, chosen at 0x141e7c845): 1.25 A / (A + 0.3 E), or 1 − 0.95 E / (E + 4 A) against a player;
    /// between 1 − the defender's maximum evade / 100 and 1 (no upper bound with chance_to_hit_uncapped); 0.75 with
    /// neither accuracy nor evasion.</summary>
    public static float HitChance(int accuracy, int evasion, int maxEvade = DefaultMaxEvadeChance, bool againstPlayer = false, bool uncapped = false)
    {
        if (accuracy == 0 && evasion == 0) return 0.75f;
        float a = (uint)accuracy, e = (uint)evasion;
        float raw = againstPlayer ? 1f - e * 0.95f / (a * 4f + e) : a * 1.25f / (e * 0.3f + a);
        float lo = 1f - Math.Clamp((float)(uint)maxEvade / 100f, 0f, 1f);
        return MathF.Min(MathF.Max(raw, lo), uncapped ? float.PositiveInfinity : 1f);
    }

    /// <summary>The chance after virtual_extra_evasion_rolls n (0x141e7cc1c): c^(n+1) when n &gt; 0, 1 − (1 − c)^(1−n)
    /// when n &lt; 0; at most 1.</summary>
    public static float HitChanceWithRolls(float chance, int extraRolls)
    {
        float c = extraRolls > 0 ? MathF.Pow(chance, extraRolls + 1)
            : extraRolls < 0 ? 1f - MathF.Pow(1f - chance, -extraRolls + 1) : chance;
        return MathF.Min(c, 1f);
    }

    // ---- Armour ----------------------------------------------------------------------------------------------------

    /// <summary>Armour's damage reduction, 0–1 (0x1426fe100): min(max / 100, additional / 100 + A / (|A| + 10 D)) −
    /// penalty / 100; A / (…) is 0 when A + D is 0.</summary>
    public static float ArmourReduction(int armour, int additional, int maximum, int penalty, int damage)
    {
        float r = 0f;
        if (armour + damage != 0) r = (float)armour / (MathF.Abs(armour) + (float)damage * 10f);
        float v = MathF.Min((float)maximum / 100f, (float)additional / 100f + r);
        return v - (float)penalty / 100f;
    }

    // ---- Monsters --------------------------------------------------------------------------------------------------

    /// <summary>A monster's unarmed base damage (virtual_unarmed_base_minimum_physical_damage 0x1423c4810 / _maximum_
    /// 0x1423c4c60), with uses_default_monster_stats: b = trunc(trunc(DefaultMonsterStats Damage (MinionDamage for a
    /// player's summon) × the attack duration / 1000 (1 with monster_base_disable_attack_time_scaling)) ×
    /// monster_base_relative_offensiveness / 100); minimum b − trunc(b × monster_base_damage_range / 100), maximum b +
    /// that; each plus unarmed_base_minimum / maximum_physical_damage.</summary>
    public static (int Min, int Max) MonsterBaseDamage(float levelDamage, int attackMs, int offensiveness, int range,
        bool scaleByAttackTime = true, int flatMin = 0, int flatMax = 0)
    {
        float seconds = scaleByAttackTime ? (float)attackMs / 1000f : 1f;
        int b = (int)(levelDamage * seconds) * offensiveness / 100;
        int spread = (int)((uint)(range * b) / 100u);
        return (flatMin + (b - spread), flatMax + (b + spread));
    }

    // ---- Speed -----------------------------------------------------------------------------------------------------

    /// <summary>main_hand_attack_speed_+% (0x1422c44a0): max(−99, round((100 + inc) × max(0, 1 + final) × max(0, 1 + the
    /// hand's final) − 100)).</summary>
    public static int AttackSpeed(int increased, int final, int handFinal) =>
        Math.Max(-99, Round((float)(100 + increased) * Factor(final) * Factor(handFinal) - 100f));

    /// <summary>base_skill_attack_time_main_hand (0x1422c4db0): the weapon's (or unarmed) attack duration / max(0, 1 +
    /// active_skill_attack_speed_+%_final), rounded; int.MaxValue at −100 % or less.</summary>
    public static int AttackTime(int durationMs, int skillFinal) =>
        skillFinal <= -100 ? int.MaxValue : Round((float)durationMs / Factor(skillFinal));

    /// <summary>cast_speed_+%_for_scaling_and_display (0x1422c8160): max(−99, round((100 + inc) × max(0, 1 + final) − 100)).</summary>
    public static int CastSpeed(int increased, int final) => Math.Max(-99, Round((float)(100 + increased) * Factor(final) - 100f));

    /// <summary>spell_cast_time_ms (0x142307f50): round(base / max(0, 1 + speed)) + total_cast_time_+_ms.</summary>
    public static int CastTime(int baseMs, int speed, int addedMs) => Round((float)baseMs / Factor(speed)) + addedMs;
}
