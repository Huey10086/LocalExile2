using GameServer.Core.Protocol;

namespace GameServer.Core.World;

/// <summary>
/// What the server's stat engine makes of the passive tree's stats beyond wave 28's sheet and wave 104's combat rules
/// (Agents/docs/poe2-passive-tree.md): the keystones, the ascendancy notables and the common notables whose meaning maps
/// onto a mechanic the server already runs. Pure functions over the player's summed stats by Stats Id. The meaning of
/// every stat is the client's own English description (data/statdescriptions/passive_skill_stat_descriptions.csd and
/// stat_descriptions.csd on Steam build 26744644, read with scripts/re/poe2/stat_descriptions.py); the description is
/// quoted on each rule. Formulas the descriptions leave open are labelled with their source (Path of Building PoE2:
/// "web:github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2").
/// </summary>
public static class Poe2PassiveStats
{
    /// <summary>Whether the rules here apply (env <c>Game_POE2_PASSIVE_STATS</c>; on unless "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PASSIVE_STATS") != "0";

    // ---- The keystones (their single flag stat; descriptions quoted) ------------------------------------------------

    /// <summary>"Maximum Life is 1 / Immune to Chaos Damage and Bleeding".</summary>
    public const string ChaosInoculation = "keystone_chaos_inoculation";
    /// <summary>"Accuracy Rating is Doubled / Never deal Critical Hits".</summary>
    public const string ResoluteTechnique = "resolute_technique";
    /// <summary>"... Inherent Life granted by Strength is halved" (the two-handed wield and the triple requirements are
    /// the client's equip checks).</summary>
    public const string GiantsBlood = "keystone_giants_blood";
    /// <summary>"Cannot be Light Stunned / Cannot Dodge Roll or Sprint"; on 1.0 "Cannot be Light Stunned / Hits taken while
    /// Sprinting only cause 35% Heavy Stun buildup / Movement Speed bonus from Sprinting is halved" (the 35 % has nothing
    /// to act on: a hit does not heavy-stun a sprinting player on this server).</summary>
    public const string UnwaveringStance = "keystone_unwavering_stance";
    /// <summary>"You have no Mana / Skill Mana Costs Converted to Life Costs".</summary>
    public const string BloodMagic = "keystone_blood_magic";
    /// <summary>"Excess Life Recovery from Regeneration is applied to Energy Shield / Energy Shield does not Recharge".</summary>
    public const string ZealotsOath = "keystone_zealots_oath";
    /// <summary>"30% less Critical Damage Bonus when on Full Life / 30% more Critical Damage Bonus when on Low Life"; on 1.0
    /// "Deal 20% more Damage for 8 seconds when you are Hit by an Enemy while on Low Life / Hits against you have 50% more
    /// Critical Damage Bonus" (the second has nothing to act on: no monster's hit is critical on this server).</summary>
    public const string PainAttunement = "keystone_pain_attunement";
    /// <summary>"Convert 100% of maximum Energy Shield to maximum Mana / Mana Costs are Doubled".</summary>
    public const string EldritchBattery = "keystone_eldritch_battery";
    /// <summary>Mind Over Matter: "All Damage is taken from Mana before Life / 50% less Mana Recovery Rate".</summary>
    public const string MindOverMatter = "keystone_mana_shield";
    /// <summary>"Life Recharges instead of Energy Shield / 50% less Life Recovery from Flasks".</summary>
    public const string EternalYouth = "keystone_eternal_youth";
    /// <summary>"Cannot use Charms / 30% more Recovery from Flasks".</summary>
    public const string Oasis = "keystone_oasis";
    /// <summary>"50% more amount of Life Leeched / Leech Life 67% less quickly / Cannot Recover Life other than from Leech
    /// / Life Leech effects are not removed when Unreserved Life is Filled".</summary>
    public const string VaalPact = "keystone_vaal_pact";
    /// <summary>"Converts all Evasion Rating to Armour".</summary>
    public const string IronReflexes = "keystone_iron_reflexes";
    /// <summary>Resonance: "Gain Power Charges instead of Frenzy Charges / Gain Frenzy Charges instead of Endurance Charges
    /// / Gain Endurance Charges instead of Power Charges".</summary>
    public const string Resonance = "keystone_charge_cycle";
    /// <summary>"If you would gain a Charge, Allies in your Presence gain that Charge instead".</summary>
    public const string Conduit = "keystone_conduit";

    /// <summary>Indomitable Will: "Modifiers which add a percentage of maximum Energy Shield to your Stun or Ailment
    /// Threshold add a percentage of maximum Mana to your Stun or Ailment Threshold instead" (the client's
    /// calculators 0x1427df7b0, 0x1427df8d0 and 0x1427df9f0 read maximum_mana in place of maximum_energy_shield).</summary>
    public const string IndomitableWill = "keystone_add_mana_to_thresholds_instead_of_energy_shield";
    /// <summary>Embrace the Night: "You have no Spirit / Base Maximum Nightguard is 100 / +10 to Maximum Nightguard per Level
    /// / If you would lose Energy Shield or Life from taking Damage, Reserve that much Nightguard instead if able /
    /// Nightguard Reservation lasts for 5 seconds".</summary>
    public const string EmbraceTheNight = "keystone_darkness";
    /// <summary>"Withered you inflict also increases Chaos Hit Damage Taken / You deal no Damage over Time" (the server has no
    /// Withered, so the first has nothing to act on).</summary>
    public const string WitheringDisintegration = "keystone_withering_disintegration";
    /// <summary>"You can use Grenade Skills with any Main Hand Martial Weapon / Grenade Skills require consuming 10 Mana Flask
    /// charges".</summary>
    public const string TrarthanIngenuity = "keystone_trarthan_rebellion_technique";

    /// <summary>"Storm and Plant Spells: deal 50% more damage / cost 50% less / have 75% less duration" (0x1426b520c: ×1.5,
    /// 0x14276676e: ×0.5, 0x142732583: ×0.25, each with skill_is_storm_or_plant_spell).</summary>
    public const string WildsurgeIncantation = "keystone_wildsurge_incantation";
    public static bool Wildsurges(IReadOnlyDictionary<string, int>? s, IReadOnlySet<string> types) =>
        Enabled && s is not null && Has(s, WildsurgeIncantation) && types.Contains("Spell") && (types.Contains("Storm") || types.Contains("Plant"));

    /// <summary>The keystones above with the server mechanic each acts on (the coverage doc's table).</summary>
    public static readonly IReadOnlyDictionary<string, string> ImplementedKeystones = new Dictionary<string, string>
    {
        [ChaosInoculation] = "sheet life 1; chaos part of hits 0; no bleeding",
        [ResoluteTechnique] = "accuracy x2; no critical hits",
        [GiantsBlood] = "life per strength halved",
        [UnwaveringStance] = Poe2Build.Is100 ? "no light stun; sprint speed bonus halved" : "no light stun; dodge roll and sprint refused",
        [BloodMagic] = "no mana; mana costs paid with life",
        [ZealotsOath] = "excess life regeneration to energy shield; no ES recharge",
        [PainAttunement] = Poe2Build.Is100 ? "damage x1.2 for 8 s after a hit taken on low life" : "crit bonus x0.7 at full life, x1.3 on low life",
        [EldritchBattery] = "ES converted to mana; mana costs x2",
        [MindOverMatter] = "damage from mana before life; mana regeneration x0.5",
        [EternalYouth] = "life recharges instead of ES; life flasks x0.5",
        [Oasis] = "charms do not trigger; flask recovery x1.3",
        [VaalPact] = "life leech x1.5 amount, x0.33 rate; no other life recovery",
        [IronReflexes] = "evasion becomes armour",
        [Resonance] = "frenzy->power, endurance->frenzy, power->endurance",
        [Conduit] = "the allies in the presence gain the player's charges",
        [IndomitableWill] = "stun and ailment threshold from mana instead of ES",
        [EmbraceTheNight] = "no Spirit; damage reserves Nightguard before ES and life",
        [WitheringDisintegration] = "the player's damage over time 0; withered raises chaos hits",
        [TrarthanIngenuity] = "grenades with any martial weapon, for 10 mana flask charges",
    };

    static int S(IReadOnlyDictionary<string, int>? s, string id) => s?.GetValueOrDefault(id) ?? 0;

    /// <summary>Whether a flag stat is set.</summary>
    public static bool Has(IReadOnlyDictionary<string, int>? s, string id) => S(s, id) != 0;

    // ---- The sheet ------------------------------------------------------------------------------------------------

    /// <summary>The sheet's multipliers: the "more" factors of maximum life and mana (titan_maximum_life_+%_final "{0}%
    /// more Maximum Life", oracle_maximum_life_+%_final / oracle_maximum_mana_+%_final "{0}% less maximum Life / Mana"),
    /// gemling_all_attributes_+%_final ("{0}% less Attributes"), and the per-attribute life and mana
    /// (gemling_double_basic_attribute_bonuses "Inherent bonuses gained from Attributes are doubled"; Giant's Blood halves
    /// the life of strength).</summary>
    public readonly record struct Sheet(double LifeMore, double ManaMore, double AttributesMore, int LifePerStrength, int ManaPerIntelligence,
        int AccuracyPerDexterity, bool LifeIsOne, bool NoMana, bool EnergyShieldToMana, bool GemRequirementsByHighest, bool EvasionToArmour)
    {
        /// <summary>Beidat's Gaze (ascendancy_beidats_gaze_mana_+_per_X_maximum_life 6): one mana per so much maximum life, added
        /// to the base before the increases as the client's calculator does (0x1426486d0, build 27491293); 0 for none.</summary>
        public int LifePerBaseMana { get; init; }

        /// <summary>Beidat's Hand (ascendancy_beidats_hand_energy_shield_+_per_X_maximum_life 8), the same for the base energy
        /// shield (0x14264a720).</summary>
        public int LifePerBaseEnergyShield { get; init; }
    }

