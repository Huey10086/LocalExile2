using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Every boss arena of the campaign with a force field, in its generated level: walked into from the farthest way in, the field shuts behind the player.</summary>
[Collection("Private campaign")]
public sealed class ArenasWalkedIntoPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldTheory]
    [InParts(8)]
    public void Nobody_is_shut_out_of_a_boss_s_arena(int part, int parts)
    {
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in (string[])["server-objects.json", "server-objects-later.json", "quest-objects.json"])
            foreach (var (id, type) in Poe2ServerObjects.Load(LocalStage.Of(Path.Combine("data", "poe2", file)))) types[id] = type;
        var varieties = new Dictionary<string, Poe2Monsters.Variety>();
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json"])
            foreach (var (id, v) in Poe2Monsters.Load(LocalStage.Of(Path.Combine("data", "poe2", file)))) varieties.TryAdd(id, v);
        var levels = Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath));
        var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        List<string> outside = [], unfought = [], fields = [];
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            foreach (var area in InPartsAttribute.Of(table.All.SelectMany(b => b.Areas).Select(a => a.Area).Where(a => a[0] == 'G').Distinct().Order(StringComparer.Ordinal), part, parts))
            {
                if (Poe2Areas.ById(area) is not { } row) continue;
                ServerLevelsPoe2.AreaData level;
                try { level = ServerLevelsPoe2.From(bundles.Generate(area, 1)); }
                catch (Exception e) when (e is InvalidOperationException or InvalidDataException) { output.WriteLine($"{area}: not generated ({e.Message})"); continue; }
                if (level.Objects?.Any(o => o.Type == InstanceSessionPoe2.BossForceFieldDoor) != true) continue;
                var (line, state) = Walk(row, level.WithOwnGrids(), types, varieties, levels, table);
                output.WriteLine($"{area}: {line}");
                if (state == "outside") outside.Add(area);
                fields.Add(area);
                if (state == "none") unfought.Add($"{area}: {line}");
            }
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; Poe2Areas.ServeLaterActs([]); }
        output.WriteLine($"fields in {string.Join(", ", fields)}");
        if (InPartsAttribute.Together(nameof(Nobody_is_shut_out_of_a_boss_s_arena), part, parts, fields.Count) is { } all) Assert.True(all[0] > 0);
        Assert.Empty(outside);
        Assert.Empty(unfought);         // and every fight still begins
    }

    (string Line, string State) Walk(Poe2Areas.Area area, ServerLevelsPoe2.AreaData level, IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, IReadOnlyList<Poe2Monsters.LevelStats> levels, Poe2Bosses table)
    {
        var (exits, objects) = Program.Poe2Layout("local-test", area.Hash, 1, level);
        var served = Poe2ArenaDoors.Served(Poe2ServerObjects.InArea(level.Objects!, types, []), executionerDead: false);
        DoodadHull? HullOf(string m) => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m);
        var (closed, sent, doors) = Program.Poe2ClosedByDoors(level, served, HullOf, on: true);
        (closed, var fields) = Program.Poe2ArenaFields(closed, sent, HullOf, on: true, own: true);
        var spots = table.SpotsOf(area.Id, level.Bosses, objects, [.. level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        var placed = table.Place(area.Id, objects, spots, new HashSet<string>()).Where(o => table.Find(o.Type) is not null).ToList();
        var bosses = Poe2Monsters.InArea(placed, varieties, area.Level, levels, []);
        if (bosses.Count == 0 || fields.Count == 0) return ($"{bosses.Count} bosses, {fields.Count} fields with a ground", "nothing");
        int wide = level.Width;
        var cells = closed.Cells!;
        var at = fields[0].At;
        int whose = Enumerable.Range(0, bosses.Count).MinBy(i => Math.Pow(bosses[i].Object.GridX - at.X, 2) + Math.Pow(bosses[i].Object.GridY - at.Y, 2));
        (int X, int Y) boss = (bosses[whose].Object.GridX, bosses[whose].Object.GridY);
        int ground = Enumerable.Range(0, cells.Length).Where(i => cells[i] > 0).MinBy(i => Math.Pow(i % wide - boss.X, 2) + Math.Pow(i / wide - boss.Y, 2));
        // From him outwards: each cell's next one on the way to him.
        var way = new int[cells.Length];
        Array.Fill(way, -1);
        way[ground] = ground;
        var next = new Queue<int>([ground]);
        var far = new int[cells.Length];
        int last = ground;
        while (next.TryDequeue(out int i))
        {
            last = i;
            foreach (int n in (int[])[i - 1, i + 1, i - wide, i + wide])
                if (n >= 0 && n < cells.Length && cells[n] > 0 && way[n] < 0) { way[n] = i; far[n] = far[i] + 1; next.Enqueue(n); }
        }
        // From outside his arena (what the shut fields part from him): the farthest exit with a way to him, else the farthest ground.
        foreach (var f in fields) f.Set(true, fields);
        var arena = From(ground);
        foreach (var f in fields) f.Set(false, fields);
        int start = exits.Select(e => InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, closed.Walkable)).Select(c => c.Y * wide + c.X)
            .Where(c => c >= 0 && c < cells.Length && way[c] >= 0 && !arena[c]).DefaultIfEmpty(last).MaxBy(c => far[c]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: start % wide, GridY: start / wide, Life: 5_000_000), monsters: bosses, walkable: closed.Walkable,
            random: new Random(1), serverObjects: sent, area: area)
        { BossTable = table, DoorGrounds = doors, FieldGrounds = fields, WalkArea = Poe2Pathfinder.Area.FromGrid(cells, wide, level.Height) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double now = 0;
        int steps = 0;
        bool Shut() => session.ServerObjects.Any(o => o.TypePath == InstanceSessionPoe2.BossForceFieldDoor && o.TransitionState == 2);
        string about = $"{bosses[whose].VarietyId.Split('/')[^1]}, field {Far(at)} cells from him, she came from {far[start]} steps";
        for (int c = start; ; c = way[c])
        {
            if (steps++ % 6 == 0 || c == ground)
            {
                session.Walk.Place(c % wide, c / wide, now);
                for (double until = now + (c == ground ? 6 : 0.17); now < until; now += 1 / 30.0)
                {
                    session.Tick(now);
                    if (!Shut()) continue;
                    // On which side of it does she stand?
                    var seen = From(ground);
                    var her = session.Walk.Cell(now);
                    bool with = seen[her.Y * wide + her.X] || seen[c];
                    return ($"{about}; shut with her {Far(her)} from him, {(with ? "inside" : "OUTSIDE")}", with ? "inside" : "outside");
                }
            }
            if (c == ground) return ($"{about}; never shut, fighting: {session.BossFighting(whose)}", "none");
        }
        bool[] From(int cell)
        {
            var seen = new bool[cells.Length];
            var on = new Stack<int>([cell]);
            while (on.TryPop(out int i))
            {
                if (seen[i] || cells[i] == 0) continue;
                seen[i] = true;
                foreach (int n in (int[])[i - 1, i + 1, i - wide, i + wide]) if (n >= 0 && n < cells.Length) on.Push(n);
            }
            return seen;
        }
        int Far((int X, int Y) c) => (int)Math.Sqrt(Math.Pow(c.X - boss.X, 2) + Math.Pow(c.Y - boss.Y, 2));
    }
}
