namespace GameServer.Data.Terrain.Generation;

/// <summary>DominusEstatePlugin (PoE2 1.0; G5_11 and MapDomicile): the lower floor, the level's third record, follows the
/// upper floor's rooms, the second record's. Both masters' FileGroups name what belongs together: a group
/// "Left_xxxx" / "Right_xxxx" holds the "/Upper_…" and "/Lower_…" rooms (.arm) of one projection key, its last four
/// characters, one per side of the room.</summary>
sealed class EstatePlugin(TerrainCache files, LevelRandom rng, List<string> notes)
{
    /// <summary>The .arm files of the groups whose path has <paramref name="part"/>, in file order, with their group's key
    /// (null when its name does not end in four characters).</summary>
    static IEnumerable<(string Path, string? Key)> Rooms(Dictionary<string, IReadOnlyList<string>> groups, string part)
    {
        foreach (var (name, paths) in groups)
        {
            if (!name.StartsWith("Left_", StringComparison.Ordinal) && !name.StartsWith("Right_", StringComparison.Ordinal)) continue;
            string suffix = name[(name.LastIndexOf('_') + 1)..];
            foreach (var path in paths)
                if (path.EndsWith(".arm", StringComparison.Ordinal) && path.Contains(part, StringComparison.Ordinal))
                    yield return (path, suffix.Length == 4 ? suffix : null);
        }
    }

    /// <summary>A projection key as orientation <paramref name="o"/> turns the room: a mirror swaps its second and last
    /// character, a turn moves them round.</summary>
    internal static string Turn(string key, int o)
    {
        char[] b = [.. key];
        if (o is >= 4 and <= 7) (b[1], b[3]) = (b[3], b[1]);
        return new string([.. Enumerable.Range(0, 4).Select(i => b[(i - o) & 3])]);
    }

    /// <summary>Per orientation (0 to 8), which end of the room its corner is (<c>0x1433bcfb0</c>).</summary>
    static readonly (int A, int B, int C)[] Corners =
        [(0, 1, 1), (1, 0, 1), (0, 0, 0), (1, 1, 0), (0, 0, 1), (1, 0, 0), (0, 1, 0), (1, 1, 1), (0, 1, 1)];

    /// <summary><c>0x142286360</c>, before the lower floor's layout: for each upper room of a group, the graph's first node
    /// within 13 tiles of its cell, when it has no tag, keeps to the room's size (<c>0x1422867e0</c>); without one the cell
    /// gets a "template" node of that size. The graph is turned already, as the upper rooms are.</summary>
    public void Graph(TileGraph graph, int orientation, DungeonMap upper, Dictionary<string, IReadOnlyList<string>> upperGroups)
    {
        var projected = Rooms(upperGroups, "/Upper_").Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in upper.Rooms)
        {
            if (p.Room is not { } room || !projected.Contains(room.Path)) continue;
            var (w, h) = (orientation & 1) != 0 && orientation < 8 ? (p.Height, p.Width) : (p.Width, p.Height);
            int[] ends = [w - 1, 0, h - 1, 0];
            var c = Corners[Math.Min(orientation, 8)];
            // A dungeon graph's cells are 23 of its node units.
            int x = 23 * (p.X + ends[2 * c.A + c.B]) + 11, y = 23 * (p.Y + ends[(c.A == 0 ? 2 : 0) + c.C]) + 11;
            var node = graph.Nodes.Find(n => (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y) < 169);
            if (node is { Tag.Length: not 0 }) continue;
            if (node is null) graph.Nodes.Add(node = new GraphNode { X = x, Y = y, Descriptions = ["template"] });
            node.Descriptions.Add($"size:{p.Width}x{p.Height}");
            notes.Add($"estate: {Path.GetFileName(room.Path)} above {node}");
        }
    }

    /// <summary><c>0x142286b80</c>, after the lower floor's layout: each upper room of a group draws one of the lower rooms
    /// whose key, turned, is its own and whose doors are too (<c>0x1422877a0</c>: <c>Next(count)</c>); it replaces the
    /// room below.</summary>
    public void Project(DungeonMap upper, DungeonMap lower, Dictionary<string, IReadOnlyList<string>> upperGroups,
        Dictionary<string, IReadOnlyList<string>> lowerGroups)
    {
        if (upper.Width != lower.Width || upper.Height != lower.Height)
            throw new InvalidOperationException("DominusEstate upper and lower floor RoomLayouts are not the same size");
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, key) in Rooms(upperGroups, "/Upper_"))
            if (key is not null) keys[path] = key;
        var byKey = new Dictionary<string, List<(DungeonRoom Room, int Orientation)>>();
        foreach (var (path, key) in Rooms(lowerGroups, "/Lower_"))
        {
            if (key is null) continue;
            var room = DungeonRoomSet.Parse(files, path, 1, 0xff) ?? throw new FileNotFoundException(path);
            for (int o = 0; o < 8; o++)
            {
                string turned = Turn(key, o);
                if (!byKey.TryGetValue(turned, out var list)) byKey[turned] = list = [];
                list.Add((room, o));
            }
        }
        foreach (var p in upper.Rooms)
        {
            if (p.Room is not { } room || p.Orientation > 7 || !keys.TryGetValue(room.Path, out var own)) continue;
            string key = Turn(own, p.Orientation);
            if (!byKey.TryGetValue(key, out var rooms))
                throw new InvalidOperationException($"Failed to find any lower floor rooms for {room.Path} with ProjectionKey {key}");
            if (lower[p.X, p.Y] < 2) throw new InvalidOperationException($"No lower floor room placed at ({p.X}, {p.Y}) to project {room.Path} on");
            var below = lower.RoomAt(lower[p.X, p.Y]);
            if ((below.X, below.Y, below.Width, below.Height) != (p.X, p.Y, p.Width, p.Height))
                throw new InvalidOperationException($"Cannot project {room.Path} to ({p.X}, {p.Y}) because the lower room not aligned to the upper floor");
            var fitting = rooms.Where(c => Fits(c.Room, c.Orientation, p, lower.Directional)).ToList();
            if (fitting.Count == 0)
                throw new InvalidOperationException($"Failed to find any suitable lower floor rooms for {room.Path} with ProjectionKey {key}");
            var (pick, orientation) = fitting[(int)rng.Next((uint)fitting.Count)];
            (below.Room, below.Orientation) = (pick, orientation);
            below.Flags |= 1;
            notes.Add($"estate: {Path.GetFileName(room.Path)} o{p.Orientation} at ({p.X}, {p.Y}) over {Path.GetFileName(pick.Path)} o{orientation}");
        }
    }

    /// <summary>The room turned has the upper room's size and doors: each of its door type and height, or a type that can
    /// end (.et +0x48 flag 0x10) where the upper room has none.</summary>
    bool Fits(DungeonRoom room, int orientation, DungeonPlacement p, Func<string, bool> directional)
    {
        var (w, h) = (orientation & 1) != 0 ? (room.Height, room.Width) : (room.Width, room.Height);
        if (w != p.Width || h != p.Height) return false;
        var exits = DungeonRoomSet.TurnExits(room.Exits, room.Width, room.Height, orientation, directional);
        if (exits.Length != p.Exits.Length) return false;
        for (int i = 0; i < exits.Length; i++)
        {
            if (exits[i].Height != p.Exits[i].Height) return false;
            if (string.Equals(exits[i].Type, p.Exits[i].Type, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Exits[i].Type is not null || files.Edge(exits[i].Type) is not { CanEnd: true }) return false;
        }
        return true;
    }
}