    /// <summary>The sheet rules of a stat bag; with <see cref="Enabled"/> off, the plain ones (2 life a strength, 2 mana
    /// an intelligence, 8 accuracy a dexterity, no more factors).</summary>
    public static Sheet SheetOf(IReadOnlyDictionary<string, int>? s)
    {
        if (!Enabled || s is null)
            return new(1, 1, 1, 2, 2, Poe2CombatRules.AccuracyPerDexterity, false, false, false, false, false);
        int doubled = Has(s, "gemling_double_basic_attribute_bonuses") ? 2 : 1;
        // The base is 2 life a strength (Poe2CharacterStats.LifePerStrength); Giant's Blood halves it.
        // Iron Will and Iron Grip: "no inherent bonus from Strength" (virtual_gain_no_inherent_bonus_from_strength, 0x14281d980).
        int lifePerStrength = Has(s, AlternateStrength) || Has(s, "keystone_iron_will") || Has(s, "keystone_iron_grip") ? 0 : 2 * doubled / (Has(s, GiantsBlood) ? 2 : 1);
        return new(
            LifeMore: More(S(s, "titan_maximum_life_+%_final")) * More(S(s, "oracle_maximum_life_+%_final")) * More(S(s, "maximum_life_+%_final_from_caster_weapon_runic_ward_socketable")),
            ManaMore: More(S(s, "oracle_maximum_mana_+%_final")),
            AttributesMore: More(S(s, "gemling_all_attributes_+%_final")),
            LifePerStrength: lifePerStrength, ManaPerIntelligence: Has(s, AlternateIntelligence) ? 0 : 2 * doubled,
            AccuracyPerDexterity: Has(s, AlternateDexterity) ? 0 : Poe2CombatRules.AccuracyPerDexterity * doubled,
            LifeIsOne: Has(s, ChaosInoculation), NoMana: Has(s, BloodMagic), EnergyShieldToMana: Has(s, EldritchBattery),
            GemRequirementsByHighest: Has(s, "gem_requirements_can_be_satisfied_by_highest_attribute"),
            EvasionToArmour: Has(s, IronReflexes))
        {
            LifePerBaseMana = S(s, "ascendancy_beidats_gaze_mana_+_per_X_maximum_life"),
            LifePerBaseEnergyShield = S(s, "ascendancy_beidats_hand_energy_shield_+_per_X_maximum_life"),
        };
    }

    static double More(int percent) => Math.Max(0, 1 + percent / 100.0);

    /// <summary>The keystones of Heroic Tragedy: no bonus of the attribute's own, and "1% increased ... per 2" of it: Black Scythe
    /// Training strength for energy shield, Circular Teachings dexterity for armour, Knightly Tenets intelligence for evasion. Whole
    /// twos count, among the other increases (the client's combined_energy_shield_+%, combined_armour_+% and
    /// combined_evasion_rating_+%, run on build 27491293).</summary>
    public const string AlternateStrength = "keystone_alternate_strength_bonus", AlternateDexterity = "keystone_alternate_dexterity_bonus",
        AlternateIntelligence = "keystone_alternate_intelligence_bonus";

    /// <summary>Undying Hate's Sacrifice of Blood (InstanceSessionPoe2.AbyssalKeystones.cs).</summary>
    public const string TecrodsBrutality = "keystone_tecrods_brutality";

    // ---- Skills: the player's stats that act as the supports' do (SupportsPoe2.ApplyStat) --------------------------

    /// <summary>
    /// The player's stats that change every skill as a support's would, translated to the names
    /// <c>SupportsPoe2.ApplyStat</c> takes, for a skill with <paramref name="types"/> (ActiveSkillTypes): the action speed
    /// (attack_speed_+% "increased Attack Speed" on attacks, base_cast_speed_+% on spells, attack_and_cast_speed_+% "{0}%
    /// increased Attack and Cast Speed" on both, skill_speed_+% "increased Skill Speed" on both), the area
    /// (base_skill_area_of_effect_+%, attack_area_of_effect_+% "for Attacks", spell_area_of_effect_+% "for Spells"), the
    /// duration, projectile speed, pierce and count, and the ailments' base chances, durations and effects. Not here: the
    /// critical chance (wave 104's rules read the player's stat), the cooldown recovery (base_cooldown_speed_+%, the
    /// cooldown rules read it), Eldritch Battery's doubled cost (<see cref="CostMore"/>).
    /// Skill speed adds to attack and cast speed increases (web:poe2wiki.net/wiki/Skill_speed and
    /// web:mobalytics.gg/poe-2/guides/skill-speed: increases to Skill Speed stack additively with Attack and Cast Speed;
    /// the client's calculator is not decoded).
    /// </summary>
    public static IEnumerable<(string Stat, int Value)> SkillStats(IReadOnlyDictionary<string, int>? s, IReadOnlyCollection<string>? types)
    {
        if (!Enabled || s is null || s.Count == 0) yield break;
        var t = types ?? [];
        bool known = t.Count > 0;
        bool attack = !known || t.Contains("Attack"), spell = known && t.Contains("Spell") && !t.Contains("Attack");
        // stable_combined_attack_and_cast_speed_+% and virtual_skill_speed_+%: of the elements' and the channelled skills.
        int both = S(s, "attack_and_cast_speed_+%") + S(s, "skill_speed_+%")
            + (t.Contains("Lightning") ? S(s, "attack_and_cast_speed_+%_with_lightning_skills") : 0)
            + (t.Contains("Lightning") || t.Contains("Fire") || t.Contains("Cold") ? S(s, "attack_and_cast_speed_+%_with_elemental_skills") : 0)
            + (t.Contains("Channel") ? S(s, "skill_speed_+%_with_channelling_skills") : 0);
        // "Increases and Reductions to Minion Attack Speed also affect you" (virtual_minion_attack_speed_+%, 0x142796800 and its like).
        int minions = attack && S(s, "additive_modifiers_to_minion_attack_speed_also_affect_you") != 0 ? S(s, "minion_attack_speed_+%") + S(s, "minion_attack_and_cast_speed_+%") : 0;
        if (attack && S(s, "attack_speed_+%") + minions + (t.Contains("Bow") ? S(s, "bow_attack_speed_+%") : 0) + both is var a and not 0) yield return ("attack_speed_+%", a);
        if (spell && S(s, "base_cast_speed_+%") + (t.Contains("Cold") ? S(s, "cast_speed_for_cold_skills_+%") : 0)
            + (t.Contains("AppliesCurse") ? S(s, "curse_cast_speed_+%") : 0) + both is var c and not 0) yield return ("base_cast_speed_+%", c);
        if (spell && S(s, "total_cast_time_+_ms") is var added and not 0) yield return ("total_cast_time_+_ms", added);
        int area = S(s, "base_skill_area_of_effect_+%") + (attack ? S(s, "attack_area_of_effect_+%") : 0) + (spell ? S(s, "spell_area_of_effect_+%") : 0);
        if (area != 0) yield return ("base_skill_area_of_effect_+%", area);
        foreach (var (type, stat, into) in OfSkillType)
            if (t.Contains(type) && S(s, stat) is var own and not 0 && !(into is SlamAftershock or SurpassingFissures && t.Contains("SummonsTotem"))) yield return (into, own);   // "Slam Skills you use yourself" (0x142800c10), 0x142803700
        // Leave No Trace makes more skills Detonators (skill_is_detonator_skill, 0x14282f010).
        if (!t.Contains("Detonator") && t.Contains("Area") && t.Contains("Fire") && !t.Contains("Persistent") && S(s, "non_persistent_area_fire_skills_are_detonators") != 0
            && S(s, "detonator_skill_area_of_effect_+%") is var detonators and not 0) yield return ("base_skill_area_of_effect_+%", detonators);
        // "Spells fire {0} additional Projectiles / Spells fire Projectiles in a circle": the count 0x14278e505, the circle 0x1427900e0.
        if (t.Contains("Spell") && t.Contains("Projectile") && S(s, SpellCircle) is > 0 and var round)
        {
            yield return ("number_of_additional_projectiles", round);
            yield return (Nova, 1);
        }
        // "Shapeshift Slam Skills you use yourself".
        if (t.Contains("Slam") && t.Contains("Shapeshift") && !t.Contains("SummonsTotem") && S(s, ShapeshiftSlamAftershock) is var beast and not 0) yield return (SlamAftershock, beast);
        foreach (string id in PassThrough)
            if (S(s, id) is var v and not 0) yield return (id, v);
        if (S(s, "base_poison_duration_+%") is var p and not 0) yield return ("poison_duration_+%", p);
        if (S(s, "base_bleed_duration_+%") is var b and not 0) yield return ("bleeding_duration_+%", b);
    }

    /// <summary>Whether the stats change any skill: a spell's and a bow's own (cast speed alone is no attack's).</summary>
    public static bool ChangesSkills(IReadOnlyDictionary<string, int>? s) =>
        SkillStats(s, ["Attack", "Bow"]).Any() || SkillStats(s, ["Spell"]).Any()
        || Enabled && s is not null && (S(s, "base_maximum_seals_for_skill") != 0 || S(s, "seal_gain_frequency_+%") != 0 || OfSkillType.Any(o => S(s, o.Stat) != 0) || S(s, Protocol.Instance.SkillCooldownPoe2.AddedUnlessInstant) != 0
            || S(s, ShapeshiftSlamAftershock) != 0 || S(s, TemporaryMinionLimit) != 0 || OfElement.Any(id => S(s, id) != 0) || S(s, BlueSupportsCost) != 0 || S(s, ElementalLimit) != 0 || ElementLimits.Any(l => S(s, l.Stat) != 0) || PerConnectedSupport.Any(c => S(s, c.Stat) != 0)
            || s.Any(x => x.Value != 0 && x.Key.Contains("movement_speed_penalty_+%", StringComparison.Ordinal)));   // Poe2SkillRecordStats.PenaltyChange

    /// <summary>"Skills from Corrupted Gems have {0}% of Mana Costs Converted to Life Costs": in one sum with the other shares, for a gem
    /// with is_corrupted_gem (0x1427ecea6).</summary>
    public const string CorruptedLifeCost = "skills_from_corrupted_gems_cost_life_instead_of_%_mana_cost";

    /// <summary>The maximum Runic Ward, in the summed stats as a value of its own (InstanceSessionPoe2.PassiveStatBag).</summary>
    public const string MaximumWard = "maximum_ward";

    public const string TrustedKinship = "keystone_2_companions";

    /// <summary>Tactician's Whoever Pays Best, "Skills can store up to double their maximum Glory".</summary>
    public const string DoubleGlory = "skills_maximum_glory_is_double_required_glory";

    /// <summary>"+{0} to Limit for Fire Skills", and the like: parts of virtual_total_limit_+ (0x14275d7c0).</summary>
    public static readonly (string Type, string Stat)[] ElementLimits = [("Fire", "fire_skill_limit_+"), ("Cold", "cold_skill_limit_+"), ("Lightning", "lightning_skill_limit_+")];

