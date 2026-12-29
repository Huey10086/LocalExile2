using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The cell of a walk is the last one whose middle was reached (<see cref="DirectionWalk.CellAtMiddle"/>; recorded on the official server,
/// 28 Dec, 1.0.1).</summary>
public class CellAtMiddlePoe2Tests
{
    const double Speed = 10;

    [Theory]
    [InlineData(1, 0, 104, 100)]
    [InlineData(-1, 0, 96, 100)]
    [InlineData(0, 1, 100, 104)]
    [InlineData(0, -1, 100, 96)]
    public void The_cell_changes_when_the_next_middle_is_reached(int dx, int dy, int x, int y)
    {
        var walk = new DirectionWalk(100, 100, Speed);
        walk.Turn(dx, dy, 0);
        Assert.Equal((x - dx, y - dy), walk.Cell(0.39));    // 3.9 cells: nearer to the fourth, whose middle is not reached
        Assert.Equal((x, y), walk.Cell(0.4));
        Assert.Equal((x, y), walk.Cell(0.49));
    }

    [Fact]
    public void On_a_slanted_way_the_longer_axis_decides_and_the_other_is_rounded_there()
    {
        var walk = new DirectionWalk(100, 100, Speed);
        walk.Turn(4, 3, 0);                                 // 8 and 6 cells a second
        Assert.Equal((100, 100), walk.Cell(0.12));          // 0.96, 0.72
        Assert.Equal((101, 101), walk.Cell(0.13));          // the middle at 1, 0.75
        Assert.Equal((102, 102), walk.Cell(0.26));          // 2, 1.5
        Assert.Equal((103, 102), walk.Cell(0.38));          // 3, 2.25
    }

    [Fact]
    public void A_turn_keeps_the_exact_place_and_the_cell_until_the_next_middle()
    {
        var walk = new DirectionWalk(100, 100, Speed);
        walk.Turn(1, 0, 0);
        Assert.Equal((103, 100), walk.Turn(-1, 0, 0.38));   // at 3.8
        Assert.Equal(103.8 + 0.5, walk.Position(0.38).X, 6);
        Assert.Equal((103, 100), walk.Cell(0.5));           // at 2.6: back past the middle of 103
        Assert.Equal((102, 100), walk.Cell(0.57));          // at 1.9
    }

    [Fact]
    public void A_walk_from_standing_begins_in_the_middle_of_its_cell()
    {
        var walk = new DirectionWalk(100, 100, Speed);
        walk.Turn(1, 0, 0);
        Assert.Equal((103, 100), walk.Turn(0, 0, 0.38));
        walk.Turn(1, 0, 1);
        Assert.Equal(103.5, walk.Position(1).X, 6);
    }

    [Fact]
    public void A_waypoint_reached_aslant_is_the_cell()
    {
        IReadOnlyList<(int X, int Y)> way = [(110, 101)];
        var walk = new DirectionWalk(100, 100, Speed) { Steer = (_, _, _, _) => way, RepathEvery = 100 };
        walk.Turn(1, 0, 0);
        Assert.Equal((105, 101), walk.Cell(0.593));         // at 105.9, 100.6
        way = [(105, 100), (105, 90)];
        walk.Turn(1, 0, 0.593);
        var at = walk.Position(0.593);
        Assert.Equal((105, 100), walk.Cell(0.593 + Math.Sqrt(Math.Pow(at.X - 105.5, 2) + Math.Pow(at.Y - 100.5, 2)) / Speed));
    }

    [Fact]
    public void How_often_it_is_asked_does_not_change_the_cell()
    {
        var often = new DirectionWalk(100, 100, Speed);
        var once = new DirectionWalk(100, 100, Speed);
        often.Turn(5, 2, 0);
        once.Turn(5, 2, 0);
        for (int i = 1; i < 700; i++) often.Cell(i / 1000.0);
        Assert.Equal(once.Cell(0.7), often.Cell(0.7));
    }

    // The client's timer of 0.05 s runs out in every second frame of 33 ms; without a way it asks in every one.
    [Fact]
    public void Her_way_is_searched_in_the_clients_frames()
    {
        Assert.True(InstanceSessionPoe2.SearchInFrames);
        foreach (bool way in new[] { true, false })
        {
            var asked = new List<double>();
            var walk = new DirectionWalk(100, 100, Speed) { Steer = (_, _, _, t) => { asked.Add(Math.Round(t, 3)); return way ? [(100, 200)] : []; }, RepathEvery = 0.066, RepathWithoutWay = 0.033 };
            walk.Turn(0, 1, 1);
            for (double t = 1.01; t < 1.15; t += 0.01) walk.Cell(t);
            Assert.Equal(way ? [1, 1.066, 1.132] : [1, 1.033, 1.066, 1.099, 1.132], asked);
        }
    }
}
