namespace GameServer.Core.World;

/// <summary>
/// What a waystone does to the map it opens (PORTING-POE2.md wave 105). Its tier (BaseItemTypes "MapKeyTierN", Maps.Tier,
/// <see cref="Poe2Items.ItemType.WaystoneTier"/>) sets the area level: MapTiers.datc64 gives tier 1 → level 65 up to tier
/// 16 → level 80 (Tier +0, Level +4). Its mods (Mods domain 6, "Map…" rows; spawn tags map_key_low / medium / high /
/// highest) carry, beside their own effect, the map's rewards as stats; the ones the server applies:
/// <list type="bullet">
/// <item>map_item_drop_quantity_+% (any suffix; …_final_from_map multiplies): increased item quantity of the map's drops;</item>
/// <item>map_item_drop_rarity_+% (…_final_from_map multiplies): increased item rarity;</item>
/// <item>map_pack_size_+% (also …_final_from_map): more monsters (the server spreads that many more pack monsters);</item>
/// <item>map_number_of_magic_packs_+%, map_number_of_rare_packs_+% and map_number_of_magic_and_rare_packs_+%…: each
/// pack's chance to be magic or rare;</item>
/// <item><see cref="MonsterStatOf"/>: elemental penetration and lower resistances, which every monster of the map has;</item>
/// <item>map_map_item_drop_chance_+% (…_final_from_map): that many more waystones among a kill's items (<see cref="Poe2Drops.Roll"/>);</item>
/// <item>map_monster_potency_+% and its …_final_from_map multiplier: the monsters' effectiveness
/// (<see cref="Poe2MonsterEffectiveness"/>), which the session applies to every monster of the map.</item>
/// </list>
/// A …_final_from_map stat multiplies the plain one of its name. The client's calculator does so for the potency; for the
/// others it is inferred from the name.
/// </summary>
public static class Poe2Waystones
{
    /// <summary>The area level of each tier (MapTiers); without the table, 64 + tier.</summary>
    public sealed record Tiers(IReadOnlyDictionary<int, int> Levels)
    {
        public static readonly Tiers Default = new(Enumerable.Range(1, 16).ToDictionary(t => t, t => 64 + t));

        public int LevelOf(int tier) => Levels.TryGetValue(tier, out int level) ? level : 64 + Math.Clamp(tier, 1, 16);
    }

    /// <summary>A map opened with a waystone: the tier, the area level and the rewards its mods add (percent).</summary>
    public sealed record MapRun(int Tier, int AreaLevel, int ItemQuantity = 0, int ItemRarity = 0, int PackSize = 0,
        int MagicPacks = 0, int RarePacks = 0, int WaystoneChance = 0, int MonsterPotency = 0,
        IReadOnlyDictionary<string, int>? MonsterStats = null) : Accounts.SavedPart
    {
        /// <summary><see cref="AreaLevel"/> as the messages and the monster tables take it (1 to 100).</summary>
        public byte Level => (byte)Math.Clamp(AreaLevel, 1, 100);

        /// <summary>The map's monsters' rarity rules with this run's magic and rare pack increases.</summary>
        public Poe2MonsterRarity.AreaRules? Adjust(Poe2MonsterRarity.AreaRules? rules) => rules is null || (MagicPacks == 0 && RarePacks == 0)
            ? rules
            : rules with
            {
                MagicChance = Scale(rules.MagicChance, MagicPacks), RareChance = Scale(rules.RareChance, RarePacks),
                MagicPacks = rules.MagicPacks * Math.Max(0, 100 + MagicPacks) / 100.0,
            };

        /// <summary>How many walkable cells the pack spread counts, so that it places <see cref="PackSize"/> percent more.</summary>
        public int PackCells(int walkableCells) => (int)Math.Min(int.MaxValue, (long)walkableCells * Math.Max(0, 100 + PackSize) / 100);

        /// <summary>What the map's modifiers add to a stat of each of its monsters.</summary>
        public int MonsterStat(string stat) => MonsterStats?.GetValueOrDefault(stat) ?? 0;

        static int Scale(int chance, int percent) => (int)Math.Clamp((long)chance * Math.Max(0, 100 + percent) / 100, 0, 10000);

        public string Describe() =>
            $"tier {Tier} (area level {AreaLevel}), item quantity +{ItemQuantity}%, item rarity +{ItemRarity}%, pack size +{PackSize}%, " +
            $"magic packs +{MagicPacks}%, rare packs +{RarePacks}%, waystone chance +{WaystoneChance}%, monster potency +{MonsterPotency}%";
    }

