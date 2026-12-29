using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A stop as the official server takes it (<see cref="DirectionWalk.StopOnTheBeat"/>; recorded there, 28 Dec, 1.0.1).</summary>
public class StopBeatPoe2Tests
{
    const double Beat = 0.033, Speed = 37;

    static DirectionWalk Walking(Func<int, int, bool>? walkable = null)
    {
        var walk = new DirectionWalk(100, 100, Speed, walkable);
        walk.Turn(180, 0, 0);
        return walk;
    }

    [Fact]
    public void A_stop_names_the_cell_reached_and_goes_on_for_one_beat()
    {
        var walk = Walking();
        var at = walk.Position(1);
        Assert.Equal((137, 100), walk.StopOnTheBeat(1, Beat));
        Assert.Equal(at.X + Speed * Beat / 2, walk.Position(1 + Beat / 2).X, 6);
        Assert.Equal(at.X + Speed * Beat, walk.Position(2).X, 6);
        Assert.False(walk.Walking);
        Assert.Equal(100.5, walk.Position(2).Y, 6);
    }

    [Fact]
    public void What_holds_the_walk_or_stands_in_the_way_ends_the_last_beat()
    {
        var held = Walking();
        held.StopOnTheBeat(1, Beat);
        held.PauseUntil(1.5);
        Assert.Equal(137.5, held.Position(3).X, 6);

        var wall = Walking((x, _) => x < 138);
        wall.StopOnTheBeat(1, Beat);
        Assert.Equal(137, wall.Cell(3).X);
        Assert.False(wall.Walking);

        // A key pressed again within it walks on at once.
        var again = Walking();
        again.StopOnTheBeat(1, Beat);
        again.Turn(180, 0, 1 + Beat / 2);
        Assert.Equal(100.5 + 2 * Speed, again.Position(2).X, 6);
    }
}
