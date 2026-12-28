using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The crossbow's shots into the sky, by the client's actions (build 27491293):
/// <list type="bullet">
/// <item>Hailstorm Rounds (0x141d1f7d0) fires the whole clip: the bolts are dealt to five rings round the aim by the weights 5, 10,
/// 25, 20 and 25, the inner ring first, each at a rolled distance and angle in its ring (six tries for open ground, else it is
/// left out), one every 100 ms, and fall for siege_cascade_fall_time_ms. A target takes one hit each rain_hit_delay_ms
/// (0x141d20840).</item>
/// <item>Stormblast Bolts (0x141d22480) puts its bolts on a sunflower's spiral in the secondary radius (0x141d77ad0), each up to 200 ms
/// late. They stay for the skill's duration, stormblast_bolts_maximum_active_bolt_count at most, and explode when a Detonator
/// skill's area or a lightning beam reaches them.</item>
/// <item>Siege Cascade (0x1416791c0, 0x141d22060): up for 0.25 s, then a bolt on each enemy within the main radius, one every 500 ms
/// over their number (150 at most), falling for siege_cascade_fall_time_ms, and the second set's explosion 0.6 s after it struck
/// (0x141d21d00).</item>
/// </list>
/// The fall is quicker with projectile_speed_+%; Siege Cascade counts 1.2 times that, and its rise and gaps too. Inferred: that the
/// 100 and 200 ms are not, and that Siege Cascade's enemies are those there when the payload is up.
/// </summary>
public static class CrossbowRainPoe2
{
    public const string Hailstorm = "HailstormRoundsPlayer", Stormblast = "StormblastBoltsPlayer", SiegeCascade = "SiegeCascadePlayer";

    public static bool FromTheSky(string effect) => effect is Hailstorm or Stormblast or SiegeCascade;

    private static readonly int[] RingWeights = [5, 10, 25, 20, 25];

    public const double HailGapSeconds = 0.1, CascadeRiseSeconds = 0.25, CascadeExplodesSeconds = 0.6;

    /// <summary>The bolts each ring gets (ceilings of its share of what is left).</summary>
    public static int[] Rings(int bolts)
    {
        var rings = new int[RingWeights.Length];
        int weight = RingWeights.Sum(), left = bolts;
        for (int k = 0; k < rings.Length; k++)
        {
            rings[k] = (int)MathF.Ceiling(left * ((float)RingWeights[k] / weight));
            weight -= RingWeights[k];
            left -= rings[k];
        }
        return rings;
    }

    // The client turns (0, -distance) by the angle and takes the nearest cell.
    private static (int X, int Y) Turned((int X, int Y) centre, float distance, float angle) =>
        (centre.X + (int)MathF.Floor(distance * MathF.Sin(angle) + 0.5f), centre.Y + (int)MathF.Floor(-distance * MathF.Cos(angle) + 0.5f));

    /// <summary>Where Hailstorm's bolts come down, in their order.</summary>
    public static List<(int X, int Y)> Hail(ushort sequence, uint player, (int X, int Y) centre, int bolts, int radius, Func<int, int, bool>? open)
    {
        var cells = new List<(int X, int Y)>();
        var rings = Rings(bolts);
        for (int ring = 0; ring < rings.Length; ring++)
        {
            if (rings[ring] == 0) continue;
            int inner = (int)(radius * (float)ring / 5f), outer = (int)(radius * (float)(ring + 1) / 5f);
            var mt = new Poe2TinyMt(sequence, 0, player, 0, 0, (uint)ring, 0, 0);
            for (int k = 0; k < rings[ring]; k++)
                for (int tries = 0; tries < 6; tries++)
                {
                    float distance = mt.Uniform(inner, outer), angle = mt.Uniform(0f, 2 * MathF.PI);
                    var cell = Turned(centre, distance, angle);
                    if (open is not null && !open(cell.X, cell.Y)) continue;
                    cells.Add(cell);
                    break;
                }
        }
        return cells;
    }

