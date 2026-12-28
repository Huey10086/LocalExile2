using GameServer.Core.Accounts;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A PoE2 character's base life, mana and attributes, before passives, items and buffs, sent as the player's Stats
/// (<see cref="PlayerObjectPoe2.Stats"/>). The client derives none of them: without these stats its character panel
/// shows 28 life and 34 mana with zero attributes at level 1, and with the attributes alone still 28 and 34 (live
/// 2026-11-04). It shows the maximum life, maximum mana and attributes sent.
/// <list type="bullet">
/// <item>life = Characters BaseMaxLife (16, every class) + Character.ot life_per_level (12) × level + 2 per strength;</item>
/// <item>mana = BaseMaxMana (30) + mana_per_level (4) × level + 2 per intelligence;</item>
/// <item>attributes = the class row's base (<see cref="Poe2Classes.Row"/>); Character.ot gives none per level.</item>
/// </list>
/// With modifiers the numbers are those of the 1.0 client's stat calculators (<see cref="For(Poe2Classes.Row, int,
/// IEnumerable{ValueTuple{string, uint, int}}?)"/>).
/// The per-attribute bonuses are the client's own attribute tooltips (0.5.5e). Dexterity's +8 accuracy per point is not
/// sent: the accuracy stat key is not mapped.
/// </summary>
public static class Poe2CharacterStats
{
    // Client stat keys: PoE2 Stats.datc64 row + 1 (checked live against the character panel).
    public static uint MaximumLife => Poe2Build.Is100 ? Poe2Build.Stat(0xf0u) : 0xefu;
    public static uint MaximumMana => Poe2Build.Is100 ? Poe2Build.Stat(0xf1u) : 0xf0u;
    public static uint MaximumEnergyShield => Poe2Build.Is100 ? Poe2Build.Stat(0xf2u) : 0xf1u;
    public static uint Strength => Poe2Build.Is100 ? Poe2Build.Stat(0x232u) : 0x233u;
    public static uint Intelligence => Poe2Build.Is100 ? Poe2Build.Stat(0x235u) : 0x236u;
    public static uint Dexterity => Poe2Build.Is100 ? Poe2Build.Stat(0x238u) : 0x239u;

