using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// PoE2's hit and defence rules on the server (wave 104, <see cref="Poe2CombatRules"/>), behind <see cref="CombatRules"/>
/// (env <c>Game_POE2_COMBAT_RULES=1</c>; off by default, as the game gets harder and easier in places and none of it is
/// seen live yet). On:
/// <list type="bullet">
/// <item>a monster's hit on the player: its accuracy (DefaultMonsterStats) against the player's evasion (7 + the worn
/// pieces' + base_evasion_rating, Ã— the increases), through an entropy counter (no random misses); a shield's block
/// chance (ShieldTypes Block Ã— block_chance_+%, at most 50 + additional_maximum_block_%) stops the rest; what lands is
/// split by its types (monster-hit-types.json), the physical part reduced by armour (A / (A + 10 Ã— D), at most 90 %), the
/// others by the player's resistances (passives, quest rewards, worn items, a resistance charm) with the area level's
/// penalty (ResistancePenaltyPerAreaLevel, elemental only), capped at 75 + the maximum stats;</item>
/// <item>the ignite, poison and bleeding the hit inflicts (with Game_POE2_PLAYER_AILMENTS) are worked out from the hit
/// before mitigation and then reduced by fire / chaos resistance (bleeding by nothing);</item>
/// <item>the player's attack: its accuracy (6 a level + 8 a dexterity + accuracy_rating, Ã— accuracy_rating_+%, falling
/// off beyond 20 units to âˆ’90 % at 90) against the monster's evasion through the monster's entropy; a missed attack
/// lands nothing (no action hit). A hit may crit (the weapon's critical chance, 5 % unarmed, Ã— the increases and the
/// supports'), for +100 % (+ base_critical_strike_multiplier_+); its physical part is reduced by the monster's armour (at
/// most 75 %) and each converted part by its own resistance, once, before leech and the ailments;</item>
/// <item>a hit's resistances on a monster: the curse's lowering added to the resistance (not a separate multiplier), the
/// player's penetration (base_reduce_enemy_*_resistance_%) taking a positive resistance down to 0 at most;</item>
/// <item>the spells' ailments on monsters at the data's chances: shock 25 Ã— and ignite 20 Ã— the hit's share of the
/// threshold (percent), chill 100 Ã— the share (at most 50 %);</item>
/// <item>life regeneration (life_regeneration_rate_per_minute_%, base_life_regeneration_rate_per_minute,
/// life_regeneration_rate_+%), mana regeneration's mana_regeneration_rate_+%, the energy shield's
/// energy_shield_delay_-% and energy_shield_recharge_rate_+%;</item>
/// <item>leech over time: each hit's leech is an instance that gives its amount over one second, and only the largest of a pool's
/// recovers at a time (KeywordPopups rows 28, 36, 402).</item>
/// </list>
/// Always (data, small): the energy shield's recharge starts 4 s after its last loss (BaseShieldRegenCooldownTimeMs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The default of each session's <see cref="CombatRules"/> (env Game_POE2_COMBAT_RULES=1).</summary>
    public static bool CombatRulesDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COMBAT_RULES") == "1";

    /// <summary>Whether PoE2's hit and defence rules apply (see the class notes).</summary>
    public bool CombatRules { get; set; } = CombatRulesDefault;

    /// <summary>The rules' own rolls (entropy seeds, crits, blocks), so that the damage rolls do not move.</summary>
    public Random CombatRandom { get; set; }

    /// <summary>What the last monster hit on the player came to (tests and logs).</summary>
    public enum DefenceOutcome { None, Hit, Evaded, Blocked, Rolled }

    public DefenceOutcome LastDefence { get; private set; }

    /// <summary>Whether the player's last attack roll missed, and whether it was a critical hit.</summary>
    public bool LastAttackMissed { get; private set; }

    public bool LastAttackCritical { get; private set; }

    private readonly EvasionEntropy _playerEvasion = new();
    private readonly Dictionary<int, EvasionEntropy> _monsterEvasion = [];

    // ---- The player's stats by Stats Id -------------------------------------------------------------------------

    private Dictionary<string, int>? _combatStats;
    private double _combatStatsAt = double.NegativeInfinity;

    /// <summary>How long the summed stats are kept (seconds; a change of the tree, the equipment or the
    /// weapon set renews them at once).</summary>
    public const double CombatStatsSeconds = 0.25;

    /// <summary>The player's stats by Stats Id: the passives' (a weapon set node's only while its set is in use), the
    /// quest rewards' and the worn items' (their global stats; the local ones are in the items' own values).</summary>
    public IReadOnlyDictionary<string, int> CombatStats(double now)
    {
        lock (_lock) return CombatStatsLocked(now);
    }

    /// <summary>How often the character's stats were summed up from all of its nodes and items (for the tests).</summary>
    internal int StatsSummed { get; private set; }

    internal Dictionary<string, int> CombatStatsLocked(double now)
    {
        ForgetWithOtherBonus();
        if (_combatStats is { } cached && now >= _combatStatsAt && now - _combatStatsAt < CombatStatsSeconds)
            return ConditionsAsKept(now) ? cached : _combatStats = WithConditions(_unconditional!, now);
        // Records written together ask at two or three times, each skill at all of them.
        if (_combatSums is { } sums && sums.TryGetValue((_weaponSet, now), out var summed))
        {
            (_combatStats, _combatStatsAt, _unconditional, _conditional, _conditionalStates) = (summed.Stats, now, summed.Unconditional, summed.Conditional, summed.States);
            return ConditionsAsKept(now) ? summed.Stats : _combatStats = WithConditions(_unconditional!, now);
        }
        StatsSummed++;
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string id, int v) => d[id] = d.GetValueOrDefault(id) + v;
        // A weapon set node counts only while its set is in use (wave 101's PassiveModifiers; it counted always here).
        foreach (var (id, _, v) in PassiveModifiers()) Add(id, v);
        foreach (var (id, _, v) in _quests.RewardStats(_questFlags)) Add(id, v);
        foreach (var (id, v) in WornGlobalStats()) Add(id, v);
        foreach (var (id, v) in BonusPlayerStats) Add(id, v);   // as PlayerStatBag (the tests' and wave 95's extra stats)
        if (OfferedSpellDamage(now) is > 0 and var offered) Add("spell_damage_+%", offered);   // Soul Offering
        if (BlessingCold(now) is > 0 and var moon) Add("non_skill_base_all_damage_%_to_gain_as_cold", moon);   // Lunar Blessing
        if (CalamityFire(now) is > 0 and var burning) Add("non_skill_base_all_damage_%_to_gain_as_fire", burning);   // Walking Calamity
        if (RecoveryDebuffed(now) is not 0 and var debuffed) Add("life_recovery_rate_+%", debuffed);
        if (MarkGain(now) is > 0 and var gain) Add("non_skill_base_all_damage_%_to_gain_as_lightning", gain);   // the activated Voltaic Mark
        if (DivineStrikesOn(now)) Add("non_skill_base_all_damage_%_to_gain_as_lightning_with_strike_skills", DivineStrikesGain);
        if (now < _boon.Until && _boon.SpellDamage > 0) Add("spell_damage_+%", _boon.SpellDamage);
        if (_unholyMight || _commandMight || PlayerUnholyMight(now)) Add("non_skill_base_all_damage_%_to_gain_as_chaos", UnholyMightGranted);
        if (FreezingMarkGain(now) is > 0 and var cold) Add("non_skill_base_all_damage_%_to_gain_as_cold", cold);   // the activated Freezing Mark
        if (BloomRegeneration is > 0 and var bloomed) Add("base_life_regeneration_rate_per_minute", bloomed);   // Toxic Domain
        Poe2ShapeShiftForms.Apply(d, _form, _level, TurnedAnimalRecently(now));
        if (InevitableCriticals(now) is > 0 and var inevitable) Add("critical_strike_chance_+%", inevitable);
        AddByQuantity(d);
        AddRageSpeed(d);
        (_combatStats, _combatStatsAt) = (WithConditions(d, now), now);
        if (_combatSums is { } made) made[(_weaponSet, now)] = (_combatStats, _unconditional!, _conditional, _conditionalStates);
        return _combatStats;
    }

    internal void ForgetCombatStats() => (_combatStats, _passiveStatBag, _gemLevelStats, _sheet, _unmetOf) = (null, default, null, null, null);

    private static int S(IReadOnlyDictionary<string, int> s, string id) => s.GetValueOrDefault(id);

    private int SheetStat(uint key) => CurrentSheet().Stats.Where(s => s.Key == key).Sum(s => s.Value);

    internal int AreaLevel => _area?.Level ?? (_monsters.Count > 0 ? _monsters[0].Level : 1);

    // ---- Defence ---------------------------------------------------------------------------------------------------

    /// <summary>The player's armour: the worn pieces' (the sheet's) plus base_physical_damage_reduction_rating, Ã— the
    /// global increases.</summary>
    public double PlayerArmour(double now)
    {
        lock (_lock) return ArmourAndEvasionLocked(now).Armour;
    }

    // When the player last Hit a monster.
    private double _hitEnemyAt = double.NegativeInfinity;

    private int WornBodyEvasion() => !UnmetRows().Contains(Poe2Equipment.BodyArmourRow) && Equipment[Poe2Equipment.BodyArmourRow].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type
        ? StalkingPanther(Poe2Equipment.BodyArmourRow, Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Evasion) : 0;
    // What the increases of one piece's own defences add. The client gives each piece the general increases and its own in one sum
    // (combined_armour_from_shield_+% 0x14272b7e0, _from_body_+% 0x14272bbb0, evasion 0x142726900 and 0x1427269f0, energy shield
    // 0x14264ae30, 0x14264b1c0 and, for a focus, 0x14264b310), so its own is worth its share of the piece.
    private (double Armour, double Evasion, double EnergyShield) WornIncreases(IReadOnlyDictionary<string, int> s)
    {
        // Stalking Panther changes the evasion of the piece itself.
        // What of the piece's own evasion counts as armour stands under the piece's armour increases (unbroken_armour, 0x14272c2f0).
        (double Armour, int Evasion, int EnergyShield) Of(byte row) => WornDefences(row) is var own ? (own.Armour + own.Evasion * EvasionAsArmour(s), StalkingPanther(row, own.Evasion), own.EnergyShield) : default;
        double armour = 0, evasion = 0, shield = 0;
        if (S(s, "shield_armour_evasion_energy_shield_+%") is var held and not 0 && OffHand?.Wieldable is 12 or 21 or 28 or 29)
        {
            var piece = Of(Poe2Equipment.OffRow(_weaponSet));
            (armour, evasion, shield) = (piece.Armour * held / 100.0, piece.Evasion * held / 100.0, piece.EnergyShield * held / 100.0);
        }
        if (S(s, "energy_shield_from_focus_+%") is var focus and not 0 && OffHand?.Wieldable is 19) shield += Of(Poe2Equipment.OffRow(_weaponSet)).EnergyShield * focus / 100.0;
        var (a, e, es) = (S(s, "body_armour_+%"), S(s, "body_armour_evasion_rating_+%"), S(s, "maximum_energy_shield_from_body_armour_+%"));
        if (S(s, "energy_shield_from_helmet_+%") is var helm and not 0) shield += Of(Poe2Equipment.HelmRow).EnergyShield * helm / 100.0;   // 0x14264b0d0
        if (a == 0 && e == 0 && es == 0) return (armour, evasion, shield);
        var body = Of(Poe2Equipment.BodyArmourRow);
        return (armour + body.Armour * a / 100.0, evasion + body.Evasion * e / 100.0, shield + body.EnergyShield * es / 100.0);
    }

    // The share of the base evasion that counts as base armour (total_evasion_rating_%_as_armour, 0x1427dbff0). The client adds Iron
    // Reflexes' hundred here too, so what it converts stands under the armour's increases and not under the evasion's.
    private static double EvasionAsArmour(IReadOnlyDictionary<string, int> s) => S(s, "evasion_rating_%_to_gain_as_armour") / 100.0
        + (Poe2PassiveStats.Enabled && S(s, Poe2PassiveStats.IronReflexes) != 0 ? 1 : 0);

    // The armour and evasion with their increases, then the ascendancies' "more" and Iron Reflexes (Poe2PassiveStats).
    private (double Armour, double Evasion) ArmourAndEvasionLocked(double now)
    {
        var s = CombatStatsLocked(now);
        double flat = SheetStat(Poe2CharacterStats.Armour) + S(s, "base_physical_damage_reduction_rating")
            + S(s, "armour_and_evasion_rating_+") + S(s, "base_physical_damage_reduction_rating_no_display") + S(s, BarkskinArmourStat)
            + ArmourOfLifeLost(s, now) + PerUndead(s, "physical_damage_reduction_rating_per_active_undead_minion", now) + _maximumMana * S(s, "mana_%_to_gain_as_armour") / 100   // the client's 0x14272d240
            + (S(s, "maximum_life_%_to_convert_to_twice_as_much_armour_per_1%_chaos_resistance") > 0 ? CurrentSheet().ArmourOfLife : 0)
            + _maximumLife * (double)S(s, ArmourOfLife) / 100;   // 0x14272973d
        double evasionFlat = Poe2CombatRules.PlayerBaseEvasion + SheetStat(Poe2CharacterStats.EvasionRating) + S(s, "base_evasion_rating") + S(s, "armour_and_evasion_rating_+");
        flat += WayfarerRating(s);
        // "Gain {0}% of Evasion Rating as extra Armour" (0x1427dbff0, 0x14272bfa0): of the evasion without its increases, with the armour's.
        flat += evasionFlat * EvasionAsArmour(s);
        // Titan's Stone Skin, "{0}% more Armour from Equipped Body Armour" (0x14272c572).
        double ArmourOf(byte row) => WornDefences(row) is var own ? own.Armour + own.Evasion * EvasionAsArmour(s) : 0;
        if (Poe2PassiveStats.Enabled && S(s, StoneSkin) is var stone and not 0) flat += ArmourOf(Poe2Equipment.BodyArmourRow) * stone / 100.0;
        // "{0}% more Armour from Equipped Boots while you have a Totem".
        if (Poe2PassiveStats.Enabled && S(s, "armour_from_equipped_boots_+%_final_while_totem_active") is var boots and not 0 && PlayerStateOf["number_of_active_totems"](this, now) > 0)
            flat += ArmourOf(Poe2Equipment.BootsRow) * boots / 100.0;
        double armour = Math.Max(0, WornIncreases(s).Armour + flat * (1 + (S(s, "physical_damage_reduction_rating_+%") + S(s, "evasion_and_physical_damage_reduction_rating_+%")
            + S(s, "global_armour_evasion_energy_shield_+%")) / 100.0));
        armour = Math.Max(0, armour - PlayerDebuffStat(CurseArmour));   // total_final_armour_- (0x14272bdc0), off the whole
        // "Convert All Armour to Evasion Rating" (0x1427dc0a0): the armour without its increases, with the evasion's.
        if (S(s, "converts_all_armour_to_evasion_rating") != 0) (evasionFlat, armour) = (evasionFlat + flat, 0);
        // "increased Evasion Rating from Equipped Body Armour".
        // As every increase it adds up with the others, on that piece's share only.
        double fromBody = WornIncreases(s).Evasion;
        double evasion = Math.Max(0, fromBody + evasionFlat * (1 + (S(s, "evasion_rating_+%") + PlayerDebuffStat("evasion_rating_+%") + S(s, "evasion_and_physical_damage_reduction_rating_+%")
            + S(s, "global_armour_evasion_energy_shield_+%")) / 100.0)) + WayfarerRating(s);
        double valour = 1 + _valour / 100.0;   // "1% more Armour and Evasion per 1 Valour"
        // The Standards' "to Total" comes after every increase and "more" (0x14272cebe, 0x142728135).
        var (a, e) = Poe2PassiveStats.ArmourAndEvasion(s, armour * valour * Math.Max(0, 1 + S(s, "armour_+%_final") / 100.0) * (1 + S(s, "arctic_tomb_total_armour_+%_final") / 100.0), evasion * WindDancerEvasionMore * Math.Max(0, 1 + S(s, Poe2CharacterStats.HandWrapsMore) / 100.0) * valour * (1 + (BlindOnYou(s) is not 0 and var own ? own : PlayerDebuffStat(BlindEvasion)) / 100.0));
        return (SekhemasDefence(true, a + S(s, "base_total_armour_+")),
            SekhemasDefence(false, e + S(s, "base_total_evasion_+")));
    }

    /// <summary>The player's evasion rating: 7 (Character.ot) plus the worn pieces' and base_evasion_rating, Ã— the
    /// global increases.</summary>
    public double PlayerEvasion(double now)
    {
        lock (_lock) return ArmourAndEvasionLocked(now).Evasion;
    }

    /// <summary>The player's resistance to a damage type in this area: the stats' (and an active resistance charm's)
    /// with the area level's penalty for the elements, capped at 75 + the maximum stats, at least âˆ’200. Physical: 0.</summary>
    public int PlayerResistance(Poe2DamageType type, double now)
    {
        lock (_lock) return PlayerResistanceLocked(type, now);
    }

    internal static readonly (string Stat, Poe2DamageType First, Poe2DamageType Second)[] ResistancePairs =
    [
        ("fire_and_cold_damage_resistance_%", Poe2DamageType.Fire, Poe2DamageType.Cold),
        ("fire_and_lightning_damage_resistance_%", Poe2DamageType.Fire, Poe2DamageType.Lightning),
        ("cold_and_lightning_damage_resistance_%", Poe2DamageType.Cold, Poe2DamageType.Lightning),
        ("fire_and_chaos_damage_resistance_%", Poe2DamageType.Fire, Poe2DamageType.Chaos),
        ("cold_and_chaos_damage_resistance_%", Poe2DamageType.Cold, Poe2DamageType.Chaos),
        ("lightning_and_chaos_damage_resistance_%", Poe2DamageType.Lightning, Poe2DamageType.Chaos),
    ];

    internal int PlayerResistanceLocked(Poe2DamageType type, double now)
    {
        var (uncapped, maximum) = ResistanceSumsLocked(type, now);
        return Poe2CombatRules.CappedResistance(uncapped, maximum);
    }

    // The resistance before its cap, and the maximum (before the absolute one): the damage's and the character sheet's.
    private (int Uncapped, int Maximum) ResistanceSumsLocked(Poe2DamageType type, double now) => ResistanceSums(CombatStatsLocked(now), type, now);

    private (int Uncapped, int Maximum) ResistanceSums(Dictionary<string, int> s, Poe2DamageType type, double now)
    {
        string? name = type switch
        {
            Poe2DamageType.Fire => "fire", Poe2DamageType.Cold => "cold", Poe2DamageType.Lightning => "lightning",
            Poe2DamageType.Chaos => "chaos", _ => null,
        };
        if (name is null) return (0, Poe2CombatRules.BaseMaxResistance);
        bool elemental = type != Poe2DamageType.Chaos;
        // The pairs ("+X% to Fire and Cold Resistances") add to each of their two (0x14271f1b0, 0x142720190, 0x142721710,
        // 0x142722c40).
        int own = S(s, $"base_{name}_damage_resistance_%")
            + ResistancePairs.Where(p => p.First == type || p.Second == type).Sum(p => S(s, p.Stat));
        int value = own + CharmResistance(type, now)
            // "Your Elemental Resistances cannot be lowered by Curses" (0x142723c00).
            + (elemental && S(s, "elemental_resistance_cannot_be_lowered_by_curses") != 0 ? Math.Max(0, PlayerDebuffStat(CurseElements)) : PlayerDebuffStat(elemental ? CurseElements : CurseChaos)) - PlayerExposureTo(type)
            + (elemental ? S(s, "base_resist_all_elements_%") + WayfarerResistance(s) + Poe2CombatRules.ResistancePenalty(AreaLevel) : 0);
        int maximum = Poe2CombatRules.BaseMaxResistance + S(s, $"base_maximum_{name}_damage_resistance_%")
            + MaximumResistanceOfSupports(s, type) + S(s, "additional_maximum_all_resistances_%") + (now < _everlastingUntil ? EverlastingResistance : 0) + (elemental ? S(s, "additional_maximum_all_elemental_resistances_%") + MaximumOfRecent(type, s, now) : 0) + (BlockRaisesResistances(s) ? S(s, "additional_maximum_block_%") : 0);
        // "{0}% increased Elemental Resistances": what is added times it, cut off (0x14271f727, 0x142720720, 0x142721ca0).
        if (elemental) value = (int)(value * ((100 + S(s, "elemental_damage_resistance_+%")) / 100f));
        // The ascendancies' resistance rules (Smith of Kitava's Coal Stoker and Forged in Flame, Chayula's Gift).
        var sums = Poe2PassiveStats.Resistance(s, type, value, maximum, S(s, "base_fire_damage_resistance_%"),
            S(s, "base_maximum_fire_damage_resistance_%"));
        // "Your Maximum Resistances are {0}%", whatever else changes them (0x14271e470 and the other three).
        if (S(s, "override_maximum_damage_resistance_%") is not 0 and var set) sums = (sums.Item1, set);
        return ResistanceGone(s, type) ? (0, sums.Item2) : sums;
    }

    // `projectile`: against one ("{0}% increased Block chance against Projectiles").
    /// <summary>The player's chance to block (percent): the worn shield's (or buckler's) with block_chance_+%, capped.</summary>
    public int PlayerBlockChance(double now, bool projectile = false)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            if (CannotBlock(s)) return 0;
            // combined_base_block_% (0x14263a070): the shield's own and "+{0}% to Block chance", which needs no shield.
            int own = !UnmetRows().Contains(Poe2Equipment.OffRow(_weaponSet)) && Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault() is { } worn
                && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type ? ShieldBlock(worn.Item, type, s) : 0;
            int maximum = AddedMaximumBlock(s, now);
            int increase = S(s, "block_chance_+%") + (projectile ? S(s, "block_chance_+%_against_projectiles") : 0);
            return Poe2CombatRules.BlockChance(own + S(s, "additional_block_%") + PerUndead(s, "additional_block_%_per_active_undead_minion", now), increase, maximum);
        }
    }

    // What the cap of the block chance has over its base (0x14263c8c0): Turtle Charm's "Maximum Block chance is {0}%" replaces it.
    private int AddedMaximumBlock(Dictionary<string, int> s, double now) =>
        Poe2PassiveStats.Block(s).MaximumOverride is { } cap ? cap - Poe2CombatRules.BaseMaxBlock : BlockRaisesResistances(s) ? 0 : S(s, "additional_maximum_block_%")
            + (now - _activeBlockAt < RecentlySeconds ? S(s, "additional_maximum_block_%_if_blocked_with_active_block_recently") : 0);

    // The chance (0–1) that a monster's hit of an accuracy lands on the player.
    private double MonsterHitShare(int accuracy, double evasion, Dictionary<string, int> s)
    {
        // Tactician's "Maximum Chance to Evade is 50%" raises the least chance a hit has: the client's maximum
        // chance to evade (maximum_chance_to_evade_% 0x142304a10) is then 50, not 95.
        int least = Poe2PassiveStats.MinimumHitChance(s);
        // The client's rule against a player (0x1426fe260, chosen at 0x141e7c845): 1 − 0.95 E / (E + 4 A), with the evasion
        // it is sent (SheetDefencesLocked), rounded.
        return OffenceCalc
            ? Poe2OffenceCalc.HitChance(accuracy, (int)Math.Round(evasion, MidpointRounding.AwayFromZero), 100 - least, againstPlayer: true)
            : Math.Max(least, Poe2CombatRules.HitChance(accuracy, evasion)) / 100.0;
    }

    // The same in whole percents, as the roll takes it: the client's is cut off (ChancePercent).
    private int MonsterHitChance(int accuracy, double evasion, Dictionary<string, int> s)
    {
        double share = MonsterHitShare(accuracy, evasion, s);
        return OffenceCalc && EvasionAsClient ? (int)((float)share * 100f) : OffenceCalc ? ChancePercent((float)share) : (int)Math.Round(100 * share);
    }

    // The share (0–1) the player's armour takes off a physical hit, with its additional reduction, both under the cap (the
    // client's 0x1426fe100).
    private double PhysicalReduction(int amount, double armour, double evasion, Dictionary<string, int> s) =>
        Math.Min(Poe2PassiveStats.PhysicalReductionCap(s) / 100.0, S(s, "base_additional_physical_damage_reduction_%") / 100.0
            + Poe2CombatRules.ArmourReduction(Poe2PassiveStats.PhysicalArmour(s, armour, evasion, _playerEnergyShield), amount, 100));

    /// <summary>Whether she evades monsters' spells as she does attacks, and an evaded projectile is not told (env <c>Game_POE2_EVADED_UNTOLD</c>, on
    /// unless "0"). The client asks a spell's target for can_evade_spells (0x14232e9a0, DamageCalculationTypes), which Character.ot gives every player.
    /// Recorded on the official server, 28 Dec, 1.0.1: none of 181 projectile hits (0x1cd with a clone index) names a miss, but 10 of 43 attack
    /// projectiles and a skeleton's cold bolt flew through her with neither a hit nor a message, so missing messages do not show that spells always land.</summary>
    public static bool EvadedUntold { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EVADED_UNTOLD") != "0";

    // The hit is of a skill that the data knows and that is no attack (monster-hit-types.json "attack").
    private bool SpellOfMonster(int monster, World.Poe2Monsters.Attack attack) => !EvadedUntold && monster >= 0 && monster < _monsters.Count
        && HitTypes.HitOf(_monsters[monster].VarietyId, attack.Projectile is not null, attack.Effect) is { Attack: false } hit && !ReferenceEquals(hit, World.Poe2HitTypes.Physical);

    /// <summary>Whether her evasion counts from the client's own start value and with its cut-off chance (env <c>Game_POE2_EVASION_AS_CLIENT</c>, on
    /// unless "0"): the client decides for itself whether a monster's blow lands (0x14232ede0), and only a landed one pushes her. With another
    /// start both sides disagree: damage without the push, or a push without damage.</summary>
    public static bool EvasionAsClient { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EVASION_AS_CLIENT") != "0";

    // A monster's hit before its damage: evaded (its accuracy against the player's evasion, by entropy) or blocked
    // (the shield's chance). Hits without a known monster (its kit's spells) are neither.
    // `spell`: never evaded, the older rule (SpellOfMonster, only without EvadedUntold).
    // `sequence`: of the action that strikes, null for a blow of none.
    private DefenceOutcome AvoidHit(int monster, double now, bool projectile = false, bool spell = false, ushort? sequence = null)
    {
        if (monster < 0 || monster >= _monsters.Count) return DefenceOutcome.Hit;
        if (projectile && AvoidsProjectile(now)) return DefenceOutcome.Evaded;
        int accuracy = spell ? 0 : AccuracyAgainstPlayer(monster, now);
        if (accuracy > 0 && S(CombatStatsLocked(now), "base_cannot_evade") == 0 && !RaiseShieldHeld)   // "You cannot Evade while your Shield is raised"; 0x142756af0
        {
            double evasion = PlayerEvasion(now);
            int chance = LandsWithLuck(MonsterHitChance(accuracy, evasion, CombatStatsLocked(now)));
            bool landed = _playerEvasion.Hits(chance, now, CombatRandom,
                EvasionAsClient && sequence is { } action && action != NoActionSequence ? World.EvasionEntropy.ClientStart(PlayerId, action) : null);
            measure?.Emit("evasion_check", now, MonsterId(monster), PlayerId, new { accuracy, evasion, chance_percent = chance, landed });
            if (!landed) return DefenceOutcome.Evaded;
        }
        // KeywordPopups row 72: "You can't Block while Stunned or Frozen."
        if (PlayerStunBlocks(now)) return DefenceOutcome.Hit;
        int block = PlayerBlockChance(now, projectile);
        // "Chance to Block Damage is Lucky" (0x14263c340: a roll more, the better one counts; Unlucky the worse one).
        int luck = S(CombatStatsLocked(now), BlockLuck);
        int? roll = block > 0 ? CombatRandom.Next(100) : null;
        if (roll is { } first && luck != 0) roll = luck > 0 ? Math.Min(first, CombatRandom.Next(100)) : Math.Max(first, CombatRandom.Next(100));
        measure?.Emit("block_check", now, MonsterId(monster), PlayerId, new { chance_percent = block, roll_percent = roll });
        if (roll < block) return DefenceOutcome.Blocked;
        return DefenceOutcome.Hit;
    }

    private const string BlockLuck = "base_block_chance_luck";

    // display_effective_block_%: the chance with the roll more, whole percents.
    private int EffectiveBlock(int block, double now) => S(CombatStatsLocked(now), BlockLuck) switch
    {
        0 => block,
        > 0 => (int)Math.Round(100 - (100 - block) * (100 - block) / 100.0, MidpointRounding.AwayFromZero),
        _ => (int)Math.Round(block * block / 100.0, MidpointRounding.AwayFromZero),
    };

    // A part of a hit on the player after its mitigation: armour on the physical part, resistance on the others.
    private int MitigatePart(Poe2DamageType type, int amount, double now, int monster = -1)
    {
        if (amount <= 0) return 0;
        var s = CombatStatsLocked(now);
        var (armour, evasion) = ArmourAndEvasionLocked(now);
        // "Defend with {0}% of Armour against Critical Hits" joins the others of DefendsWith.
        double critical = LastMonsterCritical && Poe2PassiveStats.Enabled && S(s, "defend_with_%_armour_against_critical_strikes") is > 100 and var defends ? (defends - 100) / 100.0 : 0;
        armour = LessBroken(armour, now) * (_defendsWith + critical);
        armour = DefendingArmour(s, armour);
        double left = type == Poe2DamageType.Physical
            ? amount * (1 - PhysicalReduction(amount, armour, evasion, s))
            : amount * (1 - Poe2CombatRules.ArmourReduction(Poe2PassiveStats.ElementalArmour(s, type, armour, evasion) + (type == Poe2DamageType.Chaos ? 0 : armour * ArmourSharePerLowResistance(s, now) / 100) + DeflectingArmour(s, type, armour, now) + ShieldAsArmour(s, type), amount))
                * ResistedFactor(s, type, now, MonsterPenetration(monster, type));
        return Math.Max(0, (int)Math.Round(left, MidpointRounding.AwayFromZero));
    }

    // A damage over time on the player from a hit's raw part: its resistance (fire for ignite, chaos for poison; a
    // bleed is physical and armour does not apply to damage over time).
    private double DotTaken(Poe2DamageType type, double perSecond, double now) =>
        (type == Poe2DamageType.Physical ? perSecond : perSecond * ResistedFactor(CombatStatsLocked(now), type, now))
        * Poe2PassiveStats.TakenMore(PassiveStatBag(), type) * UniqueTaken(type, now) * KnightTakenMore(PassiveStatBag(), now) * AdaptedNode(PassiveStatBag(), type);   // Chaos Inoculation, Chronomancer

    // ---- Offence ---------------------------------------------------------------------------------------------------

    // A 0–1 chance as the whole percent the entropy counter takes.
    private static int ChancePercent(float chance) => (int)Math.Round(Math.Clamp(chance, 0f, 1f) * 100, MidpointRounding.AwayFromZero);

    /// <summary>The player's accuracy rating (before its distance falloff).</summary>
    public double PlayerAccuracy(double now)
    {
        lock (_lock)
        {
            if (OffenceCalc) return PlayerOffenceLocked(null, now)["main_hand_accuracy_rating"];
            var s = CombatStatsLocked(now);
            int local = MainHandLocal("local_accuracy_rating");
            // Gemling's doubled attribute bonuses give 16 accuracy a dexterity (Poe2PassiveStats.SheetOf); the dexterity's
            // 8 is folded into the flat part, so PlayerAccuracy's own 8 a point is passed 0 points.
            var sheet = Poe2PassiveStats.SheetOf(s);
            int dexterity = CurrentSheet().Dexterity;
            double accuracy = Poe2CombatRules.PlayerAccuracy(_level, 0,
                S(s, "accuracy_rating") + local + sheet.AccuracyPerDexterity * dexterity, S(s, "accuracy_rating_+%")) * (1 + PlayerDebuffStat(BlindAccuracy) / 100.0);
            // Resolute Technique: "Accuracy Rating is Doubled".
            return (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(s, Poe2PassiveStats.ResoluteTechnique) ? accuracy * 2 : accuracy) * (1 + BlindOnYou(s) / 100.0);
        }
    }

    /// <summary>The player's accuracy with a skill's supports (<see cref="PlayerAccuracy"/> for one without any) against a
    /// monster this many cells from the player, before the distance falloff.</summary>
    public double PlayerAttackAccuracy(uint skillId, double cells, double now)
    {
        lock (_lock) return PlayerAccuracy(now) * SupportAccuracyMore(skillId, cells);
    }

    // The supports' "more" accuracy: Heightened Accuracy, and Reach's within two metres (a radius of 20, AreaCells).
    private double SupportAccuracyMore(uint skillId, double cells)
    {
        if (skillId == 0) return 1;
        var m = GemModifiers(skillId);
        return m.AccuracyMore * (cells <= CloseAccuracyCells ? m.CloseAccuracyMore : 1);
    }

    private static readonly double CloseAccuracyCells = AreaCells(20);

    // A local stat of the main hand (its own mods), and of the off hand.
    private int MainHandLocal(string id) => WeaponLocal(Poe2Equipment.MainRow(_weaponSet), id);
    private int OffHandLocal(string id) => WeaponLocal(Poe2Equipment.OffRow(_weaponSet), id);

    private int WeaponLocal(byte row, string id)
    {
        if (Equipment[row].Items.FirstOrDefault() is not { } worn || UnmetRows().Contains(row)
            || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) return 0;
        return LocalStats(worn.Item, type).GetValueOrDefault(id);
    }

    // The sums of an item's stats, kept as long as the item: a changed item is another record. One hit asks for a dozen of them.
    private Dictionary<string, int> LocalStats(Item item, Poe2Items.ItemType type)
    {
        if (!ReferenceEquals(_localStatsOf, Poe2Uniques.Current)) (_localStatsOf, _localStats) = (Poe2Uniques.Current, new());
        if (_localStats.TryGetValue(item, out var kept)) return kept;
        var sums = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, value) in Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash)) sums[id] = sums.GetValueOrDefault(id) + value;
        _localStats.Add(item, sums);
        return sums;
    }

    private Poe2Uniques? _localStatsOf;
    private System.Runtime.CompilerServices.ConditionalWeakTable<Item, Dictionary<string, int>> _localStats = new();   // by reference

    /// <summary>The player's attack critical chance (percent) with a skill's supports.</summary>
    public double PlayerAttackCriticalChance(uint skillId, double now, int targetIncrease = 0, bool offHand = false, int excessHitChance = 0)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            var m = skillId == 0 ? null : GemModifiers(skillId);
            double more = (m?.CriticalChanceMore ?? 1) * (m is null ? 1 : ChargedCritical(skillId));
            // Resolute Technique: "Never deal Critical Hits"; a support that says so.
            if (m?.CannotCrit == true || Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(s, Poe2PassiveStats.ResoluteTechnique)) return 0;
            if (S(s, "always_crit") > 0) return 100;     // the Diamond Shrine
            // The client's main_hand_critical_strike_chance (0x1422eeca0, permyriad), with the supports' more after it.
            if (OffenceCalc)
                return Math.Clamp(WithSupportCriticals(AttackOffence(skillId, now, offHand), m, targetIncrease + CriticalOfRage(m), excessBase: excessHitChance * BagStat(ExcessHitCritical))["main_hand_critical_strike_chance"] / 100.0 * more, 0, 100);
            int weapon = MainHand?.Weapon?.Critical ?? Poe2CombatRules.UnarmedCriticalChance;
            return Poe2CombatRules.CriticalChance(weapon, 0,
                S(s, "critical_strike_chance_+%") + S(s, "attack_critical_strike_chance_+%") + (m?.CriticalChanceIncrease ?? 0) + targetIncrease,
                more);
        }
    }

    // The Amazon's Critical Strike: "Chance to Hit with Attacks can exceed 100%", "Gain additional Critical Hit Chance equal
    // to excess chance to Hit with Attacks". The client's 0x142744a90: hundredths of a percent for each percent over 100, unscaled, so
    // part of the base that the increases raise.
    private const string ExcessHitCritical = "gain_additional_crit_chance_from_%_chance_to_hit_over_100";

    // The supports' increased chance and their critical damage bonus (Supercritical) are inputs of the player's own sums, and so
    // is what the target's state gives (`vsChance`, `vsBonus`).
    private static Poe2OffenceStats WithSupportCriticals(Poe2OffenceStats table, SkillModifiers? m, int vsChance = 0, int vsBonus = 0, int excessBase = 0)
    {
        int chance = (m?.CriticalChanceIncrease ?? 0) + vsChance, bonus = (m?.Stats.GetValueOrDefault("base_critical_strike_multiplier_+") ?? 0) + vsBonus;
        return table.WithCriticals(chance, bonus, excessBase, m?.Stat(SkillModifiers.PinpointBonus) ?? 0, m?.Stat(SkillModifiers.OverextendBonus) ?? 0);
    }

    // The player's offence for a hit of an attack skill: what it is (a projectile, melee) counts for its critical hits too, its own
    // stats, and the base chance of the weapon values it brings itself (a shield skill, a concoction), as for its damage.
    private Poe2OffenceStats AttackOffence(uint skillId, double now, bool offHand = false, bool draw = true)
    {
        if (offHand && skillId == 0) return _offences.Of(OfOffHand(OffenceBag(null, null, now), null));
        var used = skillId == 0 ? null : GemAttackOf(skillId) ?? SocketedAttackOf(skillId);
        // A crossbow's bolt is a skill of its own: its kind and its values, not those of the skill that loads it.
        if (used?.Combat?.Shot is { } shot && BoltOf(skillId, shot) is { } bolt)
            used = (bolt.Gem, InstanceGemsPoe2.Supported(bolt.Combat, GemModifiers(skillId)), used.Value.Supports);
        if (_hitByTrap is { } blast && blast.SkillId == skillId) used = (blast.Gem, blast.Combat, used?.Supports ?? []);
        if (skillId == 0 || (used?.Gem ?? WeaponAttackGem ?? (skillId == Poe2StartingSkills.PunchId ? PunchGem : null))?.Effect is not { } effect) return PlayerOffenceLocked(null, now);
        var t = OffenceBag(null, null, now, draw);
        if (offHand) t = OfOffHand(t, null);
        if (Ambushes(skillId)) t[AmbushingFlag] = 1;
        // AttackOffence resolves the throwing gem's id even for the trap's triggered hit.
        if (TrapsPoe2.Throws(effect.Id)) t["skill_is_triggered_by_trap"] = 1;
        var level = used?.Combat?.Sets?.FirstOrDefault(s => s.Set == 0);
        foreach (var (id, v) in (effect.Sets is [var own, ..] ? own.Stats : new Dictionary<string, int>()).Concat(level?.Stats ?? new Dictionary<string, int>()))
            t[id] = t.GetValueOrDefault(id) + v;
        if (level is { Weapon.Count: > 0 } or { Critical: > 0 }) (t["has_main_hand_weapon_stats"], t["main_hand_weapon_critical_strike_chance"]) = (1, level.Critical);
        Poe2SkillFlags.Apply(t, effect.Types, effect.Sets is [var main, ..] ? main.Flags : [], offHand ? OffHandWeapon?.Wieldable ?? 0 : MainHandClass);
        if (_hitByBallista) t[Ballistified] = t["skill_used_by_totem"] = 1;
        if (level is not { Weapon.Count: > 0 } && !offHand) AddUnarmed(t);
        if (GemAttackOf(skillId)?.Gem is { } gem && HollowPalmPoe2.Fits(gem) && PalmCritical() is not 0 and var palm)
            t["attack_additional_critical_strike_chance_permyriad"] = t.GetValueOrDefault("attack_additional_critical_strike_chance_permyriad") + palm;
        return _offences.Of(t);
    }

    private readonly SharedOffencePoe2 _offences = new();
    private readonly SharedOffencePoe2 _thornsOffences = new();    // of their own, so that they push out none of the skills'
    internal SharedOffencePoe2 Offences => _offences;

    /// <summary>The player's attack critical damage bonus (percent).</summary>
    public int PlayerAttackCriticalBonus(double now, uint skillId = 0, int vsTarget = 0, bool offHand = false)
    {
        lock (_lock)
        {
            // The client's main_hand_critical_hit_damage_bonus (0x1422fa580): (100 + local) × (1 + the bonus +%) × more.
            if (OffenceCalc) return WithSupportCriticals(AttackOffence(skillId, now, offHand), skillId == 0 ? null : GemModifiers(skillId), vsBonus: vsTarget)["main_hand_critical_hit_damage_bonus"];
            var s = CombatStatsLocked(now);
            return Poe2CombatRules.PlayerCriticalBonus + S(s, "base_critical_strike_multiplier_+") + S(s, "attack_critical_strike_multiplier_+") + vsTarget
                + (offHand ? OffHandLocal("local_critical_strike_multiplier_+") : MainHandLocal("local_critical_strike_multiplier_+"));
        }
    }

    /// <summary>The critical chance (percent) and damage bonus (percent) of a spell part's hit: the spell's own chance with the
    /// player's and the supports' increases (the client's spell_critical_strike_chance and spell_critical_hit_damage_bonus).</summary>
    private static (double Chance, int Bonus) SpellCritical(Poe2OffenceStats stats, SkillModifiers m, int targetIncrease = 0)
    {
        if (m.CannotCrit || Poe2PassiveStats.Enabled && stats.Base(Poe2PassiveStats.ResoluteTechnique) != 0) return (0, 0);
        stats = WithSupportCriticals(stats, m, targetIncrease);
        return (Math.Clamp(stats["spell_critical_strike_chance"] / 100.0 * m.CriticalChanceMore, 0, 100), stats["spell_critical_hit_damage_bonus"]);
    }

    // The monsters whose next damage is a critical hit's of the player: rolled, and not dealt yet.
    private readonly HashSet<int> _criticalOn = [];

    /// <summary>Whether the last spell hit was a critical one.</summary>
    public bool LastSpellCritical { get; private set; }

    // "Never deal Critical Hits": Resolute Technique, and the supports that say so.
    private bool NeverCritical(SkillModifiers? m) => m?.CannotCrit == true || Keystone(Poe2PassiveStats.ResoluteTechnique);

    // Blindside belongs to the hit, not the skill sheet: the same use can hit both blinded and unblinded enemies.
    private (double Chance, double Bonus) BlindsideOn(SkillModifiers? m, int i, double now) =>
        m is not null && (m.BlindsideChanceMore != 1 || m.BlindsideBonusMore != 1) && MonsterBlinded(i, now)
            ? (m.BlindsideChanceMore, m.BlindsideBonusMore) : (1, 1);

    // Leverage adds to increased critical chance, before more multipliers, on immobilised targets only.
    private int LeverageOn(SkillModifiers? mods, int i, double now) =>
        mods is { CriticalVsImmobilised: not 0 } && MonsterImmobilised(i, now) ? mods.CriticalVsImmobilised : 0;

    // Rolls whether a spell's hit is a critical one: what its damage is multiplied by. Each hit rolls its own.
    private double SpellCriticalFactor(SkillCastPoe2 cast, Poe2OffenceStats stats, int i, double now, bool projectile = false)
    {
        LastSpellCritical = false;
        _criticalOn.Remove(i);
        ProwessSpellHit(now);
        if (!CombatRules) return 1;
        var mods = ModifiersOf(cast);
        if (NeverCritical(mods) || cast.Effect?.FlagsOf(0).Contains("global_cannot_crit") == true) return 1;
        var blindside = BlindsideOn(mods, i, now);
        stats = WithSupportCriticals(stats, null, vsBonus: TargetCriticalBonus(i, projectile, now));
        var critical = SpellCritical(stats, mods, PinCriticalIncrease(i, now) + TargetCriticalIncrease(i, now) + LeverageOn(mods, i, now) + CriticalOfRage(mods) + (projectile ? PiercedCritical(now) : 0));
        critical.Bonus = (int)Math.Round(critical.Bonus * blindside.Bonus, MidpointRounding.AwayFromZero);
        // Potential's charge multiplies it; Critical Weakness on the monster is added to the result, to a chance of 0 too.
        double chance = S(PassiveStatBag(), "always_crit") > 0 ? 100 : Math.Min(100, critical.Chance * ChargedCritical(cast.SkillId) * blindside.Chance + MonsterCriticalWeakness(i, now));
        if (chance <= 0) return 1;
        (LastSpellCritical, double kept) = Inevitably(CombatRandom.NextDouble() * 100 < chance, chance);
        measure?.Emit("spell_critical", now, PlayerId, MonsterId(i), new { Chance = chance, critical.Bonus, critical = LastSpellCritical }, cast.SkillId);
        if (LastSpellCritical && _hitBy is null)
        {
            NoteCritical(now);
            _spellCriticals.Add(now);
            _criticalOn.Add(i);
            SurgeOnCritical(now);
        }
        if (LastSpellCritical) ActivateSnipersMark(i, now);
        if (LastSpellCritical && _hitBy is null) ManaRemnantOnCritical(i, now);   // as an attack's, before the hit's own ailments
        if (LastSpellCritical && _hitBy is null) Schedule(now, t => BlazingCritical(cast.SkillId, t));
        return LastSpellCritical ? Poe2CombatRules.CriticalMultiplier(CriticalBonusOn(i, critical.Bonus) * kept) : 1;
    }

    // What a player attack that landed rolled: its damage after a critical hit and before any mitigation.
    // `Critical`: whether it is a critical hit, whichever roll made it one (the first, a second one or the Oracle's).
    private readonly record struct AttackRoll(int Damage, double CriticalChance, double? CriticalRoll, bool Critical = false);

    // The attack that rolls is a ballista's: the player's critical chance and damage have what his ballistas' have.
    private bool _hitByBallista;
    private AttackUse? _hitByTrap;      // what a trap set off, which is a skill of its own with the id of the one that threw it

    // accuracy_range_penalty_+% of the set that hits (Sunder's quality), in the one sum with the player's (0x1422bfcd0).
    private int _hitRangePenalty;

    // A player attack's roll of `damage` on the i-th monster from `from`: null when it misses.
    private AttackRoll? PlayerAttackRoll(int i, uint skillId, (int X, int Y) from, double now, int damage, bool offHand = false, bool ofWeapon = false, bool always = false)
    {
        (LastAttackMissed, LastAttackCritical) = (false, false);
        _criticalOn.Remove(i);
        int evasion = PinOf(i, now) is null ? MonsterEvasion(i, now) : 0;     // a pinned one cannot evade
        int excess = 0;
        if (!always && (evasion > 0 || OffenceCalc && BagStat(ExcessHitCritical) != 0))
        {
            var to = MonsterCell(i, now);
            bool near = _hitBy is null && StrikingHandLocal("local_weapon_accuracy_is_unaffected_by_distance") != 0;   // 0x142729860
            double units = near ? 0 : Distance(from, to) * UnitsPerCell;
            var supports = skillId == 0 ? null : GemModifiers(skillId);
            double accuracy, more = SupportAccuracyMore(skillId, Distance(Walk.Cell(now), to));
            int hitChance;
            if (OffenceCalc)
            {
                // The client's in-game accuracy (0x141e7c4c0): the falloff over the squared grid distance, then the
                // chance against a monster (0x1426fe180).
                var stats = offHand ? AttackOffence(0, now, offHand) : PlayerOffence(null, now);
                long dx = near ? 0 : to.X - from.X, dy = near ? 0 : to.Y - from.Y;
                accuracy = Poe2OffenceCalc.AccuracyAtDistance((int)Math.Round(stats["main_hand_accuracy_rating"] * more, MidpointRounding.AwayFromZero),
                    AccuracyFalloff(_hitRangePenalty == 0 ? stats["virtual_accuracy_rating_+%_final_at_max_distance_scaled"]
                        : Poe2OffenceCalc.DistanceScaled(stats["accuracy_rating_+%_final_at_max_distance_scaled"], stats["accuracy_range_penalty_+%"] + _hitRangePenalty, stats["distance_scaled_accuracy_rating_penalty_+%"])), dx * dx + dy * dy);
                hitChance = ChancePercent(Poe2OffenceCalc.HitChance((int)accuracy, evasion));
                excess = Math.Max(0, (int)MathF.Round(Poe2OffenceCalc.HitChance((int)accuracy, evasion, uncapped: true) * 100, MidpointRounding.AwayFromZero) - 100);
            }
            else
            {
                accuracy = Poe2CombatRules.AccuracyAtDistance(PlayerAccuracy(now) * more, AccuracyFalloff(1) == 0 ? 0 : units);
                hitChance = Poe2CombatRules.HitChance(accuracy, evasion);
            }
            if (CannotEvadeAiling(i, now)) hitChance = 100;
            // "Supported Skills Always Hit Enemies on full Life", and an item's "Enemies which are on Full Life cannot Evade your Hits".
            if (AtFullLife(i) && (supports?.Stat("cannot_miss_against_full_life_enemies") is > 0
                || Poe2PassiveStats.Enabled && S(PassiveStatBag(), "cannot_miss_against_full_life_enemies") != 0)) hitChance = 100;
            if (S(PassiveStatBag(), "hits_cannot_be_evaded_vs_heavy_stunned_enemies") != 0 && MonsterHeavyStunned(i, now)) hitChance = 100;
            if (ofWeapon && StrikingHandLocal("local_always_hit") != 0 || always) hitChance = 100;
            var entropy = _monsterEvasion.TryGetValue(i, out var e) ? e : _monsterEvasion[i] = new EvasionEntropy();
            if (evasion > 0 && !entropy.Hits(hitChance, now, CombatRandom))
            {
                measure?.Emit("avoid", now, PlayerId, MonsterId(i), new { outcome = "miss", accuracy, evasion, units }, skillId);
                LastAttackMissed = true;
                return null;
            }
        }
        var by = skillId == 0 ? null : GemModifiers(skillId);
        double chance = PlayerAttackCriticalChance(skillId, now, PinCriticalIncrease(i, now) + AimedShot() + TargetCriticalIncrease(i, now)
            + LeverageOn(by, i, now) + PiercedCritical(now) + FinalStrikeCritical(now), offHand, excess);
        var blindside = BlindsideOn(by, i, now);
        // On top of the total, so an attack without a chance of its own gets it too, one that can never be critical does not.
        if (!NeverCritical(by)) chance = Math.Min(100, chance * blindside.Chance + MonsterCriticalWeakness(i, now));
        // Garukhan's Resolve: a most of its own, and the second roll below.
        if (by?.Stat("maximum_critical_strike_chance_is_%_from_support_garukhans_resolve") is > 0 and var most) chance = Math.Min(chance, most);
        // "Always deals Critical Hits against Heavy Stunned Enemies" of the weapon.
        if (_hitBy is null && StrikingHandLocal("local_always_crit_heavy_stunned_enemies") != 0 && MonsterHeavyStunned(i, now) && !NeverCritical(by)) chance = 100;
        if ((FerocityCrits(skillId, now) || AlwaysCriticalByShrine || (_hitChords & Chords.Critical) != 0) && !NeverCritical(GemModifiers(skillId))) chance = 100;
        double? critRoll = chance > 0 ? CombatRandom.NextDouble() * 100 : null;
        critRoll = LuckyCritical(critRoll, i, now);
        if (critRoll is { } once && _hitArrow == Arrows.Diamond && CriticalRerolls) critRoll = Math.Min(once, CombatRandom.NextDouble() * 100);
        var (inevitable, bonusKept) = InevitableAttackCritical(critRoll, chance);
        critRoll = inevitable;
        // KeywordPopups ForksCrit ("Bifurcates Critical Hits"): a second roll; either makes it critical, with both the bonus applies twice.
        // Of the weapon, or Garukhan's Resolve: one second roll, whichever gives it.
        int succeeded = critRoll < chance ? 1 : 0;
        if (critRoll is not null && (ofWeapon && StrikingHandLocal("local_weapon_roll_crits_twice") != 0 || by?.Stat("attacks_roll_crits_twice") is > 0) && CriticalRerolls && CombatRandom.NextDouble() * 100 < chance) succeeded++;
        var (critical, kept) = Inevitably(succeeded > 0, chance);     // the Oracle's, of every hit
        if (critical && succeeded == 0) succeeded = 1;
        if (critical)
        {
            LastAttackCritical = true;
            NoteCritical(now);
            _criticalOn.Add(i);
            if (_hitBy is null) { SurgeOnCritical(now); NoteAttackCritical(now); }
            bool projectile = _hitFlown is not null || (IsAmmunition(skillId) ? HittingGem(skillId) : GemAttackOf(skillId)?.Gem ?? WeaponAttackGem) is { } g && !IsMelee(g) && g.Effect.Is("Projectile");
            int vsTarget = (_hitArrow == Arrows.Diamond ? ArrowCriticalBonus : 0) + TargetCriticalBonus(i, projectile, now);
            int bonus = (int)Math.Round(bonusKept * blindside.Bonus * PlayerAttackCriticalBonus(now, skillId, vsTarget, offHand), MidpointRounding.AwayFromZero);
            damage = (int)Math.Round(damage * Poe2CombatRules.CriticalMultiplier(CriticalBonusOn(i, succeeded * bonus) * kept), MidpointRounding.AwayFromZero);
            ActivateSnipersMark(i, now);
        }
        return new(damage, chance, critRoll, critical);
    }

    // What the i-th monster takes of each part of a landed player attack: the physical part less its armour, each other
    // part less that type's resistance (with the curses and the player's penetration). DamageMonster takes the sum as mitigated.
    private DamagePoe2 MitigateAttack(int i, uint skillId, AttackRoll roll, DamagePoe2 parts, double now, bool weapon = false, Func<string, int>? own = null, bool ignoresArmour = false)
    {
        parts = AsGilded(i, parts, now);
        double physical = PhysicalHitTaken(i, parts.Physical, now, ignoresArmour);
        // The attack's own outcome: a second roll can have made it critical, and what brings a roll of its own (an explosion, a burst) is
        // not critical because the attack before it was.
        _criticalHit = roll.Critical;
        measure?.Emit("attack_defence", now, PlayerId, MonsterId(i), new { armour = ArmourAgainstHits(i, now), evasion = MonsterEvasion(i, now),
            critical = roll.Critical, chance_percent = roll.CriticalChance, roll_percent = roll.CriticalRoll,
            afterCritical = roll.Damage, afterArmour = WholeHit(parts.Total - parts.Physical + physical), parts }, skillId);
        // Invoker's Sunder my Enemies..., and what this type alone takes more of (Imploding Impacts, One with Winter).
        _ignoresPositiveResistance = roll.Critical && CriticalsIgnoreResistance(now);
        try
        {
            return DamagePoe2.From(t => t == DamageType.Physical ? physical
                : parts[t] <= 0 ? 0 : parts[t] * ElementTakenFactor(i, SpellType(t), now) * RulesTaken(i, SpellType(t), now, byPlayer: true, skillId, weapon, own?.Invoke(PenetrationStat(SpellType(t))) ?? 0) * TypeTakenMore(i, SpellType(t), now));
        }
        finally { _ignoresPositiveResistance = _criticalHit = false; }
    }

    // The penetration a skill has of its own.
    private static string PenetrationStat(Poe2DamageType t) => $"base_reduce_enemy_{t.ToString().ToLowerInvariant()}_resistance_%";

    // What the i-th monster takes of the physical part of one of the player's hits, an attack's or a spell's: less its armour, and
    // with the armour fully broken its part of the "increased damage taken". DamageMonster multiplies the whole hit by that sum:
    // here only what the physical part has more.
    private double PhysicalHitTaken(int i, double physical, double now, bool ignoresArmour = false) => physical <= 0 ? 0
        : physical * ((MonsterDamageTaken(i, now, physicalHit: true) + HinderedTaken(i, Poe2DamageType.Physical, now) / 100.0) / MonsterDamageTaken(i, now))
            * (1 - (ignoresArmour || _ignoresArmour || MonsterPinned(i, now) && S(PassiveStatBag(), "hits_ignore_enemy_monster_physical_damage_reduction_against_pinned_enemies") != 0 ? 0 : 1)
                * Poe2CombatRules.ArmourReduction(ArmourAgainstHits(i, now), physical, Poe2CombatRules.MonsterMaxPhysicalReduction)
                + (MonsterCrushed(i, now) ? CrushedPercent / 100.0 : 0));   // also below 0; and where the hit ignores the armour (inferred)

    // Imploding Impacts, "Fully Broken Armour you inflict increases all Damage Taken from Hits instead": what the other parts than the
    // physical have more, as in PhysicalHitTaken: the armour's part joins the one sum of the "increased damage taken".
    // One with Winter's coin: "Enemies take {0}% increased Cold Damage for each time you have Consumed Freeze from them in the past 8
    // seconds", in the same sum.
    // The armour's part counts once, whatever says that it counts for the type. From data: broken_armour_debuff has one amount and a flag
    // for each of fire, cold, lightning and all; so two sources of the same flag (Brittle Armour and Storm's Rebuke on cold) are one.
    // Inferred: "all" beside a type's own flag is one too. `byPlayer`: ElementTakenFactor has taken the player's nodes.
    // The factor stands beside ElementTakenFactor's: the two together are the one sum. Without the rules a spell's hit has only
    // Brittle Armour's part and what Hayoxi's rift makes of it for lightning. A sundered armour's part is its own debuff's: added, for the types the stats' names give it.
    private double TypeTakenMore(int i, Poe2DamageType type, double now, bool byPlayer = true)
    {
        double brittle = type == Poe2DamageType.Cold ? BrokenArmourColdTaken(i, now) : type == Poe2DamageType.Lightning ? BrokenArmourLightningTaken(i, now) : 0;
        if (!CombatRules) return brittle == 0 ? 1 : AlsoTaken(i, now, brittle);
        bool all = BagStat("fully_broken_armour_and_sundered_armour_you_inflict_applies_to_all_damage") != 0, node = byPlayer && NodeBrokenArmour(type);
        double percent = (node ? 0 : all && MonsterArmourFullyBroken(i, now) ? BrokenArmourTaken() : brittle)
            + (all || node ? SunderedTaken(i, now) : 0)
            + (type == Poe2DamageType.Cold && BagStat("enemy_cold_damage_taken_+%_per_freeze_consumed_in_past_8_seconds") is not 0 and var each ? each * FreezesConsumedFrom(i, now) : 0);
        return percent == 0 ? 1 : 1 + percent / 100.0 / (MonsterDamageTaken(i, now) + ElementTakenPercent(i, type, now, byPlayer) / 100.0);
    }

    // "Hits have {0}% chance to ignore Enemy Monster Physical Damage Reduction", rolled for each of the player's hits.
    private bool IgnoresReduction() => _hitBy is null && BagStat("hits_ignore_enemy_monster_physical_damage_reduction_%_chance") is > 0 and var chance
        && CombatRandom.NextDouble() * 100 < chance;

    // The whole points of a hit's damage: a hit that deals any deals at least 1.
    private static int WholeHit(double damage) => damage <= 0 ? 0 : Math.Max(1, (int)Math.Round(damage, MidpointRounding.AwayFromZero));

    /// <summary>The player's penetration of a damage type (base_reduce_enemy_*_resistance_%, and the elemental one for
    /// fire, cold and lightning), with what the supports of the hit's skill add (virtual_penetrate_elemental_resistances_%,
    /// 1.0's 0x142748390).</summary>
    public int PlayerPenetration(Poe2DamageType type, double now, uint skillId = 0)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            int elemental = S(s, "reduce_enemy_elemental_resistance_%") + S(s, "base_penetrate_elemental_resistances_%")
                + (skillId == 0 ? 0 : GemModifiers(skillId).Stat("base_penetrate_elemental_resistances_%"))
                + (Shapeshifted ? S(s, "penetrate_elemental_resistance_%_while_shapeshifted") : 0);
            if (skillId != 0 && S(s, "spells_penetrates_elemental_resist_%_while_on_low_ward") is not 0 and var onLowWard
                && PlayerStateLocked("on_low_ward", now) != 0 && GemOf(skillId)?.Gem.Effect.Is("Spell") == true) elemental += onLowWard;
            return type switch
            {
                Poe2DamageType.Fire => S(s, "base_reduce_enemy_fire_resistance_%") + elemental,
                Poe2DamageType.Cold => S(s, "base_reduce_enemy_cold_resistance_%") + elemental,
                Poe2DamageType.Lightning => S(s, "base_reduce_enemy_lightning_resistance_%") + elemental
                    + (S(s, "lightning_penetration_%_while_on_low_mana") is var low and not 0 && PlayerOnLowMana ? low : 0),
                Poe2DamageType.Chaos => S(s, "base_reduce_enemy_chaos_resistance_%"),
                _ => 0,
            };
        }
    }

    // MonsterTakenMore under the rules, for a hit known by its elements only: the mean of RulesTaken over its types.
    private double RulesTakenMore(int i, Poe2SkillKinds.Element elements, double now, bool byPlayer, uint skillId = 0) =>
        Poe2MonsterModEffects.Types(elements).Average(t => RulesTaken(i, t, now, byPlayer, skillId)
            * (t == Poe2DamageType.Physical ? AlsoTaken(i, now, MonsterPhysicalTaken(i, now) + HinderedTaken(i, t, now)) : ElementTakenFactor(i, t, now, byPlayer)));

    // "Enemies in your Storms have {0:+d}% to all Elemental Resistances": once, however many storms it stands in (the text
    // names no "per").
    private int StormResistance(int i, double now) =>
        S(CombatStatsLocked(now), "enemies_in_your_storms_have_resist_all_elements_%") is var v and not 0
            && StormsAt(MonsterCell(i, now), MonsterBody(i).TargetingSize, now) > 0 ? v : 0;

    // "Enemies Hindered by you take {0}% increased Chaos (Elemental, Physical) Damage". No calculator reads them: that they join the one
    // sum of the increased damage taken is from their "increased", as for the others in MonsterDamageTaken.
    private int HinderedTaken(int i, Poe2DamageType t, double now) => PermanentFire(i, t) + HinderedOnly(i, t, now);

    private int HinderedOnly(int i, Poe2DamageType t, double now) => !Poe2PassiveStats.Enabled || now >= _hinderedUntil.GetValueOrDefault(i) ? 0
        : S(CombatStatsLocked(now), t switch
        {
            Poe2DamageType.Chaos => "hinder_enemy_chaos_damage_taken_+%",
            Poe2DamageType.Physical => "hinder_enemy_physical_damage_taken_+%",
            _ => "hinder_enemy_elemental_damage_taken_+%",
        });

    // The factor the i-th monster's resistance leaves of damage of one type: its resistance with its curses and exposures, capped after them
    // (MonsterResistance), then the player's penetration (for a minion's hit only `own`, that of its skill).
    // `weapon`: the hit is an attack with the main hand, whose own penetration counts too (one sum).
    private double RulesTaken(int i, Poe2DamageType t, double now, bool byPlayer, uint skillId = 0, bool weapon = false, int own = 0)
    {
        // "Enemies in your Presence Resist Elemental Damage based on their Lowest Resistance": of the three elements', as they are now.
        // "Enemies Frozen by you have {0}% to Cold Resistance": a value below 0.
        int Has(Poe2DamageType type) => MonsterResistance(i, type, now,
            byPlayer && type == Poe2DamageType.Cold && IsMonsterFrozen(i, now) ? S(CombatStatsLocked(now), "freeze_applies_cold_resistance_+") : 0);
        int resistance = t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning && Poe2PassiveStats.Enabled
            && S(PassiveStatBag(), "enemies_in_presence_elemental_damage_resisted_by_lowest_elemental_resistance") != 0 && MonsterInPresence(i, now)
            ? Math.Min(Has(Poe2DamageType.Fire), Math.Min(Has(Poe2DamageType.Cold), Has(Poe2DamageType.Lightning))) : Has(t);
        if (byPlayer && resistance > 0 && IgnoresResistance(i, t, now)) resistance = 0;

        if (LightningResistanceAsMine(i, t, now) is { } mine) resistance = mine;

        if (byPlayer && t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning && _hitBy is null && NegatesResistances(i, now)) resistance = -resistance;
        // Invoker's Sunder my Enemies..., "Critical Hits ignore non-negative Enemy Monster Elemental Resistances".
        if (byPlayer && resistance != 0 && t is (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning) && InvertsResistance(skillId)) resistance = -resistance;
        if (_ignoresPositiveResistance && resistance > 0 && t is (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning)) resistance = 0;
        int afterCurse = resistance;
        int penetration = byPlayer ? PlayerPenetration(t, now, skillId) + (weapon ? WeaponPenetration(t) + (t == Poe2DamageType.Cold && FrozenForSkills(i, now) ? StrikingHandLocal("local_cold_penetration_%_vs_frozen_enemies") : 0) + (t is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning ? S(CombatStatsLocked(now), "base_attack_damage_penetrates_elemental_resist_%") : 0) : 0)
            + (_hitOfWeapon ? InfinitePenetration(i, t, now) : 0) + own : own;
        resistance += PresenceResistance(i, t, now);
        if (byPlayer && InvertsResistance(i, t, now)) resistance = -resistance;
        if (byPlayer) resistance = PenetratedBy(t, resistance, penetration);
        else if (own != 0) resistance = Poe2CombatRules.Penetrated(resistance, own);
        if (byPlayer && CriticalIgnoresResistance(t)) resistance = 0;
        // Fire Penetration II ignores the resistance altogether, including a negative one. Never applies to damage over time.
        if (byPlayer && t == Poe2DamageType.Fire && skillId != 0 && GemModifiers(skillId).IgnoreFireResistance) resistance = 0;
        if (t == Poe2DamageType.Chaos && ChaosResistanceGone(i, now) || ElementalResistancesGone(i, t, now)) resistance = 0;
        measure?.Emit("resistance", now, _hitBy?.Id, MonsterId(i), new { type = t.ToString(), curse_lowering = CurseLowering(i, t, now),
            curse_share = MonsterCurseShare(i), afterCurse, penetration, effective = resistance, multiplier = Poe2CombatRules.ResistFactor(resistance) });
        return Poe2CombatRules.ResistFactor(resistance) * (t == Poe2DamageType.Lightning ? JoltTaken(i, now) : t == Poe2DamageType.Chaos ? ParalysedTaken(i, now) : 1);
    }

    // ---- Recovery --------------------------------------------------------------------------------------------------

    private double _lifeRegenFrom = double.NaN, _lifeRegenFraction;

    // Life regeneration since the last tick (whole points), from the stats; PoE2 has no base life regeneration.
    private IEnumerable<byte[]> LifeRegenTick(double now)
    {
        double from = double.IsNaN(_lifeRegenFrom) ? now : _lifeRegenFrom;
        _lifeRegenFrom = now;
        double devoured = DevouredLife(from, now);      // goes by at full life too
        var s = CombatRules ? CombatStatsLocked(now) : null;
        // Zealot's Oath: "Excess Life Recovery from Regeneration is applied to Energy Shield" (so regeneration goes on at
        // full life while the shield is not full); Vaal Pact: "Cannot Recover Life other than from Leech".
        bool zealot = Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(s, Poe2PassiveStats.ZealotsOath) && !Keystone(ScarredFaith);
        bool toShield = Keystone(RegenerationToShield);
        int room = LifeRecoveryCap(RegenerationOverflows);
        bool full = _playerBlood <= 0 && !Keystone(StoredRegeneration) && (toShield ? _playerEnergyShield >= _maximumEnergyShield
            : _playerLife >= room && !(zealot && _playerEnergyShield < _maximumEnergyShield));
        if (!CombatRules || _playerLife <= 0 || full || LifeHeld && !toShield && !Keystone(StoredRegeneration) || !Poe2PassiveStats.LifeRecoveryAllowed(s)) { _lifeRegenFraction = 0; yield break; }
        double perSecond = LifeRegenPerSecond(s!, now, devoured);
        if (perSecond <= 0) yield break;
        foreach (var m in StoreRegeneration(perSecond, now)) yield return m;
        if (S(s!, "life_recovery_from_regeneration_is_not_applied") != 0) yield break;
        _lifeRegenFraction += Math.Max(0, now - from) * perSecond;
        int gain = (int)_lifeRegenFraction;
        if (gain <= 0) yield break;
        _lifeRegenFraction -= gain;
        if (toShield)
        {
            foreach (var m in RecoverShield(gain, now)) yield return m;
            yield break;
        }
        int before = _playerLife;
        FillLife(gain, room);
        int excess = gain - (_playerLife - before);
        ExcessRecovery(excess);
        if (_playerLife != before)
        {
            measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "regeneration", before, after = _playerLife, maximum = _maximumLife, gain });
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        }
        if (zealot && excess > 0 && _playerEnergyShield < _maximumEnergyShield)
        {
            _playerEnergyShield = Math.Min(_maximumEnergyShield, _playerEnergyShield + excess);
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        }
    }

    // Life regenerated a second; none while life comes from leech alone. (That life is held is the callers': a keystone can send it elsewhere.)
    private double LifeRegenPerSecond(Dictionary<string, int> s, double now, double devoured = 0) => S(s, "no_life_regeneration") != 0 || !Poe2PassiveStats.LifeRecoveryAllowed(s) ? 0
        : ((_maximumLife * S(s, "life_regeneration_rate_per_minute_%") / 100.0 + S(s, "base_life_regeneration_rate_per_minute") + SpentLifeRegeneration(s, now)) / 60 + devoured)
            * Math.Max(0, 1 + (S(s, "life_regeneration_rate_+%") + S(s, "life_recovery_rate_+%")) / 100.0)
            * Math.Max(0, 1 + S(s, "life_regeneration_rate_+%_final_from_zerips_serape") / 100.0)
            * (SurgeOnLife ? 1 + PassiveStatBag().GetValueOrDefault(ArcaneSurgeRegeneration) / 100.0 : 1);

    // The mana regeneration's factor (mana_regeneration_rate_+%).
    // Mind Over Matter's "50% less Mana Recovery Rate" (Poe2PassiveStats.ManaRecoveryMore) applies with or without the rules.
    private double ManaRegenFactor(double now) =>
        (CombatRules ? Math.Max(0, 1 + (S(CombatStatsLocked(now), "mana_regeneration_rate_+%") + S(CombatStatsLocked(now), "mana_recovery_rate_+%")) / 100.0) : 1)
        * (CombatRules ? 1 + S(CombatStatsLocked(now), "mana_regeneration_rate_+%_final_from_caster_weapon_runic_ward_socketable") / 100.0 : 1)
        * (SurgeOnLife ? 1 : 1 + PassiveStatBag().GetValueOrDefault(ArcaneSurgeRegeneration) / 100.0) * Poe2PassiveStats.ManaRecoveryMore(PassiveStatBag());

    // "Arcane Surge grants more Life Regeneration Rate instead of Mana Regeneration Rate".
    private bool SurgeOnLife => PassiveStatBag().GetValueOrDefault("arcane_surge_mana_regen_modifier_on_you_applies_to_life_regen_instead") != 0;

    // The energy shield's recharge delay and rate factor.
    private double RechargeDelay(double now) => CombatRules
        ? Math.Max(0, Poe2CombatRules.RechargeDelay(S(CombatStatsLocked(now), "energy_shield_delay_-%"))
            // "Your base Energy Shield Recharge Delay is {0} seconds" (0x1427988c0: the "faster" counts on it).
            * (S(CombatStatsLocked(now), "energy_shield_recharge_delay_override_ms") is > 0 and var ms ? ms / 1000.0 / Poe2CombatRules.EnergyShieldRechargeDelaySeconds : 1)
            - S(CombatStatsLocked(now), "energy_shield_recharge_starts_X_ms_sooner") / 1000.0
            + (S(CombatStatsLocked(now), "energy_shield_recharge_delay_+_ms_if_all_equipped_armour_items_grant_energy_shield") is var added and not 0 && AllArmourGrants(evasion: false) ? added / 1000.0 : 0))
        : Poe2CombatRules.EnergyShieldRechargeDelaySeconds;

    // One sum of the recharge's increases and the recovery rate's (0x142656f70, run: 50 and 50 are twice the rate); a life that recharges
    // has the life's recovery rate in it (0x1426520b0).
    private double RechargeFactor(double now) => RechargeWith("energy_shield_recovery_rate_+%", now);
    private double LifeRechargeFactor(double now) => RechargeWith("life_recovery_rate_+%", now);

    private double RechargeWith(string recovery, double now) => CombatRules ? Math.Max(0, 1 + (S(CombatStatsLocked(now), "energy_shield_recharge_rate_+%") + S(CombatStatsLocked(now), recovery) + RechargeOfMovement(CombatStatsLocked(now))
        + RechargePerWard(CombatStatsLocked(now)) + RecoveryDebuffed(now)) / 100.0) * LowShieldRecharge(now) : 1;

    // energy_shield_recovery_rate_+% (0x14264d7e0) on what is recovered but by the recharge, which has it in its own sum.
    private double ShieldRecoveryRate(double now) => CombatRules ? Math.Max(0, 1 + S(CombatStatsLocked(now), "energy_shield_recovery_rate_+%") / 100.0) : 1;

    // Leech instances: the pool, what each gives a second and how long it still lasts.
    private sealed class LeechInstance
    {
        public required byte Pool;
        public double PerSecond, SecondsLeft;
        public bool Stays;
        /// <summary>When its hit landed, which may be between two frames (<see cref="DueTick"/>).</summary>
        public double Start;
        public CombatMeasurementPoe2.Link? Trace;
    }

    private readonly List<LeechInstance> _leech = [];
    private double _leechFrom = double.NaN;

    /// <summary>The leech the player has still to receive, by pool (life, mana).</summary>
    public (double Life, double Mana) LeechLeft
    {
        get
        {
            lock (_lock) return (Of(InstanceCombatPoe2.LifePool), Of(InstanceCombatPoe2.ManaPool));

            // The largest first; a smaller one gives only in the time it outlasts those.
            double Of(byte pool)
            {
                double sum = 0, until = 0;
                foreach (var l in _leech.Where(l => l.Pool == pool).OrderByDescending(l => l.PerSecond))
                {
                    sum += Math.Max(0, l.SecondsLeft - until) * l.PerSecond;
                    until = Math.Max(until, l.SecondsLeft);
                }
                return sum;
            }
        }
    }

    private readonly Dictionary<byte, double> _instantLeech = [];   // by pool, until the next tick

    // A hit's leech: at once without the rules, else an instance recovering over time.
    // `stays`: a full pool does not end it (Life Leech III). `rateIncrease`: the skill's own increase of its rate.
    private IEnumerable<byte[]> Leech(byte pool, double amount, bool stays = false, int rateIncrease = 0)
    {
        if (amount <= 0) return [];
        // The leech's amount: base_life_leech_amount_+% / base_mana_leech_amount_+%, Vaal Pact's 50 % more.
        var (more, rate) = Poe2PassiveStats.Leech(CombatStatsLocked(observationTime), pool == InstanceCombatPoe2.LifePool, rateIncrease);
        amount *= more;
        pool = LeechedPool(pool);   // "Life Leech is Converted to Energy Shield Leech"
        if (!CombatRules) return RecoverPlayer(pool, amount);
        // Its time: one second, by the rate (base_life_leech_rate_+%, Vaal Pact's "Leech Life 67% less quickly").
        double seconds = Poe2CombatRules.LeechSeconds / Math.Max(0.01, rate);
        // "{0}% of Leech is Instant": that part comes with the next tick, beside the one instance that recovers.
        if (Poe2PassiveStats.Enabled && Math.Min(100, S(PassiveStatBag(), "leech_%_is_instant")) is > 0 and var instant)
        {
            _instantLeech[pool] = _instantLeech.GetValueOrDefault(pool) + amount * instant / 100;
            if (instant == 100) return [];
            amount -= amount * instant / 100;
        }
        if (pool == InstanceCombatPoe2.LifePool && Poe2PassiveStats.Has(PassiveStatBag(), "life_leeched_from_hits_also_leeches_same_amount_to_companions"))
            _companionRecoveries.Add(new() { PerSecond = amount / seconds, SecondsLeft = seconds });
        _leech.Add(new LeechInstance { Pool = pool, Stays = stays, PerSecond = amount / seconds, SecondsLeft = seconds, Start = observationTime,
            Trace = measure?.Emit("leech_start", observationTime, null, PlayerId, new { pool_id = pool, amount }) });
        return [];
    }

    // The leech instances since the last tick: of each pool the largest one recovers, the others' time runs out beside it
    // (KeywordPopups row 402: "Only one instance of Leech for each resource can provide recovery at a time"); a full pool
    // ends its instances.
    private IEnumerable<byte[]> LeechTick(double now)
    {
        double from = double.IsNaN(_leechFrom) ? now : _leechFrom;
        _leechFrom = now;
        if (_leech.Count == 0 && _instantLeech.Count == 0) yield break;
        if (_playerLife <= 0) { _leech.Clear(); _instantLeech.Clear(); yield break; }
        double Since(LeechInstance l) => Math.Max(0, now - Math.Max(from, l.Start));
        double life = _instantLeech.GetValueOrDefault(InstanceCombatPoe2.LifePool), mana = _instantLeech.GetValueOrDefault(InstanceCombatPoe2.ManaPool),
            shield = _instantLeech.GetValueOrDefault(InstanceCombatPoe2.EnergyShieldPool);
        _instantLeech.Clear();
        var stats = CombatStatsLocked(now);
        foreach (var pool in _leech.GroupBy(l => l.Pool))
        {
            // A smaller one gives what it outlasts the larger ones by within the step, so the frames' length does not matter.
            double covered = 0;
            foreach (var l in pool.OrderByDescending(l => l.PerSecond).ThenByDescending(l => l.SecondsLeft))
            {
                // The time from its start (or the last tick) on; the ones before it have given up to `covered`.
                double dt = Since(l), begins = now - dt, ends = begins + Math.Min(dt, l.SecondsLeft);
                double give = l.PerSecond * (covered <= begins ? Math.Min(dt, l.SecondsLeft) : Math.Max(0, ends - covered));
                covered = Math.Max(covered, ends);
                if (give <= 0) continue;
                measure?.Emit("leech_contribution", now, null, PlayerId, new { pool_id = l.Pool, give,
                    remaining = l.PerSecond * Math.Max(0, l.SecondsLeft - dt), dt }, parent: l.Trace);
                if (l.Pool == InstanceCombatPoe2.LifePool) life += give; else if (l.Pool == InstanceCombatPoe2.ManaPool) mana += give; else shield += give;
            }
        }
        foreach (var l in _leech) l.SecondsLeft -= Since(l);
        _leech.RemoveAll(l => l.SecondsLeft <= 1e-9);
        if (shield > 0) foreach (var m in RecoverShield(shield, now)) yield return m;
        life *= LifeRecoveryRate(stats);
        mana *= Poe2PassiveStats.ManaRecoveryRate(stats);
        if (_playerLife >= LifeKept()) life *= Math.Max(0, 1 + S(stats, "weaponmaster_life_leech_+%_final_while_at_or_above_maximum_life") / 100.0);
        if (life > 0 && S(stats, "life_leech_excess_goes_to_energy_shield") != 0 && life - Math.Max(0, LifeKept() - _playerLife) is > 0 and var excess)
            foreach (var m in RecoverShield(Math.Min(life, excess), now)) yield return m;
        StoreBlood(Math.Min(life, Math.Max(0, LifeRoom(LeechOverflows) - _playerLife)), "leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_total_life_recovery_per_minute_from_leech");
        foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life, overflows: LeechOverflows)) yield return m;
        foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
        // After the recovery: the step that fills a pool ends its leech, however long the step was. Vaal Pact: "Life Leech effects are
        // not removed when Unreserved Life is Filled".
        if (_playerLife >= LifeRoom(LeechOverflows) && !LeechStays(stats) && !LeechFillsShield(stats)) _leech.RemoveAll(l => l.Pool == InstanceCombatPoe2.LifePool && !l.Stays);
        if (_playerMana >= _maximumMana) _leech.RemoveAll(l => l.Pool == InstanceCombatPoe2.ManaPool);
        if (_playerEnergyShield >= _maximumEnergyShield) _leech.RemoveAll(l => l.Pool == InstanceCombatPoe2.EnergyShieldPool);
    }

    // The rules' per-frame work: life regeneration and leech.
    private IEnumerable<byte[]> CombatRulesTick(double now) => CombatRules ? [.. UniqueTick(now), .. JewelleryTick(now), .. LifeRegenTick(now), .. WardTick(now), .. DivinityTick(now), .. LeechTick(now), .. RecoupTick(now)] : [.. RecoupTick(now)];
}
