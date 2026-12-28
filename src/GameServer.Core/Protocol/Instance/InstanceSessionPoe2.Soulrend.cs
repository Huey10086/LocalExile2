using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Soulrend's projectiles "seek out enemies". The client flies them, and turns each towards a direction that only the server gives:
/// an event (0x30e) to one of the cast's actions, read by 0x141767ef0 into the list all Soulrends of the player share (+0x7c0), whichever of
/// them it names. The client takes it up every 0.2 s (0x141f42427) and turns every 0.1 s by at most 20 degrees (0x141f426af). The server
/// flies the same way. The direction is a byte, 255 for the full turn, from (0, -1) on with the angle of a common rotation (0x141f4248c, 0x142599530).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Soulrend's action (ActionTypes).</summary>
    public const ushort SoulrendAction = 4702;

    /// <summary>The seconds between two directions, and between two turns; how far it turns at once (radians, 0x3eb2b8c3).</summary>
    public const double SeekDirectionSeconds = 0.2, SeekTurnSeconds = 0.1, SeekTurn = 0.349066;

    /// <summary>How far it looks for an enemy (cells). Ours: no stat or default of the client's says it. It is what the one projectile
    /// skill looks through whose search has a stat (Ember Fusillade, blazing_cluster_subsequent_targeting_radius), half the chaining distance.</summary>
    public const int SeekCells = 30;

    /// <summary>Whether Soulrend's projectiles seek, on the server and with the event for the client: on unless Game_POE2_SOULREND_SEEKS=0.
    /// Seen in the real client on 2026-12-27: the projectiles of three casts out of three bend towards the enemy.</summary>
    public bool SoulrendSeeks { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SOULREND_SEEKS") != "0";

    /// <summary>When a projectile's first direction goes out, in seconds after its release. Ours: an event for a projectile the client has not
    /// made yet is lost (0x141767ef0 passes over a clone it does not find). On 2026-12-27 the client bent the cast whose directions came 326 ms
    /// after its action, not the two whose came after 307 and 311 ms. That this is the reason is inferred; with this delay all three casts of the next film bent.</summary>
    public const double FirstDirectionSeconds = 0.05;

    internal const string OwnRepeats = "active_skill_base_number_of_rapid_fire_repeats";
    /// <summary>skill_innate_number_of_rapid_fire_repeats, the virtual of it.</summary>
    internal static uint InnateRepeatsStat => Poe2Build.Stat(0x463d);

    // The clone index of a seeking projectile: the k-th of the release's n, after those of the releases before it. Null when it does not
    // seek: the client can only be told of a projectile of the player's own cast.
    private byte? SeekerClone(SpellCast c, int k, int n) =>
        SoulrendSeeks && c.Def.EffectId == "SoulrendPlayer" && c.Release is int release && InstanceSkillsPoe2.FirstDetachedClone + release * n + k is < 255 and int clone ? (byte)clone : null;

    // The cells of a seeking flight and when it steps into each (seconds after `now`), found as it goes: what it has struck it seeks no more.
    private IEnumerable<((int X, int Y) Cell, double After)> SeekingCells(SpellCast c, ProjectileContinuationPoe2 state, byte clone,
        Poe2Projectiles.Point spawn, Poe2Projectiles.Point way, double speed, double range, double now)
    {
        (double X, double Y) at = (spawn.X * Poe2Projectiles.CellsPerUnit, spawn.Y * Poe2Projectiles.CellsPerUnit);
        double heading = Math.Atan2(way.X, -way.Y), leg = speed * SeekTurnSeconds;
        double? wanted = null;
        int every = (int)Math.Round(SeekDirectionSeconds / SeekTurnSeconds);
        for (int n = 0; n * leg < range; n++)
        {
            double after = n * SeekTurnSeconds;
            var cell = ((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
            // Without an enemy it keeps the last direction, as the client does: no event takes one back.
            if (n % every == 0 && Sought(state, cell, now + after) is int target && MonsterCell(target, now + after) is var to && to != cell)
            {
                byte direction = SeekDirection(to.X - cell.Item1, to.Y - cell.Item2);
                wanted = direction / 255.0 * Math.Tau;
                Schedule(now + Math.Max(after, FirstDirectionSeconds), _ => [InstanceSkillsPoe2.DetachedActionEvent(PlayerId, SoulrendAction, c.SkillId, c.Cast.Sequence, clone,
                    InstanceSkillsPoe2.SoulrendDirection(c.Cast.Sequence, clone, direction))]);
            }
            if (wanted is double goal) heading += Math.Clamp(Math.IEEERemainder(goal - heading, Math.Tau), -SeekTurn, SeekTurn);
            double length = Math.Min(leg, range - n * leg);
            (double X, double Y) next = (at.X + Math.Sin(heading) * length, at.Y - Math.Cos(heading) * length);
            var cells = Poe2Projectiles.LineCells(cell, ((int)Math.Floor(next.X), (int)Math.Floor(next.Y)));
            for (int k = 0; k < cells.Count; k++) yield return (cells[k], after + (k + 1.0) / cells.Count * length / speed);
            at = next;
        }
    }

    // The nearest live monster it has not struck, with no wall between (ours: the text says only "seeks out enemies").
    private int? Sought(ProjectileContinuationPoe2 state, (int X, int Y) from, double t)
    {
        var open = ShotOpen();
        return Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && !state.Struck.Contains(i))
            .Select(i => (I: i, Cell: MonsterCell(i, t))).Where(m => Distance(m.Cell, from) <= SeekCells)
            .OrderBy(m => Distance(m.Cell, from))
            .Where(m => open is null || Poe2Projectiles.LineCells(from, m.Cell).All(cell => open(cell.X, cell.Y)))
            .Select(m => (int?)m.I).FirstOrDefault();
    }

    /// <summary>The direction's byte: 0 for (0, -1), 255 for the full turn.</summary>
    internal static byte SeekDirection(double x, double y) => (byte)Math.Round((Math.Atan2(x, -y) + Math.Tau) % Math.Tau / Math.Tau * 255);
}
