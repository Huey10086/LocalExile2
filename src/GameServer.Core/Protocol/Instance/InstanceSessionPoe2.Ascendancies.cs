using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The rules of ascendancy nodes that are no plain modifier (build 27491293). Each is asked by its stat, so an item with
/// the same stat has it too.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string StoneSkin = "ascendancy_titan_damage_reduction_rating_from_body_armour_+%_final", CrushingBlow = "crushing_blow",
        OnlyNormalBodyArmour = "cannot_use_non_normal_body_armour", Unaffected = "unaffected_by_damaging_ailments";

    // ---- Smith of Kitava ----

    // "Body Armour grants ...": the client's table from each such stat to the plain one (0x142acebcf-0x142acee91), for an
    // item of class 25 (body armour) and rarity 0 (Normal) only. The client reads them for the item's text alone, so the
    // plain stats go to it with their keys.
    private static readonly Dictionary<string, (string Id, uint Key)> BodyArmourGrants = new(StringComparer.Ordinal)
    {
        ["body_armour_grants_x_base_fire_damage_resistance_%"] = ("base_fire_damage_resistance_%", 0x8c),
        ["body_armour_grants_x_base_cold_damage_resistance_%"] = ("base_cold_damage_resistance_%", 0x8e),
        ["body_armour_grants_x_base_lightning_damage_resistance_%"] = ("base_lightning_damage_resistance_%", 0x90),
        ["body_armour_grants_x_strength_+%"] = ("strength_+%", Poe2Build.Stat(0x7d0)),
        ["body_armour_grants_x_maximum_life_+%"] = ("maximum_life_+%", 0x77),
        ["body_armour_grants_x_stun_threshold_+%"] = ("stun_threshold_+%", Poe2Build.Stat(0xced)),
        ["body_armour_grants_x_life_regeneration_rate_per_minute_%"] = ("life_regeneration_rate_per_minute_%", 0x1b9),
        ["body_armour_grants_x_base_maximum_fire_damage_resistance_%"] = ("base_maximum_fire_damage_resistance_%", 0x3af),
        ["body_armour_grants_x_physical_damage_taken_%_as_fire"] = ("physical_damage_taken_%_as_fire", Poe2Build.Stat(0x416)),
        ["body_armour_grants_x_base_self_critical_strike_multiplier_-%"] = ("base_self_critical_strike_multiplier_-%", 0x62),
        ["body_armour_grants_base_armour_applies_to_chaos_damage"] = ("base_armour_applies_to_chaos_damage", Poe2Build.Stat(0x2a88)),
        ["body_armour_grants_unaffected_by_ignite"] = ("unaffected_by_ignite", Poe2Build.Stat(0x1b43)),
        ["body_armour_grants_armour_%_applies_to_fire_cold_lightning_damage"] = ("armour_%_applies_to_fire_cold_lightning_damage", Poe2Build.Stat(0x3c61)),
        ["body_armour_grants_spirit_+%"] = ("spirit_+%", Poe2Build.Stat(0x3dea)),
        ["body_armour_grants_thorns_damage_+%"] = ("thorns_damage_+%", Poe2Build.Stat(0x4d3b)),
        ["body_armour_grants_glory_generation_+%"] = ("glory_generation_+%", Poe2Build.Stat(0x57b4)),
        ["body_armour_grants_unaffected_by_damaging_ailments"] = (Unaffected, Poe2Build.Stat(0x5dbe)),
    };

    private IEnumerable<(string Id, uint Key, int Value)> WithBodyArmourGrants(IEnumerable<(string Id, uint Key, int Value)> nodes)
    {
        bool? normal = null;
        foreach (var m in nodes)
        {
            yield return m;
            if (Poe2PassiveStats.Enabled && BodyArmourGrants.TryGetValue(m.Id, out var plain) && (normal ??= WearsNormalBodyArmour()))
                yield return (plain.Id, plain.Key, m.Value);
        }
    }

    private bool WearsNormalBodyArmour() => Equipment[Poe2Equipment.BodyArmourRow].Items.FirstOrDefault() is { Item.Rarity: ItemRarity.Normal };

    // "Unaffected by Damaging Ailments": they are there and deal nothing.
    private bool UnaffectedBy(string dot, double now) => Poe2PassiveStats.Enabled && CombatStatsLocked(now) is var s
        && (S(s, Unaffected) != 0 && dot is ("ignite" or "bleeding" or "poison") || dot == "ignite" && S(s, "unaffected_by_ignite") != 0 || dot == "bleeding" && S(s, "base_unaffected_by_bleeding") != 0);

    // ---- Titan and Assassin ----

    private int WornBodyArmour() => Equipment[Poe2Equipment.BodyArmourRow].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type
        ? Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Armour : 0;

    // The ascendancies' "more" damage of a hit by what the i-th monster is: "against Heavy Stunned Enemies", "against Rare
    // and Unique enemies".
    private double AscendancyHitMore(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        var s = CombatStatsLocked(now);
        double more = 1;
        if (i < _monsterPoise.Length && _monsterPoise[i].HeavyStunned(now))
            more *= 1 + S(s, "titan_damage_+%_final_against_heavy_stunned_enemies") / 100.0;
        if (_monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique)
            more *= 1 + S(s, "ascendancy_assassin_damage_vs_rare_and_unique_enemies_+%_final") / 100.0;
        return more * ConcentrationMore(i, now) * OpenWeaknessMore(i, s);
    }

    // ---- Knight, Invoker, Assassin, Lich, Blood Mage ----

    // "15% less Damage taken while Surrounded", "... while a single Rare or Unique enemy is in your Presence".
    private double KnightTakenMore(IReadOnlyDictionary<string, int> s, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        double more = 1;
        if (s.GetValueOrDefault("knight_damage_taken_+%_final_while_surrounded") is var near and not 0
            && Surrounded(now)) more *= 1 + near / 100.0;
        if (s.GetValueOrDefault("knight_damage_taken_+%_final_when_there_is_exactly_one_rare_or_unique_enemy_in_your_presence") is var duel and not 0
            && PlayerState("number_of_rare_or_unique_enemies_in_your_presence", now) == 1) more *= 1 + duel / 100.0;
        if (Enraging(now)) more *= 1 - EnragedTakesLess / 100.0;   // Cadigan's Masterwork
        return more;
    }

    // While the damage of a critical hit of the player with "critical_strikes_ignore_positive_elemental_resistances" is mitigated.
    private bool _ignoresPositiveResistance;

    private bool CriticalsIgnoreResistance(double now) => Poe2PassiveStats.Enabled && S(CombatStatsLocked(now), "critical_strikes_ignore_positive_elemental_resistances") != 0;

    // Sunder the Flesh, "Base Critical Hit Chance for Spells is 15%". Inferred: a spell that has none of its own stays without.
    // Its coin, "Maximum base Critical Hit Chance for Spells is 15%": the base alone, before what is added to it (0x142741a20).
    private static int SpellCriticalBase(Dictionary<string, int> stats, int own) =>
        own > 0 && Poe2PassiveStats.Enabled && stats.GetValueOrDefault("base_spell_critical_strike_chance_override_permyriad") is > 0 and var instead ? instead
            : Poe2PassiveStats.Enabled && stats.GetValueOrDefault("base_spell_critical_strike_chance_cap_is_15%") != 0 ? Math.Min(own, 1500) : own;

    // "{0}% increased maximum Energy Shield if you've consumed a Power Charge Recently": the sheet is made anew when it begins and ends.
    private const string ShieldAfterPowerCharge = "energy_shield_+%_if_consumed_power_charge_recently";
    private bool _shieldAfterPowerCharge;

    private IEnumerable<byte[]> ShieldAfterPowerChargeTick(double now)
    {
        bool holds = Poe2PassiveStats.Enabled && ChargesConsumed(ChargeTypePoe2.Power, RecentlySeconds, now) > 0
            && SheetStatBag().GetValueOrDefault(ShieldAfterPowerCharge) != 0;
        if (holds == _shieldAfterPowerCharge) return [];
        _shieldAfterPowerCharge = holds;
        return PassiveStatsMessages();
    }

    // ---- ailments: Stormweaver, Pathfinder ----

    // Overwhelming Toxicity, "Double the number of your Poisons that targets can be affected by at the same time / 50% less
    // Poison Duration".
    private int PoisonLimitFactor(double now) =>
        Poe2PassiveStats.Enabled && S(CombatStatsLocked(now), "double_number_of_poison_you_can_inflict") != 0 ? 2 : 1;

    private double PoisonDurationMore(double now) =>
        Poe2PassiveStats.Enabled ? 1 + S(CombatStatsLocked(now), "pathfinder_poison_duration_+%_final") / 100.0 : 1;

    // ---- curses: Lich, Blood Mage ----

    // An infinite duration as the client is told it: what its millisecond counter still holds.
    private const double EndlessSeconds = 2_000_000;

    // ---- marks: Deadeye ----

    /// <summary>What the player's marks do to their target is multiplied by (mark_effect_+%).</summary>
    private double MarkEffectMore(int i, string mark, double now) =>
        Math.Max(0, 1 + (PassiveStatBag().GetValueOrDefault("mark_effect_+%") + (DebuffsOn(i, now).FirstOrDefault(d => d.EffectId == mark)?.MarkEffect ?? 0)) / 100.0);

    // A mark on the i-th monster was consumed (Bullseye: "Apply 10 Critical Weakness to Enemies when Consuming a Mark on them").
    private IEnumerable<byte[]> OnMarkConsumed(int i, double now) =>
        WeakenToCriticals(i, PassiveStatBag().GetValueOrDefault("apply_X_critical_weakness_on_consuming_mark"), 0, now);

    // ---- worn armour: Amazon, Blood Mage ----

    // Asked from the nodes: the summed stats are made from the worn items this is for.
    private int NodeStat(string stat) => Poe2PassiveStats.Enabled ? PassiveModifiers().Where(m => m.Id == stat).Sum(m => m.Value) : 0;

    // Stalking Panther, "Evasion Rating from Equipped Helmet, Gloves and Boots is doubled / ... Body Armour is halved".
    private int StalkingPanther(byte row, int evasion) => row switch
    {
        _ when evasion == 0 => 0,
        Poe2Equipment.HelmRow or Poe2Equipment.GlovesRow or Poe2Equipment.BootsRow when FromNodes("double_evasion_rating_from_gloves_helmets_boots") => evasion * 2,
        Poe2Equipment.BodyArmourRow when FromNodes("halve_evasion_rating_from_body") => evasion / 2,
        _ => evasion,
    };

    // ---- the damage the player takes ----

    // Phased Form, "4 seconds after being Damaged by an Enemy Hit, take Damage equal to 30% of that Hit's Damage": of what the
    // hit dealt after mitigation, and it is not mitigated again (inferred).
    private int _phasedRemoved;

    private void PhasedForm(int monster, int damage, double now)
    {
        if (monster < 0 || damage <= 0 || !Poe2PassiveStats.Enabled
            || S(CombatStatsLocked(now), "chronomancer_take_%_of_hit_damage_4_seconds_after_being_hit") is not (> 0 and var percent)) return;
        int later = (int)Math.Round(damage * percent / 100.0, MidpointRounding.AwayFromZero);
        int removed = _phasedRemoved;      // Temporal Rift "Removes any upcoming damage delayed by Phased Form on use"
        Schedule(now + 4, t => removed == _phasedRemoved ? GroundDamagePlayer(later, t) : []);
    }

    // Soulless Form, "10% of Damage taken bypasses Energy Shield".
    private int PastShield(int damage) => !Poe2PassiveStats.Enabled || _playerEnergyShield <= 0 ? 0
        : (int)Math.Round(damage * Math.Clamp(S(PassiveStatBag(), "base_all_damage_bypass_energy_shield_%") + _hitPastShield, 0, 100) / 100.0, MidpointRounding.AwayFromZero);

    // The share of a hit that mana takes before life: Varashta's Intuition, "100% of Elemental Damage is taken from Mana before
    // Life" (what is left after the energy shield has the hit's own ratio of types, inferred); Harmony Within, "Hit damage is
    // taken from Mana before Life if your current Mana is higher than your current Life".
    private double ManaShare(double share, double elemental, bool hit)
    {
        if (!Poe2PassiveStats.Enabled) return share;
        var s = PassiveStatBag();
        if (hit && S(s, "hit_damage_remove_from_mana_before_life_while_mana_higher_than_life") != 0 && _playerMana > _playerLife) return 1;
        return Math.Min(1, share + elemental * S(s, "elemental_damage_removed_from_mana_before_life_%") / 100.0);
    }

    private double ElementalShareOfHit()
    {
        double all = _playerHitParts.Sum(p => p.Amount);
        return all <= 0 ? 0 : _playerHitParts.Where(p => p.Type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning).Sum(p => p.Amount) / all;
    }

    // Grasping Wounds, "25% of Life Loss from Hits is prevented, then that much Life is lost over 4 seconds instead". What is lost
    // so is no damage: neither mitigated nor taken from the shield, and it can kill (KeywordPopups LifeLoss).
    private readonly List<(double PerSecond, double Until)> _lifeLoss = [];
    private double _lifeLossFrom, _lifeLossDue;

    private int SpreadLifeLoss(int toLife, double now)
    {
        if (toLife <= 0 || !Poe2PassiveStats.Enabled) return 0;
        // Petrified Blood prevents its share likewise and takes half as much again for it. Inferred: both are shares of the whole loss.
        var s = CombatStatsLocked(now);
        int Share(double percent, int most) => Math.Min(most, (int)Math.Round(toLife * Math.Clamp(percent, 0, 100) / 100.0, MidpointRounding.AwayFromZero));
        int wounds = Share(LifeLossSpread(), toLife), petrified = Share(S(s, PetrifiedPrevents), toLife - wounds);
        double later = wounds + petrified * S(s, PetrifiedLoses) / 100.0;
        if (wounds + petrified == 0) return 0;
        if (_lifeLoss.Count == 0) (_lifeLossFrom, _lifeLossDue) = (now, 0);
        _lifeLoss.Add((later / 4, now + 4));
        return wounds + petrified;
    }

    private IEnumerable<byte[]> LifeLossTick(double now)
    {
        if (_lifeLoss.Count == 0) yield break;
        _lifeLossDue += _lifeLoss.Sum(l => l.PerSecond * Math.Max(0, Math.Min(now, l.Until) - _lifeLossFrom));
        _lifeLossFrom = now;
        _lifeLoss.RemoveAll(l => now >= l.Until);
        int whole = (int)(_lifeLossDue + 1e-6);
        if (whole <= 0 || _playerLife <= 0) yield break;
        _lifeLossDue -= whole;
        if (LifeHeld) yield break;
        int had = _playerLife;
        _playerLife = Math.Max(0, _playerLife - Undying(whole, now));
        LostLife(had - _playerLife);
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (_playerLife > 0) yield break;
        (_attack, _lifeLossDue) = (null, 0);
        _lifeLoss.Clear();
        yield return InstanceCombatPoe2.DeathScreen();
    }

    // ---- recovery ----

    // Mana regenerated a second before its increases. Soulless Form: "No inherent Mana Regeneration", "Regenerate Mana equal to
    // 6% of maximum Life per second" (the increases of mana regeneration count for it too, inferred).
    private double ManaRegenBase()
    {
        if (!Poe2PassiveStats.Enabled) return _maximumMana * ManaRegenPerSecond;
        var s = PassiveStatBag();
        return _maximumMana * S(CombatStatsLocked(observationTime), "mana_regeneration_rate_per_minute_%") / 100.0 / 60
            + (S(s, "no_inherent_mana_regeneration") != 0 ? 0 : _maximumMana * ManaRegenPerSecond)
            + _maximumLife * S(s, "regenerate_mana_equal_to_x%_of_life_per_minute") / 100.0 / 60 + S(s, ManaRegenerationStat) / 60.0;
    }

    // The Fourth Teaching, "40% more Energy Shield Recharge Rate while on Low Energy Shield" (35 % or less).
    private double LowShieldRecharge(double now) => Poe2PassiveStats.Enabled && _playerEnergyShield <= _maximumEnergyShield * LowLifeFraction
        ? 1 + S(CombatStatsLocked(now), "djinn_ascendancy_energy_shield_recharge_rate_+%_final_on_low_energy_shield") / 100.0 : 1;

    // Renly's Training, "Gain 35% Base Chance to Block from Equipped Shield instead of the Shield's value".
    private int ShieldBlock(Item worn, Poe2Items.ItemType type, Dictionary<string, int> s)
    {
        int own = Poe2ItemProperties.Block(worn, type, _modTable, Poe2Uniques.Current, _itemTypesByHash);
        return own > 0 && Poe2PassiveStats.Enabled && S(s, "block_chance_from_equipped_shield_is_%") is > 0 and var instead ? instead : own;
    }

    // The attack's hit whose leech is asked: the shares of its types.
    private DamagePoe2? _leechTypes;

    // What of a hit life and mana leech recover from: Sap of Nightmares, "Leech recovers based on Chaos Damage as well as Physical
    // Damage"; Mystic Harvest, "Life Leech recovers based on your Elemental damage as well as Physical damage".
    private (double Life, double Mana) LeechShares(double physical, Dictionary<string, int> s)
    {
        var types = _leechTypes;
        _leechTypes = null;
        if (types is not { } t || !Poe2PassiveStats.Enabled) return (physical, physical);
        double both = physical + (S(s, "leech_also_recovers_based_on_chaos_damage_as_well") != 0 ? t.Chaos : 0);
        double life = both + (S(s, "life_leech_also_recovers_based_on_elemental_damage_types") != 0 ? t.Fire + t.Cold + t.Lightning
            : (S(s, "life_leech_also_recovers_based_on_cold_damage") != 0 ? t.Cold : 0)
                // "Life Leech recovers based on your Fire damage as well as Physical damage" (0x142719e00, 0x14271cb10).
                + (S(s, "life_leech_also_recovers_based_on_fire_damage") != 0 ? t.Fire : 0) + (S(s, "life_leech_also_recovers_based_on_lightning_damage") != 0 ? t.Lightning : 0));
        // "Life Leech recovers based on your Chaos damage instead of Physical damage"; "Mana Leech recovers based on Lightning Damage as
        // well as Physical Damage" (0x14271bfb0).
        if (S(s, "life_leech_recovers_based_on_your_chaos_damage_instead_of_physical_damage") != 0)
            life += t.Chaos - physical - (S(s, "leech_also_recovers_based_on_chaos_damage_as_well") != 0 ? t.Chaos : 0);
        double mana = both + (S(s, "mana_leech_also_recovers_based_on_lightning_damage") != 0 ? t.Lightning : 0);
        return (Math.Clamp(life, 0, 1), Math.Min(1, mana));
    }

    // Vaal Artefacts, "{0}% chance to Aggravate Bleeding on targets you Hit with Attacks" (inferred: the hit's own bleeding too).
    // The skill's own chance adds to it (Bleeding Concoction 100 %).
    private void RollAggravation(int i, int ofSkill = 0)
    {
        if (Roll(PassiveStatBag().GetValueOrDefault("base_aggravate_bleeding_on_attack_hit_chance_%") + ofSkill)) AggravateBleeding(i);
    }

    // The life that is not reserved: Beidat's Gaze, Hand and Will, "Reserves {0}% of Life" each (rounded: inferred).
    internal int LifeKept()
    {
        int percent = Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault("life_reserved_by_stat_only_for_midnight_bargain_and_infernalist_%") : 0;
        double share = Math.Min(100, percent + LifeReservedPermyriad() / 100.0);
        return share == 0 ? _maximumLife : Math.Max(1, _maximumLife - (int)Math.Round(_maximumLife * share / 100.0, MidpointRounding.AwayFromZero));
    }

    // Suppressing Fire, "{0}% more Immobilisation buildup": heavy stun, freeze, electrocution and pin of the player's own hits.
    private double ImmobilisationMore() => !Poe2PassiveStats.Enabled || _hitBy is not null ? 1
        : Math.Max(0, 1 + PassiveStatBag().GetValueOrDefault("ascendancy_tactician_suppressing_fire_hit_damage_immobilisation_multiplier_+%_final") / 100.0);

    // Wooden Wall, "{0}% of Damage from Hits is taken from your nearest Totem's Life before you"; a totem with less life left
    // takes what it has (inferred).
    private IEnumerable<byte[]> TotemTakes(Hurt hurt, double now) => NearestTakes(hurt, "damage_removed_from_your_nearest_totem_before_life_or_es_%", m => m.IsTotem, now);

    // Perfect Crime, "{0}% of Damage from Hits is taken from your nearest Shade's Life before you".
    private IEnumerable<byte[]> ShadeTakes(Hurt hurt, double now) => NearestTakes(hurt, "shade_takes_%_damage_before_you", m => m.Shade is not null, now);

    private IEnumerable<byte[]> NearestTakes(Hurt hurt, string stat, Func<Minion, bool> of, double now)
    {
        int share = PassiveStatBag().GetValueOrDefault(stat);
        if (share <= 0 || hurt.Damage <= 0) yield break;
        var at = Walk.Cell(now);
        if (_minions.Where(m => of(m) && m is { Life: > 0, DiesAt: null }).MinBy(m => Distance(at, MinionCell(m, now))) is not { } totem) yield break;
        int taken = Math.Min(totem.Life, (int)Math.Round(hurt.Damage * share / 100.0, MidpointRounding.AwayFromZero));
        hurt.Damage -= taken;
        LoseLife(totem, taken, now);
        RecoupFromShade(totem, taken, now);
        if (totem.Life > 0) yield return InstanceCombatPoe2.LifeUpdate(totem.Id, totem.Life);
        else foreach (var m in Unsummon(_minions.IndexOf(totem), now)) yield return m;
    }

    private sealed class Hurt { public int Damage; }

    // ---- the Gemling Legionnaire's support gems ----

    // How many support gems of a colour (SkillGems: 1 red, 2 green, 3 blue) are in the skill slots.
    private int SocketedSupports(int colour) => _supports.Values.Sum(s => s.Values.Count(g => g.Gem.Kind == Poe2Gems.SupportKind && g.Gem.Colour == colour));

    private static readonly (string Total, uint Key, string MaximumPerX, string IfHighest)[] SupportColours =
    [
        ("total_socketed_red_skill_support_gems", Poe2Build.Stat(0x55f3), "maximum_fire_resistance_+1_per_X_corresponding_support", "no_self_critical_strike_multiplier_if_red_support_count_highest"),
        ("total_socketed_green_skill_support_gems", Poe2Build.Stat(0x55f4), "maximum_lightning_resistance_+1_per_X_corresponding_support", Poe2SkillRecordStats.GreenSupportsPenalty),
        ("total_socketed_blue_skill_support_gems", Poe2Build.Stat(0x55f5), "maximum_cold_resistance_+1_per_X_corresponding_support", Poe2PassiveStats.BlueSupportsCost),
    ];

    // The counts the client reads for Thaumaturgical Infusion (total_socketed_X_skill_support_gems), and Gem Studded's stats
    // only for the colours that are most numerous: the client reads those without a condition (0x1427ad1ae, 0x1427666e1).
    private IEnumerable<(string Id, uint Key, int Value)> WithSupportColours(KeptNodes nodes)
    {
        if (!Poe2PassiveStats.Enabled || !nodes.Colours) return nodes.Made;
        var all = nodes.Made.ToList();
        int[] count = [SocketedSupports(1), SocketedSupports(2), SocketedSupports(3)];
        for (int c = 0; c < count.Length; c++)
        {
            var colour = SupportColours[c];
            if (count[c] > 0) all.Add((colour.Total, colour.Key, count[c]));
            if (count[c] == 0 || count[c] < count.Max()) all.RemoveAll(m => m.Id == colour.IfHighest);
        }
        return all;
    }

    // The client divides and drops the rest (0x14271e012).
    private static int MaximumResistanceOfSupports(Dictionary<string, int> s, Poe2DamageType type)
    {
        int c = type switch { Poe2DamageType.Fire => 0, Poe2DamageType.Lightning => 1, Poe2DamageType.Cold => 2, _ => -1 };
        return c < 0 || S(s, SupportColours[c].MaximumPerX) is not (> 0 and var each) ? 0 : S(s, SupportColours[c].Total) / each;
    }

    // A support gem went in or out: what counts them all.
    private IEnumerable<byte[]> SupportColoursChanged()
    {
        if (!_passiveNodes.Modifiers(ActiveAllocations(), _passiveTree, grantedBy: GrantedBy).Any(m => SupportColours.Any(c => m.Id == c.MaximumPerX || m.Id == c.IfHighest))) return [];
        return [.. PassiveStatsMessages(), .. PassiveSkillRecordsChanged()];
    }

    // Vitality Siphon, "20% of Spell Damage Leeched as Life".
    private IEnumerable<byte[]> LeechFromSpell(int i, int dealt, double now)
    {
        if (dealt <= 0 || !Poe2PassiveStats.Enabled) return [];
        var s = CombatStatsLocked(now);
        int permyriad = S(s, "base_life_leech_from_all_spell_damage_permyriad");
        if (permyriad <= 0 || S(s, "base_cannot_leech") != 0 || S(s, "base_cannot_leech_life") != 0) return [];
        return Leech(InstanceCombatPoe2.LifePool, Poe2CombatRules.LeechDamage(dealt) * LeechedFrom(i, "life") * permyriad / 10_000.0);
    }
}
