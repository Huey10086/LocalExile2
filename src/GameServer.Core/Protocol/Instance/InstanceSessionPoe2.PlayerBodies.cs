using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The walls and the monsters' bodies in the way of a held direction (client 1.0; PORTING-POE2.md, "A held direction" and "Bodies in
// the player's way"). It is a Move the client aims 16 cells ahead and searches a path for every 0.05 s, round walls and every
// monster's body: the player goes round a pillar or a monster, along a crowd's edge, and stands where the search finds no way.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the monsters' bodies stop the player's walk, its paths and the roll. On by default; env
    /// Game_POE2_PLAYER_BODIES=0 turns it off.</summary>
    public bool PlayerBodiesEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_BODIES") != "0";

    /// <summary>Whether the objects that stand in the area and stop the player in the client (checkpoints, the stash, people, chests, crystals,
    /// quest blockers) stop the server's walk of him too, at the same distance: his size and theirs. On by default; env
    /// Game_POE2_STANDING_BODIES=0 turns it off.</summary>
    public bool StandingBodiesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STANDING_BODIES") != "0";

    // The standing objects that are bodies for the player with his flags now (1.0: a blocking type that is not static, 0x1421804c0; its flags
    // 0x1420ea4f0). An opened chest is one still, unless opening destroys it.
    private IEnumerable<Poe2Pathfinder.Body> StandingBodies()
    {
        foreach (var o in _objects)
            if (o.StandingBody is { } keys && o.Present(_questFlags) && Poe2QuestBlocking.Blocks(keys, _questFlags) && !Poe2WoundedMan.IsDead(o))
                yield return new(o.GridX, o.GridY, keys.Size);
        if (Poe2QuestBlocking.Enabled)
            foreach (var b in _heldBlockers)
                if (Poe2QuestBlocking.Blocks(b.Keys, _questFlags)) yield return new(b.GridX, b.GridY, b.Keys.Size);
        foreach (var c in _chests)
            if (c.BodySize > 0 && !(c.Opened && c.OpeningDestroys) && !StillBuried(c)) yield return new(c.GridX, c.GridY, c.BodySize);
    }

    // The largest body of all that can stand here, whatever the flags are now.
    private int LargestStandingBody => _objects.Select(o => o.StandingBody?.Size ?? 0).Concat(_heldBlockers.Select(b => b.Keys.Size))
        .Concat(_chests.Select(c => c.BodySize)).DefaultIfEmpty(0).Max();

    // The player's own body for a walk: Poe2ClientReach.Player.Size, as a constant.
    private const int PlayerSize = 4;

    // The bodies near a cell: the living monsters where their walks have them at `t`, and what stands. The player's own minions are none to him
    // (the path search's filter leaves out what the mover owns).
    // `own`: a monster with its object_size alone (a roll's rule), else with the larger of its two sizes.
    // `pushed`: one on its way after a knockback counts where the push ends (a clip's movement is slower than any push).
    private List<Poe2Pathfinder.Body> BodiesNear((int X, int Y) at, double t, bool pushed = false, bool living = true, bool standing = true, bool own = false)
    {
        var bodies = new List<Poe2Pathfinder.Body>();
        if (!PlayerBodiesEnabled) return bodies;
        if (standing && StandingBodiesOn)
            bodies.AddRange(StandingBodies().Where(b => Math.Abs(b.X - at.X) <= FarGoal && Math.Abs(b.Y - at.Y) <= FarGoal));
        if (standing) bodies.AddRange(OwnWall(t).Where(b => Math.Abs(b.X - at.X) <= FarGoal && Math.Abs(b.Y - at.Y) <= FarGoal));
        for (int j = 0; living && j < _monsters.Count; j++)
        {
            if (!InTheWay(j, t)) continue;
            var c = pushed && _pushedTo.TryGetValue(j, out var push) && t < push.Until ? push.End : _monsterStates[j].Walk.KnownCell(t);
            if (Math.Abs(c.X - at.X) <= FarGoal && Math.Abs(c.Y - at.Y) <= FarGoal) bodies.Add(new(c.X, c.Y, own ? MonsterBody(j).ObjectSize : MonsterBody(j).Size));
        }
        return bodies;
    }

    // Of these, the ones a path from a cell goes round: not one the player stands in already. The client has no way out of a
    // body, but its monster stands where its own walk put it, a cell or more from the server's: there the player may be free.
    // His own Shield Wall stands on the same cells in both and stays: he raises it so near that he is inside its middle segment.
    private List<Poe2Pathfinder.Body> Outside((int X, int Y) from, IReadOnlyList<Poe2Pathfinder.Body> bodies, int size = PlayerSize) =>
        [.. bodies.Where(b => !Poe2Bodies.Blocks(from, size, b) || _shieldWall.Any(o => o.Cell == (b.X, b.Y)))];

    /// <summary>Whether a living monster she stands in on the server still holds her: she comes no nearer to it, and may go round it or away (env
    /// <c>Game_POE2_HELD_AT_MONSTERS=1</c>; off). The client's step check (1.0.1 <c>0x142103880</c>) refuses every step into a body unless the walk's
    /// search began in one, and by walking she never gets into one there: when she is inside here, the monster stands a cell or more elsewhere. Without this
    /// the server walks her through while the client holds her (lab, 29 Dec: 312 of 324 stretches more than 6 cells apart, 180 at most). Off until the monsters stand
    /// where the client has them: in the game a ring that had long run on with her in the client held her here for 7 s, 240 cells apart.</summary>
    public static bool HeldAtMonsters { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELD_AT_MONSTERS") == "1";

    // Of the living ones, those she stands in reach to where she stands.
    private List<Poe2Pathfinder.Body> HoldingHer((int X, int Y) from, List<Poe2Pathfinder.Body> living)
    {
        for (int i = 0; HeldAtMonsters && i < living.Count; i++)
        {
            var b = living[i];
            if (!Poe2Bodies.Blocks(from, PlayerSize, b)) continue;
            long dx = from.X - b.X, dy = from.Y - b.Y;
            living[i] = b with { Size = (int)Math.Sqrt(dx * dx + dy * dy) - PlayerSize };
        }
        return living;
    }

    // What stands round the held walk, as its last search had it.
    private Poe2Pathfinder.Body[] _standingHere = [];

    // The client's step check (d² < (his size + the body's)²) for what stands, where both sides have it on the same cell: the way between two
    // corners of the path can touch a body's edge. Out of one he is inside he goes freely.
    private bool StepRefused((int X, int Y) from, (int X, int Y) to)
    {
        foreach (var body in _standingHere)
            if (Poe2Bodies.Blocks(to, Poe2ClientReach.Player.Size, body) && !Poe2Bodies.Blocks(from, Poe2ClientReach.Player.Size, body)) return true;
        return false;
    }

    /// <summary>Whether a held direction goes round walls as the client's search does. Env Game_POE2_PLAYER_WALLS=0 turns it off: the walk
    /// then slides along them on one axis.</summary>
    public bool SearchesRoundWalls { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_WALLS") != "0";

    /// <summary>Whether her way in a held direction is searched in the client's frames (env <c>Game_POE2_SEARCH_IN_FRAMES</c>; on unless "0"): its timer of
    /// 0.05 s runs out in every second frame of 33 ms, and without a way it asks in every one (its own record, 1,171 searches). A corner can have a way from all
    /// cells but one, so a search between the client's leaves her standing on the server while the client goes on.</summary>
    public static bool SearchInFrames { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SEARCH_IN_FRAMES") != "0";

    // Where a walk in a direction heads from a cell: the waypoints of the client's path to the cell 180 units ahead, none when
    // there is no way. Null: straight on.
    private IReadOnlyList<(int X, int Y)>? HeldWayFrom((int X, int Y) from, (double X, double Y)? within, (double X, double Y) way, double t)
    {
        if (_walkArea is null) return null;
        _standingHere = PlayerBodiesEnabled && StandingBodiesOn ? [.. BodiesNear(from, t, living: false)] : [];
        var living = BodiesNear(from, t, standing: false);
        var bodies = _standingHere.Concat(living).ToList();
        // The cell named last can lie in a body she has just walked out of: searched from there, the way led out of it again and again.
        if (within is var (x, y) && ((int)Math.Round(x), (int)Math.Round(y)) is var here && here != from
            && bodies.Any(b => Poe2Bodies.Blocks(from, PlayerSize, b)) && !bodies.Any(b => Poe2Bodies.Blocks(here, PlayerSize, b))) from = here;
        bodies = [.. _standingHere, .. HoldingHer(from, living)];
        if (SearchesRoundWalls) return Poe2HeldWay.From(_walkArea, _playerWalkable, from, way, bodies, within);
        bodies = Outside(from, bodies);
        if (bodies.Count == 0) return null;
        var goal = Poe2HeldWay.Goal(from, way);
        if (LineCells(from, goal).All(c => !bodies.Any(b => Poe2Bodies.Blocks(c, Poe2ClientReach.Player.Size, b)))) return null;
        var path = PlayerPath(from, goal, bodies);
        return path.Count > 1 ? [.. path.Skip(1)] : [];
    }
}