    /// <summary>A volley all round, and the worn stat that gives it to spells with more projectiles.</summary>
    public const string Nova = "projectiles_nova", SpellCircle = "spell_projectile_skills_fire_X_additional_projectiles_in_a_circle";

    static readonly string[] OfElement =
    [
        "attack_and_cast_speed_+%_with_lightning_skills", "attack_and_cast_speed_+%_with_elemental_skills", "skill_speed_+%_with_channelling_skills",
        "cast_speed_for_cold_skills_+%", "base_skill_cost_efficiency_+%", "base_attack_skill_cost_efficiency_+%",
        "base_spell_skill_cost_efficiency_+%", "base_ward_cost_efficiency_+%", MaximumWard,
        "base_mana_cost_efficiency_+%_of_mark_skills", "base_mana_cost_efficiency_+%_of_channelling_skills", "base_mana_cost_efficiency_+%_of_command_skills", "base_mana_cost_efficiency_+%_of_curse_skills", "curse_cast_speed_+%",
        "chance_to_fire_1_additional_projectile_%_with_rollover", "chance_to_fire_1_additional_projectile_%_with_rollover_with_bow_attacks",
        "base_mana_cost_-%", "spells_cost_life_instead_of_mana_%", DoubleGlory, SpellCircle,
        "sand_disk_movement_speed_+%", "sand_disk_area_of_effect_+%",
        "keystone_lord_of_the_wilds", TrustedKinship, "reservation_efficiency_+%_of_companion_skills", "base_reservation_efficiency_+%", "base_spirit_reservation_efficiency_+%", "reservation_efficiency_+%_of_herald_skills", "reservation_efficiency_+%_of_meta_skills",
        "reservation_efficiency_+%_of_undead_minion_skills", "reservation_efficiency_+%_of_minion_skills", "reservation_efficiency_+%_of_non_minion_skills",
    ];

    // The stats of what is held, by the weapon type (ItemClasses' wieldable type) of the main hand, and what they add to. The type
    // sets of the one- and two-handed ones are the client's (combined_main_hand_attack_speed_+% 0x142710000, stable_skill_area_of_effect_+%,
    // combined_projectile_speed_+% 0x142716200, run for every type). Inferred: no calculator of the client reads those named after a
    // weapon, so they are taken to count with that weapon, as their text says.
    static readonly int[] OneHandedMelee = [1, 3, 4, 5, 14, 17, 20], TwoHandedMelee = [8, 9, 10, 15, 16, 26];
    /// <summary>Whether a wieldable type is a one-handed weapon's (the client's set for one_handed_attack_speed_+%).</summary>
    public static bool OneHanded(int weapon) => weapon is 2 or 13 || OneHandedMelee.Contains(weapon);

    /// <summary>Whether a wieldable type is a two-handed melee weapon's.</summary>
    public static bool TwoHandedMeleeWeapon(int weapon) => TwoHandedMelee.Contains(weapon);

    /// <summary>What lengthens a melee attack's reach, in cells ("metres": ten of them).</summary>
    public const string MeleeRange = "melee_range_+";

    static readonly (string Stat, string Into, int[] Types)[] OfWeapon =
    [
        ("one_handed_melee_attack_speed_+%", "attack_speed_+%", OneHandedMelee), ("one_handed_attack_speed_+%", "attack_speed_+%", [.. OneHandedMelee, 2, 13]),
        ("two_handed_melee_attack_speed_+%", "attack_speed_+%", TwoHandedMelee),
        ("axe_attack_speed_+%", "attack_speed_+%", [4, 9]), ("sword_attack_speed_+%", "attack_speed_+%", [3, 8]), ("dagger_attack_speed_+%", "attack_speed_+%", [1]),
        ("spear_attack_speed_+%", "attack_speed_+%", [17]), ("quarterstaff_attack_speed_+%", "attack_speed_+%", [16]), ("flail_attack_speed_+%", "attack_speed_+%", [20]),
        ("crossbow_attack_speed_+%", "attack_speed_+%", [18]),
        ("two_handed_melee_area_of_effect_+%", "base_skill_area_of_effect_+%", TwoHandedMelee),
        ("attack_area_of_effect_+%_while_wielding_quarterstaff", "attack_area_of_effect_+%", [16]),
        // A slam with a mace (virtual_main_hand_slam_surpassing_aftershock_chance_%, 0x14011b6d0).
        ("your_mace_slam_aftershock_chance_%", "your_slam_aftershock_chance_%", [5, 10]), ("mace_slam_aftershock_chance_%", "your_slam_aftershock_chance_%", [5, 10]),
        ("projectile_speed_+%_with_daggers", "base_projectile_speed_+%", [1]),
        // The one- and two-handed ones are the client's sets (virtual_main_hand_total_attack_distance_+, 0x142779510).
        ("melee_range_+_with_sword", MeleeRange, [3, 8]), ("melee_range_+_with_dagger", MeleeRange, [1]),
        ("melee_range_+_with_one_handed", MeleeRange, OneHandedMelee), ("melee_range_+_with_two_handed", MeleeRange, TwoHandedMelee),
    ];

    /// <summary>The stats with those of what is held (its wieldable type) added to their general ones; the same when there are none.</summary>
    public static Dictionary<string, int> WithHeld(Dictionary<string, int> s, int weapon, bool dual, bool shield)
    {
        Dictionary<string, int>? with = null;
        void Add(string stat, string into, bool holds)
        {
            if (holds && s.GetValueOrDefault(stat) is var v and not 0)
                (with ??= new(s, StringComparer.Ordinal))[into] = with.GetValueOrDefault(into) + v;
        }
        foreach (var (stat, into, held) in OfWeapon) Add(stat, into, held.Contains(weapon));
        Add("attack_speed_while_dual_wielding_+%", "attack_speed_+%", dual);
        Add("attack_speed_+%_while_holding_shield", "attack_speed_+%", shield);
        if (dual) (with ??= new(s, StringComparer.Ordinal))[DualWielding] = 1;
        return with ?? s;
    }

    /// <summary>The player holds two weapons: what a gem's own stats ask for (SupportsPoe2.Modifiers).</summary>
    public const string DualWielding = "attack_is_dual_wielding";

    /// <summary>The player's stats a totem skill reads itself (InstanceSessionPoe2.PlaceTotem).</summary>
    public static readonly IReadOnlyList<string> TotemStats =
        ["summon_totem_cast_speed_+%", "totem_placement_range_+%", "totem_duration_+%", "totem_range_+%", "totem_skill_attack_speed_+%",
            "totem_skill_skill_speed_+%", "skill_speed_+%"];

    // The increases of one kind of skill, in the same sum as the general one: the client's stable_skill_area_of_effect_+%,
    // virtual_skill_effect_duration_+% (a curse's own in combined_curse_duration_+%, 0x142734130), virtual_cooldown_speed_+% (0x142793f50)
    // and hundred_times_non_spell_casts_per_second (0x14275a890, a warcry's and a mark's: skill speed does not count there).
    /// <summary>What a skill reads from its modifiers' stats, not from a field of its own: the player's part goes there too.</summary>
    public const string AddedUses = "base_added_cooldown_count", SlamAftershock = "slam_aftershock_chance_%", ShapeshiftSlamAftershock = "shapeshift_slam_skill_aftershock_chance_%",
        FissureChance = "skill_additional_fissure_chance_%", SurpassingFissures = "surpassing_chance_%_to_create_an_additional_fissure", FissureBranch = "surpassing_chance_%_for_fissures_to_branch",
        HazardRearm = "hazard_rearm_surpassing_%_chance", ExplodeTwice = "grenade_skill_%_chance_to_explode_twice", FinalStrikeAgain = "repeat_last_step_of_combo_attack", Splits = "projectile_number_to_split";

    /// <summary>"{0}% increased Projectile Speed with this Weapon" of the main hand, as one of the player's (not a name of the client's).</summary>
    public const string WeaponProjectileSpeed = "main_hand_local_projectile_speed_+%";

    /// <summary>Those stats.</summary>
    public static readonly IReadOnlySet<string> ReadBySkills = new HashSet<string>(StringComparer.Ordinal) { AddedUses, SlamAftershock, FissureChance, SurpassingFissures, FissureBranch, HazardRearm, ExplodeTwice, Splits, Nova, ProjectileRange, FinalStrikeAgain, BellHits, DazeChance,
        SwordEcho, ParryKeepsStance, InstantReload, Poe2ProjectileCount.DaggerDoubles, Poe2ProjectileCount.TwoMoreChance, Poe2ProjectileCount.MergingDoubles, Poe2ProjectileCount.BowRainArrows, Poe2ProjectileCount.RepeatChance, Poe2ProjectileCount.ChainChance,
        Protocol.Instance.ProjectileContinuationPoe2.TerrainChainChance };

    /// <summary>The client reads these from the skill too, its own and the player's in one sum: 0x14275dcd0, 0x142781fe0.</summary>
    public const string BellHits = "bell_hit_limit", DazeChance = "base_chance_to_daze_%";

    /// <summary>"Sword Skills used from Ready Stance have {0}% chance to be Echoed", which the client rolls itself (0x141d804bf), and what
    /// lets a shield's Parry keep the stance (0x1427cc7b1).</summary>
    public const string SwordEcho = "sword_skills_used_from_readied_stance_gain_additional_echoing_strike_chance_%",
        ParryKeepsStance = "shield_parry_mantains_readied_stance_state";

    /// <summary>"{0}% chance when you Reload a Crossbow to be immediate": the client's reload rolls it itself (0x141c7e530).</summary>
    public const string InstantReload = "%_chance_for_crossbow_reload_to_be_instant";

    // The range of an attack's projectiles (0x141b1ba30, read by Poe2MonsterVolley.RangeCellsOf).
    const string ProjectileRange = "projectile_attack_range_+%";

