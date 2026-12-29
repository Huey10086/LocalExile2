using System.Runtime.CompilerServices;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>A set of damage types, for the supports' "more damage of a type" stats.</summary>
[Flags]
public enum DamageTypeSet
{
    None = 0, Physical = 1, Fire = 2, Cold = 4, Lightning = 8, Chaos = 16,
    Elemental = Fire | Cold | Lightning, All = Physical | Elemental | Chaos,
}

/// <summary>What a "more damage" stat is limited to, from its name: a kind of skill (attack, spell, melee, projectile,
/// area) and hits or damage over time. A support's scope applies when the supported skill has all of its kinds.</summary>
[Flags]
public enum HitScopePoe2 { Any = 0, Attack = 1, Spell = 2, Melee = 4, Projectile = 8, Area = 16, Hit = 32, DamageOverTime = 64 }

/// <summary>The conditions a hit meets, some of them in part (<see cref="Times"/>: 0.5 halfway between two distances) or more
/// than once (each ailment on the target); without an entry once.</summary>
public sealed class HitConditionsPoe2 : HashSet<string>
{
    public Dictionary<string, double> Times { get; } = [];

    public void Add(string condition, double times)
    {
        if (times <= 0) return;
        Add(condition);
        Times[condition] = times;
    }
}

/// <summary>The flag of a damage type.</summary>
public static class DamageTypeSets
{
    public static DamageTypeSet Flag(DamageType t) => t switch
    {
        DamageType.Physical => DamageTypeSet.Physical, DamageType.Fire => DamageTypeSet.Fire, DamageType.Cold => DamageTypeSet.Cold,
        DamageType.Lightning => DamageTypeSet.Lightning, _ => DamageTypeSet.Chaos,
    };
}

/// <summary>The ailments the supports change (PoE2's: World.Ailment is PoE1's damage over time).</summary>
public enum AilmentPoe2 { Ignite, Shock, Freeze, Chill, Bleed, Poison, Electrocute }

/// <summary>Damage split by type (<see cref="DamageType"/> order).</summary>
public readonly record struct DamagePoe2(double Physical, double Fire, double Cold, double Lightning, double Chaos)
{
    public double Total => Physical + Fire + Cold + Lightning + Chaos;

    public double this[DamageType t] => t switch
    {
        DamageType.Physical => Physical, DamageType.Fire => Fire, DamageType.Cold => Cold, DamageType.Lightning => Lightning, _ => Chaos,
    };

    public static DamagePoe2 operator +(DamagePoe2 a, DamagePoe2 b) => From(t => a[t] + b[t]);

    public static DamagePoe2 Of(DamageType t, double value) => From(type => type == t ? value : 0);

    public static DamagePoe2 From(Func<DamageType, double> value) =>
        new(value(DamageType.Physical), value(DamageType.Fire), value(DamageType.Cold), value(DamageType.Lightning), value(DamageType.Chaos));

    public static readonly DamageType[] Types = [DamageType.Physical, DamageType.Fire, DamageType.Cold, DamageType.Lightning, DamageType.Chaos];
}

/// <summary>A support's "more" or "less" damage: <paramref name="Percent"/> (−35 less) on the damage of <paramref
/// name="Types"/> of skills in <paramref name="Scope"/>; with a <paramref name="Condition"/> only when the hit meets it
/// (<see cref="SupportsPoe2.Conditions"/>, or the stat's own name for the conditions the server does not know).
/// <paramref name="PerPierced"/>: once for each enemy the projectile has pierced (Pierce III), added up into one factor, as
/// the client's calculators count a <c>_final_per_</c> stat (1.0.0, ignite_duration_+%_final_per_shotgun_pellet_hit ×
/// damage_batch_hit_count: 0x1427849b5).</summary>
public sealed record DamageMore(int Percent, DamageTypeSet Types = DamageTypeSet.All, HitScopePoe2 Scope = HitScopePoe2.Any, string? Condition = null,
    bool PerPierced = false);

/// <summary>
/// The combined effect of the supports socketed in a skill gem (PORTING-POE2.md, wave 46 follow-up), as the server applies it.
/// Built by <see cref="SupportsPoe2.Modifiers"/> from the supports' stats (supports.json) or, without them, from gems.json's
/// <see cref="Poe2Gems.Support"/> values. Increases add up, "more" multiply (PoE's rules); percents are whole numbers.
/// The skills' code reads what it needs: the damage of a hit (<see cref="Apply"/>), the action time, the area, the
/// projectiles, the duration, the cooldown, the ailments, culling, leech, the minions.
/// </summary>
public sealed class SkillModifiers
{
    /// <summary>The same values as an object of its own: whoever adds something to a skill's modifiers (InstanceSessionPoe2.GemModifiers
    /// hands out the kept ones) adds it to a copy.</summary>
    internal SkillModifiers Copy()
    {
        var own = (SkillModifiers)MemberwiseClone();
        own.Applied = new(Applied);
        own.Refused = new(Refused);
        own.SkillTypes = new(SkillTypes);
        own.More = new(More);
        own.Conversion = new(Conversion);
        own.Gain = new(Gain);
        own.AilmentChance = new(AilmentChance);
        own.AilmentChanceMore = new(AilmentChanceMore);
        own.AilmentEffectIncrease = new(AilmentEffectIncrease);
        own.AilmentEffectMore = new(AilmentEffectMore);
        own.AilmentDurationIncrease = new(AilmentDurationIncrease);
        own.AilmentDurationMore = new(AilmentDurationMore);
        own.AilmentFaster = new(AilmentFaster);
        own.NeverInflicts = new(NeverInflicts);
        own.Unapplied = new(Unapplied);
        own.Stats = new(Stats);
        own.PlayerStats = new(PlayerStats);
        return own;
    }

    /// <summary>The supports applied, and the ones refused as incompatible (their rows).</summary>
    public List<int> Applied { get; private set; } = [];
    public List<int> Refused { get; private set; } = [];

    /// <summary>The skill's types (ActiveSkillTypes and the supports' added ones); empty when not known.</summary>
    public HashSet<string> SkillTypes { get; private set; } = [];

    // Cost: the GEPL CostMultipliers (percent) times the supports' cost finals.
    public double CostMultiplier { get; set; } = 1;
    /// <summary>The two parts of the supports' share of <see cref="CostMultiplier"/>, which the client applies one after the
    /// other (<see cref="BaseCost"/>): the GEPL CostMultipliers, and the supports' cost finals.</summary>
    public double SupportCostMultiplier { get; set; } = 1;
    public double SupportCostFinal { get; set; } = 1;

    /// <summary>Integrated Efficiency's increased damage for the gem's red supports (percent).</summary>
    public int ConnectedDamage { get; set; }
    /// <summary>base_mana_cost_efficiency_+%, the supports' and the player's added up ("Efficiency modifiers act as divisors to
    /// the stat they modify"): of a mana cost only.</summary>
    public int ManaCostEfficiency { get; set; }
    /// <summary>The player's cost_+% and mana_cost_+%, one sum, and Eldritch Battery's doubled mana cost.</summary>
    public int ManaCostIncrease { get; set; }
    public bool DoubledManaCost { get; set; }
    /// <summary>The player's own "more" of the mana cost in percent (0x142765e65), in one factor with the supports'.</summary>
    public int PlayerManaCostFinal { get; set; }
    /// <summary>The percent of the mana cost paid in life instead (Lifetap), and gained as an energy shield cost (Derange).</summary>
    public int LifeInsteadOfMana { get; set; }
    public int EnergyShieldOfMana { get; set; }

    /// <summary>Runic Ward as a cost: the percent of the life and mana cost it costs besides, what is added to the base, and the
    /// percent of the maximum added to it.</summary>
    public int WardOfCost { get; set; }
    public int WardCostAdded { get; set; }
    public int WardCostOfMaximum { get; set; }
    public int WardCostEfficiency { get; set; }
    public int MaximumWard { get; set; }
    public bool BaseLifeOfMana { get; set; }
    /// <summary>The player's cost_+% and combined_cost_efficiency_+%, for the costs other than mana.</summary>
    public int CostIncrease { get; set; }
    public int CostEfficiency { get; set; }

    /// <summary>What a use costs in Runic Ward, as the client counts it: total_base_ward_cost (0x1427d0b80: the base, what is added
    /// and the share of the maximum, cut, × the supports' multiplier, cut), then ward_cost (0x1427d38d0: + the share of the life and
    /// mana base costs, to the nearest; the increases and the supports' cost final, each cut; the efficiencies' sum as divisor).</summary>
    public int WardCost(int baseWard, int baseMana)
    {
        long multiplier = (long)Math.Round(SupportCostMultiplier * 10000);
        long total = (baseWard + WardCostAdded + (long)MaximumWard * WardCostOfMaximum / 100) * multiplier / 10000;
        long mana = WithAdded(baseMana) * multiplier / 10000, life = BaseLifeOfMana ? baseMana * multiplier / 10000 : 0;
        total += (long)Math.Round((mana + life) * WardOfCost / 100.0, MidpointRounding.AwayFromZero);
        total += total * CostIncrease / 100;
        total += total * (int)Math.Round((SupportCostFinal - 1) * 100) / 100;
        return Poe2PassiveStats.WithIncrease((int)Math.Max(0, total), 0, CostEfficiency + WardCostEfficiency);
    }

