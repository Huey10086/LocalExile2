using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Every currency that changes an item, with the extracted tables and through the client's own message (C→S 0x8f):
/// the right target takes it, one leaves the stack, the client is told and the save has it; every wrong target refuses it and
/// nothing is spent. The refusals are the 1.0 client's (Poe2Crafting.Checks.cs).</summary>
[Collection(Tables)]
public sealed class CurrencyMatrixPoe2Tests : IDisposable
{
    // Restoring a unique reads the process-wide table, so the class runs alone and puts the table back.
    const string Tables = "The unique table";
    [CollectionDefinition(Tables, DisableParallelization = true)]
    public sealed class TablesCollection;

    readonly ITestOutputHelper output;
    readonly Poe2Uniques before = Poe2Uniques.Current;

    public CurrencyMatrixPoe2Tests(ITestOutputHelper output)
    {
        this.output = output;
        if (File.Exists(Poe2Uniques.DefaultPath)) Poe2Uniques.Current = LazyUniques.Value;
    }

    public void Dispose() => Poe2Uniques.Current = before;

    // The server's own tables (data/poe2, TestEnvironment's directory); it starts no campaign, so it needs no LE2_STAGE.
    sealed class RealDataFactAttribute : FactAttribute { public RealDataFactAttribute() => Skip = NoData; }
    sealed class RealDataTheoryAttribute : TheoryAttribute { public RealDataTheoryAttribute() => Skip = NoData; }

    static string? NoData => new[] { Poe2Items.DefaultPath, Poe2CraftingData.DefaultPath, Poe2ModTable.DefaultPath, Poe2Uniques.DefaultPath, Poe2Gems.DefaultPath }.FirstOrDefault(p => !File.Exists(p)) is { } missing
                ? $"Requires the extracted {missing}." : null;

    const uint Main = 1;
    const string C = "Metadata/Items/Currency/";

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Items.ItemType>> LazyTypes = new(() => Poe2Items.Load(Poe2Items.DefaultPath));
    static readonly Lazy<Poe2CraftingData> LazyData = new(() => Poe2CraftingData.Load(Poe2CraftingData.DefaultPath));
    static readonly Lazy<Poe2ModTable> LazyMods = new(() => Poe2ModTable.Load(Poe2ModTable.DefaultPath));
    static readonly Lazy<Poe2Uniques> LazyUniques = new(() => Poe2Uniques.Load(Poe2Uniques.DefaultPath));
    static readonly Lazy<Poe2Gems> LazyGems = new(() => Poe2Gems.Load(Poe2Gems.DefaultPath));
    static IReadOnlyDictionary<string, Poe2Items.ItemType> Types => LazyTypes.Value;
    static Poe2CraftingData Data => LazyData.Value;
    static Poe2ModTable Mods => LazyMods.Value;