    static readonly (string Type, string Stat, string Into)[] OfSkillType =
    [
        ("AppliesCurse", "curse_area_of_effect_+%", "base_skill_area_of_effect_+%"), ("Warcry", "warcry_skill_area_of_effect_+%", "base_skill_area_of_effect_+%"),
        ("Herald", "area_of_effect_+%_with_herald_skills", "base_skill_area_of_effect_+%"), ("Hazard", "hazard_area_of_effect_+%", "base_skill_area_of_effect_+%"), ("TriggeredByTrap", "hazard_area_of_effect_+%", "base_skill_area_of_effect_+%"),
        ("Detonator", "detonator_skill_area_of_effect_+%", "base_skill_area_of_effect_+%"), ("Fragment", "fragment_skill_area_of_effect_+%", "base_skill_area_of_effect_+%"),
        ("Grenade", "grenade_skill_area_of_effect_+%", "base_skill_area_of_effect_+%"),
        ("CreatesMinion", "base_minion_duration_+%", "skill_effect_duration_+%"), ("AppliesCurse", "base_curse_duration_+%", "skill_effect_duration_+%"), ("AppliesCurse", "curse_skill_effect_duration_+%", "skill_effect_duration_+%"), ("Grenade", "grenade_skill_duration_+%", "skill_effect_duration_+%"),   // 0x1427317dc, 0x1427320c6
        ("Warcry", "warcry_duration_+%", "skill_effect_duration_+%"),
        ("Mark", "mark_skill_duration_+%", "skill_effect_duration_+%"), ("Banner", "banner_duration_+%", "skill_effect_duration_+%"),
        ("Plant", "plant_skill_effect_duration_+%", "skill_effect_duration_+%"), ("CreatesFissure", "fissure_skill_duration_+%", "skill_effect_duration_+%"),
        ("Warcry", "warcry_cooldown_speed_+%", "base_cooldown_speed_+%"), ("Grenade", "grenade_skill_cooldown_speed_+%", "base_cooldown_speed_+%"),
        ("Spell", "base_spell_cooldown_speed_+%", "base_cooldown_speed_+%"),
        ("ThrowsTrap", "placing_traps_cooldown_recovery_+%", "base_cooldown_speed_+%"),
        // Inferred: no calculator of the client reads it; the text says "Slam Skills have {0}% increased Area of Effect".
        ("Slam", "slam_skill_area_of_effect_+%", "base_skill_area_of_effect_+%"),
        ("Banner", "banner_area_of_effect_+%", "base_skill_area_of_effect_+%"), ("Offering", "offering_area_of_effect_+%", "base_skill_area_of_effect_+%"), ("Offering", "offering_duration_+%", "skill_effect_duration_+%"),
        // Grenades' uses (0x1427d9e80) and projectiles (0x14278df30), one sum each with the general ones.
        ("Grenade", "grenade_skill_cooldown_count_+", AddedUses), ("Grenade", ExplodeTwice, ExplodeTwice), ("Grenade", "grenade_skill_number_of_additional_projectiles", "number_of_additional_projectiles"),
        ("CreatesFissure", FissureChance, FissureChance), ("CreatesFissure", SurpassingFissures, SurpassingFissures), ("CreatesFissure", FissureBranch, FissureBranch), ("Hazard", HazardRearm, HazardRearm), ("ThrowsTrap", "trap_rearm_surpassing_%_chance", HazardRearm),   // 0x141ed1e1a
        // Hrimnor's Hymn (its value is 100): one more aftershock whatever the chance (0x142801580). Arrows: 0x142716e30. Storms: 0x14275da0b.
        ("Slam", "unique_hrimnors_hymn_slams_you_use_+1_aftershock", SlamAftershock), ("Bow", "base_arrow_speed_+%", "base_projectile_speed_+%"), ("Storm", "storm_skill_limit_+", "base_limit_+"),
        // The rest of virtual_total_limit_+ (0x14275d7c0); the elements' common one is SupportsPoe2's.
        ("Orb", "orb_skill_limit_+", "base_limit_+"), ("Plant", "plant_skill_limit_+", "base_limit_+"),
        ("Hazard", "hazard_skill_limit_+", "base_limit_+"), ("CreatesFissure", "fissure_skills_limit_+", "base_limit_+"),      // the elements': ElementLimits
        ("Attack", WeaponProjectileSpeed, "base_projectile_speed_+%"), ("Lightning", "lightning_skill_additional_chains", "number_of_chains"),   // 0x142790598
        ("Slam", "your_slam_aftershock_chance_%", SlamAftershock), ("Slam", SlamAftershock, SlamAftershock), ("Attack", ProjectileRange, ProjectileRange),
        // An arrow is a projectile of a bow skill (skill_can_fire_arrows, 0x14275d220); unscaled_number_of_additional_arrows adds the two.
        ("FiresArrows", "number_of_additional_arrows", "number_of_additional_projectiles"),
        ("PerformsFinalStrike", FinalStrikeAgain, FinalStrikeAgain),
        // additional_chain_chance_% (0x142790630): the weapon's of an attack, any skill's and a lightning skill's in one sum.
        ("Attack", Poe2ProjectileCount.WeaponChainChance, Poe2ProjectileCount.ChainChance), ("Attack", "base_additional_chain_chance_%", Poe2ProjectileCount.ChainChance),
        ("Spell", "base_additional_chain_chance_%", Poe2ProjectileCount.ChainChance), ("Lightning", "lightning_skill_additional_chain_chance_%", Poe2ProjectileCount.ChainChance),
        // What the client's action rolls or counts with itself: 0x14278e810, 0x141d7c223, 0x141d78b9c, 0x141d83164.
        ("Spell", "spell_skills_fire_2_additional_projectiles_final_chance_%", Poe2ProjectileCount.TwoMoreChance), ("Merging", Poe2ProjectileCount.MergingDoubles, Poe2ProjectileCount.MergingDoubles),
        ("DaggerSkill", Poe2ProjectileCount.DaggerDoubles, Poe2ProjectileCount.DaggerDoubles), ("CrossbowAmmoSkill", InstantReload, InstantReload),
        ("SwordSkill", SwordEcho, SwordEcho), ("ShieldParry", ParryKeepsStance, ParryKeepsStance),
        ("Rain", Poe2ProjectileCount.BowRainArrows, Poe2ProjectileCount.BowRainArrows), ("Attack", Poe2ProjectileCount.RepeatChance, Poe2ProjectileCount.RepeatChance),
        // Bolts: 0x1427b61b0, only of a crossbow skill. Rain: 0x14278df30, the grenades' sum. Traps' uses: 0x1427d9e80, too.
        ("CrossbowSkill", "crossbow_bolt_additional_number_of_targets_to_pierce", "projectile_base_number_of_targets_to_pierce"),
        ("Rain", "rain_skills_fire_X_additional_projectiles", "number_of_additional_projectiles"), ("ThrowsTrap", "trap_skill_added_cooldown_count", AddedUses),
        ("Bow", "arrows_fork", "projectiles_fork"), ("Projectile", Splits, Splits),
        ("Projectile", Protocol.Instance.ProjectileContinuationPoe2.TerrainChainChance, Protocol.Instance.ProjectileContinuationPoe2.TerrainChainChance),   // 0x141d01640
        ("Melee", "melee_attack_speed_+%", "attack_speed_+%"), ("Spell", "spell_skill_projectile_speed_+%", "base_projectile_speed_+%"),
        ("CrossbowSkill", "projectile_speed_+%_with_crossbow_skills", "base_projectile_speed_+%"),
        // A bolt flies with the modifiers of the ammunition's gem, which has this type instead; no gem has both.
        ("CrossbowAmmoSkill", "projectile_speed_+%_with_crossbow_skills", "base_projectile_speed_+%"),
        // One sum each: 0x1428037d0 and 0x1428024b0.
        ("Warcry", "warcry_speed_+%", "attack_speed_+%"), ("Mark", "mark_use_speed_+%", "attack_speed_+%"),
        ("Warcry", "skill_speed_+%", "attack_speed_+%"), ("Mark", "skill_speed_+%", "attack_speed_+%"),
        // virtual_total_limit_+ (0x14275d7c0), which every limit of a skill adds.
        ("Fragment", "fragment_skills_fire_X_additional_projectiles", "number_of_additional_projectiles"),
        ("Shapeshift", "skill_effect_duration_+%_when_using_shapeshift_skills", "skill_effect_duration_+%"),
    ];

    /// <summary>"Temporary Minion Skills have {0} to Limit of Minions summoned", and the limits whose calculators add it (zombies
    /// 0x14275eab0, raging spirits 0x14275f410, husks 0x14275ee70 ...).</summary>
    public const string TemporaryMinionLimit = "temporary_minion_limit_+";
    public static readonly string[] TemporaryMinionLimits = ["base_number_of_zombies_allowed", "base_number_of_raging_spirits_allowed", "number_of_wolves_allowed",
        "base_number_of_skeletal_constructs_allowed", "base_number_of_living_lightning_allowed", "base_maximum_phantasmal_eye_allowed", "base_number_of_husks_allowed",
        "base_number_of_verisium_octopus_minions_allowed", "base_number_of_wardbound_minions_allowed", "base_number_of_spirits_of_solerai_allowed",
        "maximum_hatching_elementals_allowed", "max_azmerian_swarms"];

    /// <summary>"{0}% increased Life Recovery rate": the factor of what flasks, leech and recoup give (the client's 0x142651c90,
    /// 0x1426524a0, 0x1426527b0). Regeneration adds it to its own increases instead (0x142651890).</summary>
    public static double LifeRecoveryRate(IReadOnlyDictionary<string, int>? s, int more = 0) => !Enabled || s is null ? 1 : Math.Max(0, 1 + (S(s, "life_recovery_rate_+%") + more) / 100.0);

    /// <summary>"{0}% increased Mana Recovery rate", as life's: a factor of what flasks, leech and recoup give, and among the
    /// increases of the regeneration.</summary>
    public static double ManaRecoveryRate(IReadOnlyDictionary<string, int>? s) => !Enabled || s is null ? 1 : Math.Max(0, 1 + S(s, "mana_recovery_rate_+%") / 100.0);

    // The player's stats ApplyStat takes as they are.
    static readonly string[] PassThrough =
    [
        "rare_monster_mod_area_of_effect_+%_final",
        "skill_effect_duration_+%", "base_projectile_speed_+%", "base_chance_to_pierce_%", "chance_to_fork_extra_projectile_%", "number_of_additional_projectiles", "base_limit_+",
        "base_chance_to_inflict_bleeding_%", "base_chance_to_poison_on_hit_%", "number_of_additional_poison_stacks", BellHits, DazeChance,
        "ignite_duration_+%", "shock_duration_+%", "freeze_duration_+%", "chill_duration_+%",
        "shock_effect_+%", "chill_effect_+%", MeleeRange,
        "faster_burn_%", "faster_poison_%", "faster_bleed_%", "damaging_ailments_deal_damage_+%_faster",
    ];

    /// <summary>Gem Studded's "Skills have 30% less cost", in the player's stats only while the blue supports are most.</summary>
    public const string BlueSupportsCost = "skill_cost_+%_final_if_blue_support_count_highest";

    /// <summary>"{0} to Limit for Elemental Skills".</summary>
    public const string ElementalLimit = "elemental_skill_limit_+";

