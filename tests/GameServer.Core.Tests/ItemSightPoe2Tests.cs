using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client has the items round the player alone (InstanceSessionPoe2.ItemSight.cs, Game_POE2_ITEMS_IN_SIGHT): one far away comes
/// when she is there, lying; one she leaves behind goes and comes again.</summary>
public class ItemSightPoe2Tests
{
    const int Sight = InstanceSessionPoe2.ItemSightCells, Out = InstanceSessionPoe2.ItemOutOfSightCells;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly Poe2Items.ItemType Coin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072, ["Base", "Usable", "Stack"], 10000);

    // The player at (1000, 1000); left: what lies there at the entry; a zombie on a cell of its own.
    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Entry) Enter(IEnumerable<int>? left = null, Poe2Items.ItemType? type = null, int zombieX = 1010, int seed = 0, bool on = true)
    {
        type ??= Wisdom;
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(zombieX, 1000, 1, MonsterObjectPoe2.BaseComponents));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 1000, GridY: 1000, Life: 58), monsters: [zombie], random: new Random(seed),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [type.Id] = type }) { DropFlight = true, ItemsInSight = on, SightRange = false };
        s.LayGroundItems([.. (left ?? []).Select(x => new WorldItemObjectPoe2(x, 1000, Poe2Items.Create(type)))]);
        return (s, s.Handle(AreaGenerated, 0));
    }

    static int Count(IEnumerable<byte[]> sent, byte[] message) => sent.Count(m => m.SequenceEqual(message));
    static byte[] Lying(InstanceSessionPoe2 s, uint id) => DropFlightPoe2Tests.Created(id, s.GroundItems[id], falling: false);
    static byte[] Falling(InstanceSessionPoe2 s, uint id) => DropFlightPoe2Tests.Created(id, s.GroundItems[id], falling: true);
    static byte[] Gone(uint id) => InstanceProtocolPoe2.RemoveObject(id);
    static byte[] Pick(uint id, int x) => Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{x:X8}000003E8");

    static List<byte[]> Ticks(InstanceSessionPoe2 s, double from, double to)
    {
        List<byte[]> sent = [];
        for (double t = from; t < to; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    static void To(InstanceSessionPoe2 s, double now, int x) => Assert.True(s.Arrange("tp", now, $"{x}", "1000").Result.Ok);

    [Fact]
    public void At_the_entry_only_what_is_in_sight_is_made_known_and_the_rest_comes_lying_when_she_is_there()
    {
        var (s, entry) = Enter([1000 + Sight, 1000 + Sight + 1]);
        uint near = s.GroundItems.Keys.Min(), far = s.GroundItems.Keys.Max();
        Assert.Equal((1, 0), (Count(entry, Lying(s, near)), Count(entry, Lying(s, far))));
        Assert.Equal(0, Count(Ticks(s, 0.1, 2), Lying(s, far)));

        To(s, 2, 1100);
        Assert.Equal(0, Count(Ticks(s, 2.05, 2.25), Lying(s, far)));      // the camera follows first
        var sent = Ticks(s, 2.3, 5);
        Assert.Equal((1, 0, 0), (Count(sent, Lying(s, far)), Count(sent, Falling(s, far)), Count(sent, Lying(s, near))));
    }

    [Fact]
    public void One_left_behind_goes_beyond_the_farther_edge_and_comes_again()
    {
        var (s, _) = Enter([1000]);
        uint id = s.GroundItems.Keys.Single();
        To(s, 1, 1000 + Out);
        Assert.Equal(0, Count(Ticks(s, 1.05, 2), Gone(id)));
        To(s, 2, 1000 + Out + 1);
        Assert.Equal(1, Count(Ticks(s, 2.05, 4), Gone(id)));
        To(s, 4, 1000 + Sight + 1);
        Assert.Equal(0, Count(Ticks(s, 4.05, 6), Lying(s, id)));          // between the two edges nothing changes
        To(s, 6, 1000 + Sight);
        Assert.Equal(1, Count(Ticks(s, 6.05, 8), Lying(s, id)));
        Assert.Single(s.GroundItems);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(600, false)]
    public void A_drop_in_sight_falls_at_once_and_one_far_away_waits_and_lies(int away, bool seen)
    {
        for (int seed = 0; seed < 1000; seed++)
        {
            var (s, _) = Enter(zombieX: 1000 + away, seed: seed);
            var kill = s.Arrange("killall", 0.1, "2000");
            Assert.True(kill.Result.Ok);
            var sent = kill.Sent.Concat(Ticks(s, 0.15, 1)).ToList();
            if (s.GroundItems.Count == 0) continue;
            uint id = s.GroundItems.Keys.First();
            Assert.Equal(0, Count(sent, Lying(s, id)));
            if (!seen)
            {
                Assert.Equal(0, Count(sent, Falling(s, id)));
                To(s, 1, 1000 + away - 40);
                var there = Ticks(s, 1.05, 3);
                Assert.Equal((1, 0), (Count(there, Lying(s, id)), Count(there, Falling(s, id))));
            }
            return;
        }
        Assert.Fail("none of 1000 kills dropped it");
    }

    [Fact]
    public void One_picked_from_afar_is_made_known_first_and_stays_known_on_the_way()
    {
        var (s, _) = Enter([1300]);
        uint id = s.GroundItems.Keys.Single();
        byte[] lying = Lying(s, id);
        var answer = s.Handle(Pick(id, 1300), 1);
        Assert.Equal(lying, answer[0]);
        Assert.True(answer.Count > 1);
        var way = Ticks(s, 1.05, 30);
        Assert.Equal((0, 1), (Count(way, lying), Count(way, Gone(id))));   // gone once: taken
        Assert.Single(s.MainInventory);
    }

    [Fact]
    public void What_is_taken_before_the_client_knew_it_is_never_sent_nor_removed()
    {
        var (s, _) = Enter([1400], Coin);
        uint id = s.GroundItems.Keys.Single();
        byte[] lying = Lying(s, id);
        To(s, 1, 1400);
        var sent = Ticks(s, 1.05, 5);
        Assert.Empty(s.GroundItems);
        Assert.True(s.Gold > 0);
        Assert.Equal((0, 0), (Count(sent, lying), Count(sent, Gone(id))));
    }

    [Fact]
    public void What_another_visit_took_away_does_not_come()
    {
        var (s, _) = Enter([1400]);
        uint id = s.GroundItems.Keys.Single();
        byte[] lying = Lying(s, id);
        Assert.Single(s.TakeGroundItems());
        To(s, 1, 1400);
        Assert.Equal(0, Count(Ticks(s, 1.05, 3), lying));
    }

    [Fact]
    public void Switched_off_everything_is_sent_at_once_and_what_was_held_back_comes()
    {
        var (off, entry) = Enter([1400], on: false);
        Assert.Equal(1, Count(entry, Lying(off, off.GroundItems.Keys.Single())));

        var (s, held) = Enter([1400]);
        byte[] lying = Lying(s, s.GroundItems.Keys.Single());
        Assert.Equal(0, Count(held, lying));
        s.ItemsInSight = false;
        Assert.Equal(1, Count(Ticks(s, 0.1, 1), lying));
    }
}
