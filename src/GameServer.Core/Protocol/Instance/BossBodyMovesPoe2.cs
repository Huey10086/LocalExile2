using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The client action class that moves a boss's body for a skill (ActiveSkills.ActionType of the skill's
/// ActiveSkills row), as far as the server tracks it (<see cref="BossBodyMovesPoe2"/>).</summary>
public enum BossBodyMoveKind
{
    /// <summary>No body move the server follows (melee, spells, empty actions, and the charges not decoded yet).</summary>
    None,
    /// <summary>ActionTypes DashToTarget / DashAttackToTarget: a leap or dash to a point near the target.</summary>
    DashToTarget,
    /// <summary>ActionTypes Teleport: an instant move to the action's target cell at the clip's first contact.</summary>
    Teleport,
    /// <summary>ActionTypes ShieldCharge: a run from the action's start along the line to the target, past it by
    /// <c>shield_charge_extra_distance</c>, at the action's movement speed.</summary>
    ShieldCharge,
    /// <summary>ActionTypes MinotaurBurrow (not decoded): he dives, goes to the action's target cell under the ground and comes up. Followed only for
    /// a move that says where (<see cref="BossMovePoe2.Goes"/>), by times recorded on the official server.</summary>
    Burrow,
}

/// <summary>
/// How the client moves a boss for its body-move skills (Agents/docs/poe2-act1-bosses.md, "Body moves"), so the server's
/// estimate of the boss stands where the client puts it and the move's hit lands there. Steam build 26744644, static
/// (capstone; scripts/re/poe2/action_registry.py lists the action factories). The client runs these actions itself from
/// the server's S→C 0x1c8 (lockstep: no walk message moves the boss meanwhile).
/// <list type="bullet">
/// <item><b>DashToTarget</b> (registered at 0x1413ebafe, factory 0x1413fc770, vtable 0x1432762a8) and
/// <b>DashAttackToTarget</b> (0x1414793ce, factory 0x141484e90, vtable 0x14321b560, the same slots): the factory keeps
/// <c>walk_emerge_extra_distance</c> as a float (+0x420, 0x1413fc8c0). The animation-event slot (+0x200, 0x141b0d9e0)
/// starts the move on <c>leave_ground</c> (event hash 0xf1d5) and keeps the time to the next <c>hit_ground</c> (0xf2b2)
/// at the clip's rate (+0x424); <c>hit_ground</c> stops it. At <c>leave_ground</c> (+0x800, 0x141b0dfd0) the end cell is
/// worked out (0x141b0e240, <see cref="DashDestination"/>) from the boss's cell and the target object's cell then (else
/// the 0x1c8's target cell), and the boss moves there in a straight line over that time (speed = distance / +0x424).</item>
/// <item><b>Teleport</b> (ActiveSkills teleport and teleport_no_los; registered at 0x1413ea5d9, factory 0x1413f8ea0,
/// vtable 0x1432d8548): the start (+0x1a0, 0x141517c10) keeps the boss's cell and the 0x1c8's target cell (+0x150 →
/// +0x42c); with <c>skill_behaviour_variation</c> 0 or 1 nothing changes it (0x141ae88f0 works out other cells only for
/// the variations 2–7, which no Act 1 boss teleport has). The first contact (+0x7b8, 0x141517420) puts the boss on that
/// cell (Positioned, its centre: (cell + ½) × 250/23 units). In 1.0 (start 0x1417401e0, contact 0x141e45d90) the variation 1 has
/// a cell of its own too: <see cref="TeleportCell"/>.</item>
/// The client reads a skill's stats from its Actor record only (<see cref="Poe2SkillRecordStats"/>), so the boss skill
/// records carry the stats these actions read (<see cref="RecordStats"/>) and the server works with the same numbers.
/// <item><b>ShieldCharge</b> (registered at 0x141477c1a, factory 0x14147adb0, vtable 0x143230c68; 2026-12-05): the
/// factory keeps <c>skill_behaviour_variation</c> at +0x490 (0x14147af49). The start (+0x1a0, 0x141c7b370) asks its speed
/// (0x141c7d270 → 0x141a7ee30, <see cref="ShieldChargeSpeed"/>; a speed of 0 ends the action at once) and, with variation
/// 0 (every boss charge: none has the stat), plays its clip at once and sets its end (0x141c7bc20,
/// <see cref="ShieldChargeEnd"/>): the run starts with the action, no wind-up. The collision callback (0x141c7cce0)
/// compares the object it ran into with the target object (+0x148): with <c>shield_charge_continue_past_target</c> (every
/// boss charge has the flag) it hits it (0x141c7d840, then the contact handler +0x818) and runs on, else it stops there.
/// The run itself is a straight line here, cut by the walk map (the client's mover is not decoded further).</item>
/// <item>Measured on a live client (build 27491293, <see cref="ChargeStop"/>; Agents/docs/poe2-act1-bosses.md): the body
/// leaves about 0.8 s after the action, and without the charge stats in the record it stops short of the player.</item>
/// </list>
/// Not followed: MinotaurBurrow. A boss's table charge (0x141477be7) is Poe2TableCharge, the clips' MoveEvents (an .ao <c>MoveEventType</c>)
/// are InstanceSessionPoe2.ClipMoves.cs for monsters and InstanceSessionPoe2.CompanionClipMoves.cs for companions.
/// </summary>
public static class BossBodyMovesPoe2
{
    /// <summary>Whether bosses' body moves are followed and their records carry the stats the client's action reads (env
    /// <c>Game_POE2_BOSS_BODY_MOVES=0</c> turns both off: the boss stays where the server has it, as before).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_BODY_MOVES") != "0";

