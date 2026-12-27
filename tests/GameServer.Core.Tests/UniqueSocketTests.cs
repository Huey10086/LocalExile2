using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(nameof(Poe2Uniques))]
public sealed class UniqueSocketTests
{
    static readonly Poe2Items.ItemType Host = new("test-host", 1, "Garment", 1397708555, 2, 3, 1, 1,
        ["Base", "LocalStats", "Mods", "Armour", "Sockets"], ItemClass: 24, ClassName: "Body Armour");
    static readonly Poe2Uniques.Unique Tabula = new("Tabula Rasa", 1815270994, Host.Id, 1326, "Body Armour", 1,
        null, null, null, false, [], FixedSockets: 6);
    static readonly Poe2Items.ItemType Ruby = new("Metadata/Items/Jewels/JewelStr", 1, "Ruby", 1074674360, 1, 1, 1, 1,
        ["Base", "LocalStats", "Mods"], ItemClass: 42, ClassName: "Jewel");
    static readonly Poe2Items.ItemType Rune = new("rune", 1, "Rune", 101, 1, 1, 1, 1,
        ["Base", "Stack", "SoulCore"], 10, Socketable: new(1, "Rune", false,
        [new("Body Armour", [24], [new("base_maximum_life", 10)]), new("Belt", [21], [new("base_maximum_life", 20)]),
         new("Wand or Staff", [8], [new("spell_damage_+%", 12)])]));
    static readonly Poe2CraftingData.SoulCore Core = new("rune", "Rune", 1, true, false,
        [new("Body Armour", ["Body Armour"], []), new("Wand or Staff", ["Wand"], [])]);

    [Fact]
    public void Six_empty_slots_accept_regular_jewels_and_retain_the_last_roll_on_reload()
    {
        var before = Poe2Uniques.Current;
        try
        {
            var book = Poe2Uniques.Current = new([Tabula]);
            var types = new Dictionary<string, Poe2Items.ItemType> { [Host.Id] = Host, [Ruby.Id] = Ruby };
            var dropped = book.Create(Tabula, types, new(1), identified: false)!;
            Assert.Equal(6, dropped.Sockets.Count);
            Assert.NotEmpty(dropped.Payload());
            Assert.All(dropped.Sockets, slot => Assert.Equal(Poe2Items.JewelSocketColour, slot.Colour));
            Assert.False(Poe2Uniques.AllowsJewel(dropped, Poe2Items.Create(Ruby) with { Rarity = ItemRarity.Unique }, Ruby));
            Assert.False(Poe2Uniques.AllowsJewel(dropped, Poe2Items.Create(Ruby), Ruby with { Id = "Metadata/Items/Jewels/JewelRadiusStr" }));
            Assert.Null(Poe2Crafting.Socket(Core, Rune.Id, dropped, Host, new(new([]), new(1)) { TypeOf = _ => Rune }));

            var mods = new Poe2ModTable([new("Life", 101, "Life", Poe2ModTable.Prefix, 1, 1, ["Life"],
                [new("base_maximum_life", 10, 20)], [("jewel", 1)], Domain: Poe2ModTable.JewelDomain)]);
            InstanceSessionPoe2 Enter(IEnumerable<SavedItem> saved)
            {
                var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 200), itemTypes: types, items: saved, mods: mods);
                session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
                return session;
            }

            var body = Poe2Equipment.BodyArmourRow;
            uint inventory = InstanceInventoriesPoe2.InventoryId(body);
            var first = Enter([new(inventory, 0, 0, Host.Hash, 1, Rarity: 3, Name: [Tabula.Word!.Value]),
                new(1, 0, 0, Ruby.Hash, 1, Rarity: 1, Mods: [new(101, [16])])]);
            uint id = first.Worn[body].Single().Id;
            first.Handle(Convert.FromHexString($"002A0000000001{first.MainInventory.Single().Id:X8}000000"), 0.1);
            bool old = GameServer.Core.Protocol.Poe2Build.Is100;
            first.Handle(Convert.FromHexString(old ? $"003900{inventory:X8}{id:X8}00000005FF0000"
                : $"003800{inventory:X8}{id:X8}0000000500FF0000"), 0.2);
            var next = Enter(first.SavedItems);
            var worn = Assert.Single(next.Worn[body]);
            Assert.Equal(6, worn.Item.Sockets.Count);
            Assert.All(worn.Item.Sockets, slot => Assert.Equal(Poe2Items.JewelSocketColour, slot.Colour));
            Assert.Equal(16, worn.Item.Sockets[5].Gem!.Mods.Single().Values.Single());
            Assert.Contains(("base_maximum_life", 16), Poe2ItemProperties.Stats(worn.Item, Host, mods, book,
                types.Values.ToDictionary(t => t.Hash)));
            next.Handle(Convert.FromHexString(old ? $"003800{inventory:X8}{worn.Id:X8}0000000500FF0000"
                : $"003900{inventory:X8}{worn.Id:X8}00000005FF0000"), 0.3);
            Assert.All(next.Worn[body].Single().Item.Sockets, slot => Assert.True(slot.IsEmpty));
            Assert.Equal(16, next.Held!.Item.Mods.Single().Values.Single());
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Crafting_and_worn_mods_agree_on_body_armour_overrides_and_rune_restrictions(bool belt)
    {
        var type = Host with { ItemClass = belt ? 21 : 8, ClassName = belt ? "Belt" : "Wand", Components = ["Base", "Mods", "Sockets"] };
        var entry = Tabula with { Word = 12, FixedSockets = belt ? 2 : 5, Mods = belt ?
            [new("as body", 46373, [new("local_item_benefit_socketable_as_if_body_armour", 1, 1)]),
             new("all", 7005, [new("local_socketed_items_effect_+%", 50, 50)])] :
            [new("only rune", 787, [new("local_can_only_socket_runes", 1, 1)]),
             new("runes", 57334, [new("local_rune_effect_+%", 100, 100)])] };
        var book = new Poe2Uniques([entry]);
        var made = book.Create(entry, new Dictionary<string, Poe2Items.ItemType> { [type.Id] = type }, new(1))!;
        var context = new Poe2Crafting.Context(new([]), new(1)) { TypeOf = _ => Rune };
        Assert.Null(Poe2Crafting.Socket(Core with { Unique = false }, Rune.Id, made, type, context));
        var soul = Rune with { Socketable = Rune.Socketable! with { Type = "SoulCore" } };
        Assert.Equal(belt, Poe2Crafting.Socket(Core with { Type = "SoulCore" }, Rune.Id, made, type,
            context with { TypeOf = _ => soul }) is not null);
        for (int n = 0; n < entry.FixedSockets; ++n)
            made = Poe2Crafting.Socket(Core, Rune.Id, made, type, context)!;
        Assert.Null(Poe2Crafting.Socket(Core, Rune.Id, made, type, context));
        var stats = Poe2ItemProperties.Stats(made, type, null, book, new Dictionary<uint, Poe2Items.ItemType> { [Rune.Hash] = Rune });
        Assert.Equal(belt ? 30 : 120, stats.Where(s => !s.Id.StartsWith("local_")).Sum(s => s.Value));
    }
}
