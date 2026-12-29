using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What a Flame Wall adds to a projectile that passes through it: the wall's second stat set
/// (FlameWallProjectileBuffPlayer) at the gem's level, the lightning only of a wall that consumed a Lightning Infusion.</summary>
public sealed record FlameWallAddedPoe2((int Minimum, int Maximum) Fire, (int Minimum, int Maximum) Lightning)
{
    public const string Set = "FlameWallProjectileBuffPlayer";

    internal static FlameWallAddedPoe2? Of(SkillCastPoe2 cast, bool infused)
    {
        int set = cast.Effect?.Sets is { } sets ? sets.ToList().FindIndex(s => s.Id == Set) : -1;
        if (set < 0 || cast.LevelSet(set) is not { } level) return null;
        int Of(string stat) => level.Stats.GetValueOrDefault(stat);
        return new(level.Damage.GetValueOrDefault("fire"), infused
            ? (Of("flame_wall_minimum_added_lightning_damage_to_add_to_projectile"), Of("flame_wall_maximum_added_lightning_damage_to_add_to_projectile")) : default);
    }

    /// <summary>As added damage of the hit's calculators (the client's names are firewall_ and flame_wall_projectile_minimum_added_...,
    /// which only its list of conditional stats 0x1427aaca0 knows: that they count as any other added damage is inferred).</summary>
    internal void AddTo(Dictionary<string, int> stats)
    {
        foreach (var (type, range) in new[] { ("fire", Fire), ("lightning", Lightning) })
        {
            stats[$"global_minimum_added_{type}_damage"] = stats.GetValueOrDefault($"global_minimum_added_{type}_damage") + range.Minimum;
            stats[$"global_maximum_added_{type}_damage"] = stats.GetValueOrDefault($"global_maximum_added_{type}_damage") + range.Maximum;
        }
    }
}

/// <summary>
/// "Any Projectiles fired through the wall by you and Allies deal added Fire damage." In the client a projectile that touches a
/// piece of the wall (0x141cfb500: an object with the state firewall_action_id) takes the wall's action on when it is of the wall's
/// team and has none yet (+0x5f0), so a second wall adds nothing; it keeps it to its end, and what it forks into has it too
/// (the copy, 0x141cf23f0). The damage itself is the server's.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Firewall.ot: object_size 3.
    private const int FlameWallPieceSize = 3;

    // A wall for the projectiles: its pieces with the time each came up, and when it went out.
    internal sealed class FlameWallGate(FlameWallAddedPoe2 added, double until)
    {
        public FlameWallAddedPoe2 Added => added;
        public double Until = until;
        public List<((int X, int Y) Cell, double Since)> Pieces { get; } = [];
    }

    // The walls that burn and those of the last seconds: a spell's flight is known before, its hits ask later which wall it met.
    internal readonly List<FlameWallGate> _flameGates = [];
    private const double FlameGateKeptSeconds = 20;

    // What the wall adds to the projectile whose hit is dealt.
    private FlameWallAddedPoe2? _wallAdded;

    private FlameWallAddedPoe2? FlameWallAt((int X, int Y) cell, int collisionRadius, double at)
    {
        foreach (var gate in _flameGates)
            if (at < gate.Until && gate.Pieces.Any(p => p.Since <= at && Poe2Projectiles.Touches(cell, collisionRadius, p.Cell, FlameWallPieceSize))) return gate.Added;
        return null;
    }

    // The first wall the first `steps` cells of a flight met.
    private FlameWallAddedPoe2? FlameWallMet(IReadOnlyList<(double At, (int X, int Y) Cell)> trail, int steps, int collisionRadius)
    {
        if (_flameGates.Count == 0) return null;
        for (int k = 0; k < steps; k++)
            if (FlameWallAt(trail[k].Cell, collisionRadius, trail[k].At) is { } added) return added;
        return null;
    }

    // A spell projectile's hit (or its explosion) after the first `steps` cells of its flight.
    private IEnumerable<byte[]> WithFlameWall(SpellCast c, ProjectileContinuationPoe2 state, int steps, Func<IEnumerable<byte[]>> hit)
    {
        if (CoatMet(state.Trail, steps) is int coat && _coat is null) return WithCoat(coat, () => WithFlameWall(c, state, steps, hit));
        var added = FlameWallMet(state.Trail, steps, ProjectileCollisionRadius(c.Def));
        var barrier = BarrierMet(state.Trail, steps, ProjectileCollisionRadius(c.Def));
        var outer = (_wallAdded, _energised, _hitClone);
        (_wallAdded, _energised, _hitClone) = (added ?? _wallAdded, barrier ?? _energised, state.Clone);
        try { return [.. hit()]; }
        finally { (_wallAdded, _energised, _hitClone) = outer; }
    }

    // An attack's projectile takes the wall's damage on: its use's damage is made again with it.
    private static void TakeFlameWall(SkillProjectile p, FlameWallAddedPoe2 added)
    {
        p.FlameWalled = true;
        if (p.Use?.Walled is not { } walled) return;
        var use = walled(added) with { Coat = p.Use.Coat };
        var (before, after) = (p.Use.Damage(p.Set), use.Damage(p.Set));
        // A copy's share stays (InstanceSessionPoe2.Storms.cs).
        double share = before.Maximum > 0 ? p.Maximum / (double)before.Maximum : 1;
        (p.Minimum, p.Maximum, p.Use) = ((int)Math.Round(after.Minimum * share), (int)Math.Round(after.Maximum * share), use);
    }

    // An ally's shot from `from` that is at `to` now, rolled. As the added damage of the presence (PresenceAddedDamage), ours: the
    // whole of it counts and it keeps the hit's own element.
    private int FlameWallAddedToShot(Minion m, (int X, int Y) from, (int X, int Y) to, double now)
    {
        // The Storm Mage's Arc is no projectile.
        if (_flameGates.Count == 0 || !m.Ranged || m.Monster.VarietyId.Contains("SkeletonStormMage", StringComparison.Ordinal)) return 0;
        var cells = Poe2Projectiles.LineCells(from, to);
        var trail = cells.Select((cell, k) => (now - (cells.Count - 1 - k) / MinionShotCellsPerSecond, cell)).ToList();
        return FlameWallMet(trail, trail.Count, Poe2Spells.BaseProjectileCollisionRadius) is { } added ? RollFlames(added) : 0;
    }

    private int RollFlames(FlameWallAddedPoe2 added) => Roll(added.Fire) + (added.Lightning.Maximum > 0 ? Roll(added.Lightning) : 0);
}