    // The best base of a class: the highest drop level that can be sent.
    static Poe2Items.ItemType Base(string klass) => Types.Values.Where(t => t.ClassName == klass && Item.CanSerialize(t.Components) && !Poe2Items.IsBejewelled(t)
        && t.Components.Contains("Mods")).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    // A state a target can be in; the default is a valid, unworn item of item level 82.
    sealed record Target(Poe2Items.ItemType Type, ItemRarity Rarity, int Affixes = 0, int Level = 82, bool Corrupted = false, bool Mirrored = false,
        bool Sanctified = false, bool Unidentified = false, bool Worn = false, int Fractured = 0, byte Quality = 0, IReadOnlyList<ItemMod>? Mods = null, IReadOnlyList<ItemMod>? Enchants = null);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Type, ItemRarity Rarity, int Affixes, int Level, int Seed), Item> Rolled = new();

    static Item Roll(Target t, int seed)
    {
        var random = new Random(seed);
        var item = Poe2Items.Create(t.Type, 1, random) with { ItemLevel = (byte)t.Level, Rarity = t.Rarity };
        foreach (var mod in t.Mods ?? []) item = item with { Mods = [.. item.Mods, mod] };
        // The kinds in turn, so that a rare one with four has two of each.
        for (int n = t.Mods?.Count ?? 0; n < t.Affixes; n++)
            if (CurrencyMatrixPoe2Tests.Mods.RollAffix(item, t.Type, random, rarity: t.Rarity, kind: n % 2 == 0 ? Poe2ModTable.Prefix : Poe2ModTable.Suffix) is { } mod)
                item = item with { Mods = [.. item.Mods, mod] };
        return item;
    }

    static SavedItem Saved(Target t, uint inventory, int seed)
    {
        // An item without modifiers of the test's own follows from these alone: it is rolled once for all states and currencies it is tried in.
        var item = t.Mods is null ? Rolled.GetOrAdd((t.Type.Hash, t.Rarity, t.Affixes, t.Level, seed), _ => Roll(t, seed)) : Roll(t, seed);
        IReadOnlyList<SavedMod> Of(ModSection s) => [.. item.Mods.Where(m => m.Section == s).Select(m => new SavedMod(m.Hash, [.. m.Values], m.Flags))];
        return new(inventory, 0, 0, t.Type.Hash, 1, ItemLevel: (byte)t.Level, Rarity: (byte)t.Rarity, Mods: Of(ModSection.Explicit), Implicits: Of(ModSection.Implicit),
            Unidentified: t.Unidentified, Craft: new(t.Quality, t.Corrupted, (byte)t.Fractured, t.Mirrored,
                Enchants: t.Enchants is { } e ? [.. e.Select(m => new SavedMod(m.Hash, [.. m.Values], m.Flags))] : null, Sanctified: t.Sanctified));
    }

    static InstanceSessionPoe2 Enter(IEnumerable<SavedItem> items, int seed, List<IReadOnlyList<SavedItem>>? saves = null, List<string>? log = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), itemTypes: Types, items: [.. items], mods: Mods, random: new Random(seed),
            onItems: saves is null ? null : saves.Add, gemTable: LazyGems.Value)
        {
            CraftingData = Data, CurrencyLog = log is null ? null : log.Add,
            UniqueRoller = (type, random) => LazyUniques.Value.ChanceUnique(type, Types, random),
            ClassUniqueRoller = (type, level, random) => LazyUniques.Value.ClassUnique(type, Types, random, level),
            ClassUniqueBases = type => LazyUniques.Value.ClassBases(type, Types),
        };
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    sealed record Result(bool Done, Item? Before, Item? After, IReadOnlyList<byte[]> Reply, int Left, InstanceSessionPoe2 Session, string Why);

    static uint Wears(Poe2Items.ItemType type) => type.ClassName switch
    {
        "Ring" => 7, "Amulet" => 6, "Body Armour" => 2, "Bow" or "Wand" or "Staff" => 3, "Helmet" => 5, "Gloves" => 9, "Boots" => 10, "Belt" => 11, var other => throw new ArgumentException(other),
    };

    // One use of the currency on the target, two of it in the stack, with what else must hold for every use.
    static Result Use(string currency, Target target, int seed = 1, params string[] omens)
    {
        uint inventory = target.Worn ? Wears(target.Type) : Main;
        var saves = new List<IReadOnlyList<SavedItem>>();
        var log = new List<string>();
        var orb = Types[currency];
        var session = Enter([Saved(target, inventory, seed), new(Main, 11, 4, orb.Hash, 2),
            .. omens.Select((o, i) => new SavedItem(Main, (byte)(6 + i), 4, Types[C + o].Hash, 1))], seed, saves, log);
        // An omen is not active in a save: its right-click makes it so.
        foreach (var omen in omens)
            session.Handle(Convert.FromHexString($"007000{Main:X8}{session.MainInventory.Single(e => e.Item.TypeHash == Types[C + omen].Hash).Id:X8}"), 0);
        Assert.Equal(omens.Select(o => C + o).Order(), session.ActiveOmens.Order());
        log.Clear();
        IReadOnlyList<Poe2Inventory.Entry> In() => inventory == Main ? session.MainInventory : session.Worn[(byte)(inventory - 1)];
        var before = In().Single(e => e.Item.TypeHash == target.Type.Hash);
        var orbEntry = session.MainInventory.Single(e => e.Item.TypeHash == orb.Hash);
        int savesBefore = saves.Count;
        var reply = session.Handle(Convert.FromHexString($"008F00{Main:X8}{orbEntry.Id:X8}{inventory:X8}{before.Id:X8}"), 0);
        var after = In().FirstOrDefault(e => e.X == before.X && e.Y == before.Y && e.Item.TypeHash != orb.Hash)?.Item;
        int left = session.MainInventory.Where(e => e.Item.TypeHash == orb.Hash).Sum(e => e.Item.StackSize);
        bool done = reply.Count > 0;
        string what = $"{orb.Name} on {target}";
        Assert.True(left == (done ? 1 : 2), $"{what}: {left} left, answered {done}");
        if (!done)
        {
            Assert.True(before.Item == after, $"{what}: refused but changed");
            Assert.True(saves.Count == savesBefore, $"{what}: refused but saved");
            Assert.Contains("refused", Assert.Single(log));
        }
        else
        {
            Assert.True(saves.Count > savesBefore, $"{what}: not saved");
            Assert.All(reply.Take(2), m => Assert.Equal("00DE", Convert.ToHexString(m, 0, 2)));
            // What the save brings back is what the client was told.
            if (after is not null)
            {
                var again = Enter(saves[^1], seed);
                var back = (inventory == Main ? again.MainInventory : again.Worn[(byte)(inventory - 1)])
                    .FirstOrDefault(e => e.X == before.X && e.Y == before.Y)?.Item;
                Assert.True(back is not null && Convert.ToHexString(back.Payload()) == Convert.ToHexString(after.Payload()),
                    $"{what}: the save gives another item\n{Convert.ToHexString(after.Payload())}\n{(back is null ? "" : Convert.ToHexString(back.Payload()))}");
            }
        }
        return new(done, before.Item, after, reply, left, session, log.LastOrDefault() ?? "");
    }

    // What a currency is for: a valid target, the rarities it takes, whether a worn or unidentified one does, a wrong class,
    // the lowest item level.
    sealed record Rule(string Currency, Target Good, ItemRarity[] Rarities, bool Worn, bool Unidentified, string? WrongClass, int Minimum = 0, bool Vaal = false);

    static IEnumerable<Rule> Rules()
    {
        const ItemRarity N = ItemRarity.Normal, M = ItemRarity.Magic, R = ItemRarity.Rare, U = ItemRarity.Unique;
        Poe2Items.ItemType ring = Base("Ring"), armour = Base("Body Armour"), bow = Base("Bow"), wand = Base("Wand"), flask = Base("LifeFlask");
        int Min(string id) => Data.MinimumModLevel(C + id);
        foreach (string tier in new[] { "", "2", "3" })
        {
            yield return new(C + "CurrencyUpgradeToMagic" + tier, new(armour, N), [N], true, false, null, Min("CurrencyUpgradeToMagic" + tier));
            yield return new(C + "CurrencyAddModToMagic" + tier, new(armour, M, 1), [M], true, false, null, Min("CurrencyAddModToMagic" + tier));
            yield return new(C + "CurrencyUpgradeMagicToRare" + tier, new(armour, M, 2), [M], true, false, "LifeFlask", Min("CurrencyUpgradeMagicToRare" + tier));
            yield return new(C + "CurrencyAddModToRare" + tier, new(armour, R, 4), [R], true, false, null, Min("CurrencyAddModToRare" + tier));
            yield return new(C + "CurrencyRerollRare" + tier, new(armour, R, 4), [R], true, false, null, Min("CurrencyRerollRare" + tier));
        }
        yield return new(Poe2Crafting.OrbOfAlchemy, new(armour, N), [N, M], true, false, "LifeFlask");
        yield return new(Poe2Crafting.OrbOfAnnulment, new(armour, R, 4), [M, R], true, false, null);
        yield return new(Poe2Crafting.DivineOrb, new(armour, R, 4), [N, M, R], true, false, null);   // no rarity in the client's check (0x142150da0), and this one has an implicit
        yield return new(Poe2Crafting.FracturingOrb, new(armour, R, 4), [R], false, false, null);
        yield return new(Poe2Crafting.VaalOrb, new(armour, R, 4), [N, M, R], false, false, null, Vaal: true);
        yield return new(Poe2Crafting.MirrorOfKalandra, new(armour, R, 4), [N, M, R], true, true, null);
        yield return new(Poe2Crafting.BlacksmithsWhetstone, new(bow, R, 4), [N, M, R], true, true, "Body Armour");
        yield return new(Poe2Crafting.ArmourersScrap, new(armour, R, 4), [N, M, R], true, true, "Bow");
        yield return new(Poe2Crafting.ArcanistsEtcher, new(wand, R, 4), [N, M, R], true, true, "Bow");
        yield return new(Poe2Crafting.GlassblowersBauble, new(flask, M, 1), [N, M], true, true, "Bow");
        yield return new(Poe2Crafting.ArtificersOrb, new(armour, R, 4), [N, M, R], true, true, "Ring");
        foreach (var c in Data.Catalysts)
            yield return new(c.Id, new(Base(c.Classes[0]), R, c.Classes[0] == "Jewel" ? 3 : 4), [N, M, R], true, true, c.Classes[0] == "Ring" ? "Belt" : "Ring");
        foreach (var bone in Data.AbyssBones.Values.Where(b => Types.ContainsKey(b.Id)))
            if (Types.Values.Any(t => t.ClassName == bone.Classes[0] && Mods.Candidates(Poe2ModTable.TagsOf(t), 82, null, []).Any()))
                yield return new(bone.Id, new(Base(bone.Classes[0]), R, bone.Classes[0] == "Jewel" ? 3 : 4, bone.MaximumItemLevel > 0 ? bone.MaximumItemLevel : 82),
                    [R], false, false, bone.Classes.Contains("Ring") ? "Body Armour" : "Ring");
        _ = U;
    }

    [RealDataFact]
    public void Every_currency_takes_its_target_and_refuses_every_other_state()
    {
        var failures = new List<string>();
        int uses = 0, refusals = 0;
        void Expect(string what, Rule rule, Target target, bool expected, int seeds = 1)
        {
            for (int seed = 1; seed <= seeds; seed++)
            {
                Result result;
                try { result = Use(rule.Currency, target, seed); }
                catch (Exception e) { failures.Add($"{Types[rule.Currency].Name}, {what}: {e.Message}"); return; }
                if (result.Done != expected) { failures.Add($"{Types[rule.Currency].Name}, {what}: {(result.Done ? "taken" : result.Why)}"); return; }
                if (result.Done) uses++; else refusals++;
            }
        }
        foreach (var rule in Rules())
        {
            Expect("good", rule, rule.Good, true, 5);
            foreach (var rarity in new[] { ItemRarity.Normal, ItemRarity.Magic, ItemRarity.Rare })
                if (Poe2ModTable.AllowsRarity(rule.Good.Type, rarity))
                    Expect($"{rarity}", rule, rule.Good with { Rarity = rarity, Affixes = rarity == ItemRarity.Normal ? 0 : rarity == ItemRarity.Magic ? 1 : rule.Good.Type.ClassName == "Jewel" ? 3 : 4 },
                        rule.Rarities.Contains(rarity));
            Expect("corrupted", rule, rule.Good with { Corrupted = true }, false);
            Expect("mirrored", rule, rule.Good with { Mirrored = true }, false);
            Expect("sanctified", rule, rule.Good with { Sanctified = true }, false);
            if (rule.Good.Type.ClassName is "Ring" or "Body Armour" or "Bow" or "Wand") Expect("worn", rule, rule.Good with { Worn = true }, rule.Worn);
            if (rule.Good.Rarity != ItemRarity.Normal) Expect("unidentified", rule, rule.Good with { Unidentified = true }, rule.Unidentified);
            if (rule.WrongClass is { } klass) Expect("wrong class", rule, rule.Good with { Type = Base(klass), Affixes = Math.Min(rule.Good.Affixes, klass == "LifeFlask" ? 2 : 4) }, false);
            if (rule.Minimum > 0)
            {
                Expect("level below", rule, rule.Good with { Level = rule.Minimum - 1 }, false);
                Expect("level at", rule, rule.Good with { Level = rule.Minimum }, true);
            }
        }
        output.WriteLine($"{Rules().Count()} currencies, {uses} uses, {refusals} refusals");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // The weight table of the data (poe2db's estimates, Poe2ModTable) for a first modifier, with the orb's minimum level written
    // out again here: a tier below it counts only when its modifier (kind, type, families) has none at or above it, then its best.
    static Dictionary<ushort, double> Expected(Poe2Items.ItemType type, int level, int minimum)
    {
        var all = Mods.Candidates(Poe2ModTable.TagsOf(type), level, null, []).ToList();
        var pool = all.GroupBy(c => (c.Mod.Kind, c.Mod.Type, string.Join('|', c.Mod.Families))).SelectMany(g =>
            g.Any(c => c.Mod.Level >= minimum) ? g.Where(c => c.Mod.Level >= minimum) : g.Where(c => c.Mod.Level == g.Max(x => x.Mod.Level))).ToList();
        double total = pool.Sum(c => (double)c.Weight);
        return pool.ToDictionary(c => c.Mod.Hash, c => c.Weight / total);
    }

    [RealDataTheory]
    [InParts(3)]
    public void Random_modifiers_come_by_their_weights(int part, int parts)
    {
        const int Rolls = 20000;
        foreach (var (klass, tier) in InPartsAttribute.Of(new[] { "Body Armour", "Bow", "Ring", "Wand", "Belt", "Jewel", "LifeFlask" }.SelectMany(k => new[] { "", "2", "3" }.Select(t => (Class: k, Tier: t))), part, parts))
            {
                var type = Base(klass);
                string orb = Poe2Currency.OrbOfTransmutation + tier;
                var expected = Expected(type, 82, Data.MinimumModLevel(orb));
                var seen = new Dictionary<ushort, int>();
                var random = new Random(20261225);
                var plain = Poe2Items.Create(type, 1, random) with { ItemLevel = 82 };
                for (int n = 0; n < Rolls; n++)
                {
                    ushort hash = Poe2Crafting.Apply(orb, plain, type, new(Mods, random) { Data = Data })!.Item.Mods.Single(m => m.Section == ModSection.Explicit).Hash;
                    Assert.True(expected.ContainsKey(hash), $"{klass}{tier}: {Mods.ByHash(hash)!.Id} is below the minimum or not for the item");
                    seen[hash] = seen.GetValueOrDefault(hash) + 1;
                }
                // Chi-squared over the modifiers expected at least five times, the rest together; mean = degrees, variance = 2 x degrees.
                var big = expected.Where(e => e.Value * Rolls >= 5).ToList();
                double chi = big.Sum(e => Math.Pow(seen.GetValueOrDefault(e.Key) - e.Value * Rolls, 2) / (e.Value * Rolls));
                int degrees = big.Count - (big.Count == expected.Count ? 1 : 0);
                output.WriteLine($"{klass}{tier}: {expected.Count} modifiers, chi-squared {chi:F1} for {degrees}");
                Assert.True(chi < degrees + 5 * Math.Sqrt(2 * Math.Max(1, degrees)), $"{klass}{tier}: chi-squared {chi:F1} for {degrees}");
            }
    }

    // Chi-squared against equal shares, the bound of the test above.
    void Equal<T>(string what, IEnumerable<T> drawn, int outcomes) where T : notnull
    {
        var seen = drawn.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        double expected = seen.Values.Sum() / (double)outcomes, chi = seen.Values.Sum(n => Math.Pow(n - expected, 2) / expected) + (outcomes - seen.Count) * expected;
        output.WriteLine($"{what}: {string.Join(", ", seen.Select(s => $"{s.Key} {s.Value}"))}; chi-squared {chi:F1} for {outcomes - 1}");
        Assert.True(seen.Count <= outcomes && chi < outcomes - 1 + 5 * Math.Sqrt(2 * (outcomes - 1)), $"{what}: chi-squared {chi:F1} for {outcomes - 1}");
    }

    // The removed modifier: each as likely as the others (the orbs' "a random modifier"). The Vaal Orb: four outcomes, a quarter
    // each (web:poe2wiki.net/wiki/Corrupted, "seem to be all equally likely").
    [RealDataFact]
    public void Removals_and_corruptions_come_evenly()
    {
        const int Rolls = 8000;
        var random = new Random(20261226);
        var type = Base("Body Armour");
        var rare = Poe2Items.Create(type, 1, random) with { ItemLevel = 82, Rarity = ItemRarity.Rare };
        for (int n = 0; n < 6; n++)
            rare = rare with { Mods = [.. rare.Mods, Mods.RollAffix(rare, type, random, rarity: ItemRarity.Rare, kind: n % 2 == 0 ? Poe2ModTable.Prefix : Poe2ModTable.Suffix)!] };
        Item After(string orb, Item item) => Poe2Crafting.Apply(orb, item, type, new(Mods, random) { Data = Data })!.Item;
        Assert.Equal(6, Hashes(rare).Length);

        Equal("Orb of Annulment", Enumerable.Range(0, Rolls).Select(_ => Assert.Single(Hashes(rare).Except(Hashes(After(Poe2Crafting.OrbOfAnnulment, rare))))), 6);
        Equal("Fracturing Orb", Enumerable.Range(0, Rolls).Select(_ =>
        {
            var after = After(Poe2Crafting.FracturingOrb, rare);
            Assert.Equal(1, after.FracturedCount);
            return after.Mods.Where(m => m.Section == ModSection.Explicit).First().Hash;            // the fractured ones stand first
        }), 6);
        Equal("Vaal Orb", Enumerable.Range(0, Rolls).Select(_ =>
        {
            var after = After(Poe2Crafting.VaalOrb, rare);
            Assert.True(after.Corrupted);
            return after.Mods.Any(m => m.Section == ModSection.Enchant) ? "enchantment" : after.Sockets.Count > rare.Sockets.Count ? "socket"
                : Hashes(after).SequenceEqual(Hashes(rare)) ? "nothing" : "modifiers";
        }), 4);
    }

    // Waystones take the orbs, with the modifiers of their tier's tag. Tablets take the orbs of a magic item only: "You must unlock an
    // Atlas Passive Skill to use this item on a Tablet" (CurrencyPerItemClassConditions), and the server has no Atlas passives.
    [RealDataFact]
    public void Waystones_and_tablets_take_the_orbs()
    {
        var waystone = Types["Metadata/Items/Maps/MapKeyTier15"];
        var tablet = Types["Metadata/Items/TowerAugment/GenericAugment"];
        int Count(Item item, string? kind = null) => item.Mods.Count(m => m.Section == ModSection.Explicit && (kind is null || Mods.KindOf(m) == kind));
        void OnlyOwn(Item item, Poe2Items.ItemType type) => Assert.All(item.Mods.Where(m => m.Section == ModSection.Explicit), m =>
        {
            var row = Mods.ByHash(m.Hash)!;
            Assert.Equal(type == tablet ? Poe2ModTable.TabletDomain : Poe2ModTable.WaystoneDomain, row.Domain);
            Assert.True(Poe2ModTable.Weight(row, Poe2ModTable.TagsOf(type)) > 0, row.Id);
        });
        foreach (var type in new[] { waystone, tablet })
        {
            foreach (var (orb, from, affixes, to, count) in new[]
            {
                (Poe2Currency.OrbOfTransmutation, ItemRarity.Normal, 0, ItemRarity.Magic, 1), (Poe2Currency.OrbOfAugmentation, ItemRarity.Magic, 1, ItemRarity.Magic, 2),
                (Poe2Crafting.RegalOrb, ItemRarity.Magic, 2, ItemRarity.Rare, 3), (Poe2Crafting.OrbOfAlchemy, ItemRarity.Normal, 0, ItemRarity.Rare, 4),
                (Poe2Crafting.ExaltedOrb, ItemRarity.Rare, 3, ItemRarity.Rare, 4), (Poe2Crafting.ChaosOrb, ItemRarity.Rare, 4, ItemRarity.Rare, 4),
                (Poe2Crafting.OrbOfAnnulment, ItemRarity.Rare, 4, ItemRarity.Rare, 3), (Poe2Crafting.DivineOrb, ItemRarity.Rare, 4, ItemRarity.Rare, 4),
            })
                for (int seed = 1; seed <= 10; seed++)
                {
                    if (type == tablet && to == ItemRarity.Rare)
                    {
                        if (from != ItemRarity.Rare) Assert.False(Use(orb, new(type, from, affixes), seed).Done, $"{Types[orb].Name} on a tablet");
                        continue;
                    }
                    var use = Use(orb, new(type, from, affixes), seed);
                    Assert.True(use.Done, $"{Types[orb].Name} on {type.Name}: {use.Why}");
                    Assert.Equal((to, count), (use.After!.Rarity, Count(use.After)));
                    OnlyOwn(use.After, type);
                }
            if (type == waystone) Assert.False(Use(Poe2Crafting.ExaltedOrb, new(type, ItemRarity.Rare, 6)).Done);          // full
            Assert.Equal(type == waystone, Use(Poe2Crafting.FracturingOrb, new(type, ItemRarity.Rare, 4)).Done);
            Assert.Equal(type == waystone, Use(Poe2Crafting.VaalOrb, type == waystone ? new(type, ItemRarity.Rare, 4) : new(type, ItemRarity.Magic, 2)).Done);
            Assert.False(Use(Poe2Crafting.OrbOfChance, new(type, ItemRarity.Normal)).Done);
        }

        // The Vaal Orb on a rare waystone with two of each kind: a quarter each.
        var drawn = new List<string>();
        for (int seed = 1; seed <= 600; seed++)
        {
            var use = Use(Poe2Crafting.VaalOrb, new(waystone, ItemRarity.Rare, 4), seed);
            var after = use.After!;
            Assert.True(after.Corrupted);
            var type = Types.Values.Single(t => t.Hash == after.TypeHash);
            OnlyOwn(after, type);
            Assert.InRange(Count(after), 4, 8);
            if (type != waystone) Assert.Contains(type.WaystoneTier, new int?[] { 14, 16 });
            bool same = Hashes(use.Before!).All(Hashes(after).Contains);
            drawn.Add(type != waystone ? "tier" : Count(after, Poe2ModTable.Prefix) == 0 || Count(after, Poe2ModTable.Suffix) == 0 ? "one kind"
                : same ? "nothing or more" : "?");
        }
        Assert.DoesNotContain("?", drawn);
        Assert.InRange(drawn.Count(d => d == "tier"), 108, 192);                                     // 150 +- four standard deviations
        Assert.InRange(drawn.Count(d => d == "one kind"), 108, 192);
        Assert.InRange(drawn.Count(d => d == "nothing or more"), 251, 349);

        // The Chaotic omens: every modifier new and none of the kind named; on a body armour the omen stays.
        foreach (var (omen, tag) in new[] { (Poe2Crafting.OmenChaoticRarity, "map_item_rarity"), (Poe2Crafting.OmenChaoticQuantity, "map_pack_size"),
            (Poe2Crafting.OmenChaoticMonsters, "map_monster_rarity"), (Poe2Crafting.OmenChaoticEffectiveness, "map_monster_potency") })
        {
            bool without = false;
            for (int seed = 1; seed <= 20; seed++)
            {
                var with = Use(Poe2Crafting.ChaosOrb, new(waystone, ItemRarity.Rare, 4), seed, omen);
                Assert.True(with.Done);
                Assert.Equal(4, Count(with.After!));
                Assert.DoesNotContain(with.After!.Mods.Where(m => m.Section == ModSection.Explicit), m => Mods.ByHash(m.Hash)!.HasModTag(tag));
                Assert.Empty(with.Session.ActiveOmens);
                without |= Use(Poe2Crafting.ChaosOrb, new(waystone, ItemRarity.Rare, 4), seed).After!.Mods.Any(m => Mods.ByHash(m.Hash)?.HasModTag(tag) == true);
            }
            Assert.True(without, omen);
            Assert.Single(Use(Poe2Crafting.ChaosOrb, new(Base("Body Armour"), ItemRarity.Rare, 4), 1, omen).Session.ActiveOmens);
        }
    }

    static ushort[] Hashes(Item item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => m.Hash)];

    [RealDataFact]
    public void The_scroll_of_wisdom_identifies_and_the_orbs_of_sacrifice_upgrade_an_enchantment()
    {
        foreach (var target in new Target[] { new(Base("Ring"), ItemRarity.Rare, 4, Unidentified: true), new(Base("Bow"), ItemRarity.Magic, 2, Unidentified: true), new(Base("Bow"), ItemRarity.Magic, 2, Unidentified: true, Worn: true) })
        {
            var use = Use(Poe2Currency.ScrollOfWisdom, target);
            Assert.True(use.Done && use.After!.Identified && !use.Before!.Identified, use.Why);
            Assert.Equal(Hashes(use.Before!), Hashes(use.After!));
            Assert.False(Use(Poe2Currency.ScrollOfWisdom, target with { Unidentified = false }).Done);
        }

        foreach (var (orb, klass, wrong) in new[] { (Poe2Crafting.SacrificeWeapon, "Bow", "Ring"), (Poe2Crafting.SacrificeArmour, "Body Armour", "Bow"),
            (Poe2Crafting.SacrificeJewellery, "Ring", "Bow"), (Poe2Crafting.SacrificeJewel, "Jewel", "Ring") })
        {
            var type = Base(klass);
            var plain = Poe2Items.Create(type, 1, new Random(1)) with { ItemLevel = 82 };
            // An enchantment that has an upgrade (four of the jewels' have none).
            var enchant = Enumerable.Range(1, 50).Select(seed => Mods.RollCorruptedImplicit(plain, type, new Random(seed))!)
                .First(m => Mods.ById("CorruptionUpgrade" + Mods.ByHash(m.Hash)!.Id["Corruption".Length..]) is not null);
            int count = klass == "Jewel" ? 3 : 4;
            var good = new Target(type, ItemRarity.Rare, count, Corrupted: true, Enchants: [enchant]);
            var use = Use(orb, good);
            Assert.True(use.Done, $"{Types[orb].Name}: {use.Why}");
            Assert.Equal("CorruptionUpgrade" + Mods.ByHash(enchant.Hash)!.Id["Corruption".Length..], Mods.ByHash(use.After!.Mods.Single(m => m.Section == ModSection.Enchant).Hash)!.Id);
            Assert.Equal(count - 1, Hashes(use.After).Length);
            foreach (var (state, other) in new[] { ("not corrupted", good with { Corrupted = false }), ("magic", good with { Rarity = ItemRarity.Magic, Affixes = 1 }), ("no enchantment", good with { Enchants = null }),
                ("another class", good with { Type = Base(wrong) }), ("mirrored", good with { Mirrored = true }) })
                Assert.False(Use(orb, other).Done, $"{Types[orb].Name}, {state}");
        }
    }

    // Every uncut gem of the data through the window's own message (C→S 0x5f, a support 0x61): one goes, the gem comes at its level.
    [RealDataFact]
    public void Every_uncut_gem_is_cut_at_its_level()
    {
        var gems = LazyGems.Value;
        var failures = new List<string>();
        int cut = 0;
        foreach (var uncut in gems.UncutGems.Where(u => Types.ContainsKey(u.Id)))
        {
            bool support = uncut.Kind == Poe2Gems.SupportKind;
            var gem = gems.Gems.First(g => g.Kind == uncut.Kind && g.CutFrom(uncut.Tier));
            var session = Enter([new(Main, 0, 0, uncut.Hash, 1)], 1);
            uint item = session.MainInventory.Single().Id;
            string head = $"{(support ? "0061" : "005F")}00{gem.Hash:X8}{Main:X8}{item:X8}";
            var reply = session.Handle(Convert.FromHexString(head + (support ? "0000000000000000FFFF" : "000000000000000000000000FFFF")), 0);
            int level = Math.Max(1, uncut.Tier);
            bool made = support ? session.MainInventory.Single().Item.TypeHash == gem.Hash : session.MainInventory.Count == 0 && session.Gems.SequenceEqual([Poe2Gems.Encode(gem.Row, level, 0)]);
            if (reply.Count == 0 || !made) failures.Add($"{uncut.Name} ({uncut.Id}) to {gem.Name}: {reply.Count} messages");
            else cut++;
        }
        output.WriteLine($"{cut} uncut gems");
        Assert.True(failures.Count == 0 && cut > 0, string.Join("\n", failures));
    }

    // One use in up to twenty seeds: a target rolled at random may already have the modifier's family.
    static Result? AnyUse(string currency, Target target, params string[] omens)
    {
        for (int seed = 1; seed <= 20; seed++)
            if (Use(currency, target, seed, omens) is { Done: true } done) return done;
        return null;
    }

    static List<ItemMod> Added(Result r) => [.. r.After!.Mods.Where(m => m.Section == ModSection.Explicit && !r.Before!.Mods.Any(b => b.Section == m.Section && b.Hash == m.Hash))];

    [RealDataTheory]
    [InParts(18)]
    public void Every_essence_gives_its_modifier_on_each_of_its_classes(int part, int parts)
    {
        var failures = new List<string>();
        var works = new HashSet<string>();
        int cases = 0;
        foreach (var essence in InPartsAttribute.Of(Data.Essences.Where(e => Types.ContainsKey(e.Id)), part, parts))
            foreach (var row in essence.Mods)
                foreach (string klass in row.Classes.Where(k => Types.Values.Any(t => t.ClassName == k && Item.CanSerialize(t.Components) && !Poe2Items.IsBejewelled(t) && t.Components.Contains("Mods"))))
                {
                    if (essence.Mods.First(m => m.Classes.Contains(klass)) != row) continue;
                    string what = $"{Types[essence.Id].Name} on {klass}";
                    var good = new Target(Base(klass), essence.Removes ? ItemRarity.Rare : ItemRarity.Magic, essence.Removes ? 4 : 1);
                    cases++;
                    if (AnyUse(essence.Id, good) is not { } done) { failures.Add($"{what}: refused{(row.Mod is null && row.Outcomes.Count == 0 ? $" ({row.Text})" : "")}"); continue; }
                    works.Add(essence.Id);
                    var allowed = row.Mod is { } id ? [id] : row.Outcomes;
                    var added = Added(done);
                    if (added.Count != 1 || !allowed.Contains(Mods.ByHash(added[0].Hash)!.Id)) failures.Add($"{what}: gave {string.Join(", ", added.Select(m => Mods.ByHash(m.Hash)?.Id))}");
                    if (done.After!.Rarity != ItemRarity.Rare) failures.Add($"{what}: {done.After.Rarity}");
                    int before = done.Before!.Mods.Count(m => m.Section == ModSection.Explicit), after = done.After.Mods.Count(m => m.Section == ModSection.Explicit);
                    if (after != before + (essence.Removes ? 0 : 1)) failures.Add($"{what}: {before} -> {after} modifiers");
                    if (essence.Fractures && done.After.FracturedCount != 1) failures.Add($"{what}: not fractured");
                    foreach (var (state, wrong) in new[] { ("corrupted", good with { Corrupted = true }), ("mirrored", good with { Mirrored = true }), ("unidentified", good with { Unidentified = true }),
                        ("rarity", good with { Rarity = essence.Removes ? ItemRarity.Magic : ItemRarity.Rare, Affixes = essence.Removes ? 1 : 4 }) })
                        if (AnyUse(essence.Id, wrong) is not null) failures.Add($"{what}, {state}: taken");
                    if (klass is "Ring" or "Amulet" or "Body Armour" or "Helmet" or "Gloves" or "Boots" or "Belt" && AnyUse(essence.Id, good with { Worn = true }) is not null)
                        failures.Add($"{what}, worn: taken");
                }
        output.WriteLine($"{works.Count} of {Data.Essences.Count(e => Types.ContainsKey(e.Id))} essences and alloys work, {cases} classes");
        foreach (string f in failures) output.WriteLine(f);
        Assert.True(cases > 0);
        // A special effect without a modifier: the Essence of Delirium's notable (Agents/docs/poe2-currency.md, open).
        Assert.DoesNotContain(failures, f => !f.Contains("Allocates a random Notable"));
    }

    [RealDataFact]
    public void Every_distilled_emotion_gives_its_modifier_on_each_jewel_kind()
    {
        var failures = new List<string>();
        int cases = 0, works = 0;
        foreach (var emotion in Data.LiquidEmotions.Values)
            foreach (var (kind, pair) in emotion.Mods)
            {
                var jewel = Types.Values.Where(t => Poe2Items.IsJewel(t) && Item.CanSerialize(t.Components) && Poe2Crafting.JewelKind(t) == kind
                    && t.Tags!.Contains("radius_jewel") == emotion.Radius).OrderBy(t => t.Row).FirstOrDefault();
                string what = $"{Types[emotion.Id].Name} on {kind}{(emotion.Radius ? " (Time-Lost)" : "")}";
                if (jewel is null) { failures.Add($"{what}: no such jewel"); continue; }
                cases++;
                var good = new Target(jewel, ItemRarity.Rare, 3);
                var use = AnyUse(emotion.Id, good);
                if (pair.Prefix is null && pair.Suffix is null)
                {
                    // LiquidEmotionOutcomes has nothing for the Diamonds of most emotions.
                    if (use is not null) failures.Add($"{what}: taken without an outcome");
                    continue;
                }
                if (use is not { } done) { failures.Add($"{what}: refused"); continue; }
                works++;
                // The jewel may have had the very modifier: that one may go and come again.
                var added = Added(done);
                var ids = (added.Count > 0 ? added : done.After!.Mods.Where(m => m.Section == ModSection.Explicit).ToList()).Select(m => Mods.ByHash(m.Hash)!.Id).ToList();
                if (added.Count > 1 || !ids.Any(id => id == pair.Prefix || id == pair.Suffix)) failures.Add($"{what}: wrong modifier");
                if (done.After!.FracturedCount != (emotion.Fractures ? 1 : 0)) failures.Add($"{what}: {done.After.FracturedCount} fractured");
                var other = Types.Values.First(t => Poe2Items.IsJewel(t) && Item.CanSerialize(t.Components) && Poe2Crafting.JewelKind(t) == kind && t.Tags!.Contains("radius_jewel") != emotion.Radius);
                foreach (var (state, wrong) in new[] { ("corrupted", good with { Corrupted = true }), ("magic", good with { Rarity = ItemRarity.Magic, Affixes = 1 }), ("the other jewels", good with { Type = other }),
                    ("a ring", new Target(Base("Ring"), ItemRarity.Rare, 4)), ("unidentified", good with { Unidentified = true }) })
                    if (AnyUse(emotion.Id, wrong) is not null) failures.Add($"{what}, {state}: taken");
            }
        output.WriteLine($"{Data.LiquidEmotions.Count} emotions, {cases} jewel kinds, {works} with an outcome");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [RealDataFact]
    public void Every_crafting_omen_is_spent_only_by_its_currency()
    {
        const string P = "CurrencyPerfectEssence";
        string essence = Data.Essences.First(e => e.Perfect && e.Removes && e.Id.Contains(P) && e.Mods.Any(m => m.Classes.Contains("Body Armour") && m.Mod is not null)).Id;
        var armour = Base("Body Armour");
        Target rare = new(armour, ItemRarity.Rare, 4), magic = new(armour, ItemRarity.Magic, 1), normal = new(armour, ItemRarity.Normal);
        var chanced = Types.Values.Where(t => t.ClassName == "Body Armour" && Item.CanSerialize(t.Components)).OrderBy(t => t.Row)
            .First(t => LazyUniques.Value.ChanceUnique(t, Types, new Random(1), 82) is not null);      // a base with a unique
        var bone = Data.AbyssBones.Values.First(b => b.LichOmens && b.Classes.Contains("Ring") && b.MaximumItemLevel == 0);
        var ring = new Target(Base("Ring"), ItemRarity.Rare, 4);
        var desecrated = Use(bone.Id, ring).After!;
        (string Omen, string Currency, Target On)[] omens =
        [
            (Poe2Crafting.OmenWhittling, Poe2Crafting.ChaosOrb, rare), (Poe2Crafting.OmenSinistralErasure, Poe2Crafting.ChaosOrb, rare), (Poe2Crafting.OmenDextralErasure, Poe2Crafting.ChaosOrb, rare),
            (Poe2Crafting.OmenSinistralAlchemy, Poe2Crafting.OrbOfAlchemy, normal), (Poe2Crafting.OmenDextralAlchemy, Poe2Crafting.OrbOfAlchemy, normal),
            (Poe2Crafting.OmenSinistralCoronation, Poe2Crafting.RegalOrb, magic), (Poe2Crafting.OmenDextralCoronation, Poe2Crafting.RegalOrb, magic), (Poe2Crafting.OmenHomogenisingCoronation, Poe2Crafting.RegalOrb, magic),
            (Poe2Crafting.OmenCorruption, Poe2Crafting.VaalOrb, rare), (Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.ExaltedOrb, rare with { Affixes = 2 }),
            (Poe2Crafting.OmenSinistralExaltation, Poe2Crafting.ExaltedOrb, rare), (Poe2Crafting.OmenDextralExaltation, Poe2Crafting.ExaltedOrb, rare), (Poe2Crafting.OmenHomogenisingExaltation, Poe2Crafting.ExaltedOrb, rare),
            (Poe2Crafting.OmenGreaterAnnulment, Poe2Crafting.OrbOfAnnulment, rare), (Poe2Crafting.OmenSinistralAnnulment, Poe2Crafting.OrbOfAnnulment, rare), (Poe2Crafting.OmenDextralAnnulment, Poe2Crafting.OrbOfAnnulment, rare),
            (Poe2Crafting.OmenBlessed, Poe2Crafting.DivineOrb, ring), (Poe2Crafting.OmenSanctification, Poe2Crafting.DivineOrb, rare), (Poe2Crafting.OmenChance, Poe2Crafting.OrbOfChance, new(chanced, ItemRarity.Normal)), (Poe2Crafting.OmenAncients, Poe2Crafting.OrbOfChance, normal),
            (Poe2Crafting.OmenSinistralCrystallisation, essence, rare), (Poe2Crafting.OmenDextralCrystallisation, essence, rare),
            (Poe2Crafting.OmenSovereign, bone.Id, ring), (Poe2Crafting.OmenLiege, bone.Id, ring), (Poe2Crafting.OmenBlackblooded, bone.Id, ring), (Poe2Crafting.OmenPutrefaction, bone.Id, ring),
            (Poe2Crafting.OmenSinistralNecromancy, bone.Id, ring), (Poe2Crafting.OmenDextralNecromancy, bone.Id, ring),
            (Poe2Crafting.OmenLight, Poe2Crafting.OrbOfAnnulment, ring with { Affixes = 3, Mods = [.. desecrated.Mods.Where(m => m.Desecrated || m.Section == ModSection.Explicit && Poe2Crafting.IsDesecrated(Mods, m)).Take(1)] }),
        ];
        var failures = new List<string>();
        foreach (var (omen, currency, on) in omens)
        {
            string name = Types[C + omen].Name;
            int Left(Result r) => r.Session.MainInventory.Where(e => e.Item.TypeHash == Types[C + omen].Hash).Sum(e => e.Item.StackSize);
            if (AnyUse(currency, on, omen) is not { } done) { failures.Add($"{name}: {Types[currency].Name} refused"); continue; }
            if (Left(done) != 0) failures.Add($"{name}: not spent by {Types[currency].Name}");
            if (omen is Poe2Crafting.OmenHomogenisingCoronation or Poe2Crafting.OmenHomogenisingExaltation)
                for (int seed = 1; seed <= 20; seed++)
                    if (Use(currency, on, seed, omen) is { Done: true } same && !Mods.ByHash(Added(same).Single().Hash)!.ModTags!
                        .Intersect(same.Before!.Mods.SelectMany(m => Mods.ByHash(m.Hash)?.ModTags ?? [])).Any()) failures.Add($"{name}: added a modifier of another type");
            if (omen == Poe2Crafting.OmenChance && Enumerable.Range(1, 20).Any(seed => Use(currency, on, seed, omen).After is null)) failures.Add($"{name}: the item was destroyed");
            // Another currency that works on the same kind of item leaves it, active still.
            var (other, target) = currency == Poe2Crafting.ArtificersOrb ? (Poe2Crafting.ArmourersScrap, rare) : (Poe2Crafting.ArmourersScrap, rare);
            if (AnyUse(other, target, omen) is not { } plain || Left(plain) != 1 || plain.Session.ActiveOmens.Count != 1) failures.Add($"{name}: spent by {Types[other].Name}");
        }
        output.WriteLine($"{omens.Length} omens");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // Sinistral: prefixes, Dextral: suffixes (the omens' texts), for the modifier that comes or the one that goes.
    [RealDataFact]
    public void A_sinistral_omen_moves_prefixes_and_a_dextral_one_suffixes()
    {
        string essence = Data.Essences.First(e => e.Perfect && e.Removes && e.Id.Contains("CurrencyPerfectEssence") && e.Mods.Any(m => m.Classes.Contains("Body Armour") && m.Mod is not null)).Id;
        var bone = Data.AbyssBones.Values.First(b => b.LichOmens && b.Classes.Contains("Ring") && b.MaximumItemLevel == 0);
        var armour = Base("Body Armour");
        Target rare = new(armour, ItemRarity.Rare, 4), magic = new(armour, ItemRarity.Magic, 0), ring = new(Base("Ring"), ItemRarity.Rare, 2);
        var kinds = new[] { Poe2ModTable.Prefix, Poe2ModTable.Suffix };
        foreach (var (omens, currency, on, comes) in new[]
        {
            (new[] { Poe2Crafting.OmenSinistralErasure, Poe2Crafting.OmenDextralErasure }, Poe2Crafting.ChaosOrb, rare, false), ([Poe2Crafting.OmenSinistralAnnulment, Poe2Crafting.OmenDextralAnnulment], Poe2Crafting.OrbOfAnnulment, rare, false),
            ([Poe2Crafting.OmenSinistralCrystallisation, Poe2Crafting.OmenDextralCrystallisation], essence, rare, false), ([Poe2Crafting.OmenSinistralCoronation, Poe2Crafting.OmenDextralCoronation], Poe2Crafting.RegalOrb, magic, true),
            ([Poe2Crafting.OmenSinistralExaltation, Poe2Crafting.OmenDextralExaltation], Poe2Crafting.ExaltedOrb, rare, true), ([Poe2Crafting.OmenSinistralNecromancy, Poe2Crafting.OmenDextralNecromancy], bone.Id, ring, true),
        })
            for (int k = 0; k < 2; k++)
            {
                int uses = 0;
                for (int seed = 1; seed <= 20; seed++)
                {
                    if (Use(currency, on, seed, omens[k]) is not { Done: true } use) continue;
                    ushort[] before = Hashes(use.Before!), after = Hashes(use.After!);
                    if (!comes && before.Except(after).Count() != 1) continue;              // the very modifier went and came again
                    Assert.Equal(kinds[k], Mods.ByHash(Assert.Single(comes ? after.Except(before) : before.Except(after)))!.Kind);
                    uses++;
                }
                Assert.True(uses > 0, $"{omens[k]}: never used");
            }
        // Alchemy: as many of the kind as the item may have, three, and one of the other.
        foreach (var (omen, prefixes) in new[] { (Poe2Crafting.OmenSinistralAlchemy, 3), (Poe2Crafting.OmenDextralAlchemy, 1) })
            Assert.Equal((prefixes, 4), (Hashes(Use(Poe2Crafting.OrbOfAlchemy, new(armour, ItemRarity.Normal), 1, omen).After!).Count(h => Mods.ByHash(h)!.Kind == Poe2ModTable.Prefix),
                Hashes(Use(Poe2Crafting.OrbOfAlchemy, new(armour, ItemRarity.Normal), 1, omen).After!).Length));
        // Whittling: the modifier of the lowest level goes.
        for (int seed = 1; seed <= 20; seed++)
        {
            var use = Use(Poe2Crafting.ChaosOrb, rare, seed, Poe2Crafting.OmenWhittling);
            var gone = Hashes(use.Before!).Except(Hashes(use.After!)).ToList();
            if (gone.Count == 1) Assert.Equal(Hashes(use.Before!).Min(h => Mods.ByHash(h)!.Level), Mods.ByHash(gone[0])!.Level);
        }
    }

    [RealDataFact]
    public void The_fluxes_turn_a_resistance_and_the_gem_currencies_a_gem()
    {
        var elements = new[] { ("CurrencyArcaneFluxFire", "fire"), ("CurrencyArcaneFluxCold", "cold"), ("CurrencyArcaneFluxLightning", "lightning"), ("CurrencyArcaneFluxChaos", "chaos") };
        ItemMod Resist(string element) => Poe2ModTable.Rolled(Mods.Mods.Where(m => m is { Source: Poe2ModTable.Regular, Domain: Poe2ModTable.ItemDomain } && m.Stats.Count == 1
            && m.Stats[0].Id == $"base_{element}_damage_resistance_%" && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(Base("Ring"))) > 0).OrderBy(m => m.Level).First(), new Random(1));
        foreach (var (id, element) in elements)
        {
            string from = element == "fire" ? "cold" : "fire";
            var good = new Target(Base("Ring"), ItemRarity.Rare, 1, Mods: [Resist(from)]);
            var done = AnyUse(C + id, good);
            Assert.NotNull(done);
            Assert.Contains($"base_{element}_damage_resistance_%", Mods.ByHash(Assert.Single(done.After!.Mods, m => m.Section == ModSection.Explicit).Hash)!.Stats.Select(s => s.Id));
            Assert.Null(AnyUse(C + id, good with { Corrupted = true }));
            Assert.Null(AnyUse(C + id, good with { Worn = true }));
            Assert.Null(AnyUse(C + id, good with { Rarity = ItemRarity.Magic }));
            Assert.Null(AnyUse(C + id, good with { Mods = [Resist(element)] }));               // nothing to turn
        }

        var gem = Types.Values.First(t => t.Id.EndsWith("/SkillGemIceNova", StringComparison.Ordinal));
        var support = LazyGems.Value.Gems.Where(g => g.Kind == Poe2Gems.SupportKind).Select(g => Types.GetValueOrDefault(g.Id)).First(t => t is not null && Item.CanSerialize(t.Components))!;
        var bag = new Target(gem, ItemRarity.Normal, Level: 0);
        foreach (var (orb, sockets) in new[] { (Poe2Crafting.LesserJewellersOrb, 3), (Poe2Crafting.GreaterJewellersOrb, 4), (Poe2Crafting.PerfectJewellersOrb, 5) })
        {
            Assert.Equal(sockets, Use(orb, bag).After!.Sockets.Count);
            Assert.False(Use(orb, bag with { Type = Base("Ring"), Level = 82 }).Done);
            Assert.False(Use(orb, bag with { Corrupted = true }).Done);
        }
        Assert.Equal(5, Use(Poe2Crafting.GemcuttersPrism, bag).After!.Quality);
        Assert.False(Use(Poe2Crafting.GemcuttersPrism, bag with { Quality = 20 }).Done);
        Assert.False(Use(Poe2Crafting.GemcuttersPrism, bag with { Type = support }).Done);
        Assert.False(Use(Poe2Crafting.VaalOrb, bag with { Type = support }).Done);
        Assert.True(Use(Poe2Crafting.VaalOrb, bag).After!.Corrupted);
        // Crystallised Corruption: gone or changed, half and half (web:maxroll); never the first outcome again, never a third time.
        int kept = 0;
        for (int seed = 1; seed <= 200; seed++)
        {
            var twice = Use(Poe2Crafting.CrystallisedCorruption, bag with { Corrupted = true }, seed);
            Assert.True(twice.Done);
            if (twice.After is not { } gem2) continue;
            kept++;
            Assert.True(gem2.TwiceCorrupted && gem2.Corrupted);
        }
        Assert.InRange(kept, 72, 128);                                                 // four standard deviations
        Assert.False(Use(Poe2Crafting.CrystallisedCorruption, bag).Done);

        var hidden = new Target(Base("Ring"), ItemRarity.Rare, 4, Unidentified: true);
        Assert.True(Use(Poe2Currency.ScrollOfWisdom, hidden).After!.Identified);
        Assert.False(Use(Poe2Currency.ScrollOfWisdom, hidden with { Unidentified = false }).Done);
    }

    // Each Thaumaturgic Flux on every gem with the tag: a skill gem below its level goes to it, a support and any other gem is refused.
    [RealDataFact]
    public void The_thaumaturgic_fluxes_raise_every_kalguuran_gem_and_no_other()
    {
        var gems = Types.Values.Where(t => t.Components.Contains("SkillGem") && t.Tags?.Contains(Poe2Crafting.KalguuranTag) == true).ToList();
        Assert.Equal(36, gems.Count);
        var fluxes = Types.Values.Where(t => Poe2Crafting.FluxLevel(t.Id) is not null).OrderBy(t => Poe2Crafting.FluxLevel(t.Id)).ToList();
        Assert.Equal(Enumerable.Range(1, 20), fluxes.Select(f => Poe2Crafting.FluxLevel(f.Id)!.Value));
        int raised = 0;
        foreach (var gem in gems)
        {
            var known = LazyGems.Value.FindHash(gem.Hash)!;
            var bag = new Target(gem, ItemRarity.Normal, Level: 0);
            if (known.Kind == Poe2Gems.SupportKind) { Assert.All(fluxes, f => Assert.False(Use(f.Id, bag).Done)); continue; }
            raised++;
            Assert.False(Use(fluxes[0].Id, bag).Done);                                      // level 1 already
            foreach (var flux in fluxes.Skip(1))
                Assert.Equal(Poe2Crafting.FluxLevel(flux.Id), known.ItemLevel(Use(flux.Id, bag).After!.GemExperience));
            Assert.Equal(20, known.ItemLevel(Use(fluxes[^1].Id, bag with { Corrupted = true }).After!.GemExperience));   // the client asks nothing about it
            Assert.False(Use(fluxes[^1].Id, bag with { Mirrored = true }).Done);
        }
        Assert.Equal(27, raised);
        Assert.False(Use(fluxes[^1].Id, new Target(Types.Values.First(t => t.Id.EndsWith("/SkillGemIceNova", StringComparison.Ordinal)), ItemRarity.Normal, Level: 0)).Done);
        Assert.False(Use(fluxes[^1].Id, new Target(Base("Ring"), ItemRarity.Rare, 4)).Done);
    }

    [RealDataFact]
    public void A_vaal_siphoner_goes_on_a_corrupted_rare_ring_or_amulet()
    {
        foreach (string klass in new[] { "Ring", "Amulet" })
        {
            var good = new Target(Base(klass), ItemRarity.Rare, 4, Level: 70, Corrupted: true);
            Assert.Equal(new Siphon(Data.Siphoner!.Hash, 0, 70), Use(Poe2Crafting.VaalSiphoner, good).After!.Siphon);
            Assert.Equal(new Siphon(Data.Siphoner.Hash, 0, 70), Use(Poe2Crafting.VaalSiphoner, good with { Worn = true }).After!.Siphon);
            foreach (var bad in new[] { good with { Corrupted = false }, good with { Unidentified = true }, good with { Rarity = ItemRarity.Magic, Affixes = 2 }, good with { Mirrored = true }, good with { Sanctified = true } })
                Assert.False(Use(Poe2Crafting.VaalSiphoner, bad).Done, bad.ToString());
        }
        Assert.False(Use(Poe2Crafting.VaalSiphoner, new Target(Base("Belt"), ItemRarity.Rare, 4, Corrupted: true)).Done);
        Assert.False(Use(Poe2Crafting.VaalSiphoner, new Target(Base("Body Armour"), ItemRarity.Rare, 4, Corrupted: true)).Done);
    }

    // The league bench's currencies on each class they name: what the marked modifier becomes, and the item levels they hold to.
    [RealDataFact]
    public void Every_bench_currency_makes_its_modifier_on_each_of_its_classes()
    {
        var failures = new List<string>();
        var works = new HashSet<string>();
        var nothing = new List<string>();
        foreach (var mark in Data.Forgemarks.Values.Where(f => Types.ContainsKey(f.Id) && f.Id != C + "ConquerorsReforgeVampireJewel"))   // the Bloodstone of Sevira's line has no modifier
            foreach (string klass in mark.Classes.Where(k => Types.Values.Any(t => t.ClassName == k && Item.CanSerialize(t.Components) && t.Components.Contains("Mods"))))
            {
                var type = Base(klass);
                string what = $"{Types[mark.Id].Name} on {klass}";
                int level = mark.MaximumItemLevel > 0 ? mark.MaximumItemLevel : 82;
                if (!CurrencyMatrixPoe2Tests.Mods.Candidates(Poe2ModTable.TagsOf(type), level, null, []).Any()) continue;   // a class of no base in this build
                // A line with no modifier for the class's tags: the Bloodvial of Komaki names claws, axes, flails, rods and sceptres, but its rows
                // have none of their tags (sceptres in 1.0.0: the rows say "scepter", the bases "sceptre", two rows of Tags).
                if (mark.Tag is { } line && !CurrencyMatrixPoe2Tests.Mods.Mods.Any(m => m.Source == Poe2Crafting.BloodforgedPool && m.HasModTag(line) && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(type)) > 0))
                {
                    nothing.Add(what);
                    continue;
                }
                Poe2Crafting.Context With(int seed) => new(CurrencyMatrixPoe2Tests.Mods, new Random(seed)) { Data = Data };
                int made = 0;
                for (int seed = 1; seed <= 25; seed++)
                {
                    var random = new Random(seed);
                    var item = Poe2Items.Create(type, 1, random) with { ItemLevel = (byte)level, Rarity = ItemRarity.Rare };
                    foreach (string kind in new[] { Poe2ModTable.Prefix, Poe2ModTable.Suffix })
                        if (CurrencyMatrixPoe2Tests.Mods.RollAffix(item, type, random, rarity: ItemRarity.Rare, kind: kind) is { } mod) item = item with { Mods = [.. item.Mods, mod] };
                    var have = item.Mods.Where(m => m.Section == ModSection.Explicit).ToList();
                    for (int index = 0; index < have.Count; index++)
                    {
                        if (Poe2Crafting.Forgemark(mark, item, type, index, With(seed)) is not { } marked) continue;
                        if (mark.MaximumItemLevel > 0) Assert.Null(Poe2Crafting.Forgemark(mark, item with { ItemLevel = (byte)(level + 1) }, type, index, With(seed)));
                        if (mark.MinimumModLevel > 0) Assert.Null(Poe2Crafting.Forgemark(mark, item with { ItemLevel = (byte)(mark.MinimumModLevel - 1) }, type, index, With(seed)));
                        if (Poe2Crafting.Reforge(marked, type, With(seed)) is not { } done) continue;
                        made++;
                        var was = CurrencyMatrixPoe2Tests.Mods.ByHash(have[index].Hash)!;
                        var now = CurrencyMatrixPoe2Tests.Mods.ByHash(done.Mods.First(m => m.Section == ModSection.Explicit).Hash)!;
                        bool higherExists = CurrencyMatrixPoe2Tests.Mods.Mods.Any(m => m.Source == now.Source && m.Domain == now.Domain && m.Kind == now.Kind && m.Type == now.Type
                            && m.Level >= mark.MinimumModLevel && m.Level <= level && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(type)) > 0);
                        if (done.FracturedCount != 1 || now.Kind != was.Kind) failures.Add($"{what}: {done.FracturedCount} fractured, {was.Kind} became {now.Kind}");
                        if (mark.Upgrades && !(now.Type == was.Type && now.Level > was.Level)) failures.Add($"{what}: {was.Id} became {now.Id}");
                        if (mark.Tag is { } tag && !now.HasModTag(tag)) failures.Add($"{what}: {now.Id} is not of {tag}");
                        if (!mark.Upgrades && mark.Tag is null && now.Level < mark.MinimumModLevel && higherExists) failures.Add($"{what}: {now.Id} of level {now.Level}");
                    }
                }
                if (made == 0) failures.Add($"{what}: never made"); else works.Add(mark.Id);
            }
        output.WriteLine($"no modifier in the data: {string.Join(", ", nothing)}");
        output.WriteLine($"{works.Count} bench currencies work: {string.Join(", ", works.Select(w => Types[w].Name).Distinct().Order())}");
        Assert.True(failures.Count == 0, string.Join("\n", failures.Distinct()));
        Assert.Equal(17, works.Select(w => Types[w].Name).Distinct().Count());
        // The 1.0.1 client's data writes "sceptre" in its two rows, so a sceptre gets them there.
        bool misspelled = CurrencyMatrixPoe2Tests.Mods.Mods.Any(m => m.Source == Poe2Crafting.BloodforgedPool && m.SpawnWeights.Any(w => w.Tag == "scepter"));
        string[] none = misspelled ? ["Claw", "FishingRod", "Flail", "One Hand Axe", "Sceptre", "Two Hand Axe"] : ["Claw", "FishingRod", "Flail", "One Hand Axe", "Two Hand Axe"];
        Assert.Equal(none, nothing.Select(n => n["Bloodvial of Komaki on ".Length..]).Order());
    }

    // The three temple currencies whose odds nobody has published, with the game's own soul cores, tablets and uniques.
    [RealDataFact]
    public void Soul_cores_tablets_and_uniques_take_their_temple_currency()
    {
        var cores = Data.SoulCores.Where(c => c.Type == "SoulCore" && Types.ContainsKey(c.Id)).ToList();
        var ancient = cores.Where(c => c.Level == 60).ToList();
        Assert.Equal(4, ancient.Count);                                                 // the Theses: SoulCoreLimits AncientAugment
        var made = new HashSet<string>();
        foreach (var core in cores)
            for (int seed = 0; seed < 8; seed++)
            {
                var context = new Poe2Crafting.Context(Mods, new Random(seed)) { Data = Data, TypeOf = id => Types.GetValueOrDefault(id) };
                var outcome = Poe2Crafting.Apply(Poe2Crafting.CoreDestabiliser, Poe2Items.Create(Types[core.Id]), Types[core.Id], context);
                Assert.NotNull(outcome);
                foreach (var other in outcome.Returned ?? [])
                {
                    var to = cores.Single(c => Types[c.Id].Hash == other.TypeHash);
                    Assert.True(to.Level == core.Level || to.Level == 60, $"{core.Id} -> {to.Id}");
                    made.Add(to.Id);
                }
            }
        Assert.True(made.Count > cores.Count / 2);
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.CoreDestabiliser, Poe2Items.Create(Types["Metadata/Items/SoulCores/RuneFireLesser"]), Types["Metadata/Items/SoulCores/RuneFireLesser"],
            new(Mods, new Random(1)) { Data = Data, TypeOf = id => Types.GetValueOrDefault(id) }));

        Assert.Equal(8, Data.Tablets.Count);
        foreach (string id in Data.Tablets)
        {
            var seen = new HashSet<string>();
            for (int seed = 0; seed < 24; seed++)
            {
                var result = Use(Poe2Crafting.AncientInfuser, new(Types[id], ItemRarity.Magic, 2), seed);
                Assert.True(result.Done, result.Why);
                var item = result.After ?? result.Session.MainInventory.FirstOrDefault(e => e.X == 0 && e.Y == 0)?.Item;
                if (item is null) { seen.Add("gone"); continue; }
                Assert.True(item.Corrupted);
                seen.Add(item.TypeHash != Types[id].Hash ? "type" : item.Mods.Count(m => m.Section == ModSection.Explicit) == 3 ? "modifier" : "uses");
            }
            Assert.Equal(4, seen.Count);
        }

        int turned = 0, vaal = 0, corrupted = 0;
        foreach (var unique in LazyUniques.Value.All.Where(u => !u.Legacy && u.Word is not null && Types.TryGetValue(u.Base, out var b) && Item.CanSerialize(b.Components)))
        {
            var type = Types[unique.Base];
            if (LazyUniques.Value.Create(unique, Types, new Random(1), 82) is not { } item) continue;
            var outcome = Poe2Crafting.Apply(Poe2Crafting.VaalCultivationOrb, item, type, new(Mods, new Random(2)) { Data = Data, UniqueOfClass = (t, level, random) => LazyUniques.Value.ClassUnique(t, Types, random, level) });
            if (unique.Mods.Any(m => Data.VaalUniqueMods.Contains(m.Hash)) && Poe2Crafting.IsVaalUnique(item, Data)) { vaal++; Assert.Null(outcome); continue; }
            if (!Data.Corruptible.Contains(type.ClassName ?? "")) { Assert.Null(outcome); continue; }
            // That a corrupted unique which is not a Vaal Unique is refused is the client's rule (0x1421524e0). Which uniques are always
            // corrupted (Palm of the Dreamer) is from the web: poe2db's pages, read by scripts/re/poe2/uniques.py.
            Assert.Equal(unique.Corrupted, item.Corrupted);
            if (unique.Corrupted) { corrupted++; Assert.Null(outcome); continue; }
            Assert.True(outcome is { Item: { Corrupted: true, Rarity: ItemRarity.Unique } }, unique.Name);
            Assert.Equal(type.ClassName, Types.Values.First(t => t.Hash == outcome!.Item.TypeHash).ClassName);
            turned++;
        }
        output.WriteLine($"{cores.Count} soul cores, {Data.Tablets.Count} tablets, {turned} uniques turned, {vaal} Vaal Uniques and {corrupted} corrupted uniques refused");
        Assert.True(turned > 200 && vaal > 50 && corrupted > 0);
    }

    // The tests above take what an essence gives from the server's own table. Here it is written out from the essence's name
    // (web:poe2wiki.net/wiki/Essence, the same words on the item in the game), so that a row read from the wrong place is seen; and each
    // tier must give more than the one below it.
    [RealDataFact]
    public void An_essence_gives_what_its_name_says_and_more_with_each_tier()
    {
        var failures = new List<string>();
        int seen = 0;
        foreach (var (name, stat, perfect) in new[]
        {
            ("the Body", "maximum_life", "maximum_life"), ("the Mind", "maximum_mana", "maximum_mana"), ("Abrasion", "physical_damage", "as_physical"),
            ("Flames", "fire_damage", "as_fire"), ("Ice", "cold_damage", "as_cold"), ("Electricity", "lightning_damage", "as_lightning"), ("Ruin", "chaos_damage_resistance", "as_chaos"),
            ("Battle", "accuracy_rating", "attack_skill_gem_level"), ("Sorcery", "spell_damage", "spell_skill_gem_level"), ("Haste", "attack_speed", "onslaught"), ("the Infinite", "additional_", "_+%"),
            ("Enhancement", "local_", "armour_evasion_energy_shield"), ("Seeking", "critical_strike_chance", "critical_strike_multiplier"), ("Insulation", "fire_damage_resistance", "fire_damage_taken_goes_to_life"),
            ("Thawing", "cold_damage_resistance", "cold_damage_taken_goes_to_life"), ("Grounding", "lightning_damage_resistance", "lightning_damage_taken_goes_to_life"), ("Alacrity", "cast_speed", "mana_cost_efficiency"),
            ("Opulence", "item_found_rarity", "gold"), ("Command", "allies_in_presence_damage", "aura_effect"),
        })
        {
            var below = new Dictionary<string, int>();
            foreach (string tier in new[] { "Lesser ", "", "Greater ", "Perfect " })
            {
                var essence = Data.Essences.Single(e => Types.TryGetValue(e.Id, out var t) && t.Name == $"{tier}Essence of {name}");
                seen++;
                if (essence.Removes != (tier == "Perfect ")) failures.Add($"{tier}{name}: removes {essence.Removes}");
                foreach (var row in essence.Mods)
                    foreach (var mod in (row.Mod is { } one ? [one] : row.Outcomes).Select(id => Mods.ById(id)!))
                    {
                        if (!mod.Stats.All(s => s.Id.Contains(tier == "Perfect " ? perfect : stat, StringComparison.Ordinal))) failures.Add($"{tier}{name}: {string.Join(", ", mod.Stats.Select(s => s.Id))}");
                        foreach (string key in tier == "Perfect " ? [] : row.Classes.Select(c => $"{c} {mod.Stats[^1].Id}"))
                        {
                            if (below.TryGetValue(key, out int less) && mod.Stats[^1].Max <= less) failures.Add($"{tier}{name} on {key}: {mod.Stats[^1].Max} after {less}");
                            below[key] = mod.Stats[^1].Max;
                        }
                    }
            }
        }
        Assert.Equal(76, seen);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        // A catalyst by its god or its word.
        foreach (var (name, tag) in new[] { ("Flesh", "life"), ("Neural", "mana"), ("Carapace", "defences"), ("Uul-Netol's", "physical"), ("Xoph's", "fire"), ("Tul's", "cold"), ("Esh's", "lightning"),
            ("Chayula's", "chaos"), ("Reaver", "attack"), ("Sibilant", "caster"), ("Skittering", "speed"), ("Adaptive", "attribute"), ("Necrotic", "minion") })
            foreach (var (prefix, classes) in new[] { ("", "Ring, Amulet"), ("Refined ", "Jewel") })
            {
                var catalyst = Data.Catalysts.Single(c => Types[c.Id].Name == $"{prefix}{name} Catalyst");
                Assert.Equal((tag, classes), (catalyst.Kind.Tag, string.Join(", ", catalyst.Classes)));
            }
    }
}
