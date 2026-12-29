using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Fury of the Mountain (client class with the vtable 0x143837428): a bear's channel. After a start of channel_start_duration_as_%_of_use_time each
/// use time (0x141d7b0a0) is one round of its clip, in which it pounds with the right and then the left paw (mountain_fury.atl: the same shares
/// in all four lengths of the clip). A pound (0x141f23590) hits the area round the paw and sends one Molten Fissure out from there (0x141f24280):
/// <list type="bullet">
/// <item>to the nearest enemy within <see cref="MountainFuryPoe2.TargetCells"/> cells and the cone, in whose direction no fissure of the skill lies
/// within <see cref="MountainFuryPoe2.ApartDegrees"/> degrees; it ends at that enemy;</item>
/// <item>else <see cref="MountainFuryPoe2.LengthCells"/> cells far into the widest gap between the skill's fissures and the cone's edges (0x141f239b0):
/// anywhere in it that far from both, or its middle when it is narrower than twice that.</item>
/// </list>
/// The fissures are those of InstanceSessionPoe2.WarriorFissures.cs.
/// </summary>
/// <remarks>Inferred: the pound is a slam that is no Molten Fissure, so it makes the ones it strikes aftershock; a pound and its fissure are two hits
/// (the client gives the second no list of whom the first struck); letting go ends the channel at once, but not before base_minimum_channel_time_ms.
/// Ours: the place in a wide gap is rolled here (the client rolls it from its action), and the bear does not step towards its enemy
/// (melee_conditional_step_distance). Not here: the Rage for two more fissures (fury_of_the_mountain_spend_X_rage_for_extra_fissures), which nothing gives.</remarks>
public sealed partial class InstanceSessionPoe2
{
    private sealed class MountainChannel(double start, double seconds)
    {
        public double Start => start;
        public double Seconds => seconds;
    }

    private MountainChannel? _mountain;

    static void RegisterMountainFury(SkillRegistryPoe2 registry) =>
        registry.Add(MountainFuryPoe2.Effect, new SkillBehaviourPoe2((s, cast) => s.PoundOn(cast)) { Echo = false, WhileMoving = false, Release = (s, cast) => s.StopPounding(cast) });

    // The channels that go on in the one action the client has.
    private static bool IsOneAction(string? key) => IsCyclone(key) || key is HollowFormEffect or BladeVortexEffect or MountainFuryPoe2.Effect or DuplicityEffect or RampageEffect or ChariotEffect;

    private static double UseShare(SkillCastPoe2 cast, string stat) => (cast.Effect?.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0) / 100.0;