    /// <summary>Whether bosses start their ShieldCharges (env <c>Game_POE2_SHIELD_CHARGE=1</c>). Off: the client does not make
    /// the run (live 2026-12-26: the Bloated Miller stood for the 1.03 s of a recorded charge, and in the fight he was put
    /// 55 cells on by the next walk message), so a charge is a jump there. Why is not known; the decoding above was
    /// read in build 26744644.</summary>
    public static bool ShieldChargeStarts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHIELD_CHARGE") == "1";

    /// <summary>The body-move class of an ActiveSkills Id (ActiveSkills.ActionType: dash_to_target 403 → DashToTarget,
    /// dash_attack_to_target 811 → DashAttackToTarget, teleport 293 and teleport_no_los 294 → Teleport).</summary>
    public static BossBodyMoveKind KindOf(string? active) => active switch
    {
        "dash_to_target" or "dash_attack_to_target" => BossBodyMoveKind.DashToTarget,
        "teleport" or "teleport_no_los" => BossBodyMoveKind.Teleport,
        "shield_charge" => BossBodyMoveKind.ShieldCharge,
        _ => BossBodyMoveKind.None,
    };

    /// <summary>The stats each body-move class reads from its skill (stat_reads.py over the classes' code):
    /// DashToTarget <c>leap_slam_minimum_distance</c> (0x2a81 at 0x141b0e4ab), <c>skill_maximum_travel_distance</c>
    /// (0x34c5 at 0x141b0e4fb), <c>walk_emerge_extra_distance</c> (0x17e5 at 0x1413fc8c0); Teleport
    /// <c>teleport_additional_distance_between_self_and_target</c> (0x27f7 at 0x141ae8927) and
    /// <c>leap_slam_minimum_distance</c> (0x141ae8a62), used by its variations 2–7 only.</summary>
    public static readonly IReadOnlyDictionary<BossBodyMoveKind, string[]> StatsRead = new Dictionary<BossBodyMoveKind, string[]>
    {
        [BossBodyMoveKind.DashToTarget] = ["leap_slam_minimum_distance", "skill_maximum_travel_distance", "walk_emerge_extra_distance"],
        [BossBodyMoveKind.Teleport] = ["teleport_additional_distance_between_self_and_target", "leap_slam_minimum_distance"],
        [BossBodyMoveKind.ShieldCharge] = ["shield_charge_extra_distance", "virtual_action_speed_+%", "movement_velocity_cap"],
        // Its speed under the ground: his run's, more by this (1.0.1: 0x141d6e373); without it the Devourer came up after twice the time.
        [BossBodyMoveKind.Burrow] = ["emerge_speed_+%"],
    };

