using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Voltaic Barrier: "Spend Runic Ward to raise a pair of electrified pylons in front of you which project a wall of electricity between them,
/// damaging and Electrocuting enemies caught between them. Projectiles you fire through the wall become energised, and Trigger Voltaic Beam on Hit."
/// Read in the client's action of 1.0.1 (class VoltaicBarrier, vtable 0x1436c99a0):
/// <list type="bullet">
/// <item>The wall stands where it was aimed at, at most 40 cells ahead and not behind a wall (0x141da3a25). Its pylons are half the area radius,
/// in cells, to either side of that place, or as far as the ground goes (0x141da4cf5).</item>
/// <item>Fortress: a pylon for each 6 cells of the area radius, at least 5, on a circle of that radius round the place, from the player's facing on
/// (0x141da47d5). Ahn's Citadel: from 12 cells ahead of the player on, twice the area radius long, the pylons 30 cells apart and two
/// more (0x141da3f7c); more fissures fan out up to 30 degrees to either side.</item>
/// <item>From 0.3 seconds on and each voltaic_barrier_damage_interval_ms all within 4 cells of a line between two pylons are hit once (0x141da3190, 0x141da3ebe).
/// One barrier stands at a time (0x141da3d9f).</item>
/// <item>A Voltaic Beam goes from the enemy hit to 3 more within its area, and chains on (0x141da6270, as Lightning Arrow's).</item>
/// </list>
/// Inferred: an energised projectile triggers with each enemy it hits, not with its explosion; a projectile passes the wall when it touches the line;
/// a line that blocked ground cuts is a wall as far as that ground. Ours: the fissure runs straight and does not branch (the client's bends by rolls
/// that were not read). Open: the beams are not drawn, and the pylons were not seen in the real client.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VoltaicBarrierEffect = "VoltaicBarrierPlayer", VoltaicBeamEffect = "VoltaicBarrierTriggeredChainLightningPlayer",
        VoltaicBeamTargets = "voltaic_barrier_trigger_maximum_number_of_extra_targets", BarrierLimit = "voltaic_barrier_active_actions_limit";

    /// <summary>The pylon's object type.</summary>
    public const string VoltaicPylon = "Metadata/Effects/Spells/supports/RunicSupports/CracklingBarrier/wall_segment";

    private const double BarrierReach = 40, BarrierHalfWidth = 4, BarrierFirstHit = 0.3, FissureStart = 12, FissurePylons = 30, FissureFan = Math.PI / 6;
    private const int BarrierShortest = 4;

    private sealed record VoltaicWall(AttackUse Use, IReadOnlyList<((int X, int Y) A, (int X, int Y) B)> Lines, double From, double Until)
    {
        public double Until { get; set; } = Until;
        public List<uint> Objects { get; } = [];
        public bool Near((double X, double Y) p, double cells) => Lines.Any(l => SpellSegmentDistance(p, l.A, l.B) <= cells);
    }

    // Those that stand and those of the last seconds: a spell's hits ask later which wall its flight met.
    private readonly List<VoltaicWall> _barriers = [];

    // The barrier the spell projectile whose hit is dealt has passed.
    private AttackUse? _energised;

    /// <summary>The lines between the pylons of the barriers that stand.</summary>
    public IReadOnlyList<((int X, int Y) A, (int X, int Y) B)> VoltaicLines(double now) { lock (_lock) return [.. _barriers.Where(b => now < b.Until).SelectMany(b => b.Lines)]; }

    private bool AddVoltaicBarrier(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (use.Gem.Effect.Id != VoltaicBarrierEffect) return false;
        Schedule(contact, t =>
        {
            var player = Walk.Cell(t);
            (double X, double Y) way = (from.X + aim.X - player.X, from.Y + aim.Y - player.Y);
            double far = Math.Sqrt(way.X * way.X + way.Y * way.Y);
            way = far > 0 ? (way.X / far, way.Y / far) : (1, 0);
            _barriers.RemoveAll(b => b.Until < t - FlameGateKeptSeconds);
            var standing = _barriers.Where(b => t < b.Until).ToList();
            int allowed = Math.Max(1, use.Value(0, BarrierLimit) + use.Modifiers.Stat(BarrierLimit));
            foreach (var old in standing.Take(standing.Count - allowed + 1)) DropBarrier(old, t);
            var wall = new VoltaicWall(use, BarrierLines(use, player, way, OnGround(player, way, Math.Min(far, BarrierReach))), t,
                t + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier);
            _barriers.Add(wall);
            foreach (var cell in wall.Lines.SelectMany(l => new[] { l.A, l.B }).Distinct())
            {
                if (!SkillObjectPoe2.Enabled) break;
                var (id, create) = SpawnObject(VoltaicPylon, new SkillObjectPoe2(VoltaicPylon, cell.X, cell.Y)
                {
                    States = new Dictionary<string, int>
                    {
                        ["parent_gameobject_id"] = (int)PlayerId, ["voltaic_barrier_action_id"] = (int)use.Sequence, ["voltaic_barrier_detach_id"] = InstanceSkillsPoe2.FirstDetachedClone,
                    },
                }.Blob(), t);
                wall.Objects.Add(id);
                _stormMessages.Add(create);
            }
            Schedule(wall.Until, at => { DropBarrier(wall, at); return []; });
            Schedule(t + BarrierFirstHit, at => BarrierStrikes(wall, at));
            return [];
        }, cancellable: true);
        return true;
    }

    // The last open cell on a straight way.
    private (int X, int Y) OnGround((int X, int Y) from, (double X, double Y) way, double cells)
    {
        var last = from;
        for (double d = 1; ; d++)
        {
            double at = Math.Min(d, cells);
            (int X, int Y) cell = ((int)(from.X + way.X * at), (int)(from.Y + way.Y * at));
            if (!WalkableCell(cell.X, cell.Y)) return last;
            last = cell;
            if (at >= cells) return last;
        }
    }

    private List<((int X, int Y) A, (int X, int Y) B)> BarrierLines(AttackUse use, (int X, int Y) player, (double X, double Y) way, (int X, int Y) centre)
    {
        int radius = (int)(use.Value(0, "active_skill_base_area_of_effect_radius") * use.Modifiers.RadiusMultiplier);
        double facing = Math.Atan2(way.Y, way.X);
        var lines = new List<((int X, int Y) A, (int X, int Y) B)>();
        if (use.Modifiers.Stat("wall_is_created_along_a_fissure_instead") != 0)
        {
            int count = Math.Max(1, FissureCount(stat => use.Value(0, stat), use.Modifiers, use.Sequence, PlayerId));
            for (int k = 0; k < count; k++)
            {
                double turn = facing + (count == 1 ? 0 : (2.0 * k / (count - 1) - 1) * FissureFan);
                (double X, double Y) along = (Math.Cos(turn), Math.Sin(turn));
                (int X, int Y) start = ((int)(player.X + along.X * FissureStart), (int)(player.Y + along.Y * FissureStart));
                var end = OnGround(start, along, 2 * radius - FissureStart);
                int parts = (int)(Distance(start, end) / FissurePylons) + 1;
                (int X, int Y) At(int n) => (start.X + (end.X - start.X) * n / parts, start.Y + (end.Y - start.Y) * n / parts);
                for (int n = 0; n < parts; n++) lines.Add((At(n), At(n + 1)));
            }
        }
        else if (use.Modifiers.Stat("wall_is_created_in_a_circle_instead") != 0)
        {
            int pylons = Math.Max(5, radius / 6);
            (int X, int Y) At(int n) => (centre.X + (int)(radius * Math.Cos(facing + n * 2 * Math.PI / pylons)), centre.Y + (int)(radius * Math.Sin(facing + n * 2 * Math.PI / pylons)));
            for (int n = 0; n < pylons; n++) lines.AddRange(OpenParts(centre, At(n), At((n + 1) % pylons)));
        }
        else
            lines.Add((OnGround(centre, (-way.Y, way.X), radius / 2.0), OnGround(centre, (way.Y, -way.X), radius / 2.0)));
        return lines;
    }

    // What of a line is over open ground that the middle sees, each part longer than 4 cells.
    private IEnumerable<((int X, int Y) A, (int X, int Y) B)> OpenParts((int X, int Y) centre, (int X, int Y) a, (int X, int Y) b)
    {
        int steps = Math.Max(1, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)));
        (int X, int Y) At(int n) => (a.X + (int)Math.Round((b.X - a.X) * n / (double)steps), a.Y + (int)Math.Round((b.Y - a.Y) * n / (double)steps));
        int from = -1;
        for (int n = 0; n <= steps + 1; n++)
        {
            bool open = n <= steps && At(n) is var c && WalkableCell(c.X, c.Y) && ChainLineClear(centre, c);
            if (open) { if (from < 0) from = n; continue; }
            if (from >= 0 && n - from > BarrierShortest) yield return (At(from), At(n - 1));
            from = -1;
        }
    }

    private List<byte[]> BarrierStrikes(VoltaicWall wall, double now)
    {
        var sent = new List<byte[]>();
        if (now >= wall.Until || _playerLife <= 0) return sent;
        var (min, max) = wall.Use.Damage(0);
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && wall.Near(MonsterPosition(i, now), BarrierHalfWidth + MonsterBody(i).TargetingSize))
                sent.AddRange(HitMonster(i, min, max, 0, MonsterCell(i, now), melee: false, now, wall.Use, 0));
        Schedule(now + Math.Max(0.05, wall.Use.Value(0, "voltaic_barrier_damage_interval_ms") / 1000.0), at => BarrierStrikes(wall, at));
        return sent;
    }

    private void DropBarrier(VoltaicWall wall, double now)
    {
        wall.Until = Math.Min(wall.Until, now);
        foreach (uint id in wall.Objects) _stormMessages.Add(RemoveWorldObject(id));
        wall.Objects.Clear();
    }

    private AttackUse? BarrierAt((int X, int Y) cell, int collisionRadius, double at) =>
        _barriers.FirstOrDefault(b => b.From <= at && at < b.Until && b.Near(cell, collisionRadius + 0.5))?.Use;

    private AttackUse? BarrierMet(IReadOnlyList<(double At, (int X, int Y) Cell)> trail, int steps, int collisionRadius)
    {
        for (int k = 0; _barriers.Count > 0 && k < steps; k++)
            if (BarrierAt(trail[k].Cell, collisionRadius, trail[k].At) is { } use) return use;
        return null;
    }

    // An energised projectile has hit the i-th monster.
    private IEnumerable<byte[]> VoltaicBeams(AttackUse barrier, int i, (int X, int Y) point, double now) =>
        SecondEffect(barrier.SkillId, VoltaicBeamEffect) is { } gem && TriggeredUse(barrier.SkillId, gem, now) is { } beam ? ChainingBeams(beam, 0, point, i, now) : [];
}
