using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;

namespace LevelGenTool;

/// <summary>`lg.ps1 poe2 census [seed] [area regex] [--out file.jsonl] [--timeout s]`: every PoE2 WorldAreas row with
/// topologies run through <see cref="Poe2Level.Generate"/> (what the Gateway serves), one line per area: where it stops
/// (stage and exception) or what it made (size, walkable cells, exits with their connection index, waypoint, arrival
/// markers, checkpoints), and which of the area's WorldAreas connections no exit leads to. A generation that runs past
/// the timeout (default 60 s) is reported as a hang and left running on its thread (the census goes on).</summary>
static class Poe2Census
{
    public sealed record Row(string Id, int Act, int Type, bool Town, int Topologies, string Kinds, string Status, string? Stage,
        string? Error, long Ms, int Width, int Height, int Walkable, int Doodads, int Exits, int ExitsIndexed, int Waypoints,
        int Arrivals, int Checkpoints, int Connections, string[] Unreached, string[] ExitDetails, uint TileHash, string? DoodadNote)
    {
        public uint Seed { get; init; }
    }

    /// <summary>`poe2 tdtscan [path regex]`: every .tdt's walkability part through <see cref="TileWalk.Parse"/>, counted
    /// by version and result, with the first failures.</summary>
    public static int TdtScan(string[] args)
    {
        var fs = Poe2.Open();
        var re = new Regex(args.FirstOrDefault() ?? @"\.tdt$", RegexOptions.IgnoreCase);
        var counts = new Dictionary<string, int>();
        int shown = 0;
        foreach (var p in fs.Paths().Where(p => p.EndsWith(".tdt", StringComparison.OrdinalIgnoreCase) && re.IsMatch(p)))
        {
            var data = fs.Read(p);
            if (data is null) continue;
            int version = BitConverter.ToInt32(data, 0);
            string result;
            try { result = (TileWalk.Parse(data) is null ? "null" : "ok") + ", vertices " + Vertices(data); }
            catch (Exception e) { result = e.Message; if (shown++ < 15) Console.WriteLine($"{p} v{version}: {e.Message}"); }
            string k = $"v{version} {result}";
            counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        foreach (var (k, n) in counts.OrderBy(k => k.Key)) Console.WriteLine($"{n,7} {k}");
        return 0;
    }

    /// <summary>Whether the bytes at <see cref="TileWalk.VerticesAt"/> are the tile's vertex block: string offsets whose
    /// four corners are the key's corner grounds, or heights whose corners are the key's.</summary>
    static string Vertices(byte[] d)
    {
        int at = TileWalk.VerticesAt(d), flagsAt = TileWalk.FlagsAt(d, out var baseTile, out byte own);
        if (at < 0) return baseTile is not null && (own & 8) == 0 ? "none" : "unread";
        int key = flagsAt - 50, w = d[key + 20], h = d[key + 21], n = (w + 1) * (h + 1), table = BitConverter.ToInt32(d, 4);
        int flags = BitConverter.ToUInt16(d, flagsAt), heights = at + ((flags & 2) != 0 ? 4 * n : 0), end = heights + ((flags & 1) != 0 ? n : 0);
        if (end + (baseTile is null ? 8 : 0) > d.Length) return "past the end";
        int[] corners = [0, w, n - 1, n - 1 - w];
        bool Text(int p) => BitConverter.ToUInt32(d, p) is var o && (o == uint.MaxValue || o < table);
        if ((flags & 2) != 0 && !Enumerable.Range(0, n).All(i => Text(at + 4 * i))) return "wrong strings";
        if (baseTile is null && !(Text(end) && Text(end + 4))) return "wrong strings after";
        if ((flags & 2) != 0 && corners.Where((c, i) => BitConverter.ToUInt32(d, at + 4 * c) != BitConverter.ToUInt32(d, key + 22 + 4 * i)).Any()) return "other corner grounds";
        if ((flags & 1) != 0 && corners.Where((c, i) => d[heights + c] != d[key + 38 + i]).Any()) return "other corner heights";
        return "ok";
    }

    /// <summary>`poe2 mappoints [seed] [area regex]`: one JSON line per map (its bosses, whether the ground by its return
    /// portal can be walked, the points and objects that can say where a boss stands).</summary>
    public static int MapPoints(string[] args)
    {
        uint seed = args.Length > 0 && uint.TryParse(args[0], out uint s) ? s : 1;
        var filter = new Regex(args.Skip(args.Length > 0 && uint.TryParse(args[0], out _) ? 1 : 0).FirstOrDefault() ?? "^Map");
        var read = Poe2.Open().Read;
        if (Poe2EndgameData.Load(read) is not { } endgame) return 1;
        var boss = new Regex("(?i)boss|Metadata/Monsters/|PathMarkers|arena");
        foreach (string id in endgame.Areas.Select(a => a.Id).Where(id => filter.IsMatch(id)).Concat(args.Where(a => Regex.IsMatch(a, @"^G\d\w*$"))))
        {
            try
            {
                var level = Poe2Level.Generate(Poe2.Files(), read, id, seed);
                var portal = level.Objects.FirstOrDefault(o => o.Type.EndsWith("/MapReturnPortal", StringComparison.Ordinal));
                bool Walk(int x, int y) => x >= 0 && y >= 0 && x < level.Width && y < level.Height && level.Walk[y * level.Width + x] >= 1;
                int Ground(int x, int y) => Enumerable.Range(0, 200).FirstOrDefault(r => Enumerable.Range(-r, 2 * r + 1)
                    .Any(d => Walk(x + d, y - r) || Walk(x + d, y + r) || Walk(x - r, y + d) || Walk(x + r, y + d)), -1);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    area = id, bosses = endgame.Rules.BossesOf(id), portal = portal is null ? null : new[] { portal.X, portal.Y },
                    portalWalkable = portal is not null && Walk(portal.X, portal.Y),
                    points = level.Points.Where(p => boss.IsMatch(p.Name)).Select(p => $"{p.Name} ({p.X}, {p.Y}) {Path.GetFileName(p.Room)}, ground {Ground(p.X, p.Y)} cells away"),
                    objects = level.Objects.Where(o => boss.IsMatch(o.Type)).GroupBy(o => o.Type)
                        .Select(g => $"{g.Key} x{g.Count()} ({g.First().X}, {g.First().Y}) {Path.GetFileName(g.First().Room)}, ground {Ground(g.First().X, g.First().Y)} cells away"),
                }));
            }
            catch (Exception e) { Console.WriteLine(JsonSerializer.Serialize(new { area = id, error = e.Message.Split('\n')[0] })); }
            finally { Shared.ResetHooks(); }
        }
        return 0;
    }

    /// <summary>`poe2 clientlog &lt;Client.txt&gt; [area regex]`: every level the client logged ("Generating level N area
    /// … with seed S", then "Tile hash: H") generated here at its seed, and whether the hash is the client's.</summary>
    public static int ClientLog(string[] args)
    {
        var filter = new Regex(args.Length > 1 ? args[1] : "^Map");
        var wanted = new Dictionary<(string Area, uint Seed), uint>();
        (string Area, uint Seed)? current = null;
        using (var log = new StreamReader(new FileStream(args[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            while (log.ReadLine() is { } line)
                if (Regex.Match(line, @"Generating level \d+ area ""(\w+)"" with seed (\d+)") is { Success: true } g)
                    current = (g.Groups[1].Value, uint.Parse(g.Groups[2].Value));
                else if (current is { } at && Regex.Match(line, @"Tile hash: (\d+)") is { Success: true } h)
                {
                    if (filter.IsMatch(at.Area)) wanted[at] = uint.Parse(h.Groups[1].Value);
                    current = null;
                }
        // --conquerors: a level that differs is tried with each feature of the Conquerors league, which the official server chooses
        // by area stats that no log tells (Poe2LeagueFeatures).
        var supplies = new List<string>();
        if (args.Contains("--conquerors"))
        {
            var features = Poe2Area.Table(Poe2.Open().Read, "ExtraTerrainFeatures");
            supplies.AddRange(Enumerable.Range(0, features.Count).Select(r => features.String(r, 0)).Where(id => id.StartsWith("Conquerors", StringComparison.Ordinal)));
        }
        // --league=<n>: the topologies of that league (Topologies +8: 57 Conquerors), else the default ones.
        int variant = args.Where(a => a.StartsWith("--league=", StringComparison.Ordinal)).Select(a => int.Parse(a[9..])).FirstOrDefault(Poe2Level.DefaultVariant);
        var worlds = args.Where(a => a.StartsWith("--worldseed=", StringComparison.Ordinal)).SelectMany(a => a[12..].Split(',')).Select(uint.Parse).ToList();
        string? With(string id, uint seed, uint hash)
        {
            var area = supplies.Count == 0 && worlds.Count == 0 ? null : Poe2Area.Load(Poe2.Open().Read, id, 1);
            bool Fits(AreaInfo tried)
            {
                try { return LevelGenerator.Generate(Poe2.Files(), tried, seed, variant, notes: []).Grid.Hash() == hash; }
                catch (Exception e) when (e is InvalidOperationException or InvalidDataException or NotSupportedException or FileNotFoundException) { return false; }
            }
            // --worldseed=<n>[,<n>]: the world map of another seed, without and with each site.
            foreach (uint world in worlds)
            {
                if (Fits(area! with { WorldMapSeed = world })) return $"world map seed {world}";
                foreach (string feature in supplies)
                    if (Fits(area! with { WorldMapSeed = world, Conquerors = feature, LeagueChance = at => at == 0x74 ? 100 : area.LeagueChance?.Invoke(at) ?? 0 }))
                        return $"world map seed {world} and {feature}";
            }
            foreach (string feature in supplies)
                if (Fits(area! with { Conquerors = feature })) return feature;
            // --chances: map mods and the Atlas change the chances of Breaches and stone circles too. A chance of 0 or in whole
            // hundreds draws nothing, 1 and 99 stand for a roll that failed or succeeded.
            if (supplies.Count > 0 && args.Contains("--chances"))
                foreach (string feature in new[] { "ConquerorsSuppliesNoMonsters", "ConquerorsSuppliesEzomyte" })
                    foreach (int breach in new[] { 99, 0, 1, 100 })
                        foreach (int circles in new[] { -1, 0, 1, 99, 100 })
                        {
                            var own = area!.LeagueChance;
                            int Chance(int at) => at switch { 0x40 => breach, 0x64 when circles >= 0 => circles, _ => own?.Invoke(at) ?? 0 };
                            if (Fits(area with { Conquerors = feature, LeagueChance = Chance })) return $"{feature}, breach {breach}, circles {circles}";
                        }
            return null;
        }
        int same = 0, stopped = 0;
        foreach (var ((area, seed), hash) in wanted.OrderBy(w => w.Key))
        {
            var row = One(area, seed);
            bool ok = row.TileHash == hash;
            if (!ok && With(area, seed, hash) is { } league)
            {
                same++;
                Console.WriteLine($"same      {area} seed {seed}: client {hash}, with {league}");
                continue;
            }
            if (ok) same++; else if (row.Error is not null) stopped++;
            Console.WriteLine($"{(ok ? "same" : row.Error is null ? "DIFFERENT" : "STOPPED"),-9} {area} seed {seed}: client {hash}, here {row.TileHash} {row.Error}");
        }
        Console.WriteLine($"{wanted.Count} levels: {same} same, {wanted.Count - same - stopped} different, {stopped} stopped");
        return 0;
    }

    /// <summary>`poe2 worldseeds &lt;from&gt; &lt;to&gt; &lt;area&gt;:&lt;part of the graph's name&gt;:&lt;orientation&gt; ...`: the world map
    /// seeds whose map leaves every named area the named topology in the named orientation (what `poe2 which` found for a client).</summary>
    public static int WorldSeeds(string[] args)
    {
        var files = Poe2.Files();
        var wanted = args[2..].Select(a => a.Split(':')).Select(a => (Area: Poe2Area.Load(Poe2.Open().Read, a[0], 1), Graph: a[1], Orientation: int.Parse(a[2]))).ToList();
        int fit = 0;
        for (uint seed = uint.Parse(args[0]); seed <= uint.Parse(args[1]); seed++)
        {
            var counts = new List<string>();
            foreach (var (area, graph, orientation) in wanted)
            {
                if (Poe2WorldMap.Build(files, area.Act, seed, Poe2Level.DefaultVariant) is not { } map) return 1;
                var pairs = map.Pairs(area.Row, map.AreaSlots(area.Row, Poe2Level.DefaultVariant), Poe2Level.DefaultVariant, 8);
                bool has = pairs.Any(p => p.Orientation == orientation && p.Topology.Graph.Contains(graph, StringComparison.OrdinalIgnoreCase));
                counts.Add($"{area.Id}:{(has ? "yes" : "no")}/{pairs.Count}");
            }
            bool all = counts.All(c => c.Contains(":yes"));
            if (all) fit++;
            if (all || seed < 3) Console.WriteLine($"{seed}{(all ? " FITS" : "")}: {string.Join(" ", counts)}");
        }
        Console.WriteLine($"{fit} seeds fit");
        return 0;
    }

    /// <summary>`poe2 which &lt;area&gt; &lt;seed&gt; &lt;tile hash&gt;`: the area generated with each of its topologies in each orientation, the
    /// world map's choice left out, to find which of them the client logged that hash for.</summary>
    public static int Which(string[] args)
    {
        var (id, seed, wanted) = (args[0], uint.Parse(args[1]), uint.Parse(args[2]));
        var files = Poe2.Files();
        var area = Poe2Area.Load(Poe2.Open().Read, id, 1);
        // further arguments: ExtraTerrainFeatures rows of the Conquerors league, each tried as the area's site too
        string?[] tries = args.Length > 3 ? args[3..] : new string?[] { null };
        int tried = 0, found = 0;
        foreach (var t in area.Topologies.DistinctBy(t => (t.Graph, t.Variant)))
            for (int o = 0; o < 8; o++)
            {
                // Act 99 has no world map, so the one topology and orientation left is what the pick takes.
                foreach (var feature in tries)
                {
                var one = area with { Act = 99, Topologies = [t with { Orientations = [o] }], Conquerors = feature,
                    LeagueChance = feature is null ? area.LeagueChance : at => at == 0x74 ? 100 : area.LeagueChance?.Invoke(at) ?? 0 };
                string result;
                try
                {
                    var r = LevelGenerator.Generate(files, one, seed, t.Variant, notes: []);
                    result = r.Grid.Hash().ToString();
                    if (r.Grid.Hash() == wanted) { result += " MATCH"; found++; }
                }
                catch (Exception e) { result = e.Message.Split('\n')[0]; }
                tried++;
                Console.WriteLine($"{Path.GetFileName(t.Graph)} v{t.Variant} o{o}{(feature is null ? "" : " with " + feature)}: {result}");
                }
            }
        Console.WriteLine($"{tried} tried, {found} match");
        return 0;
    }

    public static int Run(string[] args)
    {
        uint seed = args.Length > 0 && uint.TryParse(args[0], out uint s) ? s : 1;
        var rest = args.Skip(args.Length > 0 && uint.TryParse(args[0], out _) ? 1 : 0).ToList();
        string? outFile = Option(rest, "--out");
        int timeout = int.TryParse(Option(rest, "--timeout"), out int t) ? t : 60;
        // --seeds 1-100: each area on all of them, one after the other (the game files are read once); each line then names
        // its seed.
        var seeds = Option(rest, "--seeds")?.Split('-') is [var from, var to] ? (First: uint.Parse(from), Last: uint.Parse(to)) : (First: seed, Last: seed);
        var filter = rest.FirstOrDefault(a => !a.StartsWith("--")) is { } f ? new Regex(f, RegexOptions.IgnoreCase) : null;

        var read = Poe2.Open().Read;
        var areas = Poe2Area.Table(read, "WorldAreas");
        var ids = Enumerable.Range(0, areas.Count).Where(r => areas.RefList(r, 0x60).Length > 0).Select(r => areas.String(r, 0))
            .Where(id => filter is null || filter.IsMatch(id)).ToList();
        Console.Error.WriteLine($"census: {ids.Count} areas with topologies, seeds {seeds.First} to {seeds.Last}");
        using var writer = outFile is null ? null : new StreamWriter(outFile, append: false);
        int hangs = 0;
        foreach (var (id, at) in ids.SelectMany(id => Enumerable.Range(0, (int)(seeds.Last - seeds.First + 1)).Select(i => (id, seeds.First + (uint)i))))
        {
            var task = Task.Run(() => One(id, at));
            Row row;
            if (!task.Wait(TimeSpan.FromSeconds(timeout)))
            {
                hangs++;
                row = Empty(id, read) with { Status = "hang", Error = $"no result after {timeout} s" };
                if (hangs >= 4) { Console.Error.WriteLine("census: 4 hangs, stopping"); Print(row, writer); break; }
            }
            else row = task.Result;
            Print(row with { Seed = at }, writer);
        }
        return 0;
    }

    static string? Option(List<string> args, string name)
    {
        int i = args.IndexOf(name);
        if (i < 0 || i + 1 >= args.Count) return null;
        string v = args[i + 1];
        args.RemoveRange(i, 2);
        return v;
    }

    static void Print(Row r, StreamWriter? writer)
    {
        string what = r.Status switch
        {
            "ok" or "no-exits" or "partial-exits" => $"{r.Width}x{r.Height}, {r.Walkable} walkable, {r.Doodads} doodads, exits {r.ExitsIndexed}/{r.Exits} indexed, " +
                $"wp {r.Waypoints}, arrivals {r.Arrivals}, checkpoints {r.Checkpoints}, connections {r.Connections}" +
                (r.Unreached.Length > 0 ? $", unreached [{string.Join(" ", r.Unreached)}]" : "") + (r.DoodadNote is null ? "" : $"; {r.DoodadNote}"),
            _ => $"{r.Stage}: {r.Error}",
        };
        Console.WriteLine($"{r.Id,-34} act {r.Act,2} type {r.Type,3} {r.Kinds,-8} {r.Status,-13} {r.Ms,6} ms  {what}");
        writer?.WriteLine(JsonSerializer.Serialize(r));
        writer?.Flush();
    }

    static Row Empty(string id, Func<string, byte[]?> read)
    {
        var areas = Poe2Area.Table(read, "WorldAreas");
        var topologies = Poe2Area.Table(read, "Topologies");
        int row = areas.Find(r => areas.String(r, 0) == id);
        var tops = areas.RefList(row, 0x60).Select(t => topologies.String(t, 8)).ToList();
        string kinds = string.Join("+", tops.Select(g => Path.GetExtension(g).TrimStart('.').ToLowerInvariant()).Distinct().Order());
        return new Row(id, areas.I32(row, 0x10), areas.I32(row, 0x1b4), areas.Bool(row, 0x14), tops.Count, kinds, "", null, null, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, areas.RowRefList(row, 0x16).Length, [], [], 0, null);
    }

    public static Row One(string id, uint seed)
    {
        var read = Poe2.Open().Read;
        var row = Empty(id, read);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Poe2Level level;
        try { level = Poe2Level.Generate(Poe2.Files(), read, id, seed); }
        catch (Exception e)
        {
            string? stage = e.StackTrace?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("GameServer.Data"));
            if (stage is not null) stage = Regex.Replace(stage, @"^at GameServer\.Data\.Terrain\.(Generation\.)?", "").Split(" in ")[0];
            return row with { Status = Classify(e), Stage = stage, Error = $"{e.GetType().Name}: {e.Message.Split('\n')[0]}", Ms = clock.ElapsedMilliseconds };
        }
        finally { Shared.ResetHooks(); }

        var areas = Poe2Area.Table(read, "WorldAreas");
        int r = areas.Find(x => areas.String(x, 0) == id);
        var connections = areas.RowRefList(r, 0x16).Select(c => areas.String(c, 0)).ToList();
        // Each exit's destination (Poe2Exits: a room's single entrance index, else the area its entrances agree on).
        var resolved = Poe2Exits.Resolve(level, connections);
        var exits = resolved.Select(x => x.Object).ToList();
        int indexed = resolved.Count(x => x.Destination is not null);
        var reachedAreas = resolved.Where(x => x.Destination is not null).Select(x => x.Destination!).ToHashSet();
        var details = resolved.Select(x => $"{Path.GetFileNameWithoutExtension(x.Object.Room ?? "-")}={x.How}->{x.Destination ?? "?"}").ToList();
        var unreached = connections.Distinct().Where(c => !reachedAreas.Contains(c)).ToArray();
        int walkable = level.Walk.Count(c => c >= 1);
        string status = walkable == 0 ? "empty" : exits.Count == 0 && connections.Count > 0 ? "no-exits"
            : unreached.Length > 0 ? "partial-exits" : "ok";
        return row with
        {
            Status = status, Ms = level.Milliseconds, Width = level.Width, Height = level.Height, Walkable = walkable, Doodads = level.Doodads,
            Exits = exits.Count, ExitsIndexed = indexed,
            Waypoints = level.Objects.Count(o => o.Type.EndsWith("/Waypoint")),
            Arrivals = level.Objects.Count(o => o.Type.EndsWith("/AreaTransition_Auto")),
            Checkpoints = level.Objects.Count(o => o.Type.EndsWith("/Checkpoint")),
            Unreached = unreached, ExitDetails = [.. details], TileHash = level.TileHash,
            DoodadNote = level.Notes.FirstOrDefault(n => n.StartsWith("doodad stage stops")),
        };
    }

    static string Classify(Exception e) => e switch
    {
        FileNotFoundException => "missing-file",
        NotSupportedException => "unsupported",
        InvalidOperationException when e.Message.Contains("No suitable room") || e.Message.Contains("No possible rooms") => "layout",
        InvalidOperationException => "invalid-op",
        InvalidDataException => "bad-data",
        _ => "exception",
    };
}
