namespace GameServer.Core.World;

/// <summary>
/// What a player's melee swing covers, as the 1.0 client decides it (build 27491293; PORTING-POE2.md, "Whom a player's
/// swing strikes"). The swing driver 0x141d58a70 walks the clip's damage patterns (melee_data, player-clips.json
/// "patterns") and hands every entity it finds to the hit (0x141d54810 / 0x141d55a60): the action's target object is not
/// asked for, so a swing at the ground strikes what stands in its pattern.
/// </summary>
public static class Poe2PlayerSwing
{
    /// <summary>melee_strike_bonus_attack_distance of the player (Metadata/Characters/Character.ot).</summary>
    public const int StrikeBonusDistance = 2;

    /// <summary>
    /// The swing's range R in cells (0x141d562f0): the pattern's own length when it is fixed_length, else the swinging
    /// hand's maximum attack distance plus melee_strike_bonus_attack_distance (0x141d560b0). The player has no
    /// use_melee_pattern_range and an object size of 0. Either is multiplied by the skill's radius factor (total_skill_area_of_effect_radius_+%_including_final,
    /// build 27643583 0x141d6794b; melee_swing_not_scaled_by_area_modifiers, which the player lacks, leaves it out). Only Parry hands its own over so far.
    /// </summary>
    public static double Range(Poe2AnimationClips.Pattern p, int handMaximum, double area = 1) =>
        (p.Fixed ? p.Length / Poe2AnimationClock.UnitsPerCell : handMaximum + StrikeBonusDistance) * area;

    /// <summary>The patterns of a clip by hit: one that leaves out whom the patterns before it struck is of their hit
    /// (Haemorrhage's slash: a wide arc, then a narrow cone further out).</summary>
    public static Poe2AnimationClips.Pattern[][] Hits(Poe2AnimationClips.Pattern[] patterns)
    {
        var hits = new List<List<Poe2AnimationClips.Pattern>>();
        foreach (var p in patterns)
            if (p.Excludes > 0 && hits.Count > 0) hits[^1].Add(p);
            else hits.Add([p]);
        return [.. hits.Select(h => h.ToArray())];
    }

    /// <summary>Why <see cref="Covers"/> cannot answer for a pattern, or null when it can.</summary>
    public static string? Unported(Poe2AnimationClips.Pattern p) => p switch
    {
        { Shape: "Cone" or "Hourglass", Angle: > 0 } => null,
        { Shape: "Rectangle", Direction: "Forward" } => null,
        { Shape: "Circle", Angle: > 0, Direction: "Left" or "Right" or "Forward" } => null,
        _ => $"{p.Shape}/{p.Direction} is not ported for the player",
    };

    /// <summary>
    /// Whether the whole swing of a pattern reaches a target. <paramref name="aim"/> and <paramref name="target"/> are cells
    /// from the player's own; the facing is the aim scaled to R and rounded (0x141d568b0). A Cone keeps what lies within
    /// floor(R' + 0.5) + T cells of its apex (0x141d74a40; T the target's targeting size) and within its angle, whichever
    /// way it sweeps; an Hourglass is the cone and the same one turned by π (0x14207e390); a Rectangle is
    /// <see cref="Poe2AnimationClock.RectangleProgress"/> (0x141d59870); a Circle keeps what its sweep
    /// passes, a Forward one what its ring reaches (<see cref="Poe2AnimationClock.RingProgress"/>).
    /// </summary>
    public static bool Covers(Poe2AnimationClips.Pattern p, (int X, int Y) aim, (int X, int Y) target, int handMaximum, int targetingSize, double area = 1)
    {
        if (Unported(p) is not null || aim == (0, 0)) return false;
        double range = Range(p, handMaximum, area);
        var facing = Poe2AnimationClock.SwingFacing(aim, handMaximum + StrikeBonusDistance);
        if (p is { Shape: "Circle", Direction: "Forward" })
            return Poe2AnimationClock.RingProgress(p, facing, target, range, p.Width / Poe2AnimationClock.UnitsPerCell, 1, targetingSize) is not null;
        // Its bearing test is the monsters' (Poe2AnimationClock.SweepProgress); that the range is measured as a cone's is inferred.
        if (p.Shape == "Circle")
        {
            double most = Math.Floor(range + 0.5) + targetingSize;
            return target.X * target.X + target.Y * target.Y <= most * most && Poe2AnimationClock.SweepProgress(p, facing, target) is not null;
        }
        if (p.Shape == "Rectangle")
            return Poe2AnimationClock.RectangleProgress(p, facing, target, range, 1, targetingSize) is not null;
        return ConeCovers(p, 0, facing, target, range, targetingSize)
            || p.Shape == "Hourglass" && ConeCovers(p, Math.PI, facing, target, range, targetingSize);
    }

    // 0x141d57640 (the apex and R', as Poe2AnimationClock.SweepProgress has them for monsters) and 0x141d74a40.
    static bool ConeCovers(Poe2AnimationClips.Pattern p, double turn, (double X, double Y) facing, (int X, int Y) target, double range, int size)
    {
        double baseAngle = Math.PI - Math.Atan2(facing.X, facing.Y), centre = p.Rotation + turn + baseAngle, half = p.Angle / 2;
        var (ox, oy) = Poe2AnimationClock.Rotate(p.Offset[0], p.Offset[1], centre);
        var (lx, ly) = Poe2AnimationClock.Rotate(p.LocalOffset[0], p.LocalOffset[1], baseAngle);
        double ax = (ox + lx) * Poe2AnimationClock.CellsPerUnit, ay = (oy + ly) * Poe2AnimationClock.CellsPerUnit, reach = range;
        if (p.Width > 0)
        {
            double side = range * Math.Sin(half), m = Math.Min(p.Width * Poe2AnimationClock.CellsPerUnit, side - 1);
            reach = range / (1 - m / side);
            var (bx, by) = Poe2AnimationClock.Rotate(0, range - reach, centre + Math.PI);
            if (Poe2AnimationClock.BehindWideCone(target.X - ax, target.Y - ay, bx, by)) return false;
            (ax, ay) = (ax + bx, ay + by);
            half = Poe2AnimationClock.WideConeHalf(range, half, reach - range);
        }
        double dx = target.X - Math.Floor(ax + 0.5), dy = target.Y - Math.Floor(ay + 0.5), most = Math.Floor(reach + 0.5) + size;
        if (dx * dx + dy * dy > most * most) return false;
        if (dx == 0 && dy == 0) return true;
        double off = Math.Abs(Math.IEEERemainder(Math.PI - Math.Atan2(dx, dy) - centre, Math.Tau));
        return off <= half;
    }
}
