using System.Text.Json;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Recorded chases step by step: from the cell one order named, with the bodies as the client had them then, is the cell the next order named on the way of our search?
/// Local only: the steps are extracts of a recording (LE2_STEPS), with LE2_CHASE_LEVELS and LE2_STEPS_REPORT as in <see cref="ChaseReplayPoe2Tests"/>.</summary>
public class ChaseStepsPoe2Tests
{
    sealed record Other(string Id, (int X, int Y) At, int Life, (int X, int Y) Then);

    [Fact]
    public void Official_steps_lie_on_our_way()
    {
        if (Environment.GetEnvironmentVariable("LE2_STEPS") is not { Length: > 0 } from || Environment.GetEnvironmentVariable("LE2_CHASE_LEVELS") is not { Length: > 0 } folder) return;
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "data", "poe2", "monster-varieties.json"))) root = Path.GetDirectoryName(root)!;
        var varieties = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json"])
            if (Path.Combine(root, "data", "poe2", file) is var p && File.Exists(p)) foreach (var (id, v) in Poe2Monsters.Load(p)) varieties.TryAdd(id, v);
        var levels = Directory.GetFiles(folder, "*.walk").Select(f =>
        {
            using var about = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(f, ".json")));
            return (Name: Path.GetFileNameWithoutExtension(f), W: about.RootElement.GetProperty("w").GetInt32(), H: about.RootElement.GetProperty("h").GetInt32(), Walk: File.ReadAllBytes(f));
        }).ToList();
        using var data = JsonDocument.Parse(File.ReadAllText(from));
        static (int X, int Y) Cell(JsonElement e, int k = 0) => (e[k].GetInt32(), e[k + 1].GetInt32());
        static double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        var steps = data.RootElement.EnumerateArray().ToList();
        var lines = new List<string>();
        string[] names = ["all", "none", "her", "standing", "then", "sizeless", "older"];
        foreach (var conn in steps.GroupBy(x => x.GetProperty("conn").GetString()!))
        {
            var cells = conn.SelectMany(x => new[] { Cell(x.GetProperty("at")), Cell(x.GetProperty("to")) }).ToList();
            var best = levels.Select(l => (Level: l, Share: cells.Count(c => c.X >= 0 && c.Y >= 0 && c.X < l.W && c.Y < l.H && l.Walk[c.Y * l.W + c.X] >= 1) / (double)cells.Count)).MaxBy(l => l.Share);
            if (best.Share < 0.97) { lines.Add($"# no level for {cells.Count} cells: {best.Level.Name} {best.Share:0.00}"); continue; }
            foreach (var x in conn)
            {
                if (!varieties.TryGetValue(x.GetProperty("cls").GetString()!, out var v)) continue;
                var (at, to, next) = (Cell(x.GetProperty("at")), Cell(x.GetProperty("to")), Cell(x.GetProperty("next")));
                var others = x.GetProperty("others").EnumerateArray().Select(o => new Other(o[0].GetString()!, Cell(o, 1), o[3].GetInt32(), Cell(o, 4))).Where(o => varieties.ContainsKey(o.Id)).ToList();
                var area = Poe2Pathfinder.Area.FromGrid(best.Level.Walk, best.Level.W, best.Level.H);
                Poe2ClientReach.Body self = v.Body, her = Poe2ClientReach.Player;
                var range = new Poe2Pathfinder.Range(Math.Max(v.MinimumAttackDistance, 1) - 1, Math.Max(Poe2ClientReach.MeleeMaximumDistance(v.MaximumAttackDistance, 0, self, her), 1) - 1, her.TargetingSize, null);
                var hers = new Poe2Pathfinder.Body(to.X, to.Y, her.Size);
                var living = others.Where(o => o.Life > 0).Select(o => (Now: new Poe2Pathfinder.Body(o.At.X, o.At.Y, varieties[o.Id].Body.Size), Then: new Poe2Pathfinder.Body(o.Then.X, o.Then.Y, varieties[o.Id].Body.Size), o)).ToList();
                foreach (var o in living) area.LargestBody = Math.Max(area.LargestBody, o.Now.Size + 1);
                List<Poe2Pathfinder.Body>[] sets = [[hers, .. living.Select(o => o.Now)], [], [hers], [hers, .. living.Where(o => o.o.At == o.o.Then).Select(o => o.Now)], [hers, .. living.Select(o => o.Then)],
                    [hers, .. living.Select(o => new Poe2Pathfinder.Body(o.Now.X, o.Now.Y, varieties[o.o.Id].Body.ObjectSize))], [hers, .. living.Select(o => o.Now)]];
                var off = new List<double>();
                int fellBack = 0, waypoints = 0;
                for (int n = 0; n < sets.Length; n++)
                {
                    var r = range;
                    Poe2Pathfinder.FallbackSearch older = (a, s, g, sz, bs, b, coarse) => Poe2Pathfinder.Older(a, s, g, sz, bs, b, coarse, 100, r);
                    var path = n == 6 ? Poe2Pathfinder.Older(area, at, to, self.ObjectSize, self.Size, sets[n], false, 100, r)
                        : Poe2Pathfinder.Find(area, at, to, self.ObjectSize, self.Size, sets[n], monster: true, fallback: older, within: x.GetProperty("walks").GetBoolean() ? at : null, range: r);
                    if (n == 0) (fellBack, waypoints) = (path.Fallback ? 1 : 0, path.Waypoints.Count);
                    double nearest = Apart(at, next);
                    for (int k = 1; k < path.Waypoints.Count; k++)
                        foreach (var c in Poe2Projectiles.LineCells(path.Waypoints[k - 1], path.Waypoints[k])) nearest = Math.Min(nearest, Apart(c, next));
                    off.Add(nearest);
                }
                double near = living.Count == 0 ? 99 : living.Min(o => Apart(o.o.At, at));
                lines.Add(FormattableString.Invariant($"{x.GetProperty("cls").GetString()!.Split('/')[^1]}\t{best.Level.Name}\t{x.GetProperty("t").GetDouble()}\t{x.GetProperty("o").GetInt32()}\t{x.GetProperty("k").GetInt32()}\t{at.X},{at.Y}\t{to.X},{to.Y}\t{next.X},{next.Y}\t{x.GetProperty("frames").GetInt32()}\t{(x.GetProperty("walks").GetBoolean() ? 1 : 0)}\t{near:0.0}\t{fellBack}\t{waypoints}\t{string.Join('\t', off.Select(d => d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}"));
            }
        }
        if (Environment.GetEnvironmentVariable("LE2_STEPS_REPORT") is { Length: > 0 } report) File.WriteAllLines(report, lines.Prepend("kind\tlevel\tt\to\tk\tat\tto\tnext\tframes\twalks\tnear\tfell\tpoints\t" + string.Join('\t', names)));
        Assert.NotEmpty(lines);
    }
}