    /// <summary>The record stat a ShieldCharge's speed reads for its skill's own movement bonus: the action's stats are the
    /// record's over the owner's (0x141980e30), and its speed (0x141a7ee30) reads the final <c>movement_velocity_+permyriad</c>
    /// (0xec), a virtual stat the server computes as it does for a magic monster's walk (<see cref="Poe2MonsterRarity"/>):
    /// the skill's <c>base_movement_velocity_+%</c> × 100 (the Miller's charges 69 % → 6900).</summary>
    public const string MovementPermyriad = "movement_velocity_+permyriad", BaseMovementPercent = "base_movement_velocity_+%";

    /// <summary>The stats a boss skill's Actor record carries for its body move (the constant stats of its set that its
    /// action reads), empty for none or when <see cref="Enabled"/> is off.</summary>
    public static IReadOnlyList<(uint Key, int Value)> RecordStats(string active, IReadOnlyDictionary<string, int>? stats)
    {
        if (!Enabled || stats is null || !StatsRead.TryGetValue(active == "minotaur_burrow" ? BossBodyMoveKind.Burrow : KindOf(active), out var read)) return [];
        var list = new List<(uint Key, int Value)>();
        foreach (string name in read)
            if (stats.TryGetValue(name, out int v) && v != 0 && Poe2SkillStatKeys.ByName.TryGetValue(name, out uint key)) list.Add((key, v));
        if (KindOf(active) == BossBodyMoveKind.ShieldCharge && stats.TryGetValue(BaseMovementPercent, out int percent) && percent != 0
            && Poe2SkillStatKeys.ByName.TryGetValue(MovementPermyriad, out uint mv))
            list.Add((mv, percent * 100));
        return list.OrderBy(p => p.Key).ToList();
    }

    /// <summary>
    /// Where a DashToTarget action ends (0x141b0e240): the vector from the boss to the target, its length d (0x14016cb50)
    /// raised to <paramref name="minimumDistance"/> (<c>leap_slam_minimum_distance</c>, max 0x1401528b0) and, when
    /// <paramref name="maximumTravel"/> (<c>skill_maximum_travel_distance</c>) is not 0, cut to it (min 0x1401528a0);
    /// then, when <paramref name="extra"/> (<c>walk_emerge_extra_distance</c>) is above 0 or d is above −extra, the vector
    /// scaled to d + extra with the client's half-up rounding (0x14016cc10); otherwise the target itself. All in grid
    /// cells (Positioned +0x444). A boss on its target leaps nowhere (the facing case, 0x141b0e2e3, is not taken). The
    /// result is the last cell of the line <paramref name="walkable"/> accepts before one <paramref name="crosses"/> refuses
    /// (the line walk 0x141b121c0, <see cref="Poe2MoveEnd"/>).
    /// </summary>
    public static (int X, int Y) DashDestination((int X, int Y) from, (int X, int Y) target, int minimumDistance, int maximumTravel,
        int extra, Func<int, int, bool>? walkable = null,
        Func<int, int, bool>? crosses = null)
    {
        var v = (X: target.X - from.X, Y: target.Y - from.Y);
        if (v.X == 0 && v.Y == 0) return from;
        float length = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        float d = MathF.Max(length, minimumDistance);
        if (maximumTravel != 0) d = MathF.Min(d, maximumTravel);
        if (extra > 0 || d > -extra) v = GeometryTriggerRun.ScaleTo(v, d + extra);
        var end = (from.X + v.X, from.Y + v.Y);
        return walkable is null ? end : Poe2MoveEnd.Of(from, end, walkable, crosses ?? walkable);
    }

    /// <summary>
    /// Where a ShieldCharge ends (0x141c7bc20, at the action's start): with <paramref name="extra"/>
    /// (<c>shield_charge_extra_distance</c>, stat 0x1c6) not 0, the target cell moved on along the line from the boss by
    /// that many cells, the vector scaled by max(0, (extra + d) / d) (0x14016cb70); with 0 the target cell itself (a
    /// charge that ends on the player's cell, the Miller's Near). Cut where <paramref name="walkable"/> refuses a cell.
    /// </summary>
    public static (int X, int Y) ShieldChargeEnd((int X, int Y) from, (int X, int Y) target, int extra, Func<int, int, bool>? walkable = null,
        Func<int, int, bool>? crosses = null)
    {
        var v = (X: target.X - from.X, Y: target.Y - from.Y);
        if (v.X == 0 && v.Y == 0) return from;
        if (extra != 0)
        {
            float d = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
            v = GeometryTriggerRun.ScaleTo(v, MathF.Max(0, d + extra));
        }
        var end = (from.X + v.X, from.Y + v.Y);
        return walkable is null ? end : Poe2MoveEnd.Of(from, end, walkable, crosses ?? walkable);
    }