    private IEnumerable<byte[]> PoundOn(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        double from = cast.Start;
        if (!cast.Repeat || _mountain is null)
        {
            _mountain = new(cast.Start, cast.Seconds);
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target));
            from += cast.Seconds * UseShare(cast, "channel_start_duration_as_%_of_use_time");
        }
        _attackFreeAt = from + cast.Seconds;
        if (_playerAction is { } action && action.SkillId == cast.SkillId) _playerAction = action with { End = _attackFreeAt };
        var channel = _mountain;
        for (int k = 0; k < MountainFuryPoe2.Pounds.Count; k++)
        {
            var (share, side) = MountainFuryPoe2.Pounds[k];
            Schedule(from + cast.Seconds * share, t => _mountain == channel ? Pound(cast, side, t) : [], cancellable: true);
        }
        return sent;
    }

    private IEnumerable<byte[]> StopPounding(SkillCastPoe2 cast)
    {
        if (_mountain is not { } channel) return [];
        double least = channel.Start + (cast.Effect?.Sets is [var main, ..] ? main.Stats.GetValueOrDefault("base_minimum_channel_time_ms") : 0) / 1000.0;
        if (cast.Now >= least) return EndPounding(cast, channel, cast.Now);
        Schedule(least, t => _mountain == channel ? EndPounding(cast, channel, t) : [], cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> EndPounding(SkillCastPoe2 cast, MountainChannel channel, double now)
    {
        _mountain = null;
        if (_clientActionSkill != cast.SkillId) return [];
        _attackFreeAt = now + ChannelEndSeconds(cast with { Seconds = channel.Seconds });
        if (_playerAction is { } action && action.SkillId == cast.SkillId) _playerAction = action with { End = _attackFreeAt };
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }

    private List<byte[]> Pound(SkillCastPoe2 cast, double side, double now)
    {
        var sent = new List<byte[]>();
        if (cast.Gem is not { } gem || TriggeredUse(cast.SkillId, gem, now) is not { } use) return sent;
        var at = Walk.Cell(now);
        var held = _heldCast is { } h && h.SkillId == cast.SkillId ? h : cast;
        var aim = held.Target is uint t && MonsterIndex(t) is int seen && MonsterCell(seen, now) is var cell ? (X: cell.X - at.X, Y: cell.Y - at.Y) : held.Aim;
        double faces = aim is (0, 0) ? 0 : Math.Atan2(aim.Y, aim.X);
        use = use with { Aim = aim, Seconds = cast.Seconds, Sequence = cast.Sequence };
        var strike = MountainFuryPoe2.Strike(at, faces, side);
        double radius = SetRadius(use, 0);
        var (min, max) = use.Damage(0);
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, strike, radius + AreaSlack, now)) sent.AddRange(HitMonster(i, min, max, 0, strike, melee: true, now, use, 0));
        sent.AddRange(HitStanding(use, 0, min, max, strike, (c, size) => Distance(c, strike) <= radius + AreaSlack + size, projectile: false, now));
        SlamFissures(use, strike, radius, now);
        // Upheaval's further ones look for their own way as the first does (inferred).
        for (int n = use.Modifiers.Stat(FurtherFissures); n >= 0; n--) CrackMountain(use, at, strike, faces, now);
        sent.AddRange(FissuresTick(now));
        return sent;
    }

    private void CrackMountain(AttackUse use, (int X, int Y) at, (int X, int Y) strike, double faces, double now)
    {
        double cone = use.Value(0, "bear_fury_of_the_mountain_front_facing_cone_angle") * Math.PI / 180;
        var ways = _moltenFissures.Where(f => f.Use.SkillId == use.SkillId && now < f.Until).Select(f => f.Way).OfType<double>().ToList();
        (double Way, (int X, int Y) End)? to = null;
        foreach (var cell in Enumerable.Range(0, _monsters.Count).Where(MonsterAlive).Select(i => MonsterCell(i, now)).Where(c => c != at && Distance(c, at) <= MountainFuryPoe2.TargetCells)
            .OrderBy(c => Distance(c, at)))
        {
            double way = Math.Atan2(cell.Y - at.Y, cell.X - at.X);
            if (MountainFuryPoe2.Between(way, faces) > cone / 2 || ways.Any(w => MountainFuryPoe2.Between(w, way) < MountainFuryPoe2.ApartDegrees * Math.PI / 180)) continue;
            to = (way, cell);
            break;
        }
        if (to is null)
        {
            double way = MountainFuryPoe2.GapWay(faces, cone, ways, _random.NextDouble());
            to = (way, (at.X + (int)Math.Round(MountainFuryPoe2.LengthCells * Math.Cos(way)), at.Y + (int)Math.Round(MountainFuryPoe2.LengthCells * Math.Sin(way))));
        }
        var (goes, end) = to.Value;
        double length = Distance(strike, end);
        var (ux, uy) = length > 0 ? ((end.X - strike.X) / length, (end.Y - strike.Y) / length) : (Math.Cos(goes), Math.Sin(goes));
        var line = OpenLine(strike.X, strike.Y, ux, uy, length);
        var of = new FissureOf(use, now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier) { Way = goes };
        of.Lines.Add(line);
        _fissureRuns.Add(new(of, line, use, [], now));
        double again = Math.Max(0, 1 + use.Value(0, "active_skill_aftershock_damage_+%_final") / 100.0) * (1 + use.Aftershocks.More / 100.0);
        // Rolled for each pound: they all have the channel's one sequence.
        int chance = use.Modifiers.Stat("slam_aftershock_chance_%") + use.Value(0, "slam_aftershock_chance_%") + EmpoweredAftershock(use);
        for (int n = chance / 100 + (_random.Next(100) < chance % 100 ? 1 : 0) + use.Aftershocks.Count; n > 0; n--)
            _fissureRuns.Add(new(of, line, Stronger(use, again), [], now + n * AftershockDelayMs / 1000.0) { Aftershock = true });
        AddMolten(of, use.Value(0, "fury_of_the_mountain_base_maximum_number_of_fissures") + use.Modifiers.LimitAdded, now);
    }
}

/// <summary>The geometry of Fury of the Mountain (<see cref="InstanceSessionPoe2"/>.MountainFury.cs), in cells and radians.</summary>
public static class MountainFuryPoe2
{
    public const string Effect = "BearFuryOfTheMountainPlayer";

    /// <summary>How far a fissure looks for an enemy (0x141f28e54), how long it is without one (0x141f24730), and how far apart two lie
    /// (0x141f245a4, 0x141f23c44).</summary>
    public const double TargetCells = 50, LengthCells = 80, ApartDegrees = 15;

    /// <summary>When in a round the paws strike, as shares of it, and on which side (mountain_fury.atl: 200 and 810 ms of 1200, positions -40 and 40).</summary>
    public static readonly IReadOnlyList<(double Share, double Side)> Pounds = [(200 / 1200.0, -40), (810 / 1200.0, 40)];

    private const double Ahead = 70, WorldPerCell = 250 / 23.0;

    /// <summary>Where a paw strikes: the clip's contact position, turned to where the bear faces.</summary>
    public static (int X, int Y) Strike((int X, int Y) at, double faces, double side)
    {
        var (ux, uy) = (Math.Cos(faces), Math.Sin(faces));
        return (at.X + (int)Math.Round((Ahead * ux - side * uy) / WorldPerCell), at.Y + (int)Math.Round((Ahead * uy + side * ux) / WorldPerCell));
    }

    /// <summary>The angle between two directions.</summary>
    public static double Between(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI));

    /// <summary>The direction a fissure takes with no enemy to go to; <paramref name="roll"/> from 0 to 1.</summary>
    public static double GapWay(double faces, double cone, IEnumerable<double> ways, double roll)
    {
        double[] edges = [-cone / 2, .. ways.Select(w => Math.IEEERemainder(w - faces, 2 * Math.PI)).Where(w => Math.Abs(w) <= cone / 2).Order(), cone / 2];
        var (from, to) = edges.Zip(edges.Skip(1)).MaxBy(g => Math.Round(g.Second - g.First, 9));   // the first of equal ones
        double apart = ApartDegrees * Math.PI / 180;
        return faces + (to - from >= 2 * apart ? from + apart + (to - from - 2 * apart) * roll : (from + to) / 2);
    }
}
