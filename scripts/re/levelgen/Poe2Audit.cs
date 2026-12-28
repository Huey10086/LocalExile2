using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace LevelGenTool;

/// <summary>`lg.ps1 poe2 audit [first seed] [count] [area…] [--out file.jsonl]`: every Act 1 area (with --later every
/// area past Act 1; or the ones named) over
/// many seeds, as the Gateway serves it: generated or where it stops, the exits by destination, the waypoint, the bosses'
/// spots, the NPCs and quest objects, and how far each is from the ground a player can walk to from the way in (in-area
/// ways taken, quest blockers open). One line per level with problems, each with its class (<see cref="Problem"/>), one JSON
/// row per level.</summary>
static class Poe2Audit
{
    /// <summary>A thing a player needs: its kind and name, cell and the distance (cells, the larger axis) to the nearest
    /// reached cell; -1 = none within 60.</summary>
    public sealed record Thing(string Kind, string Name, int X, int Y, int Distance);

    /// <summary>What is wrong and its class: not-generated, arrival-cut-off (a way in, or no way in at all), missing-exit,
    /// out-of-reach (a <see cref="Thing"/>), missing-object. Information, no fault: opens-later (with a quest flag) and
    /// not-served (a connection whose area this server does not serve).</summary>
    public sealed record Problem(string Class, string Text)
    {
        public bool Fault => Class is not ("opens-later" or "not-served");
    }

    public sealed record Row(string Area, uint Seed, uint TileHash, IReadOnlyList<Thing> Things, IReadOnlyList<Problem> Problems,
        IReadOnlyList<string> Notes);

    // Ways the server does not serve though it serves the area: the camp's caravan to Act 2.
    static readonly HashSet<(string, string)> NotServed = [("G1_town", "G2_1")];

    // How many further seeds the Gateway tries (ServerLevelsPoe2.NextSeeds).
    const uint NextSeeds = 8;

    public static int Run(string[] args)
    {
        var rest = args.ToList();
        string? file = null;
        if (rest.IndexOf("--out") is var o and >= 0) { file = rest[o + 1]; rest.RemoveRange(o, 2); }
        uint first = rest.Count > 0 && uint.TryParse(rest[0], out uint f) ? f : 1;
        int count = rest.Count > 1 && int.TryParse(rest[1], out int n) ? n : 50;
        bool later = rest.Remove("--later");
        var named = rest.Where(a => !uint.TryParse(a, out _)).ToList();
        if (later || named.Any(id => Poe2Areas.ById(id) is null))
        {
            var campaign = Poe2Campaign.Load(Poe2.Open().Read);
            Poe2Areas.ServeLaterActs(campaign.Areas);
            Poe2Travel.Current = campaign.Caravan;
        }
        var areas = named.Count > 0 ? named.Select(id => Poe2Areas.ById(id)!).ToList() : later ? [.. Poe2Areas.LaterActs] : [.. Poe2Areas.Act1];
        var bosses = Poe2Bosses.Load();
        var waypoints = Waypoints();
        using var writer = file is null ? null : new StreamWriter(file, append: true);
        int bad = 0;
        var levels = new SortedDictionary<string, int>(StringComparer.Ordinal);   // by class of problem
        foreach (var area in areas)
            for (uint seed = first; seed < first + count; seed++)
            {
                var row = One(area, seed, bosses, waypoints.Contains(area.Id));
                writer?.WriteLine(JsonSerializer.Serialize(row));
                writer?.Flush();
                foreach (string found in row.Problems.Select(p => p.Class).Distinct()) levels[found] = levels.GetValueOrDefault(found) + 1;
                if (!row.Problems.Any(p => p.Fault)) continue;
                bad++;
                Console.WriteLine($"{area.Id} seed {seed}: {string.Join("; ", row.Problems.Where(p => p.Fault).Select(p => $"{p.Class}: {p.Text}"))}");
            }
        Console.WriteLine($"{areas.Count * count} levels, {bad} with problems. Levels by class: {(levels.Count == 0 ? "none" : string.Join(", ", levels.Select(l => $"{l.Key} {l.Value}")))}");
        return 0;
    }

    /// <summary>How near the player must come: a marker's radius, the waypoint's activation, an exit's reach. A clicked object
    /// is walked up to in a straight line and used from <see cref="InstanceSessionPoe2.TalkReach"/> cells; the server does
    /// not ask for walkable ground there, and some stand in their tile's blocked middle (the Grelwood's second stake 7
    /// cells in, its glyph 9): 10.</summary>
    static int Reach(Thing t) => t.Kind switch
    {
        "exit" or "way" or "boss" => InstanceSessionPoe2.ExitReach,
        "waypoint" => InstanceSessionPoe2.WaypointActivationReach,
        "marker" => Poe2QuestMarkers.All.Where(m => m.Type.EndsWith("/" + t.Name, StringComparison.Ordinal)).Max(m => m.Radius),
        _ => 10,
    };

