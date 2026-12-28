using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>Every unique ring, amulet, belt, flask, charm, jewel and tablet as an item: made as a drop makes it, carried, worn (or in the
/// flask bar), taken off, saved and loaded again with the same name and mods. What its lines do is in the other UniqueJewellery tests.</summary>
[Collection(SharedState.Name)]
public class UniqueJewelleryItemsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SharedState
{
    static readonly string[] Kinds = ["Rings", "Amulets", "Belts", "Flasks", "Jewels", "TowerAugment"];   // Metadata/Items/<kind>/
    const uint FlaskBar = 12;

    static SavedItem Save(InstanceSessionPoe2 s, uint inventory, byte x, byte y, ItemRecord item) =>
        (SavedItem)typeof(InstanceSessionPoe2).GetMethod("Saved", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(uint), typeof(byte), typeof(byte), typeof(ItemRecord)])!
            .Invoke(s, [inventory, x, y, item])!;

    static string Text(ItemRecord i) => $"{i.TypeHash} {i.Rarity} {string.Join(",", i.NameWords)} {string.Join(" ", i.Mods.Select(m => $"{m.Section}:{m.Hash}={string.Join("/", m.Values)}"))}{(i.Corrupted ? " corrupted" : "")}";

    static void Move(InstanceSessionPoe2 s, uint from, uint item, uint to, uint x, double at)
    {
        s.Handle(Convert.FromHexString("002A00" + from.ToString("X8") + item.ToString("X8") + "000000"), at);
        s.Handle(Convert.FromHexString("002C00" + to.ToString("X8") + x.ToString("X8") + "00000000" + "000000"), at);
    }

    static IEnumerable<int> Picked(string unique, int seed, string stat) =>
        ItemWorldPoe2.Uniques.ByName(unique)!.Mods.Zip(ItemWorldPoe2.Uniques.Create(unique, ItemWorldPoe2.Types, new Random(seed), 80)!.Mods.Where(m => m.Section == ModSection.Explicit))
            .SelectMany(m => m.First.Stats.Zip(m.Second.Values)).Where(v => v.First.Id.StartsWith(stat, StringComparison.Ordinal)).Select(v => (int)v.Second);

    // "Allocates [passive]", "Passives in Radius of [keystone]": tree passives, no passive twice, not the same on every jewel.
    [Theory]
    [InlineData("Megalomaniac", "unique_jewel_grants_notable_hash_", 3)]
    [InlineData("From Nothing", "local_unique_jewel_disconnected_passives_can_be_allocated_around_keystone_hash", 1)]
    public void Jewels_name_passives_of_the_tree(string unique, string stat, int count)
    {
        if (!ItemWorldPoe2.Ready) return;
        var made = Enumerable.Range(0, 60).Select(seed => Picked(unique, seed, stat).ToList()).ToList();
        Assert.All(made, m => Assert.Equal(count, m.Distinct().Count()));
        Assert.True(made.Select(m => m[0]).Distinct().Count() > 15);
        Assert.All(made.SelectMany(m => m), hash =>
        {
            var passive = PresetWorldPoe2.Passives.Find((ushort)hash);
            Assert.True(count == 1 ? passive is { Keystone: true } : passive is { Notable: true, Keystone: false }, $"{hash}");
        });
    }

    // The client's Mods have every kind of these jewels, each a modifier of its own; Grand Spectrum's are on three gems (its three
    // pictures, ItemVisualIdentity FourUniqueJewel1 to 3).
    [Theory]
    [InlineData("Grand Spectrum", 3, 30038, 621, 994)]
    [InlineData("Voices", 1, 61785, 7027, 29821)]
    [InlineData("Split Personality", 1, 54879, 31311, 30699, 16757, 47520, 59187)]
    public void A_unique_jewel_drops_in_every_kind_and_is_saved_as_it_was(string name, int bases, params int[] kinds)
    {
        if (!ItemWorldPoe2.Ready) return;
        var uniques = ItemWorldPoe2.Uniques;
        var pool = uniques.DropPool(ItemWorldPoe2.Types);
        var drops = pool.Drops.Where(u => u.Name == name).ToList();
        Assert.Equal(bases, drops.Count);
        var random = new Random(1);
        var made = Enumerable.Range(0, 200).Select(i => pool.Create(drops[i % drops.Count], 80, random)!).ToList();
        Assert.Equal(kinds.Order(), made.Select(i => (int)i.Mods.Single(m => m.Section == ModSection.Explicit).Hash).Distinct().Order());
        Assert.Equal(bases, made.Select(i => (i.TypeHash, i.VisualIdentity)).Distinct().Count());
        Assert.All(made, i =>
        {
            var type = ItemWorldPoe2.Types.Values.Single(t => t.Hash == i.TypeHash);
            var back = uniques.Restore(Poe2Items.Create(type, 1, new Random(1)), i.NameWords[0], i.Mods, identified: false)!;
            Assert.Equal((Text(i with { Corrupted = false }), i.VisualIdentity), (Text(back with { Corrupted = false }), back.VisualIdentity));
        });
    }

    [Fact]
    public void Some_uniques_are_always_corrupted()
    {
        if (!ItemWorldPoe2.Ready) return;
        bool Corrupted(string name) => ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(1), 80)!.Corrupted;
        Assert.All(new[] { "Megalomaniac", "From Nothing", "Prism of Belief", "Split Personality", "The Adorned", "Voices" }, n => Assert.True(Corrupted(n), n));
        Assert.All(new[] { "Heart of the Well", "Undying Hate", "Mageblood" }, n => Assert.False(Corrupted(n), n));
    }

    // "+(1-3) to Level of all [skill] Skills" (Prism of Belief).
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void One_skill_has_more_levels(int levels)
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var gems = new[] { "FireballPlayer", "ArcPlayer" }.Select(id => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id)).ToArray();
        int Level(Poe2Gems.Gem gem, Poe2Gems.Gem? named) => PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Plain, named is null ? new Dictionary<string, int>() : new Dictionary<string, int>
        {
            ["unique_jewel_specific_skill_level_+_skill"] = ItemWorldPoe2.Uniques.SpecificSkills.Single(s => s.Value.Contains(named.Id)).Key,
            ["unique_jewel_specific_skill_level_+_level"] = levels,
        }, gem.Effect.Id).GemLevelInUse(0);
        int plain = Level(gems[0], null);
        Assert.Equal((plain + levels, plain, plain + levels), (Level(gems[0], gems[0]), Level(gems[0], gems[1]), Level(gems[1], gems[1])));
    }

    [Fact]
    public void Every_unique_is_made_worn_taken_off_and_saved()
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new List<string>();
        var without = new List<string>();
        int worn = 0, flasks = 0, carried = 0;
        foreach (var unique in ItemWorldPoe2.Uniques.All)
        {
            if (!ItemWorldPoe2.Types.TryGetValue(unique.Base, out var type) || !Kinds.Contains(unique.Base.Split('/')[2])) continue;
            if (unique.Word is null || ItemWorldPoe2.Uniques.Create(unique, ItemWorldPoe2.Types, new Random(7), 80) is not { } made) { without.Add(unique.Name); continue; }
            try
            {
                // Charm slots are the belt's.
                bool charm = type.Flask is { } f && Poe2FlaskRules.KindOf(f) == Poe2FlaskRules.Kind.Charm;
                SavedItem[] belt = charm ? [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Belt"), implicits: [ItemWorldPoe2.With(("num_charm_slots", 1))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow) }] : [];
                var s = ItemWorldPoe2.World([.. belt, Save(ItemWorldPoe2.World([]), ItemWorldPoe2.Main, 0, 0, made)]);
                string text = Text(made);
                void Same(ItemRecord? item, string where) { if (item is null || Text(item) != text) faults.Add($"{unique.Name}, {where}: {(item is null ? "gone" : Text(item))}, made {text}"); }
                Same(s.MainInventory.SingleOrDefault()?.Item, "carried");
                byte row = ItemWorldPoe2.RowOf(type);
                SavedItem saved;
                Func<InstanceSessionPoe2, ItemRecord?> place;
                if (type.Flask is not null)
                {
                    flasks++;
                    uint x = Poe2FlaskRules.KindOf(type.Flask) switch { Poe2FlaskRules.Kind.Life => 0u, Poe2FlaskRules.Kind.Mana => 1u, _ => 2u };
                    Move(s, ItemWorldPoe2.Main, s.MainInventory.Single().Id, FlaskBar, x, 1);
                    Same(s.Flasks.SingleOrDefault()?.Item, "in the flask bar");
                    Move(s, FlaskBar, s.Flasks.Single().Id, ItemWorldPoe2.Main, 0, 2);
                    Same(s.MainInventory.SingleOrDefault()?.Item, "out of the flask bar");
                    Move(s, ItemWorldPoe2.Main, s.MainInventory.Single().Id, FlaskBar, x, 3);
                    var e = s.Flasks.Single();
                    (saved, place) = (Save(s, FlaskBar, e.X, e.Y, e.Item), w => w.Flasks.SingleOrDefault()?.Item);
                }
                else if (row != 0xff)
                {
                    worn++;
                    if (!ItemWorldPoe2.PutOn(s, type.Hash, row, 1)) { faults.Add($"{unique.Name}: cannot be worn"); continue; }
                    Same(s.Worn[row].Single().Item, "worn");
                    ItemWorldPoe2.TakeOff(s, row, 2);
                    Same(s.MainInventory.SingleOrDefault()?.Item, "taken off");
                    ItemWorldPoe2.PutOn(s, type.Hash, row, 3);
                    var e = s.Worn[row].Single();
                    (saved, place) = (Save(s, ItemWorldPoe2.Inventory(row), e.X, e.Y, e.Item), w => w.Worn[row].SingleOrDefault()?.Item);
                }
                else
                {
                    carried++;
                    var e = s.MainInventory.Single();
                    (saved, place) = (Save(s, ItemWorldPoe2.Main, e.X, e.Y, e.Item), w => w.MainInventory.SingleOrDefault()?.Item);
                }
                Same(place(ItemWorldPoe2.World([.. belt, saved])), "loaded again");
            }
            catch (Exception e) { faults.Add($"{unique.Name}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}"); }
        }
        output.WriteLine($"{worn} worn, {flasks} flasks and charms, {carried} jewels and tablets; this client has no name for: {string.Join(", ", without)}");
        Assert.True(faults.Count == 0, $"{faults.Count}: {string.Join("\n", faults.Take(40))}");
        Assert.True(worn >= 80 && flasks >= 15 && carried >= 15, $"only {worn}, {flasks}, {carried}");
    }

    // "Is now Incubating a New Modifier when dropped. After killing 1000 monsters while the amulet is equipped, it will hatch. Existing
    // items will sadly remain unhatchable." The five modifiers are the client's: +(1-2) to Level of all Spell Skills of one element.
    [Fact]
    public void Serpents_Egg_hatches_after_its_kills_while_it_is_worn()
    {
        string table = PresetWorldPoe2.Table("unique-jewels.json");
        if (!ItemWorldPoe2.Ready || !File.Exists(table)) return;
        (Poe2Uniques.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, Poe2UniqueJewels.Load(table));
        Assert.Equal(1000, ItemWorldPoe2.Uniques.Create("Serpent's Egg", ItemWorldPoe2.Types, new Random(1), 40)!.Hatching!.Left);
        Assert.Null(ItemWorldPoe2.Uniques.Create("Icefang Orbit", ItemWorldPoe2.Types, new Random(1), 40)!.Hatching);
        var unique = ItemWorldPoe2.Uniques.ByName("Serpent's Egg")!;
        var type = ItemWorldPoe2.Types[unique.Base];
        SavedItem Egg(int left, uint inventory) => ItemWorldPoe2.Item(type, [.. unique.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(x => x.Min)]))], unique: true, word: unique.Word)
            with { InventoryId = inventory, Craft = left > 0 ? new(Hatching: left) : null };
        string[] levels = [.. new[] { "fire", "cold", "physical", "lightning", "chaos" }.Select(e => e + "_spell_skill_gem_level_+")];
        int Levels(InstanceSessionPoe2 s) => levels.Sum(x => s.PlayerStatBag().GetValueOrDefault(x));
        void Kill(InstanceSessionPoe2 s, double at) => WornStats.Call(s, "KillRewards", 0, at);
        uint amulet = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow);
        SavedItem Saved(InstanceSessionPoe2 s, uint inventory) => s.SavedItems.Single(x => x.InventoryId == inventory && x.TypeHash == type.Hash);

        var s = ItemWorldPoe2.World([Egg(2, amulet)], monsters: ItemWorldPoe2.Dummies(null, (230, 200)));
        Kill(s, 1);
        Assert.Equal((0, 1), (Levels(s), Saved(s, amulet).Craft!.Hatching));
        Kill(s, 2);
        Assert.InRange(Levels(s), 1, 2);
        var hatched = Saved(s, amulet);
        Assert.Equal((unique.Mods.Count(m => !m.Implicit) + 1, 0), (hatched.Mods!.Count, hatched.Craft?.Hatching ?? 0));
        int level = Levels(s);
        Kill(s, 3);
        Assert.Equal(level, Levels(s));     // once
        // It comes back from the save, and goes with the amulet.
        var again = ItemWorldPoe2.World([hatched]);
        Assert.Equal(level, Levels(again));
        ItemWorldPoe2.TakeOff(again, Poe2Equipment.AmuletRow, 1);
        Assert.Equal(0, Levels(again));
        // In the inventory it does not count, and one saved before has no count at all.
        var kept = ItemWorldPoe2.World([Egg(2, ItemWorldPoe2.Main)], monsters: ItemWorldPoe2.Dummies(null, (230, 200)));
        Kill(kept, 1);
        Assert.Equal(2, Saved(kept, ItemWorldPoe2.Main).Craft!.Hatching);
        var old = ItemWorldPoe2.World([Egg(0, amulet)], monsters: ItemWorldPoe2.Dummies(null, (230, 200)));
        for (int k = 1; k <= 3; k++) Kill(old, k);
        Assert.Equal((0, 0), (Levels(old), Saved(old, amulet).Craft?.Hatching ?? 0));
        // Each of the five comes.
        var rolled = Enumerable.Range(0, 100).Select(n => Poe2UniqueJewels.Current.Hatched("Serpent's Egg", new Random(n))!).ToList();
        Assert.Equal((5, 2), (rolled.Select(m => m.Hash).Distinct().Count(), rolled.Select(m => m.Values[0]).Distinct().Count()));
    }
}
