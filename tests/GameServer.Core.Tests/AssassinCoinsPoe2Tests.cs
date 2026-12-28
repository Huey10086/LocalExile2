using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Prospero's Blade and its coins (InstanceSessionPoe2.AssassinCoins.cs) on the client's own tables.</summary>
public class AssassinCoinsPoe2Tests
{
    const uint Slots = 133, Main = 1, Coin = 1139353134;
    const int Blade = 1053;

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100 && PresetWorldPoe2.Mods.Mods.Any(m => m.Source == Poe2ModTable.Coin);

    static Poe2ModTable.Mod Mod(string id) => PresetWorldPoe2.Mods.Mods.First(m => m.Id == id);

    static SavedItem Made(byte x, uint inventory, params (string Mod, int Value)[] mods) =>
        new(inventory, x, 0, Coin, 1, 80, (byte)ItemRarity.Magic, 1, [.. mods.Select(m => new SavedMod(Mod(m.Mod).Hash, [m.Value]))], Craft: new(Corrupted: true));

    static InstanceSessionPoe2 World(bool node, IReadOnlyList<Poe2Monster>? monsters, params SavedItem[] items)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [.. node ? new[] { Blade } : [], Poe2Passives.EncodeAscendancy(1)], items: items, monsters: monsters);
        s.Tick(0.1);
        return s;
    }

    static byte[] PickUp(uint inventory, uint item) => Convert.FromHexString("002A00" + inventory.ToString("X8") + item.ToString("X8") + "000000");
    static byte[] Place(uint inventory, uint x) => Convert.FromHexString("002C00" + inventory.ToString("X8") + x.ToString("X8") + "00000000" + "00" + "0000");

    static bool Worn(InstanceSessionPoe2 s, byte cell)
    {
        s.Handle(PickUp(Main, s.MainInventory[0].Id), 1);
        s.Handle(Place(Slots, cell), 1);
        bool there = s.Coins.Any(e => e.X == cell);
        if (!there) s.Handle(Place(Main, 0), 1);
        return there;
    }

    static int Stat(InstanceSessionPoe2 s, string stat) => s.PlayerStatBag().GetValueOrDefault(stat);

    [Theory]
    [InlineData(1)]
    [InlineData(80)]
    public void A_unique_boss_drops_a_coin_only_with_the_node(int level)
    {
        if (!Ready) return;
        List<Item> Coins(bool node, MonsterRarity rarity)
        {
            var s = World(node, [SkillsWestWorldPoe2.Still(210, 200, 1000, rarity, level)]);
            ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 0, 1_000_000, 0.2, 0, true, true, false, false)!).Count();
            for (double t = 0.2; t < 3; t += 0.1) s.Tick(t);
            return [.. s.GroundItems.Values.Select(g => g.Item).Where(i => PresetWorldPoe2.Items.Values.First(t => t.Hash == i.TypeHash).Id.Contains("AssassinCoin"))];
        }
        Assert.Empty(Coins(false, MonsterRarity.Unique));
        Assert.Empty(Coins(true, MonsterRarity.Rare));
        var coin = Assert.Single(Coins(true, MonsterRarity.Unique));
        Assert.Equal((ItemRarity.Magic, true, false), (coin.Rarity, coin.Corrupted, coin.Identified));
        Assert.Equal([Poe2ModTable.Prefix, Poe2ModTable.Suffix], coin.Mods.Select(PresetWorldPoe2.Mods.KindOf));
        Assert.All(coin.Mods, m => Assert.Equal(Poe2ModTable.Coin, PresetWorldPoe2.Mods.ByHash(m.Hash)!.Source));
    }

    [Fact]
    public void Two_coins_can_be_worn_and_give_their_stats_with_the_node()
    {
        if (!Ready) return;
        const string life = "maximum_life_+%";
        SavedItem Lively(byte x, int percent) => Made(x, Main, ("AssassinCoinPrefixMaximumLifeIncreasePercent1", percent), ("AssassinCoinFuriousWellspring1", 6));
        var without = World(false, null, Lively(0, 5));
        Assert.False(Worn(without, 0));
        Assert.Equal(0, Stat(without, life));

        var s = World(true, null, Lively(0, 5), Lively(1, 3), Lively(2, 4));
        int most = (int)WornStats.Get(s, "_maximumLife")!;
        Assert.True(Worn(s, 0));
        Assert.Equal((5, 6), (Stat(s, life), Stat(s, "maximum_rage")));
        Assert.Equal(1.05, (int)WornStats.Get(s, "_maximumLife")! / (double)most, 0.002);
        Assert.False(Worn(s, 2));     // two slots of the four
        Assert.False(Worn(s, 3));
        Assert.True(Worn(s, 1));
        Assert.Equal((8, 12), (Stat(s, life), Stat(s, "maximum_rage")));

        // As they come back on the next entry, and without the node then.
        var saved = s.SavedItems.Where(i => i.InventoryId == Slots).ToArray();
        Assert.Equal(2, saved.Length);
        Assert.Equal(8, Stat(World(true, null, saved), life));
        Assert.Equal(0, Stat(World(false, null, saved), life));

        s.Handle(PickUp(Slots, s.Coins[0].Id), 3);
        Assert.Single(s.Coins);
        Assert.Equal(3, Stat(s, life));
    }

    // No coin is lost: what would shut its slot is refused until it is out.
    [Fact]
    public void A_refund_or_another_ascendancy_waits_for_the_coins()
    {
        if (!Ready) return;
        byte[] refund = Convert.FromHexString("003E00" + Blade.ToString("X4") + "00");
        var s = World(true, null, Made(0, Slots, ("AssassinCoinPrefixMaximumLifeIncreasePercent1", 5)));
        var log = new List<string>();
        s.PassiveLog = log.Add;
        bool Has() => s.Passives.Contains(Blade);
        uint gold = (uint)WornStats.Get(s, "_gold")!;
        s.Handle(refund, 1);
        Assert.True(Has());
        s.Handle(Convert.FromHexString("004800"), 1);
        Assert.True(Has());
        var other = PresetWorldPoe2.TreeRows.Ascendancies.First(a => !a.Disabled && a.Character == Poe2Classes.Of(CharacterClass.Shadow).Index && a.ClassNo != 1);
        byte[] choose = [0, (byte)InstancePassivesPoe2.AscendancyChoiceId, 0, (byte)other.Row];
        ((HashSet<string>)WornStats.Get(s, "_questFlags")!).UnionWith([InstanceSessionPoe2.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag]);   // another may be chosen
        s.Handle(choose, 1);
        Assert.Equal((1, true, 1, gold), ((int)s.AscendancyClass, Has(), s.Coins.Count, (uint)WornStats.Get(s, "_gold")!));
        Assert.Equal(2, log.Count(l => l.Contains("Prospero")));   // 0x48 is the Atlas tree's (refund all)

        s.Handle(PickUp(Slots, s.Coins[0].Id), 2);
        s.Handle(Place(Main, 0), 2);
        Assert.Single(s.MainInventory);
        s.Handle(refund, 3);
        Assert.False(Has());
        Assert.Single(s.MainInventory);

        var changed = World(true, null);
        ((HashSet<string>)WornStats.Get(changed, "_questFlags")!).UnionWith([InstanceSessionPoe2.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag]);
        changed.Handle(choose, 1);
        Assert.Equal(other.ClassNo, (int)changed.AscendancyClass);
    }

    // Hulking Form's coin: "increased effect of Small Passive Skills" from the coin, not from the node itself.
    [Theory]
    [InlineData(10, 16)]    // 16.5 cut
    [InlineData(14, 17)]    // 17.1
    public void Small_passives_give_more_with_its_coin(int percent, int evasion)
    {
        if (!Ready) return;
        const int small = 37695;
        int Evasion(bool node, params SavedItem[] items) => PresetWorldPoe2.WithTree(CharacterClass.Shadow, [small, .. node ? new[] { Blade } : [], Poe2Passives.EncodeAscendancy(1)],
            items: items).PassiveStatBag().GetValueOrDefault("evasion_rating_+%");
        var coin = Made(0, Slots, ("AssassinCoinHulkingForm1", percent));
        Assert.Equal(15, Evasion(true));
        // 1.0.1's coin says has_hulking_form instead of a number: the node's 50 %, 22.5 cut.
        Assert.Equal(Protocol.Poe2Build.Is101 ? 22 : evasion, Evasion(true, coin));
        Assert.Equal(15, Evasion(false, coin));      // its slot is shut
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Each_worn_rune_gives_resistance_with_its_coin(int percent)
    {
        if (!Ready) return;
        var body = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.RuneSockets >= 2).OrderBy(t => t.Row).First();
        // One that gives a body armour no resistance itself.
        var rune = PresetWorldPoe2.Items.Values.First(t => t.Socketable is { Type: "Rune" } k && !k.Effects.Any(e => e.Stats.Any(x => x.Id.Contains("resist"))));
        var idol = PresetWorldPoe2.Items.Values.First(t => t.Socketable is { Type: "Idol" } k && !k.Effects.Any(e => e.Stats.Any(x => x.Id.Contains("resist"))));
        int[] Of(bool coin, params uint[] sockets)
        {
            SavedItem worn = new(Poe2Equipment.BodyArmourRow + 1u, 0, 0, body.Hash, 1, 80, (byte)ItemRarity.Normal, 1, Craft: new(Sockets: sockets));
            var s = World(true, null, coin ? [worn, Made(0, Slots, ("AssassinCoinRunicMeridians1", percent))] : [worn]);
            return [.. new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning }.Select(d => s.PlayerResistance(d, 0.2))];
        }
        var plain = Of(false, rune.Hash, rune.Hash);
        Assert.Equal(plain.Select(r => r + 2 * percent), Of(true, rune.Hash, rune.Hash));
        Assert.Equal(plain.Select(r => r + percent), Of(true, rune.Hash, idol.Hash));
        Assert.Equal(plain, Of(true, idol.Hash, idol.Hash));
    }
}
