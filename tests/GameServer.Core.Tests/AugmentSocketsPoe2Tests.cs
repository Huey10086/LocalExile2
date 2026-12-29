using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A rune from the cursor into the socket the player clicks (1.0: wire 0x3e).</summary>
public class AugmentSocketsPoe2Tests
{
    const uint Main = 1, Hand = 3;
    static readonly Poe2Items.ItemType Sword = new("Sword", 2019, "Broadsword", 1012345, 1, 3, 1, 4959,
        ["Base", "LocalStats", "Mods", "Wieldable", "Weapon", "Quality", "Sockets"], ItemClass: 15, Stance: 6,
        Weapon: new(64, 119, 800, 16, 700), Attack: new(280, 240), Wieldable: 8, ClassName: "One Hand Sword", Tags: ["onehand", "sword"], RuneSockets: 2);
    static readonly Poe2Items.ItemType Iron = Core("Iron", 123456), Desert = Core("Desert", 123457), Soul = Core("Bound", 123458);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Sword, Iron, Desert, Soul }.ToDictionary(t => t.Id);

    static Poe2Items.ItemType Core(string id, uint hash) => new(id, 3000, id, hash, 1, 1, 1, 101, ["Base", "Stack", "SoulCore"], 10,
        Socketable: new(15, "Rune", true, [new("Martial Weapon", [], [new("local_minimum_added_fire_damage", 7)])]));

    static Poe2CraftingData.SoulCore Row(string id, bool bound = false) => new(id, "Rune", 15, true, true,
        [new("Martial Weapon", [], [("local_minimum_added_fire_damage", 7)])], Bound: bound);

    static InstanceSessionPoe2 Enter(IEnumerable<SavedItem> items)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48), itemTypes: Types, items: items)
        {
            CraftingData = new(new Dictionary<string, int>(), [], [Row(Iron.Id), Row(Desert.Id), Row(Soul.Id, bound: true)]),
        };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static InstanceSessionPoe2 Holding(uint inventory, uint[] sockets, Poe2Items.ItemType rune, ushort stack = 1, bool unidentified = false)
    {
        var session = Enter([new(inventory, 0, 0, Sword.Hash, 1, Unidentified: unidentified, Craft: new(Sockets: [.. sockets])), new(Main, 4, 0, rune.Hash, stack)]);
        session.Handle(Convert.FromHexString($"002A00{Main:X8}{session.MainInventory.Single(e => e.Item.TypeHash == rune.Hash).Id:X8}000000"), 0);
        Assert.Equal(rune.Hash, session.Held!.Item.TypeHash);
        return session;
    }

    static Poe2Inventory.Entry Host(InstanceSessionPoe2 s, uint inventory) =>
        (inventory == Hand ? s.Weapon1 : s.MainInventory).Single(e => e.Item.TypeHash == Sword.Hash);

    static uint[] Filled(InstanceSessionPoe2 s, uint inventory) => [.. Host(s, inventory).Item.Sockets.Select(k => k.Gem?.TypeHash ?? 0)];

    static IReadOnlyList<byte[]> Put(InstanceSessionPoe2 s, uint inventory, uint socket) => s.Handle(Convert.FromHexString($"003900{inventory:X8}{Host(s, inventory).Id:X8}{socket:X8}FF0000"), 0);

    /// <summary>The client's reader keeps byte &gt;&gt; 1 as the kind (0x1429101ff) and takes an augment into kind 3 only
    /// (0x14290fa61).</summary>
    [Fact]
    public void An_augment_socket_is_sent_as_the_kind_the_client_takes_augments_into()
    {
        var item = new Item(1, ["Sockets"], 0) { Sockets = [new(Poe2Crafting.AugmentSocketColour)] };
        Assert.Equal(3, item.Payload()[^2] >> 1);
    }

    [Theory]
    [InlineData(Main)]
    [InlineData(Hand)]
    public void One_rune_of_the_held_stack_goes_into_the_clicked_socket(uint inventory)
    {
        var session = Holding(inventory, [0, 0], Iron, stack: 3);
        Assert.NotEmpty(Put(session, inventory, 1));
        Assert.Equal([0u, Iron.Hash], Filled(session, inventory));
        Assert.Equal(2, session.Held!.Item.StackSize);
        Assert.NotEmpty(Put(session, inventory, 0));
        Assert.Equal([Iron.Hash, Iron.Hash], Filled(session, inventory));
        Assert.All(Host(Enter(session.SavedItems), inventory).Item.Sockets, s => Assert.Equal(new ItemSocket(Poe2Crafting.AugmentSocketColour, s.Gem), s));
        Assert.Equal([Iron.Hash, Iron.Hash], Filled(Enter(session.SavedItems), inventory));
    }

    [Fact]
    public void The_last_rune_leaves_the_cursor_and_the_clicked_augment_is_replaced()
    {
        var session = Holding(Hand, [Iron.Hash, Iron.Hash], Desert);
        Assert.NotEmpty(Put(session, Hand, 1));
        Assert.Null(session.Held);
        Assert.Equal([Iron.Hash, Desert.Hash], Filled(session, Hand));
    }

    [Fact]
    public void A_refused_rune_stays_on_the_cursor_and_the_item_where_it_is()
    {
        void Refused(InstanceSessionPoe2 s, uint socket, params uint[] before)
        {
            Assert.Empty(Put(s, Hand, socket));
            Assert.NotNull(s.Held);
            Assert.Equal(before, Filled(s, Hand));
        }
        Refused(Holding(Hand, [Iron.Hash], Iron), 0, Iron.Hash);           // the same augment again
        Refused(Holding(Hand, [Soul.Hash], Iron), 0, Soul.Hash);           // socket-bound
        Refused(Holding(Hand, [0], Iron), 1, 0);                           // no such socket
        Refused(Holding(Hand, [0], Iron), uint.MaxValue, 0);
    }

    // The client's checks of a Masterwork Rune (0x142b6f900), with the game's own runes.
    [Theory]
    [InlineData(1, 100, "Desert Rune", "Greater Desert Rune")]
    [InlineData(1, 100, "Lesser Desert Rune", "Desert Rune")]
    [InlineData(0, 100, "Desert Rune", null)]                      // "missing an Augment to upgrade"
    [InlineData(1, 100, "Perfect Desert Rune", null)]              // no next tier
    [InlineData(1, 29, "Desert Rune", null)]                       // the Greater one is of level 30
    [InlineData(1, 30, "Desert Rune", "Greater Desert Rune")]
    public void A_masterwork_rune_makes_the_next_tier_of_the_rune_in_the_clicked_socket(uint socket, int level, string there, string? made)
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Items.ItemType Rune(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Socketable is not null);
        var sword = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Body Armour" && t.RuneSockets > 0);
        foreach (uint inventory in new[] { Main, ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) })
        {
            var s = ItemWorldPoe2.World([new(inventory, 0, 0, sword.Hash, 1, Craft: new(Sockets: [0, Rune(there).Hash])), new(Main, 8, 0, Rune("Masterwork Rune").Hash, 2)],
                craftingData: ItemWorldPoe2.Crafting.Value, level: level);
            Poe2Inventory.Entry At() => (inventory == Main ? s.MainInventory : s.Worn[Poe2Equipment.BodyArmourRow]).Single(e => e.Item.TypeHash == sword.Hash);
            s.Handle(ItemWorldPoe2.PickUp(Main, s.MainInventory.Single(e => e.Item.TypeHash == Rune("Masterwork Rune").Hash).Id), 1);
            s.Handle(Convert.FromHexString($"003900{inventory:X8}{At().Id:X8}{socket:X8}FF0000"), 1.1);
            Assert.Equal([0u, Rune(made ?? there).Hash], At().Item.Sockets.Select(k => k.Gem?.TypeHash ?? 0));
            Assert.Equal(made is null ? 2 : 1, s.Held!.Item.StackSize);
        }
    }

    [Fact]
    public void An_augment_does_not_come_out_again()
    {
        var session = Enter([new(Hand, 0, 0, Sword.Hash, 1, Craft: new(Sockets: [Iron.Hash]))]);
        Assert.Empty(session.Handle(Convert.FromHexString($"003800{Hand:X8}{Host(session, Hand).Id:X8}0000000000FF0000"), 0));
        Assert.Null(session.Held);
        Assert.Equal([Iron.Hash], Filled(session, Hand));
    }
}
