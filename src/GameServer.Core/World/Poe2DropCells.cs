namespace GameServer.Core.World;

/// <summary>
/// Where the drops of one kill, chest or object lie: each on a cell of its own round the place, the first on the place itself
/// (poe2-items-crafting.md, "The cells of the drops"). The client draws an item, its loot filter's beam and the foot of its name's column
/// at the item's own cell, and moves none of them for others on the same cell: ten items on one had ten beams in one line. Names that
/// cover each other the client stacks; that is the game's own way (the user, from the official servers), and nothing here avoids it.
/// <para>On the official server the items of one source lie on ONE cell and its gold up to 4.5 cells round it (<see cref="Together"/>):
/// recorded there on 28 Dec, 1.0.1, in 41 of 47 sources with two or more items. So the client's one beam under a column of names is the
/// game's own look. The small scatter of <see cref="Find"/> is OUR CHOICE, from before that was recorded.</para>
/// Nothing here draws from a random generator: what drops, and every later roll, stays as it is.
/// </summary>
public static class Poe2DropCells
{
    /// <summary>The farthest a drop lies from the place (cells). Ours: well inside <see cref="Protocol.Instance.InstanceSessionPoe2.PickupReach"/>,
    /// so that everything is taken from the place itself.</summary>
    public const int Radius = 15;

    /// <summary>Drops lie more than so many cells apart, as long as there is room: a small scatter, ten of them within six cells (ours).</summary>
    public const int Apart = 2;

    /// <summary>Env <c>Game_POE2_DROP_ONE_CELL</c>, on unless "0": the drops lie as recorded (<see cref="Together"/>), else scattered (<see cref="Find"/>).</summary>
    public static bool OneCell { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DROP_ONE_CELL") != "0";

    /// <summary>The farthest gold lay from the items of its source (cells, recorded).</summary>
    public const double GoldRadius = 4.5;

    // How far 50 heaps of gold lay from the one cell of their source's items, the longer way first (recorded on the official server, 28 Dec, 1.0.1):
    // none at one cell, 11 on the items' own. What rule makes them so is not known.
    static readonly (int Long, int Short)[] GoldLies = [.. new (int Long, int Short, int Times)[]
        { (0, 0, 11), (2, 0, 1), (2, 1, 12), (2, 2, 2), (3, 0, 2), (3, 1, 3), (3, 2, 7), (3, 3, 11), (4, 2, 1) }
        .SelectMany(g => Enumerable.Repeat((g.Long, g.Short), g.Times))];

    /// <summary>The cells as the official server's: every item on the place itself, whatever lies there, and gold as far from it as recorded, on an
    /// open cell with a straight way to it, else on the place too (ours). Which heap lies where is ours: an order that looks like none.</summary>
    public static IReadOnlyList<(int X, int Y)> Together((int X, int Y) place, IReadOnlyList<bool> gold,
        Func<int, int, bool>? open = null, Func<(int X, int Y), (int X, int Y), bool>? clear = null)
    {
        return [.. gold.Select((g, i) => g ? Heap(i) : place)];

        (int X, int Y) Heap(int i)
        {
            uint mixed = Mixed(place.X + 31 * i, place.Y + 17 * i), turn = Mixed(place.Y + 13 * i, place.X + 7 * i);
            var (x, y) = GoldLies[(int)(mixed % (uint)GoldLies.Length)];
            // The eight ways round the place; the first that is open.
            for (uint k = 0; k < 8; k++)
            {
                uint t = turn + k;
                var (a, b) = (t & 1) != 0 ? (y, x) : (x, y);
                (int X, int Y) at = (place.X + ((t & 2) != 0 ? -a : a), place.Y + ((t & 4) != 0 ? -b : b));
                if (at == place || open?.Invoke(at.X, at.Y) != false && clear?.Invoke(place, at) != false) return at;
            }
            return place;
        }
    }

    static readonly (int X, int Y)[] Around = [.. from y in Enumerable.Range(-Radius, 2 * Radius + 1)
                                                  from x in Enumerable.Range(-Radius, 2 * Radius + 1)
                                                  where (x, y) != (0, 0) && x * x + y * y <= Radius * Radius
                                                  orderby (int)Math.Sqrt(x * x + y * y) / 2, Mixed(x, y)
                                                  select (x, y)];

    // A fixed order within a ring that looks like none.
    static uint Mixed(int x, int y)
    {
        uint h = (uint)(x * 73856093 ^ y * 19349663);
        h = (h ^ h >> 15) * 0x2c1b3c6d;
        return h ^ h >> 13;
    }

    /// <summary>The cells for <paramref name="count"/> drops at <paramref name="place"/>, in order, the place itself first. A cell is open
    /// (<paramref name="open"/>, null: all are), the straight way to it from the place is too (<paramref name="clear"/>), and nothing in
    /// <paramref name="taken"/> lies there. Near ones first, more than <see cref="Apart"/> cells from every other item; without such room
    /// any free one. Only when there is none at all do the rest lie on the place together.</summary>
    public static IReadOnlyList<(int X, int Y)> Find((int X, int Y) place, int count, IEnumerable<(int X, int Y)> taken,
        Func<int, int, bool>? open = null, Func<(int X, int Y), (int X, int Y), bool>? clear = null)
    {
        const int Matters = Radius + Apart;
        List<(int X, int Y)> lying = [.. taken.Where(t => Math.Abs(t.X - place.X) <= Matters && Math.Abs(t.Y - place.Y) <= Matters)];
        var cells = new List<(int X, int Y)>(count);
        List<(int X, int Y)>? round = null;
        // The room is asked once, and what is too near one drop stays so for the next: neither pass goes over the cells twice.
        bool apart = true;
        int from = 0;
        while (cells.Count < count)
        {
            if (cells.Count == 0 && !lying.Contains(place)) { Take(place); continue; }
            round ??= [.. Turned(place).Where(c => open?.Invoke(c.X, c.Y) != false && clear?.Invoke(place, c) != false)];
            while (from < round.Count && !Fits(round[from])) from++;
            if (from < round.Count) Take(round[from++]);
            else if (apart) (apart, from) = (false, 0);
            else cells.Add(place);
        }
        return cells;

        void Take((int X, int Y) cell) { cells.Add(cell); lying.Add(cell); }

        bool Fits((int X, int Y) c) => lying.TrueForAll(l =>
        {
            int dx = c.X - l.X, dy = c.Y - l.Y;
            return dx * dx + dy * dy > (apart ? Apart * Apart : 0);
        });
    }

    // The same order turned or mirrored by the place, so that two kills do not lie alike.
    static IEnumerable<(int X, int Y)> Turned((int X, int Y) place)
    {
        uint turn = Mixed(place.X, place.Y);
        foreach (var (a, b) in Around)
        {
            var (x, y) = (turn & 1) != 0 ? (b, a) : (a, b);
            yield return (place.X + ((turn & 2) != 0 ? -x : x), place.Y + ((turn & 4) != 0 ? -y : y));
        }
    }
}
