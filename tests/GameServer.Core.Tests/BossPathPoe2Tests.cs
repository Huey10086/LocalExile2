using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The way round an arena that the Vermin Lord keeps to (Poe2BossPath), here a square of 90 by 90 cells with a marker every 9.</summary>
public class BossPathPoe2Tests
{
    static (int X, int Y)[] Square() =>
    [
        .. Enumerable.Range(0, 10).Select(k => (k * 9, 0)), .. Enumerable.Range(0, 10).Select(k => (90, k * 9)),
        .. Enumerable.Range(0, 10).Select(k => (90 - k * 9, 90)), .. Enumerable.Range(0, 10).Select(k => (0, 90 - k * 9)),
    ];

    [Fact]
    public void A_heading_is_turned_along_the_side_he_stands_on()
    {
        var path = Poe2BossPath.Of(Square())!;
        Assert.Equal((1, 0), path.Along((45, 6), (0.7, 0.7)));
        Assert.Equal((-1, 0), path.Along((45, -6), (-0.69, 0.724)));     // the heading of the roll that left the arena
        Assert.Equal((0, 1), path.Along((92, 40), (0.7, 0.71)));
        // At a corner he may face along either side.
        Assert.Equal((1, 0), path.Along((90, 0), (0.9, 0.4)));
        Assert.Equal((0, 1), path.Along((90, 0), (0.4, 0.9)));
    }

    [Fact]
    public void He_goes_the_shorter_way_round()
    {
        var path = Poe2BossPath.Of(Square())!;
        Assert.Equal(1, path.Side((45, 0), (90, 45)));
        Assert.Equal(-1, path.Side((45, 0), (0, 45)));
        Assert.Equal(0, path.Side((45, 0), (45, 15)));
        Assert.Equal(10, path.Steps((45, 0), (0, 45)));
    }

    [Fact]
    public void Markers_that_do_not_close_are_no_way()
    {
        Assert.Null(Poe2BossPath.Of(Square()[..30]));
        Assert.Null(Poe2BossPath.Of(Array.Empty<Poe2Areas.PlacedObject>()));
    }
}
