using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Where drops lie (<see cref="Poe2DropCells"/>): together as recorded, or, switched off, each on a free, reachable cell of its own round
/// the place.</summary>
[Collection(SharedState.Name)]
public class DropCellsPoe2Tests
{
    /// <summary>Game_POE2_DROP_ONE_CELL off for a test.</summary>
    internal sealed class Scattered : IDisposable
    {
        public Scattered() => Poe2DropCells.OneCell = false;
        public void Dispose() => Poe2DropCells.OneCell = true;
    }

    // Recorded on the official server, 28 Dec, 1.0.1: 41 of 47 sources with two or more items.
    [Fact]
    public void A_kills_items_lie_on_one_cell_and_its_gold_as_far_from_it_as_recorded()
    {
        int items = 0, gold = 0;
        for (int seed = 0; seed < 160; seed++)
        {
            var s = Killed(seed, (x, y) => x != 233, (230, 200));
            foreach (var g in s.GroundItems.OrderBy(g => g.Key).Skip(1).Select(g => g.Value))
                if (g.Item.TypeHash == Coin.Hash) { gold++; Assert.InRange(Far((g.GridX, g.GridY), (230, 200)), 0, Poe2DropCells.GoldRadius); Assert.True(g.GridX < 233); }
                else { items++; Assert.Equal((230, 200), (g.GridX, g.GridY)); }
        }
        Assert.True(items > 20 && gold > 20, $"{items} items, {gold} heaps");
    }

    // Recorded there, 50 heaps: 11 on the items' cell, none at one cell, 12 beyond four.
    [Fact]
    public void Gold_lies_on_the_place_or_two_to_four_and_a_half_cells_off()
    {
        var far = Enumerable.Range(0, 2000).Select(n => (X: 100 + n * 37 % 911, Y: 100 + n * 53 % 877)).Select(p => Far(Poe2DropCells.Together(p, [true])[0], p)).ToList();
        Assert.DoesNotContain(far, d => d is > 0 and < 2 or > Poe2DropCells.GoldRadius);
        Assert.InRange(far.Count(d => d == 0) / 2000.0, 0.17, 0.27);        // 0.22
        Assert.InRange(far.Count(d => d > 4) / 2000.0, 0.19, 0.29);         // 0.24
        Assert.Equal((200, 200), Poe2DropCells.Together((200, 200), [true], (_, _) => false)[0]);
    }