    /// <summary>The ward a slam spends to be Runically Boosted: support_slam_spend_X_ward_to_become_runic_boosted (0x1427d41d0), the share
    /// of its total base mana and life cost, to the nearest.</summary>
    public int RunicBoostCost(int baseMana)
    {
        long multiplier = (long)Math.Round(SupportCostMultiplier * 10000);
        long cost = WithAdded(baseMana) * multiplier / 10000 + (BaseLifeOfMana ? baseMana * multiplier / 10000 : 0);
        return (int)Math.Round(cost * Stat("support_slam_spend_%_supported_skill_cost_as_ward_for_runic_boost") / 100.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>What the player's stats add to the base mana cost of a skill that has one (Archmage), before the multipliers.</summary>
    public int CostAdded { get; set; }

    // Damage.
    public List<DamageMore> More { get; private set; } = [];
    public Dictionary<(DamageType From, DamageType To), int> Conversion { get; private set; } = [];
    /// <summary>Gained as extra damage: from a type (null: all the damage) to a type, in percent.</summary>
    public Dictionary<(DamageType? From, DamageType To), int> Gain { get; private set; } = [];
    /// <summary><see cref="Gain"/> and <see cref="Conversion"/> as the client's calculators read them, with the player's own.</summary>
    public IEnumerable<(string Stat, int Value)> CalculatorStats =>
        Gain.Select(g => ($"non_skill_base_{g.Key.From?.ToString().ToLowerInvariant() ?? "all"}_damage_%_to_gain_as_{g.Key.To.ToString().ToLowerInvariant()}", g.Value))
            .Concat(Conversion.Select(c => ($"non_skill_base_{c.Key.From.ToString().ToLowerInvariant()}_damage_%_to_convert_to_{c.Key.To.ToString().ToLowerInvariant()}", c.Value)))
            .Concat(GainsAsCold ? [("all_damage_gained_as_cold_instead", 1)] : [])
            .Concat(MaximumPhysicalMore != 0 ? [(SupportsPoe2.MaximumPhysical, MaximumPhysicalMore)] : [])
            .Concat(Stats.GetValueOrDefault(GainPerLifeCost) is not 0 and var gain ? [(GainPerLifeCost, gain)] : []);
    /// <summary>Atalui's Bloodletting: the calculators make the gain of the use's life_cost.</summary>
    internal const string GainPerLifeCost = "gain_%_of_damage_as_physical_per_20_life_cost_up_to_40_%";
    /// <summary>Heft's (percent).</summary>
    public int MaximumPhysicalMore { get; set; }
    /// <summary>Embitter: what is gained of any type is cold instead.</summary>
    public bool GainsAsCold { get; set; }
    public DamageTypeSet NoDamage { get; set; }

    /// <summary>A hit's stun damage (Overpower). The session takes it with every other support's from the stats
    /// (InstanceSessionPoe2.SupportStunMore), so that no hit has it twice.</summary>
    public double HitStunMore { get; set; } = 1;

    // Speed: attack and cast speed increases, skill speed and attack / cast speed "more".
    public int AttackSpeedIncrease { get; set; }
    public int CastSpeedIncrease { get; set; }
    public double AttackSpeedMore { get; set; } = 1;
    public double CastSpeedMore { get; set; } = 1;
    /// <summary>total_cast_time_+_ms ("Spells have +0.1 seconds to Total Cast Time"): added after the speed.</summary>
    public int AddedCastMs { get; set; }
    public int ReloadSpeedIncrease { get; set; }
    public double ReloadSpeedMore { get; set; } = 1;

    // Projectiles.
    public int AdditionalProjectiles { get; set; }
    public int PierceChance { get; set; }
    public int Chains { get; set; }
    public bool Fork { get; set; }
    public int ProjectileSpeedIncrease { get; set; }
    /// <summary>Forks beyond the first (<c>number_of_additional_forks_base</c>), whole pierces
    /// (<c>projectile_base_number_of_targets_to_pierce</c>), the chain range's and fork angle's increases, and the
    /// prohibitions (<see cref="World.Poe2ProjectileContinuation"/>).</summary>
    public int AdditionalForks { get; set; }
    /// <summary>"Projectiles have {0}% chance for an additional Projectile when Forking".</summary>
    public int ForkExtraChance { get; set; }
    public bool AlwaysPierce { get; set; }
    public int PierceCount { get; set; }
    public int ChainRangeIncrease { get; set; }
    public int ForkAngleIncrease { get; set; }
    public bool CannotPierce { get; set; }
    public bool CannotFork { get; set; }
    public bool CannotChain { get; set; }
    public double ProjectileSpeedMore { get; set; } = 1;

    // Area.
    public int AreaIncrease { get; set; }
    public double AreaMore { get; set; } = 1;

    // Duration and cooldown.
    public int DurationIncrease { get; set; }
    public double DurationMore { get; set; } = 1;
    public int CooldownRecoveryIncrease { get; set; }
    public double CooldownRecoveryMore { get; set; } = 1;
    public int LimitAdded { get; set; }
    /// <summary>A cooldown the supports give the skill, in ms (Hourglass 10 s, Expanse 8 s), and its uses (Breachlord's Amalgam 3);
    /// 0 none. They refuse a skill that has a cooldown, so there is one (with Zarokh's Revolt, which does not, the longer: ours).</summary>
    public int AddedCooldownMs { get; set; }
    public int AddedCooldownUses { get; set; }

    // Ailments: base chance added (percent), chance more, effect and duration increase / more, never.
    public Dictionary<AilmentPoe2, int> AilmentChance { get; private set; } = [];
    public Dictionary<AilmentPoe2, double> AilmentChanceMore { get; private set; } = [];
    public Dictionary<AilmentPoe2, int> AilmentEffectIncrease { get; private set; } = [];
    public Dictionary<AilmentPoe2, double> AilmentEffectMore { get; private set; } = [];
    public Dictionary<AilmentPoe2, int> AilmentDurationIncrease { get; private set; } = [];
    public Dictionary<AilmentPoe2, double> AilmentDurationMore { get; private set; } = [];
    /// <summary>"Deals Damage X% faster": that much more a second for as much less time, so the whole stays the same (the
    /// client's virtual_ignite_faster_burn_% is a factor of the ignite's effect, 0x1427880c1, and divides its duration,
    /// 0x142784a52). In <see cref="AilmentEffectOf"/> and <see cref="AilmentDurationOf"/>.</summary>
    public Dictionary<AilmentPoe2, int> AilmentFaster { get; private set; } = [];
    public HashSet<AilmentPoe2> NeverInflicts { get; private set; } = [];
    public int AdditionalPoisonStacks { get; set; }

    // Critical hits and accuracy.
    public double CriticalChanceMore { get; set; } = 1;
    internal double BlindsideChanceMore { get; set; } = 1;
    internal double BlindsideBonusMore { get; set; } = 1;
    internal int CriticalVsImmobilised { get; set; }
    internal bool IgnoreFireResistance { get; set; }
    internal bool ShockDrenched { get; set; }
    internal double PoisonVsBleeding { get; set; } = 1;
    internal double BleedVsPoisoned { get; set; } = 1;
    public int CriticalChanceIncrease { get; set; }
    public bool CannotCrit { get; set; }
    public double AccuracyMore { get; set; } = 1;
    /// <summary>The accuracy multiplier against monsters within two metres of the player (Overreach: 80 % less).</summary>
    public double CloseAccuracyMore { get; set; } = 1;

    // Culling, recovery and leech.
    /// <summary>Culling Strike: against rare and unique enemies only (Culling Strike I), or all (Murderous Intent's empowered).</summary>
    public bool CullsRareOrUnique { get; set; }
    public bool CullsAll { get; set; }
    public int LifeOnCullPercent { get; set; }
    public int ManaOnCullPercent { get; set; }
    /// <summary>Leech of the physical attack damage, in 1/10000 (Life Leech I: 1200, 12 %).</summary>
    public int LifeLeechPermyriad { get; set; }
    public int ManaLeechPermyriad { get; set; }

    // Minions.
    public double MinionDamageMore { get; set; } = 1;
    public double MinionDamageTakenMore { get; set; } = 1;
    public double MinionLifeMore { get; set; } = 1;
    public int MinionLevelAdded { get; set; }

    /// <summary>The supports' stats the server does not apply (yet), by name, for the notes and the logs.</summary>
    public HashSet<string> Unapplied { get; private set; } = [];

    /// <summary>Every stat of the applied supports, summed by name (supports.json), for the skills' own code to read a
    /// stat this class does not model (curse_effect_+%, the buffs a support grants ...).</summary>
    public Dictionary<string, int> Stats { get; private set; } = [];

    /// <summary>A stat of the applied supports, summed (0 without it).</summary>
    public int Stat(string name) => Stats.GetValueOrDefault(name);

    /// <summary>The player's own stats folded in after the supports (<see cref="SupportsPoe2.Modifiers(Poe2Gems.Gem,
    /// IEnumerable{ValueTuple{Poe2Gems.Gem, int}}?, IReadOnlyDictionary{string, int}?)"/>), by the name ApplyStat took.</summary>
    public Dictionary<string, int> PlayerStats { get; private set; } = [];

    /// <summary>Whether no support and no player stat changed anything.</summary>
    public bool IsEmpty => Applied.Count == 0 && PlayerStats.Count == 0;

    /// <summary>A mana cost, as the 1.0 client's calculators count it (total_base_mana_cost 0x1427cf400, intermediate_mana_cost
    /// 0x1427d1690; 400 random cases under the emulator): the base with the supports' multiplier, then the increases' share, the mana
    /// cost final's and the cost final's, each of what is there and cut to a whole number, and the efficiency as divisor, to the nearest.</summary>
    public int Cost(int baseCost)
    {
        long total = BaseCost(WithAdded(baseCost));
        total = Math.Max(0, total + total * ManaCostIncrease / 100);
        if (DoubledManaCost) total *= 2;
        total += total * PlayerManaCostFinal / 100;
        total += total * CostFinalPercent / 100;
        return (int)Math.Round(total / Math.Max(0.01, 1 + ManaCostEfficiency / 100.0), MidpointRounding.AwayFromZero);
    }

    /// <summary>A base mana cost with what the player's stats add to it (mana_cost_+, in total_base_mana_cost before the
    /// multiplier); a skill that costs nothing stays free.</summary>
    public int WithAdded(int baseCost) => baseCost > 0 ? baseCost + CostAdded : 0;

    /// <summary>A base cost × the combined support multiplier in 1/10000, cut to a whole number (total_base_mana_cost 0x1427cf400,
    /// total_base_life_cost 0x1427cf920).</summary>
    public int BaseCost(int baseCost) => (int)(baseCost * (long)Math.Round(SupportCostMultiplier * 10000) / 10000);

    /// <summary>The supports' cost final in whole percent (cost_+%_final).</summary>
    public int CostFinalPercent => (int)Math.Round((SupportCostFinal - 1) * 100);

    /// <summary>The factor of the skill's action time (attack or cast): 1 / ((1 + increases) × more).</summary>
    public double ActionTimeMultiplier(bool attack) => attack
        ? 1 / (Math.Max(0.01, 1 + AttackSpeedIncrease / 100.0) * AttackSpeedMore)
        : 1 / (Math.Max(0.01, 1 + CastSpeedIncrease / 100.0) * CastSpeedMore);

    /// <summary>The factor of an area's radius: the area is a surface, so √((1 + increases) × more), in whole percent as the client
    /// has it: the area to the nearest (0x142738670), the radius cut (0x142738790): 50 % more area is 22 % more radius.</summary>
    public double RadiusMultiplier => RadiusMultiplierWith(1);

    /// <summary>The same with one more "more" factor of area, for a use that has its own (Detonate's traps), and more increases in the
    /// sum (a totem's, a Sand Disk's).</summary>
    public double RadiusMultiplierWith(double more, int increase = 0) => RadiusMultiplierOf(AreaIncrease + increase, more);

    /// <summary>The same with so much more in the sum of the increases, for one that changes while the skill stands.</summary>
    public double RadiusMultiplierPlus(int increase) => RadiusMultiplierOf(AreaIncrease + increase, 1);

    private double RadiusMultiplierOf(double increase, double more)
    {
        double area = Math.Round(Math.Max(0, 100 + increase) * AreaMore * more, MidpointRounding.AwayFromZero);
        return (int)(MathF.Sqrt((float)area / 100f) * 100f) / 100.0;
    }

    /// <summary>A radius with its factor, cut to a whole unit in the client's single precision (0x142738930): 18 with 1.22 is 21.</summary>
    public static int Radius(double units, double factor) => (int)((float)units * (float)factor);

    public double DurationMultiplier => Math.Max(0, 1 + DurationIncrease / 100.0) * DurationMore;

    /// <summary>The factor of a cooldown: 1 / ((1 + recovery increases) × more).</summary>
    public double CooldownMultiplier => 1 / (Math.Max(0.01, 1 + CooldownRecoveryIncrease / 100.0) * CooldownRecoveryMore);

    public double ProjectileSpeedMultiplier => Math.Max(0, 1 + (ProjectileSpeedIncrease
        + (int)((long)CastSpeedIncrease * Stat("cast_speed_additive_modifiers_also_apply_to_projectile_speed_at_%_value") / 100)) / 100.0) * ProjectileSpeedMore;   // Vilenta's Propulsion (0x142716200)

    /// <summary>An ailment's chance on a hit with the supports: (base + the added chance) × the chance more, in percent.</summary>
    public double AilmentChanceOf(AilmentPoe2 a, double basePercent = 0) =>
        NeverInflicts.Contains(a) ? 0 : (basePercent + AilmentChance.GetValueOrDefault(a)) * AilmentChanceMore.GetValueOrDefault(a, 1);

    public double AilmentEffectOf(AilmentPoe2 a, int increase = 0) =>
        Math.Max(0, 1 + (AilmentEffectIncrease.GetValueOrDefault(a) + increase) / 100.0) * AilmentEffectMore.GetValueOrDefault(a, 1) * FasterOf(a);

    public double AilmentDurationOf(AilmentPoe2 a, int increase = 0) =>
        Math.Max(0, 1 + (AilmentDurationIncrease.GetValueOrDefault(a) + increase) / 100.0) * AilmentDurationMore.GetValueOrDefault(a, 1) / FasterOf(a);

    private double FasterOf(AilmentPoe2 a) => Math.Max(0.01, 1 + AilmentFaster.GetValueOrDefault(a) / 100.0);

    /// <summary>Whether Culling Strike kills a monster of a rarity (0 normal, 1 magic, 2 rare, 3 unique) at this share of
    /// its life before the hit ("These thresholds are checked before the damage of the Hit is applied").</summary>
    public bool Culls(int rarity, double lifeFraction, double factor = 1)
    {
        if (!CullsAll && !(CullsRareOrUnique && rarity >= 2)) return false;
        return InCullRange(rarity, lifeFraction, factor);
    }

    /// <summary>Whether this share of its life is in Culling range for a monster of the rarity: 1.0's KeywordPopups
    /// CullingStrike has 35 % normal, 20 % magic, 10 % rare, 5 % unique; the server had 30 % normal for the build before.</summary>
    public static bool InCullRange(int rarity, double lifeFraction, double factor = 1)
    {
        double threshold = rarity switch { 0 => 0.35, 1 => 0.20, 2 => 0.10, _ => 0.05 };
        return lifeFraction > 0 && lifeFraction <= threshold * factor;
    }

    /// <summary>The supports' "more" critical damage bonus that combined_critical_strike_multiplier_+%_final reads (0x14274b1b0): Pinpoint
    /// Critical's and Overextend's.</summary>
    public const string PinpointBonus = "support_pinpoint_critical_strike_multiplier_+%_final", OverextendBonus = "support_overextend_critical_strike_multiplier_+%_final";

    /// <summary>The scope of the supported skill, from its types (unknown: <see cref="HitScopePoe2.Any"/>, so only the
    /// supports' unscoped "more" apply).</summary>
    public HitScopePoe2 SkillScope =>
        (SkillTypes.Contains("Attack") ? HitScopePoe2.Attack : 0) | (SkillTypes.Contains("Spell") ? HitScopePoe2.Spell : 0)
        | (SkillTypes.Contains("Melee") ? HitScopePoe2.Melee : 0) | (SkillTypes.Contains("Projectile") ? HitScopePoe2.Projectile : 0)
        | (SkillTypes.Contains("Area") ? HitScopePoe2.Area : 0);

    /// <summary>The "more" factor for damage of a type, for a hit (or damage over time), with the conditions the hit
    /// meets (<see cref="SupportsPoe2.Conditions"/>) and the enemies its projectile has <paramref name="pierced"/>.</summary>
    public double MoreFor(DamageType type, bool overTime = false, IReadOnlySet<string>? conditions = null, int pierced = 1, bool area = true, HitScopePoe2 without = 0)
    {
        var scope = (SkillScope | (overTime ? HitScopePoe2.DamageOverTime : HitScopePoe2.Hit)) & ~without;
        if (!area) scope &= ~HitScopePoe2.Area;
        double m = 1;
        foreach (var more in More)
        {
            if ((more.Types & DamageTypeSets.Flag(type)) == 0) continue;
            if ((more.Scope & scope) != more.Scope) continue;
            if (more.Condition is { } c && conditions?.Contains(c) != true) continue;
            double times = more.PerPierced ? pierced
                : more.Condition is { } met && conditions is HitConditionsPoe2 state ? state.Times.GetValueOrDefault(met, 1) : 1;
            m *= Math.Max(0, 1 + more.Percent * times / 100.0);
        }
        return m;
    }

    /// <summary>The factor of a skill's own damage over time of a type: neither conversion nor gained damage ("Damage over
    /// time cannot benefit from damage Gain", "... cannot be converted", KeywordPopups Gain and Conversion). As for the player's increases
    /// (InstanceSessionPoe2.SkillDotFactor), what is for spells, projectiles or areas counts only for a stat set whose flags say so.</summary>
    public double OverTimeFactor(DamageType type, IReadOnlySet<string>? conditions = null, IReadOnlyCollection<string>? flags = null)
    {
        if ((NoDamage & DamageTypeSets.Flag(type)) != 0) return 0;
        HitScopePoe2 none = 0;
        if (flags is not null)
        {
            if (!flags.Contains("spell_damage_modifiers_apply_to_skill_dot")) none |= HitScopePoe2.Spell;
            if (!flags.Contains("projectile_damage_modifiers_apply_to_skill_dot")) none |= HitScopePoe2.Projectile;
            if (!flags.Contains("is_area_damage")) none |= HitScopePoe2.Area;
        }
        return MoreFor(type, overTime: true, conditions, without: none);
    }

    /// <summary>The supports' "more" for a type of a hit that the calculators make with <see cref="CalculatorStats"/>, without what
    /// depends on the target; 0 for a type they take away. <paramref name="area"/>: whether the stat set that hits has is_area_damage, which
    /// combined_all_area_damage_+%_final asks (Poe2OffenceConditions100), not the skill's type: Glacial Bolt's bolt is no area, its crystals'
    /// burst is.</summary>
    public double CalculatorMore(DamageType type, bool area) =>
        (NoDamage & DamageTypeSets.Flag(type)) != 0 ? 0 : MoreFor(type, overTime: false, area: area);

    /// <summary>A hit's damage with the supports: conversion, then the gained damage (of the converted values), the
    /// types the supports remove, then each type's "more". <paramref name="conditions"/>: what the hit meets.
    /// <paramref name="calculated"/>: the calculators made the damage with <see cref="CalculatorStats"/>, so what is converted and
    /// gained is in it, with the increases of its own type. <paramref name="area"/>: as for <see cref="CalculatorMore"/>.</summary>
    public DamagePoe2 Apply(DamagePoe2 damage, bool overTime = false, IReadOnlySet<string>? conditions = null, int pierced = 1, bool calculated = false, bool area = true) =>
        ApplyObserved(damage, overTime, conditions, null, pierced, calculated, area);

    internal DamagePoe2 ApplyObserved(DamagePoe2 damage, bool overTime, IReadOnlySet<string>? conditions, Action<string, DamagePoe2>? observe,
        int pierced = 1, bool calculated = false, bool area = true)
    {
        var d = DamagePoe2.Types.ToDictionary(t => t, t => damage[t]);
        if (calculated)
        {
            var made = DamagePoe2.From(t => (NoDamage & DamageTypeSets.Flag(t)) != 0 ? 0 : d[t] * MoreFor(t, overTime, conditions, pierced, area));
            observe?.Invoke("final", made);
            return made;
        }
        // Conversion: each source type's share, at most all of it.
        var converted = DamagePoe2.Types.ToDictionary(t => t, _ => 0.0);
        foreach (var from in DamagePoe2.Types)
        {
            var parts = Conversion.Where(c => c.Key.From == from).ToList();
            double total = parts.Sum(p => p.Value);
            if (total <= 0) continue;
            double scale = total > 100 ? 100 / total : 1;
            foreach (var p in parts) converted[p.Key.To] += d[from] * p.Value * scale / 100;
            d[from] *= 1 - Math.Min(100, total) / 100;
        }
        foreach (var t in DamagePoe2.Types) d[t] += converted[t];
        observe?.Invoke("converted", DamagePoe2.From(t => d[t]));
        // Gained as extra: of the damage after conversion.
        double all = d.Values.Sum();
        var gained = DamagePoe2.Types.ToDictionary(t => t, _ => 0.0);
        foreach (var ((from, to), percent) in Gain) gained[GainsAsCold ? DamageType.Cold : to] += (from is { } f ? d[f] : all) * percent / 100;
        foreach (var t in DamagePoe2.Types) d[t] += gained[t];
        observe?.Invoke("gained", DamagePoe2.From(t => d[t]));
        var result = DamagePoe2.From(t => (NoDamage & DamageTypeSets.Flag(t)) != 0 ? 0 : d[t] * MoreFor(t, overTime, conditions, pierced, area));
        observe?.Invoke("final", result);
        return result;
    }

    /// <summary>The damage factor of a skill whose damage is all of one type (a weapon's physical attack, a lightning
    /// spell): <see cref="Apply"/> of 1.</summary>
    public double DamageMultiplier(DamageType type, bool overTime = false, IReadOnlySet<string>? conditions = null, int pierced = 1) =>
        Apply(DamagePoe2.Of(type, 1), overTime, conditions, pierced).Total;
}

/// <summary>
/// PoE2's support gems on the server (PORTING-POE2.md, wave 46 follow-up): which skill a support can support (GrantedEffects
/// AllowedActiveSkillTypes / ExcludedActiveSkillTypes over the skill's ActiveSkillTypes and the other supports'
/// AddedActiveSkillTypes, as Path of Building evaluates them: postfix, a type pushes whether the skill has it, AND / OR /
/// NOT combine, any true left on the stack passes; the minion types count too unless IgnoreMinionTypes), and the
/// combined <see cref="SkillModifiers"/> of a gem's supports from their stats.
/// </summary>
public static class SupportsPoe2
{
    /// <summary>The hit conditions the server knows, as the conditional "more" stats name them.</summary>
    public static class Conditions
    {
        public const string TargetLowLife = "target_low_life", TargetNotLowLife = "target_not_low_life", TargetFullLife = "target_full_life", UserLowLife = "user_low_life";
        public const string TargetFrozen = "target_frozen", TargetBleeding = "target_bleeding", TargetPoisoned = "target_poisoned";
        public const string TargetBlinded = "target_blinded", TargetIgnited = "target_ignited", PiercedEnemy = "pierced_enemy";
        public const string ForkedProjectile = "forked_projectile", ChainedHit = "chained_hit";
        public const string UserHighMana = "user_above_90%_mana", TargetMoreLife = "target_higher_life_share", TargetLessLife = "target_lower_life_share";
        public const string ProjectileAttackHit8 = "projectile_attack_hit_8", ProjectileAttackHit4 = "projectile_attack_hit_4";
        public const string MeleeHit8 = "melee_hit_8", MeleeHit4 = "melee_hit_4";
        public const string ElementalAilments = "elemental_ailments_on_target", FarAway = "far_away", CloseBy = "close_by";
        public const string HasCharge = "has_charge", HasInfusion = "has_infusion", HasFireInfusion = "has_fire_infusion", HasColdInfusion = "has_cold_infusion", HasLightningInfusion = "has_lightning_infusion", ChannelledSeconds = "channelled_seconds", NoFearSeconds = "no_fear_seconds", ElementsUsed8 = "elements_used_8";
        public const string BoltsReloaded4 = "bolts_reloaded_4", BoltsReloaded8 = "bolts_reloaded_8", CorpseConsumed = "corpse_consumed", CorpsesConsumed = "corpses_consumed";
        public const string StunBuildup = "user_has_stun_buildup", Detonation = "detonation", Momentum = "momentum", Overchannel = "overchannel", MinionPact = "minion_pact", Perfect = "perfect_timing", Vampiric = "vampiric_boost", Hazard = "hazard";
        public const string Enraged = "enraged", ComboExpended = "combo_expended", ComboFinisher = "combo_finisher";
        public const string TargetArmourBroken = "target_armour_fully_broken", TargetFreezeConsumed = "target_freeze_consumed";
        public const string WeaponSetOne = "used_in_weapon_set_one", WeaponSetTwo = "used_in_weapon_set_two", CommandsUsed15 = "commands_used_15", CooldownSkillsUsed8 = "cooldown_skills_used_8";
        public const string LifeFlaskUsed8 = "life_flask_used_8", TargetPoisons = "poisons_on_target", TasalioStacks = "tasalios_rhythm", TargetIsolated = "target_isolated";
    }

    /// <summary>A postfix type expression over the skill's types (and its minions' types when given).</summary>
    public static bool Matches(IReadOnlyList<string> expression, IReadOnlySet<string> types, IReadOnlySet<string>? minionTypes = null)
    {
        var stack = new List<bool>();
        foreach (string t in expression)
        {
            switch (t)
            {
                case "OR" when stack.Count >= 2: { bool b = stack[^1]; stack.RemoveAt(stack.Count - 1); stack[^1] = stack[^1] || b; break; }
                case "AND" when stack.Count >= 2: { bool b = stack[^1]; stack.RemoveAt(stack.Count - 1); stack[^1] = stack[^1] && b; break; }
                case "NOT" when stack.Count >= 1: stack[^1] = !stack[^1]; break;
                case "OR" or "AND" or "NOT": break;
                default: stack.Add(types.Contains(t) || minionTypes?.Contains(t) == true); break;
            }
        }
        return stack.Any(b => b);
    }

    /// <summary>Whether a support can support a skill of these types: the allowed expression passes (an empty one always
    /// does) and the excluded one does not (an empty one never excludes). The types are the skill's with those its other supports add,
    /// not the ones this support adds itself (0x142b634f0 asks the effect's types alone): Blade Eruption excludes what it adds, and "Cooldown
    /// SupportedByExpanse NOT AND" is any cooldown but Expanse's. A support for some weapons (Hyrri's Draw) refuses a skill that takes none of them.</summary>
    public static bool CanSupport(Poe2Supports.Support support, IReadOnlySet<string> types, IReadOnlySet<string>? minionTypes, IReadOnlyList<int>? weapons = null)
    {
        if (support.Excluded.Count > 0 && Matches(support.Excluded, types)) return false;
        if (support.Weapons.Count > 0 && weapons is { Count: > 0 } && !weapons.Intersect(support.Weapons).Any()) return false;
        return support.Allowed.Count == 0 || Matches(support.Allowed, types, support.IgnoreMinionTypes ? null : minionTypes);
    }

    /// <summary>The supports of a skill gem that apply to it, in socket order: each one the skill (with the added types of
    /// the supports applied so far, repeated until no more join) can take, checked again against the final types. With
    /// no data for the skill or a support (an older supports.json, tests), that support is taken.</summary>
    public static IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> Compatible(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)> supports)
        => FitOf(skill, supports).Accepted;

    /// <summary>What a gem takes of the supports beside it. The same gem with the same supports has the same answer each time and a
    /// tick asks for it hundreds of times, so it stays with the gem (its last few sockets). Nobody may change its parts.</summary>
    internal sealed class Fit(IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports, List<(Poe2Gems.Gem Gem, int Level)> accepted,
        List<(Poe2Gems.Gem Gem, int Level)> refused, HashSet<string> types)
    {
        internal IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> Accepted => accepted;
        internal IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> Refused => refused;
        internal IReadOnlySet<string> Types => types;
        /// <summary>The levels and the quality these supports add to the gem, once they are worked out.</summary>
        internal int LevelsAdded = Unknown, QualityAdded = Unknown;     // whole numbers: sessions on other threads read them too
        internal const int Unknown = int.MinValue;

        internal bool Of(IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> others)
        {
            if (others.Count != supports.Count) return false;
            for (int i = 0; i < others.Count; i++)
                if (others[i].Level != supports[i].Level || !ReferenceEquals(others[i].Gem, supports[i].Gem)) return false;
            return true;
        }
    }

    const int FitsKept = 8;
    static readonly ConditionalWeakTable<Poe2Gems.Gem, Fit[]> Fits = [];
    /// <summary>Matches every gem with its supports again: after a switch the match depends on has changed.</summary>
    public static void ForgetFits() => Fits.Clear();
    [ThreadStatic] static int _fitsMade;
    /// <summary>How often a gem's supports were matched with it on this thread (tests).</summary>
    internal static int FitsMade => _fitsMade;

    internal static Fit FitOf(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        var asked = supports as IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> ?? [.. supports];
        var known = Fits.TryGetValue(skill, out var kept) ? kept : [];
        foreach (var fit in known)
            if (fit.Of(asked))
            {
                if (KeptCheck.Now) CheckFit(skill, fit, asked);
                return fit;
            }
        _fitsMade++;
        IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> own = [.. asked];
        var (accepted, refused, types) = Resolve(skill, own);
        var made = new Fit(own, accepted, refused, types);
        Fits.AddOrUpdate(skill, [made, .. known.Take(FitsKept - 1)]);
        return made;
    }

    static void CheckFit(Poe2Gems.Gem skill, Fit kept, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> asked)
    {
        static object Rows(IEnumerable<(Poe2Gems.Gem Gem, int Level)> gems) => gems.Select(g => (g.Gem.Row, g.Level)).ToList();
        var (accepted, refused, types) = Resolve(skill, [.. asked]);
        KeptCheck.Same("fit", (Rows(kept.Accepted), Rows(kept.Refused), kept.Types), (Rows(accepted), Rows(refused), types));
    }

    /// <summary>The supports the gem takes in its sockets: those that support its skill or one of its further effects (0x142b62fd0). Each
    /// effect then has only the ones that are <see cref="Compatible"/> with it.</summary>
    public static IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> Taken(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        var all = supports.ToList();
        var rows = (skill.SkillData?.More ?? []).Select(more => skill with { SkillData = more }).Prepend(skill)
            .SelectMany(g => Compatible(g, all)).Select(s => s.Gem.Row).ToHashSet();
        return [.. all.Where(s => rows.Contains(s.Gem.Row))];
    }

    static (List<(Poe2Gems.Gem Gem, int Level)> Accepted, List<(Poe2Gems.Gem Gem, int Level)> Refused, HashSet<string> Types)
        Resolve(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        var list = supports.ToList();
        // The skill's types: supports.json's, else gems.json's effect types (K0's gems.py; no minion types there).
        var types = new HashSet<string>(skill.SkillData?.Types ?? skill.Effect.Types ?? []);
        var minions = new HashSet<string>(skill.SkillData?.MinionTypes ?? []);
        if (skill.SkillData is { CannotBeSupported: true }) return ([], list, types);
        if (skill.SkillData is null && skill.Effect.Types is not { Count: > 0 }) return (list, [], types);
        var accepted = new HashSet<int>();
        var weapons = skill.SkillData?.Weapons ?? skill.Weapons;
        // What the skill has without the i-th support: all of it when that one adds none.
        HashSet<string> Without(int i) => list[i].Gem.SupportData is not { Added.Count: > 0 } ? types
            : [.. skill.SkillData?.Types ?? skill.Effect.Types ?? [], .. accepted.Where(k => k != i).SelectMany(k => list[k].Gem.SupportData?.Added ?? [])];
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (accepted.Contains(i)) continue;
                if (list[i].Gem.SupportData is { } data && !CanSupport(data, types, minions, weapons)) continue;
                accepted.Add(i);
                types.UnionWith(list[i].Gem.SupportData?.Added ?? []);
                changed = true;
            }
        }
        var final = accepted.Where(i => list[i].Gem.SupportData is not { } d || CanSupport(d, Without(i), minions, weapons)).ToHashSet();
        return ([.. list.Where((_, i) => final.Contains(i))], [.. list.Where((_, i) => !final.Contains(i))], types);
    }

    private static readonly string[] Elements = ["Fire", "Cold", "Lightning"];

    /// <summary>In the player's summed stats while the Rage is at its maximum (ours, not a stat of the client's).</summary>
    internal const string AtMaximumRage = "player is at maximum rage";

    /// <summary>The combined modifiers of the supports socketed in a skill gem: the incompatible ones refused (<see
    /// cref="Compatible"/>), each other one's level stats (supports.json) or, without them, its gems.json values.</summary>
    /// <param name="player">The player's stats by Stats Id (the passives, the worn items' global mods, the quest
    /// rewards): the ones that change a skill as a support does (<see cref="Poe2PassiveStats.SkillStats"/>: attack, cast
    /// and skill speed, area, duration, projectiles, ailments) and Eldritch Battery's doubled cost are added after the
    /// supports'. Null: the supports alone.</param>
    /// <param name="hitTypes">The types of the skill that hits when it is not the gem's own (a totem's slam): they widen
    /// what the damage and the player's stats apply to, not which supports fit.</param>
    public static SkillModifiers Modifiers(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)>? supports,
        IReadOnlyDictionary<string, int>? player, IEnumerable<string>? hitTypes = null)
    {
        var m = Modifiers(skill, supports);
        m.SkillTypes.UnionWith(hitTypes ?? []);
        if (skill.ShotMerges) m.SkillTypes.Add("Merging");
        if (skill.Weapons is [World.Poe2Items.DaggerWieldable]) m.SkillTypes.Add("DaggerSkill");   // skill_is_dagger_skill: ActiveSkillWeaponRequirement's own stat
        if (skill.Weapons is { Count: > 0 } held && held.All(w => w is World.Poe2Items.SwordWieldable or World.Poe2Items.TwoHandSwordWieldable)) m.SkillTypes.Add("SwordSkill");
        if (skill.Effect.Id == InstanceSessionPoe2.ShieldParry) m.SkillTypes.Add("ShieldParry");
        if (skill.FiresArrows) m.SkillTypes.Add("FiresArrows");
        // Rage III: "Supported Skills have {0}% increased Attack Speed while not at maximum Rage".
        if (player?.ContainsKey(AtMaximumRage) != true) m.AttackSpeedIncrease += m.Stats.GetValueOrDefault("support_rage_attack_speed_+%_while_not_at_maximum_rage");
        if (player is null) return m;
        // Rigwald's Ferocity: "increased Attack Speed if used in Weapon Set I", one of the increases (the client's combined_attack_speed_+%).
        if (player.GetValueOrDefault(InstanceSessionPoe2.WeaponSetInUse) is > 0 and var inUse)
            m.AttackSpeedIncrease += m.Stat(inUse == 1 ? InstanceSessionPoe2.SpeedInSetOne : InstanceSessionPoe2.SpeedInSetTwo);
        foreach (var (each, colour, into) in Poe2PassiveStats.PerConnectedSupport)
            if (Poe2PassiveStats.Enabled && player.GetValueOrDefault(each) is not 0 and var gives
                && supports?.Count(g => g.Gem.Kind == Poe2Gems.SupportKind && g.Gem.Colour == colour) is > 0 and var connected)
            {
                m.PlayerStats[each] = gives * connected;
                if (into is ["damage_+%"]) { m.ConnectedDamage = gives * connected; continue; }   // an increase of the offence's sum
                foreach (string stat in into)
                {
                    m.Stats[stat] = m.Stats.GetValueOrDefault(stat) + gives * connected;
                    ApplyStat(m, stat, gives * connected);
                }
            }
        if (Poe2PassiveStats.Enabled && player.GetValueOrDefault(Poe2PassiveStats.BlueSupportsCost) is not 0 and var less)
        {
            // Of cost_+%_final (0x1427666e1), so of life costs too.
            m.CostMultiplier *= 1 + less / 100.0;
            m.SupportCostFinal *= 1 + less / 100.0;
            m.PlayerStats[Poe2PassiveStats.BlueSupportsCost] = less;
        }
        // 0x14275d7c0: a fire, cold or lightning skill's limit.
        if (Poe2PassiveStats.Enabled && player.GetValueOrDefault(Poe2PassiveStats.ElementalLimit) is not 0 and var limit && m.SkillTypes.Overlaps(Elements))
        {
            m.LimitAdded += limit;
            m.PlayerStats[Poe2PassiveStats.ElementalLimit] = limit;
        }
        if (player.GetValueOrDefault(HollowPalmPoe2.Speed) is var palm and not 0 && HollowPalmPoe2.Fits(skill))
        {
            m.AttackSpeedMore *= 1 + palm / 100.0;
            m.PlayerStats[HollowPalmPoe2.Speed] = palm;
        }
        // Radiance: "Increases and Reductions to Light Radius also apply to Radiance Area of Effect".
        if (Poe2PassiveStats.Enabled && skill.Effect.Sets is [var main, ..] && main.Flags.Contains(InstanceSessionPoe2.LightRadiusIsArea)
            && player.GetValueOrDefault("light_radius_+%") is var light and not 0)
        {
            m.AreaIncrease += light;
            m.PlayerStats["light_radius_+%"] = light;
        }
        foreach (var (stat, value) in Poe2PassiveStats.SkillStats(player, m.SkillTypes))
        {
            ApplyStat(m, stat, value);
            if (Poe2PassiveStats.ReadBySkills.Contains(stat)) m.Stats[stat] = m.Stats.GetValueOrDefault(stat) + value;
            m.PlayerStats[stat] = m.PlayerStats.GetValueOrDefault(stat) + value;
        }
        // A part of the client's combined_attack_speed_+%_final, with a weapon in each hand (Poe2OffenceConditions100).
        if (player.ContainsKey(Poe2PassiveStats.DualWielding) && skill.Effect.Sets is [var own, ..]
            && own.Stats.GetValueOrDefault("active_skill_attack_speed_+%_final_while_dual_wielding") is var dual and not 0)
            m.AttackSpeedMore *= Math.Max(0, 1 + dual / 100.0);
        if (Poe2PassiveStats.Enabled && player.GetValueOrDefault(Poe2PassiveStats.TemporaryMinionLimit) is var minions and not 0
            && skill.Effect.Sets?.Any(set => Poe2PassiveStats.TemporaryMinionLimits.Any(set.Stats.ContainsKey)) == true)
            m.PlayerStats[Poe2PassiveStats.TemporaryMinionLimit] = minions;   // the record's; the session adds it (TemporaryLimit)
        if (Poe2PassiveStats.Enabled && m.SkillTypes.Contains("Spell") && !m.SkillTypes.Contains("Channel") && player.GetValueOrDefault(Poe2PassiveStats.SpellCostAdded) is var added and not 0)
            m.CostAdded = m.PlayerStats[Poe2PassiveStats.SpellCostAdded] = added;
        if (Poe2PassiveStats.Enabled && m.SkillTypes.Contains("Attack") && player.GetValueOrDefault(Poe2PassiveStats.AttackCostAdded) is var attackAdded and not 0)
            m.CostAdded += m.PlayerStats[Poe2PassiveStats.AttackCostAdded] = attackAdded;
        if (Poe2PassiveStats.Enabled)
        {
            foreach (var (type, stat) in Poe2PassiveStats.ElementLimits)
                if (m.SkillTypes.Contains(type)) m.LimitAdded += player.GetValueOrDefault(stat);
            if (skill.Corrupted) m.LifeInsteadOfMana += player.GetValueOrDefault(Poe2PassiveStats.CorruptedLifeCost);
            m.CostIncrease = player.GetValueOrDefault("base_cost_+%");
            m.CostEfficiency = Poe2PassiveStats.CostEfficiency(player, m.SkillTypes);
            m.WardCostEfficiency = player.GetValueOrDefault("base_ward_cost_efficiency_+%")
                + (InstanceSessionPoe2.IsStolenKalguuran(skill.Effect) ? player.GetValueOrDefault("infilitrator_stolen_kalguuran_skill_ward_cost_efficiency_+%") : 0);
            m.MaximumWard = player.GetValueOrDefault(Poe2PassiveStats.MaximumWard);
            m.BaseLifeOfMana = Poe2PassiveStats.Has(player, Poe2PassiveStats.Sanguimancy);
        }
        double cost = Poe2PassiveStats.CostMore(player, m.SkillTypes);
        if (cost != 1 || Poe2PassiveStats.ManaCostEfficiency(player, m.SkillTypes) != 0)   // 1 too when both cancel out, but a support's efficiency joins
        {
            m.CostMultiplier *= cost;
            m.ManaCostIncrease = player.GetValueOrDefault("base_cost_+%") - player.GetValueOrDefault("base_mana_cost_-%");
            m.PlayerManaCostFinal = player.GetValueOrDefault(Poe2ConditionalStats.ManaCostFinal);
            m.DoubledManaCost = Poe2PassiveStats.Has(player, Poe2PassiveStats.EldritchBattery);
            m.ManaCostEfficiency += Poe2PassiveStats.ManaCostEfficiency(player, m.SkillTypes);
            m.PlayerStats["player_cost_permyriad"] = (int)Math.Round(cost * 10000);
        }
        // Uhtred's Rite.
        if (player.GetValueOrDefault(InstanceSessionPoe2.ManaFlaskUsed8) != 0) m.ManaCostEfficiency += m.Stat(InstanceSessionPoe2.EfficiencyOfManaFlask);
        if (Poe2PassiveStats.Wildsurges(player, m.SkillTypes))
        {
            m.More.Add(new(50));
            m.CostMultiplier *= 0.5;
            m.SupportCostFinal *= 0.5;
            m.DurationMore *= 0.25;
            m.PlayerStats[Poe2PassiveStats.WildsurgeIncantation] = 1;
        }
        return m;
    }

    /// <summary>Combustion's buff: its time, and the fire damage its level has (named here; the level carries it as damage, not as stats).</summary>
    internal const string CombustionBuffMs = "support_fiery_demise_base_buff_duration", CombustionLeast = "combustion_minimum_fire", CombustionMost = "combustion_maximum_fire";

    /// <summary>Whether a gem's own more area (its quality's) counts: on unless <c>Game_POE2_QUALITY_AREA=0</c>.</summary>
    public static bool QualityArea { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_QUALITY_AREA") != "0";

    private const string OwnAreaFinal = "active_skill_area_of_effect_+%_final";

    /// <summary>The more area in percent that a gem's main stat set has, for all of its areas. What a further set has for itself (Boneshatter's
    /// shockwave, Glacial Cascade's last spike) is in InstanceSessionPoe2's SetRadius; no gem of the data has both.</summary>
    public static int OwnArea(Poe2Gems.Gem skill) => QualityArea && skill.Effect.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(OwnAreaFinal) : 0;

    public static SkillModifiers Modifiers(Poe2Gems.Gem skill, IEnumerable<(Poe2Gems.Gem Gem, int Level)>? supports)
    {
        var fit = FitOf(skill, supports ?? []);
        var accepted = fit.Accepted;
        var m = new SkillModifiers();
        m.SkillTypes.UnionWith(fit.Types);
        m.Refused.AddRange(fit.Refused.Select(r => r.Gem.Row));
        // The gem's own speeds (Ice Strike's, Haemorrhage's, Primal Strikes' quality) and its own chance of two more projectiles (the
        // quality of Fireball and Frost Darts), which adds to the tree's.
        if (skill.Effect.Sets is [var main, ..])
        {
            foreach (string speed in OwnSpeeds)
                if (main.Stats.TryGetValue(speed, out int own)) ApplyStat(m, speed, own);
            // Twister's, Volcano's, Bone Offering's further quality; Vine Arrow's lies on its second set, for the plant of the first.
            if (InstanceSessionPoe2.QualityGifts)
                m.DurationMore *= Math.Max(0, 1 + skill.Effect.Sets.Select(s => s.Stats.GetValueOrDefault("active_skill_quality_duration_+%_final")).FirstOrDefault(v => v != 0) / 100.0);
            // Its increased area; a minion's is in its reach already (InstanceSessionPoe2.RavenFlock.cs).
            if (QualityArea && !skill.Effect.Is("CreatesMinion")) m.AreaIncrease += main.Stats.GetValueOrDefault("base_skill_area_of_effect_+%");
            if (skill.Effect.Is("Spell") && main.Stats.TryGetValue("spell_skills_fire_2_additional_projectiles_final_chance_%", out int two))
                m.Stats[World.Poe2ProjectileCount.TwoMoreChance] = m.Stats.GetValueOrDefault(World.Poe2ProjectileCount.TwoMoreChance) + two;
        }
        m.AreaMore *= 1 + OwnArea(skill) / 100.0;
        foreach (var (gem, level) in accepted)
        {
            if (gem.SupportData?.At(level) is { } data)
            {
                m.CostMultiplier *= data.CostMultiplier / 100.0;
                m.SupportCostMultiplier *= data.CostMultiplier / 100.0;
                if (data.CooldownMs > m.AddedCooldownMs) (m.AddedCooldownMs, m.AddedCooldownUses) = (data.CooldownMs, data.Uses);
                foreach (var (stat, value) in data.Stats)
                {
                    m.Stats[stat] = m.Stats.GetValueOrDefault(stat) + value;
                    ApplyStat(m, stat, value);
                }
                if (data.Stats.ContainsKey(CombustionBuffMs) && gem.At(level)?.Combat?.Sets is [var set, ..] && set.Damage.TryGetValue("fire", out var fire))
                    (m.Stats[CombustionLeast], m.Stats[CombustionMost]) = (fire.Min, fire.Max);
            }
            else if (gem.At(level)?.Combat?.Support is { } legacy) ApplyLegacy(m, legacy);
            else continue;
            m.Applied.Add(gem.Row);
        }
        return m;
    }

    // The skill's own speeds (its quality, or constants): the client sums them with the supports' and the player's (projectile_speed_+%,
    // combined_cast_speed_+% and combined_cast_speed_+%_final in its stat table). Here only, so that the action's time, the skill's record and
    // a channel's cost take each once. Its own cooldown recovery is in SkillCooldownPoe2.Of.
    static readonly string[] OwnSpeeds = ["attack_speed_+%", "base_cast_speed_+%", "base_projectile_speed_+%", "active_skill_cast_speed_+%_final"];

    /// <summary>The modifiers of gems.json's support values alone (no supports.json, no compatibility).</summary>
    public static SkillModifiers Modifiers(IEnumerable<Poe2Gems.Support> supports)
    {
        var m = new SkillModifiers();
        foreach (var s in supports) { ApplyLegacy(m, s); m.Applied.Add(0); }
        return m;
    }

    static void ApplyLegacy(SkillModifiers m, Poe2Gems.Support s)
    {
        m.CostMultiplier *= s.CostMultiplier / 100.0 * (100 + s.CostFinal) / 100.0;
        m.SupportCostMultiplier *= s.CostMultiplier / 100.0;
        m.SupportCostFinal *= (100 + s.CostFinal) / 100.0;
        if (s.MoreDamage != 0) m.More.Add(new(s.MoreDamage));
        m.AreaIncrease += s.AreaIncrease;
    }

    static readonly (string Token, DamageTypeSet Types)[] TypeTokens =
    [
        ("non_chaos", DamageTypeSet.Physical | DamageTypeSet.Elemental),
        ("cold_and_lightning", DamageTypeSet.Cold | DamageTypeSet.Lightning), ("fire_and_lightning", DamageTypeSet.Fire | DamageTypeSet.Lightning),
        ("cold_and_fire", DamageTypeSet.Cold | DamageTypeSet.Fire), ("fire_and_cold", DamageTypeSet.Cold | DamageTypeSet.Fire), ("elemental", DamageTypeSet.Elemental),
        ("physical", DamageTypeSet.Physical), ("fire", DamageTypeSet.Fire), ("cold", DamageTypeSet.Cold),
        ("lightning", DamageTypeSet.Lightning), ("chaos", DamageTypeSet.Chaos),
    ];

    // Pierce III: "Projectiles from Supported Skills deal {0}% less Damage for each Enemy they Pierce".
    const string PerPiercedTarget = "per_pierced_target";

    static readonly (string Token, string Condition)[] ConditionTokens =
    [
        ("vs_enemies_on_low_life", Conditions.TargetLowLife), ("while_on_low_life", Conditions.UserLowLife),
        ("against_full_life", Conditions.TargetFullLife), ("vs_enemies_on_full_life", Conditions.TargetFullLife),
        ("support_morrigans_refuge_damage", Conditions.TargetFreezeConsumed),    // Mórrigan's Insight consumes it, too
        ("vs_frozen", Conditions.TargetFrozen), ("vs_bleeding", Conditions.TargetBleeding), ("vs_poisoned", Conditions.TargetPoisoned),
        ("vs_blinded", Conditions.TargetBlinded), ("vs_ignited", Conditions.TargetIgnited), ("if_pierced_enemy", Conditions.PiercedEnemy),
        (PerPiercedTarget, Conditions.PiercedEnemy),
        ("forked_projectile", Conditions.ForkedProjectile),
        // 1.0's Chain I-III: "Supported Skills deal {0}% less Hit damage after Chaining".
        ("after_chaining", Conditions.ChainedHit),
        // Zenith, Pursuit, Retreat, Clash, Elemental Confluence, Longshot, Close Combat.
        ("while_above_90%_maximum_mana", Conditions.UserHighMana),
        ("if_projectile_attack_damage_hit_in_past_8_seconds", Conditions.ProjectileAttackHit8),
        ("if_projectile_attack_damage_hit_in_past_4_seconds", Conditions.ProjectileAttackHit4),
        ("if_melee_hit_in_past_8_seconds", Conditions.MeleeHit8), ("if_melee_hit_in_past_4_seconds", Conditions.MeleeHit4),
        ("vs_higher_percent_life_target", Conditions.TargetMoreLife), ("vs_lower_percent_life_target", Conditions.TargetLessLife),
        ("per_elemental_ailment_on_target", Conditions.ElementalAilments),
        ("support_far_combat_attack_damage", Conditions.FarAway), ("support_close_combat_attack_damage", Conditions.CloseBy),
        // Charge Inhibitor, Burgeon, Stoicism, Rising Tempest, Rapid Clip, Fresh Clip, Profanity, Pervasive Profanity.
        ("if_you_have_charge", Conditions.HasCharge), ("if_you_have_infusion", Conditions.HasInfusion),
        ("if_you_have_a_fire_infusion", Conditions.HasFireInfusion), ("if_you_have_a_cold_infusion", Conditions.HasColdInfusion), ("if_you_have_a_lightning_infusion", Conditions.HasLightningInfusion),
        ("per_second_channelling", Conditions.ChannelledSeconds),
        ("support_no_fear_damage_+%_final_per_second", Conditions.NoFearSeconds),
        ("per_different_elemental_skill_used_in_the_past_8_seconds", Conditions.ElementsUsed8),
        ("per_crossbow_bolt_reloaded_in_past_4_seconds", Conditions.BoltsReloaded4), ("per_crossbow_bolt_reloaded_in_past_8_seconds", Conditions.BoltsReloaded8),
        ("if_corpse_consumed_on_use", Conditions.CorpseConsumed), ("per_corpse_consumed_on_use", Conditions.CorpsesConsumed),
        // Exploit Weakness, Biting Frost: both are consumed by the hit (InstanceSessionPoe2.AfterSupportedHit).
        ("support_gem_consume_enemy_fully_broken_armour_to_gain_damage", Conditions.TargetArmourBroken),
        ("support_active_skill_consume_enemy_freeze_to_gain_damage", Conditions.TargetFreezeConsumed),
        // Retaliate I and II.
        ("if_current_poise_is_nonzero", Conditions.StunBuildup),
        // Long Fuse I and II.
        ("support_long_fuse_detonation_damage", Conditions.Detonation),
        // Rageforged, Culmination, Combo Finisher (whose use waited for its Combo).
        ("support_rageforged_enraged_damage", Conditions.Enraged), ("damage_+%_final_per_combo_stack", Conditions.ComboExpended),
        ("support_combo_finisher_damage", Conditions.ComboFinisher),
        // Momentum.
        ("with_momentum", Conditions.Momentum), ("support_overflowing_channel_damage", Conditions.Overchannel), ("support_minion_pact_damage", Conditions.MinionPact),
        // Window of Opportunity.
        ("perfect_timing_damage", Conditions.Perfect),
        // Delayed Reaction.
        ("support_sunblast_hazard_hazard_damage", Conditions.Hazard),
        // Rigwald's Ferocity, Varashta's Blessing, Uhtred's Constellation and Rite, Arakaali's Lust.
        ("support_rigwald_damage_+%_final_in_weapon_set_one", Conditions.WeaponSetOne), ("support_rigwald_damage_+%_final_in_weapon_set_two", Conditions.WeaponSetTwo),
        ("per_different_command_in_last_8_seconds", Conditions.CommandsUsed15), ("per_different_cooldown_skill_in_last_8_seconds", Conditions.CooldownSkillsUsed8),
        ("if_used_life_flask_in_past_8_seconds", Conditions.LifeFlaskUsed8), ("support_debilitate_hit_damage_+%_final_per_poison_stack", Conditions.TargetPoisons),
        // Vorana's Siege.
        ("vs_isolated_enemies", Conditions.TargetIsolated),
    ];

    /// <summary>The conditions the server judges on a hit (<c>ConditionalDamage</c>: the target's and the player's life,
    /// and a projectile's continuation, <see cref="ProjectileContinuationPoe2.HitConditions"/>); a "more" with another
    /// condition is parsed but never applies (its bucket is "MoreConditional").</summary>
    public static readonly IReadOnlySet<string> Judged = new HashSet<string>(StringComparer.Ordinal)
    {
        Conditions.TargetLowLife, Conditions.TargetNotLowLife, Conditions.TargetFullLife, Conditions.UserLowLife,
        Conditions.ForkedProjectile, Conditions.PiercedEnemy, Conditions.ChainedHit,
        Conditions.UserHighMana, Conditions.TargetMoreLife, Conditions.TargetLessLife, Conditions.ProjectileAttackHit8, Conditions.ProjectileAttackHit4,
        Conditions.MeleeHit8, Conditions.MeleeHit4, Conditions.ElementalAilments, Conditions.FarAway, Conditions.CloseBy,
        Conditions.HasCharge, Conditions.HasInfusion, Conditions.HasFireInfusion, Conditions.HasColdInfusion, Conditions.HasLightningInfusion, Conditions.ChannelledSeconds, Conditions.NoFearSeconds, Conditions.ElementsUsed8, Conditions.BoltsReloaded4, Conditions.BoltsReloaded8,
        Conditions.CorpseConsumed, Conditions.CorpsesConsumed, Conditions.StunBuildup, Conditions.Detonation, Conditions.Momentum, Conditions.Overchannel, Conditions.MinionPact, Conditions.Perfect, Conditions.Vampiric, Conditions.Hazard,
        Conditions.TargetArmourBroken, Conditions.TargetFreezeConsumed, Conditions.Enraged, Conditions.ComboExpended, Conditions.ComboFinisher,
        Conditions.WeaponSetOne, Conditions.WeaponSetTwo, Conditions.CommandsUsed15, Conditions.CooldownSkillsUsed8, Conditions.LifeFlaskUsed8, Conditions.TargetPoisons, Conditions.TasalioStacks, Conditions.TargetIsolated,
    };

    // Words that make a "damage_+%_final" stat conditional (the server applies it only when the hit says so).
    static readonly string[] ConditionalWords =
    [
        "_vs_", "_while_", "_if_", "_per_", "_from_", "_when_", "_with_", "_against_", "consume", "randomise", "repeat_use",
        "_each_", "recently", "detonation", "perfect_timing", "combo", "enraged", "channelling", "offering",
        "command", "aftershock", "fissure", "hazard", "totem", "grenade", "spectral",
        "momnetum", "momentum", "no_fear", "mobility", "minion_pact",
    ];

    static readonly Dictionary<string, AilmentPoe2> AilmentWords = new()
    {
        ["ignite"] = AilmentPoe2.Ignite, ["ignition"] = AilmentPoe2.Ignite, ["shock"] = AilmentPoe2.Shock, ["conduction"] = AilmentPoe2.Shock,
        ["freeze"] = AilmentPoe2.Freeze, ["chill"] = AilmentPoe2.Chill, ["bleed"] = AilmentPoe2.Bleed, ["poison"] = AilmentPoe2.Poison,
        ["electrocute"] = AilmentPoe2.Electrocute,
    };

    static AilmentPoe2? AilmentIn(string name)
    {
        foreach (var (word, a) in AilmentWords) if (name.Contains(word)) return a;
        return null;
    }

    static DamageType? TypeNamed(string s) => s switch
    {
        "physical" => DamageType.Physical, "fire" => DamageType.Fire, "cold" => DamageType.Cold,
        "lightning" => DamageType.Lightning, "chaos" => DamageType.Chaos, _ => null,
    };

    internal const string MaximumPhysical = "support_heft_maximum_physical_damage_+%_final";

    /// <summary>One support stat into the modifiers; the ones not known go to <see cref="SkillModifiers.Unapplied"/>.</summary>
    public static string? ApplyStat(SkillModifiers m, string stat, int value)
    {
        double more = 1 + value / 100.0;
        switch (stat)
        {
            case "always_shock_wet_enemies": m.ShockDrenched |= value != 0; return "ShockDrenched";
            case "hits_ignore_enemy_fire_resistance": m.IgnoreFireResistance |= value != 0; return "IgnoreFireResistance";

            // Cost.
            case var s when s.StartsWith("support_") && s.EndsWith("cost_+%_final") && !s.Contains("spirit") && !s.Contains("life_cost"):
                m.CostMultiplier *= more; m.SupportCostFinal *= more; return "CostMultiplier";
            case "base_mana_cost_efficiency_+%": m.ManaCostEfficiency += value; return "ManaCostEfficiency";
            case "base_skill_cost_life_instead_of_mana_%": m.LifeInsteadOfMana += value; return "LifeInsteadOfMana";
            case "base_skill_ward_cost_as_%_of_life_and_mana_cost": m.WardOfCost += value; return "WardOfCost";
            // Einhar's Beastrite: "Supported Skills can only Damage Enemies on Low Life".
            case "can_only_damage_low_life_enemies": m.More.Add(new(-100, Condition: Conditions.TargetNotLowLife)); return "More";
            case "base_ward_cost_+": m.WardCostAdded += value; return "WardCostAdded";
            case "base_ward_cost_+_%_of_maximum_ward": m.WardCostOfMaximum += value; return "WardCostOfMaximum";
            case "base_skill_gain_es_cost_%_of_mana_cost": m.EnergyShieldOfMana += value; return "EnergyShieldOfMana";
            // Speed.
            case "attack_speed_+%": m.AttackSpeedIncrease += value; return "AttackSpeedIncrease";
            case "base_cast_speed_+%": m.CastSpeedIncrease += value; return "CastSpeedIncrease";
            case "active_skill_cast_speed_+%_final": m.CastSpeedMore *= more; return "CastSpeedMore";
            case "total_cast_time_+_ms": m.AddedCastMs += value; return "AddedCastMs";
            case "reload_speed_+%": m.ReloadSpeedIncrease += value; return "ReloadSpeedIncrease";
            case "support_double_barrel_crossbow_reload_speed_-%_final": m.ReloadSpeedMore *= 1 - value / 100.0; return "ReloadSpeedMore";
            case var s when s.StartsWith("support_") && s.EndsWith("_reload_speed_+%_final"): m.ReloadSpeedMore *= more; return "ReloadSpeedMore";
            case "support_dual_cascade_aftershocks_attack_speed_+%_final": m.AttackSpeedMore *= more; return "AttackSpeedMore";
            case var s when s.StartsWith("support_") && s.EndsWith("_skill_speed_+%_final") && !Conditional(s):
                m.AttackSpeedMore *= more; m.CastSpeedMore *= more; return "AttackSpeedMore";
            case var s when s.StartsWith("support_") && s.EndsWith("attack_speed_+%_final") && !Conditional(s) && !s.Contains("non_final"):
                m.AttackSpeedMore *= more; return "AttackSpeedMore";
            case var s when s.StartsWith("support_") && s.EndsWith("cast_speed_+%_final") && !Conditional(s):
                m.CastSpeedMore *= more; return "CastSpeedMore";
            // The walk during the action, in the skill's record (Poe2SkillRecordStats.PenaltyChange).
            case var s when s.StartsWith("support_") && s.EndsWith("_movement_speed_penalty_+%_final_while_performing_action"): return "WalkPenalty";
            // Projectiles.
            case "number_of_additional_projectiles": m.AdditionalProjectiles += value; return "AdditionalProjectiles";
            case "base_chance_to_pierce_%": m.PierceChance += value; return "PierceChance";
            case "always_pierce": m.AlwaysPierce = true; return "AlwaysPierce";
            case "number_of_chains": m.Chains += value; return "Chains";
            case "projectiles_fork": m.Fork = value != 0; return "Fork";
            case "chance_to_fork_extra_projectile_%": m.ForkExtraChance += value; return "ForkExtraChance";
            case "number_of_additional_forks_base": m.AdditionalForks += value; return "AdditionalForks";
            case "projectile_base_number_of_targets_to_pierce": m.PierceCount += value; return "PierceCount";
            case "chaining_range_+%": m.ChainRangeIncrease += value; return "ChainRangeIncrease";
            case "forking_angle_+%": m.ForkAngleIncrease += value; return "ForkAngleIncrease";
            case "projectiles_cannot_pierce" or "cannot_pierce": m.CannotPierce = true; return "CannotPierce";
            case "projectiles_cannot_fork": m.CannotFork = true; return "CannotFork";
            case "projectiles_cannot_chain" or "base_projectiles_cannot_chain": m.CannotChain = true; return "CannotChain";
            case var s when s.EndsWith("projectile_speed_+%_final"): m.ProjectileSpeedMore *= more; return "ProjectileSpeedMore";
            case "base_projectile_speed_+%" or "projectile_speed_+%": m.ProjectileSpeedIncrease += value; return "ProjectileSpeedIncrease";
            // Area.
            case "base_skill_area_of_effect_+%" or "curse_area_of_effect_+%": m.AreaIncrease += value; return "AreaIncrease";
            case "rare_monster_mod_area_of_effect_+%_final": m.AreaMore *= more; return "AreaMore";   // taken from a rare monster
            case var s when s.StartsWith("support_") && s.EndsWith("area_of_effect_+%_final") && !Conditional(s) && !s.Contains("minion"):
                m.AreaMore *= more; return "AreaMore";
            // Duration, cooldown, limit.
            case "skill_effect_duration_+%" or "base_skill_effect_duration_+%": m.DurationIncrease += value; return "DurationIncrease";
            case var s when s.StartsWith("support_") && s.EndsWith("skill_effect_duration_+%_final") && !Conditional(s):
                m.DurationMore *= more; return "DurationMore";
            case var s when s.StartsWith("support_") && s.EndsWith("skill_effect_and_damaging_ailment_duration_+%_final"):
                m.DurationMore *= more;
                foreach (var a in new[] { AilmentPoe2.Ignite, AilmentPoe2.Bleed, AilmentPoe2.Poison }) MulAilment(m.AilmentDurationMore, a, more);
                return "DurationMore";
            case "base_cooldown_speed_+%" or "support_cooldown_reduction_cooldown_recovery_+%": m.CooldownRecoveryIncrease += value; return "CooldownRecoveryIncrease";
            case "base_cooldown_speed_+%_final": m.CooldownRecoveryMore *= more; return "CooldownRecoveryMore";
            case "support_storm_skill_limit_+" or "base_limit_+": m.LimitAdded += value; return "LimitAdded";
            case "support_hourglass_display_cooldown_time_ms": m.AddedCooldownMs = Math.Max(m.AddedCooldownMs, value); return "AddedCooldownMs";
            // Ailments.
            case "support_overpower_hit_damage_stun_multiplier_+%_final": m.HitStunMore *= Math.Max(0, more); return "HitStunMore";
            case "base_chance_to_inflict_bleeding_%": Add(m.AilmentChance, AilmentPoe2.Bleed, value); return "AilmentChance";
            case "base_chance_to_poison_on_hit_%": Add(m.AilmentChance, AilmentPoe2.Poison, value); return "AilmentChance";
            case "mixed_maladies_poison_effect_+%_final_vs_bleeding": m.PoisonVsBleeding *= Math.Max(0, more); return "PoisonVsBleeding";
            case "mixed_maladies_bleed_effect_+%_final_vs_poisoned": m.BleedVsPoisoned *= Math.Max(0, more); return "BleedVsPoisoned";
            case "base_chance_to_ignite_%" or "base_chance_to_freeze_%" or "base_chance_to_shock_%":
                Add(m.AilmentChance, AilmentIn(stat)!.Value, value); return "AilmentChance";
            case "number_of_additional_poison_stacks": m.AdditionalPoisonStacks += value; return "AdditionalPoisonStacks";
            case "never_ignite": m.NeverInflicts.Add(AilmentPoe2.Ignite); return "NeverInflicts";
            case "never_shock": m.NeverInflicts.Add(AilmentPoe2.Shock); return "NeverInflicts";
            case "never_freeze": m.NeverInflicts.Add(AilmentPoe2.Freeze); return "NeverInflicts";
            case "cannot_cause_bleeding": m.NeverInflicts.Add(AilmentPoe2.Bleed); return "NeverInflicts";
            case "cannot_inflict_elemental_ailments" or "active_skill_never_freeze_shock_ignite":
                m.NeverInflicts.UnionWith([AilmentPoe2.Ignite, AilmentPoe2.Shock, AilmentPoe2.Freeze, AilmentPoe2.Chill, AilmentPoe2.Electrocute]); return "NeverInflicts";
            case var s when s.StartsWith("support_") && s.Contains("chance_to_") && s.EndsWith("_+%_final") && !Conditional(s) && AilmentIn(s) is { } a:
                MulAilment(m.AilmentChanceMore, a, more); return "AilmentChanceMore";
            case var s when s.StartsWith("support_ailment_cooldown_ailment_chance_+%_final"):
                foreach (var a in Enum.GetValues<AilmentPoe2>()) MulAilment(m.AilmentChanceMore, a, more);
                return "AilmentChanceMore";
            case "ignite_duration_+%" or "shock_duration_+%" or "freeze_duration_+%" or "chill_duration_+%" or "bleeding_duration_+%" or "base_bleed_duration_+%" or "poison_duration_+%":
                Add(m.AilmentDurationIncrease, AilmentIn(stat)!.Value, value); return "AilmentDurationIncrease";
            case var s when s.StartsWith("support_") && s.EndsWith("duration_+%_final") && !Conditional(s) && !s.Contains("on_self") && AilmentIn(s) is { } a:
                MulAilment(m.AilmentDurationMore, a, more); return "AilmentDurationMore";
            case "shock_effect_+%" or "chill_effect_+%" or "ignite_effect_+%":
                Add(m.AilmentEffectIncrease, AilmentIn(stat)!.Value, value); return "AilmentEffectIncrease";
            // The coated projectile's alone (InstanceSessionPoe2.ToxicResidue.cs).
            case "support_toxic_residue_poison_effect_+%_final" when InstanceSessionPoe2.ResidueCoatsOnly: return "Residue";
            case var s when s.StartsWith("support_") && s.EndsWith("_effect_+%_final") && !Conditional(s) && AilmentIn(s) is { } a:
                MulAilment(m.AilmentEffectMore, a, more); return "AilmentEffectMore";
            // "{0}% more Magnitude of Damaging Ailments" (Bleeding, Ignite and Poison: KeywordPopups DamagingAilments).
            case "support_swift_affliction_damaging_ailment_effect_+%_final":
                foreach (var a in new[] { AilmentPoe2.Ignite, AilmentPoe2.Bleed, AilmentPoe2.Poison }) MulAilment(m.AilmentEffectMore, a, more);
                return "AilmentEffectMore";
            case "faster_burn_%": Add(m.AilmentFaster, AilmentPoe2.Ignite, value); return "AilmentFaster";
            case "faster_poison_%": Add(m.AilmentFaster, AilmentPoe2.Poison, value); return "AilmentFaster";
            case "faster_bleed_%": Add(m.AilmentFaster, AilmentPoe2.Bleed, value); return "AilmentFaster";
            case "damaging_ailments_deal_damage_+%_faster":
                foreach (var a in new[] { AilmentPoe2.Ignite, AilmentPoe2.Bleed, AilmentPoe2.Poison }) Add(m.AilmentFaster, a, value);
                return "AilmentFaster";
            // Critical hits, accuracy.
            case "global_cannot_crit": m.CannotCrit = true; return "CannotCrit";
            case "critical_strike_chance_+%_vs_immobilised_enemies": m.CriticalVsImmobilised += value; return "CriticalVsImmobilised";
            case "support_unseen_critical_strike_chance_+%_final_vs_blinded_enemies": m.BlindsideChanceMore *= more; return "BlindsideChanceMore";
            case "support_unseen_critical_damage_multiplier_+%_final_vs_blinded_enemies": m.BlindsideBonusMore *= more; return "BlindsideBonusMore";
            case var s when s.StartsWith("support_") && s.EndsWith("critical_strike_chance_+%_final") && !Conditional(s):
                m.CriticalChanceMore *= more; return "CriticalChanceMore";
            case "critical_strike_chance_+%" or "base_critical_strike_chance_+%": m.CriticalChanceIncrease += value; return "CriticalChanceIncrease";
            case "support_reach_accuracy_within_2m_+%_final": m.CloseAccuracyMore *= more; return "CloseAccuracyMore";
            case var s when s.StartsWith("support_") && s.Contains("accura") && s.EndsWith("_+%_final") && !Conditional(s):
                m.AccuracyMore *= more; return "AccuracyMore";
            // Culling, recovery, leech.
            case "support_culling_strike_vs_rare_or_unique_enemy" or "culling_strike_vs_rare_or_unique_enemy":   // the second on 1.0
                m.CullsRareOrUnique = true; return "CullsRareOrUnique";
            case "support_empowered_culling_strike" or "culling_strike": m.CullsAll = true; return "CullsAll";
            case "recover_%_maximum_life_on_cull": m.LifeOnCullPercent += value; return "LifeOnCullPercent";
            case "recover_%_maximum_mana_on_cull": m.ManaOnCullPercent += value; return "ManaOnCullPercent";
            case "base_life_leech_from_physical_attack_damage_permyriad": m.LifeLeechPermyriad += value; return "LifeLeechPermyriad";
            case "base_mana_leech_from_physical_attack_damage_permyriad": m.ManaLeechPermyriad += value; return "ManaLeechPermyriad";
            // Minions.
            case var s when s.Contains("minion") && s.EndsWith("minion_damage_taken_+%_final"): m.MinionDamageTakenMore *= more; return "MinionDamageTakenMore";
            case var s when s.Contains("minion") && s.EndsWith("minion_damage_+%_final") && !Conditional(s): m.MinionDamageMore *= more; return "MinionDamageMore";
            case var s when s.EndsWith("minion_life_+%_final") && !Conditional(s): m.MinionLifeMore *= more; return "MinionLifeMore";
            case "supported_minion_skill_gem_level_+": m.MinionLevelAdded += value; return "MinionLevelAdded";
            // Tasalio's Rhythm: its text has the 15 % of a stack, no stat of the gem.
            case InstanceSessionPoe2.TasalioGain: m.More.Add(new(InstanceSessionPoe2.TasalioMore, Condition: Conditions.TasalioStacks)); return "More";
            case "support_debilitate_hit_damage_+%_final_max": return "More";   // the most of its "per_poison_stack"
            case "support_zerphis_legacy_area_of_effect_+%": m.AreaIncrease += value; return "AreaIncrease";
            // Heft, "more Maximum Physical Hit Damage": the calculators have it on the maximum alone (0x1426ca5f0).
            case MaximumPhysical: m.MaximumPhysicalMore += value; return "MaximumPhysicalMore";
            // No damage of a type.
            case SkillModifiers.PinpointBonus or SkillModifiers.OverextendBonus: return "CriticalBonusMore";
            case "base_critical_strike_multiplier_+": return "CriticalBonus";   // read from Stats (WithSupportCriticals)
            case "all_damage_gained_as_cold_instead": m.GainsAsCold = value != 0; return "GainsAsCold";
            case "deal_no_elemental_damage": m.NoDamage |= DamageTypeSet.Elemental; return "NoDamage";
            case "base_deal_no_chaos_damage": m.NoDamage |= DamageTypeSet.Chaos; return "NoDamage";
            case "deal_no_physical_damage" or "base_deal_no_physical_damage": m.NoDamage |= DamageTypeSet.Physical; return "NoDamage";
        }
        // Damage gained as extra: non_skill_base_all_damage_%_to_gain_as_fire, ..._physical_damage_%_to_gain_as_x.
        if (GainOrConvert(stat, "_to_gain_as_") is (var from, var to))
        {
            var key = (from, to);
            m.Gain[key] = m.Gain.GetValueOrDefault(key) + value;
            return "Gain";
        }
        if (GainOrConvert(stat, "_to_convert_to_") is ({ } source, var target))
        {
            var key = (source, target);
            m.Conversion[key] = m.Conversion.GetValueOrDefault(key) + value;
            return "Conversion";
        }
        // Trickster's Shard: the mimics' casts alone (FragmentSelf).
        if (stat == "skill_used_by_fractured_mimic_spell_damage_+%_final") return "FracturedMimic";
        // More / less damage: "<head>damage[_<mid>]_+%_final[_<tail>]".
        if (MoreDamage.Match(stat) is { Success: true } match && (!NotDamageMore.Any(stat.Contains) || stat.StartsWith("support_minion_pact_", StringComparison.Ordinal)))
        {
            string head = match.Groups["head"].Value, mid = match.Groups["mid"].Value;
            var scope = ScopeOf(head) | (mid.StartsWith("_over_time") ? HitScopePoe2.DamageOverTime : 0);
            string? condition = ConditionOf(stat);
            m.More.Add(new(value, TypesOf(head), scope, condition, stat.EndsWith(PerPiercedTarget, StringComparison.Ordinal)));
            return condition is null || Judged.Contains(condition) ? "More" : "MoreConditional";
        }
        m.Unapplied.Add(stat);
        return null;
    }

    /// <summary>The <see cref="SkillModifiers"/> member a support stat goes into (<see cref="ApplyStat"/> on a scratch
    /// instance), or null when the server does not model it: the gem coverage matrix's support column
    /// (scripts/re/poe2/gem_coverage.py, the Gateway's <c>poe2-gem-coverage</c>).</summary>
    public static string? Bucket(string stat, int value = 1) => ApplyStat(new SkillModifiers(), stat, value);

    static readonly System.Text.RegularExpressions.Regex MoreDamage =
        new(@"^(?<head>.*?)damage(?<mid>_.*?)?_\+%_final(?<tail>.*)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    // "damage_+%_final" stats that are not a more / less of the skill's damage (stun and freeze build-up, critical
    // damage, the minions' damage and damage taken, armour break, what the blades give to who stands near).
    static readonly string[] NotDamageMore = ["multiplier", "critical", "minion", "taken", "armour_break", "buried_blade_fountain"];

    static void Add(Dictionary<AilmentPoe2, int> d, AilmentPoe2 a, int v) => d[a] = d.GetValueOrDefault(a) + v;
    static void MulAilment(Dictionary<AilmentPoe2, double> d, AilmentPoe2 a, double f) => d[a] = d.GetValueOrDefault(a, 1) * f;

    // Words of a support's own name that are no condition: "Supported Skills deal {0}% more Damage" is the whole text of Upheaval's,
    // Seismic Upheaval's and Kaom's Madness' (support_additional_fissures_...), of Streamlined Rounds'
    // (support_auto_shotgun_...), Mobility's and Deadly Herald's; "Supported Offering Skills deal {0}% more Damage" of Sacrificial Offering's.
    static readonly string[] OwnNames = ["support_additional_fissures_", "support_auto_shotgun_", "support_mobility_", "support_deadly_heralds_", "support_ablation_offering_skill_"];

    static bool Conditional(string stat)
    {
        foreach (string name in OwnNames) if (stat.StartsWith(name, StringComparison.Ordinal)) stat = stat[name.Length..];
        return ConditionalWords.Any(stat.Contains) || !stat.EndsWith("_final");
    }

    // "<..>_<from>_damage_%_to_gain_as_<to>" or "<..>_all_damage_..." (from null): the damage types, or null. A
    // conditional gain (..._to_gain_as_fire_with_attacks_vs_burning_enemies) names no type at its end: null.
    static (DamageType? From, DamageType To)? GainOrConvert(string stat, string marker)
    {
        int at = stat.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0 || TypeNamed(stat[(at + marker.Length)..]) is not { } to) return null;
        string head = stat[..at];
        if (!head.EndsWith("_damage_%")) return null;
        string before = head[..^"_damage_%".Length];
        string last = before[(before.LastIndexOf('_') + 1)..];
        if (last == "all") return (null, to);
        return TypeNamed(last) is { } from ? (from, to) : null;
    }

    static DamageTypeSet TypesOf(string head)
    {
        head = head.Replace("elemental_armament_", "");   // the support's name: Attack Damage of every type
        foreach (var (token, types) in TypeTokens)
            if (head.Contains(token + "_")) return types;
        return DamageTypeSet.All;
    }

    static HitScopePoe2 ScopeOf(string head)
    {
        var scope = HitScopePoe2.Any;
        if (head.EndsWith("attack_") || head.Contains("_attack_skills_")) scope |= HitScopePoe2.Attack;
        if (head.EndsWith("spell_")) scope |= HitScopePoe2.Spell;
        if (head.Contains("melee_")) scope |= HitScopePoe2.Melee;
        if (head.EndsWith("projectile_")) scope |= HitScopePoe2.Projectile;
        if (head.EndsWith("area_")) scope |= HitScopePoe2.Area;
        // "more Hit Damage", "more Damage with Hits" (Controlled Destruction, Execute): their names do not say it.
        if (head.EndsWith("hit_") || head.StartsWith("support_controlled_destruction_") || head.StartsWith("support_executioner_")) scope |= HitScopePoe2.Hit;
        if (head.EndsWith("over_time_") || head.Contains("_over_time_")) scope |= HitScopePoe2.DamageOverTime;
        return scope;
    }

    /// <summary>The condition of a "more" stat's name (<see cref="Conditions"/>, or the stat itself when it has one the server
    /// does not know); null: none.</summary>
    internal static string? ConditionNamed(string stat) => ConditionOf(stat);

    static string? ConditionOf(string stat)
    {
        foreach (var (token, condition) in ConditionTokens) if (stat.Contains(token)) return condition;
        return Conditional(stat) ? stat : null;
    }
}
