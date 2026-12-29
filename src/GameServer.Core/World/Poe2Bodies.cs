namespace GameServer.Core.World;

/// <summary>
/// How the PoE2 client's code keeps a mover off the bodies it counts (Steam build 26744644; PORTING-POE2.md, "Monster
/// bodies on the client"). There is no separation steering and no push between monsters: a body is a whole-cell disc, and
/// <list type="bullet">
/// <item>the path search stamps every other body as a ring of walls (<see cref="Poe2Pathfinder"/>; the filter
/// <c>0x141ee0180</c>);</item>
/// <item>the Positioned walk refuses a step into a cell inside another body (<see cref="Blocks"/>): the walk loop
/// <c>0x141dea180</c> checks each cell the stepper (<c>0x141ed72b0</c>) enters with <c>0x141dea740</c>, which looks for
/// bodies round it (<c>0x141dfdb80</c> → per 23-cell tile <c>0x141e00b30</c> → <c>0x141deb190</c>) and stops the object
/// with reason 3 when one is found that it may not push aside.</item>
/// </list>
/// Who counts, by the code: a tile entry of category 0 (a `blocking` object, Monster.ot and Character.ot; the insert
/// <c>0x141d11e40</c>) whose Positioned team word (<c>+0x1e0</c>) has the mover's bit 15 (the team table
/// <c>0x142f1cc20</c> is asked only when the bit differs), so every monster is a body to every other. Client 1.0 does the
/// same (<c>0x1420f4710</c>, <c>0x1421168a0</c>, <c>0x1420f5210</c>) and could push a body whose pushiness is 10 below
/// the mover's (<c>0x1420fb150</c>), but only in an area whose 0x1e message sets the pushing bit (the third of its flag
/// bytes, bit 7 → world <c>+0xd8</c>); ours does not, so every body stops the mover. The NoCollisionCallback (<c>0x141dd9945</c>) that lets a walk pass
/// through bodies is only for an object whose Player component has <c>+0x3e4</c> set or whose Pathfinding has
/// <c>+0x53d</c> set, which the Actor copies from the stat virtual_phase_through_objects (client key 0x10a2, Stats row
/// 4257; <c>0x141e68bb0</c>, <c>0x141e691cf</c>): a phasing monster would pass through every body.
/// </summary>
public static class Poe2Bodies
{
    /// <summary>An Ice Crystal's pushiness: FrostWallBase.ot pushiness_size 4, times ten as the client reads it (0x1420ed330).</summary>
    public const int IceCrystalPushiness = 40;

    /// <summary>Whether a mover of this pushiness (MonsterVarieties) pushes an Ice Crystal aside, which breaks it: more than 9 above the
    /// crystal's (0x1420fb150).</summary>
    public static bool PushesIceCrystals(int pushiness) => pushiness > IceCrystalPushiness + 9;

    /// <summary>
    /// Whether a mover of <paramref name="moverSize"/> (Positioned max(object_size, secondary_object_size)) may not step
    /// into <paramref name="cell"/> because of <paramref name="body"/>: d² &lt; (mover size + body size)², whole cells
    /// (<c>0x141e00b30</c>: max(body max size + mover size + 1, 1) − 1, squared; the cell is the one stepped into, the
    /// body's own <c>+0x444</c>).
    /// </summary>
    public static bool Blocks((int X, int Y) cell, int moverSize, Poe2Pathfinder.Body body)
    {
        int reach = Math.Max(body.Size + moverSize + 1, 1) - 1;
        long dx = cell.X - body.X, dy = cell.Y - body.Y;
        return dx * dx + dy * dy < (long)reach * reach;
    }

    /// <summary>Whether any of <paramref name="bodies"/> <see cref="Blocks"/> the cell.</summary>
    public static bool Blocked((int X, int Y) cell, int moverSize, IReadOnlyList<Poe2Pathfinder.Body> bodies)
    {
        for (int k = 0; k < bodies.Count; k++) if (Blocks(cell, moverSize, bodies[k])) return true;
        return false;
    }

    /// <summary>
    /// The part of <paramref name="path"/> (waypoints, start first) the client walks before a step is refused: each
    /// segment is stepped cell by cell as the Positioned stepper does (<see cref="Poe2Projectiles.LineCells"/>), and the
    /// first cell that a body <see cref="Blocks"/> ends the walk on the cell before it (reason 3, <c>0x141deadc1</c>; the
    /// object stands until its Actor re-paths). Returns <paramref name="path"/> itself when nothing blocks.
    /// <para><paramref name="wayOut"/>: the walk's search began inside a body or on ground too narrow for the mover. The client
    /// then lets it step through bodies until the first cell that is free of them all (Positioned <c>+0x1e4</c> bit 2: set by
    /// MoveTo's search at <c>0x1421ffd6c</c> when the older search says so (<c>0x1421bd45e</c>) and there is a path; asked and
    /// cleared by the step check, <c>0x1420f4fd1</c>–<c>0x1420f5110</c>). Without it a start inside a body can only step into cells
    /// outside every body.</para>
    /// </summary>
    public static IReadOnlyList<(int X, int Y)> WalkUntilBlocked(IReadOnlyList<(int X, int Y)> path, int moverSize,
        IReadOnlyList<Poe2Pathfinder.Body> bodies, bool wayOut = false)
    {
        if (path.Count < 2 || bodies.Count == 0) return path;
        var cur = path[0];
        for (int k = 1; k < path.Count; k++)
        {
            foreach (var cell in Poe2Projectiles.LineCells(cur, path[k]))
            {
                bool blocked = Blocked(cell, moverSize, bodies);
                if (!blocked) wayOut = false;
                else if (!wayOut)
                {
                    var walked = new List<(int X, int Y)>(k + 1);
                    for (int j = 0; j < k; j++) walked.Add(path[j]);
                    if (cur != walked[^1]) walked.Add(cur);
                    return walked;
                }
                cur = cell;
            }
        }
        return path;
    }
}
