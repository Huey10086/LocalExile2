using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>What Game_POE2_UNTRIED opens and closes (InstanceSessionPoe2.Untried.cs).</summary>
public class UntriedNamesPoe2Tests
{
    [Theory]
    [InlineData(null, true, false)]
    [InlineData("", true, false)]
    [InlineData("GeyserPlayer", true, true)]
    [InlineData("all", true, true)]
    [InlineData("-RadiancePlayer", false, false)]
    [InlineData("all,-RadiancePlayer", false, true)]
    [InlineData("-all", false, false)]
    [InlineData("-all, geyserplayer", false, true)]
    public void What_was_read_against_the_client_is_open_until_it_is_closed(string? value, bool radiance, bool geyser)
    {
        var open = InstanceSessionPoe2.UntriedFrom(value);
        Assert.Equal((radiance, geyser), (open.Contains("RadiancePlayer"), open.Contains("GeyserPlayer")));
    }

    [Fact]
    public void Only_known_names_are_open_by_default_and_none_of_the_known_dangers()
    {
        var open = InstanceSessionPoe2.UntriedFrom(null);
        Assert.Subset(InstanceSessionPoe2.UntriedNames.ToHashSet(), open.ToHashSet());
        Assert.Contains("corrupted_blood", open);        // its danger is an empty list, which is never sent (BuffMessagesPoe2Tests)
        Assert.DoesNotContain("corrupted_blood", InstanceSessionPoe2.UntriedFrom("-corrupted_blood"));
        Assert.DoesNotContain("EchoingStrikesPlayer", open);
        Assert.Null(InstanceSessionPoe2.UntriedUnknown("all,-RadiancePlayer, GeyserPlayer"));
        Assert.Equal("NoSuch", InstanceSessionPoe2.UntriedUnknown("GeyserPlayer,-NoSuch"));
    }
}