    /// <summary>Integrated Efficiency, for each support gem of a colour (SkillGems) in the skill's gem: "Two gems are considered
    /// Connected if one is socketed into the other, or if both are socketed into a third" (KeywordPopups ConnectedGem).</summary>
    public static readonly (string Stat, int Colour, string[] Into)[] PerConnectedSupport =
    [
        ("skills_gain_damage_+%_per_sockted_or_adjacent_red_support_gem", 1, ["damage_+%"]),
        ("skills_gain_skill_speed_+%_per_sockted_or_adjacent_green_support_gem", 2, ["attack_speed_+%", "base_cast_speed_+%"]),
        ("skills_gain_critical_strike_chance_+%_per_sockted_or_adjacent_blue_support_gem", 3, ["critical_strike_chance_+%"]),
    ];

    /// <summary>The cost factor the player's keystones put on every skill: Eldritch Battery's "Mana Costs are Doubled",
    /// and the mana cost efficiency.</summary>
    public static double CostMore(IReadOnlyDictionary<string, int>? s, IReadOnlyCollection<string>? types = null) =>
        // "Efficiency modifiers act as divisors to the stat they modify" (the client's keyword text).
        ManaCostMore(s) / Math.Max(0.01, 1 + ManaCostEfficiency(s, types) / 100.0);

    /// <summary><see cref="CostMore"/>'s two parts: a skill's supports can have efficiency too, which adds up with the
    /// player's (<see cref="Protocol.Instance.SkillModifiers.ManaCostEfficiency"/>).</summary>
    public static double ManaCostMore(IReadOnlyDictionary<string, int>? s) => !Enabled || s is null ? 1
        // cost_+% and mana_cost_+% (0x142765070, -base_mana_cost_-%) are one sum in intermediate_mana_cost: 1000 with 50 and 50 is 2000,
        // with 50 and -20 1300.
        : (Has(s, EldritchBattery) ? 2 : 1) * (1 + S(s, Poe2ConditionalStats.ManaCostFinal) / 100.0) * Math.Max(0, 1 + (S(s, "base_cost_+%") - S(s, "base_mana_cost_-%")) / 100.0);

    /// <summary>The player's cost efficiencies for a skill of these types, one sum (intermediate_mana_cost: 1000 with 25 and 25 is 667).</summary>
    public static int ManaCostEfficiency(IReadOnlyDictionary<string, int>? s, IReadOnlyCollection<string>? types = null) => !Enabled || s is null ? 0
        : S(s, "base_mana_cost_efficiency_+%") + CostEfficiency(s, types)
            + (types?.Contains("Spell") == true ? S(s, "base_spell_mana_cost_efficiency_+%") : 0)
            + (types?.Contains("Mark") == true ? S(s, "base_mana_cost_efficiency_+%_of_mark_skills") : 0)
            + (types?.Contains("AppliesCurse") == true ? S(s, "base_mana_cost_efficiency_+%_of_curse_skills") : 0)
            + (types?.Contains("CommandsMinions") == true ? S(s, "base_mana_cost_efficiency_+%_of_command_skills") : 0)
            + (types?.Contains("Channel") == true ? S(s, "base_mana_cost_efficiency_+%_of_channelling_skills") : 0);

    /// <summary>The cost efficiency of every kind of cost (the client's combined_cost_efficiency_+%, 0x142767000).</summary>
    public static int CostEfficiency(IReadOnlyDictionary<string, int>? s, IReadOnlyCollection<string>? types) => !Enabled || s is null ? 0
        : S(s, "base_skill_cost_efficiency_+%")
            + (types?.Contains("Attack") == true ? S(s, "base_attack_skill_cost_efficiency_+%") : 0)
            + (types?.Contains("Spell") == true ? S(s, "base_spell_skill_cost_efficiency_+%") : 0);

    /// <summary>A cost with its increases, cut to whole points, and the efficiency as divisor, to the nearest (the client's life, energy
    /// shield and ward cost calculators: 101 with 50 % is 151, with 50 % efficiency 101). The cost final's share is of what the
    /// increases left, cut too (intermediate_life_cost 0x1427d2200, 400 random cases under the emulator).</summary>
    public static int WithIncrease(int cost, int increase, int efficiency, int final = 0)
    {
        int total = cost + (int)(cost * (long)increase / 100);
        total += (int)(total * (long)final / 100);
        return (int)Math.Round(Math.Max(0, total) / Math.Max(0.01, 1 + efficiency / 100.0), MidpointRounding.AwayFromZero);
    }

    /// <summary>The divisor of what a skill of these types reserves: the client's reservation_efficiency_+% (0x1427691b0) and
    /// spirit_reservation_efficiency_+% (0x142768fe0), one sum. Lord of the Wilds, "Non-Minion Skills have 50% less Reservation
    /// Efficiency", is combined_reservation_efficiency_+%_final: -50, 0 for a minion skill. Trusted Kinship's 30 for a companion
    /// skill and -20 for another multiply with it (0x1427697b0: -60 with both).</summary>
    /// <param name="own">The skill's own base_reservation_efficiency_+% (the quality of War Banner, Archmage ...).</param>
    public static double ReservationEfficiency(IReadOnlyDictionary<string, int>? s, IReadOnlyCollection<string>? types, int own = 0) => !Enabled || s is null ? 1 + own / 100.0
        // A Solid Plan, "Persistent Buffs have 50% less Reservation": a factor of the reservation itself (0x142768333, for a skill that
        // is a buff and persistent).
        : 1 / Math.Max(0.01, 1 + (types?.Contains("Buff") == true && types.Contains("Persistent") ? S(s, "tactician_spirit_reservation_+%_final_for_permanent_buffs") : 0) / 100.0)
            * (Has(s, "keystone_lord_of_the_wilds") && types?.Contains("CreatesMinion") != true ? 0.5 : 1)
            * (Has(s, TrustedKinship) ? types?.Contains("CreatesCompanion") == true ? 1.3 : 0.8 : 1) * (1 + (own + S(s, "base_reservation_efficiency_+%") + S(s, "base_spirit_reservation_efficiency_+%")
            + (types?.Contains("CreatesCompanion") == true ? S(s, "reservation_efficiency_+%_of_companion_skills") : 0)
            + (types?.Contains("Herald") == true ? S(s, "reservation_efficiency_+%_of_herald_skills") : 0)
            + (types?.Contains("Meta") == true ? S(s, "reservation_efficiency_+%_of_meta_skills") : 0)
            + (types?.Contains("CreatesUndeadMinion") == true ? S(s, "reservation_efficiency_+%_of_undead_minion_skills") : 0)   // 0x14276948a
            + (types?.Contains("Buff") == true ? S(s, BuffReservation) : 0)   // 0x142768fe0
            + (types?.Contains("Totem") == true && Has(s, "keystone_ancestral_bond") ? S(s, "totem_reservation_efficiency_+%") : 0)   // 0x1427d1280
            + (types?.Contains("GeneratesRemnants") == true ? S(s, "reservation_efficiency_+%_of_remnant_skills") : 0)   // 0x1427694e3
            + S(s, types?.Contains("CreatesMinion") == true ? "reservation_efficiency_+%_of_minion_skills" : "reservation_efficiency_+%_of_non_minion_skills")) / 100.0)
            * (Has(s, "unique_spirit_reservations_are_halved") ? 2 : 1);   // 0x1427681ce

    /// <summary>"{0}% increased Spirit Reservation Efficiency of Buff Skills per 100 Maximum Life" and "Non-Channelling Spells cost an
    /// additional {0}% of your maximum Life" by the life there is: values of their own in the summed stats (InstanceSessionPoe2.PassiveStatBag).</summary>
    public const string BuffReservation = "buff_skills_spirit_reservation_efficiency_+%", SpellLifeCost = "non_channelling_spell_life_cost_+";

    /// <summary>Added to the base mana cost of the spells that are not channelled (Archmage; the client's 0x1427cece0).</summary>
    public const string SpellCostAdded = "non_channelled_spell_mana_cost_mana_cost_+";

    /// <summary>The Blood Mage's Sanguimancy: a skill's base life cost is raised by its base mana cost, before the supports'
    /// cost multiplier (the client's calculator 0x1427cf920, build 27491293).</summary>
    public const string Sanguimancy = "skill_cost_base_life_equal_to_base_mana";

    /// <summary>What a skill with its supports takes from each pool. The shares of the mana cost paid as life are one sum (Blood
    /// Magic's 100, "{0}% of Skill Mana Costs Converted to Life Costs", the spells' own, Lifetap). As the client's calculators count
    /// them (measured under the emulator):
    /// <list type="bullet">
    /// <item>mana (0x1427d1690): the mana cost with all its factors, less the share, cut (101 with 50 % is 50);</item>
    /// <item>life (0x1427d2200): the share of <see cref="Poe2Gems.Combat.TotalMana"/> to the nearest (101 with 50 % is 51), so neither
    /// the mana cost's increases, nor Eldritch Battery, nor the mana cost's efficiency is in it; Sanguimancy's life joins it. Then
    /// cost_+% and life_cost_+% as one sum (1000 with 50 and 50 is 2000), the supports' cost final, and the general and the life cost's efficiency as one
    /// divisor (1000 with 50 and 50 is 500);</item>
    /// <item>energy shield (0x1427d2d00): Derange's share, with cost_+% and the general efficiency.</item>
    /// </list></summary>
    public static (int Mana, int Life, int EnergyShield) Costs(IReadOnlyDictionary<string, int>? s, Poe2Gems.Combat combat, IReadOnlyCollection<string>? types = null) =>
        CostsDivinity(s) ? (0, 0, OwnCosts(s, combat, types).EnergyShield) : OwnCosts(s, combat, types);

    static bool CostsDivinity(IReadOnlyDictionary<string, int>? s) => Enabled && s is not null && S(s, "skills_cost_divinity_instead_of_mana_or_life") != 0;

    /// <summary>"Skills Cost Divinity instead of Mana or Life": the mana's and the life's cost together (divinity_cost 0x1427ff8b0).</summary>
    public static int DivinityCost(IReadOnlyDictionary<string, int>? s, Poe2Gems.Combat combat, IReadOnlyCollection<string>? types = null) =>
        CostsDivinity(s) && OwnCosts(s, combat, types) is var own ? own.Mana + own.Life : 0;

