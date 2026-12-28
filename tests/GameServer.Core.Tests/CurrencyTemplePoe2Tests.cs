using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The currencies of Atziri's Temple (Poe2Crafting.Temple.cs) through the client's message (C→S 0x8f), as they are
/// saved and sent.</summary>
[Collection(SharedState.Name)]
public class CurrencyTemplePoe2Tests : SharedState
{
    const uint Main = 1;
    static readonly Poe2Items.ItemType Armour = new("Metadata/Items/Armours/BodyArmours/FourBodyStr1", 2259, "Rusted Cuirass", 0x801, 2, 3, 1, 45422,
        ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Armour", "Sockets"], Armour: new(45, 0, 0), ClassName: "Body Armour",
        Tags: ["default", "armour", "body_armour", "str_armour"]);
    static readonly Poe2Items.ItemType Rune = new("Metadata/Items/SoulCores/RuneFire", 3000, "Desert Rune", 0x802, 1, 1, 1, 200, ["Base", "Stack"], 10),
        BoundRune = Rune with { Id = "Metadata/Items/SoulCores/RuneBound", Hash = 0x803 };
    static readonly Poe2Items.ItemType Core = Rune with { Id = "Metadata/Items/SoulCores/Core1", Hash = 0x804 }, OtherCore = Rune with { Id = "Metadata/Items/SoulCores/Core2", Hash = 0x805 },
        HigherCore = Rune with { Id = "Metadata/Items/SoulCores/Core3", Hash = 0x806 }, AncientCore = Rune with { Id = "Metadata/Items/SoulCores/Core4", Hash = 0x807 };
    static Poe2Items.ItemType TabletType(string id, uint hash, ushort implicitHash) => new("Metadata/Items/TowerAugment/" + id, (int)hash, id, hash, 1, 1, 1, 300, ["Base", "LocalStats", "Mods"],
        ClassName: "TowerAugmentation", Tags: ["default", "tablet"], Implicits: [new("uses" + implicitHash, implicitHash, [new("uses", 10, 10)])]);
    static readonly Poe2Items.ItemType Breach = TabletType("BreachAugment", 0x808, 201), Ritual = TabletType("RitualAugment", 0x809, 202);
    // A wider unique's base of the same class, for the Vaal Cultivation Orb.
    static readonly Poe2Items.ItemType Tall = Armour with { Id = "Metadata/Items/Armours/BodyArmours/Tall", Hash = 0x80A, Height = 4 };
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Armour, Rune, BoundRune, Core, OtherCore, HigherCore, AncientCore, Breach, Ritual, Tall,
        Orb(Poe2Crafting.OrbOfChance, 0x90A), Orb("Metadata/Items/Currency/" + Poe2Crafting.OmenAncients, 0x90B) with { Components = ["Base", "Stack", "Toggleable", "Usable"] },
        Orb(Poe2Crafting.CoreDestabiliser, 0x907), Orb(Poe2Crafting.AncientInfuser, 0x908), Orb(Poe2Crafting.VaalCultivationOrb, 0x909),
        Orb(Poe2Crafting.ArchitectsOrb, 0x901), Orb(Poe2Crafting.ArmourersInfuser, 0x902), Orb(Poe2Crafting.BlacksmithsInfuser, 0x903),
        Orb(Poe2Crafting.OrbOfExtraction, 0x904), Orb(Poe2Crafting.SacrificeArmour, 0x905), Orb(Poe2Crafting.SacrificeWeapon, 0x906) }.ToDictionary(t => t.Id);
    static Poe2Items.ItemType Orb(string id, uint hash) => new(id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Stack", "Usable"], 10);

    static Poe2ModTable.Mod Mod(string id, ushort hash, string kind, string family, int value, string source = Poe2ModTable.Regular) =>
        new(id, hash, id, kind, 1, hash % 100, [family], [new("stat_" + family, value, value)], [("default", 1)], Source: source);
    static readonly Poe2ModTable.Mod Life = Mod("Life1", 1, Poe2ModTable.Prefix, "life", 10), Fire = Mod("Fire1", 2, Poe2ModTable.Suffix, "fire", 10),
        Enchant = Mod("CorruptionLife1", 11, Poe2ModTable.Corrupted, "c-life", 5, Poe2ModTable.CorruptedPool), Upgraded = Mod("CorruptionUpgradeLife1", 12, Poe2ModTable.Corrupted, "c-life", 12, Poe2ModTable.CorruptionUpgrade),
        Other = Mod("CorruptionFire1", 13, Poe2ModTable.Corrupted, "c-fire", 6, Poe2ModTable.CorruptedPool);
    static Poe2ModTable.Mod OfTablet(string id, ushort hash, string kind) => new(id, hash, id, kind, 1, hash % 100, [id], [new("stat_" + id, 10, 10)], [("tablet", 1), ("default", 0)], Domain: Poe2ModTable.TabletDomain);
    static readonly Poe2ModTable.Mod TabletMod = OfTablet("t1", 21, Poe2ModTable.Prefix), TabletSuffix = OfTablet("t2", 22, Poe2ModTable.Suffix), TabletThird = OfTablet("t3", 23, Poe2ModTable.Prefix);
    static readonly Poe2ModTable Table = new([Life, Fire, Enchant, Upgraded, Other, TabletMod, TabletSuffix, TabletThird]);
    static readonly Poe2CraftingData Data = new(new Dictionary<string, int>(), [],
        [new(Rune.Id, "Rune", 1, true, true, []), new(BoundRune.Id, "Rune", 1, true, true, [], Bound: true),
            new(Core.Id, "SoulCore", 0, true, true, []), new(OtherCore.Id, "SoulCore", 0, true, true, []), new(HigherCore.Id, "SoulCore", 50, true, true, []), new(AncientCore.Id, "SoulCore", 60, true, true, [])])
        { Tablets = [Breach.Id, Ritual.Id], Corruptible = new HashSet<string> { "Body Armour" }, Chanceable = new HashSet<string> { "Body Armour" }, VaalUniqueMods = new HashSet<ushort> { Fire.Hash } };

    static SavedItem Target(bool corrupted = true, bool enchanted = true, byte quality = 0, IReadOnlyList<uint>? sockets = null, bool twice = false, byte rarity = 2, bool mirrored = false) =>
        new(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60, Rarity: rarity, Mods: [new(Life.Hash, [10]), new(Fire.Hash, [10])],
            Craft: new(quality, corrupted, Mirrored: mirrored, Enchants: enchanted ? [new(Enchant.Hash, [5])] : null, Sockets: sockets, TwiceCorrupted: twice));

    // The use; what is left of the two orbs, the item (null: gone) and the session.
    static (bool Done, int Left, Item? Item, InstanceSessionPoe2 Session) Use(string orb, SavedItem target, int seed = 1, params SavedItem[] more)
    {
        InstanceSessionPoe2 Enter(IReadOnlyList<SavedItem> items)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: Types, items: items, mods: Table, random: new Random(seed)) { CraftingData = Data };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return s;
        }
        var session = Enter([target, new(Main, 5, 0, Types[orb].Hash, 2), .. more]);
        Poe2Inventory.Entry? Of(InstanceSessionPoe2 s) => s.MainInventory.SingleOrDefault(e => e.Item.TypeHash == Armour.Hash);
        var before = Of(session)!;
        bool done = session.Handle(Convert.FromHexString($"008F00{Main:X8}{session.MainInventory.Single(e => e.Item.TypeHash == Types[orb].Hash).Id:X8}{Main:X8}{before.Id:X8}"), 0).Count > 0;
        int left = session.MainInventory.Where(e => e.Item.TypeHash == Types[orb].Hash).Sum(e => e.Item.StackSize);
        Assert.Equal(done ? 1 : 2, left);
        var item = Of(session)?.Item;
        if (!done) Assert.Equal(Convert.ToHexString(before.Item.Payload()), Convert.ToHexString(item!.Payload()));
        Assert.Equal(item is null ? null : Convert.ToHexString(item.Payload()), Of(Enter([.. session.SavedItems]))?.Item is { } back ? Convert.ToHexString(back.Payload()) : null);
        return (done, left, item, session);
    }

    [Fact]
    public void An_architects_orb_adds_a_second_enchantment_or_destroys_the_item()
    {
        int kept = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var (done, _, item, _) = Use(Poe2Crafting.ArchitectsOrb, Target(), seed);
            Assert.True(done);
            if (item is null) continue;
            kept++;
            Assert.Equal([Enchant.Hash, Other.Hash], item.Mods.Where(m => m.Section == ModSection.Enchant).Select(m => m.Hash).Order());   // never the same group
            Assert.True(item.Corrupted && item.TwiceCorrupted);
            Assert.Equal("41", Convert.ToHexString(item.Payload()).Substring(18, 2));   // the Base's flags: bits 0 and 6
        }
        Assert.InRange(kept, 160, 240);                                                 // 50 %: 200 of 400, four standard deviations
        Assert.False(Use(Poe2Crafting.ArchitectsOrb, Target(twice: true)).Done);
        Assert.False(Use(Poe2Crafting.ArchitectsOrb, Target(corrupted: false, enchanted: false)).Done);
        Assert.False(Use(Poe2Crafting.ArchitectsOrb, Target(mirrored: true)).Done);
    }

    [Fact]
    public void An_infuser_needs_the_highest_quality_and_stops_ten_above_it()
    {
        int corrupted = 0, one = 0, two = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var (done, _, item, _) = Use(Poe2Crafting.ArmourersInfuser, Target(corrupted: false, enchanted: false, quality: 20), seed);
            Assert.True(done);
            if (item!.Corrupted) { corrupted++; Assert.Equal(20, item.Quality); } else if (item.Quality == 21) one++; else { Assert.Equal(22, item.Quality); two++; }
            Assert.InRange(Use(Poe2Crafting.ArmourersInfuser, Target(corrupted: false, enchanted: false, quality: 29), seed).Item!.Quality, 29, 30);
        }
        Assert.True(corrupted > 0 && one > 0 && two > 0);                               // the odds have no source
        foreach (var (orb, target) in new[] { (Poe2Crafting.ArmourersInfuser, Target(false, false, 19)), (Poe2Crafting.ArmourersInfuser, Target(false, false, 30)),
            (Poe2Crafting.ArmourersInfuser, Target(true, false, 20)), (Poe2Crafting.BlacksmithsInfuser, Target(false, false, 20)) })
            Assert.False(Use(orb, target).Done);
    }

    [Fact]
    public void An_orb_of_sacrifice_upgrades_the_enchantment_and_takes_a_modifier()
    {
        var removed = new HashSet<ushort>();
        for (int seed = 0; seed < 40; seed++)
        {
            var (done, _, item, _) = Use(Poe2Crafting.SacrificeArmour, Target(), seed);
            Assert.True(done);
            var enchant = item!.Mods.Single(m => m.Section == ModSection.Enchant);
            Assert.Equal((Upgraded.Hash, 12), (enchant.Hash, enchant.Values.Single()));
            removed.Add(item.Mods.Single(m => m.Section == ModSection.Explicit).Hash == Life.Hash ? Fire.Hash : Life.Hash);
            Assert.True(item.Corrupted);
        }
        Assert.Equal(2, removed.Count);
        Assert.False(Use(Poe2Crafting.SacrificeWeapon, Target()).Done);                 // not a weapon
        Assert.False(Use(Poe2Crafting.SacrificeArmour, Target(enchanted: false)).Done); // no enchantment
        Assert.False(Use(Poe2Crafting.SacrificeArmour, Target(rarity: 1)).Done);        // not rare
        var upgraded = Target() with { Craft = new(0, true, Enchants: [new(Upgraded.Hash, [12])]) };
        Assert.False(Use(Poe2Crafting.SacrificeArmour, upgraded).Done);                 // upgraded already
    }

    [Fact]
    public void An_orb_of_extraction_gives_the_augments_back()
    {
        var (done, _, item, session) = Use(Poe2Crafting.OrbOfExtraction, Target(sockets: [Rune.Hash, BoundRune.Hash]));
        Assert.True(done);
        Assert.Null(item);
        Assert.Single(session.MainInventory, e => e.Item.TypeHash == Rune.Hash);
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == BoundRune.Hash);
        Assert.False(Use(Poe2Crafting.OrbOfExtraction, Target(sockets: [BoundRune.Hash])).Done);
        Assert.False(Use(Poe2Crafting.OrbOfExtraction, Target(sockets: [0u])).Done);
        // The augments stack, so that ten of a kind need one of the six cells that come free with the armour; in a full bag a
        // destabiliser is refused when any of its outcomes would have no room.
        SavedItem[] Full(params SavedItem[] items) => [.. items, .. Enumerable.Range(0, 60).Select(n => ((byte)(n % 12), (byte)(n / 12))).Where(c => c != (11, 4) && !(c.Item1 < 2 && c.Item2 < 3))
            .Select(c => new SavedItem(Main, c.Item1, c.Item2, Types[Poe2Crafting.ArchitectsOrb].Hash, 1))];
        var ten = With(1, null, Full(Target(sockets: [.. Enumerable.Repeat(Rune.Hash, 7)]), new(Main, 11, 4, Types[Poe2Crafting.OrbOfExtraction].Hash, 2)));
        Assert.True(Took(ten, Poe2Crafting.OrbOfExtraction, Armour.Hash));
        Assert.Equal(7, ten.MainInventory.Where(e => e.Item.TypeHash == Rune.Hash).Sum(e => e.Item.StackSize));
        // Refused whatever is drawn, so that a refusal tells nothing: with a single core as with three, and with room for all but one of the
        // cores it could become. Where there is room for each, every draw is taken.
        (Poe2Items.ItemType Type, int Stack)[] all = [(OtherCore, 9), (AncientCore, 9)];
        foreach (var (size, others, takes) in new[] { (3, Array.Empty<(Poe2Items.ItemType, int)>(), false), (3, all[..1], false), (3, all[1..], false), (3, all, true), (1, [], true), (10, all, false) })
            for (int seed = 0; seed < 40; seed++)
            {
                SavedItem Filled(int n, int x, int y) => n < others.Length ? new(Main, (byte)x, (byte)y, others[n].Item1.Hash, others[n].Item2) : new(Main, (byte)x, (byte)y, Types[Poe2Crafting.ArchitectsOrb].Hash, 1);
                var s = With(seed, null, Full([new(Main, 11, 4, Types[Poe2Crafting.CoreDestabiliser].Hash, 2), new(Main, 0, 0, Core.Hash, size),
                    .. new[] { (1, 0), (0, 1), (1, 1), (0, 2), (1, 2) }.Select((c, n) => Filled(n, c.Item1, c.Item2))]));
                Assert.Equal(takes, Took(s, Poe2Crafting.CoreDestabiliser, Core.Hash));
                if (!takes) Assert.Equal(size, s.MainInventory.Single(e => e.Item.TypeHash == Core.Hash).Item.StackSize);
            }
    }

    static InstanceSessionPoe2 With(int seed, Func<Poe2Items.ItemType, int, Random, Item?>? unique, params SavedItem[] items)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: Types, items: items, mods: Table, random: new Random(seed))
        { CraftingData = Data, ClassUniqueRoller = unique };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    // Uniques come back from a save by their name's word: a plain one, a Vaal Unique (its modifier is on the client's list) and a tablet.
    public CurrencyTemplePoe2Tests() => Poe2Uniques.Current = new([OfWord("Plain", 7, Armour), OfWord("Vaal", 8, Armour, new Poe2Uniques.UniqueMod("Fire", Fire.Hash, [new("fire", 10, 10)])),
        OfWord("Wide", 5, Tall), OfWord("Tablet", 9, Breach)]);
    static Poe2Uniques.Unique OfWord(string name, uint word, Poe2Items.ItemType type, params Poe2Uniques.UniqueMod[] mods) => new(name, word, type.Id, null, null, 1, null, null, null, false, mods);

    // The orb (hash) used on the item of a type; whether the server took it, and exactly one is gone then.
    static bool Took(InstanceSessionPoe2 s, string orb, uint target)
    {
        int Left() => s.MainInventory.Where(e => e.Item.TypeHash == Types[orb].Hash).Sum(e => e.Item.StackSize);
        int before = Left();
        bool done = s.Handle(Convert.FromHexString($"008F00{Main:X8}{s.MainInventory.Single(e => e.Item.TypeHash == Types[orb].Hash).Id:X8}{Main:X8}{s.MainInventory.Single(e => e.Item.TypeHash == target).Id:X8}"), 0).Count > 0;
        Assert.Equal(done ? before - 1 : before, Left());
        return done;
    }

    // One more of it, another of its tier, an Ancient one, or one less; the rest of the stack stays.
    [Fact]
    public void A_core_destabiliser_changes_one_core_of_the_stack()
    {
        var seen = new Dictionary<string, int>();
        for (int seed = 0; seed < 400; seed++)
        {
            int size = seed % 2 == 0 ? 1 : 3;
            var s = With(seed, null, new(Main, 0, 0, Core.Hash, size), new(Main, 5, 0, Types[Poe2Crafting.CoreDestabiliser].Hash, 2));
            Assert.True(Took(s, Poe2Crafting.CoreDestabiliser, Core.Hash));
            int Of(Poe2Items.ItemType t) => s.MainInventory.Where(e => e.Item.TypeHash == t.Hash).Sum(e => e.Item.StackSize);
            string outcome = (Of(Core) - size, Of(OtherCore), Of(HigherCore), Of(AncientCore)) switch
            {
                (1, 0, 0, 0) => "more", (-1, 1, 0, 0) => "other", (-1, 0, 0, 1) => "ancient", (-1, 0, 0, 0) => "gone", var x => x.ToString(),
            };
            seen[outcome] = seen.GetValueOrDefault(outcome) + 1;
            Assert.Equal(s.SavedItems.Sum(i => i.Stack), s.MainInventory.Sum(e => e.Item.StackSize));
        }
        Assert.Equal(["ancient", "gone", "more", "other"], seen.Keys.Order());
        // The client is told of the new core, and a full bag keeps the orb, whatever would have come of it.
        for (int seed = 0; seed < 20; seed++)
        {
            var s = With(seed, null, new(Main, 0, 0, Core.Hash, 1), new(Main, 5, 0, Types[Poe2Crafting.CoreDestabiliser].Hash, 2));
            uint core = s.MainInventory.Single(e => e.Item.TypeHash == Core.Hash).Id, orb = s.MainInventory.Single(e => e.Item.TypeHash != Core.Hash).Id;
            int told = s.Handle(Convert.FromHexString($"008F00{Main:X8}{orb:X8}{Main:X8}{core:X8}"), 0).Count;
            Assert.Equal(s.MainInventory.Any(e => e.Id != core && e.Item.TypeHash != Types[Poe2Crafting.CoreDestabiliser].Hash && s.MainInventory.Count > 1) ? 3 : 2, told);
        }
        Assert.False(Took(With(1, null, new(Main, 0, 0, Rune.Hash, 1), new(Main, 5, 0, Types[Poe2Crafting.CoreDestabiliser].Hash, 2)), Poe2Crafting.CoreDestabiliser, Rune.Hash));
    }

    static SavedItem Tablet(byte rarity = 1, bool corrupted = false, bool unidentified = false, params Poe2ModTable.Mod[] mods) => new(Main, 0, 0, Breach.Hash, 1, ItemLevel: 60, Rarity: rarity,
        Mods: [.. mods.Select(m => new SavedMod(m.Hash, [10]))], Implicits: [new(201, [4])], Unidentified: unidentified, Craft: new(0, corrupted));

    // A modifier past the limit of one prefix and one suffix, up to ten more uses, another tablet with new modifiers, or none.
    [Fact]
    public void An_ancient_infuser_corrupts_a_tablet_in_one_of_four_ways()
    {
        int more = 0, moved = 0, gone = 0; var uses = new HashSet<int>();
        for (int seed = 0; seed < 600; seed++)
        {
            var s = With(seed, null, Tablet(mods: [TabletMod, TabletSuffix]), new(Main, 5, 0, Types[Poe2Crafting.AncientInfuser].Hash, 2));
            Assert.True(Took(s, Poe2Crafting.AncientInfuser, Breach.Hash));
            if (s.MainInventory.SingleOrDefault(e => e.X == 0)?.Item is not { } item) { gone++; continue; }
            Assert.True(item.Corrupted);
            Assert.Equal((ItemRarity.Magic, (byte)60), (item.Rarity, item.ItemLevel));
            var have = item.Mods.Where(m => m.Section == ModSection.Explicit).ToList();
            int left = item.Mods.Single(m => m.Section == ModSection.Implicit).Values[0];
            if (item.TypeHash == Ritual.Hash) { moved++; Assert.Equal((2, 4), (have.Count, left)); }
            else if (have.Count == 3) { more++; Assert.Equal(4, left); }
            else { Assert.Equal(2, have.Count); uses.Add(left); }
            Assert.Equal(Convert.ToHexString(item.Payload()), Convert.ToHexString(With(1, null, [.. s.SavedItems]).MainInventory.Single(e => e.X == 0).Item.Payload()));
        }
        Assert.True(more > 0 && moved > 0 && gone > 0);
        Assert.Equal(Enumerable.Range(5, 10), uses.Order());                            // 4 and one to ten more
        foreach (var bad in new[] { Tablet(corrupted: true, mods: [TabletMod]), Tablet(unidentified: true, mods: [TabletMod]), Tablet(rarity: 3) with { Name = [9] } })
            Assert.False(Took(With(1, null, bad, new SavedItem(Main, 5, 0, Types[Poe2Crafting.AncientInfuser].Hash, 2)), Poe2Crafting.AncientInfuser, Breach.Hash));
        for (int seed = 0; seed < 60; seed++)                                           // a normal one has no modifiers and gets none
        {
            var s = With(seed, null, Tablet(rarity: 0), new(Main, 5, 0, Types[Poe2Crafting.AncientInfuser].Hash, 2));
            Assert.True(Took(s, Poe2Crafting.AncientInfuser, Breach.Hash));
            if (s.MainInventory.SingleOrDefault(e => e.X == 0)?.Item is { } item) Assert.DoesNotContain(item.Mods, m => m.Section == ModSection.Explicit);
        }
        Assert.False(Took(With(1, null, Target(corrupted: false), new SavedItem(Main, 5, 0, Types[Poe2Crafting.AncientInfuser].Hash, 2)), Poe2Crafting.AncientInfuser, Armour.Hash));
    }

    // The new unique may have a base of another size: it takes the free cells there, else the first free place, else nothing happens.
    [Fact]
    public void A_vaal_cultivation_orb_makes_another_corrupted_unique_of_the_class()
    {
        Item Other(Poe2Items.ItemType type, int level, Random random) => Poe2Items.Create(Tall) with { Rarity = ItemRarity.Unique, ItemLevel = (byte)level, NameWords = [5] };
        SavedItem Unique(bool corrupted = false, bool unidentified = false, params Poe2ModTable.Mod[] mods) => new(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60, Rarity: 3, Name: [7],
            Mods: [.. mods.Select(m => new SavedMod(m.Hash, [10]))], Unidentified: unidentified, Craft: new(0, corrupted));
        var orb = new SavedItem(Main, 5, 0, Types[Poe2Crafting.VaalCultivationOrb].Hash, 2);
        var s = With(1, Other, Unique(), orb);
        Assert.True(Took(s, Poe2Crafting.VaalCultivationOrb, Armour.Hash));
        var made = s.MainInventory.Single(e => e.Item.TypeHash == Tall.Hash);
        Assert.Equal((0, 0, 4, true, (byte)60), (made.X, made.Y, made.Height, made.Item.Corrupted, made.Item.ItemLevel));
        Assert.DoesNotContain(s.MainInventory, e => e.Item.TypeHash == Armour.Hash);
        Assert.Contains(s.SavedItems, i => i.TypeHash == Tall.Hash && i.Craft!.Corrupted);
        // Something below it: the first free place.
        s = With(1, Other, Unique(), orb, new(Main, 0, 3, Rune.Hash, 1));
        Assert.True(Took(s, Poe2Crafting.VaalCultivationOrb, Armour.Hash));
        made = s.MainInventory.Single(e => e.Item.TypeHash == Tall.Hash);
        Assert.Equal((1, 0), (made.X, made.Y));                                      // the old one's second column is free by then
        // The bottom row full: no room, and nothing is spent.
        Assert.False(Took(With(1, Other, [Unique(), orb, .. Enumerable.Range(0, 12).Select(x => new SavedItem(Main, (byte)x, 3, Armour.Hash + 0x100, 1) with { TypeHash = Rune.Hash })]), Poe2Crafting.VaalCultivationOrb, Armour.Hash));
        foreach (var bad in new[] { Unique(corrupted: true), Unique(unidentified: true), Unique(mods: Fire) with { Name = [8] }, Target(corrupted: false, enchanted: false) })
            Assert.False(Took(With(1, Other, bad, orb), Poe2Crafting.VaalCultivationOrb, Armour.Hash));   // corrupted, unidentified, a Vaal Unique, rare
        Assert.False(Took(With(1, null, Unique(), orb), Poe2Crafting.VaalCultivationOrb, Armour.Hash));
    }

    // With room for the unique of one base only, the refusal is the same whichever would have come: nothing is drawn or spent.
    [Theory]
    [InlineData(Poe2Crafting.VaalCultivationOrb)]
    [InlineData(Poe2Crafting.OrbOfChance)]
    public void Without_room_for_every_unique_of_the_class_none_is_drawn(string orb)
    {
        var omen = Types["Metadata/Items/Currency/" + Poe2Crafting.OmenAncients];
        bool ancient = orb == Poe2Crafting.OrbOfChance;
        for (int seed = 0; seed < 20; seed++)
            foreach (bool full in new[] { true, false })
            {
                int drawn = 0;
                Item Either(Poe2Items.ItemType type, int level, Random random)
                {
                    drawn++;
                    return Poe2Items.Create(random.Next(2) == 0 ? Tall : Armour) with { Rarity = ItemRarity.Unique, ItemLevel = (byte)level, NameWords = [5] };
                }
                var target = ancient ? new SavedItem(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60) : new(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60, Rarity: 3, Name: [7], Craft: new(0, false));
                var s = With(seed, Either, [target, new(Main, 5, 0, Types[orb].Hash, 2), .. ancient ? [new SavedItem(Main, 4, 0, omen.Hash, 2)] : Array.Empty<SavedItem>(),
                    .. full ? Enumerable.Range(0, 12).Select(x => new SavedItem(Main, (byte)x, 3, Rune.Hash, 1)) : []]);
                s.ClassUniqueBases = _ => [Armour, Tall];
                if (ancient) WornStats.SwitchOn(s, 0, omen.Hash);
                Assert.Equal(!full, Took(s, orb, Armour.Hash));
                Assert.Equal(full ? 0 : 1, drawn);
                if (ancient) Assert.Equal(full ? 2 : 1, s.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Item.StackSize);
            }
    }

    // An active omen stays, and stays active, through a refused orb and another currency; switched off it is not used.
    [Fact]
    public void An_omen_waits_for_its_own_currency()
    {
        var omen = Types["Metadata/Items/Currency/" + Poe2Crafting.OmenAncients];
        SavedItem Orb(string id, byte x) => new(Main, x, 0, Types[id].Hash, 3);
        var s = With(1, (_, level, _) => Poe2Items.Create(Armour) with { Rarity = ItemRarity.Unique, ItemLevel = (byte)level, NameWords = [7] },
            new(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60, Rarity: 3, Name: [7], Craft: new(0, false)), Orb(Poe2Crafting.OrbOfChance, 5), Orb(Poe2Crafting.VaalCultivationOrb, 6),
            new(Main, 4, 0, omen.Hash, 2));
        WornStats.SwitchOn(s, 0, omen.Hash);
        void Waits(bool active)
        {
            Assert.Equal(2, s.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Item.StackSize);
            Assert.Equal(active ? [omen.Id] : [], s.ActiveOmens);
        }
        Assert.False(Took(s, Poe2Crafting.OrbOfChance, Armour.Hash));            // a unique already
        Waits(true);
        Assert.True(Took(s, Poe2Crafting.VaalCultivationOrb, Armour.Hash));      // another currency
        Waits(true);
        uint id = s.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Id;
        Assert.NotEmpty(s.Handle(Convert.FromHexString($"007000{Main:X8}{id:X8}"), 0));
        Waits(false);
        var off = With(1, null, new(Main, 0, 0, Armour.Hash, 1, ItemLevel: 60), Orb(Poe2Crafting.OrbOfChance, 5), new(Main, 4, 0, omen.Hash, 2));
        off.UniqueRoller = (_, _) => Poe2Items.Create(Armour) with { Rarity = ItemRarity.Unique, NameWords = [7] };
        Assert.True(Took(off, Poe2Crafting.OrbOfChance, Armour.Hash));
        Assert.Equal(2, off.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Item.StackSize);
    }

    // Omen of the Ancients: "a random Unique of the same Item Class", here of a taller base; the item is not in the first free place, stays
    // where it is, and the omen and the orb are each one less. An orb is no target of itself.
    [Fact]
    public void An_ancients_unique_of_another_size_stays_in_place_and_spends_the_omen()
    {
        var omen = Types["Metadata/Items/Currency/" + Poe2Crafting.OmenAncients];
        var s = With(1, (_, level, _) => Poe2Items.Create(Tall) with { Rarity = ItemRarity.Unique, ItemLevel = (byte)level, NameWords = [5] },
            new(Main, 6, 0, Armour.Hash, 1, ItemLevel: 60), new(Main, 5, 0, Types[Poe2Crafting.OrbOfChance].Hash, 2), new(Main, 4, 0, omen.Hash, 2));
        uint Id(uint hash) => s.MainInventory.Single(e => e.Item.TypeHash == hash).Id;
        Assert.NotEmpty(s.Handle(Convert.FromHexString($"007000{Main:X8}{Id(omen.Hash):X8}"), 0));
        Assert.Equal([omen.Id], s.ActiveOmens);
        uint orb = Id(Types[Poe2Crafting.OrbOfChance].Hash);
        Assert.Empty(s.Handle(Convert.FromHexString($"008F00{Main:X8}{orb:X8}{Main:X8}{orb:X8}"), 0));
        Assert.True(Took(s, Poe2Crafting.OrbOfChance, Armour.Hash));
        var made = s.MainInventory.Single(e => e.Item.TypeHash == Tall.Hash);
        Assert.Equal((6, 0), (made.X, made.Y));
        Assert.Equal(1, s.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Item.StackSize);
        Assert.Empty(s.ActiveOmens);
        Assert.Equal(1, s.SavedItems.Single(i => i.TypeHash == omen.Hash).Stack);
    }
}
