using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>An item that drops flies (WorldItem flag bit 0, Game_POE2_DROP_FLIGHT); one that lies there already does not
/// (poe2-items-crafting.md, "The flight of a drop"). Chests, strongboxes, the wounded man and the goddess have theirs in their own tests.</summary>
public class DropFlightPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly byte[] DropHeld = Convert.FromHexString("002B00");
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly Poe2Items.ItemType Coin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072, ["Base", "Usable", "Stack"], 10000);

    static InstanceSessionPoe2 InWorld(bool flight, Poe2Items.ItemType type, int seed = 0, IReadOnlyList<WorldItemObjectPoe2>? left = null)
        => Enter(flight, type, seed, left).Session;

    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Sent) Enter(bool flight, Poe2Items.ItemType type, int seed = 0,
        IReadOnlyList<WorldItemObjectPoe2>? left = null)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [zombie], random: new Random(seed),
            items: [new SavedItem(1, 3, 2, Wisdom.Hash, 5)],
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [type.Id] = type, [Wisdom.Id] = Wisdom }) { DropFlight = flight };
        s.LayGroundItems(left ?? []);
        return (s, s.Handle(AreaGenerated, 0));
    }

    internal static byte[] Created(uint id, WorldItemObjectPoe2 ground, bool falling) =>
        InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath), ground.Blob(falling));

    static void OnlyAs(IEnumerable<byte[]> sent, KeyValuePair<uint, WorldItemObjectPoe2> item, bool falling)
    {
        Assert.Single(sent, m => m.SequenceEqual(Created(item.Key, item.Value, falling)));
        Assert.DoesNotContain(sent, m => m.SequenceEqual(Created(item.Key, item.Value, !falling)));
    }

    [Fact]
    public void A_falling_item_differs_in_the_flag_alone()
    {
        var item = new WorldItemObjectPoe2(210, 200, Poe2Items.Create(Wisdom));
        byte[] lies = item.Blob(), falls = item.Blob(falling: true);

        Assert.Equal(lies.Length, falls.Length);
        // Object flags and base data 2, Positioned 17, Animated 1, then WorldItem: the owner's u32 and the flags.
        Assert.Equal([2 + 17 + 1 + 4], Enumerable.Range(0, lies.Length).Where(i => lies[i] != falls[i]));
        Assert.Equal((0, 1), (lies[24], falls[24]));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void What_a_monster_drops_falls_and_lies_there_at_the_next_entry(bool flight, bool gold)
    {
        var type = gold ? Coin : Wisdom;
        for (int seed = 0; seed < 1000; seed++)
        {
            var s = InWorld(flight, type, seed);
            s.Handle(PunchZombie, 0);
            s.Handle(InstanceCombatPoe2Tests.Release, 0);
            var sent = s.Tick(1);
            if (!s.GroundItems.Any(g => g.Value.Item.TypeHash == type.Hash)) continue;
            foreach (var g in s.GroundItems) OnlyAs(sent, g, falling: flight);

            var (next, entry) = Enter(flight, type, left: s.TakeGroundItems());
            Assert.NotEmpty(next.GroundItems);
            foreach (var g in next.GroundItems) OnlyAs(entry, g, falling: false);
            return;
        }
        Assert.Fail("none of 1000 kills dropped it");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_the_player_throws_down_falls(bool flight)
    {
        var s = InWorld(flight, Wisdom);
        s.Handle(Convert.FromHexString("002A00" + 1.ToString("X8") + s.MainInventory.Single().Id.ToString("X8") + "00" + "0000"), 0);

        var sent = s.Handle(DropHeld, 1);

        OnlyAs(sent, Assert.Single(s.GroundItems), falling: flight);
    }
}