    static (int Mana, int Life, int EnergyShield) OwnCosts(IReadOnlyDictionary<string, int>? s, Poe2Gems.Combat combat, IReadOnlyCollection<string>? types)
    {
        int Own(string stat) => Enabled && s is not null ? S(s, stat) : 0;
        int share = LifeShareOfMana(s, combat.LifeInsteadOfMana, types);
        // "Skills Gain {0}% of Mana Cost as Extra Life Cost" (0x1427ed540): joins that share, and takes nothing off the mana.
        int gained = Own("base_skill_gain_life_cost_%_of_mana_cost");
        int life = (int)Math.Round(combat.TotalMana * (long)(share + gained) / 100.0, MidpointRounding.AwayFromZero)
            + (Enabled && Has(s, Sanguimancy) ? combat.SanguimancyLife : 0) + combat.AddedLife
            + (types?.Contains("Spell") == true && !types.Contains("Channel") ? Own(SpellLifeCost) : 0);   // 0x1427cf0e0
        // Sacrifice of Blood "20% more Life Cost of Skills" (life_cost_+%_final 0x1427662d0).
        int More(int cost) => Enabled && Has(s, TecrodsBrutality) ? (int)Math.Round(cost * 1.2, MidpointRounding.AwayFromZero) : cost;
        return ((int)(combat.Mana * (long)(100 - share) / 100),
            More(WithIncrease(life, combat.CostIncrease + Own("base_life_cost_+%"), combat.CostEfficiency + Own("base_life_cost_efficiency_+%"), combat.CostFinal)),
            WithIncrease(combat.EnergyShield + combat.TotalMana * combat.EnergyShieldOfMana / 100, combat.CostIncrease, combat.CostEfficiency, combat.CostFinal));
    }

    /// <summary>The percent of a skill's mana cost paid as life: one sum of the supports' (<paramref name="ofSupports"/>) and the
    /// player's.</summary>
    public static int LifeShareOfMana(IReadOnlyDictionary<string, int>? s, int ofSupports, IReadOnlyCollection<string>? types)
    {
        int Own(string stat) => Enabled && s is not null ? S(s, stat) : 0;
        return Enabled && Has(s, BloodMagic) ? 100 : Math.Clamp(ofSupports + Own("base_skill_cost_life_instead_of_mana_%")
            + (types?.Contains("Spell") == true ? Own("spells_cost_life_instead_of_mana_%") : 0), 0, 100);
    }
    /// <summary>What "Attacks cost an additional {0}% of your maximum Mana" comes to in mana, cut (attacks_base_mana_cost_+_%_of_maximum_mana:
    /// 6 % of 1000 is 60); not a stat of the client.</summary>
    public const string AttackCostAdded = "server:attack_mana_cost_added";

    // ---- Damage dealt -------------------------------------------------------------------------------------------------

    /// <summary>A player hit's context for the damage increases.</summary>
    public readonly record struct Hit(bool Attack, bool Spell, bool Melee, bool Projectile, bool Area, Poe2DamageType Type,
        bool TargetLowLife = false);

    /// <summary>
    /// The increased damage (percent) of a player hit: wave 101's damage_+%, attack_damage_+%, spell_damage_+%,
    /// melee_damage_+%, projectile_damage_+% and area_damage_+% (attack_area_ / spell_area_), and the type's:
    /// physical_damage_+% (a physical hit; wave 101 counted it on every attack), fire_ / cold_ / lightning_ / chaos_damage_+%,
    /// elemental_damage_+% on the three elements, elemental_damage_with_attack_skills_+% ("{0}% increased Elemental Damage
    /// with Attacks"), damage_vs_enemies_on_low_life_+% ("{0}% increased Damage with Hits against Enemies that are on Low
    /// Life", 35 %: <c>InstanceSessionPoe2.LowLifeFraction</c>). The server's hit is one number of one type (the skill's
    /// main type), so a hit of several types takes its main type's increases only.
    /// </summary>
    public static int DamageIncrease(IReadOnlyDictionary<string, int> stats, Hit hit)
    {
        int Stat(string id) => stats.GetValueOrDefault(id);
        int increase = Stat("damage_+%");
        if (hit.Attack) increase += Stat("attack_damage_+%");
        if (hit.Spell) increase += Stat("spell_damage_+%");
        if (hit.Melee) increase += Stat("melee_damage_+%");
        if (hit.Projectile) increase += Stat("projectile_damage_+%");
        if (hit.Area) increase += Stat("area_damage_+%") + (hit.Attack ? Stat("attack_area_damage_+%") : 0) + (hit.Spell ? Stat("spell_area_damage_+%") : 0);
        bool elemental = hit.Type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning;
        increase += hit.Type switch
        {
            Poe2DamageType.Physical => Stat("physical_damage_+%"),
            Poe2DamageType.Fire => Stat("fire_damage_+%"),
            Poe2DamageType.Cold => Stat("cold_damage_+%"),
            Poe2DamageType.Lightning => Stat("lightning_damage_+%"),
            _ => Stat("chaos_damage_+%"),
        };
        if (elemental) increase += Stat("elemental_damage_+%") + (hit.Attack ? Stat("elemental_damage_with_attack_skills_+%") : 0);
        if (hit.TargetLowLife) increase += Stat("damage_vs_enemies_on_low_life_+%");
        return increase;
    }

    /// <summary>Whether Unwavering Stance refuses the dodge roll and the sprint: only before 1.0.</summary>
    public static bool RefusesDodgeAndSprint(IReadOnlyDictionary<string, int>? s) =>
        !Poe2Build.Is100 && Enabled && Has(s, UnwaveringStance);

    /// <summary>The sprint's movement speed increase with 1.0's Unwavering Stance: half of it, in whole percents
    /// (<c>sar 1</c> at 0x14263d421).</summary>
    public static int SprintBonus(IReadOnlyDictionary<string, int>? s, int percent) =>
        // "{0}% increased Movement Speed while Sprinting" with the sprint's own (inferred: no calculator joins the two).
        percent + (Enabled ? S(s, "sprint_movement_speed_+%") : 0) is var all && Poe2Build.Is100 && Enabled && Has(s, UnwaveringStance) ? all / 2 : all;

    /// <summary>1.0's Pain Attunement: the buff (BuffDefinitions "pain_attunement", its condition has_pain_attunement_buff),
    /// its seconds, and the more damage while it lasts (the literal 20 of the client's calculator of
    /// pain_attunement_keystone_damage_+%_final, 0x142769b70).</summary>
    public const string PainAttunementBuff = "pain_attunement";
    public const double PainAttunementSeconds = 8;
    public const int PainAttunementMorePercent = 20;

    /// <summary>Whether a hit by an enemy on a player on low life starts <see cref="PainAttunementBuff"/>.</summary>
    public static bool PainAttunes(IReadOnlyDictionary<string, int>? s, bool lowLife) =>
        Poe2Build.Is100 && Enabled && lowLife && Has(s, PainAttunement);

    /// <summary>A player hit's critical damage bonus with Pain Attunement before 1.0: × 0.7 on full life, × 1.3 on low
    /// life.</summary>
    public static int CriticalBonus(IReadOnlyDictionary<string, int>? s, int bonus, bool fullLife, bool lowLife)
    {
        if (Poe2Build.Is100 || !Enabled || !Has(s, PainAttunement)) return bonus;
        double f = fullLife ? 0.7 : lowLife ? 1.3 : 1;
        return (int)Math.Round(bonus * f, MidpointRounding.AwayFromZero);
    }

    // ---- Defences -------------------------------------------------------------------------------------------------

    /// <summary>The player's armour and evasion with the ascendancies' "more" (witchhunter_armour_evasion_+%_final "{0}%
    /// less Armour and Evasion Rating", master_of_elements_evasion_rating_+%_final "{0}% less Evasion Rating") and Iron
    /// Reflexes (evasion added to armour, none left; the client's order of its StatConversion against the increases is not
    /// decoded: the final evasion is converted).</summary>
    public static (double Armour, double Evasion) ArmourAndEvasion(IReadOnlyDictionary<string, int>? s, double armour, double evasion)
    {
        if (!Enabled || s is null) return (armour, evasion);
        double both = More(S(s, "witchhunter_armour_evasion_+%_final")) * More(S(s, "armour_evasion_energy_shield_+%_final_with_endurance_charges"))
            * More(S(s, "armour_evasion_+%_final_from_defiance_banner"));
        armour *= both * More(S(s, "scavenged_plating_armour_+%_final"));
        evasion *= both * More(S(s, "evasion_rating_+%_final_from_stolen_sight")) * More(S(s, "master_of_elements_evasion_rating_+%_final")) * More(S(s, "evasion_rating_and_energy_shield_+%_final_from_killstreak")) * More(S(s, Poe2ConditionalStats.EvasionFinal));
        return Has(s, IronReflexes) ? (armour + evasion, 0) : (armour, evasion);
    }

    /// <summary>The armour that counts against a physical hit: the armour, doubled by double_armour_effect ("Defend with
    /// 200% of Armour"), plus the evasion with evasion_rating_also_reduces_physical_damage ("Physical Damage Reduction
    /// from Armour is based on your combined Armour and Evasion Rating"), plus current_energy_shield_%_as_physical_damage_reduction
    /// of the current energy shield ("{0}% of your current Energy Shield is added to your Armour for determining your
    /// Physical Damage Reduction from Armour").</summary>
    public static double PhysicalArmour(IReadOnlyDictionary<string, int>? s, double armour, double evasion, int currentEnergyShield)
    {
        if (!Enabled || s is null) return armour;
        double a = armour + (Has(s, "evasion_rating_also_reduces_physical_damage") ? evasion : 0)
            + currentEnergyShield * S(s, "current_energy_shield_%_as_physical_damage_reduction") / 100.0;
        return Has(s, "double_armour_effect") ? a * 2 : a;
    }

    /// <summary>The cap of physical damage reduction: 90, or 50 with maximum_physical_damage_reduction_is_50%.</summary>
    public static int PhysicalReductionCap(IReadOnlyDictionary<string, int>? s) =>
        Enabled && Has(s, "maximum_physical_damage_reduction_is_50%") ? 50 : Poe2CombatRules.PlayerMaxPhysicalReduction;

    /// <summary>The least chance (percent) a monster's hit has against the player: 5, or 50 with
    /// maximum_chance_to_evade_is_50% ("Maximum Chance to Evade is 50%").</summary>
    public static int MinimumHitChance(IReadOnlyDictionary<string, int>? s) =>
        Enabled && Has(s, "maximum_chance_to_evade_is_50%") ? 50 : Poe2CombatRules.MinHitChance;

