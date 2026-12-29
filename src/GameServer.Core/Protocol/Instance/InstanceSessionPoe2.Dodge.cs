using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The dodge roll (PORTING-POE2.md, "Dodge roll"; static RE of Steam build 26744644). In lockstep the client starts no
/// action by itself: the roll plays only from the server's S→C 0x1c8 for the roll's skill (Actor handler 0x142159130 →
/// StartAction 0x141e4d4d0), so the server answers the roll's 0x1a5 with it: the player's cell as the from-cell, the
/// cell the client aimed at (its use's cell, relative to the player) as the target.
/// <list type="bullet">
/// <item>The roll's action (DodgeRoll, vtable 0x14343d450, OnStartAction 0x141ab5b40) takes its length from
/// dodge_roll_travel_distance × √(1 + movement_velocity_+permyriad / 10000) (0x141ab6890, the action's stats through
/// 0x141980e30: the skill record's stats over the player's). Without a travel distance the movement controller logs
/// "Trying to do pathfinding action movement with base travel distance &lt;= 0" and does not move (0x141b9abc4), so the
/// skill record now carries it (<see cref="Poe2StartingSkills"/>).</item>
/// <item>The direction (0x141b9a610): the Actor's direction walk (+0x400/+0x404, the 0x64 echo's) when there is one,
/// else from the player's cell towards the 0x1c8's target cell (action +0x150). It stays the roll's to its end; where
/// the roll goes in it is looked up again every frame (<see cref="RollTarget"/>).</item>
/// <item>The speed: 1.0 gives the player the clip's root motion (start 0x141ed5850 → Positioned 0x1420f5ac0, step
/// 0x1421af910): fast first, slow at its end (<see cref="RollProgress"/>). Every roll clip (dodge_*_01, BaseDodgeRoll
/// OneRig.amd) is 1000 ms with 500 units (46 cells); movement speed shortens it (<see cref="RollSeconds"/>).</item>
/// <item>The aim: from standing, 1.0 first shortens the target to 3 cells of the player (<see cref="RollAim"/>), so the
/// roll goes one of 16 ways.</item>
/// <item>Re-aims (0x1a8 while Space is held) change nothing: the action's vtable +0x128 is the no-op 0x14010c9b0.</item>
/// <item>A direction move never cancels it (0x141e5e388) and a Move is refused while it plays (0x141e4d5e7).</item>
/// <item>With <see cref="RollFollowsKeysStat"/> in its record the keys turn it; the server sends that with WASD and a gamepad.</item>
/// </list>
/// The walk estimate follows the roll, which no key changes without that stat, without adding walking speed.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Stats keys (Stats.datc64 row + 1): dodge_roll_base_travel_distance (row 17788) and
    /// dodge_roll_travel_distance (row 22521), which the client's stat calculator sums from the base, the
    /// "if (not) dodge rolled recently" parts and the "while surrounded" part (0x1423c0870).</summary>
    public static uint DodgeRollBaseTravelDistanceStat => 0x444cu;
    public static uint DodgeRollTravelDistanceStat => 0x5700u;

    /// <summary>The roll's base travel distance in grid cells: GrantedEffectStatSets 1634 DodgeRollPlayer, ConstantStats
    /// dodge_roll_base_travel_distance = 46 (the clips' 500 units of root motion).</summary>
    public const int DodgeRollBaseTravelDistance = 46;

    /// <summary>The shortest roll in cells (0x141b9ba60 takes max(distance, 10.0)).</summary>
    public const double DodgeRollMinimumDistance = 10;

    /// <summary>How long the roll moves without movement speed, in seconds: the clip's length (every dodge_*_01 clip is
    /// 1000 ms; its stat set has <see cref="UsesAnimationLengthStat"/>).</summary>
    public const double DodgeRollSeconds = 1.0;

    /// <summary>action_attack_or_cast_time_uses_animation_length (Stats row 11502, an ImplicitStat of
    /// GrantedEffectStatSets 2163 DodgeRollPlayer) and the virtual stat the client makes of it (0x1427ed790) and reads
    /// (0x141d7b11a): the action plays its clip at the clip's own length over the action's time factor. Without them the
    /// client asked for the GrantedEffects CastTime of 750 ms instead (0x141d85970), and its rolls took 0.73-0.77 s
    /// (live, 27491293, 2026-12-23, 16 of 16).</summary>
    public static uint UsesAnimationLengthStat => 0x2cefu;
    public static uint VirtualUsesAnimationLengthStat => 0x6aa6u;

    /// <summary>dynamic_target_updating_prioritises_movement_vector, an ImplicitStat of DodgeRollPlayer's stat set: with it in the
    /// roll's record the client turns the roll to the movement keys held (0x141988a20 on 0.5.5h), without it none turns.</summary>
    public static uint RollFollowsKeysStat => 0x4677u;

    /// <summary>How long a roll's 0x1c8 may wait in the Actor's queued slot (+0x248) behind the action in progress before
    /// the client drops it: the roll's action_allowed_queue_time_override_ms = 100 (DodgeRollPlayer ConstantStats; read
    /// at 0x141e4efc5).</summary>
    public const double DodgeRollQueueSeconds = 0.1;

    /// <summary>The roll's stats in its skill record: its base and final travel distance.</summary>
    public static IReadOnlyList<(uint Key, int Value)> DodgeRollRecordStats { get; } = RollRecordStats(PlainRoll);

    /// <summary>virtual_dodge_roll_speed_+% (Stats row 29756): dodge_roll_speed_+% and, not having rolled recently,
    /// dodge_roll_speed_+%_if_not_dodge_rolled_recently (0x142643060).</summary>
    public static uint DodgeRollSpeedStat => 0x743du;

    /// <summary>Whether the player's own stats change the length and the speed of a roll (Game_POE2_ROLL_STATS=0 turns it off). The lab
    /// has seen the client take the roll's new record right before its 0x1c8 (2026-12-26, Lioneye's Glare).</summary>
    public bool RollStats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROLL_STATS") != "0";

    // A roll's stats: dodge_roll_base_travel_distance, dodge_roll_travel_distance and virtual_dodge_roll_speed_+%, and whether the
    // keys or the stick steer it.
    private readonly record struct RollSums(int Base, int Distance, int Speed, bool Steers = false);

    // A property: DodgeRollRecordStats above is made from it, before a field here would be.
    private static RollSums PlainRoll => new(DodgeRollBaseTravelDistance, DodgeRollBaseTravelDistance, 0);

    // Those of the roll's record the client has. The server rolls by them, so both sides always roll the same way.
    private RollSums _rollSent = PlainRoll;

    // In ascending order of the keys: the client looks a stat up by halves.
    private static IReadOnlyList<(uint Key, int Value)> RollRecordStats(RollSums sums) => [.. ((IEnumerable<(uint Key, int Value)>)
    [
        (UsesAnimationLengthStat, 1),
        (DodgeRollBaseTravelDistanceStat, sums.Base), .. sums.Steers ? [(RollFollowsKeysStat, 1)] : Array.Empty<(uint, int)>(),
        (DodgeRollTravelDistanceStat, sums.Distance),
        (VirtualUsesAnimationLengthStat, 1),
        .. sums.Speed != 0 ? [(DodgeRollSpeedStat, sums.Speed)] : Array.Empty<(uint, int)>(),
        (RollPushinessStat, 5),
    ]).OrderBy(s => s.Key)];

    /// <summary>dodge_roll_additional_pathfinder_pushiness_modifier, which the client's roll reads: 5 in every roll the official server sent.</summary>
    public static uint RollPushinessStat => 0x5012u;

    /// <summary>The stun threshold's increase while she rolls (recorded on the official server: from the start of each of 43 rolls to its end or to the sprint).</summary>
    public const int RollStunThreshold = 100;

    // The client's sums (1.0: 0x142822e80 and 0x142643060) for a roll beginning now, before it counts as one itself.
    private RollSums RollSumsAt(double now) => TravelSumsAt(now) with { Steers = MovesByDirection };

    private RollSums TravelSumsAt(double now)
    {
        if (!RollStats) return PlainRoll;
        int relic = _sekhemas is null ? 0 : RelicStat(World.Poe2Relics.Effect.RollDistance);
        if (!World.Poe2PassiveStats.Enabled)
            return new(PlainRoll.Base + relic, PlainRoll.Distance + relic, 0);
        var bag = PassiveStatBag();
        bool recently = PlayerStateOf["have_dodge_rolled_recently"](this, now) != 0;
        int whole = DodgeRollBaseTravelDistance + relic + S(bag, "dodge_roll_base_travel_distance");
        int more = S(bag, recently ? "dodge_roll_travel_distance_+_if_dodge_rolled_recently" : "dodge_roll_travel_distance_+_if_not_dodge_rolled_recently");
        int surrounded = S(bag, "dodge_roll_travel_distance_+_while_surrounded");
        if (surrounded != 0 && PlayerStateOf["virtual_is_surrounded"](this, now) == 0) surrounded = 0;
        return new(whole, whole + more + surrounded, S(bag, "dodge_roll_speed_+%") + (recently ? 0 : S(bag, "dodge_roll_speed_+%_if_not_dodge_rolled_recently")));
    }

    // The roll's record as the client has it, for the skill lists made anew (HandSkills).
    private GrantedSkillPoe2 WithRollStats(GrantedSkillPoe2 skill) => _rollSent == PlainRoll ? skill : skill with { Stats = RollRecordStats(_rollSent) };

    // Before a roll whose stats are others than the client's record has: that record anew (an added id that exists replaces
    // the skill). Also while a roll still plays, for one chained in its last 100 ms: the client's action holds its stats by a
    // counted reference (0x141c175b0), so the roll in progress keeps its own (from the code, not seen live).
    private IEnumerable<byte[]> RollRecordChanged(double now)
    {
        var sums = RollSumsAt(now);
        if (sums == _rollSent) return [];
        _rollSent = sums;
        var record = _player.Skills!.First(s => s.Id == Poe2StartingSkills.DodgeRollId) with { Stats = RollRecordStats(sums) };
        _player = _player with { Skills = [.. _player.Skills!.Select(s => s.Id == record.Id ? record : s)] };
        return [InstanceGemsPoe2.ActorSkills(PlayerId, [record])];
    }

    // The root motion of every plain roll clip, forward and backward alike (BaseDodgeRoll/OneRig.amd, 1.0): the units
    // gone at each sixtieth of the clip, 500 in all.
    private static readonly double[] RollMotion =
    [
        0, 20.7741, 40.973, 60.6063, 79.6834, 98.2138, 116.207, 133.672, 150.619, 167.057,
        182.996, 198.396, 213.208, 227.43, 241.058, 254.089, 266.519, 278.344, 289.562, 300.169,
        310.161, 319.535, 328.287, 336.415, 343.914, 350.782, 357.214, 363.419, 369.413, 375.211,
        380.83, 386.285, 391.591, 396.766, 401.823, 406.78, 411.651, 416.453, 421.202, 425.912,
        430.6, 435.282, 439.973, 444.688, 449.445, 454.258, 459.063, 463.761, 468.321, 472.707,
        476.887, 480.828, 484.495, 487.857, 490.878, 493.526, 495.768, 497.569, 498.897, 499.719,
        500,
    ];

    /// <summary>The part of its way a roll has gone after part <paramref name="time"/> of its time: the clip's root
    /// motion, linear between its samples (0x1421bb110).</summary>
    public static double RollProgress(double time)
    {
        time = Math.Clamp(time, 0, 1);
        return Along(RollMotion, time);
    }

    /// <summary>The direction of a roll from standing, aimed at a cell relative to the player. A player's action whose
    /// target is out of its range (the roll's is 0) has it cut to the range, and when that is within 3 cells, put 3 cells
    /// from the player towards the aim, in whole cells (0x141c1dfb0: 3.0 at 0x141c1e3a7, floor(x + 0.5) in 0x1401d67a0).
    /// The roll takes its angle from there: 16 ways. Live (27491293, 2026-12-23): 16 of 16 rolls of a sweep.</summary>
    public static (int X, int Y) RollAim(int x, int y)
    {
        double length = Math.Sqrt((double)x * x + (double)y * y);
        if (length < 3) return (x, y);
        return ((int)Math.Floor(x * 3 / length + 0.5), (int)Math.Floor(y * 3 / length + 0.5));
    }

    // The root motion of the clip the roll goes on in once the sprint has begun, DodgeRollSprint (dodge_*_01_sprinting, the
    // same file): 638.838 units at 31 of the 37 weapon stances, 630.684 at five (a third of a cell less).
    private static readonly double[] SprintRollMotion =
    [
        0, 20.4828, 40.537, 60.1413, 79.2747, 97.9161, 116.044, 133.638, 150.677, 167.139,
        183.003, 198.287, 213.017, 227.186, 240.786, 253.811, 266.252, 278.103, 289.357, 300.005,
        310.041, 319.457, 328.246, 336.401, 343.914, 350.778, 357.199, 363.397, 369.388, 375.186,
        380.807, 386.473, 392.388, 398.547, 404.941, 411.565, 418.41, 425.471, 432.739, 440.207,
        447.87, 455.719, 463.747, 471.948, 480.314, 488.838, 497.62, 506.737, 516.152, 525.829,
        535.729, 545.816, 556.053, 566.401, 576.824, 587.284, 597.744, 608.167, 618.515, 628.751,
        638.838,
    ];

    /// <summary>The part of its distance a roll has gone after part <paramref name="time"/> of its time when a sprint begins
    /// in it. At the roll's sprint_start the client puts the DodgeRollSprint clip in at the same time (0x141df6b50 →
    /// 0x141ed68e0) and takes the way left from the new clip (0x141ed6b40: distance × (1 − the clip's part)), and that clip
    /// has more of its way still to go: 1.17 of the distance in all.</summary>
    public static double SprintRollProgress(double time)
    {
        const double starts = SprintStartDelay / DodgeRollSeconds;
        return time <= starts ? RollProgress(time) : RollProgress(starts) + Along(SprintRollMotion, time) - Along(SprintRollMotion, starts);
    }

    private static double Along(double[] motion, double time)
    {
        double at = Math.Clamp(time, 0, 1) * (motion.Length - 1);
        int i = Math.Min((int)at, motion.Length - 2);
        return (motion[i] + (motion[i + 1] - motion[i]) * (at - i)) / motion[^1];
    }

    // The roll in progress. Track: where the player is at each frame from Start to End. A monster that moved, a cell the client reported
    // or the sprint's start begins a new track; Began, End and Distance stay the whole roll's: its clip plays on.
    private sealed record DodgeRollMove(double Start, double Began, double End, double Distance, (double X, double Y) Way,
        (double X, double Y)[] Track, bool Sprints = false)
    {
        public (int X, int Y) To => CellOf(Track[^1]);

        /// <summary>Where the roll began, and the bodies its track goes round.</summary>
        public (int X, int Y) Origin { get; init; }
        public List<Poe2Pathfinder.Body> Bodies { get; init; } = [];

        /// <summary>The root motion of a leap that is played in the roll's place (Black Powder Blitz), null for a roll.</summary>
        public double[]? Motion { get; init; }

        /// <summary>The client stands in it although its clip goes on: something is in his way there (RollStandsAsTheClient).</summary>
        public bool Stands { get; init; }

        /// <summary>When an imprisonment stopped it and for how long (HoldRoll).</summary>
        public (double At, double Seconds)? Held { get; init; }

        /// <summary>The cells the clip has moved the player by a time.</summary>
        public double Gone(double now)
        {
            double time = End <= Began ? 1 : (now - Began) / (End - Began);
            return Distance * (Motion is { } own ? Along(own, time) : Sprints ? SprintRollProgress(time) : RollProgress(time));
        }
    }

    private DodgeRollMove? _roll;

    private static (double X, double Y) Centre((int X, int Y) cell) => (cell.X + 0.5, cell.Y + 0.5);

    private static (int X, int Y) CellOf((double X, double Y) at) => ((int)Math.Floor(at.X), (int)Math.Floor(at.Y));

    // 0x14065fcc0.
    private static int RoundUp(double v) => (int)Math.Floor(v + 0.5);

    /// <summary>Whether the player is rolling at <paramref name="now"/>.</summary>
    public bool Rolling(double now) { lock (_lock) return _roll is { Motion: null } r && now < r.End; }

    /// <summary>Whether a dodge roll avoids hits (env Game_POE2_ROLL_AVOIDS=0 turns it off).</summary>
    public static bool RollAvoidsHits { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROLL_AVOIDS") != "0";

    /// <summary>The part of the roll's clip in which it avoids hits: the event ActiveDodgeEventType "dodge" of
    /// GP_dodge_roll_base_01 (base_dodge_roll.atl), from 0 to 0.52852 of its 1.0 s. It sets the Actor's bit +0x2b1 &amp; 0x20
    /// (0x141c240f0), its end clears it (0x141c24140).</summary>
    public const double DodgeWindow = 0.5285199880599976;

    /// <summary>Whether the roll in progress is in its dodge window; a faster roll plays its clip, and so the window, faster.</summary>
    public bool InDodgeWindow(double now)
    {
        lock (_lock) return _roll is { } r && now >= r.Began && now < r.Began + DodgeWindow * (r.End - r.Began);
    }

    // The client's rule (0x141d54746, 0x141cfa668, 0x14221c163): in the dodge window, unless the roll cannot avoid damage
    // (0x142802410: Bulwark or base_dodge_roll_cannot_avoid_damage), a hit of a skill a roll avoids, or any hit with
    // dodge_roll_can_avoid_all_damage. A skill the hit data does not know, and an area without one, is not avoided by the first.
    private bool RollAvoids(World.Poe2Monsters.Attack attack, int monster, bool avoidable, double now)
    {
        if (!RollAvoidsHits || !InDodgeWindow(now) || Keystone(Bulwark)) return false;
        var stats = CombatStatsLocked(now);
        if (S(stats, "base_dodge_roll_cannot_avoid_damage") != 0) return false;
        if (S(stats, "dodge_roll_can_avoid_all_damage") != 0) return true;
        if (monster < 0 || monster >= _monsters.Count || (attack.Effect is null ? !avoidable : !HitTypes.Knows(attack.Effect))) return false;
        return HitTypes.HitOf(_monsters[monster].VarietyId, attack.Projectile is not null, attack.Effect).Dodged;
    }

    /// <summary>Where the roll in progress ends, null when none.</summary>
    public (int X, int Y)? RollEnd { get { lock (_lock) return _roll?.To; } }

    // The client's distance (0x141ab6890): the travel distance × √(1 + movement_velocity_+permyriad / 10000), cut to an
    // int (cvttss2si), with the sprint's increase when the server sent it; at least 10 cells (0x141b9ba60).
    private double RollDistance()
    {
        int permyriad = _sprinting ? SprintPermyriad() : MovementPermyriad;
        if (_rollSent.Distance <= 0) return 0;   // the client logs it and does not move (0x141b9abc4)
        int distance = (int)(MathF.Sqrt(Math.Max(0, permyriad / 10000f + 1)) * _rollSent.Distance);
        return Math.Max(distance, DodgeRollMinimumDistance);
    }

    private double RollSpeedFactor() =>
        Math.Sqrt(Math.Max(0, 1 + (_sprinting ? SprintPermyriad() : MovementPermyriad) / 10000.0));

    // How long a roll starting now takes: 1.0 divides the clip's length by the same root (0x141df68f0, at least 0.01 of
    // the speed), with virtual_dodge_roll_speed_+% as another factor under it.
    private double RollSeconds() => DodgeRollSeconds / Math.Max(0.01, RollSpeedFactor() * Math.Sqrt(Math.Max(0, 1 + _rollSent.Speed / 100.0)));

    // The roll's 0x1a5 (no target object; the cell is relative to the player): its 0x1c8, and the walk estimate follows
    // the roll. Null for any other use.
    private IReadOnlyList<byte[]>? UseDodgeRoll(UseSkillPoe2 use, double now)
    {
        if (use.SkillId != Poe2StartingSkills.DodgeRollId || use.TargetId is not null) return null;
        if (_player.Skills?.Any(s => s.Id == use.SkillId) != true) return null;
        // A roll pressed during a roll would wait in the queued slot and be dropped after 100 ms: only one pressed in the
        // last 100 ms of the roll plays. The client cuts the roll in progress when it reads the 0x1c8 and rolls from where it stands itself, never
        // from the message's from-cell (recorded on the official server, 28 Dec, 1.0.1: 72 of 72 rolls whose line tells the two apart), so the new roll
        // starts now, from where the player is. The official from-cell is off by 1.1 cells (median), 95 % within 2.0, and nothing corrects it: the same here.
        if (_roll is { } rolling && now < rolling.End - DodgeRollQueueSeconds) return [];
        byte[][] record = [.. RollRecordChanged(now)];
        var from = Walk.Cell(now);
        var place = RollBegins(from, now);
        // The roll replaces the action in progress (a new 0x1c8 restarts the Actor's action, StartAction 0x141e4d4d0).
        CancelAttack(now);
        _earth = null;
        _approach = null;
        _attackFreeAt = Math.Min(_attackFreeAt, now);
        (int X, int Y) target = (from.X + use.X, from.Y + use.Y);
        // The direction: the direction walk when the player walks one, else towards the aimed cell, else the facing.
        var walk = Walk.Direction;
        (double X, double Y) way = Walk.Walking ? walk
            : (use.X, use.Y) != (0, 0) ? RollAim(use.X, use.Y)
            : _actionFacing;
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        if (length > 0)
        {
            way = (way.X / length, way.Y / length);
            _actionFacing = ((int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100));
        }
        _roll = Tracked(new DodgeRollMove(now, now, now + RollSeconds(), RollDistance(), way, []) { Origin = from }, place, now);
        List<byte[]> cured = now - _rolledAt < RecentlySeconds ? [] : CureRandomAilment("remove_random_ailment_when_you_dodge_roll_if_not_dodge_rolled_recently", now);
        _rolledAt = now;
        (_rollCounted, _rollAim, _caltropsLeft) = (now, (use.X, use.Y), CaltropRule()?.GetValueOrDefault("skill_buff_grants_caltrops_on_dodge_X_triggers") ?? 0);
        Walk.SetCell(from.X, from.Y, now);
        Walk.PauseUntil(_roll.End);
        RollSpendsFeathers(now);
        LoadOnDodge(now);
        _noFearFrom = now;   // Stoicism: "This Damage Bonus resets if you Dodge Roll or use a Travel Skill"
        return [.. record, StartPlayerAction(from.X, from.Y, target.X, target.Y, use.SkillId, use.Flags), .. SpawnMirage(ProjectedMirage, now), .. LeaveIllusion(from, now), .. LeaveVoidIllusion(from, now), .. GuardForRoll(now), .. Overencumber(now), .. cured];
    }

    // Where a roll's way begins: a walk and a roll that is cut short go on from the exact place, only one who stands begins in the middle of her cell.
    // The named cell is the last middle reached (DirectionWalk.CellAtMiddle), up to a cell behind: from its middle every roll lay 0.5 to 0.7 cells
    // back from the first 0.1 s on (257 rolls recorded on the official server, 28 Dec, 1.0.1).
    private (double X, double Y) RollBegins((int X, int Y) from, double now)
    {
        if (!DirectionWalk.CellAtMiddle) return Centre(from);
        var place = _roll is { } r ? RollPlace(r, now) : Walk.Walking ? Walk.Position(now) : Centre(from);
        var cell = CellOf(place);
        return _playerWalkable?.Invoke(cell.X, cell.Y) == false ? Centre(from) : place;
    }

    // The frames a second the track is made of: the client's in the lab, whose 16 live rolls it reproduces. Another rate
    // moves the end by a cell at most.
    private const int RollFrames = 30;

    /// <summary>Whether a roll goes by the monsters' object_size alone, the player having no size: past a body nearer than a walk may come.
    /// Measured on 285 rolls of the real client (2026-12-27; PORTING-POE2.md, "Bodies in the player's way"), not read in its code. On by
    /// default; env Game_POE2_ROLL_BODIES=0 turns it off: the larger of a body's two sizes and the player's 4, as for a walk.</summary>
    public bool RollBodiesByObjectSize { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROLL_BODIES") != "0";

    /// <summary>Whether a roll looks for its way round the larger of a monster's two sizes, while its own size alone stops the step. The default;
    /// env Game_POE2_ROLL_ROUND_LARGE=0 turns it off: the own size for both.</summary>
    public bool RollRoundLarge { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROLL_ROUND_LARGE") != "0";

    private int RollerSize => RollBodiesByObjectSize ? Poe2ClientReach.Player.ObjectSize : Poe2ClientReach.Player.Size;

    // The roll's track from a place at a time on, by the clip's root motion.
    private DodgeRollMove Tracked(DodgeRollMove roll, (double X, double Y) at, double from)
    {
        roll = roll with { Start = from };
        if (roll.Stands) return roll with { Track = [at, at] };
        // The monsters stay where they are at the track's start: where they go during the roll is not known yet (RollRoundWhatMoved).
        // "Dodge Roll passes through Enemies": none of them is in its way, what stands is (inferred: an object is no enemy).
        var bodies = _walkArea is null ? [] : BodiesNear(CellOf(at), from, living: !RollsThroughEnemies, own: RollBodiesByObjectSize);
        // Six lab rolls at a lone Rhoa (sizes 5 and 8, 2026-12-29) went round it 8.4 to 9.0 cells from its middle; one a monster walks into comes nearer.
        var round = RollBodiesByObjectSize && RollRoundLarge && _walkArea is not null ? BodiesNear(CellOf(at), from, living: !RollsThroughEnemies) : bodies;
        return roll with { Bodies = bodies, Track = CarriedTrack(at, roll.Way, roll.Gone, from, roll.End, moving: from > roll.Began, bodies, RollerSize, round) };
    }

    // How the client carries a body by its PathfindActionComponent (a roll's, and the one an attack's clip starts: GlideByClip), frame by
    // frame (0x141ed5850 at its start, 0x141ed61c0 → 0x141ed62b0 each frame): towards the target, `gone` cells by a time, and while more
    // than a cell is left, on to a new target, always the rest of the way along the direction of the start and round the bodies.
    private (double X, double Y)[] CarriedTrack((double X, double Y) at, (double X, double Y) way, Func<double, double> goneBy, double from, double end,
        bool moving, List<Poe2Pathfinder.Body> bodies, int size = PlayerSize, List<Poe2Pathfinder.Body>? round = null)
    {
        round ??= bodies;       // what the way is searched round; `bodies` stop the step
        double whole = goneBy(end), gone = goneBy(from);
        int frames = Math.Max(1, (int)Math.Round((end - from) * RollFrames));
        var track = new (double X, double Y)[frames + 1];
        track[0] = at;
        var target = way == (0, 0) ? null : RollTarget(CellOf(at), way, whole - gone, moving, round, size);
        for (int i = 1; i <= frames; i++)
        {
            double now = goneBy(from + (end - from) * i / frames), step = now - gone, left = whole - gone;
            gone = now;
            if (target is { } to)
            {
                var (x, y) = Centre(to);
                double dx = x - at.X, dy = y - at.Y, far = Math.Sqrt(dx * dx + dy * dy);
                // Whole cells can put the target a little further than the way left; it is reached all the same (live, 16 of 16).
                if (far > left && left > 0) step *= far / left;
                var next = far <= step ? (x, y) : (at.X + dx * step / far, at.Y + dy * step / far);
                // A carried player has no size of his own: only a body's own disc stops him (0x1420f4710).
                if (!StepsInto(bodies, CellOf(at), CellOf(next))) at = next;
                if (whole - gone > 1) target = RollTarget(CellOf(at), way, whole - gone, moving: true, round, size) ?? target;
            }
            track[i] = at;
        }
        return track;
    }

    // Where such a track has brought him, `share` of its time gone.
    private (int X, int Y) TrackCell((double X, double Y)[] track, double share)
    {
        double at = Math.Clamp(share, 0, 1) * (track.Length - 1);
        int i = Math.Min((int)at, track.Length - 2);
        var (a, b) = (track[i], track[i + 1]);
        var cell = CellOf((a.X + (b.X - a.X) * (at - i), a.Y + (b.Y - a.Y) * (at - i)));
        // Between two cells of the line the straight way can touch the corner of a blocked one.
        return _playerWalkable?.Invoke(cell.X, cell.Y) == false ? CellOf(a) : cell;
    }

    // Whether a roll's step goes into a body the player does not stand in already.
    private static bool StepsInto(List<Poe2Pathfinder.Body> bodies, (int X, int Y) from, (int X, int Y) to)
    {
        foreach (var body in bodies)
            if (Poe2Bodies.Blocks(to, 0, body) && !Poe2Bodies.Blocks(from, 0, body)) return true;
        return false;
    }

    // The cell a roll heads for with some way left (0x141ed7010, 0x141ed6bd0, 0x141edfe30): the client searches a path to
    // the cell that way ahead (at least 10 cells), then goes straight towards the path's first waypoint for the whole way
    // left, up to the last open cell on that line. So a roll into a wall slides along it and keeps its whole way, as the
    // goal moves on with it each frame. Null: it does not move (its start, with no path) or keeps its target (the first two
    // cells of the new line are not open, 0x141edfbf0).
    private (int X, int Y)? RollTarget((int X, int Y) from, (double X, double Y) way, double left, bool moving,
        List<Poe2Pathfinder.Body> bodies, int size)
    {
        double ahead = Math.Max(left, DodgeRollMinimumDistance);
        var node = RollNode(from, (from.X + RoundUp(way.X * ahead), from.Y + RoundUp(way.Y * ahead)), bodies, size);
        if (node == from && !moving) return null;
        double dx = node.X - from.X, dy = node.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        // Without a path while moving the client's angle is atan2(0, 0): east.
        (dx, dy) = length > 0 ? (dx / length, dy / length) : (1, 0);
        (int X, int Y) end = (from.X + RoundUp(dx * left), from.Y + RoundUp(dy * left));
        var reached = TraceRoll(from, end, out int open);
        return moving && open < 2 ? null : reached;
    }

    // The first cell to walk to on the client's own path (0x1421c1fc0) to a cell; the player's own without a path. The client
    // stores the path's end first and the player's cell last (0x1421bdcb9, 0x1421bdfbb) and takes the entry before the
    // last (0x141ed71cf). Without the
    // area's walk values: the cell itself.
    private (int X, int Y) RollNode((int X, int Y) from, (int X, int Y) goal, List<Poe2Pathfinder.Body> bodies, int size)
    {
        if (_walkArea is null || TraceRoll(from, goal, out _) == goal
            && LineCells(from, goal).All(c => !bodies.Any(b => Poe2Bodies.Blocks(c, size, b)))) return goal;
        var path = PlayerPath(from, goal, bodies, size);
        return path.Count > 1 ? path[1] : from;
    }

    // The client's line over the cells (0x141edfe30): the last open one before a blocked one, and how many there are after
    // the first. The cells beside a diagonal step do not count.
    private (int X, int Y) TraceRoll((int X, int Y) from, (int X, int Y) end, out int cells)
    {
        var at = from;
        cells = 0;
        foreach (var next in LineCells(from, end))
        {
            if (_playerWalkable?.Invoke(next.X, next.Y) == false) break;
            at = next;
            cells++;
        }
        return at;
    }

    // The cells of that line after the first.
    private static IEnumerable<(int X, int Y)> LineCells((int X, int Y) from, (int X, int Y) end)
    {
        int dx = Math.Abs(end.X - from.X), dy = Math.Abs(end.Y - from.Y);
        int sx = Math.Sign(end.X - from.X), sy = Math.Sign(end.Y - from.Y), far = Math.Max(dx, dy), across = Math.Min(dx, dy);
        int error = -(far / 2);
        var at = from;
        for (int i = 0; i < far; i++)
        {
            error += across;
            bool both = error > 0;
            if (both) error -= far;
            at = dy > dx ? (both ? at.X + sx : at.X, at.Y + sy) : (at.X + sx, both ? at.Y + sy : at.Y);
            yield return at;
        }
    }

    private (int X, int Y) RollCell(DodgeRollMove r, double now) => TrackCell(r.Track, r.End <= r.Start ? 1 : (now - r.Start) / (r.End - r.Start));

    // The same, not cut to a cell.
    private static (double X, double Y) RollPlace(DodgeRollMove r, double now)
    {
        double at = (r.End <= r.Start ? 1 : Math.Clamp((now - r.Start) / (r.End - r.Start), 0, 1)) * (r.Track.Length - 1);
        int i = Math.Min((int)at, r.Track.Length - 2);
        var (a, b) = (r.Track[i], r.Track[i + 1]);
        return (a.X + (b.X - a.X) * (at - i), a.Y + (b.Y - a.Y) * (at - i));
    }

    // The client looks for its way round the bodies anew in each frame (0x141ed61c0), and they walk meanwhile. How often the
    // server looks whether they have moved is ours.
    private const double RollLooksEvery = 0.1;

    private void RollRoundWhatMoved(double now)
    {
        if (_roll is not { Motion: null, Stands: false } r || now >= r.End || now - r.Start < RollLooksEvery || _walkArea is null || RollsThroughEnemies) return;
        var at = RollPlace(r, now);
        if (BodiesNear(CellOf(at), now, own: RollBodiesByObjectSize).ToHashSet().SetEquals(r.Bodies)) return;
        RollTravelled(r, now);
        _roll = Tracked(r, at, now);
    }

    // The client's cell in a roll is where it was a moment ago (the stop names the one of its last update), while the clip's time runs
    // alike on both sides. So a cell beside the server's way moves the roll over by what lies between that way and the cell, and the
    // roll keeps what it has gone. No further from its start than the clip has carried him, nor over a wall: then the server's way counts.
    // The records name a new cell every second frame (2026-12-27), so one is up to three frames old here: a roll that went round something
    // is told from one that did not by a few cells along the same line.
    private const double RollBesideSlack = 4, RollRecordAge = 0.05;     // ours

    private (double X, double Y)? RollMovedOver(DodgeRollMove r, (int X, int Y) client, double now)
    {
        var (dx, dy) = Walk.BesideWay(client.X, client.Y, WalkRecords && Walk.LedByRecords(now) ? RollRecordAge : ClientTrailSeconds, now);
        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 1) return null;
        var at = RollPlace(r, now);
        (double X, double Y) to = (at.X + dx, at.Y + dy);
        double gone = Math.Sqrt(Math.Pow(to.X - r.Origin.X - 0.5, 2) + Math.Pow(to.Y - r.Origin.Y - 0.5, 2));
        return gone <= r.Gone(now) + RollBesideSlack && TraceRoll(CellOf(at), CellOf(to), out _) == CellOf(to) ? to : null;
    }

    // The way he came too, or the client's next cell, again of a moment ago, would lie beside it.
    private void MoveRollOver(DodgeRollMove r, (double X, double Y) to, double now)
    {
        var at = RollPlace(r, now);
        Walk.MoveOver(to.X - at.X, to.Y - at.Y, now);
        var cell = CellOf(to);
        Walk.SetCell(cell.X, cell.Y, now);
    }

    // A 0x63 while the roll plays, a new direction, the stop or a record of the walk contract (InstanceSessionPoe2.WalkRecords.cs): only its cell counts.
    private void RollAsTheClient((int X, int Y) client, double now)
    {
        if (_roll is not { } r || now < r.Start || now >= r.End || client == (0, 0) || RollStandsAsTheClient(r, client, now)
            || RollMovedOver(r, client, now) is not { } to) return;
        RollTravelled(r, now);
        MoveRollOver(r, to, now);
        _roll = Tracked(r, to, now);
        Walk.PauseUntil(Math.Max(r.End, WalkHeldUntil));   // as in RollTick
    }

    // The client's roll stops for good or for a while where a body stands that is elsewhere here, and the server's went on: 18 cells in 0.6 s (the real
    // client, 2026-12-27 14:00:56, among a pack whose monsters stood up to 19 cells from the server's). So a cell it names again, while the clip has
    // moved him some cells, is where he stands; a new one after it sets him going again from there. How long and how far are ours.
    private const double RollStandsAfter = 0.15, RollStandsShort = 3;
    private ((int X, int Y) Cell, double Since) _rollNamed;

    private bool RollStandsAsTheClient(DodgeRollMove r, (int X, int Y) client, double now)
    {
        bool same = _rollNamed.Cell == client && _rollNamed.Since >= r.Began && _rollNamed.Since <= now;
        if (!same) _rollNamed = (client, now);
        if (r.Stands ? same : !same || now - _rollNamed.Since < RollStandsAfter || r.Gone(now) - r.Gone(_rollNamed.Since) < RollStandsShort) return r.Stands;
        if (!r.Stands && Distance(client, RollCell(r, now)) <= 1) return false;
        if (Distance(client, r.Origin) > r.Gone(now) + RollBesideSlack || _playerWalkable?.Invoke(client.X, client.Y) == false) return r.Stands;
        RollTravelled(r, now);
        MoveRollOver(r, Centre(client), now);
        _roll = Tracked(r with { Stands = !r.Stands }, Centre(client), now);
        Walk.PauseUntil(Math.Max(r.End, WalkHeldUntil));
        return true;
    }

    private double _rollCounted;          // up to when the way rolled has been counted
    private (int X, int Y) _rollAim;      // where the roll was aimed, from the player

    // The way rolled since the last count, along the track: Cast on Dodge's energy, for each metre (a hundred units).
    private void RollTravelled(DodgeRollMove r, double now)
    {
        double from = Math.Max(_rollCounted, r.Start), to = Math.Min(now, r.End);
        if (to <= from || r.Motion is not null) return;     // a leap is no dodge roll
        _rollCounted = to;
        double At(double time) => (time - r.Start) / (r.End - r.Start) * (r.Track.Length - 1);
        (double X, double Y) Place(double at)
        {
            int i = Math.Min((int)at, r.Track.Length - 2);
            return (r.Track[i].X + (r.Track[i + 1].X - r.Track[i].X) * (at - i), r.Track[i].Y + (r.Track[i + 1].Y - r.Track[i].Y) * (at - i));
        }
        double cells = 0;
        for (double at = At(from), end = At(to); at < end;)
        {
            double next = Math.Min(end, Math.Floor(at) + 1);
            var (a, b) = (Place(at), Place(next));
            cells += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            at = next;
            ScatterCaltrops(r.Gone(r.Start + (r.End - r.Start) * at / (r.Track.Length - 1)) / r.Distance, CellOf(b), now);
        }
        GainEnergy(EnergyOnDodge, cells * UnitsPerCell / 100, Poe2StartingSkills.DodgeRollId, -1, now, _rollAim);
    }

    /// <summary>Whether an imprisonment (the King in the Mists' Punishment, voodoo_king_punishment_moving) stops the player's roll where it is, the rest of it
    /// played when it ends (env <c>Game_POE2_ROLL_IMPRISONED</c>, on unless "0": it rolls on meanwhile). The real client, 29 Dec, 1.0.1, three rolls: the clip's time
    /// stood for the whole 3.0 s and went on from there. Here she rolled up to 46 cells away, and he went for that place. A freeze or a stun in a roll is not this
    /// case: not recorded, and by the client's code they interrupt the action.</summary>
    public static bool RollImprisoned { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROLL_IMPRISONED") != "0";

    // The imprisonment has begun, or its end has changed: the roll's times move by as much.
    private void HoldRoll(double now)
    {
        if (!RollImprisoned || _roll is not { } r) return;
        bool held = r.Held is { } h && now < h.At + h.Seconds;
        if (!held && (now >= _playerImprisonedUntil || now >= r.End)) return;
        var (at, had) = held ? r.Held!.Value : (now, 0);
        double seconds = Math.Max(0, _playerImprisonedUntil - at), more = seconds - had;
        if (held && more == 0) return;
        if (!held) RollTravelled(r, now);
        _roll = Tracked(r with { Began = r.Began + more, End = r.End + more, Held = (at, seconds) }, RollPlace(r, now), at + seconds);
    }

    // Moves the walk estimate along the roll (first thing in each message and frame); at its end the player stands at its
    // end cell and walks on in the stored direction from then. A dead player's roll stops where it is.
    private void RollTick(double now)
    {
        BackflipTick(now);
        HeldAgainstTick(now);
        FreeHeldWalk(now);
        if (_roll is { } r)
        {
            if (_playerLife > 0) RollTravelled(r, now);
            if (_playerLife <= 0)
            {
                var at = RollCell(r, now);
                Walk.SetCell(at.X, at.Y, now);
                Walk.PauseUntil(now);
                _roll = null;
                return;
            }
            if (now < r.End)
            {
                var cell = RollCell(r, now);
                Walk.SetCell(cell.X, cell.Y, now);
                Walk.PauseUntil(Math.Max(r.End, WalkHeldUntil));   // a stun or a freeze during it outlasts it
                RollRoundWhatMoved(now);
                return;
            }
            Walk.SetCell(r.To.X, r.To.Y, r.End);
            HeadAsRolled(r);
            _roll = null;
        }
    }

    // A sprint after a roll turns from the way rolled to the direction held: the client turns from the angle the object
    // has then (+0x454, read at 0x1421ff99e), not from one kept from before the roll. That this angle is the roll's way
    // when the roll ends is our reading, not seen live. A roll that a wall kept in its cell still faced its way.
    private void HeadAsRolled(DodgeRollMove r)
    {
        var end = r.Track[^1];
        int i = r.Track.Length - 1;
        while (i > 0 && r.Track[i] == end) i--;
        var (x, y) = r.Track[i] != end ? (end.X - r.Track[i].X, end.Y - r.Track[i].Y) : _actionFacing;
        Walk.Head(x, y);
    }

    // A direction move while rolling: the client keeps the roll whatever the direction (0x141e5e388: no cancel for the
    // DodgeRoll action type 0xed4c) and walks the stored direction once it ends.
    private bool RollKeepsMove(double now) => _roll is { } r && now < r.End;

    // A key pressed, changed or let go in a roll changes nothing of it: the client's roll keeps the angle of its start (+0x48), its
    // re-aim is a no-op (0x14010c9b0) and a direction never cancels it (0x141e5e388). The walk takes the keys as they are when it ends.
    // Not so when its record has RollFollowsKeysStat (WASD, a gamepad): the rest of its way goes along the keys held, whatever way it began;
    // with every key let go it keeps the last way.
    private void SteerRoll(int dx, int dy, double now)
    {
        if (!_rollSent.Steers || (dx, dy) == (0, 0) || _roll is not { Motion: null, Stands: false } r || now < r.Start || now >= r.End) return;
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        (double X, double Y) way = (dx / length, dy / length);
        if (Math.Abs(way.X - r.Way.X) < 0.01 && Math.Abs(way.Y - r.Way.Y) < 0.01) return;
        RollTravelled(r, now);
        _actionFacing = ((int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100));
        _roll = Tracked(r with { Way = way }, RollPlace(r, now), now);
    }

    // The sprint begins at the roll's sprint_start (InstanceSessionPoe2.Sprint.cs): the roll goes on to its end in the
    // sprint's clip (SprintRollProgress), and the walk at the sprint's speed follows it.
    private void RollIntoSprint(double now)
    {
        if (_roll is not { Sprints: false, Motion: null } r || now >= r.End) return;
        double starts = Math.Max(r.Start, r.Began + (r.End - r.Began) * SprintStartDelay / DodgeRollSeconds);
        if (now < starts) return;
        double at = (starts - r.Start) / (r.End - r.Start) * (r.Track.Length - 1);
        int i = Math.Min((int)at, r.Track.Length - 2);
        var (a, b) = (r.Track[i], r.Track[i + 1]);
        RollTravelled(r, starts);
        _roll = Tracked(r with { Sprints = true }, (a.X + (b.X - a.X) * (at - i), a.Y + (b.Y - a.Y) * (at - i)), starts);
        RollTick(now);
    }

    // The roll's movement ends where it is: its action was cut.
    private void CutRoll(double now)
    {
        if (_roll is not { } r || now >= r.End) return;
        RollTick(now);
        _roll = null;
        Walk.PauseUntil(now);
        HeadAsRolled(r);
    }
}
