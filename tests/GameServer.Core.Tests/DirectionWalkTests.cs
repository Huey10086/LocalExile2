using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The server's estimate of a PoE2 direction walk (PORTING-POE2.md, wave 13).</summary>
public class DirectionWalkTests
{
    [Fact]
    public void Standing_walker_stays_in_its_cell()
    {
        var walk = new DirectionWalk(200, 200);

        Assert.Equal((200, 200), walk.Cell(5));
        Assert.False(walk.Walking);
    }

    [Fact]
    public void Walks_along_an_axis_at_its_speed()
    {
        var walk = new DirectionWalk(200, 200, speed: 37);

        Assert.Equal((200, 200), walk.Turn(180, 0, now: 1));
        // Live 2026-11-03: about 3.7 cells per 100 ms along an axis, from the centre of the cell; the fourth's middle is not reached
        // (official server, 28 Dec, 1.0.1: DirectionWalk.CellAtMiddle).
        Assert.Equal((203, 200), walk.Cell(1.1));
        Assert.Equal((237, 200), walk.Cell(2));
    }

    [Fact]
    public void A_slowdown_scales_the_speed_from_then_on_and_leaves_it_as_it_is()
    {
        var walk = new DirectionWalk(0, 0, speed: 10);
        walk.Turn(1, 0, 0);
        walk.SetSlowdown(0.5, 2);
        Assert.Equal((25, 0), walk.Cell(3));
        walk.SetSpeed(20, 3);                       // a sprint or a slow meanwhile
        Assert.Equal((35, 0), walk.Cell(4));
        walk.SetSlowdown(0, 4);
        Assert.Equal((55, 0), walk.Cell(5));
        Assert.Equal(20, walk.Speed);
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.SetSlowdown(1, 5));
    }

    [Fact]
    public void Only_the_direction_counts_not_its_length()
    {
        var shortVector = new DirectionWalk(0, 0, speed: 10);
        var longVector = new DirectionWalk(0, 0, speed: 10);

        shortVector.Turn(1, 1, 0);
        longVector.Turn(127, 127, 0);

        Assert.Equal(shortVector.Cell(2), longVector.Cell(2));
        Assert.Equal((14, 14), longVector.Cell(2));   // 20 cells along the diagonal
    }

    [Fact]
    public void Turning_reports_where_the_previous_direction_led_and_stop_holds_it()
    {
        var walk = new DirectionWalk(100, 100, speed: 10);

        walk.Turn(0, -180, 0);
        Assert.Equal((100, 90), walk.Turn(0, 0, 1));
        Assert.False(walk.Walking);
        Assert.Equal((100, 90), walk.Cell(10));
    }

    [Fact]
    public void Place_puts_it_in_a_cell_standing()
    {
        var walk = new DirectionWalk(0, 0, speed: 10);
        walk.Turn(1, 0, 0);

        walk.Place(50, -7, 1);

        Assert.Equal((50, -7), walk.Cell(3));
    }

    [Fact]
    public void A_clock_going_back_does_not_move_it_backwards()
    {
        var walk = new DirectionWalk(0, 0, speed: 10);
        walk.Turn(1, 0, 2);

        Assert.Equal((10, 0), walk.Cell(3));
        Assert.Equal((10, 0), walk.Cell(1));
    }

    // Open ground for x < 10, a wall from x = 10 on.
    static bool WestOfWall(int x, int y) => x < 10;

    [Fact]
    public void A_wall_stops_a_walk_into_it()
    {
        var walk = new DirectionWalk(5, 5, speed: 10, walkable: WestOfWall);

        walk.Turn(180, 0, 0);

        Assert.Equal((9, 5), walk.Cell(3));
    }

    [Fact]
    public void A_diagonal_walk_slides_along_a_wall_at_full_speed()
    {
        var walk = new DirectionWalk(5, 5, speed: 10, walkable: WestOfWall);

        walk.Turn(127, -127, 0);

        // About 6.3 cells along the diagonal to reach the wall (x 5.5 → 9.8, y 5.5 → 1.2), then the rest of the 20
        // cells along y: y ≈ 1.2 − 13.7.
        var (x, y) = walk.Cell(2);
        Assert.Equal(9, x);
        Assert.Equal(-13, y);
    }

    [Fact]
    public void A_diagonal_walk_does_not_slip_between_two_blocked_cells()
    {
        // A checkerboard corner: (5, 5) and (6, 6) open, (6, 5) and (5, 6) blocked, everything else open.
        var walk = new DirectionWalk(5, 5, speed: 10,
            walkable: (x, y) => (x, y) is not ((6, 5) or (5, 6)));

        walk.Turn(127, 127, 0);

        Assert.Equal((5, 5), walk.Cell(1));
    }

    [Fact]
    public void A_walk_away_from_the_wall_is_free()
    {
        var walk = new DirectionWalk(9, 5, speed: 10, walkable: WestOfWall);

        walk.Turn(-180, 0, 0);

        Assert.Equal((-1, 5), walk.Cell(1));
    }

    [Fact]
    public void A_walker_off_the_walkable_ground_walks_freely_until_it_is_back()
    {
        var walk = new DirectionWalk(20, 5, speed: 10, walkable: WestOfWall);

        walk.Turn(-180, 0, 0);
        Assert.Equal((5, 5), walk.Cell(1.5));

        walk.Turn(180, 0, 1.5);
        Assert.Equal((9, 5), walk.Cell(3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Speed_must_be_positive_and_finite(double speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DirectionWalk(0, 0, speed));
    }

    // The session's own walk, 10 cells a second to the east, paused from 1 s to 21 s: it goes by the game's clock.
    static InstanceSessionPoe2 PausedOnItsWay(Poe2ActionPace? pace, int atPause)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 100, GridY: 100, Life: 100), walkSpeed: 10);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Walk.Pace = pace;
        s.Walk.Turn(180, 0, 0);
        Assert.Equal((atPause, 100), s.Walk.Cell(1));
        PauseTimersPoe2Tests.Pause(s, 1, 21);
        Assert.Equal((atPause, 100), s.Walk.Cell(s.GameTime(21)));
        return s;
    }

    [Fact]
    public void A_walk_goes_on_after_a_pause_from_where_it_was()
    {
        var s = PausedOnItsWay(null, 110);
        Assert.Equal((120, 100), s.Walk.Cell(s.GameTime(22)));
    }

    // Half its speed during an action of 2 s, a pause of 20 s in the middle of it.
    [Fact]
    public void A_walk_keeps_its_pace_for_the_rest_of_the_action_after_a_pause()
    {
        var s = PausedOnItsWay(Poe2ActionPace.Action(null, 0, 0.5, 2, -50, 0, 0), 105);
        Assert.Equal((110, 100), s.Walk.Cell(s.GameTime(22)));
        Assert.Equal((120, 100), s.Walk.Cell(s.GameTime(23)));
    }

    [Fact]
    public void A_slide_ends_with_the_wall_whatever_the_updates()
    {
        // A wall at x 10 down to y 14; from (5, 5) down right.
        static bool Open(int x, int y) => x != 10 || y > 14;
        DirectionWalk Walk() { var w = new DirectionWalk(5, 5, speed: 10, walkable: Open); w.Turn(127, 127, 0); return w; }
        var cells = new List<(int X, int Y)>();
        var fine = Walk();
        for (int i = 1; i <= 300; i++) { var c = fine.Cell(i / 100.0); if (cells.Count == 0 || cells[^1] != c) cells.Add(c); }
        Assert.All(cells, c => Assert.True(Open(c.X, c.Y)));
        Assert.All(cells.Zip(cells.Skip(1)), p => Assert.True(Math.Abs(p.First.X - p.Second.X) <= 1 && Math.Abs(p.First.Y - p.Second.Y) <= 1));
        Assert.Contains(cells, c => c is { X: 9, Y: 13 });
        var past = cells.Where(c => c.Y >= 17).ToList();
        Assert.True(past.Count > 5 && past.All(c => Math.Abs(c.X - past[0].X - (c.Y - past[0].Y)) <= 1), string.Join(' ', cells));   // diagonal again
        var (x, y) = Walk().Cell(3);
        Assert.InRange(Math.Abs(x - cells[^1].X) + Math.Abs(y - cells[^1].Y), 0, 1);
        var split = Walk();
        double corner = 0;
        while (fine.Cell(3) is var _ && split.Cell(corner).Y < 14) corner += 0.01;
        Assert.InRange(Math.Abs(split.Cell(3).X - x) + Math.Abs(split.Cell(3).Y - y), 0, 1);
    }

    [Fact]
    public void The_first_open_strip_brings_the_walls_back()
    {
        // Off the ground up to x 9, open from 10 to 20, a wall from 21 to 30, open again.
        static bool Open(int x, int y) => x is >= 10 and <= 20 or > 30;
        foreach (double[] ticks in new double[][] { [5], [0.45, 0.55, 5], [.. Enumerable.Range(1, 100).Select(i => i / 20.0)] })
        {
            var walk = new DirectionWalk(5, 5, speed: 10, walkable: Open);
            walk.Turn(127, 0, 0);
            foreach (double t in ticks) walk.Cell(t);
            Assert.Equal((20, 5), walk.Cell(5));
        }
    }
}