    static HashSet<string> Waypoints()
    {
        var areas = Poe2Area.Table(Poe2.Open().Read, "WorldAreas");
        return [.. Enumerable.Range(0, areas.Count).Where(r => areas.Bool(r, 0x15)).Select(r => areas.String(r, 0))];
    }

    static Row One(Poe2Areas.Area area, uint seed, Poe2Bosses table, bool hasWaypoint)
    {
        Poe2Level level;
        try { level = Poe2Level.Generate(Poe2.Files(), Poe2.Open().Read, area.Id, seed); }
        catch (Exception e)
        {
            Shared.ResetHooks();
            string town = Poe2Travel.RescueTowns(area) is [var first, ..] ? first.Id : "no town";
            return new(area.Id, seed, 0, [], [new("not-generated", $"{e.GetType().Name}: {e.Message.Split('\n')[0]} "
                + $"({(NextSeed(area.Id, seed) is { } next ? $"seed {next} serves instead" : $"nor do the next {NextSeeds} seeds: the player goes to {town}")})")], []);
        }
        Shared.ResetHooks();
        static Poe2Areas.PlacedObject ToArea(Poe2PlacedObject o) => new(o.Type, o.Model, o.Room, o.X, o.Y, o.Rotation, o.Height, Way: o.Way, Target: o.Target,
        OpenFlag: o.OpenFlag, Scripted: o.Scripted);
        var objects = level.Objects.Select(ToArea).ToList();
        var destinations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (room, set) in level.EntranceSets)
            if (Poe2Exits.Destination(set, area.Connections) is { } to) destinations[room] = to;
        var notes = level.Notes.ToList();
        var exits = Poe2Areas.Exits(area, objects, notes, level.Entrances.ToDictionary(e => e.Key, e => e.Value.Index, StringComparer.OrdinalIgnoreCase),
            level.RoomTags, destinations, Poe2Areas.Act1.Contains(area) ? null : Poe2Campaign.EntrancePoints(level.Points), level.Telepads);
        bool Walkable(int x, int y) => x >= 0 && y >= 0 && x < level.Width && y < level.Height && level.Walk[y * level.Width + x] >= 1;

        var problems = new List<Problem>();
        foreach (string c in area.Connections.Distinct())
        {
            if (Poe2Areas.ById(c) is not { } to || NotServed.Contains((area.Id, c))) { problems.Add(new("not-served", c)); continue; }
            string? by = Poe2Travel.WayTo(area, to, exits, objects);
            if (by is null) problems.Add(new("missing-exit", $"no way to {c}"));
            else if (by != "exit") notes.Add($"to {c} by the {by}");
        }

