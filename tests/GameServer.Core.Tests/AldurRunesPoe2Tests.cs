using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.ItemWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The runes that change their item for good when they are socketed: Passion, Breath, Ire and Betrayal of Aldur ("Transforms all Cold
/// and Lightning modifiers on the item into equivalent Fire modifiers") and Cadigan's Epiphany ("Destroys all Augment
/// Sockets on the item to create a Jewel Socket"). The client's checks: 0x142b706d0 and 0x142b70a60, build 27643583.</summary>
public class AldurRunesPoe2Tests
{
    static bool Off => !ItemWorldPoe2.Ready || Crafting.Value.Conversions.Count == 0;
    static readonly string[] Runes = ["Passion of Aldur", "Breath of Aldur", "Ire of Aldur", "Betrayal of Aldur"];
    const uint Weapon = Poe2Equipment.Weapon1Row + 1u, Gloves = Poe2Equipment.GlovesRow + 1u;

    static Poe2Items.ItemType Rune(string name) => Types.Values.First(t => t.Name == name && t.Socketable is not null);
    static Poe2Items.ItemType Mace => Plain("One Hand Mace");
    static Poe2Items.ItemType Glove => Plain("Gloves");
    static InstanceSessionPoe2 With(params SavedItem[] items) => ItemWorldPoe2.World(items, craftingData: Crafting.Value, roll: 0.5);
    static Poe2Inventory.Entry At(InstanceSessionPoe2 s, uint inventory) => s.Worn[(byte)(inventory - 1)].Single();
    static int Stat(InstanceSessionPoe2 s, uint inventory, string id) => Poe2ItemProperties.Stats(At(s, inventory).Item, Types.Values.First(t => t.Hash == At(s, inventory).Item.TypeHash), Mods, Uniques)
        .Where(x => x.Id == id).Sum(x => x.Value);

    // The first of the kind in the bag is taken and put into the socket.
    static bool Socket(InstanceSessionPoe2 s, uint inventory, uint hash, uint socket, double now)
    {
        s.Handle(PickUp(Main, s.MainInventory.First(e => e.Item.TypeHash == hash).Id), now);
        bool done = s.Handle(Convert.FromHexString($"003900{inventory:X8}{At(s, inventory).Id:X8}{socket:X8}FF0000"), now + 0.1).Count > 0;
        if (!done) s.Handle(Place(Main, 9), now + 0.2);
        return done;
    }

    static SavedItem Rare(uint inventory, Poe2Items.ItemType type, SavedCraft craft, params SavedMod[] mods) =>
        new(inventory, 0, 0, type.Hash, 1, ItemLevel: 80, Rarity: (byte)ItemRarity.Rare, Mods: [.. mods], Craft: craft);

    [Theory]
    [InlineData(1, "cold")]
    [InlineData(2, "lightning")]
    [InlineData(3, "chaos")]
    public void A_worn_maces_fire_damage_becomes_the_runes(int rune, string element)
    {
        if (Off) return;
        var s = With(Rare(Weapon, Mace, new(Sockets: [0]), Mod("LocalAddedFireDamage5", 20, 30), Mod("Strength1", 6)), Item(Rune(Runes[rune])));
        Assert.True(Stat(s, Weapon, "local_minimum_added_fire_damage") > 0);
        Assert.True(Socket(s, Weapon, Rune(Runes[rune]).Hash, 0, 1));
        Assert.Equal(0, Stat(s, Weapon, "local_minimum_added_fire_damage"));
        Assert.True(Stat(s, Weapon, $"local_minimum_added_{element}_damage") > 0 && Stat(s, Weapon, $"local_maximum_added_{element}_damage") > 0);
        Assert.Equal(6, Stat(s, Weapon, "additional_strength"));
        Assert.Equal(Rune(Runes[rune]).Hash, At(s, Weapon).Item.Sockets.Single().Gem!.TypeHash);
        var again = With([.. s.SavedItems]);
        Assert.True(Stat(again, Weapon, $"local_minimum_added_{element}_damage") > 0);
    }

    // Each row of the client's table, by each rune: an equivalent where it has one, a refusal where not and for a resistance.
    [Fact]
    public void Every_row_of_the_table_is_transformed_as_it_says()
    {
        if (Off) return;
        var type = Mace;
        int made = 0;
        foreach (var (row, resistance) in Crafting.Value.Conversions)
            for (int to = 0; to < 4; to++)
                for (int from = 0; from < 3; from++)
                {
                    if (from == to || Mods.ByHash(row[from]) is not { } mod) continue;
                    var item = Poe2Items.Create(type) with { Rarity = ItemRarity.Rare, Sockets = [new(Poe2Crafting.AugmentSocketColour)], Mods = [Poe2ModTable.Rolled(mod, new Random(1))] };
                    var context = new Poe2Crafting.Context(Mods, new Random(1)) { Data = Crafting.Value, TypeOf = id => Types.GetValueOrDefault(id), ClickedSocket = 0 };
                    var result = Poe2Crafting.Apply(Rune(Runes[to]).Id, item, type, context)?.Item;
                    if (resistance || row[to] == 0) { Assert.Null(result); continue; }
                    var now = Assert.Single(result!.Mods);
                    Assert.Equal((mod.Id, row[to]), (mod.Id, now.Hash));
                    Assert.All(now.Values.Zip(Mods.ByHash(now.Hash)!.Stats), v => Assert.InRange(v.First, v.Second.Min, v.Second.Max));
                    made++;
                }
        Assert.True(made > 500, $"{made}");
    }

    [Fact]
    public void Two_elements_become_two_modifiers_of_the_third()
    {
        if (Off) return;
        var s = With(Rare(Weapon, Mace, new(Sockets: [0]), Mod("LocalAddedFireDamage5", 20, 30), Mod("LocalAddedLightningDamage5", 2, 50)), Item(Rune(Runes[1])));
        Assert.True(Socket(s, Weapon, Rune(Runes[1]).Hash, 0, 1));
        Assert.Equal(2, At(s, Weapon).Item.Mods.Count(m => Mods.ByHash(m.Hash)!.Id == "LocalAddedColdDamage5"));
    }

    [Fact]
    public void What_the_client_refuses_stays_as_it_is()
    {
        if (Off) return;
        var fire = Mod("LocalAddedFireDamage5", 20, 30);
        void Refused(SavedItem item)
        {
            var s = With(item, Item(Rune(Runes[1])));
            Assert.False(Socket(s, Weapon, Rune(Runes[1]).Hash, 0, 1));
            Assert.Equal(item.Craft!.Sockets![0], At(s, Weapon).Item.Sockets.Single().Gem?.TypeHash ?? 0);
            Assert.Contains(s.MainInventory, e => e.Item.TypeHash == Rune(Runes[1]).Hash);
        }
        Refused(Rare(Weapon, Mace, new(Sockets: [0]), Mod("Strength1", 6)));                                   // nothing to transform
        Refused(Rare(Weapon, Mace, new(Sockets: [0]), Mod("LocalAddedColdDamage5", 20, 30)));                 // cold already
        Refused(Rare(Weapon, Mace, new(Sockets: [0], Fractured: 1), fire));
        Refused(Rare(Weapon, Mace, new(Sockets: [0], Corrupted: true), fire));
        Refused(Rare(Weapon, Mace, new(Sockets: [0], Mirrored: true), fire));
        Refused(Rare(Weapon, Mace, new(Sockets: [0]), fire) with { Unidentified = true });
        Refused(new(Weapon, 0, 0, Mace.Hash, 1, Craft: new(Sockets: [0])));                                     // a normal item
        Refused(Rare(Weapon, Mace, new(Sockets: [Rune(Runes[3]).Hash]), fire));                                 // socket-bound
    }

    [Fact]
    public void Cadigans_Epiphany_makes_a_jewel_socket_whose_jewel_counts()
    {
        if (Off) return;
        var epiphany = Rune("Cadigan's Epiphany");
        var ruby = Types["Metadata/Items/Jewels/JewelStr"];
        var jewel = Mods.Mods.First(m => m.Domain == Poe2ModTable.JewelDomain && m.Source == "regular" && m.Stats.Count == 1 && m.Stats[0].Id == "maximum_life_+%"
            || m.Domain == Poe2ModTable.JewelDomain && m.Source == "regular" && m.Stats.Count == 1 && m.Stats[0].Id == "fire_damage_+%");
        var s = With(Rare(Gloves, Glove, new(Sockets: [Rune("Desert Rune").Hash])), Item(epiphany), new(Main, 3, 0, ruby.Hash, 1, ItemLevel: 80, Rarity: 1, Mods: [new(jewel.Hash, [jewel.Stats[0].Max])]),
            Item(Rune("Glacial Rune")) with { X = 6 });
        int Own(InstanceSessionPoe2 at) => ((Dictionary<string, int>)WornStats.Call(at, "PlayerStatBag")!).GetValueOrDefault(jewel.Stats[0].Id);
        int before = Own(s);
        Assert.True(Socket(s, Gloves, epiphany.Hash, 0, 1));
        void Sockets(InstanceSessionPoe2 at, uint jewelIn) => Assert.Equal(new[] { (Poe2Crafting.AugmentSocketColour, epiphany.Hash), (Poe2Items.JewelSocketColour, jewelIn) },
            At(at, Gloves).Item.Sockets.Select(k => (k.Colour, k.Gem?.TypeHash ?? 0)));
        Sockets(s, 0);
        Sockets(With([.. s.SavedItems]), 0);
        Assert.False(Socket(s, Gloves, Rune("Glacial Rune").Hash, 1, 2));      // no rune into it
        Assert.False(Socket(s, Gloves, Rune("Glacial Rune").Hash, 0, 3));      // and none in place of the Epiphany
        Assert.True(Socket(s, Gloves, ruby.Hash, 1, 4));
        Sockets(s, ruby.Hash);
        Assert.Equal(before + jewel.Stats[0].Max, Own(s));
        var again = With([.. s.SavedItems]);
        Sockets(again, ruby.Hash);
        Assert.Equal(before + jewel.Stats[0].Max, Own(again));
        s.Handle(Convert.FromHexString($"003800{Gloves:X8}{At(s, Gloves).Id:X8}0000000100FF0000"), 5);
        Assert.Equal(ruby.Hash, s.Held?.Item.TypeHash);
        Assert.Equal(before, Own(s));
        // No orb adds a socket to it.
        var item = At(s, Gloves).Item;
        Assert.Null(Poe2Crafting.Artificer(item, Glove, new(Mods, new Random(1)) { Data = Crafting.Value }));
    }

    [Fact]
    public void Cadigans_Epiphany_asks_for_gloves_without_a_bound_rune_that_can_be_modified()
    {
        if (Off) return;
        var epiphany = Rune("Cadigan's Epiphany");
        void Refused(SavedItem item)
        {
            var s = With(item, Item(epiphany));
            Assert.False(Socket(s, item.InventoryId, epiphany.Hash, 0, 1));
            Assert.Equal(item.Craft!.Sockets!.Count, At(s, item.InventoryId).Item.Sockets.Count);
        }
        Refused(Rare(Gloves, Glove, new(Sockets: [0], Corrupted: true)));
        Refused(Rare(Gloves, Glove, new(Sockets: [0], Mirrored: true)));
        Refused(Rare(Gloves, Glove, new(Sockets: [Rune("Kolr's Hunt").Hash])));
        Refused(Rare(Weapon, Mace, new(Sockets: [0])));
    }
}
