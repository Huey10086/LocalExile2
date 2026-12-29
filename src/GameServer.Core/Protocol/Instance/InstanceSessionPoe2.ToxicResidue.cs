using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Toxic Residue: "causing them to apply a Poison coating to Projectiles fired by you or your Allies that pass through the cloud. Coated
/// Projectiles Poison on Hit", with support_toxic_residue_poison_effect_+%_final. In the client the coat is a stat of the projectile, and one that is
/// not 0 makes its hit poison as global_poison_on_hit does (0x1427d7b30, build 27643583). A projectile keeps its first coat, as a
/// Flame Wall's action (inferred). The clouds of grenades, arrows and corpses are asked; which cloud a projectile met is known by its flight.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ResidueStat = "support_poison_gas_clouds_applies_residue_to_projectile", ResidueEffect = "support_toxic_residue_poison_effect_+%_final";

    /// <summary>Whether Toxic Residue's more poison effect is the coated projectile's alone, not the cloud's own poison too: on unless
    /// <c>Game_POE2_RESIDUE_COATS_ONLY=0</c>. The client's calculator of a skill's poison effect does not read the stat (build 27643583:
    /// nothing loads it, where Deadly Poison's is read at 0x14279de1d).</summary>
    public static bool ResidueCoatsOnly { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RESIDUE_COATS_ONLY") != "0";

    // A cloud that coats, kept a while after its end: a spell's flight is known before, its hits ask later.
    private sealed record Residue((int X, int Y) Cell, Func<double, double> Radius, double Since, Func<double, bool> Stands, int Effect) { public double? Ended { get; set; } }

    private readonly List<Residue> _residues = [];

    // More poison effect of the coated projectile whose hit is dealt (percent); null: it has no coat.
    private int? _coat;

    private void AddResidue(SkillModifiers m, (int X, int Y) cell, Func<double, double> radius, double now, double until, Func<double, bool> stands)
    {
        _residues.RemoveAll(r => r.Ended is { } ended && now > ended + FlameGateKeptSeconds);
        if (m.Stat(ResidueStat) == 0) return;
        var residue = new Residue(cell, radius, now, stands, m.Stat(ResidueEffect));
        _residues.Add(residue);
        Schedule(until, t => { residue.Ended ??= t; return []; });
    }

    private void EndResidues(double now)
    {
        foreach (var r in _residues) if (r.Ended is null && !r.Stands(now)) r.Ended = now;
    }

    private int? CoatAt((int X, int Y) cell, double at)
    {
        foreach (var r in _residues)
            if (at >= r.Since && !(at >= r.Ended) && Distance(cell, r.Cell) <= r.Radius(at)) return r.Effect;
        return null;
    }

    private int? CoatMet(IReadOnlyList<(double At, (int X, int Y) Cell)> trail, int steps)
    {
        if (_residues.Count == 0) return null;
        for (int k = 0; k < steps; k++)
            if (CoatAt(trail[k].Cell, trail[k].At) is { } coat) return coat;
        return null;
    }

    private IEnumerable<byte[]> WithCoat(int? coat, Func<IEnumerable<byte[]>> hit)
    {
        if (coat is null) return hit();
        var outer = _coat;
        _coat = coat;
        try { return [.. hit()]; }
        finally { _coat = outer; }
    }

    // The coat of an ally's shot from `from` that is at `to` now.
    private int? ShotCoat(Minion m, (int X, int Y) from, (int X, int Y) to, double now)
    {
        if (_residues.Count == 0 || !m.Ranged || m.Monster.VarietyId.Contains("SkeletonStormMage", StringComparison.Ordinal)) return null;
        var cells = Poe2Projectiles.LineCells(from, to);
        return CoatMet([.. cells.Select((cell, k) => (now - (cells.Count - 1 - k) / MinionShotCellsPerSecond, cell))], cells.Count);
    }
}