        var points = level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)).ToList();
        // The ground: what a player reaches from the way in that opens the most of it; every other way in must be on it.
        var ways = area.Connections.Distinct().Select(c => Poe2Areas.ById(c)).OfType<Poe2Areas.Area>()
            .Select(c => (From: c.Id, At: Poe2Areas.Arrival(c.Hash, exits, objects, Walkable, points)))
            .Append((From: "waypoint", At: Poe2Areas.WaypointArrival(objects, Walkable)))
            .Append((From: "fallback", At: Poe2Areas.Act1.Contains(area) ? null : Poe2Travel.FallbackArrival(objects, exits, Walkable)))
            .Where(w => w.At is not null).Select(w => (w.From, At: w.At!.Value, Reached: Flood(level, w.At.Value, exits, Walkable))).ToList();
        if (ways.Count == 0) return new(area.Id, seed, level.TileHash, [], [.. problems, new("arrival-cut-off", "no way in")], notes);
        var reached = ways.MaxBy(w => w.Reached.Count(c => c)).Reached;
        foreach (var w in ways.Where(w => !reached[w.At.Y * level.Width + w.At.X]))
            problems.Add(new("arrival-cut-off", $"arrival from {w.From} at ({w.At.X}, {w.At.Y}) is cut off ({w.Reached.Count(c => c)} cells)"));

        var things = new List<Thing>();
        void Add(string kind, string name, int x, int y)
        {
            var thing = new Thing(kind, name, x, y, Distance(level, reached, x, y));
            things.Add(thing);
            if (thing.Distance < 0 || thing.Distance > Reach(thing))
                problems.Add(new("out-of-reach", $"{kind} {name} at ({x}, {y}) {(thing.Distance < 0 ? "not reachable" : $"{thing.Distance} cells away")}"));
        }
        // One a quest flag opens is not there at first.
        foreach (var e in exits.Where(e => e.OpenFlag is not null))
            problems.Add(new("opens-later", $"at ({e.GridX}, {e.GridY}) opens with {e.OpenFlag}"));
        foreach (var e in exits)
        {
            var (x, y) = InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, Walkable);
            Add(e.InAreaTarget is null ? "exit" : "way", e.InAreaTarget is { } t ? $"to ({t.X}, {t.Y})" : Poe2Areas.ByHash(e.DestinationHash16)!.Id, x, y);
        }
        // The caravan's way out at each of its stops, by the council ramp.
        if (Poe2Travel.Current is { } caravan && caravan.Town == area.Id)
            foreach (var door in caravan.Stops.Select(s => Poe2Travel.CaravanExit(area, objects, s.Area))
                .OfType<AreaTransitionObjectPoe2>().DistinctBy(d => (d.GridX, d.GridY, d.DestinationHash16)))
            {
                var (x, y) = InstanceSessionPoe2.ExitTrigger(door.GridX, door.GridY, Walkable);
                Add("exit", $"{Poe2Areas.ByHash(door.DestinationHash16)!.Id} (caravan)", x, y);
            }
        var waypoints = objects.Where(o => o.Type.StartsWith("Metadata/MiscellaneousObjects/Waypoint", StringComparison.Ordinal)).ToList();
        foreach (var w in waypoints) Add("waypoint", "", w.X, w.Y);
        if (hasWaypoint && waypoints.Count == 0) problems.Add(new("missing-object", "no waypoint"));
        var spots = table.SpotsOf(area.Id, level.Bosses, objects, points);
        var placed = table.Place(area.Id, objects, spots, new HashSet<string>(), _ => { });
        var standing = placed.Where(o => table.Find(o.Type) is not null).ToList();
        foreach (var b in standing) Add("boss", b.Type.Split('/')[^1], b.X, b.Y);
        // A boss without a spot, unless it is another placed one's next form (the same monster folder: the Putrid Wolf).
        static string Folder(string id) => id[..id.LastIndexOf('/')];
        foreach (var b in table.InArea(area.Id).DistinctBy(b => b.Id).Where(b => standing.All(o => Folder(o.Type) != Folder(b.Id)))) problems.Add(new("missing-object", $"no spot for {b.Name}"));
        foreach (var o in objects.Concat(level.TileNpcs.Select(ToArea)).Concat(level.QuestTiles.Select(ToArea)))
        {
            string kind = o.Type.StartsWith("Metadata/NPC/", StringComparison.Ordinal) ? "npc"
                : Poe2QuestMarkers.Of(o.Type) is not null ? "marker"
                : o.Type.Contains("Quest", StringComparison.Ordinal) || level.QuestTiles.Any(q => q.Type == o.Type) ? "quest"
                : "";
            if (kind.Length > 0) Add(kind, o.Type[(o.Type.LastIndexOf('/') + 1)..], o.X, o.Y);
        }
        return new(area.Id, seed, level.TileHash, things, problems, notes);
    }

    // The seed the Gateway serves in the place of one without a level (ServerLevelsPoe2.PlayableSeed).
    static uint? NextSeed(string area, uint seed)
    {
        for (uint i = 0; i < NextSeeds; i++)
        {
            if (++seed == 0) seed = 1;
            try { Poe2Level.Generate(Poe2.Files(), Poe2.Open().Read, area, seed); return seed; }
            catch (Exception) { }
            finally { Shared.ResetHooks(); }
        }
        return null;
    }

    /// <summary>The cells walked to from <paramref name="start"/>, in-area ways taken once walked to.</summary>
    static bool[] Flood(Poe2Level level, (int X, int Y) start, IReadOnlyList<AreaTransitionObjectPoe2> exits, Func<int, int, bool> walkable)
    {
        var reached = new bool[level.Walk.Length];
        var queue = new Queue<(int X, int Y)>();
        void Visit(int x, int y)
        {
            if (!walkable(x, y) || reached[y * level.Width + x]) return;
            reached[y * level.Width + x] = true;
            queue.Enqueue((x, y));
        }
        var ways = exits.Where(e => e.InAreaTarget is not null)
            .Select(e => (From: InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, walkable), To: e.InAreaTarget!.Value)).ToList();
        Visit(start.X, start.Y);
        while (true)
        {
            while (queue.TryDequeue(out var c))
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (dx == 0 || dy == 0 || (walkable(c.X + dx, c.Y) && walkable(c.X, c.Y + dy))) Visit(c.X + dx, c.Y + dy);
            foreach (var way in ways)
                if (Distance(level, reached, way.From.X, way.From.Y) is >= 0 and <= InstanceSessionPoe2.ExitReach)
                {
                    var (x, y) = InstanceSessionPoe2.ExitTrigger(way.To.X, way.To.Y, walkable);
                    Visit(x, y);
                }
            if (queue.Count == 0) return reached;
        }
    }

    static int Distance(Poe2Level level, bool[] reached, int x, int y)
    {
        for (int r = 0; r <= 60; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx += Math.Abs(dy) == r ? 1 : Math.Max(1, 2 * r))
                    if (x + dx is var cx && y + dy is var cy && cx >= 0 && cy >= 0 && cx < level.Width && cy < level.Height && reached[cy * level.Width + cx]) return r;
        return -1;
    }
}
