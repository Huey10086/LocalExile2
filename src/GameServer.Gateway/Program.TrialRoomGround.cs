using GameServer.Core.Protocol.Instance;

partial class Program
{
    /// <summary>
    /// The trial rooms' places on the ground as the client walks it. <see cref="TrialRoomPlan(GameServer.Data.Terrain.Generation.Poe2Level)"/>
    /// reads them from the bare level, and an object the server sends closes the ground under its model afterwards
    /// (<see cref="Poe2ClosedBySent(string, string, ServerLevelsPoe2.AreaData, IReadOnlyList{ServerObjectPoe2})"/>): the crystals of the first
    /// floor's second room stand in their own closed ground, and a room with an objective nobody can stand on ends the whole trial at its door.
    /// Such a place moves to the nearest cell that is reached from the room's entry; the others stay as they are. The landing by the altar after
    /// the guardian's death lay in the altar's own ground.
    /// </summary>
    internal static ServerLevelsPoe2.AreaData WithTrialRoomsOnOpenGround(ServerLevelsPoe2.AreaData layout)
    {
        if (layout.Sekhemas is null && layout.TrialRooms.Count == 0 || layout.Walkable is not { } walkable) return layout;
        bool Open(int x, int y) => x >= 0 && y >= 0 && x < layout.Width && y < layout.Height && walkable(x, y);
        // The guardian's room and the altar's: a place there that is closed moves to the nearest cell with room to walk away from it.
        (int X, int Y) Free((int X, int Y) at) => Open(at.X, at.Y) ? at : NearestCell(at, c => Open(c.X, c.Y) && Reached(c, Open, 1000).Count >= 1000) ?? at;
        return layout with
        {
            TrialRooms = [.. layout.TrialRooms.Select(r => OnOpenGround(r, Open))],
            Sekhemas = layout.Sekhemas is { } route ? route with { Entry = Free(route.Entry), RewardLanding = Free(route.RewardLanding) } : null
        };
    }

    // The farthest a place moves: the ground a model closes is far smaller, and a place that finds nothing stays and is refused as before.
    private const int TrialPlaceMoves = 24;

    private static (int X, int Y)? NearestCell((int X, int Y) at, Func<(int X, int Y), bool> which)
    {
        var around =
            from dy in Enumerable.Range(-TrialPlaceMoves, 2 * TrialPlaceMoves + 1)
            from dx in Enumerable.Range(-TrialPlaceMoves, 2 * TrialPlaceMoves + 1)
            let far = dx * dx + dy * dy
            where far <= TrialPlaceMoves * TrialPlaceMoves
            orderby far
            select (X: at.X + dx, Y: at.Y + dy);
        foreach (var cell in around) if (which(cell)) return cell;
        return null;
    }

    // What is walked to from a cell, up to so many; no way cuts a closed corner (GridPath).
    private static HashSet<(int X, int Y)> Reached((int X, int Y) from, Func<int, int, bool> open, int enough = int.MaxValue)
    {
        var reached = new HashSet<(int X, int Y)> { from };
        var next = new Queue<(int X, int Y)>([from]);
        while (reached.Count < enough && next.TryDequeue(out var c))
            for (int y = c.Y - 1; y <= c.Y + 1; y++)
            for (int x = c.X - 1; x <= c.X + 1; x++)
                if (open(x, y) && (x == c.X || y == c.Y || open(c.X, y) && open(x, c.Y)) && reached.Add((x, y))) next.Enqueue((x, y));
        return reached;
    }

    private static Poe2TrialRoom OnOpenGround(Poe2TrialRoom room, Func<int, int, bool> open)
    {
        if (NearestCell(room.Entry, c => open(c.X, c.Y)) is not { } entry) return room;
        var reached = Reached(entry, open);
        (int X, int Y) Placed((int X, int Y) at) => reached.Contains(at) ? at : NearestCell(at, reached.Contains) ?? at;
        return room with
        {
            Entry = entry, Centre = Placed(room.Centre), Objectives = [.. room.Objectives.Select(Placed)], Spawns = [.. room.Spawns.Select(Placed)],
            Waypoints = [.. room.Waypoints.Select(Placed)]
        };
    }
}
