namespace GameServer.Core.World;

/// <summary>
/// The player's walk while a direction is held (PORTING-POE2.md, "A held direction"): a Move the client aims 180 units ahead of
/// his cell, searched anew every 0.05 s, round walls and monsters' bodies together. He walks from
/// waypoint to waypoint until the next search, and stands while the search gives none.
/// </summary>
public static class Poe2HeldWay
{
    /// <summary>The client's path for the player, his own first (0x1421c1fc0): the older search has no limit for him.
    /// <paramref name="open"/> closes more of the ground (quest gates, checkpoints), <paramref name="within"/> is where he is inside his
    /// cell while he walks, <paramref name="size"/> his body where it is not a walk's (a roll).</summary>
    public static Poe2Pathfinder.Result Path(Poe2Pathfinder.Area area, Func<int, int, bool>? open, (int X, int Y) from, (int X, int Y) goal,
        IReadOnlyList<Poe2Pathfinder.Body> bodies, (double X, double Y)? within = null, int? size = null)
    {
        var ground = open is null ? area
            : new Poe2Pathfinder.Area(area.Width, area.Height, (x, y) => open(x, y) ? area.Walk(x, y) : 0, area.LargestBody);
        return Poe2Pathfinder.Find(ground, from, goal, 0, size ?? Poe2ClientReach.Player.Size, bodies, monster: false,
            fallback: (a, s, g, own, bodySize, b, coarse) => Poe2Pathfinder.Older(a, s, g, own, bodySize, b, coarse, -1),
            within: within, player: true);
    }

    /// <summary>The cell a direction (a unit vector) held in a cell aims at.</summary>
    public static (int X, int Y) Goal((int X, int Y) from, (double X, double Y) way) =>
        (from.X + (int)Math.Floor(way.X * MonsterWalk.DirectionLength * MonsterWalk.UnitsToCells),
         from.Y + (int)Math.Floor(way.Y * MonsterWalk.DirectionLength * MonsterWalk.UnitsToCells));

    /// <summary>Where he heads from a cell: the path's waypoints after that cell, none when there is no way. With nothing in the way that is
    /// the aimed cell, whose whole numbers turn the way by up to a few degrees: (-22, 179) walks along (-3, 16). Null: straight on, he is
    /// off the open ground, where no search starts, and walks freely until he is back on it.</summary>
    public static IReadOnlyList<(int X, int Y)>? From(Poe2Pathfinder.Area area, Func<int, int, bool>? open, (int X, int Y) from, (double X, double Y) way,
        IReadOnlyList<Poe2Pathfinder.Body> bodies, (double X, double Y)? within = null)
    {
        bool Open((int X, int Y) c) => open?.Invoke(c.X, c.Y) ?? area.Walk(c.X, c.Y) > 0;
        if (!Open(from)) return null;
        var goal = Goal(from, way);
        if (Poe2Projectiles.LineCells(from, goal).Prepend(from)
            .All(c => Open(c) && !bodies.Any(b => Poe2Bodies.Blocks(c, Poe2ClientReach.Player.Size, b)))) return [goal];
        var path = Path(area, open, from, goal, bodies, within).Waypoints;
        return path.Count > 1 ? [.. path.Skip(1)] : [];
    }
}