    /// <summary>Where Stormblast's bolts come down and how late each is, in milliseconds.</summary>
    public static List<((int X, int Y) Cell, int LateMs)> Spiral(ushort sequence, uint player, (int X, int Y) centre, int bolts, int radius)
    {
        var cells = new List<(int X, int Y)>();
        if (bolts == 1) cells.Add(centre);
        else
        {
            float turn = new Poe2TinyMt(sequence, 0, player, 0, 0, 0, 0, 0).Uniform(0f, 2 * MathF.PI);
            for (int k = 0; k < bolts; k++)
                cells.Add(Turned(centre, MathF.Sqrt(k * 0.5f) / MathF.Sqrt(bolts * 0.5f) * radius, (k + 1) * (2 * MathF.PI) / 2.6179242f + turn));
        }
        var late = new Poe2TinyMt(sequence, 0, player, 0, 0, 0, 0, 0);
        return [.. cells.Select(c => (c, late.Range(0, 200)))];
    }

    /// <summary>Where Siege Ballista's bolts come down (0x141d20e61): the first at the aim, each other 5 to `radius` cells from it.</summary>
    public static List<(int X, int Y)> Scatter(ushort sequence, uint actor, (int X, int Y) centre, int bolts, int radius)
    {
        var mt = new Poe2TinyMt(sequence, 0, actor, 0, 0, 0, 0, 0);
        List<(int X, int Y)> cells = [centre];
        for (int k = 1; k < bolts; k++)
        {
            int distance = mt.Range(5, Math.Max(5, radius));
            cells.Add(Turned(centre, distance, mt.Uniform(0f, 2 * MathF.PI)));
        }
        return cells;
    }

    /// <summary>The seconds between two of Siege Cascade's bolts (0x141d22060).</summary>
    public static double CascadeGap(int enemies) => Math.Min(150.0, 500.0 / Math.Max(1, enemies)) / 1000;
}

public sealed partial class InstanceSessionPoe2
{
    private const string FallTime = "siege_cascade_fall_time_ms", VsImmobilised = "active_skill_damage_+%_final_vs_immobilised_enemies",
        VsUnique = "active_skill_damage_+%_final_vs_unique_enemies", BoltByDetonator = "active_skill_damage_+%_final_if_detonated_by_detonator";

    /// <summary>The object of a Stormblast bolt in the ground.</summary>
    public const string StormBlastRodObject = "Metadata/MiscellaneousObjects/StormBlastRod";

    private readonly List<GroundRod> _lodged = [];

    /// <summary>The Stormblast bolts in the ground: their cell and when they go.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Until)> LodgedBolts { get { lock (_lock) return [.. _lodged.Select(b => (b.Cell, b.Until))]; } }

