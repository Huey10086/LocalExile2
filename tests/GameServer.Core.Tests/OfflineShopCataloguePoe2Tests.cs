using System.Text.Json;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class OfflineShopCataloguePoe2Tests
{
    [Fact]
    public void All_thirteen_personal_and_guild_areas_and_three_services_are_hidden()
    {
        string[] areas = ["AlpinePlateau", "BlackCathedral", "Canopy", "Chaos", "CivicSquare", "Hourglass",
            "Mausoleum", "Membrane", "Monolith", "RedQueensChambers", "Transcendent", "Twisted", "VastiriPlains"];
        foreach (string prefix in new[] { "", "Guild" })
        {
            foreach (string area in areas) Assert.True(Poe2OfflineShopCatalogue.Hidden(prefix + area + "Hideout"));
            Assert.True(Poe2OfflineShopCatalogue.Hidden(prefix + "HideoutMusicPlayer"));
        }
        Assert.True(Poe2OfflineShopCatalogue.Hidden("GuildMemberSlotBundle"));
        foreach (var id in new[] { "SkinTransfer", "SkinTransferPack10", "SkinTransferPack50", "GuildCurrencyTab",
            "NewHideout", "GuildHideoutDecoration", "MemberSlotBundle", "HideoutMusicPlayerDecoration", "hideoutmusicplayer" })
            Assert.False(Poe2OfflineShopCatalogue.Hidden(id));
    }

    [Fact]
    public void Snapshot_keeps_prices_order_and_bundle_contents_and_drops_only_empty_variant_groups()
    {
        var input = """{"stamp":"cache","data":[{"id":"SkinTransfer","cost":3},{"id":"GuildMemberSlotBundle"},{"id":"pack","items":[{"id":"ChaosHideout"}]},{"id":"a","variants":[{"id":"GuildCanopyHideout"},{"id":"SkinTransferPack10","name":"塑形"}]},{"id":"b","variants":[{"id":"HideoutMusicPlayer"}]}]}"""u8;
        var result = Poe2OfflineShopCatalogue.Filter(input, out int removed);
        Assert.Equal(3, removed);
        Assert.NotNull(result);
        using var doc = JsonDocument.Parse(result);
        Assert.Equal("cache", doc.RootElement.GetProperty("stamp").GetString());
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal(3, data.GetArrayLength());
        Assert.Equal(3, data[0].GetProperty("cost").GetInt32());
        Assert.Equal("ChaosHideout", data[1].GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal("塑形", Assert.Single(data[2].GetProperty("variants").EnumerateArray()).GetProperty("name").GetString());
        Assert.Null(Poe2OfflineShopCatalogue.Filter(result, out int again));
        Assert.Equal(0, again);
    }

    [Fact]
    public void Bad_or_fully_empty_replacements_are_rejected()
    {
        Assert.Throws<JsonException>(() => Poe2OfflineShopCatalogue.Filter("{}"u8, out _));
        Assert.Throws<JsonException>(() => Poe2OfflineShopCatalogue.Filter("""{"data":[{}]}"""u8, out _));
        Assert.Throws<JsonException>(() => Poe2OfflineShopCatalogue.Filter("""{"data":[{"id":"ChaosHideout"}]}"""u8, out _));
    }
}