    // Recorded there, seven of seven: the item lies there again as another object, and still can be had.
    [Fact]
    public void With_a_full_bag_the_item_falls_again_on_its_cell()
    {
        SavedItem[] full = [.. from x in Enumerable.Range(0, 12) from y in Enumerable.Range(0, 5) select new SavedItem(1, (byte)x, (byte)y, Wisdom.Hash, 40)];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            random: new Random(1), items: full, itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom, [Coin.Id] = Coin });
        s.DropFlight = true;
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        uint id = s.LayDown(Poe2Items.Create(Wisdom, 3), 205, 200);
        List<byte[]> sent = [.. s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + 205.ToString("X8") + 200.ToString("X8")), 1)];
        for (double now = 1; now < 3; now += 0.05) sent.AddRange(s.Tick(now));
        var (again, ground) = Assert.Single(s.GroundItems);
        Assert.NotEqual(id, again);
        Assert.Equal((205, 200, 3), (ground.GridX, ground.GridY, (int)ground.Item.StackSize));
        int At(byte[] m) => sent.FindIndex(x => x.SequenceEqual(m));
        Assert.InRange(At(InstanceSessionPoe2.InventoryFull()), 0, At(DropFlightPoe2Tests.Created(again, ground, falling: true)) - 1);
        Assert.True(At(InstanceProtocolPoe2.RemoveObject(id)) > 0);
    }

    static readonly (int X, int Y) Place = (200, 200);

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Theory]
    [InlineData(200, 200)]
    [InlineData(731, 1204)]
    [InlineData(57, 988)]
    [InlineData(1002, 415)]
    public void Ten_drops_on_open_ground_are_a_small_scatter_round_the_place(int x, int y)
    {
        var cells = Poe2DropCells.Find((x, y), 10, []);

        Assert.Equal(10, cells.Count);
        Assert.Equal((x, y), cells[0]);
        for (int i = 0; i < cells.Count; i++)
        {
            Assert.InRange(Far(cells[i], (x, y)), 0, 6);
            for (int k = 0; k < i; k++) Assert.True(Far(cells[i], cells[k]) > Poe2DropCells.Apart, $"{cells[k]} and {cells[i]}");
        }
        Assert.Equal(cells, Poe2DropCells.Find((x, y), 10, []));
    }

    [Fact]
    public void A_very_big_kill_still_has_a_cell_for_each()
    {
        var cells = Poe2DropCells.Find(Place, 120, []);
        Assert.Equal(120, cells.Distinct().Count());
        Assert.All(cells, c => Assert.True(Far(c, Place) <= Poe2DropCells.Radius));
    }

    [Fact]
    public void Nothing_falls_where_something_lies()
    {
        (int X, int Y)[] lying = [Place, (203, 202), (198, 197), (900, 900)];
        var cells = Poe2DropCells.Find(Place, 30, lying);
        Assert.Equal(30, cells.Distinct().Count());
        Assert.Empty(cells.Intersect(lying));
    }

    [Fact]
    public void In_a_passage_one_cell_wide_they_lie_along_it()
    {
        var cells = Poe2DropCells.Find(Place, 20, [], (_, y) => y == 200);
        Assert.Equal(20, cells.Distinct().Count());
        Assert.All(cells, c => Assert.Equal(200, c.Y));
    }

    [Fact]
    public void A_full_room_keeps_the_rest_on_the_place()
    {
        static bool Room(int x, int y) => x is >= 199 and <= 201 && y is >= 199 and <= 201;
        (int X, int Y)[] lying = [(199, 199), (201, 201), (200, 199), (199, 200)];
        var cells = Poe2DropCells.Find(Place, 9, lying, Room);
        Assert.Equal(9, cells.Count);
        Assert.All(cells, c => Assert.True(Room(c.X, c.Y)));
        Assert.Equal(5, cells.Distinct().Count());
        Assert.Equal(5, cells.Count(c => c == Place));
    }

    // ---- In the world ----

    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly Poe2Items.ItemType Coin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072, ["Base", "Usable", "Stack"], 10000);

    // A unique monster at (230, 200) killed at once; the player stands at (200, 200) with more life than anything takes.
    static InstanceSessionPoe2 Killed(int seed, Func<int, int, bool>? walkable = null, params (int X, int Y)[] lying)
    {
        var boss = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(230, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [boss], random: new Random(seed), walkable: walkable,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom, [Coin.Id] = Coin });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Arrange("life", 0, "on");
        foreach (var (x, y) in lying) s.LayDown(Poe2Items.Create(Wisdom, 7), x, y);
        s.Arrange("killall", 0.5);
        return s;
    }

    static List<(int X, int Y)> Cells(InstanceSessionPoe2 s) => [.. s.GroundItems.OrderBy(g => g.Key).Select(g => (g.Value.GridX, g.Value.GridY))];
    static List<(uint, uint)> What(InstanceSessionPoe2 s) => [.. s.GroundItems.OrderBy(g => g.Key).Select(g => (g.Value.Item.TypeHash, (uint)g.Value.Item.StackSize))];

    [Fact]
    public void A_kills_items_and_gold_each_have_their_cell_and_the_place_changes_nothing_of_what_drops()
    {
        using var scattered = new Scattered();
        int many = 0;
        for (int seed = 0; seed < 160; seed++)
        {
            var open = Killed(seed);
            var cells = Cells(open);
            if (cells.Count == 0) continue;
            many += cells.Count > 3 ? 1 : 0;
            Assert.Equal((230, 200), cells[0]);
            Assert.Equal(cells.Count, cells.Distinct().Count());

            // A thin wall at x = 233 with another room behind it, and one at y = 197: narrow, and never beyond them.
            var narrow = Killed(seed, (x, y) => x != 233 && y >= 198 && y <= 204);
            Assert.Equal(What(open), What(narrow));
            Assert.Equal(cells.Count, Cells(narrow).Distinct().Count());
            Assert.All(Cells(narrow), c => Assert.True(c.X < 233 && c.Y is >= 198 and <= 204, $"{c}"));
        }
        Assert.True(many > 5, $"{many} kills with more than three drops");
    }

    [Fact]
    public void A_drop_does_not_fall_on_what_lies_there()
    {
        using var scattered = new Scattered();
        for (int seed = 0; seed < 20; seed++)
        {
            var s = Killed(seed, null, (230, 200), (232, 203));
            Assert.Equal(s.GroundItems.Count, Cells(s).Distinct().Count());
        }
    }

    [Fact]
    public void Over_a_pit_the_drops_come_to_the_edge_on_the_players_side()
    {
        for (int seed = 0; seed < 20; seed++)
            Assert.All(Cells(Killed(seed, (x, _) => x is < 226 or > 232)), c => Assert.True(c.X < 226, $"{c}"));
    }

    [Fact]
    public void All_of_it_is_taken_with_a_click_and_what_is_left_lies_where_it_lay()
    {
        var s = Enumerable.Range(0, 5000).Select(seed => Killed(seed)).First(k => k.GroundItems.Values.Count(g => g.Item.TypeHash == Wisdom.Hash) > 2);
        var scrolls = s.GroundItems.Where(g => g.Value.Item.TypeHash == Wisdom.Hash).OrderBy(g => g.Key).ToList();
        double now = 1;
        foreach (var (id, _) in scrolls.Skip(1))
        {
            s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000E6" + "000000C8"), now);
            for (int i = 0; i < 100; i++) s.Tick(now += 0.05);
            Assert.DoesNotContain(id, s.GroundItems.Keys);
        }
        Assert.Equal(scrolls.Skip(1).Sum(g => g.Value.Item.StackSize), s.MainInventory.Sum(e => e.Item.StackSize));
        Assert.Contains(scrolls[0].Value, s.TakeGroundItems());
    }
}
