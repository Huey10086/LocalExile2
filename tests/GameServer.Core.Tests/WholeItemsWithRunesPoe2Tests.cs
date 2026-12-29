using System.Collections.Concurrent;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Whole rares with runes, soul cores and idols in their sockets, and rings, amulets and jewels with a catalyst's quality: what is
/// socketed counts beside the six modifiers, and a catalyst raises those of its tag and no others.</summary>
public partial class WholeItemsInPlayPoe2Tests
{
    // Of each class, on its bases in turn, rares with everything that fits the class in their sockets, each thing at least once.
    static IEnumerable<(Poe2Items.ItemType Type, SavedItem Item, SavedItem[] Beside)> Runed(Func<Poe2Items.ItemType, bool> of)
    {
        var guests = ItemWorldPoe2.Types.Values.Where(t => t.Socketable is not null).DistinctBy(t => t.Hash).OrderBy(t => t.Row).Select(t => t.Hash).ToList();
        foreach (var group in WholeItemsPoe2.Bases(t => ItemWorldPoe2.RowOf(t) != 0xff && t.RuneSockets > 0 && of(t)).GroupBy(t => t.ClassName))
        {
            var bases = group.Select(t => Rares(b => b.Row == t.Row, int.MaxValue).ToList()).ToList();
            var bare = bases[0][0].Item with { Mods = null, Implicits = null, Craft = null };
            var fits = guests.Where(g => WholeItemsPoe2.Lines(bare with { Craft = new SavedCraft(Sockets: [g]) }, bases[0][0].Type).Count > 0).ToList();
            var random = new Random(bases[0][0].Type.Row * 3);
            for (int k = 0; k < fits.Count; k++)
            {
                var rares = bases[k % bases.Count];
                var (type, item, beside) = rares[k / bases.Count % rares.Count];
                uint[] held = [fits[k], .. Enumerable.Range(1, type.RuneSockets!.Value - 1).Select(_ => fits[random.Next(fits.Count)])];
                yield return (type, item with { Craft = (item.Craft ?? new SavedCraft()) with { Sockets = held } }, beside);
            }
        }
    }

    // What makes one of the character's numbers of another: they are not in the sums here.
    static readonly string[] OfAnother = ["armour_+_per_1_spirit", "keystone_iron_reflexes", "gain_armour_equal_to_strength", "local_attacks_have_added_min_cold_damage_equal_to_%_of_maximum_mana",
        "evasion_rating_+%_when_on_full_life", "maximum_life_+%_final_from_caster_weapon_runic_ward_socketable", "gain_X_max_mana_per_3_armour_on_equipped_helmet", "maximum_life_+%_per_equipped_corrupted_item",
        "base_spirit_per_socketed_idol", "abyss_socketable_movement_speed_is_only_base_+%_per_15_spirit_up_to_+40%", "local_physical_damage_roll_always_min_or_max", "unique_quill_rain_damage_+%_final",
        // By the corruption of the item itself (UniqueStatsPoe2Tests), and the other idols' further modifiers (ItemStatSingleRulesPoe2Tests).
        "base_chaos_damage_resistance_%_per_equipped_corrupted_item", "local_non_fox_idols_gain_additional_socketable_mods"];
    static bool MadeOfAnother(SavedItem item, Poe2Items.ItemType type) => WholeItemsPoe2.Lines(item, type).Any(l => OfAnother.Contains(l.Id));

    static string? Numbers(Poe2Items.ItemType type, SavedItem item, SavedItem[] beside)
    {
        var expected = Expected(Character(ItemWorldPoe2.World(beside)).ToDictionary(x => x.Name, x => x.Value), [(type, item)]);
        var wrong = Character(ItemWorldPoe2.World([.. beside, item])).Where(x => Math.Abs(x.Value - expected[x.Name]) > Slack(x.Name)).Select(x => $"{x.Name} {x.Value} instead of {expected[x.Name]}").ToList();
        return wrong.Count == 0 ? null : string.Join("; ", wrong);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Runes_count_beside_the_modifiers_of_a_rare()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var runes = new ConcurrentDictionary<uint, bool>();
        int n = 0;
        Parallel.ForEach(Runed(_ => true), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            if (MadeOfAnother(c.Item, c.Type)) return;
            Interlocked.Increment(ref n);
            foreach (uint rune in c.Item.Craft!.Sockets!) runes[rune] = true;
            var wrong = new[] { WholeItemsPoe2Tests.Check(c.Item, c.Type), Numbers(c.Type, c.Item, c.Beside) }.Where(w => w is not null).ToList();
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        output.WriteLine($"{runes.Count} different ones in the sockets");
        Report(faults, n);
    }

    // ---- Three whose rule makes one of the character's numbers of another --------------------------------------------------------------

    static SavedItem Holding(Poe2Items.ItemType type, string augment, byte row, params SavedMod[] mods) => ItemWorldPoe2.Item(type, mods) with
    {
        InventoryId = ItemWorldPoe2.Inventory(row), Rarity = (byte)ItemRarity.Rare, Craft = new SavedCraft(Sockets: [ItemWorldPoe2.Types.Values.Single(t => t.Name == augment).Hash]),
    };

    // "100% increased Evasion Rating when on Full Life", "10% increased Movement Speed when on Full Life".
    [Fact]
    public void Legacy_of_Foxshade_counts_on_full_life_alone()
    {
        if (Off) return;
        var body = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { Evasion: > 0, Armour: 0, EnergyShield: 0 }).OrderByDescending(t => t.Armour!.Evasion).ThenBy(t => t.Row).First();
        var increased = ItemWorldPoe2.With(("evasion_rating_+%", 20));
        var with = ItemWorldPoe2.World([Holding(body, "Legacy of Foxshade", Poe2Equipment.BodyArmourRow, increased)]);
        var without = ItemWorldPoe2.World([ItemWorldPoe2.Item(body, [increased]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }]);
        double plain = without.PlayerEvasion(1);
        Assert.Equal(plain / 1.2 * 2.2, with.PlayerEvasion(1), 0.01);
        with.Tick(1.1);
        Assert.Equal(Nearest(110 * ((100 + Nearest(body.Armour!.MovementPercent / 100.0)) / 100f) - 100f), with.Sheet.MovementPermyriad / 100);
        with.SetPools(life: with.Sheet.MaximumLife - 1);
        with.Tick(2);
        Assert.Equal(plain, with.PlayerEvasion(2), 0.01);
        Assert.Equal(without.Sheet.MovementPermyriad, with.Sheet.MovementPermyriad);
    }