    /// <summary>
    /// A ShieldCharge's speed in cells per second (0x141a7ee30, the value it keeps at +0x48c): the mover's base speed
    /// (the Pathfinding component's <c>+0x550</c>, MonsterVarieties MovementSpeed for a monster) × (1 +
    /// <c>movement_velocity_+permyriad</c> / 10000) × (1 + max(<c>virtual_action_speed_+%</c>, −100) / 100, when not 0)
    /// ÷ the action's speed factor (vtable +0x6f0, 1 for a boss at its normal speed), cut to <c>movement_velocity_cap</c>
    /// when that is above 0 (0x1401528a0). The constants 10000 (0x1436246cc) and 100 (0x143623754) are the client's.
    /// </summary>
    public static double ShieldChargeSpeed(double baseCellsPerSecond, int movementPermyriad, int actionSpeedPercent = 0, int cap = 0,
        double actionSpeedFactor = 1)
    {
        double speed = (movementPermyriad + 10000.0) / 10000.0;
        if (actionSpeedPercent != 0) speed *= Math.Max(actionSpeedPercent, -100) / 100.0 + 1;
        speed = speed * baseCellsPerSecond / (actionSpeedFactor > 0 ? actionSpeedFactor : 1);
        return cap > 0 ? Math.Min(speed, cap) : speed;
    }

    /// <summary>When a ShieldCharge running from <paramref name="from"/> to <paramref name="end"/> at
    /// <paramref name="cellsPerSecond"/> reaches <paramref name="target"/>'s place on its course (seconds from its start;
    /// the collision with the target object, 0x141c7cce0): the target projected onto the course, clamped to it; null when
    /// the course passes farther than <paramref name="reachCells"/> from the target.</summary>
    public static double? ShieldChargeContact((int X, int Y) from, (int X, int Y) end, (int X, int Y) target, double cellsPerSecond,
        double reachCells)
    {
        double dx = end.X - from.X, dy = end.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (cellsPerSecond <= 0) return null;
        if (length == 0) return Math.Sqrt(Math.Pow(target.X - from.X, 2) + Math.Pow(target.Y - from.Y, 2)) <= reachCells ? 0 : null;
        double along = Math.Clamp(((target.X - from.X) * dx + (target.Y - from.Y) * dy) / length, 0, length);
        double px = from.X + dx / length * along, py = from.Y + dy / length * along;
        if (Math.Sqrt(Math.Pow(target.X - px, 2) + Math.Pow(target.Y - py, 2)) > reachCells) return null;
        return along / cellsPerSecond;
    }

    /// <summary>
    /// Where a Teleport ends in the 1.0 client (0x141e46270), or null when he stays. Variation 0: the 0x1c8's target cell. 1, 3 and 4, worked out
    /// at the start: <paramref name="extra"/> (teleport_additional_distance_between_self_and_target) cells from the target towards himself, and on
    /// the nearest free ring round that; without the stat he stayed in all three uses filmed (the code read would put him beside her: why it does
    /// not is open). 2 and 5, at the clip's contact: behind the target by the way it faces, extra + both sizes + 3 cells away, or on the nearest
    /// free ring round that. A ring (0x141e45f00) begins at both object sizes and is searched from the corner the action's
    /// <paramref name="sequence"/> gives; none free: his own cell. 6 and 7 are not followed.
    /// </summary>
    public static (int X, int Y)? TeleportCell(int variation, int extra, (int X, int Y) from, (int X, int Y) target, int size, int targetSize,
        (double X, double Y) facing, int sequence, Func<(int X, int Y), bool> free)
    {
        (int X, int Y) goal;
        switch (variation)
        {
            case 0: return target;
            case 1 or 3 or 4 when extra != 0:
                var towards = GeometryTriggerRun.ScaleTo((from.X - target.X, from.Y - target.Y), extra);
                goal = (target.X + towards.X, target.Y + towards.Y);
                break;
            case 2 or 5:
                if (facing == (0, 0)) facing = (0, -1);   // rotation 0
                double behind = (extra + size + targetSize + 3) / Math.Sqrt(facing.X * facing.X + facing.Y * facing.Y);
                goal = (target.X + (int)Math.Floor(-facing.X * behind + 0.5), target.Y + (int)Math.Floor(-facing.Y * behind + 0.5));
                if (free(goal)) return goal;
                break;
            default: return null;
        }
        int right = (sequence & 1) != 0 ? -1 : 1, up = (sequence & 3) > 1 ? 1 : -1;
        for (int ring = size + targetSize; ring < size + targetSize + TeleportRings; ring++)
            for (int x = ring; x >= -ring; x--)
                for (int y = ring; y >= -ring; y -= Math.Abs(x) == ring || ring == 0 ? 1 : 2 * ring)
                    if (free((goal.X + right * x, goal.Y + up * y))) return (goal.X + right * x, goal.Y + up * y);
        return from;
    }

