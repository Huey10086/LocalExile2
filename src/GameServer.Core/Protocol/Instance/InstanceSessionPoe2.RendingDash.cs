using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Rending Dash (action 928, client class 0x14384d3d8, sword_dash.geal; build 27491293): between the clip's events dash_start and dash_end the
/// player passes his target by 17 cells and hits each enemy on the way once (0x141c8b270). What a hit does (the gem's texts):
/// <list type="bullet">
/// <item>the enemy's Wind Blades activate at once, as though they stored more; the dash leaves none itself;</item>
/// <item>its Blood Loss is consumed, and it loses a share of that as life, at a part of its maximum life a second;</item>
/// <item>Culling Strike; who it kills is sliced after slice_delay_ms and grants Frenzy Charges by its rarity.</item>
/// </list>
/// Without a target it goes 40 cells. The target is the one the use names, else one near the way or the aimed place (0x141c8bcc0).
/// The Frenzy Charges come with those of every skill that has the stat (ChargesOnKill, InstanceSessionPoe2.ChargeSources.cs).
/// Inferred: of several the one nearest to the aimed place; who the blades or the lost life kill is not sliced. Not built: where the way
/// is closed the client tries others beside it (0x141c8ad30); here the dash ends before the obstacle.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RendingDash = "RendingDashPlayer";

    /// <summary>sword_dash.geal: forward_placement, no_target_dash_distance, minimum_dash_distance, aim_assist and aim_assist_width (cells).</summary>
    public const double DashPast = 17, DashUntargeted = 40, DashLeast = 25, DashAssist = 25, DashAssistWidth = 10;

    /// <summary>When the dash starts and ends, as shares of its clip's time to the contact (rending_dash_base_01a: dash_start 304 ms,
    /// dash_end 449 ms, contact 504 ms).</summary>
    public const double DashStarts = 0.3042 / 0.5038, DashEnds = 0.4494 / 0.5038;

    /// <summary>How far the dash goes with its target `away` cells off (0x141c8ab20).</summary>
    public static double DashCells(double away) => away + DashPast + (away + DashPast < DashLeast ? DashLeast - away : 0);

    private void RendThrough(AttackUse use, int? monster, (int X, int Y) from, (int X, int Y) aim, double swing, double contact)
    {
        double most = use.Value(0, "base_melee_dash_range") - DashPast, start = swing + (contact - swing) * DashStarts, seconds = (contact - swing) * (DashEnds - DashStarts);
        Schedule(start, began =>
        {
            var target = monster is int named && MonsterAlive(named) && Distance(from, MonsterCell(named, began)) <= most ? named : DashTarget(from, aim, most, began);
            (int X, int Y) way = target is int t && MonsterCell(t, began) is var there && there != from ? (there.X - from.X, there.Y - from.Y) : aim;
            double cells = target is null ? DashUntargeted : DashCells(Distance(from, (from.X + way.X, from.Y + way.Y)));
            var end = PlayerMoveEnd(from, GeometryTriggerRun.ScaleTo(way, (float)cells), double.PositiveInfinity);      // the way's length is the wanted distance
            double whole = Math.Max(1, Distance(from, end)), radius = SetRadius(use, 0);
            var struck = new HashSet<int>();
            const int Steps = 8;
            for (int k = 1; k <= Steps; k++)
            {
                double part = k / (double)Steps;
                (int X, int Y) at = k == Steps ? end : ((int)Math.Round(from.X + (end.X - from.X) * part), (int)Math.Round(from.Y + (end.Y - from.Y) * part));
                Schedule(start + seconds * part, now =>
                {
                    Walk.Place(at.X, at.Y, now);
                    var sent = new List<byte[]>();
                    var (min, max) = use.Damage(0);
                    for (int i = 0; i < _monsters.Count; i++)
                        if (MonsterAlive(i) && FromLine(MonsterCell(i, now), from, at) <= radius + MonsterBody(i).TargetingSize && struck.Add(i))
                            sent.AddRange(HitMonster(i, min, max, 0, from, melee: true, now, use, 0));
                    return sent;
                });
            }
            LandsAgile(use.Gem, start + seconds);
            HolyDescent(use, start + seconds, end);
            OpenCrater(use, start + seconds, end);
            StompGround(use, swing, _attackFreeAt - swing, start + seconds, from, end);
            return [];
        }, cancellable: true);
    }

    // Within a wedge along the aim, as wide as the assist's width at the player and by the assist more at the dash's most, or round the aimed place.
    private int? DashTarget((int X, int Y) from, (int X, int Y) aim, double most, double now)
    {
        (int X, int Y) place = (from.X + aim.X, from.Y + aim.Y);
        double length = Math.Max(1e-6, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y)), ux = aim.X / length, uy = aim.Y / length;
        return Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && MonsterCell(i, now) is var c && Distance(from, c) <= most
                && (Distance(place, c) <= DashAssist || (c.X - from.X) * ux + (c.Y - from.Y) * uy is var ahead and >= 0
                    && Math.Abs((c.Y - from.Y) * ux - (c.X - from.X) * uy) <= DashAssistWidth + DashAssist * ahead / most))
            .OrderBy(i => Distance(place, MonsterCell(i, now))).Select(i => (int?)i).FirstOrDefault();
    }

    // After the damage of a hit of the dash.
    private IEnumerable<byte[]> AfterRend(AttackUse use, int set, int i, double now)
    {
        if (set != 0 || use.Gem.Effect.Id != RendingDash) return [];
        if (!MonsterAlive(i))
        {
            Schedule(now + use.Value(0, "slice_delay_ms") / 1000.0, t => Dismembered(i, use.Modifiers, use.SkillId, t));
            return [];
        }
        if (_windBlades.TryGetValue(i, out var on))
        {
            double more = 1 + use.Value(0, "active_skill_consume_wind_blade_with_magnitude_+%_final_on_hit") / 100.0;
            for (int k = 0; k < on.Stored.Count; k++) on.Stored[k] *= more;
            on.At = now;
        }
        double lost = ConsumeBloodLoss(i, use.Value(0, "sword_dash_consume_%_of_blood_loss")) * use.Value(0, "sword_dash_%_consumed_blood_loss_to_deal_as_life_loss") / 100;
        double rate = SpellMaximumLife(i) * use.Value(0, "sword_dash_blood_loss_percent_of_max_life_consumed_to_apply_1_sec_life_loss") / 100.0;
        if (lost > 0 && rate > 0) DrainLife(i, lost, rate, now);
        return [];
    }

    // Life the monster loses at so much a second: no damage, so nothing takes from it.
    private void DrainLife(int i, double left, double rate, double now, double due = 0) => Schedule(now + DotTickSeconds, t =>
    {
        if (!MonsterAlive(i)) return [];
        double part = Math.Min(left, rate * DotTickSeconds);
        due += part;
        int whole = (int)(left - part <= 1e-9 ? Math.Round(due, MidpointRounding.AwayFromZero) : due);
        if (left - part > 1e-9) DrainLife(i, left - part, rate, t, due - whole);
        return whole > 0 ? DamageMonster(i, whole, t, hit: false, lifeLoss: true) : [];
    });
}