    // A shot into the sky with the bolts it fires, released at `at`.
    private void FireAtSky(AttackUse use, int bolts, (int X, int Y) centre, double at)
    {
        double speed = 1 + (use.Value(0, "projectile_speed_+%") + use.Modifiers.Stats.GetValueOrDefault("projectile_speed_+%")) / 100.0,
            fall = use.Value(0, FallTime) / 1000.0 / Math.Max(0.001, speed);
        int Radius(string stat) => (int)(AreaCells(use.Value(0, stat)) * use.Modifiers.RadiusMultiplier);
        const string Main = "active_skill_base_area_of_effect_radius", Secondary = "active_skill_base_secondary_area_of_effect_radius";
        switch (use.Gem.Effect.Id)
        {
            case CrossbowRainPoe2.Hailstorm:
            {
                var next = new Dictionary<int, double>();
                double gap = use.Value(0, "rain_hit_delay_ms") / 1000.0;
                var cells = CrossbowRainPoe2.Hail(use.Sequence, PlayerId, centre, bolts, Radius(Secondary), _walkable);
                for (int k = 0; k < cells.Count; k++)
                {
                    var cell = cells[k];
                    Schedule(at + k * CrossbowRainPoe2.HailGapSeconds + fall, t => AttackArea(use, 0, cell, SetRadius(use, 0), t, takes: i =>
                    {
                        if (next.TryGetValue(i, out double free) && t < free) return false;
                        next[i] = t + gap;
                        return true;
                    }));
                }
                break;
            }
            case CrossbowRainPoe2.Stormblast:
                foreach (var (cell, late) in CrossbowRainPoe2.Spiral(use.Sequence, PlayerId, centre, bolts, Radius(Secondary)))
                    Schedule(at + late / 1000.0 + fall, t =>
                    {
                        LodgeBolt(use, cell, t);
                        return AttackArea(use, 0, cell, SetRadius(use, 0), t);
                    });
                break;
            case CrossbowRainPoe2.SiegeCascade or BallistasPoe2.Siege:
            {
                speed = 1 + (speed - 1) * 1.2;
                fall = use.Value(0, FallTime) / 1000.0 / speed;
                Schedule(at + CrossbowRainPoe2.CascadeRiseSeconds / speed, up =>
                {
                    double around = AreaCells(use.Value(0, Main)) * use.Modifiers.RadiusMultiplier;
                    double Size(int set) => AreaCells(use.Value(set, Secondary)) * use.Modifiers.RadiusMultiplier * Math.Sqrt(Math.Max(0, 1 + use.Value(set, "active_skill_area_of_effect_+%_final") / 100.0));
                    List<(int X, int Y)> cells = use.Gem.Effect.Id == BallistasPoe2.Siege
                        ? CrossbowRainPoe2.Scatter(use.Sequence, use.Actor ?? PlayerId, centre, bolts, Radius("active_skill_base_tertiary_area_of_effect_radius"))
                        : [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAliveInWorld(i) && InArea(i, centre, around + AreaSlack, up)).Select(i => MonsterCell(i, up))];
                    double gap = CrossbowRainPoe2.CascadeGap(cells.Count) / speed;
                    for (int k = 0; k < cells.Count; k++)
                    {
                        var cell = cells[k];
                        double lands = up + fall + k * gap;
                        Schedule(lands, t => AttackArea(use, 0, cell, Size(0), t));
                        Schedule(lands + CrossbowRainPoe2.CascadeExplodesSeconds, t => AttackArea(use, 1, cell, Size(1), t));
                    }
                    return [];
                });
                break;
            }
        }
    }

    private void LodgeBolt(AttackUse use, (int X, int Y) cell, double now)
    {
        int most = Math.Max(1, use.Value(0, "stormblast_bolts_maximum_active_bolt_count"));
        while (_lodged.Count >= most) DropLodged(_lodged[0]);
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        _lodged.Add(new(use, cell, now, now + seconds, 1) { Id = PlaceSkillObject(StormBlastRodObject, cell, now, owner: PlayerId) });
    }

    private void DropLodged(GroundRod bolt)
    {
        if (_lodged.Remove(bolt) && bolt.Id != 0) _stormMessages.Add(RemoveWorldObject(bolt.Id));
    }

    // "Lightning beams and Detonator Skills will cause these bolts to explode".
    private IEnumerable<byte[]> ExplodeLodged(GroundRod bolt, bool detonator, double now)
    {
        if (!_lodged.Contains(bolt)) return [];
        DropLodged(bolt);
        double more = detonator ? 1 + bolt.Use.Value(1, BoltByDetonator) / 100.0 : 1;
        var use = more == 1 ? bolt.Use : Weaker(bolt.Use, more) with { More = bolt.Use.More * more };
        return AttackArea(use, 1, bolt.Cell, SetRadius(use, 1), now);
    }

    private IEnumerable<byte[]> DetonateLodged((int X, int Y) centre, double radius, double now)
    {
        foreach (var bolt in _lodged.Where(b => now < b.Until && Distance(b.Cell, centre) <= radius + AreaSlack).ToList())
            foreach (var m in ExplodeLodged(bolt, detonator: true, now)) yield return m;
    }
}