    /// <summary>
    /// The rating that reduces an elemental hit of <paramref name="type"/> as armour reduces a physical one: the armour's
    /// share armour_%_applies_to_fire_cold_lightning_damage ("{0:+d}% of Armour also applies to Elemental Damage") plus
    /// base_armour_%_applies_to_{fire,cold,lightning}_damage, and the evasion's share
    /// elemental_damage_reduction_%_from_evasion_rating ("{0}% of Evasion Rating also grants Elemental Damage reduction").
    /// The reduction is the armour formula over that rating, capped, times the resistance's factor
    /// (web:github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2 src/Modules/CalcDefence.lua: effArmour = Armour ×
    /// percentOfArmourApplies / 100 + Evasion × percentOfEvasionApplies / 100, combinedMult = resMult × reductMult; the
    /// client's calculator is not decoded).
    /// </summary>
    public static double ElementalArmour(IReadOnlyDictionary<string, int>? s, Poe2DamageType type, double armour, double evasion)
    {
        if (!Enabled || s is null || type == Poe2DamageType.Physical) return 0;
        string name = type.ToString().ToLowerInvariant();
        // base_armour_%_applies_to_chaos_damage: "{0:+d}% of Armour also applies to Chaos Damage" (the elemental shares not).
        if (type == Poe2DamageType.Chaos) return Math.Max(0, armour * (S(s, "base_armour_%_applies_to_chaos_damage")
            + (Has(s, "base_armour_applies_to_chaos_damage") ? 100 : 0)) / 100.0
            // "{0}% of Evasion Rating also grants Chaos Damage reduction" (0x142821370).
            + evasion * S(s, "chaos_damage_reduction_%_from_evasion_rating") / 100.0);
        int armourShare = S(s, "armour_%_applies_to_fire_cold_lightning_damage") + S(s, $"base_armour_%_applies_to_{name}_damage")
            // "+100% of Armour also applies to Lightning Damage" (0x1427d7610).
            + (type == Poe2DamageType.Lightning && Has(s, "base_armour_applies_to_lightning_damage") ? 100 : 0);
        int evasionShare = S(s, "elemental_damage_reduction_%_from_evasion_rating");
        return Math.Max(0, armour * armourShare / 100.0 + evasion * evasionShare / 100.0);
    }

    /// <summary>
    /// A resistance with the ascendancies' rules: chaos_damage_resistance_is_doubled ("Chaos Resistance is doubled"),
    /// modifiers_to_fire_resistance_also_apply_to_cold_lightning_resistance_at_%_value ("Modifiers to Fire Resistance also
    /// grant Cold and Lightning Resistance at {}% of their value"),
    /// modifiers_to_maximum_fire_resistance_apply_to_maximum_cold_and_lightning_resistance. <paramref name="value"/> and
    /// <paramref name="maximum"/> are the type's own sums before these rules; the fire ones are passed for cold and lightning.
    /// </summary>
    public static (int Value, int Maximum) Resistance(IReadOnlyDictionary<string, int>? s, Poe2DamageType type, int value, int maximum,
        int fireValue, int fireMaximumAdded)
    {
        if (!Enabled || s is null) return (value, maximum);
        if (type is Poe2DamageType.Cold or Poe2DamageType.Lightning)
        {
            value += fireValue * S(s, "modifiers_to_fire_resistance_also_apply_to_cold_lightning_resistance_at_%_value") / 100;
            if (Has(s, "modifiers_to_maximum_fire_resistance_apply_to_maximum_cold_and_lightning_resistance")) maximum += fireMaximumAdded;
        }
        if (type == Poe2DamageType.Chaos && Has(s, "chaos_damage_resistance_is_doubled")) value *= 2;
        return (value, maximum);
    }

    /// <summary>The block rules: maximum_block_chance_override ("Maximum Block chance is {0}%", replacing 50 + the
    /// additions) and base_block_%_damage_taken ("You take {0}% of damage from Blocked Hits"; 0 without it).</summary>
    public static (int? MaximumOverride, int TakenPercent) Block(IReadOnlyDictionary<string, int>? s) =>
        !Enabled || s is null ? (null, 0)
            : (S(s, "maximum_block_chance_override") is > 0 and var m ? m : null, S(s, "base_block_%_damage_taken"));

    /// <summary>
    /// A monster hit's parts by type after the "taken as" stats (physical_hit_and_dot_damage_%_taken_as_{chaos,fire,cold,
    /// lightning} "{0}% of Physical Damage taken as Chaos Damage", cold_ / lightning_hit_and_dot_damage_%_taken_as_fire; a
    /// type's shares at most 100 %), before mitigation.
    /// </summary>
    public static IReadOnlyList<(Poe2DamageType Type, int Amount)> TakenAs(IReadOnlyDictionary<string, int>? s, IReadOnlyList<(Poe2DamageType Type, int Amount)> parts)
    {
        if (!Enabled || s is null) return parts;
        var amounts = new double[5];
        foreach (var (t, a) in parts) amounts[(int)t] += a;
        var moved = new double[5];
        foreach (var from in Enum.GetValues<Poe2DamageType>())
        {
            string f = from.ToString().ToLowerInvariant();
            var shares = Enum.GetValues<Poe2DamageType>().Where(to => to != from)
                .Select(to => (to, S(s, $"{f}_hit_and_dot_damage_%_taken_as_{to.ToString().ToLowerInvariant()}")
                    + (from == Poe2DamageType.Physical && to == Poe2DamageType.Fire ? S(s, "physical_damage_taken_%_as_fire") : 0)
                    // "{0}% of Non-Fire Damage is taken as Fire damage".
                    + (to == Poe2DamageType.Fire ? S(s, "all_damage_taken_%_as_fire_damage") : 0)
                    // The client adds the two (0x1427baf70); this one is of hits alone, as is all this is used for.
                    + (from == Poe2DamageType.Physical && to == Poe2DamageType.Chaos ? S(s, "physical_damage_taken_%_as_chaos") : 0)
                    // "{0}% of Cold and Lightning Damage taken as Fire" and its two sisters, in the same sums (0x1427bb060, 0x1427bb260; 0x1427bb460, 0x1427bb5f0; 0x1427bb780, 0x1427bb910).
                    + (from, to) switch
                    {
                        (Poe2DamageType.Cold or Poe2DamageType.Lightning, Poe2DamageType.Fire) => S(s, "cold_and_lightning_hit_and_dot_damage_%_taken_as_fire"),
                        (Poe2DamageType.Fire or Poe2DamageType.Lightning, Poe2DamageType.Cold) => S(s, "fire_and_lightning_hit_and_dot_damage_%_taken_as_cold"),
                        (Poe2DamageType.Fire or Poe2DamageType.Cold, Poe2DamageType.Lightning) => S(s, "fire_and_cold_hit_and_dot_damage_%_taken_as_lightning"),
                        _ => 0,
                    }
                    // Also in the client's one sum (0x1427bb060 for lightning); of hits, by their text.
                    + (from is Poe2DamageType.Cold or Poe2DamageType.Lightning && to == Poe2DamageType.Fire ? S(s, $"{f}_damage_taken_%_as_fire") : 0)
                    + (from is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning && to == Poe2DamageType.Chaos ? S(s, "elemental_damage_taken_%_as_chaos") : 0)
                    + (from == Poe2DamageType.Physical && to == Poe2DamageType.Lightning ? S(s, "physical_damage_taken_%_as_lightning") : 0)   // 0x1427bace0
                    + (from == Poe2DamageType.Fire && to == Poe2DamageType.Physical ? S(s, "base_fire_hit_damage_taken_%_as_physical") : 0)))   // 0x1427ba760
                    .Where(x => x.Item2 > 0).ToList();
            int total = shares.Sum(x => x.Item2);
            if (total <= 0 || amounts[(int)from] <= 0) continue;
            double scale = total > 100 ? 100.0 / total : 1;
            foreach (var (to, share) in shares) moved[(int)to] += amounts[(int)from] * share * scale / 100;
            amounts[(int)from] *= 1 - Math.Min(100, total) / 100.0;
        }
        var result = new List<(Poe2DamageType, int)>();
        foreach (var t in Enum.GetValues<Poe2DamageType>())
        {
            int a = (int)Math.Round(amounts[(int)t] + moved[(int)t], MidpointRounding.AwayFromZero);
            if (a > 0) result.Add((t, a));
        }
        return result;
    }

    /// <summary>The factor on the damage the player takes from a hit after its mitigation: chronomancer_damage_taken_+%_final
    /// ("Take {0}% less Damage"), and 0 for chaos with Chaos Inoculation ("Immune to Chaos Damage").</summary>
    public static double TakenMore(IReadOnlyDictionary<string, int>? s, Poe2DamageType type) =>
        !Enabled || s is null ? 1
            : type == Poe2DamageType.Chaos && Has(s, ChaosInoculation) ? 0
            : More(S(s, "chronomancer_damage_taken_+%_final")) * More(S(s, "base_damage_taken_+%"));

    /// <summary>The share (0–1) of the damage left after energy shield that mana takes first: all with Mind Over Matter,
    /// else base_damage_removed_from_mana_before_life_% ("{0}% of Damage is taken from Mana before Life").</summary>
    public static double ManaBeforeLife(IReadOnlyDictionary<string, int>? s) =>
        !Enabled || s is null ? 0 : Has(s, MindOverMatter) ? 1 : Math.Clamp(S(s, "base_damage_removed_from_mana_before_life_%") / 100.0, 0, 1);

    /// <summary>The share (0–1) of a hit's damage taken that is recouped as life or mana, and over how many seconds:
    /// damage_taken_goes_to_life_over_4_seconds_% and damage_taken_goes_to_mana_%, each with its share per 10 tribute (the
    /// client's 0x1427bc320 and 0x1427bc170; the life's rage share is left out, the server has no rage), over
    /// <see cref="RecoupSeconds"/>, 4 or (life) 3 with the "instead" stats, less with recoup_speed_+%.</summary>
    public static (double Share, double Seconds) Recoup(IReadOnlyDictionary<string, int>? s, bool life)
    {
        if (!Enabled || s is null) return (0, RecoupSeconds);
        string stat = life ? "damage_taken_goes_to_life_over_4_seconds_%" : "damage_taken_goes_to_mana_%";
        int percent = S(s, stat);   // with its share per 10 tribute (Poe2Tribute)
        double seconds = life && Has(s, "recoup_life_effects_apply_over_3_seconds_instead") ? 3
            : Has(s, "recoup_effects_apply_over_4_seconds_instead") ? 4 : RecoupSeconds;
        return (Math.Max(0, percent / 100.0), seconds / Math.Max(0.01, More(S(s, "recoup_speed_+%"))));
    }

