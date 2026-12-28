using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Fortress and Ahn's Citadel on Shield Wall (InstanceSessionPoe2.WarriorWall.cs). The player stands at (200, 200) and raises it to the right,
/// its middle at (205, 200).</summary>
public class GemsKnownWallPoe2Tests
{
    static List<(int X, int Y)> Wall(string? support)
    {
        var s = Fight("ShieldWallPlayer", 20, 0, [Still(320, 320)], wear: [Base(5), Base(28)], support: support);
        Hits(s, 1, 4, 1, aim: (20, 0));
        return [.. s.ShieldWallSegments.Select(o => o.Cell)];
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Theory]
    [InlineData("Fortress I")]
    [InlineData("Fortress II")]
    public void Fortress_lays_twice_the_length_round_the_middle(string support)
    {
        if (!Ready) return;
        int length = SkillsEastWorldPoe2.Data("ShieldWallPlayer", 20, 0, "wall_maximum_length");
        var round = Wall(support);
        Assert.Equal(2 * (2 * length / InstanceSessionPoe2.ShieldWallStep), round.Count);
        Assert.All(round, c => Assert.Equal(2 * length / (2 * Math.PI), Far(c, (205, 200)), 1.0));
        Assert.Equal(round.Count, round.Distinct().Count());
    }

    [Fact]
    public void Ahns_Citadel_lays_it_along_the_aim()
    {
        if (!Ready) return;
        int length = SkillsEastWorldPoe2.Data("ShieldWallPlayer", 20, 0, "wall_maximum_length");
        var along = Wall("Ahn's Citadel");
        Assert.All(along, c => Assert.Equal(200, c.Y));
        Assert.Equal(205, along.Min(c => c.X));
        Assert.Equal(205 + length * 1.65, along.Max(c => c.X), 1.5);
        Assert.Equal(along.Count, along.Distinct().Count());
    }
}
