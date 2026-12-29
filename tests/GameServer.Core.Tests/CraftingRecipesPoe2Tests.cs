using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;
using Project = GameServer.Core.Tests.CraftingProjectsPoe2Tests.Project;

namespace GameServer.Core.Tests;

/// <summary>One crafting recipe a test, with the client's own messages on the real 1.0 tables. After every step: which modifiers
/// stayed as they were, which went and which came; the new ones' pool, tier and level limits; the item's limits of prefixes and
/// suffixes; and what the worn item gives the character. That is worked out here from the rows of the modifiers, the base and the
/// runes, not with the server's own item code.</summary>
[Collection(SharedState.Name)]
public class CraftingRecipesPoe2Tests : SharedState
{
    const string Transmute = "CurrencyUpgradeToMagic", Augment = "CurrencyAddModToMagic", Regal = "CurrencyUpgradeMagicToRare",
        Exalt = "CurrencyAddModToRare", Chaos = "CurrencyRerollRare", Annul = "CurrencyRemoveMod", Divine = "CurrencyModValues",
        Fracture = "CurrencyFractureRare", Vaal = "CurrencyCorrupt", Artificer = "CurrencyAddEquipmentSocket", Rune = "Metadata/Items/SoulCores/";
    static bool Ready => ItemWorldPoe2.Ready;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));

    readonly ITestOutputHelper _output;
    public CraftingRecipesPoe2Tests(ITestOutputHelper output)
    {
        _output = output;
        if (Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques;
    }

    // The lowest modifier level of an orb of each grade (TieredCurrency): 1 the plain one, 2 Greater, 3 Perfect.
    static int Least(string orb) => orb switch
    {
        "CurrencyUpgradeToMagic2" or "CurrencyAddModToMagic2" => 44, "CurrencyUpgradeToMagic3" or "CurrencyAddModToMagic3" => 70,
        "CurrencyUpgradeMagicToRare2" or "CurrencyAddModToRare2" or "CurrencyRerollRare2" => 35,
        "CurrencyUpgradeMagicToRare3" or "CurrencyAddModToRare3" or "CurrencyRerollRare3" => 50, _ => 0,
    };

    // The best base of the class for the item level: weapons and armour without an implicit stat, jewellery and belts with theirs,
    // but none that moves the limits of prefixes and suffixes.
    static Poe2Items.ItemType Base(string className, int level) => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className
        && Poe2Items.IsGeneralGearBase(t) && t.DropLevel <= level && ItemRecord.CanSerialize(t.Components)
        && (t.Implicits ?? []).All(i => className is "Ring" or "Amulet" or "Belt" ? i.Stats.All(s => !s.Id.EndsWith("_allowed_+", StringComparison.Ordinal)) : i.Stats.Length == 0))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];
    static bool Same(ItemMod a, ItemMod b) => a.Hash == b.Hash && a.Flags == b.Flags && a.Section == b.Section && a.Values.SequenceEqual(b.Values);
    static int Nearest(double v) => (int)Math.Floor(v + 0.5);

    sealed class Recipe(ITestOutputHelper log, Poe2Items.ItemType type, int level, int seed)
    {
        public readonly Project P = new(log, type, level, seed);
        public ItemRecord Item => P.Item;
        public int Steps { get; private set; }
        public int Count(string kind) => Explicits(Item).Count(m => Mods.KindOf(m) == kind);

        /// <summary>One step that works: so many explicit modifiers go and come, the others stay to the last value.</summary>
        public List<ItemMod> Step(Func<bool> act, int gone = 0, int come = 0, int least = 0, string? kind = null, string source = Poe2ModTable.Regular, bool values = false)
        {
            var before = Item;
            Assert.True(act());
            Steps++;
            var after = Item;
            var (had, have) = (Explicits(before), Explicits(after));
            // The Divine Orb and the fracture keep the modifiers and change their values or flags.
            bool Stays(ItemMod a, ItemMod b) => values ? a.Hash == b.Hash : Same(a, b);
            var came = have.Where(m => !had.Any(h => Stays(h, m))).ToList();
            var went = had.Where(m => !have.Any(h => Stays(h, m))).ToList();
            // A roll can bring back what it took, value for value, in the same place when that was the last. That the orb worked is in act.
            if (!(gone > 0 && come > 0 && went.Count == gone - 1 && came.Count == come - 1)) Assert.Equal((gone, come), (went.Count, came.Count));
            Assert.Equal((before.ItemLevel, before.TypeHash), (after.ItemLevel, after.TypeHash));
            foreach (var m in came)
            {
                var row = Mods.ByHash(m.Hash)!;
                Assert.Equal(source, row.Source);
                if (kind is not null) Assert.Equal(kind, row.Kind);
                if ((m.Flags & ItemMod.CraftedFlag) == 0) Tier(row, least);
            }
            foreach (var m in have)
            {
                var row = Mods.ByHash(m.Hash)!;
                Assert.Equal(row.Stats.Count, m.Values.Count);
                Assert.All(row.Stats.Zip(m.Values), s => Assert.InRange(s.Second, Math.Min(s.First.Min, s.First.Max), Math.Max(s.First.Min, s.First.Max)));
            }
            int most = after.Rarity switch { ItemRarity.Magic => 1, ItemRarity.Rare => 3, _ => 0 };
            Assert.InRange(Count(Poe2ModTable.Prefix), 0, most);
            Assert.InRange(Count(Poe2ModTable.Suffix), 0, most);
            Worn();
            return came;
        }

        /// <summary>A step the rules refuse changes nothing (<see cref="Project.Use"/> compares the item).</summary>
        public void Refused(string currency, params string[] omens) => Assert.False(P.Use(currency, omens), currency);

        // A new regular modifier: the base can have it, its level is at most the item's, and not under the orb's minimum while the
        // type of modifier has a tier from there to the item level.
        void Tier(Poe2ModTable.Mod row, int least)
        {
            var tags = Poe2ModTable.TagsOf(type);
            if (row.Source != Poe2ModTable.Regular) return;
            Assert.True(Poe2ModTable.Weight(row, tags) > 0, row.Id);
            Assert.InRange(row.Level, 1, level);
            var tiers = Mods.Mods.Where(m => m.Source == row.Source && m.Kind == row.Kind && m.Type == row.Type && m.Domain == row.Domain && Poe2ModTable.Weight(m, tags) > 0 && m.Level <= level).ToList();
            log.WriteLine($"    {row.Id}: level {row.Level}, tier {tiers.Count(m => m.Level > row.Level) + 1} of {tiers.Count} at item level {level}");
            if (row.Level < least) Assert.DoesNotContain(tiers, m => m.Level > row.Level);
        }

        // ---- what the item gives ----

        // The item's stats by their names: each modifier's row and values, a catalyst's quality on the modifiers of its kind, and what
        // each rune says of this class of item.
        Dictionary<string, int> Stats()
        {
            var sum = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var m in Item.Mods)
            {
                var row = Mods.ByHash(m.Hash);
                var ids = row?.Stats.Select(s => s.Id) ?? type.Implicits!.First(i => i.Hash == m.Hash).Stats.Select(s => s.Id);
                int more = m.Section != ModSection.Enchant && Item.QualityType is { } q && row?.ModTags?.Contains(q.Tag) == true ? Item.Quality : 0;
                foreach (var (id, value) in ids.Zip(m.Values)) sum[id] = sum.GetValueOrDefault(id) + (int)Math.Truncate(value * (100 + more) / 100.0);
            }
            string broad = type.Weapon is not null ? "Martial Weapon" : "Armour";
            foreach (var s in Item.Sockets)
                if (s.Gem is { } gem)
                    foreach (var e in ItemWorldPoe2.Types.Values.First(t => t.Hash == gem.TypeHash).Socketable!.Effects.Where(e => e.Category == broad || e.Category == "All" || e.ItemClasses.Contains(type.ItemClass!.Value)))
                        foreach (var stat in e.Stats) sum[stat.Id] = sum.GetValueOrDefault(stat.Id) + stat.Value;
            return sum;
        }

        static readonly Lazy<InstanceSessionPoe2> Bare = new(() => ItemWorldPoe2.World([], CharacterClass.Ranger));

        SavedItem Saved(uint inventory) => P.S.SavedItems.Single(i => i.TypeHash == type.Hash && i.InventoryId == ItemWorldPoe2.Main) with { InventoryId = inventory, X = 0, Y = 0 };

        /// <summary>The character with the item on: every stat, the numbers of the character panel, and for a melee weapon the damage
        /// its own attack deals.</summary>
        public void Worn()
        {
            byte row = ItemWorldPoe2.RowOf(type);
            if (row == 0xff) return;
            var stats = Stats();
            int Of(string id) => stats.GetValueOrDefault(id);
            var s = ItemWorldPoe2.World([Saved(ItemWorldPoe2.Inventory(row))], CharacterClass.Ranger, craftingData: Loaded.Value, monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
            Assert.Single(s.Worn[row]);

            var bag = new Dictionary<string, int>(Bare.Value.PlayerStatBag(), StringComparer.Ordinal);
            foreach (var (id, value) in stats) if (!id.StartsWith("local_", StringComparison.Ordinal)) bag[id] = bag.GetValueOrDefault(id) + value;
            Assert.Equal(bag.OrderBy(x => x.Key, StringComparer.Ordinal), s.PlayerStatBag().OrderBy(x => x.Key, StringComparer.Ordinal));

            int Defence(int own, string flat, params string[] increased) => WholeItemsPoe2.Client(own + Of(flat), Item.Quality, increased.Sum(Of));
            const string All = "local_armour_and_evasion_and_energy_shield_+%", AE = "local_armour_and_evasion_+%", AS = "local_armour_and_energy_shield_+%", ES = "local_evasion_and_energy_shield_+%";
            var a = type.Armour;
            int armour = a is null ? 0 : Defence(a.Armour, "local_base_physical_damage_reduction_rating", "local_physical_damage_reduction_rating_+%", AE, AS, All),
                evasion = a is null ? 0 : Defence(a.Evasion, "local_base_evasion_rating", "local_evasion_rating_+%", AE, ES, All),
                shield = a is null ? 0 : Defence(a.EnergyShield, "local_energy_shield", "local_energy_shield_+%", AS, ES, All),
                ward = a is null ? 0 : Defence(a.Ward, "local_ward", "local_ward_+%");
            bool body = row == Poe2Equipment.BodyArmourRow, helm = row == Poe2Equipment.HelmRow;
            var charm = s.Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.CharmSlots);
            // The sheet's own arithmetic is the client's (its vectors are PassiveTree's tests); what goes into it is worked out here.
            var expected = Poe2CharacterStats.For(Poe2Classes.Of(CharacterClass.Ranger), 100, [
                .. bag.Select(x => (x.Key, 0u, x.Value)),
                ("armour", armour == 0 ? 0 : Poe2CharacterStats.Armour, armour), ("evasion_rating", evasion == 0 ? 0 : Poe2CharacterStats.EvasionRating, evasion),
                ("base_maximum_energy_shield", 0, shield), (Poe2CharacterStats.BaseWardStat, 0, ward),
                (Poe2CharacterStats.HelmetArmour, 0, helm ? armour : 0), (Poe2CharacterStats.BodyArmourArmour, 0, body ? armour : 0),
                (Poe2Spirit.BodyArmourEvasion, 0, body ? evasion : 0), (Poe2Spirit.BodyArmourEnergyShield, 0, body ? shield : 0),
                (Poe2Spirit.CorruptedItems, 0, Item.Corrupted ? 1 : 0), (Poe2CharacterStats.ArmourMovementStat, 0, a?.MovementPercent ?? 0),
                .. charm.Select(x => ("virtual_num_charm_slots", x.Key, x.Value))]);
            // A belt has the slots it names, or one.
            int slots = type.ClassName == "Belt" ? (Of("local_charm_slots") is not 0 and var own ? own : 1) + Of("local_additional_charm_slots") : 0;
            Assert.Equal(Math.Min(3, slots + Of("num_charm_slots")), charm.Sum(x => x.Value));
            // The levels it adds to gems go to the client beside the sheet, each by the key of its GemTags row (InstanceSessionPoe2.GearSkills.cs).
            var levels = Poe2GemLevelStats.Of(PresetWorldPoe2.Gems.ClientTables);
            var added = bag.Where(x => x.Value != 0 && levels.Key(x.Key) != 0).Select(x => (levels.Key(x.Key), x.Value));
            Assert.Equal(expected.Stats.Concat(added).OrderBy(x => x.Item1), s.Sheet.Stats.OrderBy(x => x.Key));

            if (type.Weapon is not { } w || type.ClassName is not ("One Hand Mace" or "Two Hand Mace" or "Spear" or "Warstaff")) return;
            int High(string damage) => Of($"local_maximum_added_{damage}_damage");
            double physical = WholeItemsPoe2.Client(w.MaximumDamage + High("physical"), Item.Quality, Of("local_physical_damage_+%")),
                elemental = High("fire") + High("cold") + High("lightning"), chaos = High("chaos");
            // "Gain {0}% of Damage as Extra Physical Damage" counts all of it; "increased Elemental Damage with Attacks" the elements alone, each
            // in whole points as the client's calculator rounds each type (Poe2OffenceCalc.Round).
            int with = 100 + Of("elemental_damage_with_attack_skills_+%");
            // The attack deals its share of it, by the character's level.
            double share = PlainAttackPoe2.Share(type, 100);
            int most = Nearest((physical + (physical + elemental + chaos) * Of("non_skill_base_all_damage_%_to_gain_as_physical") / 100) * share)
                + new[] { "fire", "cold", "lightning" }.Sum(e => Nearest(High(e) * share * with / 100)) + Nearest(chaos * share);
            Assert.Equal(most, ItemWorldPoe2.Attack(s, 1).Damage);
        }

        /// <summary>The finished item put on with the client's own clicks: the same character as with it worn at the login.</summary>
        public void PutOn()
        {
            byte row = ItemWorldPoe2.RowOf(type);
            var worn = ItemWorldPoe2.World([Saved(ItemWorldPoe2.Inventory(row))], CharacterClass.Ranger, craftingData: Loaded.Value);
            var s = ItemWorldPoe2.World([Saved(ItemWorldPoe2.Main)], CharacterClass.Ranger, craftingData: Loaded.Value);
            Assert.True(ItemWorldPoe2.PutOn(s, type.Hash, row, 1));
            Assert.Equal(worn.Sheet.Stats.OrderBy(x => x.Key), s.Sheet.Stats.OrderBy(x => x.Key));
            Assert.Equal(worn.PlayerStatBag().OrderBy(x => x.Key, StringComparer.Ordinal), s.PlayerStatBag().OrderBy(x => x.Key, StringComparer.Ordinal));
            ItemWorldPoe2.TakeOff(s, row, 2);
            Assert.Equal(Bare.Value.Sheet.Stats.OrderBy(x => x.Key), s.Sheet.Stats.OrderBy(x => x.Key));
        }

        /// <summary>White to magic to rare with so many modifiers, by orbs of a grade ("", "2", "3").</summary>
        public void Rare(int modifiers, string grade = "")
        {
            Step(() => P.Use(Transmute + grade), come: 1, least: Least(Transmute + grade));
            Step(() => P.Use(Augment + grade), come: 1, least: Least(Augment + grade));
            Step(() => P.Use(Regal + grade), come: 1, least: Least(Regal + grade));
            Assert.Equal(ItemRarity.Rare, Item.Rarity);
            while (Explicits(Item).Count < modifiers) Step(() => P.Use(Exalt + grade), come: 1, least: Least(Exalt + grade));
        }
    }

    // ---- the recipes ----

    /// <summary>What a player does with the first orbs: item levels of the campaign and the endgame, plain, Greater and Perfect.</summary>
    [Theory]
    [InlineData("One Hand Mace", 4, "")]
    [InlineData("One Hand Mace", 45, "2")]
    [InlineData("Two Hand Mace", 82, "3")]
    [InlineData("Spear", 20, "")]
    [InlineData("Warstaff", 60, "2")]
    [InlineData("Bow", 33, "")]
    [InlineData("Wand", 82, "3")]
    [InlineData("Body Armour", 8, "")]
    [InlineData("Helmet", 50, "2")]
    [InlineData("Gloves", 82, "3")]
    [InlineData("Boots", 25, "")]
    [InlineData("Ring", 16, "")]
    [InlineData("Amulet", 75, "2")]
    [InlineData("Belt", 82, "3")]
    public void White_to_a_rare_with_six_modifiers(string className, int level, string grade)
    {
        if (!Ready) return;
        for (int seed = 1; seed <= 4; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Worn();
            r.Refused(Regal);
            r.Rare(6, grade);
            Assert.Equal((3, 3), (r.Count(Poe2ModTable.Prefix), r.Count(Poe2ModTable.Suffix)));
            r.Refused(Exalt + grade);
            r.Step(() => r.P.Use(Chaos + grade), gone: 1, come: 1, least: Least(Chaos + grade));
            r.Step(() => r.P.Use(Annul), gone: 1);
            r.Step(() => r.P.Use(Exalt), come: 1);
            r.Step(() => r.P.Use(Divine), values: true);
            r.PutOn();
        }
    }

    /// <summary>A magic item to a rare one with the essence's modifier, and a Perfect Essence in place of a modifier of a rare one.</summary>
    [Theory]
    [InlineData("Body Armour", 12, "CurrencyLesserEssenceLife")]
    [InlineData("Boots", 40, "CurrencyEssenceFireResist")]
    [InlineData("Ring", 65, "CurrencyGreaterEssenceMana")]
    [InlineData("Two Hand Mace", 30, "CurrencyEssencePhysical")]
    [InlineData("Ring", 82, "CurrencyPerfectEssenceMana")]
    [InlineData("Body Armour", 82, "CurrencyPerfectEssenceLife")]
    [InlineData("One Hand Mace", 82, "CurrencyPerfectEssencePhysical")]
    [InlineData("Belt", 82, "CurrencyPerfectEssenceFireResist")]
    public void An_essence_gives_its_modifier(string className, int level, string essence)
    {
        if (!Ready) return;
        string? named = Loaded.Value.Essences.Single(e => e.Id.EndsWith("/" + essence, StringComparison.Ordinal)).Mods.Single(m => m.Classes.Contains(className)).Mod;
        for (int seed = 11; seed <= 13; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            bool perfect = essence.Contains("Perfect", StringComparison.Ordinal);
            r.Refused(essence);
            if (perfect) r.Rare(4);
            else r.Step(() => r.P.Use(Transmute), come: 1);
            string source = Mods.ById(named!)!.Source;
            // On a magic item with a modifier of the essence's own family there is no room for it.
            var one = Mods.ByHash(Explicits(r.Item)[0].Hash)!;
            if (!perfect && one.Families.Intersect(Mods.ById(named!)!.Families).Any()) { r.Refused(essence); continue; }
            var came = r.Step(() => r.P.Use(essence), gone: perfect ? 1 : 0, come: 1, source: source).Single();
            Assert.Equal((named, ItemMod.CraftedFlag), (Mods.ByHash(came.Hash)!.Id, came.Flags & ItemMod.CraftedFlag));
            Assert.Equal(ItemRarity.Rare, r.Item.Rarity);
            r.Refused(essence);
            while (Explicits(r.Item).Count < 6) r.Step(() => r.P.Use(Exalt), come: 1);
            r.PutOn();
        }
    }

    /// <summary>The omens a player lays beside an orb to steer it: the kind that comes, the kind that goes, two at a time, the lowest.</summary>
    [Theory]
    [InlineData("Ring", 82)]
    [InlineData("Helmet", 60)]
    [InlineData("Two Hand Mace", 45)]
    public void Orbs_with_their_omens(string className, int level)
    {
        if (!Ready) return;
        for (int seed = 21; seed <= 24; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Step(() => r.P.Use(Transmute), come: 1);
            r.Step(() => r.P.Use(Regal, Poe2Crafting.OmenSinistralCoronation), come: 1, kind: Poe2ModTable.Prefix);
            while (r.Count(Poe2ModTable.Prefix) < 3) r.Step(() => r.P.Use(Exalt, Poe2Crafting.OmenSinistralExaltation), come: 1, kind: Poe2ModTable.Prefix);
            r.Refused(Exalt, Poe2Crafting.OmenSinistralExaltation);
            while (r.Count(Poe2ModTable.Suffix) > 0) r.Step(() => r.P.Use(Annul, Poe2Crafting.OmenDextralAnnulment), gone: 1);
            r.Step(() => r.P.Use(Exalt, Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.OmenDextralExaltation), come: 2, kind: Poe2ModTable.Suffix);
            r.Step(() => r.P.Use(Exalt), come: 1, kind: Poe2ModTable.Suffix);
            // Whittling: the modifier of the lowest level goes.
            var had = Explicits(r.Item);
            int lowest = had.Min(m => Mods.ByHash(m.Hash)!.Level);
            r.Step(() => r.P.Use(Chaos, Poe2Crafting.OmenWhittling), gone: 1, come: 1);
            Assert.Equal(lowest, Mods.ByHash(had.Single(m => !Explicits(r.Item).Any(h => Same(h, m))).Hash)!.Level);
            r.Step(() => r.P.Use(Chaos, Poe2Crafting.OmenSinistralErasure), gone: 1, come: 1, kind: Poe2ModTable.Prefix);
            r.Step(() => r.P.Use(Annul, Poe2Crafting.OmenGreaterAnnulment), gone: 2);
            r.PutOn();
        }
    }

    /// <summary>A bone, the Well of Souls and the option taken: on an item with room, and on a full one in place of a modifier.</summary>
    [Theory]
    [InlineData("Boots", 40, 4, "AbyssalBenchTicketArmourLow")]
    [InlineData("Body Armour", 82, 6, "AbyssalBenchTicketArmourHigh")]
    [InlineData("One Hand Mace", 70, 5, "AbyssalBenchTicketWeapon")]
    [InlineData("Ring", 82, 5, "AbyssalBenchTicketJewelleryHigh")]
    public void Desecrated_and_revealed(string className, int level, int modifiers, string bone)
    {
        if (!Ready) return;
        for (int seed = 31; seed <= 33; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Rare(modifiers);
            var veiled = r.Step(() => r.P.Use(bone), gone: modifiers == 6 ? 1 : 0, come: 1, source: "veiled").Single();
            r.Refused(bone);
            string kind = Mods.KindOf(veiled)!;
            var before = Explicits(r.Item);
            var chosen = r.P.Reveal(seed % 3);
            var row = Mods.ByHash(chosen.Hash)!;
            Assert.Equal(kind, row.Kind);
            Assert.True(row.Level <= level, row.Id);
            if (bone.EndsWith("High", StringComparison.Ordinal) && row.Source == Poe2ModTable.Regular && row.Level < 40)
                Assert.DoesNotContain(Mods.Mods, m => m.Type == row.Type && m.Kind == row.Kind && m.Source == row.Source && m.Domain == row.Domain
                    && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(r.P.Type)) > 0 && m.Level > row.Level && m.Level <= level);
            Assert.Equal(before.Count, Explicits(r.Item).Count);
            Assert.All(before.Where(m => !Same(m, veiled)), m => Assert.Contains(Explicits(r.Item), h => Same(h, m)));
            r.Worn();
            // Omen of Light: the Orb of Annulment takes the desecrated one and no other.
            r.Step(() => r.P.Use(Annul, Poe2Crafting.OmenLight), gone: 1);
            Assert.DoesNotContain(Explicits(r.Item), m => m.Hash == chosen.Hash);
            r.PutOn();
        }
    }

    /// <summary>The fractured modifier outlives everything that takes modifiers.</summary>
    [Theory]
    [InlineData("Gloves", 82)]
    [InlineData("Amulet", 45)]
    [InlineData("Spear", 68)]
    public void Fractured_and_rolled_around(string className, int level)
    {
        if (!Ready) return;
        for (int seed = 41; seed <= 43; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Rare(3);
            r.Refused(Fracture);                                             // four modifiers at least
            r.Step(() => r.P.Use(Exalt), come: 1);
            r.Step(() => r.P.Use(Fracture), values: true);
            Assert.Equal(1, r.Item.FracturedCount);
            var locked = Explicits(r.Item)[0];
            bool There() => Explicits(r.Item).Any(m => m.Hash == locked.Hash && m.Values.SequenceEqual(locked.Values));
            r.Refused(Fracture);
            for (int i = 0; i < 12; i++) { r.Step(() => r.P.Use(Chaos), gone: 1, come: 1); Assert.True(There()); }
            r.Step(() => r.P.Use(Divine), values: true);
            Assert.True(There());
            while (Explicits(r.Item).Count > 1) { r.Step(() => r.P.Use(Annul), gone: 1); Assert.True(There()); }
            r.Refused(Annul);
            Assert.Equal(1, r.Item.FracturedCount);
            r.PutOn();
        }
    }

    /// <summary>Sockets to the base's limit, a rune in each and another in the first one's place, and quality to 20 %.</summary>
    [Theory]
    [InlineData("Body Armour", 82, 2, "CurrencyArmourQuality", "RuneLife", "RuneFire")]
    [InlineData("Helmet", 30, 1, "CurrencyArmourQuality", "RuneManaLesser", "RuneColdLesser")]
    [InlineData("Boots", 65, 1, "CurrencyArmourQuality", "RuneEnhanceGreater", "RuneLightningGreater")]
    [InlineData("Two Hand Mace", 82, 2, "CurrencyWeaponQuality", "RuneFire", "RuneEnhance")]
    [InlineData("One Hand Mace", 10, 1, "CurrencyWeaponQuality", "RuneColdLesser", "RuneEnhanceLesser")]
    [InlineData("Spear", 50, 1, "CurrencyWeaponQuality", "RuneLightning", "RuneFire")]
    public void Sockets_with_runes_and_quality(string className, int level, int sockets, string quality, string first, string second)
    {
        if (!Ready) return;
        for (int seed = 51; seed <= 52; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            sockets = Math.Max(sockets, className == "Spear" ? Poe2ItemProperties.MaxRuneSockets(r.P.Type) : 0);
            r.Rare(5);
            for (int i = 0; i < sockets; i++) r.Step(() => r.P.Use(Artificer));
            r.Refused(Artificer);
            Assert.Equal(sockets, r.Item.Sockets.Count);
            for (int i = 0; i < sockets; i++) { int at = i; r.Step(() => r.P.Rune(Rune + first, at)); }
            Assert.False(r.P.Rune(Rune + first, 0));
            r.Step(() => r.P.Rune(Rune + second, 0));
            Assert.Equal(ItemWorldPoe2.Types[Rune + second].Hash, r.Item.Sockets[0].Gem!.TypeHash);
            int n = 0;
            for (int had = r.Item.Quality; had < 20; had = r.Item.Quality) { r.Step(() => r.P.Use(quality)); Assert.True(r.Item.Quality > had); n++; }
            Assert.Equal(20, r.Item.Quality);
            r.Refused(quality);
            _output.WriteLine($"{n} of {quality} at item level {level}");
            r.PutOn();
        }
    }

    /// <summary>A ring's catalyst quality raises the modifiers of its kind on the character, and an Exalted Orb with the omen spends it.</summary>
    [Theory]
    [InlineData("Ring", 82, "CurrencyJewelleryQualityLife")]
    [InlineData("Amulet", 60, "CurrencyJewelleryQualityMana")]
    public void Catalysts_and_their_omen(string className, int level, string catalyst)
    {
        if (!Ready) return;
        for (int seed = 61; seed <= 64; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Rare(5);
            while (r.Item.Quality < 20) r.Step(() => r.P.Use(catalyst));
            r.Refused(catalyst);
            r.Step(() => r.P.Use(Exalt, Poe2Crafting.OmenCatalysing), come: 1);
            Assert.Equal(0, r.Item.Quality);
            r.PutOn();
        }
    }

    /// <summary>The Vaal Orb last: each of its outcomes comes up, the character has what the item then says, and nothing works on it after.</summary>
    [Theory]
    [InlineData("Body Armour", 82)]
    [InlineData("One Hand Mace", 40)]
    [InlineData("Ring", 70)]
    public void Corrupted_at_the_end(string className, int level)
    {
        if (!Ready) return;
        var outcomes = new HashSet<string>();
        for (int seed = 71; seed <= 94; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            r.Rare(5);
            var before = r.Item;
            Assert.True(r.P.Use(Vaal));
            Assert.True(r.Item.Corrupted);
            var had = Explicits(before);
            int stayed = Explicits(r.Item).Count(m => had.Any(h => Same(h, m)));
            int enchants = r.Item.Mods.Count(m => m.Section == ModSection.Enchant), more = r.Item.Sockets.Count - before.Sockets.Count;
            string outcome = enchants > 0 ? "enchantment" : more > 0 ? "socket" : stayed < had.Count ? "modifiers" : "nothing";
            outcomes.Add(outcome);
            // One outcome at a time.
            Assert.Equal(1, (enchants > 0 ? 1 : 0) + (more > 0 ? 1 : 0) + (stayed < had.Count ? 1 : 0) + (outcome == "nothing" ? 1 : 0));
            Assert.Equal(had.Count, Explicits(r.Item).Count);
            r.Worn();
            foreach (string orb in new[] { Exalt, Chaos, Annul, Divine, Artificer, Fracture, Vaal }) r.Refused(orb);
            r.PutOn();
        }
        _output.WriteLine(string.Join(", ", outcomes.Order()));
        Assert.Equal(className == "Ring" ? ["enchantment", "modifiers", "nothing"] : ["enchantment", "modifiers", "nothing", "socket"], outcomes.Order());
    }

    /// <summary>All of it on one item, as a player finishes a piece of gear.</summary>
    [Theory]
    [InlineData("Body Armour", 82, "CurrencyPerfectEssenceLife", "AbyssalBenchTicketArmourHigh", "CurrencyArmourQuality", "RuneLife")]
    [InlineData("Two Hand Mace", 82, "CurrencyPerfectEssencePhysical", "AbyssalBenchTicketWeaponHigh", "CurrencyWeaponQuality", "RuneFire")]
    public void From_white_to_finished(string className, int level, string essence, string bone, string quality, string rune)
    {
        if (!Ready) return;
        for (int seed = 101; seed <= 104; seed++)
        {
            var r = new Recipe(_output, Base(className, level), level, seed);
            string source = Mods.ById(Loaded.Value.Essences.Single(e => e.Id.EndsWith("/" + essence, StringComparison.Ordinal)).Mods.Single(m => m.Classes.Contains(className)).Mod!)!.Source;
            r.Rare(4, "2");
            r.Step(() => r.P.Use(essence), gone: 1, come: 1, source: source);
            r.Step(() => r.P.Use(Exalt + "3"), come: 1, least: 50);
            r.Step(() => r.P.Use(Fracture), values: true);
            r.Step(() => r.P.Use(bone), come: 1, source: "veiled");
            r.P.Reveal(0);
            r.Worn();
            r.Step(() => r.P.Use(Artificer));
            r.Step(() => r.P.Use(Artificer));
            r.Step(() => r.P.Rune(Rune + rune, 0));
            r.Step(() => r.P.Rune(Rune + rune, 1));
            while (r.Item.Quality < 20) r.Step(() => r.P.Use(quality));
            r.Step(() => r.P.Use(Divine), values: true);
            Assert.True(r.P.Use(Vaal));
            r.Worn();
            r.PutOn();
        }
    }
}
