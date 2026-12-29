using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class DirectionWalkContactTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(13)]
    [InlineData(22)]
    public void A_held_diagonal_slides_the_same_way_across_irregular_ticks(int corner)
    {
        (int X, int Y) Walk(int jitter)
        {
            var walk = new DirectionWalk(0, 0, walkable: (x, y) => (x, y) != (corner, corner));
            walk.Turn(127, 127, 0);
            for (int i = 1; i <= 30; i++)
            {
                double time = (33 * i + (i % 2 == 0 ? jitter : -jitter)) / 1000d;
                Assert.NotEqual((corner, corner), walk.Cell(time));
            }
            var end = walk.Cell(1);
            Assert.True(walk.Walking);
            return end;
        }
        Assert.Equal(Walk(0), Walk(2));
        Assert.Equal(Walk(0), Walk(10));
    }

    [Theory]
    [InlineData(-15, 13, -11, 9)]
    [InlineData(12, -13, 5, -6)]
    [InlineData(-30, 28, -6, 5)]
    public void A_click_that_slides_finishes_the_last_open_cell(int dx, int dy, int wallX, int wallY)
    {
        var walk = new DirectionWalk(0, 0, walkable: (x, y) => (x, y) != (wallX, wallY));
        walk.WalkTo(dx, dy, 0);
        for (int i = 1; i <= 60; i++)
        {
            Assert.NotEqual((wallX, wallY), walk.Cell(i * .033));
            var pos = walk.Position(i * .033);
            Assert.True(Math.Sqrt(Math.Pow(pos.X - .5, 2) + Math.Pow(pos.Y - .5, 2)) <= 37 * i * .033 + 1e-8);
        }
        Assert.Equal((dx, dy), walk.Cell(2));
        Assert.False(walk.Walking);
        Assert.True(walk.Moved > 0);
    }

    [Fact]
    public void Turning_away_from_contact_is_independent_of_the_last_partial_frame()
    {
        static (int X, int Y) Reverse(bool sample)
        {
            var walk = new DirectionWalk(0, 0, 1, (x, _) => x < 1);
            walk.Turn(1, 0, 0);
            if (sample) Assert.Equal((0, 0), walk.Cell(.4));
            Assert.Equal((0, 0), walk.Turn(-1, 0, 1));
            Assert.InRange(walk.Position(1).X, .99999, 1);
            return walk.Cell(1.8);
        }
        Assert.Equal((0, 0), Reverse(false));
        Assert.Equal(Reverse(false), Reverse(true));
    }

    [Fact]
    public void Closing_a_wall_mid_step_cannot_finish_a_cached_move_through_it()
    {
        bool blocked = false;
        var walk = new DirectionWalk(0, 0, 1, (x, _) => !blocked || x <= 0);
        walk.WalkTo(1, 0, 0);
        Assert.Equal((0, 0), walk.Cell(.4));
        blocked = true;
        Assert.Equal((0, 0), walk.Cell(1));
        Assert.False(walk.Walking);
        Assert.Equal((0, 0), walk.Cell(2));
        Assert.True(walk.Position(2).X < 1);
    }

    [Fact]
    public void Repeating_the_same_heading_at_another_magnitude_preserves_the_slide()
    {
        static (int X, int Y) Walk(bool alternate)
        {
            var walk = new DirectionWalk(0, 0, 37, (x, y) => (x, y) != (1, 1));
            for (int i = 0; i < 30; i++)
            {
                double t = i == 0 ? 0 : (33 * i + (i % 2 == 0 ? 2 : -2)) / 1000d;
                int d = alternate && i % 2 == 1 ? 3 : 1;
                walk.Turn(d, d, t);
            }
            return walk.Cell(1);
        }
        Assert.Equal(Walk(false), Walk(true));
    }

    [Fact]
    public void An_early_sample_cannot_stop_a_click_before_it_reaches_a_door()
    {
        bool open = false;
        var walk = new DirectionWalk(0, 0, 1, (x, _) => x < 1 || open);
        walk.WalkTo(2, 0, 0);
        foreach (double t in new[] { .25, .26, .4 })
        {
            Assert.Equal((0, 0), walk.Cell(t));
            Assert.True(walk.Walking);
        }
        open = true;
        Assert.Equal((2, 0), walk.Cell(2));
        Assert.False(walk.Walking);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shove_during_a_partial_step_continues_from_the_new_cell(bool click)
    {
        var walk = new DirectionWalk(0, 0, 1, (_, _) => true);
        if (click) walk.WalkTo(10, 0, 0);
        else walk.Turn(1, 0, 0);
        walk.Shift(4, 1, 0.1);
        Assert.Equal((4, 1), walk.Cell(0.25));
        Assert.Equal(click ? (10, 0) : (12, 1), walk.Cell(8.1));
        Assert.Equal(!click, walk.Walking);
    }

    [Fact]
    public void A_position_correction_keeps_the_original_goal_without_overshooting()
    {
        var walk = new DirectionWalk(0, 0, 1, (_, _) => true);
        walk.WalkTo(10, 0, 0);
        walk.SetCell(1, 0, .4);
        Assert.Equal((10, 0), walk.Cell(9.9));
        Assert.False(walk.Walking);
        Assert.Equal((10, 0), walk.Cell(10.2));
        Assert.Equal(10.5, walk.Position(10.2).X, 8);
    }

    [Theory]
    [InlineData(1, 0)]      // the last middle reached (DirectionWalk.CellAtMiddle), not the cell whose edge it stands on
    [InlineData(-1, 0)]
    public void Partial_steps_on_a_cell_boundary_use_the_same_cell(int direction, int end)
    {
        var walk = new DirectionWalk(0, 0, 1, (_, _) => true);
        walk.Turn(direction, 0, 0);
        for (int i = 1; i <= 33; i++) walk.Cell(.5 * i / 33);
        Assert.Equal((end, 0), walk.Cell(.5));
        Assert.Equal(.5 + direction * .5, walk.Position(.5).X, 10);
    }

    [Fact]
    public void Replacing_a_partial_step_does_not_resume_it_after_relocation_or_turn()
    {
        var walk = new DirectionWalk(0, 0, 1, (_, _) => true);
        walk.Turn(1, 0, 0);
        Assert.Equal((0, 0), walk.Cell(.4));
        walk.Turn(-1, 0, .4);
        Assert.Equal(-0.1, walk.Position(1.4).X, 6);
        Assert.Equal((0, 0), walk.Cell(1.4));       // back past its own middle; the next one is not reached (DirectionWalk.CellAtMiddle)
        walk.SetCell(20, 20, 1.4);
        Assert.Equal(19.8, walk.Position(2.1).X, 6);
        Assert.Equal((20, 20), walk.Cell(2.1));
        walk.Place(0, 0, 2.1);
        walk.WalkTo(0, 5, 2.1);
        Assert.Equal((0, 5), walk.Cell(10));
    }
}
