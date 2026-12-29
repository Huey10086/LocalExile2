using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.ItemWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Martial Artist's Runic Meridians (node 39552): Runes on the body (InstanceSessionPoe2.Tattoos.cs).</summary>
public class TattoosPoe2Tests
{
    static bool Off => !ItemWorldPoe2.Ready;
    const ushort Meridians = 39552;
    const byte Helmet = 0, Body = 1, Body2 = 2, Gloves = 3, Boots = 4;
    static readonly uint Tattoos = Inventory(InstanceSessionPoe2.TattooRow);

    static Poe2Items.ItemType Named(string name) => Types.Values.First(t => t.Name == name && t.Socketable is not null);
    static SavedItem Rune(string name, int stack = 1) => Item(Named(name)) with { Stack = stack };

    static InstanceSessionPoe2 Player(IEnumerable<SavedItem> items, bool node = true, List<IReadOnlyList<SavedItem>>? saves = null, int level = 100) =>
        ItemWorldPoe2.World(items, node: node ? Meridians : null, onItems: i => saves?.Add(i), craftingData: Data, level: level);
    static Poe2CraftingData? Data => Crafting.Value;

    static void Put(InstanceSessionPoe2 s, string rune, byte cell, double now = 1)
    {
        if (s.Held is null) s.Handle(PickUp(Main, s.MainInventory.First(e => e.Item.TypeHash == Named(rune).Hash).Id), now);
        s.Handle(Place(Tattoos, cell), now + 0.1);
    }

    static int Fire(InstanceSessionPoe2 s) => s.PlayerResistance(Poe2DamageType.Fire, 0);

    [Fact]
    public void A_desert_rune_on_the_body_gives_the_fire_resistance_of_an_armours()
    {
        if (Off) return;
        var s = Player([Rune("Desert Rune", 3)]);
        int before = Fire(s);
        Put(s, "Desert Rune", Helmet);
        Assert.Equal(before + 14, Fire(s));
        Assert.Equal(2, s.Held!.Item.StackSize);
        Put(s, "Desert Rune", Boots, 2);
        Assert.Equal(before + 28, Fire(s));
        Assert.Equal([Helmet, Boots], s.Tattoos.Select(e => e.X));
    }

    [Fact]
    public void Without_the_passive_nothing_goes_there_and_what_is_there_counts_for_nothing()
    {
        if (Off) return;
        var s = Player([Rune("Desert Rune")], node: false);
        Put(s, "Desert Rune", Helmet);
        Assert.Empty(s.Tattoos);
        Assert.NotNull(s.Held);

        var there = Rune("Desert Rune") with { InventoryId = Tattoos, X = 1 };
        int without = Fire(Player([there], node: false)), with = Fire(Player([there]));
        Assert.Equal(without + 14, with);
    }

    // "Rune would have no effect in Tattoo Sockets" (an Iron Rune), a soul core, a rune of level 60 at level 59, a rune without a row for
    // helmets on the head.
    [Fact]
    public void The_clients_rules_say_what_goes_in()
    {
        if (Off) return;
        var core = Named(Types.Values.First(t => t.Socketable?.Type == "SoulCore" && t.Socketable.Effects.Any(e => e.ItemClasses.Contains(25))).Name);
        Assert.Equal("SoulCore", core.Socketable!.Type);
        var s = Player([Rune("Iron Rune")]);
        Put(s, "Iron Rune", Helmet);
        Assert.Empty(s.Tattoos);
        s = Player([Item(core)]);
        Put(s, core.Name, Helmet);
        Assert.Empty(s.Tattoos);
        s = Player([Rune("Emergent Possibility")], level: 59);
        Put(s, "Emergent Possibility", Gloves);
        Assert.Empty(s.Tattoos);
        s = Player([Rune("Emergent Possibility")]);
        Put(s, "Emergent Possibility", Helmet);
        Assert.Empty(s.Tattoos);
        Put(s, "Emergent Possibility", Gloves);
        Assert.Single(s.Tattoos);
    }

    [Fact]
    public void A_rune_in_its_place_replaces_the_old_one_which_is_gone()
    {
        if (Off) return;
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = Player([Rune("Desert Rune"), Rune("Glacial Rune")], saves: saves);
        int before = Fire(s);
        Put(s, "Desert Rune", Body);
        Put(s, "Glacial Rune", Body, 2);
        Assert.Equal(Named("Glacial Rune").Hash, Assert.Single(s.Tattoos).Item.TypeHash);
        Assert.Equal(before, Fire(s));
        Assert.Null(s.Held);
        Assert.Empty(s.MainInventory);
        Assert.Equal((Tattoos, (byte)Body), saves[^1].Select(i => (i.InventoryId, i.X)).Single());
        Assert.Single(Player(saves[^1]).Tattoos);
    }

    [Fact]
    public void A_masterwork_rune_makes_the_next_tier()
    {
        if (Off) return;
        var s = Player([Rune("Desert Rune"), Rune("Masterwork Rune", 2)]);
        Put(s, "Masterwork Rune", Helmet);
        Assert.Empty(s.Tattoos);   // "This socket is missing an Augment to upgrade."
        s.Handle(Place(Main, 5), 1.5);
        Put(s, "Desert Rune", Helmet, 2);
        Put(s, "Masterwork Rune", Helmet, 3);
        Assert.Equal(Named("Greater Desert Rune").Hash, Assert.Single(s.Tattoos).Item.TypeHash);
        Assert.Equal(1, s.Held!.Item.StackSize);
    }

    [Fact]
    public void A_rune_cannot_be_taken_out()
    {
        if (Off) return;
        var s = Player([Rune("Desert Rune") with { InventoryId = Tattoos, X = 0 }]);
        s.Handle(PickUp(Tattoos, s.Tattoos.Single().Id), 1);
        Assert.Null(s.Held);
        Assert.Single(s.Tattoos);
    }

    // SoulCoreLimits GenericLimit1: one of it a character.
    [Fact]
    public void The_limit_of_a_rune_holds_for_the_body_too()
    {
        if (Off) return;
        const string one = "Craiceann's Rune of Warding";
        var kinds = Named(one).Socketable!.Effects;
        byte[] cells = [.. new[] { (Helmet, 25), (Body, 24), (Body2, 24), (Gloves, 22), (Boots, 23) }
            .Where(c => kinds.Any(e => e.Category is "Armour" or "All" || e.ItemClasses.Contains(c.Item2))).Select(c => c.Item1)];
        if (cells.Length < 2) return;
        var s = Player([Rune(one, 2)]);
        Put(s, one, cells[0]);
        Put(s, one, cells[1], 2);
        Assert.Single(s.Tattoos);
    }
}