    // Boots of 30 % walk by the Spirit alone while the gaze is in them: 1 % for each whole 15.
    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(61)]
    public void Amanamus_Gaze_in_boots_walks_by_the_Spirit(int more)
    {
        if (Off) return;
        var speed = ItemWorldPoe2.With(("base_movement_velocity_+%", 30));
        var boots = Holding(ItemWorldPoe2.Plain("Boots"), "Amanamu's Gaze", Poe2Equipment.BootsRow, speed);
        var amulet = ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Amulet"), more == 0 ? [] : [ItemWorldPoe2.With(("base_spirit_from_equipment", more))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow) };
        var s = ItemWorldPoe2.World([boots, amulet]);
        Assert.Equal(ItemWorldPoe2.World([]).Sheet.Spirit + more, s.Sheet.Spirit);
        Assert.Equal(s.Sheet.Spirit / 15 * 100, s.Sheet.MovementPermyriad);
        Assert.Equal(3000, ItemWorldPoe2.World([boots with { Craft = null }, amulet]).Sheet.MovementPermyriad);
    }

    // "20% less Attack Damage", beside the bow's own 50 % attack speed.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.999999)]
    public void Legacy_of_Quill_Rain_takes_a_fifth_of_each_hit(double roll)
    {
        if (Off) return;
        var bow = ItemWorldPoe2.Plain("Bow");
        var worn = Holding(bow, "Legacy of Quill Rain", Poe2Equipment.Weapon1Row, ItemWorldPoe2.With(("local_physical_damage_+%", 100)));
        InstanceSessionPoe2 World(SavedItem item)
        {
            var s = ItemWorldPoe2.World([item], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: roll);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
            return s;
        }
        int plain = ItemWorldPoe2.Attack(World(worn with { Craft = null }), 1).Damage;
        Assert.Equal(PlainAttackPoe2.Of(2 * (roll == 0 ? bow.Weapon!.MinimumDamage : bow.Weapon!.MaximumDamage)), plain);
        Assert.Equal(plain * 0.8, ItemWorldPoe2.Attack(World(worn), 1).Damage, 1.01);     // whole points before the share and after it
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_weapons_runes_are_in_its_hits()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        var besides = new Dictionary<string, int> { ["critical_strike_chance_+%"] = -1000 };
        var none = new Dictionary<string, int>();
        Parallel.ForEach(Runed(AttacksWith), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            if (sums.ContainsKey("local_chance_to_deal_double_damage_%") || MadeOfAnother(c.Item, c.Type)) return;
            Interlocked.Increment(ref n);
            var (held, worn, hands) = Armed(c.Type, c.Item, c.Beside, sums);
            // "Damage gained as extra of a random element": any of the three is right.
            const string Random = "non_skill_base_all_damage_%_to_gain_as_random_element";
            var expected = (sums.ContainsKey(Random) ? Elements : ["fire"]).Select(e =>
            {
                var with = new Dictionary<string, int>(sums);
                with[$"non_skill_base_all_damage_%_to_gain_as_{e}"] = with.GetValueOrDefault($"non_skill_base_all_damage_%_to_gain_as_{e}") + with.GetValueOrDefault(Random);
                return AttackTypes(with, held, hands, 0.5, none, true).Values.Where(d => d > 0).ToList();
            }).Select(d => (Sum: d.Sum(), Types: d.Count)).ToList();
            int dealt = Blow(worn, 0.5, besides).Dealt;
            // Each type was rolled in whole numbers there, the sum here: up to half a point for each; and each is rounded down in the hit: under one more.
            if (expected.All(e => dealt > e.Sum + 0.5 * e.Types + 0.01 + e.Sum * 0.001 || dealt < e.Sum - 1.5 * e.Types - 0.01 - e.Sum * 0.001)) faults.Add($"{dealt} instead of {string.Join(" or ", expected.Select(e => $"{e.Sum:f1} of {e.Types} types"))}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Report(faults, n);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_catalyst_raises_the_modifiers_of_its_tag()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var raised = new ConcurrentDictionary<string, int>();
        int n = 0;
        var catalysts = WholeItemsPoe2.Catalysts.Value;
        var all = Rares(t => t.ClassName is "Ring" or "Amulet", int.MaxValue).ToList();
        // Each catalyst on four rares of a base that have a modifier of its tag, with one that has none.
        var cases = catalysts.Where(c => c.Classes.Contains("Ring")).SelectMany(catalyst => all.GroupBy(r => r.Type.Row).SelectMany(g =>
        {
            bool Has(SavedItem item) => item.Mods!.Any(m => WholeItemsPoe2.Of(m.Hash).Tags.Contains(catalyst.Tag));
            return g.Where(r => Has(r.Item)).Take(4).Concat(g.Where(r => !Has(r.Item)).Take(1)).Select((r, i) => (r.Type, r.Beside, catalyst.Tag,
                Item: r.Item with { Craft = (r.Item.Craft ?? new SavedCraft()) with { Quality = (byte)new[] { 20, 5, 13, 1, 20 }[i], QualityType = catalyst.Hash } }));
        }));
        Parallel.ForEach(cases, new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            Interlocked.Increment(ref n);
            var plain = WholeItemsPoe2.Lines(c.Item with { Craft = c.Item.Craft! with { QualityType = 0 } }, c.Type);
            if (!plain.SequenceEqual(WholeItemsPoe2.Lines(c.Item, c.Type))) raised.AddOrUpdate(c.Tag, 1, (_, v) => v + 1);
            var wrong = new[] { WholeItemsPoe2Tests.Check(c.Item, c.Type), Numbers(c.Type, c.Item, c.Beside) }.Where(w => w is not null).ToList();
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        // Minion modifiers of ordinary rings and amulets are gem levels alone, too small for a fifth more to show.
        foreach (var catalyst in catalysts.Where(c => c.Classes.Contains("Ring") && c.Tag != "minion" && !raised.ContainsKey(c.Tag))) faults.Add($"no ring or amulet of {catalyst.Tag} was raised");
        foreach (var (tag, k) in raised.OrderBy(r => r.Key, StringComparer.Ordinal)) output.WriteLine($"{tag} raised {k}");
        Report(faults, n);
    }

    [Fact]
    public void A_refined_catalyst_raises_the_modifiers_of_a_jewel()
    {
        if (Off || PresetWorldPoe2.PassiveTree.Jewels.Slots.Count == 0) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        const int Node = 36578;
        byte cell = (byte)PresetWorldPoe2.PassiveTree.Jewels.Slots.ToList().FindIndex(s => s.Node == Node);
        var faults = new ConcurrentBag<string>();
        var raised = new HashSet<string>();
        int n = 0;
        var bare = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Node]).PlayerStatBag();
        var catalysts = WholeItemsPoe2.Catalysts.Value.Where(c => c.Classes.Contains("Jewel")).ToList();
        Assert.NotEmpty(catalysts);
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => t.Name is "Ruby" or "Emerald" or "Sapphire" && Poe2Items.IsJewel(t)).DistinctBy(t => t.Hash))
        {
            var items = WholeItemsPoe2.Covering(type, WholeItemsPoe2.Rungs(type, Pools), new Random(type.Row)).ToList();
            foreach (var catalyst in catalysts)
                foreach (var item in items.Where(i => i.Mods.Any(m => WholeItemsPoe2.Of(m.Hash).Tags.Contains(catalyst.Tag))).Take(3))
                {
                    n++;
                    var saved = WholeItemsPoe2.Saved(item, type, 20, inventory: InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.TreeJewelRow)) with { X = cell };
                    saved = saved with { Craft = saved.Craft! with { QualityType = catalyst.Hash } };
                    var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Node], items: [saved]);
                    if (s.TreeJewels.Count != 1) { faults.Add("not in the tree: " + WholeItemsPoe2.Text(saved, type)); continue; }
                    var expected = new Dictionary<string, int>(bare);
                    foreach (var (id, value) in WholeItemsPoe2.Lines(saved, type)) if (!id.StartsWith("local_", StringComparison.Ordinal)) expected[id] = expected.GetValueOrDefault(id) + value;
                    raised.Add(catalyst.Tag);
                    var bag = s.PlayerStatBag();
                    var wrong = expected.Keys.Union(bag.Keys).Where(id => expected.GetValueOrDefault(id) != bag.GetValueOrDefault(id)).Select(id => $"{id} {bag.GetValueOrDefault(id)} instead of {expected.GetValueOrDefault(id)}").ToList();
                    if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(saved, type)}");
                }
        }
        output.WriteLine($"{string.Join(", ", raised.Order(StringComparer.Ordinal))} of {string.Join(", ", catalysts.Select(c => c.Tag))}");
        Report(faults, n);
    }
}
