using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Rampage (build 27491293, the client's class at vtable 0x143850478): "Run forward, slamming the ground with your front paws as you go".
/// <list type="bullet">
/// <item>Its start clip takes the attack's time and moves her ahead; at its end, the event start_rampage, she runs (0x141f25860, 0x141f26080).</item>
/// <item>She runs bear_rampage_base_movement_speed cells a second with the player's movement speed, up to movement_velocity_cap (0x141f267f0). Every
/// 0.1 s she looks for a path to a place ahead of her, half a second to a second away, and follows it (0x141f259a0, 0x141f26550): so she goes round what is in her way.</item>
/// <item>She turns 480 degrees a second towards her aim, not at all within 8 degrees of it (0x141f261f0). The aim is a direction, from where she stood at
/// the start or at the last re-aim (0x141f25c40, 0x141f25af0), never an enemy.</item>
/// <item>The run's clip of 666 ms goes round and round; at its two contact events a paw hits an area ahead of her, to the left and to the right (0x141f255b0).</item>
/// <item>Its end clip begins with slow_rampage: until stop_rampage her speed falls evenly to nothing (0x141f25860, 0x141f259a0).</item>
/// </list>
/// Seen in the real client on 2026-12-27: the start clip, the rounds of the run every 0.66 to 0.69 s and their contacts, 54 cells a second, the bends of her path.
/// Inferred: she runs through enemies (the action makes her push harder); the clip of the run keeps its own pace at any speed; the server's end after the
/// shortest channel, wherever the clip is; free again where the end clip lets go. Ours: how the start clip's way is spread over its time, fitted to one recording.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RampageEffect = "BearRampagePlayer";

    // rampage.atl: the run's clip and its contacts with where they are (x to the side, y ahead), its footsteps; the end's stop_rampage and the end of its lock.
    private const double RampageRound = 0.666, RampageStops = 0.5115, RampageFreeAfter = 0.35, RampageEnds = 0.6;
    internal static readonly (double At, double Side, double Ahead)[] RampagePaws = [(0.0339, -73.86, 25.21), (0.1006, 36.86, 32.76)];
    private static readonly double[] RampageSteps = [0, 0.049, 0.44, 0.5125];

    // Between two searches of her path (0x143bd5784), the place she looks for (seconds of 60 cells at most: 0x143bd6340, 0x141f2658b), how she turns (radians a second, the cosine it stops at).
    private const double RampageBeat = 0.1, RampageLooks = 30, RampageLooksMost = 60, RampageTurn = 8.37758, RampageStraight = 0.99;

    private sealed class Rampage(SkillCastPoe2 cast, double least)
    {
        public SkillCastPoe2 Cast => cast;
        public double Least = least;                // when it may end
        public double Runs = double.NaN, Ended = double.NaN;
        public double Due;                          // its next beat
        public (double X, double Y) At, Way, Goal;  // where she is, where she faces, where she turns to
        public (int X, int Y)? Place;               // the cell of the last re-aim
        public bool LetGo;
    }

    private Rampage? _rampage;

    // It goes on, also after the key is up (its shortest time). One that a stun or another action has cut has no next beat.
    private bool Rampages(uint skillId, double now) => _rampage is { } r && r.Cast.SkillId == skillId && now < r.Due + RampageBeat;

    static void RegisterRampage(SkillRegistryPoe2 registry) =>
        registry.Add(RampageEffect, new SkillBehaviourPoe2((s, cast) => s.BeginRampage(cast))
        {
            Echo = false,
            ReAim = (s, cast) => s.SteerRampage(cast.SkillId, cast.AimCell, cast.Now) ?? [],
            Release = (s, cast) => s.LetRampageGo(cast.SkillId, cast.Now),
        });

    private IEnumerable<byte[]> BeginRampage(SkillCastPoe2 cast)
    {
        bool changes = ChangesForm(cast.SkillId);
        var r = _rampage = new Rampage(cast, cast.Start + LeastChannel(cast.SkillId)) { Due = cast.Start + cast.Seconds };
        r.Way = r.Goal = cast.Aim == (0, 0) ? UnitOf(_actionFacing) : UnitOf(cast.Aim);
        r.Place = cast.AimCell;
        // Its start clips: standing_rampage_start_* out of the standing form, else rampage_start_*, of which the slow one goes further.
        double units = changes ? 135.732 : cast.Seconds >= 1.4 ? 140 : 131.5;
        ScheduleAction(cast.Start, t =>
        {
            if (!ClipMoves || r.Way == (0, 0)) return;
            BeginClipMove(Walk.Cell(t), r.Way, units / UnitsPerCell, t, new(0, cast.Seconds, 0, -units, Leaps: false, Bodies: true, Poe2PlayerClips.MoveEnd.Way));
            if (_backflip is { OfClip: true } flip)
            {
                double part = Math.Min(1, Distance(flip.From, flip.To) / (units / UnitsPerCell));
                _backflip = flip with { End = t + cast.Seconds, Pace = share => Math.Min(1, Math.Pow(share, 1.7) / part) };
            }
        }, cancellable: true);
        Schedule(cast.Start + cast.Seconds, t => RunRampage(r, t), cancellable: true);
        HoldRampage(r, cast.Start + cast.Seconds);
        return [StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target)];
    }

    // The shortest time of a skill's channel, with that of turning into its form.
    private double LeastChannel(uint skillId) => ShortestChannel(skillId)
        + (ChangesForm(skillId) ? SkillStatBag(skillId).GetValueOrDefault("shapeshift_minimum_channel_time_ms_+") / 1000.0 : 0);

    // The action goes on until its next beat; the held key's own repeat waits behind it.
    private void HoldRampage(Rampage r, double due)
    {
        r.Due = due;
        _attackFreeAt = due + RampageBeat;
        if (_playerAction is { } action && action.SkillId == r.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
    }

    private List<byte[]> RunRampage(Rampage r, double now)
    {
        if (_rampage != r || _playerLife <= 0) return [];
        r.Runs = now;
        r.At = Centre(Walk.Cell(now));
        if (WayOf(r.Cast.SkillId) is { } way) way.From ??= MovedBy(now);
        RampageRounds(r, now);
        return BeatRampage(r, now);
    }

    private void RampageRounds(Rampage r, double now)
    {
        // Releasing the channel can switch clips halfway through a scheduled round.
        bool Running() => _rampage == r && double.IsNaN(r.Ended);
        foreach (var paw in RampagePaws)
            Schedule(now + paw.At, t =>
            {
                if (Running()) RampagePaw(r, paw.Side, paw.Ahead, t);
                return [];
            }, cancellable: true);
        if (RampageUse(r, now) is { } use && use.Modifiers.Stat("support_stomping_ground") != 0)
            foreach (double step in RampageSteps) Stomp(use, now + step, null, Running);
        Schedule(now + RampageRound, t =>
        {
            if (Running()) RampageRounds(r, t);
            return [];
        }, cancellable: true);
    }

    private AttackUse? RampageUse(Rampage r, double now) => r.Cast.Gem is { } gem && TriggeredUse(r.Cast.SkillId, gem, now) is { } use
        ? use with { Aim = ((int)Math.Round(r.Way.X * 100), (int)Math.Round(r.Way.Y * 100)), Seconds = r.Cast.Seconds, Sequence = _clientSequence, Way = WayOf(r.Cast.SkillId) } : null;

    private void RampagePaw(Rampage r, double side, double ahead, double now)
    {
        if (RampageUse(r, now) is not { } use) return;
        var at = Walk.Cell(now);
        (int X, int Y) centre = (at.X + (int)Math.Round((ahead * r.Way.X - side * r.Way.Y) / UnitsPerCell), at.Y + (int)Math.Round((ahead * r.Way.Y + side * r.Way.X) / UnitsPerCell));
        AddAreaHits(use, use.Combat?.Hits ?? [], use.Weapon, now, centre, null);
    }

    // Each tenth of a second: the way to a place ahead of her, and along it as far as she runs until the next one.
    private List<byte[]> BeatRampage(Rampage r, double now)
    {
        if (_rampage != r || _playerLife <= 0) return [];
        var sent = new List<byte[]>();
        if (double.IsNaN(r.Ended) && r.LetGo && now >= r.Least - 1e-6)
        {
            r.Ended = now;
            EndUseWay(r.Cast.SkillId, now);
            sent.Add(InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence));
            _attackFreeAt = now + RampageFreeAfter;
            if (_playerAction is { } action && action.SkillId == r.Cast.SkillId) _playerAction = action with { End = now + RampageEnds };
        }
        bool ending = !double.IsNaN(r.Ended);
        if (ending && now >= r.Ended + RampageStops)
        {
            _rampage = null;
            return sent;
        }
        var stands = Walk.Cell(now);
        if (Distance(stands, CellOf(r.At)) > 3) r.At = Centre(stands);      // moved by something else
        double most = 1 + MovementPermyriad / 10000.0, cap = SkillStatBag(r.Cast.SkillId).GetValueOrDefault("movement_velocity_cap");
        double speed = RampageUse(r, now)?.Value(0, "bear_rampage_base_movement_speed") * Math.Max(0, most) ?? 0;
        if (cap > 0) speed = Math.Min(speed, cap);
        double beat = ending ? Math.Min(RampageBeat, r.Ended + RampageStops - now)
            : r.LetGo && r.Least > now ? Math.Min(RampageBeat, r.Least - now) : RampageBeat;
        double cells = speed * beat * (ending ? Math.Max(0, 1 - (now + beat / 2 - r.Ended) / RampageStops) : 1);
        var track = RampageTrack(r.At, r.Way, Math.Min(RampageLooksMost, RampageLooks * Math.Max(0.1, most)), cells);
        var (from, to) = (CellOf(track[0]), CellOf(track[^1]));
        r.At = track[^1];
        _backflip = from == to ? null : new(from, to, now, now + beat, OfClip: true, Track: track);
        TurnRampage(r, beat);
        double due = now + beat;
        if (ending) r.Due = due;
        else HoldRampage(r, due);
        Schedule(due, t => BeatRampage(r, t), cancellable: true);
        return sent;
    }

    private static void TurnRampage(Rampage r, double seconds)
    {
        double dot = Math.Clamp(r.Way.X * r.Goal.X + r.Way.Y * r.Goal.Y, -1, 1);
        if (dot >= RampageStraight || r.Goal == (0, 0)) return;
        double turn = Math.Min(Math.Acos(dot), RampageTurn * seconds) * (r.Way.X * r.Goal.Y - r.Way.Y * r.Goal.X < 0 ? -1 : 1);
        r.Way = (r.Way.X * Math.Cos(turn) - r.Way.Y * Math.Sin(turn), r.Way.X * Math.Sin(turn) + r.Way.Y * Math.Cos(turn));
    }

    // So many cells along the path to the place ahead, as places that lie evenly in time.
    private (double X, double Y)[] RampageTrack((double X, double Y) at, (double X, double Y) way, double looks, double cells)
    {
        const int Parts = 3;
        var from = CellOf(at);
        (int X, int Y) goal = CellOf((at.X + way.X * looks, at.Y + way.Y * looks));
        List<(double X, double Y)> path = [at];
        if (PlayerGround is { } ground)
            path.AddRange(Poe2Pathfinder.Find(ground, from, goal, 0, Poe2ClientReach.Player.Size, [], monster: false, player: true).Waypoints.Where(p => p != from).Select(Centre));
        else path.Add(Centre(PlayerMoveEnd(from, (goal.X - from.X, goal.Y - from.Y), looks)));
        var track = new List<(double X, double Y)> { at };
        int leg = 1;
        for (int k = 0; k < Parts; k++)
        {
            for (double left = cells / Parts; left > 1e-9 && leg < path.Count;)
            {
                double dx = path[leg].X - at.X, dy = path[leg].Y - at.Y, far = Math.Sqrt(dx * dx + dy * dy);
                if (far <= left) (at, left, leg) = (path[leg], left - far, leg + 1);
                else (at, left) = ((at.X + dx / far * left, at.Y + dy / far * left), 0);
            }
            track.Add(at);
        }
        return [.. track];
    }

    // The cursor moved while the key is down: null when no Rampage goes on. In lockstep she turns once the server answers; the answer is
    // that of Shield Charge (ActionSteer), and goes out only when the cell is another one.
    private IReadOnlyList<byte[]>? SteerRampage(uint skillId, (int X, int Y) place, double now)
    {
        if (!Rampages(skillId, now) || _rampage is not { } r) return null;
        if (!ActionSteer || !double.IsNaN(r.Ended) || place == r.Place || now < r.Cast.Start) return [];
        var at = Walk.Cell(now);
        r.Place = place;
        r.Goal = place == at ? r.Way : UnitOf((place.X - at.X, place.Y - at.Y));
        return [InstanceHeldPoe2.ActionTarget(PlayerId, place.X, place.Y, _clientSequence)];
    }

    private IEnumerable<byte[]> LetRampageGo(uint skillId, double now)
    {
        if (Rampages(skillId, now)) _rampage!.LetGo = true;
        return [];
    }

    private static (double X, double Y) UnitOf((double X, double Y) way) =>
        Math.Sqrt(way.X * way.X + way.Y * way.Y) is > 0 and var length ? (way.X / length, way.Y / length) : (0, 0);
}
