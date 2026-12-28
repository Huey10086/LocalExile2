using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The charm cells of the flask bar: the stat the 1.0 client opens them with (virtual_num_charm_slots) and what
/// the server takes there.</summary>
public class CharmSlotsPoe2Tests
{
    static readonly Poe2Items.ItemType Belt = BeltOf("Test/Belt", 1, null);
    static readonly Poe2Items.ItemType TwoSlots = BeltOf("Test/TwoSlots", 2, ("local_charm_slots", 2));
    static readonly Poe2Items.ItemType Additional = BeltOf("Test/Additional", 3, ("local_additional_charm_slots", 2));
    static readonly Poe2Items.ItemType Nine = BeltOf("Test/Nine", 4, ("num_charm_slots", 9));
    static readonly Poe2Items.ItemType Charm = new("Test/Charm", 10, "Charm", 0x44444444, 1, 1, 1, 5, ["Base", "Quality", "Mods", "Flask", "Charges"],
        Flask: new(Poe2Items.CharmFlaskType, 0, 0, 30, 40, 40));
    const uint Main = 1, BeltRow = 11;

    static Poe2Items.ItemType BeltOf(string id, uint n, (string Id, int Value)? stat) =>
        new(id, (int)n, "Belt", 0x55555550 + n, 2, 1, 1, 6, ["Base", "Mods"], ClassName: "Belt",
            Implicits: stat is { } s ? [new("Implicit", 1, [new(s.Id, s.Value, s.Value)])] : null);

    static InstanceSessionPoe2 With(params SavedItem[] items)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10,
            itemTypes: new[] { Belt, TwoSlots, Additional, Nine, Charm }.ToDictionary(t => t.Id), items: items);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static int Sent(InstanceSessionPoe2 s) => s.Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.CharmSlots).Sum(x => x.Value);

    [Fact]
    public void Without_a_belt_no_charm_slot_is_sent() => Assert.Equal(0, Sent(With()));

    // 0x142b9dd30: local_charm_slots, 1 without it, plus local_additional_charm_slots; 0x142798440: at most 6.
    [Fact]
    public void The_worn_belt_gives_the_slots_the_client_reads()
    {
        Assert.Equal(1, Sent(With(new SavedItem(BeltRow, 0, 0, Belt.Hash, 1))));
        Assert.Equal(2, Sent(With(new SavedItem(BeltRow, 0, 0, TwoSlots.Hash, 1))));
        Assert.Equal(3, Sent(With(new SavedItem(BeltRow, 0, 0, Additional.Hash, 1))));
        Assert.Equal(6, Sent(With(new SavedItem(BeltRow, 0, 0, Nine.Hash, 1))));
    }

    [Fact]
    public void Taking_the_belt_off_sends_the_slots_as_zero()
    {
        var session = With(new SavedItem(BeltRow, 0, 0, Belt.Hash, 1));
        uint id = Assert.Single(session.Worn[10]).Id;
        var sent = session.Handle(Convert.FromHexString($"002A00{BeltRow:X8}{id:X8}000000"), 1);
        byte[] gone = InstanceCombatPoe2.PlayerStatsUpdate(InstanceSessionPoe2.DefaultPlayerId, [(Poe2CharacterStats.CharmSlots, 0)]).First();
        string pair = Convert.ToHexString(gone)[30..];
        Assert.Equal(0, Sent(session));
        Assert.Contains(sent, m => m[0] == gone[0] && m[1] == gone[1] && Convert.ToHexString(m).Contains(pair));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void One_slot_opens_the_first_charm_cell_only(int x, bool taken)
    {
        var session = With(new SavedItem(BeltRow, 0, 0, Belt.Hash, 1), new SavedItem(Main, 0, 0, Charm.Hash, 1));
        uint id = Assert.Single(session.MainInventory).Id;
        session.Handle(Convert.FromHexString($"002A00{Main:X8}{id:X8}000000"), 1);
        session.Handle(Convert.FromHexString($"002C00{InstanceFlasksPoe2.FlaskInventoryId:X8}{x:X8}00000000000000"), 2);
        Assert.Equal(taken, session.Flasks.Any(f => f.Item.TypeHash == Charm.Hash && f.X == x));
    }
}