    /// <summary>What the client checks attribute requirements against (Stats.datc64 virtual_{strength,dexterity,
    /// intelligence}_for_requirements, and the _for_gem_requirements ones for gems and the gem tooltip's red number):
    /// the checker 0x141e0b1f0 reads them from the player's Stats and does not compute them. Without them a gem showed
    /// "9 Intelligence required (Current Intelligence: 26)" (the current is stat 0x236, cached by 0x141ddfb10; live
    /// 2026-11-29). The official values are max(attribute, omniscience_for_attribute_requirements), the gem ones the same
    /// unless gem_requirements_can_be_satisfied_by_highest_attribute: here the attribute, and with that passive the
    /// highest one for all three gem ones (<see cref="Sheet.ForGems"/>).</summary>
    public static uint StrengthForRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x3782u) : 0x3876u;
    public static uint DexterityForRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x3783u) : 0x3877u;
    public static uint IntelligenceForRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x3784u) : 0x3878u;
    public static uint StrengthForGemRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x4c22u) : 0x4d41u;
    public static uint DexterityForGemRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x4c23u) : 0x4d42u;
    public static uint IntelligenceForGemRequirements => Poe2Build.Is100 ? Poe2Build.Stat(0x4c24u) : 0x4d43u;

    /// <summary>The final armour and evasion rating (Stats.datc64 rows 234 "armour" and 275 "evasion_rating" on Steam
    /// build 26744644, both virtual): as for life, the server sends the total (the worn pieces' base values, wave 39); not
    /// checked against the character panel yet.</summary>
    public static uint Armour => Poe2Build.Is100 ? Poe2Build.Stat(0xecu) : 0xebu;
    public static uint EvasionRating => Poe2Build.Is100 ? Poe2Build.Stat(0x115u) : 0x114u;

    /// <summary>virtual_num_charm_slots (Stats.datc64 row 15675 of 1.0): the client opens as many charm cells of the flask
    /// bar and the inventory (0x14048b4d8, 0x14034c150, 0x140a2dd35); without it all are drawn locked and take no charm.
    /// 1.0 only: not looked up for 0.5.5.</summary>
    public static uint CharmSlots => Poe2Build.Stat(0x3d3c);

    /// <summary>virtual_light_radius_+% (Stats.datc64 row 7078 of 1.0): what the client's light around the player reads
    /// (0x1418cebfe), next to nothing that adds up light_radius_+% itself. Its calculator (0x142732d90): light_radius_+% +
    /// light_radius_+%_per_10_tribute × whole tens of tribute (+ light_radius_+%_while_phased while phasing, which no item
    /// has here). 1.0 only: not looked up for 0.5.5.</summary>
    public static uint LightRadius => Poe2Build.Stat(0x1ba7);

    /// <summary>The walk speed the client uses: movement_velocity_+permyriad (a virtual stat: the final increase, 1/100
    /// of a percent). Its speed functions (0x141dda6c0 and five more) read it with virtual_action_speed_+% and
    /// movement_velocity_cap; base_movement_velocity_+% alone left the client at 36 cells/s (live 2026-11-29).</summary>
    public static uint MovementVelocityPermyriad => Poe2Build.Is100 ? Poe2Build.Stat(0xedu) : 0xecu;

    public const int BaseLife = 16, BaseMana = 30, LifePerLevel = 12, ManaPerLevel = 4;
    public const int LifePerStrength = 2, ManaPerIntelligence = 2;

    /// <param name="Extra">The other stats the modifiers add (passives: damage %, armour % ...), summed by client
    /// key and sent as they are.</param>
    /// <param name="MovementPercent">The walk speed's increase (base_movement_velocity_+% summed), without the worn
    /// armour's (<see cref="ArmourMovementPermyriad"/>).</param>
    /// <param name="GemsTakeHighest">gem_requirements_can_be_satisfied_by_highest_attribute (Adaptive Capability).</param>
    public sealed record Sheet(int MaximumLife, int MaximumMana, int Strength, int Dexterity, int Intelligence,
        IReadOnlyList<(uint Key, int Value)>? Extra = null, int MovementPercent = 0, int MaximumEnergyShield = 0, bool GemsTakeHighest = false)
    {
        /// <summary>The attributes a gem's requirements are checked against, here and by the client.</summary>
        public (int Strength, int Dexterity, int Intelligence) ForGems
        {
            get
            {
                int highest = Math.Max(Strength, Math.Max(Dexterity, Intelligence));
                return GemsTakeHighest ? (highest, highest, highest) : (Strength, Dexterity, Intelligence);
            }
        }

        /// <summary>The life the stun and ailment thresholds go by (post_intermediary_maximum_life_for_thresholds, 0x142644580): the
        /// maximum life, with Chaos Inoculation the one there would be without it.</summary>
        public int LifeForThresholds { get; init; } = MaximumLife;

        /// <summary>What the worn armour takes off the walk speed (<see cref="ArmourMovementStat"/>, 1/100 of a percent).</summary>
        public int ArmourMovementPermyriad { get; init; }

        /// <summary>The whole movement speed increase besides the sprint's, when an item sets it (Queen of the Forest).</summary>
        public int? MovementOnly { get; init; }

        /// <summary>The armour that converted life gives, before the increases (<see cref="LifeToArmour"/>).</summary>
        public int ArmourOfLife { get; init; }

        /// <summary>What Hinder and Maim take off the walk speed, in percent (combined_movement_velocity_+%_final, 0x142640f50).</summary>
        public int MovementSlowPercent { get; init; }

        /// <summary>movement_speed_cannot_be_reduced_below_base: the slow takes nothing below the base speed; a penalty of the player's own stays.</summary>
        public bool SlowKeepsBase { get; init; }

        /// <summary>The maximum Runic Ward.</summary>
        public int MaximumWard { get; init; }
        public int MaximumDivinity { get; init; }

        /// <summary>The Spirit pool (<see cref="World.Poe2Spirit.Of"/>).</summary>
        public int Spirit { get; init; }

        /// <summary>The final <see cref="Poe2CharacterStats.LightRadius"/>.</summary>
        public int LightRadiusPercent { get; init; }

        /// <summary>The final <see cref="MovementVelocityPermyriad"/>. The server's walk estimate goes as much faster.</summary>
        public int MovementPermyriad => MovementPermyriadWith(0);

        /// <summary>The final <see cref="MovementVelocityPermyriad"/> with <paramref name="increase"/> percent more among the
        /// increases (the sprint's), in the client's own steps and single precision: the armour's factor to a whole percent
        /// (0x142640f50), the increases × that to a whole percent (0x142641cd0), then × 100 (0x14263d700).</summary>
        public int MovementPermyriadWith(int increase)
        {
            if (MovementOnly is { } only) return (only + increase) * 100;
            static int Whole(float percent) => (int)(percent < 0 ? percent - 0.5f : percent + 0.5f);
            int armour = Whole(100f * (Math.Max(0, 10000 + ArmourMovementPermyriad) / 10000f) - 100f);
            float own = (100 + MovementPercent + increase) * (Math.Max(0, 100 + armour) / 100f);
            int slowed = Whole(own * ((100 + MovementSlowPercent) / 100f) - 100f);
            return (SlowKeepsBase ? Math.Max(slowed, Math.Min(Whole(own - 100f), 0)) : slowed) * 100;
        }

        /// <summary>The (key, value) pairs of the player's Stats component.</summary>
        public IReadOnlyList<(uint Key, int Value)> Stats =>
        [
            (Poe2CharacterStats.MaximumLife, MaximumLife), (Poe2CharacterStats.MaximumMana, MaximumMana),
            (Poe2CharacterStats.Strength, Strength), (Poe2CharacterStats.Dexterity, Dexterity),
            (Poe2CharacterStats.Intelligence, Intelligence),
            (StrengthForRequirements, Strength), (DexterityForRequirements, Dexterity),
            (IntelligenceForRequirements, Intelligence),
            (StrengthForGemRequirements, ForGems.Strength), (DexterityForGemRequirements, ForGems.Dexterity),
            (IntelligenceForGemRequirements, ForGems.Intelligence),
            .. Extra ?? [],
            .. MovementPermyriad != 0 ? new[] { (MovementVelocityPermyriad, MovementPermyriad) } : [],
            // As life: the client shows the maximum sent; base_maximum_energy_shield alone left the HUD at 0/0 (live
            // 2026-11-29, a +10 energy shield passive).
            .. MaximumEnergyShield != 0 ? new[] { (Poe2CharacterStats.MaximumEnergyShield, MaximumEnergyShield) } : [],
            // As life: the client shows the final value sent, spirit (virtual); it does not add up base_spirit itself.
            .. Spirit != 0 ? new[] { (InstanceSessionPoe2.SpiritKey, Spirit) } : [],
            .. MaximumDivinity != 0 && Poe2Build.Is100 ? new[] { (Poe2CharacterStats.MaximumDivinity, MaximumDivinity) } : [],
            .. MaximumWard != 0 && Poe2Build.Is100 ? new[] { (Poe2CharacterStats.MaximumWard, MaximumWard) } : [],
            .. LightRadiusPercent != 0 && Poe2Build.Is100 ? new[] { (LightRadius, LightRadiusPercent) } : [],
        ];
    }

    /// <summary>"{0}% more Global Evasion Rating and Energy Shield" (a factor of its own on both, 0x14272a110).</summary>
    public const string HandWrapsMore = "hand_wraps_evasion_rating_and_energy_shield_+%_final";

    /// <summary>Amanamu's Gaze in boots (<see cref="Sheet.MovementOnly"/>).</summary>
    public const string MovementOnlyBySpirit = "abyss_socketable_movement_speed_is_only_base_+%_per_15_spirit_up_to_+40%";

    /// <summary>The slowdown of the worn armour pieces (ArmourTypes.IncreasedMovementSpeed, summed): a modifier of its own,
    /// not one of the movement speed increases.</summary>
    public const string ArmourMovementStat = "from_armour_movement_speed_+permyriad_final";

    /// <summary>The class's sheet at a level; a level below 1 counts as 1.</summary>
    public static Sheet For(Poe2Classes.Row row, int level) => For(row, level, null);

    /// <summary>Not a stat of the client's: what the increases of one worn piece's own energy shield add, in hundredths.</summary>
    internal const string WornShieldIncrease = "worn_energy_shield_increase_hundredths";

    // The modifier stats the sheet folds into its own numbers (the passive tree's, wave 28); every other goes out raw.
    const string BaseStrength = "base_strength", BaseDexterity = "base_dexterity", BaseIntelligence = "base_intelligence",
        AllAttributes = "additional_all_attributes", BaseAllAttributes = "base_all_attributes", BaseLifeStat = "base_maximum_life", LifePercent = "maximum_life_+%",
        BaseManaStat = "base_maximum_mana", ManaPercent = "maximum_mana_+%", AttributeText = "display_passive_attribute_text",
        MovementPercentStat = "base_movement_velocity_+%", BaseEnergyShieldStat = "base_maximum_energy_shield",
        TotalEnergyShieldStat = "base_total_maximum_energy_shield_+", EnergyShieldPercent = "maximum_energy_shield_+%", AllPoolsPercent = "maximum_life_mana_and_energy_shield_+%",
        LifeToEnergyShield = "maximum_life_%_to_convert_to_maximum_energy_shield",
        GemsHighest = "gem_requirements_can_be_satisfied_by_highest_attribute";

    // The flat and increased attribute stats, in the order strength, dexterity, intelligence: what the client's calculators
    // add up (0x1427459e0, 0x142746160, 0x1427469c0, build 27491293).
    static readonly string[][] AttributeFlats =
    [
        [BaseStrength, "additional_strength", "base_strength_and_dexterity", "additional_strength_and_dexterity",
            "base_strength_and_intelligence", "additional_strength_and_intelligence", AllAttributes, BaseAllAttributes],
        [BaseDexterity, "additional_dexterity", "base_strength_and_dexterity", "additional_strength_and_dexterity",
            "base_dexterity_and_intelligence", "additional_dexterity_and_intelligence", AllAttributes, BaseAllAttributes],
        [BaseIntelligence, "additional_intelligence", "base_strength_and_intelligence", "additional_strength_and_intelligence",
            "base_dexterity_and_intelligence", "additional_dexterity_and_intelligence", AllAttributes, BaseAllAttributes],
    ];
    static readonly string[][] AttributePercents =
    [
        ["strength_+%", "strength_and_dexterity_+%", "strength_and_intelligence_+%", "all_attributes_+%"],
        ["dexterity_+%", "strength_and_dexterity_+%", "dexterity_and_intelligence_+%", "all_attributes_+%"],
        ["intelligence_+%", "strength_and_intelligence_+%", "dexterity_and_intelligence_+%", "all_attributes_+%"],
    ];
    /// <summary>The attributes of someone other than the player from their own points and these stats, by the player's sums.</summary>
    public static (int Strength, int Dexterity, int Intelligence) AttributesOf(IReadOnlyDictionary<string, int> stats, int strength, int dexterity, int intelligence)
    {
        int Of(int own, int which) => Math.Max(0, Rounded((own + AttributeFlats[which].Sum(s => stats.GetValueOrDefault(s))) * (100 + AttributePercents[which].Sum(s => stats.GetValueOrDefault(s))) / 100f));
        return (Of(strength, 0), Of(dexterity, 1), Of(intelligence, 2));
    }

    /// <summary>Runic Ward: maximum_ward and ward_recovery_per_minute (virtual, 1.0: what the panel's rows 100 and 101 and the pool
    /// read), and what the maximum is made of.</summary>
    public static uint MaximumDivinity => Poe2Build.Stat(26003);
    public static uint DivinityRecoveryPerMinute => Poe2Build.Stat(26010);   // virtual, as the ward's below
    public static uint MaximumWard => Poe2Build.Stat(0x619d);
    public static uint WardRecoveryPerMinute => Poe2Build.Stat(0x619f);
    public const string BaseWardStat = "base_maximum_ward", BodyArmourArmour = "base_body_armour_physical_damage_reduction_rating";
    /// <summary>The worn helmet's armour, which Emergent Vigour and Jiquani's Thesis count.</summary>
    public const string HelmetArmour = "base_helmet_armour";

    /// <summary>How much percent of the base life is converted to twice as much armour (Decree of Loyalty; 0x142644a50, 0x14272bfa0: of
    /// 1000 life at 40 % Chaos Resistance 600 is left before the increases, and the armour has 800); not a stat of the client.</summary>
    public const string LifeToArmour = "server:life_%_to_twice_as_much_armour";
    static readonly HashSet<string> Folded = [.. AttributeFlats.Concat(AttributePercents).SelectMany(ids => ids), AllPoolsPercent, LifeToEnergyShield];

    // The calculators work in single precision and round to the nearest whole number, a half away from zero.
    static int Rounded(float value) => (int)(value + (value < 0 ? -0.5f : 0.5f));
    static float Factor(int percent) => Math.Max(0, (100 + percent) / 100f);

    /// <summary>
    /// The class's sheet at a level with <paramref name="modifiers"/> (Stats Id, client key, value) added, as the 1.0 client's
    /// calculators work it out (build 27491293; the vectors of scripts/re/poe2/sheet_vectors.py are their results), and every
    /// other stat summed by key in <see cref="Sheet.Extra"/>:
    /// <list type="bullet">
    /// <item>an attribute = (class + flats) × increases × more;</item>
    /// <item>life (0x142644f50) = (base + per level + 2 × strength + flats, less the share converted) × increases × more;</item>
    /// <item>mana (0x142647a70) likewise with intelligence, Eldritch Battery's energy shield (0x142647e60: the base one, without
    /// its increases) added to its base;</item>
    /// <item>energy shield (0x142648ee0) = (flats + the life converted to it) × increases × more; Eldritch Battery takes the
    /// flats only.</item>
    /// </list>
    /// </summary>
    public static Sheet For(Poe2Classes.Row row, int level, IEnumerable<(string Id, uint Key, int Value)>? modifiers)
    {
        level = Math.Max(1, level);
        var sums = new Dictionary<string, int>();
        var extra = new Dictionary<uint, int>();
        var bag = new Dictionary<string, int>(StringComparer.Ordinal);
        bool gemsTakeHighest = false;
        foreach (var (id, key, value) in modifiers ?? [])
        {
            bag[id] = bag.GetValueOrDefault(id) + value;
            gemsTakeHighest |= id == GemsHighest && value != 0;   // sent as it is too, as any other
            if (id is BaseStrength or BaseDexterity or BaseIntelligence or AllAttributes or BaseAllAttributes or BaseLifeStat or LifePercent or BaseManaStat
                or ManaPercent or MovementPercentStat or ArmourMovementStat or BaseEnergyShieldStat or EnergyShieldPercent or WornShieldIncrease)
                sums[id] = sums.GetValueOrDefault(id) + value;
            // The folded ones are read from the bag below; an item's stat without a client key (0) is not sent.
            else if (!Folded.Contains(id) && key != 0 && id != AttributeText) extra[key] = extra.GetValueOrDefault(key) + value;
        }
        if (World.Poe2PassiveStats.Enabled) World.Poe2Tribute.Apply(bag);
        // The keystones' and ascendancies' sheet rules (Poe2PassiveStats.SheetOf; plain without them).
        var rules = World.Poe2PassiveStats.SheetOf(bag);
        int Sum(params string[] ids) => ids.Sum(id => bag.GetValueOrDefault(id));
        int Attribute(int own, int which) => Math.Max(0, Rounded((own + Sum(AttributeFlats[which])) * (100 + Sum(AttributePercents[which])) / 100f
            * (float)rules.AttributesMore));
        int strength = Attribute(row.Strength, 0), dexterity = Attribute(row.Dexterity, 1), intelligence = Attribute(row.Intelligence, 2);
        int allPools = Sum(AllPoolsPercent), converted = Math.Clamp(Sum(LifeToEnergyShield), 0, 100), toArmour = Math.Clamp(Sum(LifeToArmour), 0, 100 - converted);
        int baseLife = BaseLife + LifePerLevel * level + rules.LifePerStrength * strength + Sum(BaseLifeStat)
            // "{0:+d} to maximum Life per 8 Armour on Equipped Helmet" (total_base_maximum_life_before_conversion: whole eights).
            + Sum("gain_X_max_life_per_8_armour_on_equipped_helmet") * (Sum(HelmetArmour) / 8)
            + Sum("X_life_per_4_dexterity") * (dexterity / 4);   // 0x1426452d0
        int life = Math.Max(1, Rounded(Rounded(baseLife * Factor(-converted - toArmour)) * Factor(Sum(LifePercent) + allPools) * (float)rules.LifeMore));
        int lifeForThresholds = life;
        // Chaos Inoculation "Maximum Life is 1", also for what is converted.
        if (rules.LifeIsOne) life = baseLife = 1;
        // Beidat's Gaze and Hand: a point of base mana / energy shield per so many points of the final maximum life.
        int gaze = rules.LifePerBaseMana > 0 ? life / rules.LifePerBaseMana : 0, hand = rules.LifePerBaseEnergyShield > 0 ? life / rules.LifePerBaseEnergyShield : 0;
        int baseShield = Sum(BaseEnergyShieldStat) + hand;
        // "Gain no inherent bonus from Intelligence".
        int baseMana = BaseMana + ManaPerLevel * level + (Sum("gain_no_inherent_bonus_from_intelligence") != 0 ? 0 : rules.ManaPerIntelligence * intelligence)
            + Sum(BaseManaStat) + gaze + Sum("gain_X_max_mana_per_3_armour_on_equipped_helmet") * (Sum(HelmetArmour) / 3);
        // "Gain {0}% of maximum Mana as Extra maximum Energy Shield": of the base mana, before both increases.
        // "Gain {0}% of maximum Life as Extra maximum Energy Shield" and what is converted: of the base life, one sum (0x142649980).
        int lifeToShield = Rounded(baseLife * ((converted + Sum("maximum_life_%_to_gain_as_maximum_energy_shield")) / 100f)
            + baseMana * (Sum("mana_%_to_gain_as_energy_shield") / 100f));
        // Eldritch Battery "Convert 100% of maximum Energy Shield to maximum Mana".
        // Immaculate Adherence "Convert 100% of maximum Energy Shield to maximum Divinity": the base's, before the shield's increases; with
        // Eldritch Battery half goes each way (the client's 0x142648e70, run). What life and mana give the shield stays there.
        int divinity = 0;
        if (Sum("convert_100%_energy_shield_to_divinity") != 0 && Sum("energy_shield_cannot_be_converted") == 0)
        {
            int share = rules.EnergyShieldToMana ? 50 : 100, total = Sum(TotalEnergyShieldStat), part = baseShield * share / 100;
            // maximum_divinity (0x14264bac0): "increased maximum Divinity per Corrupted Item Equipped" joins its increases.
            divinity = Math.Max(0, Rounded((part + total * share / 100) * Factor(Sum("maximum_divinity_+%")
                + Sum("maximum_divinity_+%_per_equipped_corrupted_item") * Sum(World.Poe2Spirit.CorruptedItems))));
            baseShield -= part;
        }
        if (rules.EnergyShieldToMana && Sum("energy_shield_cannot_be_converted") == 0) (baseMana, baseShield) = (baseMana + baseShield, 0);
        int mana = Math.Max(0, Rounded(baseMana * Factor(Sum(ManaPercent) + allPools) * (float)rules.ManaMore));
        // combined_energy_shield_+% (0x14264a8e0) also has the increased armour, evasion and energy shield.
        float shieldFactor = Factor(Sum(EnergyShieldPercent, "global_armour_evasion_energy_shield_+%") + allPools + (Sum(World.Poe2PassiveStats.AlternateStrength) != 0 ? strength / 2 : 0));
        shieldFactor *= Factor(Sum("armour_evasion_energy_shield_+%_final_with_endurance_charges"));   // Charge Regulation
        shieldFactor *= Factor(Sum("evasion_rating_and_energy_shield_+%_final_from_killstreak"));
        shieldFactor *= Factor(Sum(HandWrapsMore));
        int energyShield = Math.Max(0, Rounded(baseShield * shieldFactor + lifeToShield * shieldFactor + Sum(WornShieldIncrease) / 100f)
            // A term of its own, that no increase scales, with the maximum life's share (0x142820910).
            + (Sum("convert_100%_energy_shield_to_divinity") != 0 && Sum("energy_shield_cannot_be_converted") == 0 ? 0
                : Rounded(Sum(TotalEnergyShieldStat) + life * (Sum("base_maximum_life_%_to_gain_as_total_energy_shield") / 100f))));
        // "Your maximum Energy Shield is equal to {0}% of your Strength": in place of all of it (0x142648ee0).
        if (Sum("unique_body_armour_maximum_energy_shield_override_is_%_of_strength") is > 0 and var ofStrength) energyShield = strength * ofStrength / 100;
        // maximum_ward (0x14264c310): the flats, the base life's share, and the body armour's defences by whole fives, × the increases; then the maximum life's share.
        int ward = Math.Max(0, Rounded((Sum(BaseWardStat) + Rounded(baseLife * (Sum("base_maximum_life_%_to_gain_as_maximum_ward") / 100f))
            + (Sum(BodyArmourArmour) + Sum(World.Poe2Spirit.BodyArmourEvasion)) / 5 * Sum("ward_+_per_armour_and_evasion_rating_on_body_armour")
            + Sum(World.Poe2Spirit.BodyArmourEnergyShield) / 5 * Sum("ward_+_per_maximum_energy_shield_on_body_armour")) * Factor(Sum("maximum_ward_+%"))
            + life * (Sum("maximum_life_%_to_gain_as_total_ward") / 100f)));
        // Blood Magic "You have no Mana".
        if (rules.NoMana) mana = 0;
        int spirit = World.Poe2Spirit.Of(bag, level, life, strength, dexterity, intelligence), perSpirit = Sum(MovementOnlyBySpirit);
        return new Sheet(life, mana, strength, dexterity, intelligence, extra.Count == 0 ? null : [.. extra.Select(e => (e.Key, e.Value))],
            Math.Max(-90, sums.GetValueOrDefault(MovementPercentStat)), energyShield, gemsTakeHighest)
        { LifeForThresholds = lifeForThresholds, ArmourOfLife = Rounded(baseLife * (toArmour / 100f)) * 2, ArmourMovementPermyriad = sums.GetValueOrDefault(ArmourMovementStat),
            MaximumWard = ward, MaximumDivinity = divinity, Spirit = spirit, MovementOnly = perSpirit != 0 ? Math.Min(40, spirit / 15 * perSpirit) : null,
            LightRadiusPercent = Sum("light_radius_+%") + World.Poe2Spirit.Tribute(bag) / 10 * Sum("light_radius_+%_per_10_tribute") };
    }
}
