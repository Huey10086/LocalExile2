using GameServer.Core.Protocol.Instance;
using Xunit;

namespace GameServer.Core.Tests;

public class Poe2MapWorldTests
{
    [Fact]
    public void The_league_and_the_world_map_seed_are_read_together()
    {
        Assert.Equal(((byte?)57, 1u), Poe2MapWorld.Parse("57:1"));
        Assert.Equal(((byte?)null, 0u), Poe2MapWorld.Parse(null));
        Assert.Equal(((byte?)null, 0u), Poe2MapWorld.Parse(" "));
    }

    [Theory]
    [InlineData("57")]
    [InlineData("57:")]
    [InlineData("300:1")]
    [InlineData("57:-1")]
    [InlineData("57:1:2")]
    public void A_value_that_is_not_both_numbers_stops_the_server(string value) =>
        Assert.Throws<FormatException>(() => Poe2MapWorld.Parse(value));

    [Fact]
    public void The_world_map_seed_goes_out_right_after_the_league_and_little_else_changes()
    {
        byte[] plain = new AreaInstancePoe2(1, 2, 3, 4).Encode();
        byte[] chosen = new AreaInstancePoe2(1, 2, 3, 4, League: 57, WorldMapSeed: 0x01020304).Encode();
        int at = Enumerable.Range(0, plain.Length).First(i => plain[i] != chosen[i]);
        Assert.Equal(AreaInstancePoe2.NoLeague, plain[at]);
        Assert.Equal(57, chosen[at]);
        Assert.Equal<byte>([1, 2, 3, 4], chosen[(at + 1)..(at + 5)]);
        Assert.Equal(plain[(at + 5)..], chosen[(at + 5)..]);
    }

    [Fact]
    public void The_league_camp_adds_the_flag_and_the_two_area_stats()
    {
        byte[] plain = new AreaInstancePoe2(1, 2, 3, 4).Encode();
        byte[] camp = new AreaInstancePoe2(1, 2, 3, 4, LeagueSiteCulture: 1341).Encode();
        int at = Enumerable.Range(0, plain.Length).First(i => plain[i] != camp[i]);
        Assert.Equal((0, 0x80), (plain[at], camp[at]));
        Assert.Equal(plain[(at + 1)..], camp[(at + 1)..plain.Length]);
        uint culture = 0x6000u, league = 0x7089u;
        Assert.Equal<byte>([2, (byte)(culture >> 8), (byte)culture, 0x85, 0x3d, (byte)(league >> 8), (byte)league, 1, 0, 0], camp[plain.Length..]);
    }

    [Fact]
    public void Every_area_with_the_leagues_chance_has_a_camp_and_the_first_four_none()
    {
        foreach (var area in new[] { "G1_5", "G1_6", "G1_7", "G1_8", "G1_9", "G1_10", "G1_11", "G1_12", "G1_13_1", "G1_13_2", "G1_14", "G1_15" })
            Assert.Equal(((ushort)1341, "ConquerorsSuppliesEzomyte"), Poe2MapWorld.SiteOf(area, 57));
        foreach (var area in new[] { "G1_1", "G1_2", "G1_3", "G1_4", "G1_town" })
            Assert.Equal(((ushort)0, (string?)null), Poe2MapWorld.SiteOf(area, 57));
        Assert.Equal(((ushort)0, (string?)null), Poe2MapWorld.SiteOf("G1_5", null));
    }

    /// <summary>The server's level is made with the chosen seed, so no other may reach the client. League 57 with seed 0 is a choice too.</summary>
    [Fact]
    public void A_chosen_world_map_seed_goes_before_a_characters_own()
    {
        Assert.Equal(2392u, Poe2MapWorld.SeedOr(2392, (null, 0)));
        Assert.Equal(1u, Poe2MapWorld.SeedOr(2392, (57, 1)));
        Assert.Equal(0u, Poe2MapWorld.SeedOr(2392, (57, 0)));
    }
}
