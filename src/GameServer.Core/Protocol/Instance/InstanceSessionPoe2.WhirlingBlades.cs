using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Whirling Blades' knives as the client throws them (build 27491293): one after another, evenly from the clip's contact to its contact_end
/// (0x141eb5c00, 0x141eb5e10). A turn has as many as whirling_blades.geal's desired_projectiles_per_spin, or more so that all are thrown in
/// max_spins turns. Each has the next wedge of the circle, half a wedge from where the player faces on, and flies at an enemy within
/// <see cref="WhirlReach"/> cells in it, else along its middle (0x141eb6220).
/// Inferred: of several enemies in the wedge the nearest.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string WhirlingBlades = "WhirlingBladesPlayer";

    /// <summary>whirling_blades.geal.</summary>
    public const int WhirlKnivesPerTurn = 19, WhirlTurns = 3;

    public const double WhirlReach = 60;

    /// <summary>The width of a knife's part of the circle, radians.</summary>
    public static double WhirlWedge(int knives) => 2 * Math.PI / Math.Max(WhirlKnivesPerTurn, knives / WhirlTurns);

    private void WhirlKnives(IReadOnlyList<SkillProjectile> knives, double swing, double seconds)
    {
        // Without the clip's times all leave at the contact.
        var window = PlayerClips.VolleyWindow(ClassRow.ObjectType, WhirlingBlades, MainHand?.Stance, OffHand?.Stance, seconds);
        for (int k = 0; k < knives.Count; k++)
        {
            var p = knives[k];
            if (window is var (first, last)) p.Release = swing + first + (last - first) * k / Math.Max(1, knives.Count - 1);
            (p.Whirls, p.Geometry, p.Target) = (true, null, null);
        }
    }

    // The way of a knife at its release.
    private (double X, double Y) WhirlWay(SkillProjectile p, (int X, int Y) from)
    {
        double wedge = WhirlWedge(p.VolleyCount), middle = Math.Atan2(p.AimCell.Y - p.UseFrom.Y, p.AimCell.X - p.UseFrom.X) - wedge * (p.VolleyIndex + 0.5);
        double Off((int X, int Y) c) => Math.Abs(Math.IEEERemainder(Math.Atan2(c.Y - from.Y, c.X - from.X) - middle, 2 * Math.PI));
        (int X, int Y)? to = null;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && MonsterCell(i, p.Release) is var c && c != from && Distance(c, from) <= WhirlReach && Off(c) <= wedge / 2
                && (to is not { } best || Distance(c, from) < Distance(best, from))) to = c;
        if (to is not { } at) return (Math.Cos(middle), Math.Sin(middle));
        double length = Distance(at, from);
        return ((at.X - from.X) / length, (at.Y - from.Y) / length);
    }
}
