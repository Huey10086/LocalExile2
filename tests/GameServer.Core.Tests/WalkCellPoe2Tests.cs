using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The cell of an object that walks is the last whose middle it has reached (Poe2WalkCell), in the reading, the bodies' and the next search alike.</summary>
[Collection(SharedState.Name)]
public class WalkCellPoe2Tests : SharedState
{
    static MonsterWalk Walks((int X, int Y) to, List<(int X, int Y)> from, double speed = 30)
    {
        var walk = new MonsterWalk(100, 100, speed) { ByOrder = true };
        walk.Follow((_, _, cell) => { from.Add(cell); return [cell, to]; }, 0);
        return walk;
    }

    // Six beats at 30 cells a second are 5.94 cells: the recorded order names the fifth.
    [Fact]
    public void It_has_a_cell_once_it_has_reached_its_middle()
    {
        Poe2WalkCell.Enabled = true;
        var walk = Walks((140, 100), []);
        Assert.Equal((105, 100), walk.Cell(0.198));
        Assert.Equal((105, 100), walk.KnownCell(0.198));
        Assert.Equal((106, 100), walk.Cell(0.2001));
        Assert.Equal(105.94, walk.Position(0.198).X, 6);
        Poe2WalkCell.Enabled = false;
        Assert.Equal((106, 100), Walks((140, 100), []).Cell(0.198));
    }

    // Over a whole walk it is half a cell behind on average, at any speed: a way, not a time.
    [Theory]
    [InlineData(12)]
    [InlineData(30)]
    [InlineData(57)]
    public void It_is_half_a_cell_behind_at_every_speed(double speed)
    {
        Poe2WalkCell.Enabled = true;
        var walk = Walks((100, 400), [], speed);
        Assert.InRange(Enumerable.Range(1, 2000).Average(k => walk.Position(k / 1000.0).Y - walk.Cell(k / 1000.0).Y), 0.45, 0.55);
    }

    // On a slanted way the longer axis decides and the other is rounded onto the line.
    [Fact]
    public void The_longer_axis_decides()
    {
        Poe2WalkCell.Enabled = true;
        Assert.Equal((100, 100), Poe2WalkCell.Reached((100, 100), (110, 105), 100.99, 100.495));
        Assert.Equal(Poe2Projectiles.LineCells((100, 100), (110, 105))[2], Poe2WalkCell.Reached((100, 100), (110, 105), 103, 101.5));
        Assert.Equal((97, 103), Poe2WalkCell.Reached((100, 100), (90, 110), 96.5, 103.5));
        Assert.Equal((110, 105), Poe2WalkCell.Reached((100, 100), (110, 105), 110, 105));
    }

    // The next search starts from that cell, and the walk goes on from the place itself.
    [Fact]
    public void The_next_search_starts_there_and_nothing_is_set_back()
    {
        Poe2WalkCell.Enabled = true;
        List<(int X, int Y)> from = [];
        var walk = Walks((140, 100), from);
        double before = walk.Position(0.198).X;
        walk.Follow((_, _, cell) => { from.Add(cell); return [cell, (cell.X, 140)]; }, 0.198);
        Assert.Equal([(100, 100), (105, 100)], from);
        Assert.Equal(before, walk.Position(0.198).X, 6);
        Assert.Equal((105, 100), walk.Cell(0.198));
    }

    // One that finds no way stands where it is, on the cell it had.
    [Fact]
    public void Without_a_way_it_keeps_its_cell()
    {
        Poe2WalkCell.Enabled = true;
        var walk = Walks((140, 100), []);
        walk.Follow((_, _, _) => [], 0.198);
        Assert.Equal((105, 100), walk.Cell(0.21));
    }

    // One rule for her and the monsters: on a straight piece her walk names the cell Poe2WalkCell does.
    [Fact]
    public void Her_walk_and_the_monsters_name_the_same_cells()
    {
        Poe2WalkCell.Enabled = true;
        int beside = 0, asked = 0;
        foreach (var (dx, dy) in new[] { (60, 0), (0, -60), (60, 60), (-60, 60), (60, 25), (-25, 60), (-60, -7), (13, -60) })
        {
            var walk = new DirectionWalk(200, 200, 37.5);
            walk.Turn(dx, dy, 0);
            double length = Math.Sqrt(dx * dx + dy * dy);
            for (double t = 0.033; t * 37.5 < length; t += 0.033)
            {
                var hers = walk.Cell(t);
                var theirs = Poe2WalkCell.Reached((200, 200), (200 + dx, 200 + dy), 200 + dx / length * 37.5 * t, 200 + dy / length * 37.5 * t);
                bool across = Math.Abs(dy) > Math.Abs(dx);
                Assert.Equal(across ? theirs.Y : theirs.X, across ? hers.Y : hers.X);
                int side = Math.Abs(across ? theirs.X - hers.X : theirs.Y - hers.Y);
                Assert.InRange(side, 0, 1);        // the line stepper rounds a half the other way
                asked++;
                beside += side;
            }
        }
        Assert.InRange(beside, 0, asked / 20);
    }
}
