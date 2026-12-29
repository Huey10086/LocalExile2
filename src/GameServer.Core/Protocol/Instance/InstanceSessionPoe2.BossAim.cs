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

    /// <summary>Whether his swings, his parts along his facing and the shapes at his clip's places turn with him (env <c>Game_POE2_CLIP_FACES</c>, on unless "0":
    /// they keep the direction he began with). Recorded on the official server, 28 Dec, 1.0.1, by where 0x1fa parts fall: 27 of a barrage within 3 degrees of
    /// the clip's face events (up to 71 without), of a cleave within 4 of its target update (101 without). A melee swing goes by it only from a pattern on that
    /// takes its direction anew (<see cref="SwingState"/>).</summary>
    public static bool ClipFaces { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_FACES") != "0";

    private const double AimStepSeconds = 0.05;

    // Schedules the steps of a cast's aim, before its hits (at the same time the earlier scheduled one runs first). The rates are degrees a second,
    // however fast the clip plays (Poe2ClipMove.Pace).
    private void FollowAim(int i, BossState b, BossMoveCastPoe2 cast, string? key, double attackSeconds, double slow, double now)
    {
        if (!BossAimFollows || !Poe2AnimationClips.Enabled || key is null || cast.Move.Aim != BossAim.Target || cast.Body is not null
            || _monsters[i].Variety is not { } v
            || AnimationClips.PlayedClip(Stanced(i, key), key, cast.Sequence, _monsters[i].Object.Model, attackSeconds) is not ({ } clip, var seconds)) return;
        double rate = slow * (seconds > 0 ? clip.Length / 1000.0 / seconds : 1);
        if (rate <= 0) return;
        var hits = cast.HitTimes.Append(cast.HitAt).ToList();
        if (ClipFaces && ClipMoveOf(i, cast.Sequence) is null && (clip.Aims is { Length: > 0 } || clip.Faces is { Length: > 0 }))
        {
            cast.FacesNow = cast.At;
            FollowTarget(i, Windows(clip), rate, cast.From, cast.At, now, hits, _ => b.Current == cast, t => Walk.Cell(t), Context(i).Schedule, cell =>
            {
                cast.FacesNow = cell;
                _monsterStates[i].Faced = (cast.Sequence, Math.Atan2(cell.Y - cast.From.Y, cell.X - cast.From.X));
            });
        }
        if (clip.Aims is not { Length: > 0 } aims) return;
        cast.AimFollows = true;
        FollowTarget(i, aims, rate, cast.From, cast.At, now, hits, _ => b.Current == cast, t => Walk.Cell(t), Context(i).Schedule, cell => cast.AimNow = cell);
    }

    // Every window in which the clip turns its object, in order: target updates and face events (FollowTarget reads both).
    private static double[][] Windows(Poe2AnimationClips.Clip clip) =>
        [.. (clip.Aims ?? []).Concat((clip.Faces ?? []).Select(f => (double[])[f[0], f[1], f[2], 0, f[3], f[4]])).OrderBy(t => t[0])];

    // An ordinary monster's body turns with its clip, for a swing that takes its direction anew (Renewed); any other keeps the start's and needs none of it.
    private void FollowSwing(int i, SweptSwing? swing, double slow, (int X, int Y) at, (int X, int Y) aim, uint? target, double now)
    {
        if (swing?.State is not { } state || slow <= 0 || at == aim || _bosses.ContainsKey(i) || ClipMoveOf(i, swing.Sequence) is not null
            || AnimationClips.PlayedClip(Stanced(i, swing.Key), swing.Key, swing.Sequence, _monsters[i].Object.Model, swing.AttackMs / 1000.0) is not ({ } clip, var seconds)
            || Windows(clip) is not { Length: > 0 } windows) return;
        double rate = slow * (seconds > 0 ? clip.Length / 1000.0 / seconds : 1);
        FollowTarget(i, windows, rate, at, aim, now, state.Renews.Select(r => now + r.At / slow), _ => _monsterStates[i].SwingSequence == swing.Sequence,
            t => target is not uint minion ? Walk.Cell(t) : FindMinion(minion) is { } found ? MinionCell(found, t) : null, (t, run) => Schedule(t, run),
            cell =>
            {
                var here = MonsterCell(i, now);
                _monsterStates[i].Faced = (swing.Sequence, Math.Atan2(cell.Y - here.Y, cell.X - here.X));
            });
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
                    if (aim.Length > 5)      // a face event: a range (cells) she must be in, and a rate to each side, as Poe2ClipMove
                    {
                        if (aim[4] > 0 && Distance(cell, target) > aim[4]) return [];
                        double other = aim[5] == -1 ? aim[2] : aim[5];
                        if (aim[2] != 0 || other != 0) speed = (turn < 0 ? aim[2] : other) * Math.PI / 180;
                        if (speed == 0 && (aim[2] != 0 || other != 0)) return [];
                    }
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
