using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the stats of uniques, runes, soul cores and idols do that no gem, passive node or ordinary mod does: at a block, a kill,
/// a flask's use, and by a quantity of the character (Agents/docs/poe2-gear-stats.md lists what measures each). The texts are the
/// client's English descriptions; the formulas its calculators' (build 27491293).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private double _blockedAt = double.NegativeInfinity, _rolledAt = double.NegativeInfinity;

    /// <summary>What a block gives: `stopped` is the damage the hit would have done.</summary>
    internal IEnumerable<byte[]> Blocked(int monster, int stopped, double now)
    {
        _blockedAt = now;
        foreach (var m in BlockedInAction(now)) yield return m;
        foreach (var m in SealsOnBlock()) yield return m;
        _blocks.Add(now);
        GainEnergy(EnergyOnBlock, 1, 0, monster, now);
        if (_block is not null) _activeBlockAt = now;      // a raised shield or a Parry
        var s = CombatStatsLocked(now);
        if (ActiveBlocking && S(s, "gain_fortified_on_block_while_shield_raised") != 0) foreach (var m in Fortify(now)) yield return m;
        // "Recover {0} Life when you Block", "{0} Life gained when you Block", "Recover {0}% of maximum Life when you Block", and mana.
        if (S(s, "recover_X_life_on_block") + S(s, "life_gained_on_block") + _maximumLife * S(s, "recover_%_of_maximum_life_on_block") / 100.0 is > 0 and var life && Poe2PassiveStats.LifeRecoveryAllowed(s))
            foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (S(s, "mana_gained_on_block") + _maximumMana * S(s, "mana_%_gained_on_block") / 100.0 is > 0 and var mana)
            foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
        foreach (var m in RecoverWard(S(s, "recover_X_ward_on_block"), now)) yield return m;
        if (S(s, "energy_shield_gained_on_block") is > 0 and var gained) foreach (var m in RecoverShield(gained, now)) yield return m;
        // "Damage Blocked is Recouped as Mana", {0}% of it on the rune.
        if (S(s, "damage_blocked_%_recouped_as_mana") is > 0 and var share) AddRecoup(InstanceCombatPoe2.ManaPool, stopped * share / 100.0, s, now);
        // Knight's Righteous Bastion, "Gain Guard for 4 seconds equal to 25% of Damage Blocked".
        foreach (var m in GainGuard((int)(stopped * S(s, "gain_guard_equal_to_%_of_damage_blocked_on_block") / 100.0), 4, now)) yield return m;
        if (monster >= 0 && MonsterAlive(monster))
        {
            // "Enemies are Culled on Block": killed from the life culling reaches.
            if (S(s, "culling_strike_enemies_on_block") != 0 && InCullRange(monster))
                foreach (var m in Cull(monster, now, hit: false)) yield return m;
            // "Intimidate Enemies on Block for {0} second".
            else if (S(s, "intimidate_enemy_on_block_for_duration_ms") is > 0 and var ms)
                foreach (var m in IntimidateMonster(monster, ms / 1000.0, now)) yield return m;
        }
        foreach (var m in UniqueBlocked(monster, s, now)) yield return m;
    }

    // Culling Strike takes the life the hit left, the energy shield too; then what a cull gives.
    private IEnumerable<byte[]> Cull(int i, double now, bool hit = true, SkillModifiers? supports = null)
    {
        if (hit && (supports ?? HitSkillModifiers(i)) is { } by) foreach (var m in SupportsOnCull(by, i, now)) yield return m;    // before it dies: they ask for its shock
        foreach (var m in DamageMonster(i, _monsterLife[i], now, mitigated: true, hit: hit, pastShield: true, kill: true)) yield return m;
        foreach (var m in OnCull(i, now)) yield return m;
    }

    private const string FortifiedBuff = "fortified";

    /// <summary>How long Fortified still lasts after the first hit taken (KeywordPopups Fortified).</summary>
    public const double FortifiedSeconds = 4;

    private double _fortifiedLostAt = double.NegativeInfinity;

    // Fortified (KeywordPopups): "+50% to maximum Block Chance, +50% to Block Chance, doubles your Stun Threshold, and makes all Hits you
    // Block inflict Heavy Stun Buildup on you. Fortified is lost when you become Heavy Stunned, or 4 seconds after the first Hit you take
    // after gaining it. You cannot gain Fortified if you have lost it Recently." Inferred: a hit that is blocked whole is none you take.
    private IEnumerable<byte[]> Fortify(double now) => _supportBuffs.ContainsKey(FortifiedBuff) || now - _fortifiedLostAt < RecentlySeconds ? []
        : GiveFortified(double.PositiveInfinity, now);

    private IEnumerable<byte[]> GiveFortified(double seconds, double now) => GrantSupportBuff(0, FortifiedBuff, seconds, now, ("additional_block_%", 0x433u, 50),
        ("additional_maximum_block_%", 0x1e1, 50), ("stun_threshold_is_doubled", 0x6e00u, 1), ("player_is_not_inherently_immune_to_heavy_stun", 0x65e1u, 1),
        ("passive_block_does_not_prevent_heavy_stun_build_up", 0x65e2u, 1));

    // The first hit taken begins the four seconds.
    private IEnumerable<byte[]> FortifiedWasHit(double now)
    {
        if (!double.IsPositiveInfinity(_supportBuffs.GetValueOrDefault(FortifiedBuff))) return [];
        _fortifiedLostAt = now + FortifiedSeconds;
        return GiveFortified(FortifiedSeconds, now);
    }

    private void AddRecoup(byte pool, double amount, Dictionary<string, int> stats, double now)
    {
        if (amount <= 0) return;
        double seconds = RecoupSecondsRolled(Poe2PassiveStats.Recoup(stats, pool == InstanceCombatPoe2.LifePool).Seconds, stats);
        if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
        _recoup.Add(new Recoup { Pool = pool, Left = amount, PerSecond = amount / seconds });
        // "Damage taken Recouped as Life is also Recouped as Energy Shield".
        if (pool == InstanceCombatPoe2.LifePool && S(stats, "life_recoup_also_applies_to_energy_shield") != 0)
            _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.EnergyShieldPool, Left = amount, PerSecond = amount / seconds });
    }

    // "Energy Shield Recharge starts ...": the delay is over (as Convalescence's start).
    private void StartRecharge(double now)
    {
        if (now >= _lastHitAt + RechargeDelay(now)) return;
        _lastHitAt = double.NegativeInfinity;
        _rechargeFrom = now;
    }

    // The quantities of the character that a stat can count by (Poe2ConditionalStats.Row.Fixed): none may ask for the
    // summed stats, which are being made (`stats`).
    private int CharacterQuantity(string name, Dictionary<string, int> stats) => name switch
    {
        "strength" => CurrentSheet().Strength, "dexterity" => CurrentSheet().Dexterity, "intelligence" => CurrentSheet().Intelligence,
        "spirit" => SpiritMaximumWith(stats),
        "number_of_equipped_corrupted_items" => WornItems().Count(i => i is { Corrupted: true }),
        // "total Item Armour on Equipped Armour Items" (0x14263b62f: the whole hundreds of it).
        // Ours: which mods the client counts is not in the data; those that name lightning resistance, implicit ones too.
        "number_of_equipped_items_with_lightning_resistance_mods" => ItemsWithResistance("lightning"),
        "number_of_equipped_items_with_fire_resistance_mods" => ItemsWithResistance("fire"),
        "number_of_equipped_items_with_cold_resistance_mods" => ItemsWithResistance("cold"),
        // Of the worn items that have defences of their own (armour, shields), as much as each asks for with its own mods.
        "total_strength_requirement_of_equipped_armour_items" => ActiveRows.Where(row => !UnmetRows().Contains(row)).Sum(row =>
            Equipment[row].Items.FirstOrDefault() is { } worn && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { Armour: not null } type
                ? Poe2ItemProperties.Requirements(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Strength : 0),
        "base_helmet_evasion_rating" => WornDefences(Poe2Equipment.HelmRow).Evasion,
        "lowest_of_base_helmet_evasion_rating_and_armour" => WornDefences(Poe2Equipment.HelmRow) is var helm ? Math.Min(helm.Armour, helm.Evasion) : 0,
        "lowest_of_base_boots_evasion_rating_and_armour" => WornDefences(Poe2Equipment.BootsRow) is var boots ? Math.Min(boots.Armour, boots.Evasion) : 0,
        "lowest_attribute" => CurrentSheet() is var own ? Math.Min(own.Strength, Math.Min(own.Dexterity, own.Intelligence)) : 0,
        "base_gloves_armour" => WornDefences(Poe2Equipment.GlovesRow).Armour,
        "base_helmet_maximum_energy_shield" => WornDefences(Poe2Equipment.HelmRow).EnergyShield,
        "base_boots_maximum_energy_shield" => WornDefences(Poe2Equipment.BootsRow).EnergyShield,
        "base_armour_on_equipped_armour_items" => ArmourRows().Sum(row => WornDefences(row).Armour),
        "base_strength_requirement_on_equipped_boots_gloves_and_helmet" => new[] { Poe2Equipment.BootsRow, Poe2Equipment.GlovesRow, Poe2Equipment.HelmRow }.Sum(BaseStrengthRequired),
        "helmet_armour_above_evasion" => Flag(WornDefences(Poe2Equipment.HelmRow) is var h && h.Armour > h.Evasion),
        "helmet_evasion_above_armour" => Flag(WornDefences(Poe2Equipment.HelmRow) is var h && h.Evasion > h.Armour),
        "at_least_5_red_supports" => Flag(SupportsOf().Red >= 5), "at_least_5_green_supports" => Flag(SupportsOf().Green >= 5), "at_least_5_blue_supports" => Flag(SupportsOf().Blue >= 5),
        "at_least_5_supports_of_each_colour" => Flag(SupportsOf() is { Red: >= 5, Green: >= 5, Blue: >= 5 }),
        "most_supports_red" => Flag(SupportsOf() is var c && c.Red > Math.Max(c.Green, c.Blue)), "most_supports_green" => Flag(SupportsOf() is var c && c.Green > Math.Max(c.Red, c.Blue)),
        "most_supports_blue" => Flag(SupportsOf() is var c && c.Blue > Math.Max(c.Red, c.Green)),
        _ => throw new ArgumentException(name),
    };

    private int ItemsWithResistance(string type) => ActiveRows.Count(row => !UnmetRows().Contains(row) && Equipment[row].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } of
        && Poe2ItemProperties.Stats(worn.Item, of, _modTable, Poe2Uniques.Current).Any(s =>
            s.Item2 != 0 && (s.Item1 == "base_resist_all_elements_%" ||
                s.Item1.Contains(type) && s.Item1.Contains("resistance_%") && !s.Item1.Contains("penetrat"))));

    private (int Armour, int Evasion, int EnergyShield) WornDefences(byte row) =>
        !UnmetRows().Contains(row) && Equipment[row].Items.FirstOrDefault() is { } worn && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type
            ? Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) : (0, 0, 0);

    private void AddByQuantity(Dictionary<string, int> stats)
    {
        if (stats.GetValueOrDefault(Wayfarer) != 0) stats[WaypointsVisited] = _waypoints.Count;
        foreach (var (row, value) in Poe2ConditionalStats.FixedOf(stats))
            if (Poe2ConditionalStats.Adds(row, value, CharacterQuantity(row.State, stats)) is var more and not 0)
                stats[row.Plain] = stats.GetValueOrDefault(row.Plain) + more;
        if (S(stats, Poe2PassiveStats.AlternateDexterity) != 0) stats["physical_damage_reduction_rating_+%"] = S(stats, "physical_damage_reduction_rating_+%") + CurrentSheet().Dexterity / 2;
        if (S(stats, Poe2PassiveStats.AlternateIntelligence) != 0) stats["evasion_rating_+%"] = S(stats, "evasion_rating_+%") + CurrentSheet().Intelligence / 2;
    }

    private const string RegenerationPerMinion = "life_and_mana_regeneration_rate_+%_for_each_minion_in_your_presence_capped";

    // The sums a stat adds to another of the player's, conditions counted.
    private void AddFromSums(Dictionary<string, int> s, double now)
    {
        void Add(string stat, int v) { if (S(s, stat) != 0 && v != 0) s[SumsOfSums[stat]] = S(s, SumsOfSums[stat]) + v; }
        int Uncapped(Poe2DamageType type) => ResistanceSums(s, type, now).Uncapped;
        // "Armour is increased by Uncapped Fire Resistance" (combined_armour_+% 0x14272a260: one for one), and evasion by lightning's.
        Add("armour_increased_by_uncapped_fire_resistance", Uncapped(Poe2DamageType.Fire));
        Add("evasion_rating_increased_by_uncapped_lightning_resistance", Uncapped(Poe2DamageType.Lightning));
        Add("ailment_threshold_increased_by_uncapped_chaos_resistance", Uncapped(Poe2DamageType.Chaos));
        // "{0}% increased Life and Mana Regeneration Rate for each Minion in your Presence, up to a maximum of 40%".
        if (S(s, RegenerationPerMinion) is > 0 and var each && Math.Min(40, each * AlliesInPresence(now, totems: false)) is > 0 and var rate)
            foreach (string stat in new[] { "life_regeneration_rate_+%", "mana_regeneration_rate_+%" }) s[stat] = S(s, stat) + rate;
        // "Increases and Reductions to Life Regeneration Rate also apply to Mana Regeneration Rate" (0x142653330).
        Add("additive_modifiers_to_life_regeneration_also_apply_to_mana_regeneration_rate", S(s, "life_regeneration_rate_+%"));
        Add("additive_modifiers_to_mana_regeneration_also_apply_to_mana_flask_recovery_amount", S(s, "mana_regeneration_rate_+%"));   // 0x1427af5d0
        Add("additive_modifiers_to_mana_regeneration_also_apply_to_energy_shield_recharge_rate", S(s, "mana_regeneration_rate_+%"));
    }
}
