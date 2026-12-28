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
/// <item>leech over time: each hit's leech is an instance recovering 2 % of the pool a second (PoB2's LeechRateBase).</item>
/// </list>
/// Always (data, small): the energy shield's recharge starts 4 s after the last damage (BaseShieldRegenCooldownTimeMs).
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
    public enum DefenceOutcome { None, Hit, Evaded, Blocked }

    public DefenceOutcome LastDefence { get; private set; }

    /// <summary>Whether the player's last attack roll missed, and whether it was a critical hit.</summary>
    public bool LastAttackMissed { get; private set; }

    public bool LastAttackCritical { get; private set; }

    private readonly EvasionEntropy _playerEvasion = new();
    private readonly Dictionary<int, EvasionEntropy> _monsterEvasion = [];

    // ---- The player's stats by Stats Id -------------------------------------------------------------------------

    private readonly Dictionary<int, (double Until, int Stacks)> _weakness = [];
    internal int CriticalWeakness(int i, double now) =>
        _weakness.TryGetValue(i, out var state) && state.Until > now ? state.Stacks : 0;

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

    private Dictionary<string, int> CombatStatsLocked(double now)
    {
        if (_combatStats is { } cached && now >= _combatStatsAt && now - _combatStatsAt < CombatStatsSeconds) return cached;
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string id, int v) => d[id] = d.GetValueOrDefault(id) + v;
        foreach (var (id, _, v) in PassiveModifiers()) Add(id, v);
        foreach (var (id, _, v) in _quests.RewardStats(_questFlags)) Add(id, v);
        var uniques = Poe2Uniques.Current;
        foreach (var row in ActiveRows)
            if (Equipment[row].Items.FirstOrDefault() is { } worn && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type)
                foreach (var (id, v) in Poe2ItemProperties.Stats(worn.Item, type, _modTable, uniques, _itemTypesByHash))
                    if (!id.StartsWith("local_", StringComparison.Ordinal)) Add(id, v);
        foreach (var (id, value) in ResolveRingResistances()) Add(id, value);
        (_combatStats, _combatStatsAt) = (d, now);
        return d;
    }

    private void ForgetCombatStats() => _combatStats = null;

    private static int S(Dictionary<string, int> s, string id) => s.GetValueOrDefault(id);

    private int SheetStat(uint key) => CurrentSheet().Stats.Where(s => s.Key == key).Sum(s => s.Value);

    private int AreaLevel => _area?.Level ?? (_monsters.Count > 0 ? _monsters[0].Level : 1);

    // ---- Defence ---------------------------------------------------------------------------------------------------

    /// <summary>The player's armour: the worn pieces' (the sheet's) plus base_physical_damage_reduction_rating, Ã— the
    /// global increases.</summary>
    public double PlayerArmour(double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            double flat = SheetStat(Poe2CharacterStats.Armour) + S(s, "base_physical_damage_reduction_rating")
                + S(s, "base_physical_damage_reduction_rating_no_display") + S(s, "armour_and_evasion_rating_+");
            if (_ward is not null) flat *= Math.Max(0, 1 + S(s, "witchhunter_armour_evasion_+%_final") / 100d);
            return SekhemasDefence(true, Math.Max(0, flat * (1 + (RitualBonus(2, now)
                + Mote(2, "gem_barrier_green_grants_physical_damage_reduction_rating_+%") + S(s, "physical_damage_reduction_rating_+%") + S(s, "evasion_and_physical_damage_reduction_rating_+%")
                + S(s, "global_armour_evasion_energy_shield_+%")) / 100.0)));
        }
    }

    /// <summary>The player's evasion rating: 7 (Character.ot) plus the worn pieces' and base_evasion_rating, Ã— the
    /// global increases.</summary>
    public double PlayerEvasion(double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            double flat = Poe2CombatRules.PlayerBaseEvasion + SheetStat(Poe2CharacterStats.EvasionRating) + S(s, "base_evasion_rating")
                + S(s, "armour_and_evasion_rating_+");
            if (_ward is not null) flat *= Math.Max(0, 1 + S(s, "witchhunter_armour_evasion_+%_final") / 100d);
            return SekhemasDefence(false, Math.Max(0, flat * (1 + (Mote(2, "gem_barrier_green_grants_evasion_rating_+%") + S(s, "evasion_rating_+%") + S(s, "evasion_and_physical_damage_reduction_rating_+%")
                + S(s, "global_armour_evasion_energy_shield_+%")) / 100.0)));
        }
    }

    /// <summary>The player's resistance to a damage type in this area: the stats' (and an active resistance charm's)
    /// with the area level's penalty for the elements, capped at 75 + the maximum stats, at least âˆ’200. Physical: 0.</summary>
    public int PlayerResistance(Poe2DamageType type, double now)
    {
        lock (_lock) return PlayerResistanceLocked(type, now);
    }

    private int PlayerResistanceLocked(Poe2DamageType type, double now)
    {
        string? name = type switch
        {
            Poe2DamageType.Fire => "fire", Poe2DamageType.Cold => "cold", Poe2DamageType.Lightning => "lightning",
            Poe2DamageType.Chaos => "chaos", _ => null,
        };
        if (name is null) return 0;
        var s = CombatStatsLocked(now);
        bool elemental = type != Poe2DamageType.Chaos;
        if (elemental && S(s, "your_elemental_resistances_do_not_exist") != 0) return 0;
        int value = S(s, $"base_{name}_damage_resistance_%") + CharmResistance(type, now) + CurseResistance(type, now)
            + (elemental ? S(s, "base_resist_all_elements_%") + Poe2CombatRules.ResistancePenalty(AreaLevel) : 0);
        value += Poe2CharacterStats.PairedResistance(s, name);
        int maximum = Poe2CombatRules.BaseMaxResistance + S(s, $"base_maximum_{name}_damage_resistance_%")
            + S(s, "additional_maximum_all_resistances_%") + (elemental ? S(s, "additional_maximum_all_elemental_resistances_%") : 0);
        return Poe2CombatRules.CappedResistance(value, maximum);
    }

    /// <summary>The player's chance to block (percent): shield base plus flat block, then increases and the cap.</summary>
    public int PlayerBlockChance(double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            int block = S(s, "additional_block_%");
            if (Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault() is { } worn
                && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type)
                block += Poe2ItemProperties.Block(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash);
            return Poe2CombatRules.BlockChance(block, S(s, "block_chance_+%"), S(s, "additional_maximum_block_%"));
        }
    }

    // A monster's hit before its damage: evaded (its accuracy against the player's evasion, by entropy) or blocked
    // (the shield's chance). Indirect kit impacts do not make a melee avoidance roll.
    private DefenceOutcome AvoidHit(int monster, double now)
    {
        if (monster < 0 || monster >= _monsters.Count) return DefenceOutcome.Hit;
        if (ShieldStops(monster, now)) return DefenceOutcome.Blocked;   // Raise Shield: no roll
        int accuracy = _monsters[monster].LevelStats?.Accuracy ?? 0;
        if (accuracy > 0)
        {
            double evasion = PlayerEvasion(now);
            int chance = Poe2CombatRules.HitChance(accuracy, evasion);
            bool landed = _playerEvasion.Hits(chance, now, CombatRandom);
            measure?.Emit("evasion_check", now, MonsterId(monster), PlayerId, new { accuracy, evasion, chance_percent = chance, landed });
            if (!landed) return DefenceOutcome.Evaded;
        }
        int block = PlayerBlockChance(now);
        int? roll = block > 0 ? CombatRandom.Next(100) : null;
        measure?.Emit("block_check", now, MonsterId(monster), PlayerId, new { chance_percent = block, roll_percent = roll });
        if (roll < block) return DefenceOutcome.Blocked;
        return DefenceOutcome.Hit;
    }

    // Armour uses the pre-resistance size of this part only. A percentage above 100
    // (e.g. Blackbraid) describes how much armour to use, not a damage reduction cap.
    private int MitigatePart(Poe2DamageType type, int amount, double now)
    {
        if (amount <= 0) return 0;
        var stats = CombatStatsLocked(now);
        int elements = S(stats, "armour_%_applies_to_fire_cold_lightning_damage");
        int share = type switch
        {
            Poe2DamageType.Physical => 100,
            Poe2DamageType.Fire => elements + S(stats, "base_armour_%_applies_to_fire_damage"),
            Poe2DamageType.Cold => elements + S(stats, "base_armour_%_applies_to_cold_damage"),
            Poe2DamageType.Lightning => elements + S(stats, "base_armour_%_applies_to_lightning_damage")
                + (S(stats, "base_armour_applies_to_lightning_damage") != 0 ? 100 : 0),
            Poe2DamageType.Chaos => S(stats, "base_armour_%_applies_to_chaos_damage"),
            _ => 0
        };
        double armour = share > 0 ? PlayerArmour(now) * share / 100d : 0;
        if (_playerEnergyShield > 0 && S(stats, "defend_with_%_armour_while_you_have_energy_shield") is > 0 and var defend)
            armour *= defend / 100d;
        double reduction = Poe2CombatRules.ArmourReduction(armour, amount);
        if (type == Poe2DamageType.Physical)
            reduction += (S(stats, "base_additional_physical_damage_reduction_%")
                + _jadeStacks * JadeStat("additional_physical_damage_reduction_%_per_jade")) / 100d;
        double left = amount * (1 - Math.Clamp(reduction, 0, Poe2CombatRules.PlayerMaxPhysicalReduction / 100d));
        if (type != Poe2DamageType.Physical)
        {
            // The 1.0.1 stat spells "lighting" this way. Keep the actual resistance on the sheet.
            bool ignore = type == Poe2DamageType.Lightning && S(stats, "lightning_resistance_does_not_apply_to_lighting_damage") != 0;
            left *= ignore ? 1 : Poe2CombatRules.ResistFactor(PlayerResistanceLocked(type, now));
        }
        return (int)Math.Clamp(Math.Round(left, MidpointRounding.AwayFromZero), 0, int.MaxValue);
    }

    private int _dotBypassRemainder;

    // Only the non-bypassing share can be absorbed. The caller takes the rest off
    // life once, even when the shield runs out. Carry fractions between DoT ticks.
    private int ShieldAbsorbed(int damage, double now, bool overTime)
    {
        int available = Math.Min(damage, _playerEnergyShield);
        if (!CombatRules || available <= 0) return available;
        var stats = CombatStatsLocked(now);
        int bypass = Math.Clamp(S(stats, "base_all_damage_bypass_energy_shield_%"), 0, 100);
        if (bypass == 0 || overTime && S(stats, "unique_body_armour_unfaltering_faith_damage_over_time_does_not_bypass_energy_shield") != 0)
            return available;
        long scaled = (long)damage * bypass + (overTime ? _dotBypassRemainder : 0);
        if (overTime) _dotBypassRemainder = (int)(scaled % 100);
        return Math.Min(available, damage - (int)(scaled / 100));
    }

    // A damage over time on the player from a hit's raw part: its resistance (fire for ignite, chaos for poison; a
    // bleed is physical and armour does not apply to damage over time).
    private double DotTaken(Poe2DamageType type, double perSecond, double now) =>
        type == Poe2DamageType.Physical ? perSecond : perSecond * Poe2CombatRules.ResistFactor(PlayerResistanceLocked(type, now));

    // ---- Offence ---------------------------------------------------------------------------------------------------

    /// <summary>The player's accuracy rating (before its distance falloff).</summary>
    public double PlayerAccuracy(double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            int local = MainHandLocal("local_accuracy_rating");
            return Poe2CombatRules.PlayerAccuracy(_level, CurrentSheet().Dexterity, S(s, "accuracy_rating") + local, S(s, "accuracy_rating_+%"));
        }
    }

    /// <summary>The player's accuracy with a skill's supports (<see cref="PlayerAccuracy"/> for one without any) against a
    /// monster this many cells from the player, before the distance falloff.</summary>
    public double PlayerAttackAccuracy(uint skillId, double cells, double now)
    {
        lock (_lock)
        {
            double accuracy = PlayerAccuracy(now);
            if (skillId == 0) return accuracy;
            var m = GemModifiers(skillId);
            return accuracy * m.AccuracyMore * (cells <= CloseAccuracyCells ? m.CloseAccuracyMore : 1);
        }
    }

    // Two metres: a radius of 20 (AreaCells).
    private static readonly double CloseAccuracyCells = AreaCells(20);

    // A local stat of the main hand (its own mods).
    private int MainHandLocal(string id)
    {
        if (Equipment[Poe2Equipment.MainRow(_weaponSet)].Items.FirstOrDefault() is not { } worn
            || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) return 0;
        return Poe2ItemProperties.Stats(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Where(s => s.Id == id).Sum(s => s.Value);
    }

    /// <summary>The player's attack critical chance (percent) with a skill's supports.</summary>
    public double PlayerAttackCriticalChance(uint skillId, double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            var m = skillId == 0 ? null : GemModifiers(skillId);
            int weapon = MainHand?.Weapon?.Critical ?? Poe2CombatRules.UnarmedCriticalChance;
            return Poe2CombatRules.CriticalChance(weapon, 0,
                S(s, "critical_strike_chance_+%") + S(s, "attack_critical_strike_chance_+%") + (m?.CriticalChanceIncrease ?? 0),
                m?.CriticalChanceMore ?? 1);
        }
    }

    /// <summary>The player's attack critical damage bonus (percent).</summary>
    public int PlayerAttackCriticalBonus(double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            return Poe2CombatRules.PlayerCriticalBonus + S(s, "base_critical_strike_multiplier_+") + S(s, "attack_critical_strike_multiplier_+")
                + MainHandLocal("local_critical_strike_multiplier_+");
        }
    }

    // What a player attack that landed rolled: its damage after a critical hit and before any mitigation.
    private readonly record struct AttackRoll(int Damage, double CriticalChance, double? CriticalRoll);

    // A player attack's roll of `damage` on the i-th monster from `from`: null when it misses.
    private AttackRoll? PlayerAttackRoll(int i, uint skillId, (int X, int Y) from, double now, int damage)
    {
        (LastAttackMissed, LastAttackCritical) = (false, false);
        int evasion = _monsters[i].LevelStats?.Evasion ?? 0;
        if (evasion > 0)
        {
            double units = Distance(from, MonsterCell(i, now)) * UnitsPerCell;
            double accuracy = Poe2CombatRules.AccuracyAtDistance(
                PlayerAttackAccuracy(skillId, Distance(Walk.Cell(now), MonsterCell(i, now)), now), units);
            var entropy = _monsterEvasion.TryGetValue(i, out var e) ? e : _monsterEvasion[i] = new EvasionEntropy();
            if (!entropy.Hits(Poe2CombatRules.HitChance(accuracy, evasion), now, CombatRandom))
            {
                measure?.Emit("avoid", now, PlayerId, MonsterId(i), new { outcome = "miss", accuracy, evasion, units }, skillId);
                LastAttackMissed = true;
                return null;
            }
        }
        double chance = Math.Clamp(PlayerAttackCriticalChance(skillId, now) + CriticalWeakness(i, now), 0, 100);
        double? critRoll = chance > 0 ? CombatRandom.NextDouble() * 100 : null;
        if (critRoll < chance)
        {
            LastAttackCritical = true;
            damage = (int)Math.Round(damage * Poe2CombatRules.CriticalMultiplier(PlayerAttackCriticalBonus(now)), MidpointRounding.AwayFromZero);
        }
        return new(damage, chance, critRoll);
    }

    // What the i-th monster takes of each part of a landed player attack: the physical part less its armour, each other
    // part less that type's resistance (with the curses and the player's penetration). DamageMonster takes the sum as mitigated.
    private DamagePoe2 MitigateAttack(int i, uint skillId, AttackRoll roll, DamagePoe2 parts, double now)
    {
        int armour = _monsters[i].LevelStats?.Armour ?? 0;
        double physical = parts.Physical
            * (1 - Poe2CombatRules.ArmourReduction(armour, parts.Physical, Poe2CombatRules.MonsterMaxPhysicalReduction));
        measure?.Emit("attack_defence", now, PlayerId, MonsterId(i), new { armour, evasion = _monsters[i].LevelStats?.Evasion ?? 0,
            critical = LastAttackCritical, chance_percent = roll.CriticalChance, roll_percent = roll.CriticalRoll,
            afterCritical = roll.Damage, afterArmour = WholeHit(parts.Total - parts.Physical + physical), parts }, skillId);
        return DamagePoe2.From(t => t == DamageType.Physical ? physical
            : parts[t] <= 0 ? 0 : parts[t] * RulesTaken(i, SpellType(t), now, byPlayer: true));
    }

    // The whole points of a hit's damage: a hit that deals any deals at least 1.
    private static int WholeHit(double damage) => damage <= 0 ? 0 : Math.Max(1, (int)Math.Round(damage, MidpointRounding.AwayFromZero));

    /// <summary>The player's penetration of a damage type (base_reduce_enemy_*_resistance_%, and the elemental one for
    /// fire, cold and lightning).</summary>
    public int PlayerPenetration(Poe2DamageType type, double now)
    {
        lock (_lock)
        {
            var s = CombatStatsLocked(now);
            return type switch
            {
                Poe2DamageType.Fire => S(s, "base_reduce_enemy_fire_resistance_%") + S(s, "reduce_enemy_elemental_resistance_%"),
                Poe2DamageType.Cold => S(s, "base_reduce_enemy_cold_resistance_%") + S(s, "reduce_enemy_elemental_resistance_%"),
                Poe2DamageType.Lightning => S(s, "base_reduce_enemy_lightning_resistance_%") + S(s, "reduce_enemy_elemental_resistance_%"),
                Poe2DamageType.Chaos => S(s, "base_reduce_enemy_chaos_resistance_%"),
                _ => 0,
            };
        }
    }

    // MonsterTakenMore under the rules, for a hit known by its elements only: the mean of RulesTaken over its types.
    private double RulesTakenMore(int i, Poe2SkillKinds.Element elements, double now, bool byPlayer) =>
        Poe2MonsterModEffects.Types(elements).Average(t => RulesTaken(i, t, now, byPlayer));

    // The factor the i-th monster's resistance leaves of damage of one type: its mods' and auras' resistance (capped) plus the
    // largest curse lowering of that type (× the curse share), then the player's penetration (not a minion's).
    private double RulesTaken(int i, Poe2DamageType t, double now, bool byPlayer)
    {
        double share = MonsterCurseShare(i);
        int resistance = Poe2MonsterModEffects.Resistance(s => ModAndAuraStat(i, s), t);
        int lowered = 0;
        foreach (var d in DebuffsOn(i, now))
            foreach (var (element, value) in d.Resist)
                if (Poe2MonsterModEffects.Types(element).Contains(t) && element != Poe2SkillKinds.Element.Physical) lowered = Math.Min(lowered, value);
        resistance = Math.Max(Poe2CombatRules.ResistanceFloor, resistance + (int)Math.Round(lowered * share, MidpointRounding.AwayFromZero));
        int afterCurse = resistance;
        int penetration = byPlayer ? PlayerPenetration(t, now) : 0;
        if (byPlayer) resistance = Poe2CombatRules.Penetrated(resistance, penetration);
        measure?.Emit("resistance", now, _hitBy?.Id, MonsterId(i), new { type = t.ToString(), curse_lowering = lowered,
            curse_share = share, afterCurse, penetration, effective = resistance, multiplier = Poe2CombatRules.ResistFactor(resistance) });
        return Poe2CombatRules.ResistFactor(resistance);
    }

    // ---- Recovery --------------------------------------------------------------------------------------------------

    private double _lifeRegenFrom = double.NaN, _lifeRegenFraction;

    // Life regeneration since the last tick (whole points), from the stats; PoE2 has no base life regeneration.
    private IEnumerable<byte[]> LifeRegenTick(double now)
    {
        double from = double.IsNaN(_lifeRegenFrom) ? now : _lifeRegenFrom;
        _lifeRegenFrom = now;
        if (!CombatRules || _playerLife <= 0 || _playerLife >= _maximumLife) { _lifeRegenFraction = 0; yield break; }
        var s = CombatStatsLocked(now);
        if (S(s, "no_life_regeneration") != 0 || S(s, "life_recovery_from_regeneration_is_not_applied") != 0)
        {
            _lifeRegenFraction = 0;
            yield break;
        }
        double perSecond = (_maximumLife * S(s, "life_regeneration_rate_per_minute_%") / 100.0 + S(s, "base_life_regeneration_rate_per_minute")) / 60
            * (1 + (S(s, "life_regeneration_rate_+%") + S(s, "life_and_mana_regeneration_rate_+%")) / 100.0);
        if (perSecond <= 0) yield break;
        perSecond *= 1 + Mote(1, "gem_barrier_blue_grants_life_regeneration_rate_+%") / 100d;
        _lifeRegenFraction += Math.Max(0, now - from) * perSecond;
        int gain = (int)_lifeRegenFraction;
        if (gain <= 0) yield break;
        _lifeRegenFraction -= gain;
        int before = _playerLife;
        _playerLife = Math.Min(_maximumLife, _playerLife + gain);
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "regeneration", before, after = _playerLife, maximum = _maximumLife, gain });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
    }

    // The mana regeneration's factor (mana_regeneration_rate_+%).
    private double ManaRegenFactor(double now)
    {
        int increased = Mote(1, "gem_barrier_blue_grants_mana_regeneration_rate_+%") + DjinnManaBonus(now);
        if (CombatRules)
        {
            var s = CombatStatsLocked(now);
            increased += S(s, "mana_regeneration_rate_+%") + S(s, "life_and_mana_regeneration_rate_+%");
        }
        return Math.Max(0, 1 + increased / 100.0);
    }

    // The energy shield's recharge delay and rate factor.
    private double RechargeDelay(double now) => CombatRules
        ? Poe2CombatRules.RechargeDelay(Mote(2, "gem_barrier_green_grants_energy_shield_delay_-%") + S(CombatStatsLocked(now), "energy_shield_delay_-%"))
        : Poe2CombatRules.EnergyShieldRechargeDelaySeconds;

    private double RechargeFactor(double now) => CombatRules ? Math.Max(0, 1 + S(CombatStatsLocked(now), "energy_shield_recharge_rate_+%") / 100.0) : 1;

    // Leech instances: what each has left to give (points) and its pool.
    private sealed class LeechInstance
    {
        public required byte Pool;
        public bool KeepAtFull;
        public double Left;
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
            lock (_lock)
                return (_leech.Where(l => l.Pool == InstanceCombatPoe2.LifePool).Sum(l => l.Left),
                    _leech.Where(l => l.Pool == InstanceCombatPoe2.ManaPool).Sum(l => l.Left));
        }
    }

    // A hit's leech: at once without the rules, else an instance recovering over time.
    private IEnumerable<byte[]> Leech(byte pool, double amount)
    {
        if (amount <= 0) return [];
        bool keepAtFull = pool == InstanceCombatPoe2.LifePool && Grant("LeechBearerPlayer") is not null;
        if (keepAtFull && !CombatRules) GainReservoir(amount, false);
        if (!CombatRules) return RecoverPlayer(pool, amount);
        _leech.Add(new LeechInstance { Pool = pool, Left = amount, Start = observationTime, KeepAtFull = keepAtFull,
            Trace = measure?.Emit("leech_start", observationTime, null, PlayerId, new { pool_id = pool, amount }) });
        return [];
    }

    // The leech instances since the last tick: each gives 2 % of its pool's maximum a second until it is spent; a full
    // pool ends its instances (as PoE's leech does).
    private IEnumerable<byte[]> LeechTick(double now)
    {
        double from = double.IsNaN(_leechFrom) ? now : _leechFrom;
        _leechFrom = now;
        if (_leech.Count == 0) yield break;
        if (_playerLife <= 0) { _leech.Clear(); yield break; }
        double life = 0, mana = 0;
        foreach (var l in _leech)
        {
            bool isLife = l.Pool == InstanceCombatPoe2.LifePool;
            double dt = Math.Max(0, now - Math.Max(from, l.Start));
            double give = Math.Min(l.Left, Poe2CombatRules.LeechRatePerSecond * (isLife ? _maximumLife : _maximumMana) * dt);
            l.Left -= give;
            if (give > 0) measure?.Emit("leech_contribution", now, null, PlayerId, new { pool_id = l.Pool, give, remaining = l.Left, dt }, parent: l.Trace);
            if (isLife) life += give; else mana += give;
        }
        if (life > 0) GainReservoir(life, false);
        byte[][] recovered = [.. RecoverPlayer(InstanceCombatPoe2.LifePool, life), .. RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)];
        // After the recovery: the step that fills a pool ends its leech, however long the step was.
        if (_playerLife >= _maximumLife) _leech.RemoveAll(l => l.Pool == InstanceCombatPoe2.LifePool && !l.KeepAtFull);
        if (_playerMana >= _maximumMana) _leech.RemoveAll(l => l.Pool == InstanceCombatPoe2.ManaPool);
        _leech.RemoveAll(l => l.Left <= 1e-9);
        foreach (var m in recovered) yield return m;
    }

    // The rules' per-frame work: life regeneration and leech.
    private IEnumerable<byte[]> CombatRulesTick(double now) => CombatRules ? [.. LifeRegenTick(now), .. LeechTick(now)] : [];
}
