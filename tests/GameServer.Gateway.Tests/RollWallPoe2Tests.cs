using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Dodge rolls into the walls of a real area, against where the 1.0 client ended them. Needs the installed bundles
/// (LE2_STAGE as for <see cref="RealWorldPoe2Tests"/>).</summary>
[Collection("Private campaign")]
public sealed class RollWallPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // The lab's five rolls (2026-12-24): the server's from-cell, the aim beside it and the client's end cell.
    [LocalWorldTheory]
    [InlineData(466, 955, -18, 18, 454, 993)]
    [InlineData(464, 955, -17, 18, 457, 994)]
    [InlineData(466, 957, -17, 18, 456, 994)]
    public void A_roll_aslant_into_a_wall_slides_along_it_as_far_as_the_client_s(int x, int y, int aimX, int aimY, int endX, int endY)
    {
        var end = Roll(bundles.Generate("G1_13_1", 1), x, y, aimX, aimY);
        output.WriteLine($"{end}");
        Assert.True(Off(end, endX, endY) <= 2, $"{end}, the client {(endX, endY)}");
    }

    // Head on, the client's rule does not settle on one end: which way the roll turns along the wall hangs on the part of a cell
    // it starts at and on the frame rate (y 953 to 967 for the first one). The client started a cell or so from the server's
    // from-cell, so this only says that the client's end is one the rule gives from beside it.
    [LocalWorldTheory]
    [InlineData(466, 956, -26, -3, 454, 955)]
    [InlineData(466, 957, -26, 1, 456, 954)]
    public void A_roll_head_on_into_a_wall_can_end_where_the_client_s_does(int x, int y, int aimX, int aimY, int endX, int endY)
    {
        var level = bundles.Generate("G1_13_1", 1);
        var ends = (from dx in Enumerable.Range(-1, 3) from dy in Enumerable.Range(-1, 3) select Roll(level, x + dx, y + dy, aimX, aimY)).ToList();
        output.WriteLine(string.Join(' ', ends));
        Assert.Contains(ends, end => Off(end, endX, endY) <= 1);
    }

    static int Off((int X, int Y) at, int x, int y) => Math.Max(Math.Abs(at.X - x), Math.Abs(at.Y - y));

    static (int X, int Y) Roll(GameServer.Data.Terrain.Generation.Poe2Level level, int x, int y, int aimX, int aimY)
    {
        var area = Poe2Pathfinder.Area.FromGrid(level.Walk, level.Width, level.Height);
        var skills = Poe2StartingSkills.For(GameServer.Core.Accounts.Poe2Classes.Of(GameServer.Core.Accounts.CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: y, Life: 100, Skills: skills), walkable: (i, j) => area.Walk(i, j) > 0) { WalkArea = area };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Handle(Convert.FromHexString($"01A500000001030400FF00{aimX:X8}{aimY:X8}"), 0);
        return session.RollEnd!.Value;
    }
}
