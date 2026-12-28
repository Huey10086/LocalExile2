using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Gold is taken by walking past it (InstanceSessionPoe2.Gold.cs); everything else needs its click.</summary>
public class GoldWalkByPoe2Tests
{
    static readonly Poe2Items.ItemType Coin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072, ["Base", "Usable", "Stack"], 10000);
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);

    readonly List<(uint Experience, uint Gold)> _saved = [];

    InstanceSessionPoe2 Session(Func<int, int, bool>? walkable = null, uint life = 58)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life), gold: 5,
            onProgress: (e, g) => _saved.Add((e, g)), walkable: walkable,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Coin.Id] = Coin, [Wisdom.Id] = Wisdom });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Tick(0.1);
        _saved.Clear();
        return session;
    }

    static List<byte[]> GoldMessages(IEnumerable<byte[]> sent) => [.. sent.Where(m => m[0] == 0x02 && m[1] is 0xfa or 0xdb)];

    [Fact]
    public void Several_heaps_in_reach_make_one_total_and_one_save_and_leave_the_other_items()
    {
        var s = Session();
        uint a = s.LayDown(Poe2Items.Create(Coin, 7), 200, 200), b = s.LayDown(Poe2Items.Create(Coin, 11), 215, 200);
        uint far = s.LayDown(Poe2Items.Create(Coin, 100), 240, 200), scroll = s.LayDown(Poe2Items.Create(Wisdom, 1), 201, 200);

        var sent = GoldMessages(s.Tick(0.2));

        Assert.Equal([InstanceProtocolPoe2.RemoveObject(a), InstanceProtocolPoe2.RemoveObject(b), InstancePassivesPoe2.Gold(23)], sent);
        Assert.Equal([(s.Experience, 23u)], _saved);
        Assert.Equal([far, scroll], s.GroundItems.Keys.Order());
        Assert.Empty(s.MainInventory);
        Assert.Empty(GoldMessages(s.Tick(0.3)));
        Assert.Single(_saved);
    }

    [Fact]
    public void The_reach_is_the_one_a_clicked_item_is_taken_in()
    {
        int reach = Enumerable.Range(1, 60).TakeWhile(d =>
        {
            var s = Session();
            s.LayDown(Poe2Items.Create(Coin, 1), 200 + d, 200);
            s.Tick(0.2);
            return s.Gold == 6;
        }).Count();
        Assert.True(reach < 60);
        Assert.InRange(reach, InstanceSessionPoe2.PickupReach, (int)Poe2ClientReach.InteractionMaximum(InstanceSessionPoe2.ItemObjectSize, InstanceSessionPoe2.PickupReach) + 6);
    }

    [Fact]
    public void A_wall_between_keeps_it_on_the_ground()
    {
        var s = Session((x, _) => x != 205);
        s.LayDown(Poe2Items.Create(Coin, 1), 210, 200);
        s.Tick(0.2);
        Assert.Equal(5u, s.Gold);
    }

    [Fact]
    public void The_dead_take_none()
    {
        var s = Session(life: 0);
        s.LayDown(Poe2Items.Create(Coin, 1), 200, 200);
        s.Tick(0.2);
        Assert.Equal(5u, s.Gold);
        Assert.Single(s.GroundItems);
    }

    [Fact]
    public void An_item_clicked_from_afar_is_taken_after_the_rest_of_the_walk_over_a_pause()
    {
        var s = Session();
        uint id = s.LayDown(Poe2Items.Create(Wisdom, 1), 300, 200);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}0000012C000000C8"), 0.3);
        s.Tick(0.5);
        s.Handle(Convert.FromHexString("01FF0001"), 0.5);
        for (double t = 1; t < 20; t++) s.Tick(t);
        s.Handle(Convert.FromHexString("01FF0000"), 20.5);
        s.Tick(20.55);
        Assert.InRange(s.Walk.Cell(s.GameTime(20.55)).X, 201, 220);
        Assert.Contains(id, s.GroundItems.Keys);
        for (double t = 20.6; t < 24; t += 0.05) s.Tick(t);
        Assert.Empty(s.GroundItems);
        Assert.Single(s.MainInventory);
    }

    [Fact]
    public void A_click_on_a_heap_already_taken_does_nothing()
    {
        var s = Session();
        uint id = s.LayDown(Poe2Items.Create(Coin, 1), 200, 200);
        s.Tick(0.2);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}000000C8000000C8"), 0.3);
        Assert.Empty(GoldMessages(s.Tick(0.4)));
        Assert.Equal(6u, s.Gold);
    }
}
