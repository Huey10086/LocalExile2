using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The buy window as the official server sent it on 28 Dec, 1.0.1 (52 windows; their lengths, and the film): Una's and Renly's tabs
/// without a name, the Buyback tab once something was sold, the window again with every sale; the gambler's prices of the one visit.</summary>
[Collection(SharedState.Name)]
public class VendorWindowPoe2Tests : SharedState
{
    public VendorWindowPoe2Tests() => Poe2Shops.Recorded = true;

    static byte[] Window(IEnumerable<byte[]> sent) => Assert.Single(sent, m => m[0] == 0 && m[1] == InstanceNpcsPoe2.ShopWindowId);
    static int Named(byte[] window) => window[9];
    static int Grids(byte[] window) => window[11] << 8 | window[12];
    static int Elements(byte[] window) => window[13 + 4 * Grids(window)] << 8 | window[14 + 4 * Grids(window)];
    static byte[] Sell(uint item) => Convert.FromHexString("00AD" + "00" + item.ToString("X8") + "00");

    [Fact]
    public void A_vendor_s_tabs_have_no_names_and_buyback_comes_with_the_first_sale()
    {
        var session = ShopPoe2Tests.AtVendor("Metadata/NPC/Four_Act1/Renly", out var opened, gold: 100_000);
        var window = Window(opened);

        // Three stock tabs: 27 bytes, as Renly's window before a sale (Una's one tab: 19); the count is there, no element.
        Assert.Equal((27, 3, 3, 0), (window.Length, Named(window), Grids(window), Elements(window)));

        session.Handle(ShopPoe2Tests.Buy(0x10000, 0, 0), 2);
        session.Handle(ShopPoe2Tests.Buy(0x10001, 4, 0), 2);
        uint[] mine = [.. session.MainInventory.Select(i => i.Id)];
        Assert.Equal(2, mine.Length);

        // The first sale makes the grid, fills it and sends the window with it: 31 bytes. The second fills it and sends the window again.
        var first = session.Handle(Sell(mine[0]), 3);
        Assert.Contains(first, m => m.SequenceEqual(InstanceInventoriesPoe2.AddInventory(InstanceNpcsPoe2.BuybackTabId, InstanceNpcsPoe2.ShopTabSlot, InstanceNpcsPoe2.ShopManager)));
        Assert.Equal((31, 3, 4, 0), (Window(first).Length, Named(Window(first)), Grids(Window(first)), Elements(Window(first))));
        var second = session.Handle(Sell(mine[1]), 4);
        Assert.Equal(Window(first), Window(second));
        Assert.DoesNotContain(second, m => m[1] == 0xdf);
    }

    [Fact]
    public void A_gambler_s_tabs_keep_the_client_s_names()
    {
        ShopPoe2Tests.AtVendor("Metadata/NPC/Four_Act1/Finn", out var opened);
        var window = Window(opened);

        // Eight bytes an element: Finn's four tabs and Buyback were 67.
        Assert.Equal((15 + 4 + 8, 1, 1, 1), (window.Length, Named(window), Grids(window), Elements(window)));
    }

    [Theory]
    [InlineData("Weapons/OneHandWeapons/OneHandMaces/FourSceptreGamble", 349)]
    [InlineData("Weapons/TwoHandWeapons/Bows/FourBowGamble", 349)]
    [InlineData("Weapons/OneHandWeapons/Talisman/FourTalismanGamble", 437)]
    [InlineData("Weapons/TwoHandWeapons/Traps/FourTrapGamble", 437)]
    [InlineData("Armours/BodyArmours/FourBodyIntGamble", 437)]
    [InlineData("Armours/Helmets/FourHelmetStrGamble", 316)]
    [InlineData("Armours/Shields/FourShieldStrDexGamble", 316)]
    [InlineData("Armours/Focii/FourFocusGamble", 316)]
    [InlineData("Armours/Gloves/FourGlovesDexGamble", 306)]
    [InlineData("Armours/Boots/FourBootsStrGamble", 306)]
    [InlineData("Quivers/FourQuiverGamble", 1030)]
    [InlineData("Rings/FourRingGamble", 2060)]
    [InlineData("Amulets/FourAmuletGamble", 3090)]
    [InlineData("Belts/FourBeltGamble", 1648)]
    public void A_gamble_costs_what_it_cost_there(string id, int price)
    {
        Assert.Equal(price, Poe2Shops.GamblePrice("Metadata/Items/" + id));
    }

    [Fact]
    public void A_gambler_s_line_has_the_recorded_price_and_the_table_s_without_the_switch()
    {
        var gamble = new Poe2Items.ItemType("Metadata/Items/Armours/Helmets/FourHelmetStrGamble", 32, "Random Helmet", 6, 2, 2, 1, 6, ["Base"], ClassName: "HiddenItem",
            Gold: 300, Unsellable: true);
        var helmet = new Poe2Items.ItemType("Metadata/Items/Armours/Helmets/FourHelmetStr1", 31, "Rusted Greathelm", 4, 2, 2, 1, 5, ["Base", "Mods", "Armour"],
            Armour: new(20, 0, 0), ClassName: "Helmet", Gold: 50);
        var types = new[] { gamble, helmet }.ToDictionary(t => t.Id);

        Assert.Equal(316, Assert.Single(Poe2Shops.GambleLines(types, 2, null)).Gold);
        Assert.Null(Poe2Shops.GamblePrice(helmet.Id));
        Poe2Shops.Recorded = false;
        Assert.Equal(300, Assert.Single(Poe2Shops.GambleLines(types, 2, null)).Gold);
    }
}
