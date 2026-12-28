using System.Globalization;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Walks with a held direction as the running 1.0 client recorded them (its own cells, directions and path searches; the
/// lab's observer), walked by the server's estimate. The recording and the area's walk map are game data and not in the repository:
/// LE2_HELD_MAP (cells), LE2_HELD_WIDTH, LE2_HELD_FILM (rows), LE2_HELD_SPEED (for a walk that names none) name them, LE2_HELD_OUT a report; without them nothing is checked.</summary>
public class HeldDirectionFilmPoe2Tests
{
    // Her speed in the film, from her own cells on open ground.
    static double Speed => double.Parse(Env("LE2_HELD_SPEED") ?? "36.7", CultureInfo.InvariantCulture);
    sealed record Row(string Kind, double At, (int X, int Y) Cell, (int X, int Y) Dir, List<(uint Id, Poe2Pathfinder.Body Body, bool Sure)> Bodies, bool Found, int Waypoints);

    static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    [Fact]
    public void The_estimate_stays_within_three_cells_of_the_client()
    {
        if (Env("LE2_HELD_MAP") is not { } map || Env("LE2_HELD_FILM") is not { } film) return;
        int width = int.Parse(Env("LE2_HELD_WIDTH") ?? "2001", CultureInfo.InvariantCulture);
        byte[] cells = File.ReadAllBytes(map);
        var area = Poe2Pathfinder.Area.FromGrid(cells, width, cells.Length / width, largestBody: 6);
        bool Open(int x, int y) => area.Walk(x, y) > 0;
        var walks = new List<(string Name, double Speed, List<Row> Rows)>();
        foreach (var f in File.ReadLines(film).Select(l => l.Split('\t')))
        {
            if (f[0] == "walk") { walks.Add(($"{f[2]} {f[3]}", f.Length > 4 ? double.Parse(f[4], CultureInfo.InvariantCulture) : Speed, [])); continue; }
            int N(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
            var bodies = f[6].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(b => b.Split(':').Select(uint.Parse).ToArray())
                .Select(b => (b[0], new Poe2Pathfinder.Body((int)b[1], (int)b[2], (int)b[3]), b[4] == 1)).ToList();
            walks[^1].Rows.Add(new(f[0], long.Parse(f[1], CultureInfo.InvariantCulture) / 1000.0, (N(2), N(3)), (N(4), N(5)), bodies,
                f.Length > 7 && f[7] == "1", f.Length > 8 ? N(8) : -1));
        }
        var report = new List<string>();
        // Her step into a cell that a recorded body refuses shows that the monster stood elsewhere: from then on its place counts for
        // nothing as long as the record keeps it.
        foreach (var (name, _, rows) in walks)
        {
            var gone = new Dictionary<uint, Poe2Pathfinder.Body>();
            List<(uint Id, Poe2Pathfinder.Body Body, bool Sure)> before = [];
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                foreach (var b in r.Bodies.Where(b => b.Id < 0x80000000 && Poe2Bodies.Blocks(r.Cell, 4, b.Body)))
                    if (i > 0 && !Poe2Bodies.Blocks(rows[i - 1].Cell, 4, b.Body) && before.Any(x => x.Id == b.Id && x.Body == b.Body)
                        && (!gone.TryGetValue(b.Id, out var known) || known != b.Body))
                    {
                        gone[b.Id] = b.Body;
                        report.Add($"gone\t{name}\t{r.At:F3}\t{b.Id}\t{b.Body}\tshe at {r.Cell}");
                    }
                before = [.. r.Bodies];
                r.Bodies.RemoveAll(b => gone.TryGetValue(b.Id, out var place) && place == b.Body);
            }
        }
        // 1. Each search of hers against ours from the same cell: the number of waypoints and the search's own result (true too for an end
        // in a monster's body, as long as no wall is on the straight line).
        // `sure`: only those near which every monster's place is known (a monster is recorded only when it acts).
        foreach (bool sure in new[] { false, true })
        {
            int same = 0, inside = 0, all = 0;
            foreach (var (name, _, rows) in walks)
                foreach (var r in rows.Where(r => r.Kind == "path" && r.Dir != (0, 0)))
                {
                    var near = r.Bodies.Where(b => b.Id < 0x80000000).ToList();
                    if (sure && near.Any(b => !b.Sure && Math.Abs(b.Body.X - r.Cell.X) < 32 && Math.Abs(b.Body.Y - r.Cell.Y) < 32)) continue;
                    var bodies = near.Select(b => b.Body).ToList();
                    var goal = Poe2HeldWay.Goal(r.Cell, Unit(r.Dir));
                    var ours = Poe2HeldWay.Path(area, null, r.Cell, goal, bodies);
                    int count = ours.Waypoints.Count < 2 ? 0 : ours.Waypoints.Count;
                    all++;
                    if (ours.Found == r.Found && count == (r.Waypoints < 2 ? 0 : r.Waypoints)) { same++; continue; }
                    // She walks somewhere inside her cell, which no record tells: whether a place in it gives her answer.
                    if (Enumerable.Range(0, 81).Any(k => Poe2HeldWay.Path(area, null, r.Cell, goal, bodies,
                        (r.Cell.X + (k % 9 - 4) / 9.0, r.Cell.Y + (k / 9 - 4) / 9.0)) is var p && p.Found == r.Found && Math.Max(p.Waypoints.Count, 1) == Math.Max(r.Waypoints, 1))) { inside++; continue; }
                    report.Add($"search\t{sure}\t{name}\t{r.At:F3}\t{r.Cell}\t{r.Dir}\tgoal {goal}\tclient {r.Found} {r.Waypoints}\tours {ours.Found} {ours.Waypoints.Count} {string.Join(" ", ours.Waypoints.Take(4))}\t"
                        + string.Join(" ", bodies.Where(b => Math.Abs(b.X - r.Cell.X) < 25 && Math.Abs(b.Y - r.Cell.Y) < 25)));
                }
            report.Add($"searches\t{(sure ? "monsters known" : "all")}\t{same} of {all} alike, {inside} more from a place inside her cell");
        }
        // Where a monster's body changes the search: hers beside ours with it and without it. And each stretch between two searches alone.
        foreach (var (name, speed, rows) in walks)
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.Kind != "path" || r.Dir == (0, 0)) continue;
                var near = r.Bodies.Where(b => b.Id < 0x80000000).ToList();
                var goal = Poe2HeldWay.Goal(r.Cell, Unit(r.Dir));
                var with = Poe2HeldWay.Path(area, null, r.Cell, goal, near.Select(b => b.Body).ToList());
                var without = Poe2HeldWay.Path(area, null, r.Cell, goal, []);
                string Say(Poe2Pathfinder.Result p) => $"{p.Found} {p.Waypoints.Count} {string.Join(" ", p.Waypoints)}";
                if (Say(with) != Say(without))
                    report.Add($"body\t{name}\t{r.At:F3}\t{r.Cell}\t{r.Dir}\tgoal {goal}\tclient {r.Found} {r.Waypoints}\twith {Say(with)}\twithout {Say(without)}\t"
                        + string.Join(" ", near.Where(b => Math.Abs(b.Body.X - r.Cell.X) < 25 && Math.Abs(b.Body.Y - r.Cell.Y) < 25).Select(b => $"{b.Id}:{b.Body.X},{b.Body.Y},{b.Body.Size},{b.Sure}")));
                int n = i + 1;
                while (n < rows.Count && rows[n].At - r.At < 0.02) n++;
                if (n >= rows.Count || rows[n].At - r.At > 0.15 || rows.Skip(i).Take(n - i + 1).Any(x => x.Dir != r.Dir)) continue;
                var one = new DirectionWalk(r.Cell.X, r.Cell.Y, speed, Open)
                    { RepathEvery = 1, Steer = (from, within, way, t) => Poe2HeldWay.From(area, null, from, way, near.Select(b => b.Body).ToList(), within) };
                one.Cell(r.At);
                one.Turn(r.Dir.X, r.Dir.Y, r.At);
                var at = one.Cell(rows[n].At);
                report.Add($"step\t{name}\t{r.At:F3}\t{r.Cell}\t{r.Dir}\tafter {rows[n].At - r.At:F3}\tclient {rows[n].Cell}\tours {at}\t{Math.Max(Math.Abs(at.X - rows[n].Cell.X), Math.Abs(at.Y - rows[n].Cell.Y))}");
            }
        // What one search of the held direction costs, over all of hers (the server asks 20 times a second and player).
        var took = new List<double>();
        for (int round = 0; round < 5; round++)
            foreach (var r in walks.SelectMany(w => w.Rows).Where(r => r.Kind == "path" && r.Dir != (0, 0)))
            {
                var bodies = r.Bodies.Where(b => b.Id < 0x80000000).Select(b => b.Body).ToList();
                long since = System.Diagnostics.Stopwatch.GetTimestamp();
                Poe2HeldWay.From(area, null, r.Cell, Unit(r.Dir), bodies);
                if (round > 0) took.Add(System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds);
            }
        took.Sort();
        if (took.Count > 0) report.Add($"cost\tmedian {took[took.Count / 2]:F4} ms\t95 % {took[took.Count * 95 / 100]:F4}\t99 % {took[took.Count * 99 / 100]:F4}\tmost {took[^1]:F3}\tmean {took.Average():F4}");
        // 2. The walks: she and the estimate start together, and every turn of hers brings it back to her cell, as the server does.
        double worst = 0;
        foreach (string rule in new[] { "old", "hers", "frames", "new" })
            foreach (var (name, speed, rows) in walks)
            {
                int at = 0;
                List<Poe2Pathfinder.Body> Bodies(double t)
                {
                    while (at + 1 < rows.Count && rows[at + 1].At <= t) at++;
                    return [.. rows[at].Bodies.Where(b => b.Id < 0x80000000).Select(b => b.Body)];
                }
                IReadOnlyList<(int X, int Y)>? Old((int X, int Y) from, (double X, double Y)? within, (double X, double Y) way, double t)
                {
                    var bodies = Bodies(t).Where(b => !Poe2Bodies.Blocks(from, 4, b)).ToList();
                    var goal = Poe2HeldWay.Goal(from, way);
                    if (bodies.Count == 0 || Poe2Projectiles.LineCells(from, goal).All(c => !bodies.Any(b => Poe2Bodies.Blocks(c, 4, b)))) return null;
                    var path = Poe2HeldWay.Path(area, null, from, goal, bodies).Waypoints;
                    return path.Count > 1 ? [.. path.Skip(1)] : [];
                }
                var walk = new DirectionWalk(rows[0].Cell.X, rows[0].Cell.Y, speed, Open)
                    { RepathEvery = rule == "hers" ? 1 : rule == "frames" ? 2 / 30.0 : DirectionWalk.RepathSeconds, Steer = rule == "old" ? Old : (from, within, way, t) => Poe2HeldWay.From(area, null, from, way, Bodies(t), within) };
                walk.Cell(rows[0].At);
                double most = 0, far = 0, last = rows[0].At; string where = ""; bool wasFar = false;
                foreach (var r in rows)
                {
                    var here = walk.Cell(r.At);
                    double gap = Math.Sqrt(Math.Pow(here.X - r.Cell.X, 2) + Math.Pow(here.Y - r.Cell.Y, 2));
                    if (wasFar) far += r.At - last;
                    (wasFar, last) = (gap > 10, r.At);
                    report.Add($"trace\t{rule}\t{name}\t{r.At:F3}\t{r.Kind}\t{r.Dir}\tclient {r.Cell}\tserver {here}\t{gap:F1}\t{(Poe2HeldWay.From(area, null, here, walk.Direction, Bodies(r.At)) is { } ahead ? string.Join(" ", ahead.Take(3)) : "")}");
                    if (gap > most) (most, where) = (gap, $"{r.At:F3} client {r.Cell} {r.Dir} server {here}");
                    // "hers": the estimate searches in the frames she searched in, and no more.
                    if (rule == "hers" && r.Kind == "path" && r.Dir != (0, 0)) walk.Turn(r.Dir.X, r.Dir.Y, r.At);
                    if (r.Kind != "dir") continue;
                    walk.SetCell(r.Cell.X, r.Cell.Y, r.At);
                    walk.Turn(r.Dir.X, r.Dir.Y, r.At);
                }
                report.Add($"walk\t{rule}\t{name}\t{most:F1}\t{far:F2} s over 10\t{where}");
                if (rule == "new") worst = Math.Max(worst, most);
            }
        if (Env("LE2_HELD_OUT") is { } file) File.WriteAllLines(file, report);
        Assert.True(worst <= 3, string.Join("\n", report.Where(l => l.StartsWith("walk\tnew", StringComparison.Ordinal))));
    }

    static (double X, double Y) Unit((int X, int Y) d)
    {
        double l = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        return (d.X / l, d.Y / l);
    }
}
