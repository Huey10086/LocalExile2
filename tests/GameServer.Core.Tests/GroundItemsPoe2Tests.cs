using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What lies on the ground when the player leaves lies there again on the next entry into the same area instance
/// (Poe2InstanceItems, InstanceSessionPoe2.GroundMemory.cs).</summary>
public class GroundItemsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Pick(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    static readonly Poe2Items.ItemType Coin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072, ["Base", "Usable", "Stack"], 10000);
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly Poe2Items.ItemType Cuirass = new("Metadata/Items/Armours/BodyArmours/FourBodyStr1", 2259, "Rusted Cuirass",
        0x2b2b2b2b, 2, 3, 1, 4002, ["Base", "Mods", "Armour", "Sockets"], Armour: new(32, 0, 0), ClassName: "Body Armour");
    static readonly TimeSpan Kept = TimeSpan.FromMinutes(8);
    const string Here = "9875|7|1|Exile";

    sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // An entry as the Gateway makes it: what lies there first, then the client's area.
    static (InstanceSessionPoe2 Session, Poe2InstanceItems.Visit Visit, IReadOnlyList<byte[]> Sent) Enter(Poe2InstanceItems memory, string key = Here,
        IEnumerable<SavedItem>? bag = null) => EnterAsync(memory, key, bag).GetAwaiter().GetResult();

    static async Task<(InstanceSessionPoe2 Session, Poe2InstanceItems.Visit Visit, IReadOnlyList<byte[]> Sent)> EnterAsync(Poe2InstanceItems memory,
        string key = Here, IEnumerable<SavedItem>? bag = null, Task<bool>? saved = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), items: bag ?? [],
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Coin.Id] = Coin, [Wisdom.Id] = Wisdom, [Cuirass.Id] = Cuirass });
        var visit = new Poe2InstanceItems.Visit(key, s.TakeGroundItems, () => saved ?? Task.FromResult(true));
        s.LayGroundItems(await memory.Enter(visit, Kept));
        return (s, visit, s.Handle(AreaGenerated, 0));
    }

    static void TakeAll(InstanceSessionPoe2 s)
    {
        double now = 1;
        foreach (uint id in s.GroundItems.Keys)
        {
            s.Handle(Pick(id), now);
            s.Handle(InstanceCombatPoe2Tests.Release, now);
            s.Tick(now += 5);
        }
    }

    [Fact]
    public void What_a_full_bag_left_lies_there_again_and_is_taken_once()
    {
        var memory = new Poe2InstanceItems(new FakeClock());
        // Every cell taken by a full stack.
        var full = Enumerable.Range(0, 60).Select(n => new SavedItem(1, (byte)(n % 12), (byte)(n / 12), Wisdom.Hash, 40));
        var (first, visit, _) = Enter(memory, bag: full);
        var armour = Poe2Items.Create(Cuirass);
        first.LayDown(armour, 210, 205);
        first.LayDown(Poe2Items.Create(Coin, 17), 260, 200);
        TakeAll(first);
        Assert.Equal(17u, first.Gold);
        Assert.Single(first.GroundItems);   // no room for it
        first.LayDown(Poe2Items.Create(Coin, 5), 260, 260);
        memory.Leave(visit);
        Assert.Empty(first.GroundItems);

        var (second, again, sent) = Enter(memory);
        Assert.Equal([(210, 205, Cuirass.Hash), (260, 260, Coin.Hash)], second.GroundItems.Values.Select(g => (g.GridX, g.GridY, g.Item.TypeHash)));
        Assert.Same(armour, second.GroundItems.Values.First().Item);
        Assert.All(second.GroundItems, g => Assert.Contains(sent, m => m.SequenceEqual(
            InstanceProtocolPoe2.CreateObject(g.Key, InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath), g.Value.Blob()))));
        TakeAll(second);
        Assert.Equal(Cuirass.Hash, Assert.Single(second.MainInventory).Item.TypeHash);
        Assert.Equal(5u, second.Gold);
        memory.Leave(again);

        Assert.Empty(Enter(memory).Session.GroundItems);
    }

    [Fact]
    public void Another_instance_has_none_and_they_go_with_their_own()
    {
        var clock = new FakeClock();
        var memory = new Poe2InstanceItems(clock);
        var (s, visit, _) = Enter(memory);
        s.LayDown(Poe2Items.Create(Wisdom, 1), 210, 200);
        clock.Now += TimeSpan.FromHours(1);          // with a player in it, it does not end
        memory.Leave(visit);
        Assert.Equal(1, memory.Count);

        var (other, elsewhere, _) = Enter(memory, "9875|8|1|Exile");
        Assert.Empty(other.GroundItems);
        memory.Leave(elsewhere);
        Assert.Equal(1, memory.Count);               // nothing lies in that one: nothing to keep

        clock.Now += Kept;
        Assert.Equal(0, memory.Count);
        Assert.Empty(Enter(memory).Session.GroundItems);
    }

    // The inventory save of a drop failed: the account still has the item.
    [Fact]
    public void A_visit_whose_inventory_was_not_saved_leaves_nothing_and_ends()
    {
        var clock = new FakeClock();
        var memory = new Poe2InstanceItems(clock);
        var (s, visit, _) = Enter(memory);
        s.LayDown(Poe2Items.Create(Wisdom, 1), 210, 200);
        memory.Leave(visit, keep: false);
        Assert.Equal(0, memory.Count);
        Assert.Empty(Enter(memory).Session.GroundItems);
    }

    // The connection of before the login may still be closing.
    [Fact]
    public void A_quick_login_again_finds_the_items_of_the_session_it_replaces()
    {
        var memory = new Poe2InstanceItems(new FakeClock());
        var (old, visit, _) = Enter(memory);
        old.LayDown(Poe2Items.Create(Wisdom, 3), 210, 200);

        var (now, later, _) = Enter(memory);
        Assert.Single(now.GroundItems);
        Assert.Empty(old.GroundItems);               // one place at a time
        memory.Leave(visit);
        Assert.Single(now.GroundItems);
        memory.Leave(later);
        Assert.Single(Enter(memory).Session.GroundItems);
    }

    // Auth refuses the save of a drop that comes once the new session has loaded the character, whose bag then has the item.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_quick_login_again_takes_the_items_only_once_their_session_has_saved(bool saved)
    {
        var memory = new Poe2InstanceItems(new FakeClock());
        var answer = new TaskCompletionSource<bool>();
        var (old, visit, _) = await EnterAsync(memory, saved: answer.Task);
        old.LayDown(Poe2Items.Create(Wisdom, 3), 210, 200);

        var again = EnterAsync(memory);
        Assert.False(again.IsCompleted);
        answer.SetResult(saved);
        var (now, later, _) = await again;
        Assert.Equal(saved ? 1 : 0, now.GroundItems.Count);
        memory.Leave(visit, keep: saved);
        memory.Leave(later);
        Assert.Equal(saved ? 1 : 0, (await EnterAsync(memory)).Session.GroundItems.Count);
    }
}
