using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A boss's aim follows the player while his clip turns him (PORTING-POE2.md, "A boss's aim follows while his clip turns him"): in a target update of
/// the clip the client turns the actor to its target object and takes the action's target cell along. Before, between and after them it stays.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether it does (env <c>Game_POE2_BOSS_AIM_FOLLOWS</c>, on unless "0").</summary>
    public static bool BossAimFollows { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_AIM_FOLLOWS") != "0";

    private const double AimStepSeconds = 0.05;

    // Schedules the steps of a cast's aim, before its hits (at the same time the earlier scheduled one runs first). The rates are degrees a second,
    // however fast the clip plays (Poe2ClipMove.Pace).
    private void FollowAim(int i, BossState b, BossMoveCastPoe2 cast, string? key, double attackSeconds, double slow, double now)
    {
        if (!BossAimFollows || !Poe2AnimationClips.Enabled || key is null || cast.Move.Aim != BossAim.Target || cast.Body is not null
            || _monsters[i].Variety is not { } v
            || AnimationClips.PlayedClip(Stanced(i, key), key, cast.Sequence, _monsters[i].Object.Model, attackSeconds) is not ({ Aims: { Length: > 0 } aims } clip, var seconds)) return;
        double rate = slow * (seconds > 0 ? clip.Length / 1000.0 / seconds : 1);
        if (rate <= 0) return;
        cast.AimFollows = true;
        FollowTarget(i, aims, rate, cast.From, cast.At, now, cast.HitTimes.Append(cast.HitAt), _ => b.Current == cast, t => Walk.Cell(t), Context(i).Schedule, cell => cast.AimNow = cell);
    }

    // The steps themselves: through each window, and at each of the hits in it, the facing goes to the target as far as the rate lets it.
    private void FollowTarget(int i, double[][] aims, double rate, (int X, int Y) at, (int X, int Y) aimed, double now, IEnumerable<double> hits,
        Func<double, bool> going, Func<double, (int X, int Y)?> targetAt, Action<double, Func<double, IEnumerable<byte[]>>> schedule, Action<(int X, int Y)> turned)
    {
        double facing = Math.Atan2(aimed.Y - at.Y, aimed.X - at.X);
        foreach (var aim in aims)
        {
            double from = now + aim[0] / 1000 / rate, to = now + aim[1] / 1000 / rate, last = from;
            var steps = new SortedSet<double>(hits.Where(t => t > from && t < to)) { from, to };
            for (double t = from + AimStepSeconds; t < to; t += AimStepSeconds) steps.Add(t);
            foreach (double step in steps)
                schedule(step, t =>
                {
                    double passed = t - last;
                    last = t;
                    if (!going(t) || !MonsterAlive(i) || IsMonsterFrozen(i, t) || IsTimeStopped(i, t) || targetAt(t) is not { } target) return [];
                    var cell = MonsterCell(i, t);
                    if (cell == target) return [];
                    double turn = Math.IEEERemainder(Math.Atan2(target.Y - cell.Y, target.X - cell.X) - facing, 2 * Math.PI);
                    double speed = Math.Abs(aim[2] + aim[3] * Math.Clamp((t - from) / (to - from), 0, 1)) * Math.PI / 180;
                    if (speed > 0) turn = Math.Clamp(turn, -speed * passed, speed * passed);
                    facing += turn;
                    // (Not turned as far yet: its distance along the facing, inferred.)
                    double far = Distance(cell, target);
                    (int X, int Y) ahead = (cell.X + (int)Math.Round(Math.Cos(facing) * far), cell.Y + (int)Math.Round(Math.Sin(facing) * far));
                    turned(Distance(ahead, target) < 1.5 ? target : ahead);
                    return [];
                });
        }
    }
}