    /// <summary>The map stats that are a stat of the map's monsters, under the monster's own name for it. Inferred from the names: the
    /// server's own translation is not in the client.</summary>
    public static readonly IReadOnlyDictionary<string, string> MonsterStatOf = new Dictionary<string, string>
    {
        ["map_monsters_penetrate_elemental_resistances_%"] = "base_penetrate_elemental_resistances_%",
        ["map_monsters_reduce_enemy_fire_resistance_%"] = "base_reduce_enemy_fire_resistance_%",
        ["map_monsters_reduce_enemy_cold_resistance_%"] = "base_reduce_enemy_cold_resistance_%",
        ["map_monsters_reduce_enemy_lightning_resistance_%"] = "base_reduce_enemy_lightning_resistance_%",
        ["map_monsters_reduce_enemy_chaos_resistance_%"] = "base_reduce_enemy_chaos_resistance_%",
        ["map_monsters_additional_strength_ratio_%_for_armour"] = "monster_additional_strength_ratio_%_for_armour",
        ["map_monsters_additional_dexterity_ratio_%_for_evasion"] = "monster_additional_dexterity_ratio_%_for_evasion",
    };

    /// <summary>The run a waystone of <paramref name="tier"/> with these stats (Stats Ids and rolled values, from its mods)
    /// opens.</summary>
    public static MapRun Run(int tier, IEnumerable<(string Stat, int Value)> stats, Tiers? tiers = null)
    {
        var sums = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int>? monsters = null;
        foreach (var (stat, value) in stats)
        {
            sums[stat] = sums.GetValueOrDefault(stat) + value;
            if (MonsterStatOf.TryGetValue(stat, out var own)) (monsters ??= [])[own] = monsters.GetValueOrDefault(own) + value;
        }
        // By their whole names: the client has others that go on with a condition or a count (…_in_unidentified_areas,
        // …_if_possessed, …_per_atlas_notable_passive_allocated), which are not every map's.
        int Of(string stat) => sums.GetValueOrDefault(stat);
        int Both(string stat) => Poe2MonsterEffectiveness.Combine(Of(stat), Of(stat + "_final_from_map"));
        int Packs(string stat) => Poe2MonsterEffectiveness.Combine(
            Of(stat) + Of("map_number_of_magic_and_rare_packs_+%_and_rare_monster_modifiers_chance_%"),
            Of("map_number_of_magic_and_rare_packs_+%_final_and_rare_monster_modifiers_chance_+%_final_from_map"));
        tier = Math.Clamp(tier, 1, 16);
        return new MapRun(tier, (tiers ?? Tiers.Default).LevelOf(tier), Both("map_item_drop_quantity_+%"), Both("map_item_drop_rarity_+%"),
            Both("map_pack_size_+%"), Packs("map_number_of_magic_packs_+%"), Packs("map_number_of_rare_packs_+%"),
            Both("map_map_item_drop_chance_+%"), Both("map_monster_potency_+%"), monsters);
    }

    /// <summary>The stats of an item's mods as the mod table names them (each mod's stats in order, with its values).</summary>
    public static IEnumerable<(string Stat, int Value)> StatsOf(IEnumerable<GameServer.Core.Protocol.Instance.ItemMod> mods, Poe2ModTable? table)
    {
        if (table is null) yield break;
        foreach (var mod in mods)
        {
            if (table.ByHash(mod.Hash) is not { } row) continue;
            for (int i = 0; i < row.Stats.Count && i < mod.Values.Count; i++) yield return (row.Stats[i].Id, mod.Values[i]);
        }
    }
}
