using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>Whole crafting projects on the real 1.0 tables, each step with the client's own message: a white item to a
/// finished, corrupted one. After every step the item, what the step cost, what the client was sent, the save (a new login
/// gives the same item) and, for a worn item, the character's sheet (the same as a new login's) are checked.</summary>
[Collection(SharedState.Name)]
public class CraftingProjectsPoe2Tests : SharedState
{
    const string Cur = "Metadata/Items/Currency/";
    const uint Main = 1, Well = 34;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready && Loaded.Value.ThreeToOne.Count > 0 && ItemWorldPoe2.Mods.ById("ReforgedPrefix1") is not null;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;
    static Poe2Items.ItemType TypeOf(uint hash) => ItemWorldPoe2.Types.Values.First(t => t.Hash == hash);
    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];

    readonly ITestOutputHelper _output;
    public CraftingProjectsPoe2Tests(ITestOutputHelper output)
    {
        _output = output;
        if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques;
    }

    static byte[] Hex(FormattableString s) => Convert.FromHexString(FormattableString.Invariant(s).Replace(" ", ""));

    /// <summary>One item under work: in the bag, or worn in <paramref name="row"/>.</summary>
    internal sealed class Project
    {
        readonly ITestOutputHelper _log;
        readonly int _seed;
        uint _home;
        double _now = 2;
        public InstanceSessionPoe2 S { get; private set; }
        public Poe2Items.ItemType Type { get; }

        public Project(ITestOutputHelper log, Poe2Items.ItemType type, int level, int seed, byte? row = null)
        {
            (_log, _seed, Type, _home) = (log, seed, type, row is byte r ? ItemWorldPoe2.Inventory(r) : Main);
            S = World([ItemWorldPoe2.Item(type) with { InventoryId = _home, Rarity = 0, ItemLevel = (byte)level, RequiredLevel = null, Implicits = null }]);
        }

        InstanceSessionPoe2 World(IEnumerable<SavedItem> items)
        {
            var well = Poe2ServerObjects.Of(Poe2Benches.Types.First(t => t.Id == Poe2Benches.WellOfSoulsPath), 210, 200);
            var s = ItemWorldPoe2.World(items, CharacterClass.Ranger, serverObjects: [well], random: new Random(_seed), craftingData: Loaded.Value);
            (s.Benches, s.BenchRandom) = (true, new Random(_seed));
            return s;
        }

        IEnumerable<Poe2Inventory.Entry> Home => _home == Main ? S.MainInventory : S.Worn[(byte)(_home - 1)];
        public Poe2Inventory.Entry Entry => Home.First(e => e.Item.TypeHash == Type.Hash);
        public ItemRecord Item => Entry.Item;
        public int Count(string id) => S.MainInventory.Where(e => e.Item.TypeHash == ItemWorldPoe2.Types[id].Hash).Sum(e => e.Item.StackSize);

        // A stack of the currency comes into the bag as from the ground: with a new login.
        void Give(string id)
        {
            var type = ItemWorldPoe2.Types[id];
            var free = Enumerable.Range(0, 60).Select(i => (X: 11 - i / 5, Y: i % 5)).First(c => S.MainInventory.All(e =>
                c.X + type.Width <= e.X || c.X >= e.X + e.Width || c.Y + type.Height <= e.Y || c.Y >= e.Y + e.Height) && c.X + type.Width <= 12 && c.Y + type.Height <= 5);
            S = World([.. S.SavedItems, new SavedItem(Main, (byte)free.X, (byte)free.Y, type.Hash, 1)]);
        }

        /// <summary>One currency used on the item with 0x8f, with the omens active; whether it did anything. All of it is spent
        /// exactly when it did.</summary>
        public bool Use(string currency, params string[] omens)
        {
            if (!currency.StartsWith("Metadata", StringComparison.Ordinal)) currency = Cur + currency;
            Give(currency);
            foreach (string omen in omens) Give(Cur + omen);
            WornStats.SwitchOn(S, _now, [.. omens.Select(o => ItemWorldPoe2.Types[Cur + o].Hash)]);
            var before = Item;
            uint orb = S.MainInventory.First(e => e.Item.TypeHash == ItemWorldPoe2.Types[currency].Hash).Id;
            var sent = S.Handle(Hex($"008F 00 {Main:X8} {orb:X8} {_home:X8} {Entry.Id:X8}"), _now += 1);
            bool done = sent.Count > 0;
            Assert.Equal(done ? 0 : 1, Count(currency));
            if (done) Assert.All(omens, o => Assert.Equal(0, Count(Cur + o)));
            else Assert.Equal(Text(before), Text(Item));
            if (!done) S = World([.. S.SavedItems.Where(i => i.InventoryId == _home && i.TypeHash == Type.Hash)]);
            _log.WriteLine($"{currency.Split('/')[^1]} {string.Join("+", omens)}: {(done ? Text(Item) : "refused")}");
            Check(sent);
            return done;
        }

        /// <summary>A currency the client does not send for a worn item ("Item is currently equipped"): refused on it, then used
        /// with the item in the bag, which goes back on after it.</summary>
        public bool UseOff(string currency)
        {
            uint worn = _home;
            if (worn != Main) { Assert.False(Use(currency)); Move(Main); }
            bool done = Use(currency);
            if (worn != Main) Move(worn);
            return done;
        }

        void Move(uint to)
        {
            S = World([.. S.SavedItems.Select(i => i.InventoryId == _home && i.TypeHash == Type.Hash ? i with { InventoryId = to, X = 0, Y = 0 } : i)]);
            _home = to;
            Check([]);
        }

        /// <summary>The item comes back the same from the save, keeps the rules, and a worn one gives the sheet a new login gives.</summary>
        public void Check(IReadOnlyList<byte[]> sent)
        {
            var again = World(S.SavedItems);
            var item = _home == Main ? again.MainInventory.First(e => e.Item.TypeHash == Type.Hash).Item : again.Worn[(byte)(_home - 1)].First().Item;
            Assert.Equal(Text(Item), Text(item));
            Assert.Equal(Poe2ItemBytes(Item), Poe2ItemBytes(item));
            if (_home != Main) Assert.Equal(S.Sheet.Stats.OrderBy(x => x.Key).ThenBy(x => x.Value), again.Sheet.Stats.OrderBy(x => x.Key).ThenBy(x => x.Value));
            // The client was sent the item as it is now.
            if (sent.Count > 0) Assert.Contains(sent, m => m.AsSpan().IndexOf(Poe2ItemBytes(Item)) >= 0);
            var mods = Explicits(Item);
            var families = mods.SelectMany(m => Mods.ByHash(m.Hash)!.Families).Where(f => !f.StartsWith("Veiled", StringComparison.Ordinal)).ToList();
            Assert.Equal(families.Count, families.Distinct().Count());
            foreach (var m in mods)
            {
                var row = Mods.ByHash(m.Hash)!;
                // An essence gives its modifier whatever the item's level (the client's refusals name none).
                if (row.Source == Poe2ModTable.Regular && (m.Flags & ItemMod.CraftedFlag) == 0) Assert.True(row.Level <= Item.ItemLevel, row.Id);
            }
            if (mods.Count == 0) return;
            // The most a modifier can ask for is 80 % of its level.
            Assert.InRange(Item.RequiredLevel ?? 0, 1, Math.Max(Type.DropLevel, mods.Max(m => Mods.ByHash(m.Hash)!.Level * 4 / 5)));
        }

        public int Kind(string kind) => Explicits(Item).Count(m => Mods.KindOf(m) == kind);

        /// <summary>The Well of Souls: in, reveal, the option taken, out again (a worn item is not laid in: the bag only).</summary>
        public ItemMod Reveal(int option)
        {
            S.Handle(Hex($"01A5 00 2000C266 0400 FF 08 00001001 000000D2 000000C8"), _now += 1);
            S.Handle(InstanceCombatPoe2Tests.Release, _now);
            S.Tick(_now += 5);
            Assert.Equal(InstanceBenchesPoe2.WellOfSoulsUi, S.BenchUi);
            Assert.Equal(2, S.Handle(Hex($"0113 00 {Entry.Id:X8} 01"), _now).Count);
            S.Handle(Hex($"0278 00"), _now);
            Assert.Equal(3, S.RevealOptions.Count);
            var chosen = S.RevealOptions[option];
            S.Handle(Hex($"027B 00 {option:X2}"), _now);
            uint id = Assert.Single(S.BenchItems, b => b.InventoryId == Well).Entry.Id;
            var sent = S.Handle(Hex($"0113 00 {id:X8} 00"), _now);
            _log.WriteLine($"revealed {Mods.ByHash(chosen.Hash)!.Id}: {Text(Item)}");
            Check(sent);
            Assert.Contains(Explicits(Item), m => m.Hash == chosen.Hash && m.Values.SequenceEqual(chosen.Values) && m.Flags == ItemMod.DesecratedFlag);
            return chosen;
        }

        /// <summary>A rune taken on the cursor and clicked into the socket (0x2a, then the put message).</summary>
        public bool Rune(string id, int socket)
        {
            Give(id);
            uint rune = S.MainInventory.First(e => e.Item.TypeHash == ItemWorldPoe2.Types[id].Hash).Id;
            S.Handle(Hex($"002A 00 {Main:X8} {rune:X8} 000000"), _now += 1);
            Assert.NotNull(S.Held);
            var sent = S.Handle(Hex($"0039 00 {_home:X8} {Entry.Id:X8} {socket:X8} FF 0000"), _now);
            bool done = S.Held is null;
            _log.WriteLine($"{id.Split('/')[^1]} into socket {socket}: {(done ? Text(Item) : "refused")}");
            if (!done) S = World([.. S.SavedItems.Where(i => i.InventoryId == _home && i.TypeHash == Type.Hash)]);
            else Check(sent);
            return done;
        }

        /// <summary>Quality to its limit, a currency at a time; how many it took.</summary>
        public int Quality(string currency)
        {
            int n = 0;
            while (Use(currency)) { n++; Assert.True(n < 40); }
            Assert.Equal(20, Item.Quality);
            return n;
        }
    }

    static byte[] Poe2ItemBytes(ItemRecord item) => item.Payload();

    static string Text(ItemRecord item) => $"{item.Rarity} l{item.ItemLevel} r{item.RequiredLevel} q{item.Quality} f{item.FracturedCount}{(item.Corrupted ? " corrupted" : "")} [" +
        string.Join("; ", item.Mods.Select(m => $"{(m.Section == ModSection.Explicit ? "" : m.Section + " ")}{Mods.ByHash(m.Hash)?.Id ?? m.Hash.ToString()} {string.Join(",", m.Values)}{(m.Flags != 0 ? "!" + m.Flags : "")}")) + "] " +
        string.Join("", item.Sockets.Select(s => s.Gem is { } g ? $"({TypeOf(g.TypeHash).Name})" : "( )")) + " " + string.Join(",", item.NameWords);

    // The steps every rare piece of gear shares: white, magic, two modifiers, rare, the essence, exalts, the fracture.
    void Roll(Project p, string essence)
    {
        Assert.False(p.Use("CurrencyUpgradeMagicToRare"));                 // a normal item: not a Regal Orb
        Assert.False(p.Use("CurrencyAddModToRare"));
        Assert.True(p.Use("CurrencyUpgradeToMagic"));
        Assert.Equal((ItemRarity.Magic, 1), (p.Item.Rarity, Explicits(p.Item).Count));
        Assert.False(p.Use("CurrencyUpgradeToMagic"));
        Assert.True(p.Use("CurrencyAddModToMagic"));
        Assert.Equal((1, 1), (p.Kind(Poe2ModTable.Prefix), p.Kind(Poe2ModTable.Suffix)));
        Assert.False(p.Use("CurrencyAddModToMagic"));                      // both places taken
        Assert.True(p.Use("CurrencyUpgradeMagicToRare"));
        Assert.Equal((ItemRarity.Rare, 3), (p.Item.Rarity, Explicits(p.Item).Count));
        Assert.NotEmpty(p.Item.NameWords);
        Assert.True(p.UseOff(essence));                                         // one out, the essence's in
        Assert.Equal(3, Explicits(p.Item).Count);
        Assert.Contains(Explicits(p.Item), m => (m.Flags & ItemMod.CraftedFlag) != 0);
        Assert.False(p.UseOff(essence));                                        // one crafted modifier
    }

    static string Exaltation(Project p, string kind) => kind == Poe2ModTable.Prefix ? Poe2Crafting.OmenSinistralExaltation : Poe2Crafting.OmenDextralExaltation;

    // Exalts until five modifiers, each with the omen of the kind that has most room.
    void Exalt(Project p, int to)
    {
        while (Explicits(p.Item).Count < to)
        {
            string kind = p.Kind(Poe2ModTable.Prefix) <= p.Kind(Poe2ModTable.Suffix) ? Poe2ModTable.Prefix : Poe2ModTable.Suffix;
            int had = p.Kind(kind);
            Assert.True(p.Use("CurrencyAddModToRare2", Exaltation(p, kind)));
            Assert.Equal(had + 1, p.Kind(kind));
        }
    }

    void Fracture(Project p)
    {
        Assert.True(p.UseOff("CurrencyFractureRare"));
        Assert.Equal(1, p.Item.FracturedCount);
        Assert.False(p.UseOff("CurrencyFractureRare"));
    }

    void Corrupt(Project p)
    {
        Assert.True(p.UseOff("CurrencyCorrupt"));
        Assert.True(p.Item.Corrupted);
        foreach (string orb in new[] { "CurrencyCorrupt", "CurrencyAddModToRare", "CurrencyRerollRare", "CurrencyRemoveMod", "CurrencyModValues", "CurrencyAddEquipmentSocket", "CurrencyWeaponQuality", "CurrencyArmourQuality" })
            Assert.False(p.Use(orb), orb);
    }

    [Fact]
    public void The_well_offers_what_the_modifiers_own_bone_gives_after_a_save_and_with_the_switch_turned()
    {
        if (!Ready) return;
        const string name = "Game_POE2_EXPERIMENTAL_REVEALS";
        string? old = Environment.GetEnvironmentVariable(name);
        int differ = 0;
        try
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                bool own = seed % 3 != 0;
                Environment.SetEnvironmentVariable(name, own ? "1" : null);
                var p = new Project(_output, ItemWorldPoe2.Plain("Bow"), 82, seed);
                Roll(p, "CurrencyPerfectEssencePhysical");
                Assert.True(p.Use("AbyssalBenchTicketWeapon"));   // Use ends with a new login from the save
                Environment.SetEnvironmentVariable(name, own ? null : "1");
                int at = Explicits(p.Item).FindIndex(m => m.Veil is not null);
                Assert.Equal(new SavedVeil(Cur + "AbyssalBenchTicketWeapon", own), Explicits(p.Item)[at].Veil);
                var expected = Poe2Crafting.Reveal(p.Item, p.Type, Mods, at, bones: Loaded.Value.AbyssBones);
                var usual = Poe2Crafting.Reveal(p.Item, p.Type, Mods, at);
                if (!own) Assert.Equal(usual.Select(m => m.Hash), expected.Select(m => m.Hash));
                else Assert.Contains(expected, m => Mods.ByHash(m.Hash)!.Source == Poe2ModTable.Desecrated);
                int option = seed % 3;
                if (expected[option].Hash != usual[option].Hash) differ++;
                var chosen = p.Reveal(option);
                Assert.Equal(expected[option].Hash, chosen.Hash);
                Assert.Equal(expected[option].Values, chosen.Values);
                Assert.All(Explicits(p.Item), m => Assert.Null(m.Veil));
            }
        }
        finally { Environment.SetEnvironmentVariable(name, old); }
        Assert.True(differ > 0);
    }

    [Fact]
    public void A_white_bow_of_item_level_82_becomes_a_finished_corrupted_one()
    {
        if (!Ready) return;
        for (int seed = 1; seed <= 3; seed++)
        {
            var bow = ItemWorldPoe2.Plain("Bow");
            var p = new Project(_output, bow, 82, seed);
            Roll(p, "CurrencyPerfectEssencePhysical");
            Exalt(p, 5);
            Fracture(p);
            Assert.True(p.Use("AbyssalBenchTicketWeaponHigh"));
            Assert.Equal(6, Explicits(p.Item).Count);
            Assert.False(p.Use("AbyssalBenchTicketWeaponHigh"));            // one desecrated modifier
            Assert.False(p.Use("AbyssalBenchTicketArmourHigh"));
            p.Reveal(seed - 1);
            Assert.False(p.Use("CurrencyAddModToRare"));                     // six modifiers
            Assert.True(p.Use("CurrencyAddEquipmentSocket"));
            Assert.True(p.Use("CurrencyAddEquipmentSocket"));
            Assert.False(p.Use("CurrencyAddEquipmentSocket"));              // a two-handed weapon's two
            string iron = RuneFor(p.Type, 0), other = RuneFor(p.Type, 1);
            Assert.True(p.Rune(iron, 0));
            Assert.True(p.Rune(iron, 1));
            Assert.False(p.Rune(iron, 1));                                   // the same rune again
            Assert.True(p.Rune(other, 1));                                   // another in its place
            Assert.Equal([ItemWorldPoe2.Types[iron].Hash, ItemWorldPoe2.Types[other].Hash], p.Item.Sockets.Select(s => s.Gem!.TypeHash));
            Assert.False(p.Rune(iron, 2));                                   // no such socket
            Assert.False(p.Use("CurrencyArmourQuality"));
            p.Quality("CurrencyWeaponQuality");
            Assert.True(p.Use("CurrencyModValues"));
            Corrupt(p);
        }
    }

    // The n-th rune whose client data lets it into the item's class.
    static string RuneFor(Poe2Items.ItemType type, int n) => Loaded.Value.SoulCores.Where(c => c.Id.Contains("/Rune", StringComparison.Ordinal) && !c.Bound
        && ItemWorldPoe2.Types.ContainsKey(c.Id) && Poe2Crafting.Apply(c.Id, Poe2Items.Create(type) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] }, type,
            new(Mods, new Random(1)) { Data = Loaded.Value, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) }) is not null).Select(c => c.Id).Skip(n).First();

    [Fact]
    public void A_worn_body_armour_changes_the_character_with_every_step()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { Armour: > 0 } && ItemRecord.CanSerialize(t.Components)).MaxBy(t => t.DropLevel)!;
        var p = new Project(_output, type, 82, 4, Poe2Equipment.BodyArmourRow);
        Roll(p, "CurrencyPerfectEssenceLife");
        Exalt(p, 6);
        Fracture(p);
        int Armour() => p.S.Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.Armour).Sum(x => x.Value);
        int before = Armour();
        Assert.True(p.Use("CurrencyArmourQuality"));
        Assert.True(Armour() > before);
        p.Quality("CurrencyArmourQuality");
        Assert.True(p.Use("CurrencyAddEquipmentSocket"));
        Assert.True(p.Use("CurrencyAddEquipmentSocket"));
        Assert.True(p.Rune(RuneFor(type, 0), 0));
        Assert.True(p.Use("CurrencyRemoveMod"));
        Assert.Equal(5, Explicits(p.Item).Count);
        Assert.Equal(1, p.Item.FracturedCount);
        Corrupt(p);
    }

    [Fact]
    public void A_ring_takes_no_socket_and_no_quality_currency_of_other_items()
    {
        if (!Ready) return;
        for (int seed = 5; seed <= 7; seed++)
        {
            var p = new Project(_output, ItemWorldPoe2.Plain("Ring"), 82, seed);
            Roll(p, "CurrencyPerfectEssenceMana");
            Exalt(p, 5);
            Fracture(p);
            Assert.True(p.Use("AbyssalBenchTicketJewelleryHigh", Poe2Crafting.OmenSovereign));
            var veiled = Explicits(p.Item).First(m => Mods.ByHash(m.Hash)!.Source == "veiled");
            Assert.Equal(1, veiled.Values[Poe2Crafting.VeiledTypeStat]);
            p.Reveal(0);
            foreach (string wrong in new[] { "CurrencyAddEquipmentSocket", "CurrencyWeaponQuality", "CurrencyArmourQuality", "CurrencyFlaskQuality", "DistilledEmotion1" })
                Assert.False(p.Use(wrong), wrong);
            Corrupt(p);
        }
    }

    [Fact]
    public void A_jewel_has_two_prefixes_and_two_suffixes_and_takes_an_emotion_and_a_cranium()
    {
        if (!Ready) return;
        var p = new Project(_output, ItemWorldPoe2.Types["Metadata/Items/Jewels/JewelStr"], 82, 8);
        Assert.True(p.Use("CurrencyUpgradeToRare"));
        Assert.Equal((2, 2), (p.Kind(Poe2ModTable.Prefix), p.Kind(Poe2ModTable.Suffix)));
        Assert.False(p.Use("CurrencyAddModToRare"));
        Assert.True(p.Use("DistilledEmotion1"));
        Assert.Equal(4, Explicits(p.Item).Count);
        Assert.True(p.Use("AbyssalBenchTicketJewel"));
        p.Reveal(1);
        Assert.Equal((2, 2), (p.Kind(Poe2ModTable.Prefix), p.Kind(Poe2ModTable.Suffix)));
        Assert.False(p.Use("CurrencyAddEquipmentSocket"));
        Corrupt(p);
    }

    // "This Rune cannot be socketed into the Unique Item it is a legacy of."
    [Fact]
    public void A_legacy_rune_goes_into_every_unique_but_its_own()
    {
        if (!Ready || Loaded.Value.SoulCores.All(c => c.LegacyOf.Count == 0)) return;
        int tested = 0;
        foreach (var core in Loaded.Value.SoulCores.Where(c => c.LegacyOf.Count > 0 && ItemWorldPoe2.Types.ContainsKey(c.Id)))
        {
            var (at, word) = core.LegacyOf[0];
            if (ItemWorldPoe2.Types.GetValueOrDefault(at) is not { } type) continue;
            bool Goes(ItemRarity rarity, uint name) => Poe2Crafting.Apply(core.Id, Poe2Items.Create(type) with { Rarity = rarity, NameWords = [name],
                Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] }, type,
                new(Mods, new Random(1)) { Data = Loaded.Value, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) }) is not null;
            if (!Goes(ItemRarity.Rare, word)) continue;                      // for another kind of item
            Assert.False(Goes(ItemRarity.Unique, word), core.Id);
            Assert.Equal(core.Unique, Goes(ItemRarity.Unique, 1));
            tested++;
        }
        Assert.True(tested > 20);
    }

    // The emotions' "increased effect of Prefixes / Suffixes": the other kind stands as it was.
    [Theory]
    [InlineData("CraftedJewelPrefixEffect", 50, 0)]
    [InlineData("CraftedJewelSuffixEffect", 0, 50)]
    public void A_jewels_prefixes_or_suffixes_rise_by_the_emotions_modifier(string effect, int prefixes, int suffixes)
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types["Metadata/Items/Jewels/JewelStr"];
        Poe2ModTable.Mod Row(string kind) => Mods.Candidates(type.Tags!, 82, kind, []).First(m => m.Mod.Stats.Count == 1 && m.Mod.Stats[0].Max >= 4 && !m.Mod.Stats[0].Id.StartsWith("local_", StringComparison.Ordinal)).Mod;
        var (prefix, suffix) = (Row(Poe2ModTable.Prefix), Row(Poe2ModTable.Suffix));
        ItemMod Of(Poe2ModTable.Mod m, int value) => new(ModSection.Explicit, m.Hash, [value]);
        List<(string, int)> StatsWith(params ItemMod[] mods) => [.. Poe2ItemProperties.Stats(Poe2Items.Create(type) with { Rarity = ItemRarity.Rare, Mods = mods }, type, Mods, null)];
        string own = Mods.ById(effect)!.Stats[0].Id;
        Assert.Equal([(prefix.Stats[0].Id, 10), (suffix.Stats[0].Id, 11)], StatsWith(Of(prefix, 10), Of(suffix, 11)));
        Assert.Equal([(prefix.Stats[0].Id, 10 + 10 * prefixes / 100), (suffix.Stats[0].Id, 11 + 11 * suffixes / 100), (own, 50)],
            StatsWith(Of(prefix, 10), Of(suffix, 11), Of(Mods.ById(effect)!, 50)));
    }

    [Theory]
    [InlineData("LifeFlask")]
    [InlineData("UtilityFlask")]
    public void A_flask_and_a_charm_stop_at_magic(string className)
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && t.Flask is not null && ItemRecord.CanSerialize(t.Components)).MaxBy(t => t.DropLevel)!;
        var p = new Project(_output, type, 82, 9);
        Assert.True(p.Use("CurrencyUpgradeToMagic3"));
        Assert.True(p.Use("CurrencyAddModToMagic3"));
        Assert.Equal((1, 1), (p.Kind(Poe2ModTable.Prefix), p.Kind(Poe2ModTable.Suffix)));
        foreach (string wrong in new[] { "CurrencyUpgradeMagicToRare", "CurrencyUpgradeToRare", "CurrencyAddModToRare", "CurrencyAddEquipmentSocket", "CurrencyArmourQuality", "CurrencyFractureRare" })
            Assert.False(p.Use(wrong), wrong);
        p.Quality("CurrencyFlaskQuality");
        Assert.True(p.Use("CurrencyModValues"));
        Assert.True(p.Use("CurrencyCorrupt"));
        Assert.False(p.Use("CurrencyFlaskQuality"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(15)]
    public void A_waystone_rolls_its_own_modifiers_and_is_desecrated_with_a_vertebrae(int tier)
    {
        if (!Ready) return;
        var p = new Project(_output, ItemWorldPoe2.Types[$"Metadata/Items/Maps/MapKeyTier{tier}"], 64 + tier, 10 + tier);
        Assert.True(p.Use("CurrencyUpgradeToMagic"));
        Assert.True(p.Use("CurrencyAddModToMagic"));
        Assert.True(p.Use("CurrencyUpgradeMagicToRare"));
        Exalt(p, 5);
        Assert.True(p.Use("CurrencyRerollRare"));
        Assert.All(Explicits(p.Item), m => Assert.Equal(Poe2ModTable.WaystoneDomain, Mods.ByHash(m.Hash)!.Domain));
        Assert.False(p.Use("AbyssalBenchTicketWeapon"));
        Assert.True(p.Use("AbyssalBenchTicketWaystone"));
        var chosen = p.Reveal(0);
        Assert.StartsWith("Map", Mods.ByHash(chosen.Hash)!.Id);
        Assert.Equal((3, 3), (p.Kind(Poe2ModTable.Prefix), p.Kind(Poe2ModTable.Suffix)));
        Assert.False(p.Use("CurrencyAddEquipmentSocket"));
    }

    [Fact]
    public void A_tablet_and_a_relic_take_two_modifiers_and_no_more()
    {
        if (!Ready) return;
        foreach (string className in new[] { "TowerAugmentation", "Relic" })
        {
            var type = ItemWorldPoe2.Types.Values.First(t => t.ClassName == className && t.Tags is { Length: > 1 } && ItemRecord.CanSerialize(t.Components));
            var p = new Project(_output, type, 80, 12);
            Assert.True(p.Use("CurrencyUpgradeToMagic"));
            Assert.True(p.Use("CurrencyAddModToMagic"));
            Assert.Equal(Poe2ModTable.DomainOf(type), Mods.ByHash(Explicits(p.Item)[0].Hash)!.Domain);
            foreach (string rare in new[] { "CurrencyUpgradeMagicToRare", "CurrencyUpgradeToRare", "CurrencyAddModToRare" }) Assert.False(p.Use(rare), rare);
        }
    }

    /// <summary>Real runes by hand: the category each has for the mace (SoulCoreStats), and what the client shows with it. A rune of
    /// another class stays on the cursor.</summary>
    [Theory]
    [InlineData("One Hand Mace", "RuneFire", true)]                    // Martial Weapon
    [InlineData("One Hand Mace", "RuneOfTheAncients4", true)]          // One Hand Mace
    [InlineData("One Hand Mace", "RuneOfTheAncients25", true)]         // Maces or Talisman
    [InlineData("One Hand Mace", "RuneOfTheAncients3", false)]         // Two Hand Mace
    [InlineData("One Hand Mace", "RuneSpecial5", false)]               // Wand or Staff
    [InlineData("One Hand Mace", "RuneSpecial8", false)]               // Boots
    [InlineData("Two Hand Mace", "RuneFire", true)]
    [InlineData("Two Hand Mace", "RuneOfTheAncients3", true)]
    [InlineData("Two Hand Mace", "RuneOfTheAncients25", true)]
    [InlineData("Two Hand Mace", "RuneOfTheAncients4", false)]
    [InlineData("Two Hand Mace", "RuneSpecial5", false)]
    [InlineData("Two Hand Mace", "RuneSpecial8", false)]
    public void A_mace_takes_the_runes_of_its_class_and_no_other(string className, string rune, bool goes)
    {
        if (!Ready) return;
        string id = "Metadata/Items/SoulCores/" + rune;
        var mace = new Project(_output, ItemWorldPoe2.Plain(className), 82, 13);
        Assert.True(mace.Use("CurrencyAddEquipmentSocket"));
        Assert.Equal(goes, mace.Rune(id, 0));
        Assert.Equal(goes ? ItemWorldPoe2.Types[id].Hash : (uint?)null, Assert.Single(mace.Item.Sockets).Gem?.TypeHash);
    }

    /// <summary>Every augment of the client's table on both maces: accepted exactly when one of its categories names maces.
    /// Not the Masterwork Rune: the socket is empty, and it needs an augment to upgrade (0x142b6f900).</summary>
    [Fact]
    public void Of_all_augments_a_mace_takes_those_whose_category_names_it()
    {
        if (!Ready) return;
        string[] both = ["All", "Martial Weapon", "Martial Or Caster Weapon", "Martial Weapon Wand or Staff", "Maces or Talisman"];
        var context = new Poe2Crafting.Context(Mods, new Random(1)) { Data = Loaded.Value, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) };
        foreach (var (className, own) in new[] { ("One Hand Mace", new[] { "One Hand Mace", "One Hand Mace or Quarterstaff" }), ("Two Hand Mace", ["Two Hand Mace"]) })
        {
            var type = ItemWorldPoe2.Plain(className);
            var mace = Poe2Items.Create(type) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] };
            int taken = 0, refused = 0;
            foreach (var core in Loaded.Value.SoulCores.Where(c => ItemWorldPoe2.Types.ContainsKey(c.Id)))
            {
                // Without a modifier there is nothing for a Breath of Aldur and its like to transform (ItemErrorRuneConvertNoModToConvert).
                bool named = core.Id != Poe2Crafting.MasterworkRune && !core.Id.Contains("/RuneConvert") && core.Stats.Any(s => both.Contains(s.Category) || own.Contains(s.Category));
                Assert.True(named == Poe2Crafting.Apply(core.Id, mace, type, context) is not null, $"{core.Id} on a {className}");
                if (named) taken++; else refused++;
            }
            _output.WriteLine($"{className}: {taken} taken, {refused} refused");
            Assert.True(taken > 0 && refused > 0);
        }
    }

    [Fact]
    public void Runes_go_into_a_mace_and_a_corrupted_wand_takes_only_what_the_client_allows()
    {
        if (!Ready) return;
        var mace = new Project(_output, ItemWorldPoe2.Plain("One Hand Mace"), 82, 13);
        Assert.True(mace.Use("CurrencyAddEquipmentSocket"));
        Assert.False(mace.Use("CurrencyAddEquipmentSocket"));
        Assert.True(mace.Rune(RuneFor(mace.Type, 0), 0));

        var context = new Poe2Crafting.Context(Mods, new Random(1)) { Data = Loaded.Value, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) };
        var type = ItemWorldPoe2.Plain("Wand");
        var wand = Poe2Items.Create(type) with { Corrupted = true, Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] };
        int taken = 0;
        foreach (var core in Loaded.Value.SoulCores.Where(c => ItemWorldPoe2.Types.ContainsKey(c.Id)))
        {
            bool fits = Poe2Crafting.Apply(core.Id, wand with { Corrupted = false }, type, context) is not null;
            Assert.Equal(fits && core.Corrupted, Poe2Crafting.Apply(core.Id, wand, type, context) is not null);
            if (fits && core.Corrupted) taken++;
        }
        _output.WriteLine($"{taken} augments go into a corrupted wand");
    }
}