    /// <summary>A spell's action distance (vtable +0x278, 0x141d812f0), the rings a teleport tries.</summary>
    private const int TeleportRings = 120;

    /// <summary>The last cell of the straight line from <paramref name="from"/> to <paramref name="to"/> before one
    /// <paramref name="walkable"/> refuses (<see cref="Poe2MoveEnd"/> with one layer).</summary>
    public static (int X, int Y) LastWalkable((int X, int Y) from, (int X, int Y) to, Func<int, int, bool> walkable) =>
        Poe2MoveEnd.Of(from, to, walkable, walkable);

    /// <summary>How near the player's cell (centre to centre) the Miller's body stops a charge on contact, for a record
    /// without charge stats (Steam build 27491293: 10.0 to 11.1 cells over six clear charges begun farther off).</summary>
    public const int ChargeContactCells = 11;

    /// <summary>
    /// Where the client stops a ShieldCharge or TableCharge on its straight line to the player, when the skill's record
    /// carries no charge stats, as the server's does not (Agents/docs/poe2-act1-bosses.md, "Live client"; the Miller, Steam
    /// build 27491293). The body needs cells whose clearance is at least its object size, not merely walkable ones: it
    /// stops at the last such cell, or on contact <see cref="ChargeContactCells"/> from the player. The measured stops lie
    /// within a cell and a half of this one. A blocked TableCharge may first step aside, which this does not follow. Measured
    /// rule only: the session's charge hit does not use it.
    /// </summary>
    /// <param name="objectSize">The variety's ObjectSize (the Miller: 5).</param>
    /// <param name="clearance">The walk map's value at a cell (0 blocked, up to 5).</param>
    public static ((int X, int Y) Cell, bool Contact) ChargeStop((int X, int Y) from, (int X, int Y) player, int objectSize,
        Func<int, int, int> clearance)
    {
        int Away(int x, int y) => (x - player.X) * (x - player.X) + (y - player.Y) * (y - player.Y);
        const int reach = ChargeContactCells * ChargeContactCells;
        var end = LastWalkable(from, player, (x, y) => clearance(x, y) >= objectSize);
        return Away(end.X, end.Y) > reach ? (end, false) : (LastWalkable(from, player, (x, y) => Away(x, y) >= reach), true);
    }

    /// <summary>The DashToTarget move's window in its clip (seconds from the action's start, at the clip's own rate): from
    /// the first <c>leave_ground</c> to the next <c>hit_ground</c> (0x141b0d9e0 looks the end up among the events after
    /// the start), or null when the clip lacks either (the client's handler then fails: such a skill is no body move).</summary>
    public static (double Leave, double Land)? DashWindow(IReadOnlyList<double>? leaveSeconds, IReadOnlyList<double>? landSeconds)
    {
        if (leaveSeconds is not [var leave, ..] || landSeconds is null) return null;
        foreach (double land in landSeconds)
            if (land >= leave) return (leave, land);
        return null;
    }

    /// <summary>The event names the body moves time on (their FNV-1 fold, <c>(h &gt;&gt; 16 ^ h) | 0x8000</c>, is the
    /// constant the action compares: <c>leave_ground</c> 0xf1d5, <c>hit_ground</c> 0xf2b2, <c>contact</c> 0x9b8d).</summary>
    public const string LeaveGround = "leave_ground", HitGround = "hit_ground", Contact = "contact";
}