    /// <summary>Recoup's duration: "a percentage of the damage you took over 8 seconds" (1.0's KeywordPopups Recoup; the
    /// "4 seconds" in the life stat's name is not it). 0.5.5's was not looked up again and stays at the 4 it had.</summary>
    public static double RecoupSeconds => Protocol.Poe2Build.Is100 ? 8 : 4;

    /// <summary>The pool the threshold stats "from maximum Energy Shield" read: the energy shield, the maximum mana with
    /// Indomitable Will.</summary>
    public static int ThresholdPool(IReadOnlyDictionary<string, int>? s, int maximumEnergyShield, int maximumMana) =>
        Enabled && Has(s, IndomitableWill) ? maximumMana : maximumEnergyShield;

    /// <summary>How long a Nightguard reservation lasts (the text; the client's 0x1427ffac0 gives 5000 ms).</summary>
    public const double NightguardSeconds = 5;

    /// <summary>The maximum Nightguard with Embrace the Night, 0 without: (100 + 10 per level) × maximum_old_darkness_+%
    /// (the client's old_darkness, 0x1427ff370).</summary>
    public static int MaximumNightguard(IReadOnlyDictionary<string, int>? s, int level) =>
        Enabled && Has(s, EmbraceTheNight) ? Math.Max(0, (100 + 10 * level) * (100 + S(s, "maximum_old_darkness_+%")) / 100) : 0;

    // The WieldableClasses rows of the martial weapons: the client's table at 0x14342f038 (build 27491293), read for a grenade
    // with Trarthan Ingenuity at 0x14229d0a0 (no wand, staff or sceptre; the quarterstaff is row 16).
    static readonly HashSet<int> MartialWieldables = [1, 3, 4, 5, 6, 8, 9, 10, 14, 15, 16, 17, 18, 20, 22, 24, 25, 26];

    /// <summary>Whether Trarthan Ingenuity lets a grenade be thrown with the main hand's <paramref name="wieldable"/>.</summary>
    public static bool GrenadeWith(IReadOnlyDictionary<string, int>? s, int wieldable) =>
        Enabled && Has(s, TrarthanIngenuity) && MartialWieldables.Contains(wieldable);

    /// <summary>The mana flask charges a grenade takes with Trarthan Ingenuity, 0 without: 10 × the increased charges used,
    /// as the client's check (0x141d3e569) works them out.</summary>
    public static double GrenadeFlaskCharges(IReadOnlyDictionary<string, int>? s) => !Enabled || !Has(s, TrarthanIngenuity) ? 0
        : ManaFlaskCharges(s, 10);

    /// <summary>The mana flask charges a skill takes that uses <paramref name="count"/> of them, with the player's charges used.</summary>
    public static double ManaFlaskCharges(IReadOnlyDictionary<string, int>? s, double count) => !Enabled ? count
        : Math.Max(0, count * (100 + S(s, "flask_charges_used_+%") + S(s, "flask_mana_charges_used_+%")) / 100
            * (100 - S(s, "husk_of_dreams_flask_charges_used_-%_final")) / 100);

    /// <summary>The player's stun threshold, (the maximum life (wave 82) + the flat parts) × (1 + stun_threshold_+%). The flat
    /// parts, as the client adds them (virtual_stun_threshold, 0x1427dfb10): stun_threshold_+ and stun_and_ailment_threshold_+
    /// (worn gear's), stun_threshold_+_per_strength / _per_dexterity per point and stun_threshold_+_from_%_maximum_energy_shield of the
    /// maximum energy shield.</summary>
    public static double StunThreshold(IReadOnlyDictionary<string, int>? s, double maximumLife, int strength, int dexterity, int maximumEnergyShield, int increased = 0)
    {
        if (!Enabled || s is null) return maximumLife;
        double flat = S(s, "stun_threshold_+") + S(s, "stun_and_ailment_threshold_+")
            + S(s, "stun_threshold_+_per_strength") * strength + S(s, "stun_threshold_+_per_dexterity") * dexterity
            + maximumEnergyShield * (S(s, "stun_threshold_+_from_%_maximum_energy_shield")
                + S(s, "add_%_maximum_energy_shield_to_stun_threshold")) / 100.0;   // the stat's name on 1.0
        return Math.Max(1, (maximumLife + flat) * More(S(s, "stun_threshold_+%") + increased));
    }

    /// <summary>The player's elemental ailment threshold: <paramref name="baseThreshold"/> plus the
    /// flat parts as the client adds them (0x142643540): ailment_threshold_+ and stun_and_ailment_threshold_+ (worn gear's),
    /// ailment_threshold_+_per_dexterity per point and ailment_threshold_+_from_%_maximum_energy_shield of the maximum
    /// energy shield, × (1 + ailment_threshold_+%).</summary>
    public static double AilmentThreshold(IReadOnlyDictionary<string, int>? s, double baseThreshold, int dexterity, int maximumEnergyShield)
    {
        if (!Enabled || s is null) return baseThreshold;
        double flat = S(s, "ailment_threshold_+") + S(s, "stun_and_ailment_threshold_+") + S(s, "ailment_threshold_+_per_dexterity") * dexterity
            + maximumEnergyShield * (S(s, "ailment_threshold_+_from_%_maximum_energy_shield")
                + S(s, "add_%_maximum_energy_shield_to_ailment_threshold")) / 100.0;   // the stat's name on 1.0
        return Math.Max(1, (baseThreshold + flat) * More(S(s, "ailment_threshold_+%")) * More(S(s, "ailment_threshold_+%_final_from_dread_banner")));
    }

    // ---- Recovery -------------------------------------------------------------------------------------------------

    /// <summary>A leech's amount and rate factors: base_life_leech_amount_+% / base_mana_leech_amount_+% ("increased amount
    /// of Life Leeched"), base_life_leech_rate_+% / base_mana_leech_rate_+% with leech_rate_+%
    /// (life_leech_rate_+%, mana_leech_rate_+%), and Vaal Pact's 50 % more amount and 67 % less rate on life.</summary>
    public static (double Amount, double Rate) Leech(IReadOnlyDictionary<string, int>? s, bool life, int rateIncrease = 0)
    {
        if (!Enabled || s is null) return (1, More(rateIncrease));
        double amount = More(S(s, life ? "base_life_leech_amount_+%" : "base_mana_leech_amount_+%") + S(s, "base_leech_amount_+%"));   // combined_life_leech_amount_+%
        double rate = More(S(s, life ? "base_life_leech_rate_+%" : "base_mana_leech_rate_+%") + S(s, "leech_rate_+%") + rateIncrease);
        if (life && Has(s, VaalPact)) (amount, rate) = (amount * 1.5, rate * 0.33);
        return (amount, rate);
    }

    /// <summary>Whether life may be recovered by anything but leech (Vaal Pact: "Cannot Recover Life other than from Leech").</summary>
    public static bool LifeRecoveryAllowed(IReadOnlyDictionary<string, int>? s) => !Enabled || !Has(s, VaalPact);

    /// <summary>The flask recovery factors: Oasis's 30 % more (life and mana), Eternal Youth's 50 % less life.</summary>
    public static (double Life, double Mana) FlaskMore(IReadOnlyDictionary<string, int>? s)
    {
        if (!Enabled || s is null) return (1, 1);
        double oasis = Has(s, Oasis) ? 1.3 : 1;
        return (oasis * (Has(s, EternalYouth) ? 0.5 : 1) * (Has(s, VaalPact) ? 0 : 1), oasis * (1 + S(s, "the_eternal_spark_flask_mana_to_recover_+%_final") / 100.0));
    }

    /// <summary>The mana recovery rate factor: Mind Over Matter's 50 % less.</summary>
    public static double ManaRecoveryMore(IReadOnlyDictionary<string, int>? s) => Enabled && Has(s, MindOverMatter) ? 0.5 : 1;

    /// <summary>The charge a gain turns into (Resonance).</summary>
    public static Protocol.Instance.ChargeTypePoe2 TurnedCharge(IReadOnlyDictionary<string, int>? s, Protocol.Instance.ChargeTypePoe2 type) =>
        !Enabled || !Has(s, Resonance) ? type : type switch
        {
            Protocol.Instance.ChargeTypePoe2.Frenzy => Protocol.Instance.ChargeTypePoe2.Power,
            Protocol.Instance.ChargeTypePoe2.Endurance => Protocol.Instance.ChargeTypePoe2.Frenzy,
            _ => Protocol.Instance.ChargeTypePoe2.Endurance,
        };

    /// <summary>Whether the allies in the presence gain a charge of this type instead of the player: Conduit, of every type or of one.</summary>
    public static bool Conducts(IReadOnlyDictionary<string, int>? s, Protocol.Instance.ChargeTypePoe2 type) =>
        Enabled && (Has(s, Conduit) || Has(s, type switch
        {
            Protocol.Instance.ChargeTypePoe2.Endurance => "endurance_only_conduit",
            Protocol.Instance.ChargeTypePoe2.Frenzy => "frenzy_only_conduit",
            _ => "power_only_conduit",
        }));

    /// <summary>Life and mana recovered on a kill: the shares of the maximum ("Recover {0}% of maximum Life on Kill"; the
    /// mana one has two stats with the same text) and the flat gains ("Gain {0} Life per enemy killed") by the 1.0 client's
    /// calculators, build 27491293: life 0x142781be0 = base + per level × level + per frenzy charge × charges, mana
    /// 0x142781df0 = base + per level × level. Not here: life_recovered_on_kill_per_rage (KillRewards).</summary>
    public static (double Life, double Mana) OnKill(IReadOnlyDictionary<string, int>? s, int maximumLife, int maximumMana, int level = 0, int frenzyCharges = 0) =>
        !Enabled || s is null ? (0, 0)
            : (maximumLife * S(s, "recover_%_maximum_life_on_kill") / 100.0 + S(s, "base_life_gained_on_enemy_death")
                + S(s, "life_gained_on_enemy_death_per_level") * level + S(s, "life_gained_on_enemy_death_per_frenzy_charge") * frenzyCharges,
               maximumMana * (S(s, "recover_%_maximum_mana_on_kill") + S(s, "maximum_mana_%_gained_on_kill")) / 100.0
                + S(s, "base_mana_gained_on_enemy_death") + S(s, "mana_gained_on_enemy_death_per_level") * level);
}
