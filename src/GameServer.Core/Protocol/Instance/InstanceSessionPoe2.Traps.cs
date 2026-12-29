using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Thrown traps (1.0, client build 27491293). A trap's gem only throws; what the trap does is a second effect of its own
/// (gems.json "triggered"), set off where the trap lies.
/// </summary>
public static class TrapsPoe2
{
    /// <summary>What a throw's trap sets off, and how many seconds its wave takes to its full radius (wave_time_ms and
    /// nova_time_ms of the skills' .geal files; 0: at once).</summary>
    public sealed record Detonation(string Effect, double WaveSeconds);

    private static readonly Dictionary<string, Detonation> ByThrow = new(StringComparer.Ordinal)
    {
        ["ShrapnelTrapThrowPlayer"] = new("ShrapnelTrapPlayer", 0),
        ["FireTrapThrowPlayer"] = new("FireTrapPlayer", 0.5),
        ["ConcussiveTrapThrowPlayer"] = new("ConcussiveTrapPlayer", 0.6),
        ["FreezingTrapThrowPlayer"] = new("FreezingTrapPlayer", 0.8),
        ["ElectrocutionTrapThrowPlayer"] = new("ElectrocutionTrapPlayer", 0.5),
        ["ClusterTrapThrowPlayer"] = new("ClusterTrapPlayer", 0.2),
        ["NullTrapThrowPlayer"] = new("NullTrapPlayer", 0),       // 0x1417ad690: whoever is in the area at its contact
        ["PoisonTrapThrowPlayer"] = new("PoisonTrapPlayer", 0),   // 0x1417ad3e0: the ground is there at its contact
    };

    /// <summary>The detonation of a throw effect, null for a trap the server does not have.</summary>
    public static Detonation? Of(string throwEffect) => ByThrow.GetValueOrDefault(throwEffect);

    /// <summary>Weaver's Trap, which throws the traps socketed in it.</summary>
    public const string Weaver = "WeaverTrapThrowPlayer";

    public static bool Throws(string throwEffect) => throwEffect == Weaver || ByThrow.ContainsKey(throwEffect);

    /// <summary>GameConstants TrapBaseArmingTimeMs, TrapBaseDetectionRadius (grid cells: the client draws the stat it becomes,
    /// virtual_trap_detonation_radius, times 10.87, a cell's size, 0x1417bddb8) and TrapBaseLimit. TrapBaseExpirationDurationMs
    /// is 0: a trap lies until it is set off.</summary>
    public const double ArmingSeconds = 0.4, DetectionCells = 16;

    /// <summary>The Skitterbot that carries a trap with legs (Metadata/Monsters/Skitterbots/SkitterbotTrap): MovementSpeed in cells a second and
    /// MinAgroRange in cells.</summary>
    public const double LegsCellsPerSecond = 46, LegsSeeCells = 70;

    /// <summary>The range an enemy sets a trap off in, whole cells (0x14282eab8): the base with the increases of trap_detonation_radius_+%.</summary>
    public static int DetectionOf(int increase) => Math.Max(0, (int)(DetectionCells * (100 + increase) / 100 + 0.5));

    /// <summary>How long a trap that rearms takes to it: the clip detonate_nondestructive_01 of the thrown trap's model (BladedTrapHeld's
    /// rig.amd), then it is armed anew (0x141ed11f0, 0x141ed1897).</summary>
    public const double RearmSeconds = 0.233;

    /// <inheritdoc cref="ArmingSeconds"/>
    public const int Limit = 5;

    /// <summary>The throw (throw_trap.geal; its motion 0x141c950c0): trap_throw_speed in cells a second, gravity 220 % of 9.81
    /// as the client scales it to cells, throw_min_dist in cells.</summary>
    public const double ThrowCellsPerSecond = 120, Gravity = 220 * 981 / 100.0 * 0.092, NearestCells = 2;

    /// <summary>How long a trap flies over level ground: the lower of the two throws that reach the place; past the farthest
    /// throw the client's angle is not read, and this takes that of the farthest one.</summary>
    public static double FlightSeconds(double cells)
    {
        const double v2 = ThrowCellsPerSecond * ThrowCellsPerSecond;
        double under = v2 * v2 - Gravity * Gravity * cells * cells;
        double angle = under < 0 || cells <= 0 ? Math.PI / 4 : Math.Atan((v2 - Math.Sqrt(under)) / (Gravity * cells));
        return cells / (ThrowCellsPerSecond * Math.Cos(angle));
    }

    /// <summary>The fuse of one of Cluster Trap's bombs (0x141f30f70): its base, 25 % more or less (bomblet_duration_variation_percent)
    /// by a roll of its own; each bomb is a clone of the action, numbered from 2.</summary>
    public static double BombFuse(double seconds, int bomb, ushort sequence, uint player) =>
        seconds * (100 + 25 * new Poe2TinyMt(sequence, (uint)(2 + bomb), player, 0, 0, 0, 0, 0).Uniform(-1f, 1f)) / 100;

    /// <summary>Where the traps of one throw go when it throws several (throw_trap.geal min_spread and max_spread, in cells): round the
    /// aim, evenly turned from an angle that is rolled, each at a distance of its own (0x141c93617).</summary>
    public static IReadOnlyList<(int X, int Y)> Ring((int X, int Y) aim, int count, ushort sequence)
    {
        var draw = Poe2TinyMt.Seeded(sequence);
        float turn = draw.Uniform(0f, 2 * MathF.PI);
        return [.. Enumerable.Range(0, count).Select(k =>
        {
            float angle = k * (2 * MathF.PI / count) + turn, cells = draw.Range(8, 12);
            return (aim.X + (int)(MathF.Cos(angle) * cells), aim.Y + (int)(MathF.Sin(angle) * cells));
        })];
    }

    /// <summary>Where a trap goes that would fall on one that lies there or in a cell beside it (0x1423e3590): two cells off, at an angle
    /// drawn from the player's id alone and then a quarter turn on each time, the first of four that is free of the others, else at one more
    /// angle drawn. The rule asks nothing of the ground.</summary>
    public static (int X, int Y) Beside((int X, int Y) aim, IReadOnlyList<(int X, int Y)> lying, uint player)
    {
        bool Taken((int X, int Y) c) => lying.Any(t => Math.Abs(t.X - c.X) <= 1 && Math.Abs(t.Y - c.Y) <= 1);
        if (!Taken(aim)) return aim;
        var draw = Poe2TinyMt.Seeded(player);
        (int X, int Y) At(float angle) => (aim.X + (int)MathF.Floor(MathF.Sin(angle) * 2 + 0.5f), aim.Y + (int)MathF.Floor(MathF.Cos(angle) * -2 + 0.5f));
        float turn = draw.Uniform(0f, 360f) * (MathF.PI / 180);
        for (int k = 0; k < 4; k++, turn += MathF.PI / 2)
            if (At(turn) is var cell && !Taken(cell)) return cell;
        return At(draw.Uniform(0f, 360f) * (MathF.PI / 180));
    }

    /// <summary>The farthest throw over level ground, of which the middle of such a ring is no farther (trap_max_throw_angle, 25 degrees).</summary>
    public static readonly double FarthestCells = ThrowCellsPerSecond * ThrowCellsPerSecond * Math.Sin(50 * Math.PI / 180) / Gravity;

    /// <summary>The cone an ignited monster throws at Concussive Trap's wave (concussive_trap.geal, ignite_cone_angle).</summary>
    public const double EmberConeDegrees = 60;

    /// <summary>How far a wave has come, as a share of its radius: the client's easing out by the third power (0x141db616b).</summary>
    public static double WaveShare(double seconds, double waveSeconds) =>
        seconds >= waveSeconds ? 1 : 1 - Math.Pow(1 - Math.Max(0, seconds) / waveSeconds, 3);

    // The first of the client's 250 points in a unit circle (0x1433d5110).
    internal static readonly (float X, float Y)[] Points =
    [
        (-0.0305888f, 0.0104133f), (0.0210114f, -0.0792466f), (0.0309257f, 0.0779581f), (0.104163f, -0.0326371f),
        (-0.0926745f, -0.0728442f), (0.138432f, 0.0563446f), (-0.143894f, 0.102051f), (0.0931148f, 0.152736f),
        (-0.181332f, -0.0212265f), (-0.0184384f, -0.183646f), (0.123298f, -0.143813f), (-0.0500884f, 0.192156f),
        (-0.143633f, -0.148223f), (0.228919f, -0.00806267f), (0.0343114f, 0.2486f), (0.0989126f, -0.232339f),
        (0.21569f, -0.152176f), (-0.131675f, 0.243472f), (0.258965f, 0.100195f), (0.21406f, 0.180585f),
        (-0.0605434f, -0.290129f), (-0.174035f, -0.252502f), (0.125283f, 0.282079f), (-0.290949f, 0.118222f)
    ];

    /// <inheritdoc cref="Points"/>
    internal static IReadOnlyList<(float X, float Y)> UnitPoints => Points;

    /// <summary>The detach index of an action the server sets off (0x1425356c6).</summary>
    public const byte TriggeredDetachIndex = 1;

    /// <summary>Where Freezing Trap's small explosions and Cluster Trap's bombs lie round it (0x141fd7000, 0x1425eb160): the first
    /// points of the table, turned by an angle rolled from the action's sequence, spread so that the last one lies on the radius.
    /// The client spreads them over at least the points that fit at the skill's secondary_placement_radius (<paramref
    /// name="placement"/>, against the radius of its data, <paramref name="ofRadius"/>); each point more than there are places
    /// for takes the place of one before it by chance (never by the last one's number, as the client compares).</summary>
    public static IReadOnlyList<(int X, int Y)> SecondaryCells((int X, int Y) centre, double radius, int count, ushort sequence, uint player,
        double placement = 6, double ofRadius = 20)
    {
        count = Math.Min(count, Points.Length);
        if (count <= 0) return [];
        int spread = Math.Clamp((int)(ofRadius * ofRadius * 0.6 / (placement * placement)), count, Points.Length);
        double turn = new Poe2TinyMt(sequence, TriggeredDetachIndex, player, 0, 0, 0, 0, 0).Uniform(0f, 2 * MathF.PI);
        int[] taken = [.. Enumerable.Range(0, count)];
        var draw = new Poe2TinyMt(sequence, TriggeredDetachIndex, player, 0, 0, 0, 0, 0);
        for (int k = count; k < spread; k++)
            if (draw.Range(0, k) < count - 1) taken[draw.Range(0, count - 1)] = k;
        var last = Points[spread - 1];
        double scale = radius / Math.Sqrt(last.X * last.X + last.Y * last.Y), cos = Math.Cos(turn), sin = Math.Sin(turn);
        return [.. taken.Select(k => Points[k]).Select(p => (centre.X + (int)Math.Round((p.X * cos - p.Y * sin) * scale),
            centre.Y + (int)Math.Round((p.X * sin + p.Y * cos) * scale)))];
    }
}

/// <summary>The player's traps on the ground: thrown, armed, set off by the first monster near them (<see cref="TrapsPoe2"/>).
/// The client makes the thrown trap itself (BaseTrap.ot is no_serialise), so the server sends only what it sets off.</summary>
public sealed partial class InstanceSessionPoe2
{
    // Planned: Calculated Traps, which no enemy sets off. EndsAfter: Delayed Reaction, the seconds after it is armed at which it goes off by
    // itself; an enemy sets such a one off only the moment it is armed. TrapArming includes Controlled Hazard. Rearm: the chance left, in percent.
    internal sealed record Trap(uint SkillId, TrapsPoe2.Detonation Detonation, (int X, int Y) Cell, double ArmedAt, bool Planned)
    {
        public double EndsAfter { get; init; }
        public double Waits { get; init; }
        public double Arming { get; init; } = TrapsPoe2.ArmingSeconds;
        public int Rearm { get; init; }
        public double RearmSeconds { get; init; }
        public uint Rearmed { get; init; }
        public uint Sequence { get; init; }
        public bool Checked { get; set; }
        public int Detection { get; init; } = (int)TrapsPoe2.DetectionCells;
        public double LandsAt { get; init; }
        public (double X, double Y)? Legs { get; set; }
        public double Ran { get; set; }
    }

    // A detonation whose wave still spreads: whom it has hit, and the places its small explosions wait at.
    private sealed class TrapWave
    {
        public required AttackUse Use;
        public required (int X, int Y) Cell;
        public required double Start, Seconds, Radius;
        public int Armed;       // how many whole seconds the trap had been armed
        public readonly HashSet<int> Hit = [];
        public readonly List<(int X, int Y)> Small = [];
        public readonly HashSet<GasCloud> Blown = [];
        public (uint Skill, ushort Action, ushort Sequence)? Shown;      // the client's action, for its own messages (0x30e)
    }

    internal readonly List<Trap> _traps = [];
    private readonly List<TrapWave> _trapWaves = [];

    private sealed record TrapBomb(AttackUse Use, (int X, int Y) Cell, double Burst, double DetonatedFrom);

    private readonly List<TrapBomb> _trapBombs = [];

    // Grasp of Darkness on a monster: the explosion's use, when the debuff ends, whether the monster was immobilised.
    private readonly Dictionary<int, (AttackUse Use, double Until, bool Held, (uint Skill, ushort Sequence)? Shown)> _engulfed = [];

    public const string EngulfedBuff = "engulfed_in_darkness";

    /// <summary>Where the player's traps lie or fly to, the oldest first.</summary>
    public IReadOnlyList<(int X, int Y)> Traps { get { lock (_lock) return [.. _traps.Select(t => t.Cell)]; } }

    private void ThrowTrap(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double at)
    {
        if (!TrapsPoe2.Throws(use.Gem.Effect.Id)) return;
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        // Skitterbots: always this far ahead (0x141c9334d).
        if (use.Modifiers.Stat("throw_trap_target_distance_override") is > 0 and var ahead && far > 0)
        {
            aim = ((int)(aim.X / far * ahead), (int)(aim.Y / far * ahead));
            far = ahead;
        }
        var cell = far >= TrapsPoe2.NearestCells || far == 0 ? (from.X + aim.X, from.Y + aim.Y)
            : (from.X + (int)Math.Round(aim.X / far * TrapsPoe2.NearestCells), from.Y + (int)Math.Round(aim.Y / far * TrapsPoe2.NearestCells));
        ScheduleAction(at, t =>
        {
            foreach (var (skill, detonation, place) in ThrownTraps(use, from, cell, t)) Land(skill, detonation, place, t);
        }, cancellable: true);

        void Land(uint skill, TrapsPoe2.Detonation detonation, (int X, int Y) cell, double t)
        {
            var m = skill == use.SkillId ? use.Modifiers : GemModifiers(skill);   // Weaver's Trap throws others with their own supports
            // "Hazards cannot be triggered for {0} seconds after being created": on top of the arming (0x141ed1980).
            double waits = m.Stat("hazards_cant_trigger_x_seconds_after_creation");
            _traps.Add(new(skill, detonation, cell, t + TrapsPoe2.FlightSeconds(Distance(from, cell)) + TrapArming(m) + waits,
                m.Stat("support_planned_trap_cannot_be_triggered_by_enemies") != 0)
            {
                Arming = TrapArming(m), Waits = waits, Sequence = use.Sequence,
                Detection = TrapsPoe2.DetectionOf(m.Stat("trap_detonation_radius_+%") + PassiveStatBag().GetValueOrDefault("trap_detonation_radius_+%")),
                LandsAt = t + TrapsPoe2.FlightSeconds(Distance(from, cell)), Legs = m.Stat("traps_have_legs") != 0 ? (cell.X, cell.Y) : null,
                EndsAfter = m.Stat("hazards_trigger_at_end_of_duration_instead") != 0
                    ? m.Stat("support_delayed_reaction_base_hazard_duration_override") / 1000.0 * m.DurationMultiplier : 0,
                // A thrown trap adds its own chance, and the time the trap in hand gives stands for the clip's (0x141ed1e0c, 0x141ed125c).
                Rearm = m.Stat(Poe2PassiveStats.HazardRearm),   // the player's own in it (Poe2PassiveStats.SkillStats)
                RearmSeconds = Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault("trap_implicit_trap_rearm_time_override_ms") is not 0 and var own
                    ? own / 1000.0 : TrapsPoe2.RearmSeconds,
            });
            if (_traps.Count > TrapsAllowed(t)) _traps.RemoveAt(0);
        }
    }

    // virtual_trap_arming_duration_ms (0x142843156): the base times one sum, "{0}% increased Trap Detonation Time" and the skill's detonation time.
    private double TrapArming(SkillModifiers m)
    {
        int more = m.Stat("skill_detonation_time_+%");
        if (Poe2PassiveStats.Enabled) more += BagStat("trap_arming_duration_+%") + BagStat("skill_detonation_time_+%");
        return Math.Floor(TrapsPoe2.ArmingSeconds * 10 * Math.Max(0, 100 + more) + 0.5) / 1000;
    }

    private bool _trapHolderSent;
    private object? _trapSkillsSeen;

    // The client's list of the player's traps (InstanceTasksPoe2.Traps), once the player has a skill that throws one: before
    // the first throw, which the client does not survive without it.
    private IEnumerable<byte[]> TrapHolderTick()
    {
        if (_trapHolderSent || ReferenceEquals(_trapSkillsSeen, _player.Skills)) yield break;
        _trapSkillsSeen = _player.Skills;
        if (!(_player.Skills ?? []).Any(s => GemOf(s.Id) is { } g && g.Gem.Is("ThrowsTrap"))) yield break;
        _trapHolderSent = true;
        yield return InstanceTasksPoe2.AddTraps(PlayerId);
        foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(ManualTriggerStat, 1)])) yield return m;
    }

    // Chain Reaction: how many traps have gone off as the player left Stealth, since it last ended (_trapSequenceOf). Those are the traps
    // that wait with an enemy on them when it ends, in the order thrown, and then those of the Detonate that ended it.
    private int _trapSequence;
    private double _trapSequenceOf = double.NegativeInfinity;

    // The damage of the next trap of that sequence: the client's calculator takes the skill's percent times the trap's
    // trap_stealth_trigger_sequence_index (0x14282ecef). The first has 0: "for each previous Trap Triggered when leaving Stealth".
    private double ChainReaction(uint trapSkill) =>
        1 + _trapSequence++ * GemModifiers(trapSkill).Stat("support_chain_reaction_damage_+%_final_per_trap_in_stealth_trigger_sequence") / 100.0;

    private IEnumerable<byte[]> TrapTick(double now)
    {
        var sent = new List<byte[]>();
        SettlePlan(now);
        int? freed = _trapsFreed ? 0 : null;
        if (_stealthUntil is null) _trapsFreed = false;
        RunTraps(now);
        bool leaving = _stealthUntil is null && _stealthBrokenAt > _trapSequenceOf;
        if (leaving) (_trapSequence, _trapSequenceOf) = (0, _stealthBrokenAt);
        foreach (var trap in _traps.Where(t => now >= t.ArmedAt && !t.Planned && _stealthUntil is null && !InStasis(t.Cell, now)).ToList())
        {
            bool ends = trap.EndsAfter > 0 && now >= trap.ArmedAt + trap.EndsAfter, late = trap.EndsAfter > 0 && trap.Checked;
            trap.Checked = true;
            if (!ends && (late || !Enumerable.Range(0, _monsters.Count).Any(i => _monsterLife[i] > 0 && InArea(i, trap.Cell, trap.Detection, now)))) continue;
            sent.AddRange(Detonate(trap, now, share: leaving ? ChainReaction(trap.SkillId) : 1, freed: freed++));
            LeaveScraps(trap.Cell, now);
        }
        foreach (var wave in _trapWaves.ToList())
        {
            double share = TrapsPoe2.WaveShare(now - wave.Start, wave.Seconds), reached = wave.Radius * share;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || wave.Hit.Contains(i) || Distance(MonsterCell(i, now), wave.Cell) is var far && far > reached + (share >= 1 ? AreaSlack : 0)) continue;
                wave.Hit.Add(i);
                _hazardArmed = wave.Armed;
                try { sent.AddRange(TrapHit(wave, i, now).ToList()); }
                finally { _hazardArmed = 0; }
            }
            if (wave.Use.Value(0, "concussive_trap_gas_cloud_total_%_expansion") is > 0 and var expansion)
                foreach (var cloud in _gasClouds.Where(c => now < c.Until && Distance(c.Cell, wave.Cell) <= reached + c.Radius(now) && wave.Blown.Add(c)))
                {
                    cloud.Expand(expansion / 100.0, now, wave.Use.Value(0, "concussive_trap_gas_cloud_ms_to_total_expansion") / 1000.0);
                    if (wave.Shown is { } on && Untried.Contains(TrapEventsShown)) sent.Add(TrapEvent(on, 3, cloud.Cell, 0));
                }
            if (IsDetonator(wave.Use.Gem)) sent.AddRange(DetonateAround(wave.Cell, reached, now));
            foreach (var cell in wave.Small.Where(c => Distance(c, wave.Cell) <= reached || share >= 1).ToList())
            {
                wave.Small.Remove(cell);
                sent.AddRange(AttackArea(wave.Use, 1, cell, SetRadius(wave.Use, 1), now));
            }
            if (share >= 1) _trapWaves.Remove(wave);
        }
        foreach (var bomb in _trapBombs.Where(b => now >= b.Burst).ToList())
            if (_trapBombs.Remove(bomb)) sent.AddRange(BurstBomb(bomb, now));
        sent.AddRange(GraspTick(now));
        return sent;
    }

    // Skitterbots: a landed trap runs at the nearest enemy it sees, in a straight line, and stops at a wall (the way it runs is the Skitterbot's
    // own on the server; inferred).
    private void RunTraps(double now)
    {
        for (int k = 0; k < _traps.Count; k++)
        {
            if (_traps[k] is not { Legs: { } at } trap || now <= trap.LandsAt) continue;
            double step = (now - Math.Max(trap.LandsAt, trap.Ran)) * TrapsPoe2.LegsCellsPerSecond;
            trap.Ran = now;
            var near = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0).Select(i => MonsterCell(i, now))
                .Where(c => Distance(c, trap.Cell) <= TrapsPoe2.LegsSeeCells).OrderBy(c => Distance(c, trap.Cell)).Take(1).ToArray();
            if (near is not [var to]) continue;
            double dx = to.X - at.X, dy = to.Y - at.Y, far = Math.Sqrt(dx * dx + dy * dy);
            if (far <= 0) continue;
            double share = Math.Min(1, step / far);
            (double X, double Y) next = (at.X + dx * share, at.Y + dy * share);
            (int X, int Y) cell = ((int)Math.Round(next.X), (int)Math.Round(next.Y));
            if (_walkable?.Invoke(cell.X, cell.Y) == false) continue;
            _traps[k] = trap with { Cell = cell, Legs = next };
        }
    }

    // "Supported Traps can be Detonated by Detonator skills" (hazard_can_be_detonated_by_detonator_skills): those within such a
    // skill's area (inferred), once armed.
    private IEnumerable<byte[]> DetonatePlannedTraps(Poe2Gems.Gem? by, Func<(int X, int Y), double, bool> covers, double now)
    {
        if (_traps.Count == 0 || !IsDetonator(by)) return [];
        var set = _traps.Where(t => t.Planned && now >= t.ArmedAt && covers(t.Cell, 0)).ToList();
        return [.. set.SelectMany(t => Detonate(t, now))];
    }

    // Whether a trap that went off rearms: surely while its chance is 100 % or more, else by the roll the client makes too (0x141ed1150), of 0 to
    // 99 seeded with the throw's action and how often it has rearmed. Each time takes 100 % of the chance.
    private void RearmTrap(Trap trap, double now, Trap? laid = null)
    {
        int at = _traps.IndexOf(laid ?? trap);
        if (at < 0) return;
        _hazardsTriggered.Add(now);
        if (trap.Rearm <= 0 || trap.Rearm < 100 && new Poe2TinyMt(trap.Sequence, 0, PlayerId, trap.Rearmed, 0, 0, 0, 0).Range(0, 99) >= trap.Rearm) _traps.RemoveAt(at);
        else _traps[at] = trap with { ArmedAt = now + trap.RearmSeconds + trap.Arming + trap.Waits, Rearm = trap.Rearm - 100, Rearmed = trap.Rearmed + 1, Checked = false };
    }

    private IEnumerable<byte[]> BurstBomb(TrapBomb bomb, double now) => AttackArea(bomb.Use, 1, bomb.Cell, SetRadius(bomb.Use, 1), now);

    // Of DetonateAround: Cluster Trap's bombs, once they have lain for cluster_trap_bomblet_minimum_detonation_time_ms.
    private IEnumerable<byte[]> DetonateBombs((int X, int Y) centre, double radius, double now)
    {
        var sent = new List<byte[]>();
        foreach (var bomb in _trapBombs.Where(b => now >= b.DetonatedFrom && Distance(b.Cell, centre) <= radius).ToList())
            if (_trapBombs.Remove(bomb)) sent.AddRange(BurstBomb(bomb with { Use = ByDetonator(bomb.Use) }, now));
        return sent;
    }

    // Grasp of Darkness: blind as long as engulfed; an explosion when the monster dies or is immobilised.
    internal IEnumerable<byte[]> Engulf(uint skillId, int i, double now)
    {
        if ((IsItemSkill(skillId) ? GemOf(skillId)?.Gem : SecondEffect(skillId, "EngulfedInDarknessPlayer")) is not { } gem || TriggeredUse(skillId, gem, now) is not { } use) return [];
        _engulfedConsumed.Remove(i);
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        bool again = _engulfed.TryGetValue(i, out var on);
        var sent = new List<byte[]>();
        if (again && on.Shown is { } old) sent.Add(EndEngulf(on.Use, old.Skill, old.Sequence, explodes: false));
        var shown = StartEngulf(use, i, now);
        if (shown is { } s) sent.AddRange(s.Messages);
        _engulfed[i] = (use, now + seconds, again && on.Held, shown is { } a ? (a.Skill, a.Sequence) : null);
        if (!MonsterTargetable(i, now)) return sent;
        return [.. sent, .. ApplyBuff(MonsterId(i), EngulfedBuff, seconds, now, skillId), .. ApplyBuff(MonsterId(i), BlindBuff, seconds, now, skillId)];
    }

    private IEnumerable<byte[]> GraspTick(double now)
    {
        if (_engulfed.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var (i, on) in _engulfed.ToList())
        {
            bool dead = _monsterLife[i] <= 0, held = !dead && MonsterImmobilised(i, now);
            if (dead || now >= on.Until) _engulfed.Remove(i);
            else _engulfed[i] = on with { Held = held };
            bool explodes = now < on.Until && (dead || held && !on.Held);
            if (on.Shown is { } shown && (explodes || !_engulfed.ContainsKey(i)))
            {
                sent.Add(EndEngulf(on.Use, shown.Skill, shown.Sequence, explodes));
                if (_engulfed.TryGetValue(i, out var still)) _engulfed[i] = still with { Shown = null };
            }
            if (explodes)
                sent.AddRange(ExplodeEngulfed(on.Use, i, now));
        }
        return sent;
    }

    // "Hazards deal {0}% increased Damage for each second they've been armed, up to 100%", "Hazards gain {0}% Critical Damage Bonus per second
    // while armed, up to 100%". Inferred: whole seconds count.
    private int _hazardArmed;
    private int ForArmed(string stat) => _hazardArmed <= 0 || !Poe2PassiveStats.Enabled ? 0 : Math.Min(100, _hazardArmed * S(PassiveStatBag(), stat));

    private IEnumerable<byte[]> Detonate(Trap trap, double now, int damage = 0, int area = 0, double share = 1, uint? by = null, int? freed = null)
    {
        AmbushAs(trap.SkillId, by);
        RearmTrap(freed is int n0 && FreedTrapOrder.ElementAtOrDefault(n0) is { } nth
            ? trap with { Rearm = trap.Rearm + BagStat($"{nth}_trap_triggered_by_breaking_stealth_surpassing_rearm_chance_+%") } : trap, now, trap);
        ReleaseDarts(trap.Cell, now);
        int armed = _hazardArmed = (int)(now - trap.ArmedAt + 1e-9);
        var made = SecondEffect(trap.SkillId, trap.Detonation.Effect) is { } triggered
            ? TriggeredUse(trap.SkillId, triggered, now, with: freed is int n ? u => FreedTrap(u, n) : null) : null;
        _hazardArmed = 0;
        if (SecondEffect(trap.SkillId, trap.Detonation.Effect) is not { } gem || made is not { } use) return [];
        double more = share * (1 + damage / 100.0);
        if (more != 1) use = Weaker(use, more) with { More = use.More * more };
        use = use with { AreaMore = area };
        // Cluster Trap draws its burst where its action starts (cluster_trap.geal: GetOriginLocation), the others at their target.
        var sent = ShowTriggered(trap.SkillId, gem, trap.Cell, gem.Effect.Id == "ClusterTrapPlayer" ? trap.Cell : null).ToList();
        ushort sequence = ActionSequence(_actionSequences.GetValueOrDefault(PlayerId));
        var wave = new TrapWave { Use = use, Cell = trap.Cell, Start = now, Seconds = trap.Detonation.WaveSeconds, Armed = armed, Radius = SetRadius(use, 0),
            Shown = FurtherRecord(trap.SkillId, gem) is var (record, _) ? (record.Id, (ushort)gem.Effect.Action, sequence) : null };
        if (gem.Effect.Id == "FreezingTrapPlayer")
            wave.Small.AddRange(TrapsPoe2.SecondaryCells(trap.Cell, wave.Radius, use.Value(0, "freezing_trap_number_of_secondary_explosions"), sequence, PlayerId)
                .Where(c => _walkable?.Invoke(c.X, c.Y) != false));
        if (gem.Effect.Id == "ClusterTrapPlayer")
        {
            double fuse = use.Value(1, "base_skill_detonation_time") / 1000.0, from = now + use.Value(1, "cluster_trap_bomblet_minimum_detonation_time_ms") / 1000.0;
            var cells = TrapsPoe2.SecondaryCells(trap.Cell, wave.Radius, use.Value(1, "base_number_of_projectiles"), sequence, PlayerId, placement: 5, ofRadius: 24);
            _trapBombs.AddRange(cells.Select((c, k) => new TrapBomb(use, c, now + TrapsPoe2.BombFuse(fuse, k, sequence, PlayerId), from)));
        }
        if (gem.Effect.Id == "PoisonTrapPlayer")
        {
            sent.AddRange(PoisonCloud(use, 0, trap.Cell, now));
            return sent;
        }
        _trapWaves.Add(wave);
        return sent;
    }

    // What Concussive Trap's action reads (0x1417b3db0): u32 what (2 the cone of embers, 3 a gas cloud that grows), the cell, f32 the way it
    // points in radians, f32 the height. The unused ones are read as well.
    private byte[] TrapEvent((uint Skill, ushort Action, ushort Sequence) on, int what, (int X, int Y) cell, double angle)
    {
        var data = new byte[20];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data, what);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), cell.X);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), cell.Y);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(12), (float)angle);
        return InstanceSkillsPoe2.DetachedActionEvent(PlayerId, on.Action, on.Skill, on.Sequence, TrapsPoe2.TriggeredDetachIndex, data);
    }

    // "Ignited targets release a cone of embers that Spread the Ignite as Ignited Ground": the third set's hit in the cone of the client's effect,
    // away from the trap. Inferred: the ignite stays on the target (the skill has the type for consuming a freeze and none for this), the cone does
    // not hit the target itself, and the ground is the circle that fits the cone's middle.
    private IEnumerable<byte[]> EmberCone(TrapWave wave, int i, double now)
    {
        var use = wave.Use;
        var cell = MonsterCell(i, now);
        (double X, double Y) way = cell == wave.Cell ? (1, 0) : (cell.X - wave.Cell.X, cell.Y - wave.Cell.Y);
        double radius = SetRadius(use, 2), length = Math.Sqrt(way.X * way.X + way.Y * way.Y), half = TrapsPoe2.EmberConeDegrees / 2;
        if (wave.Shown is { } on && Untried.Contains(TrapEventsShown)) yield return TrapEvent(on, 2, cell, Math.Atan2(way.Y, way.X) + Math.PI / 2);
        var (min, max) = use.Damage(2);
        foreach (int k in MonstersInCone(cell, way, radius, half, now))
            if (k != i)
                foreach (var m in HitMonster(k, min, max, 0, cell, melee: false, now, use, 2)) yield return m;
        double middle = radius / (1 + Math.Sin(half * Math.PI / 180)), round = radius - middle;
        (int X, int Y) centre = (cell.X + (int)Math.Round(way.X / length * middle), cell.Y + (int)Math.Round(way.Y / length * middle));
        double fire = (min + max) / 2.0;
        foreach (var m in AddGround(new("IgnitedGround", 0, centre, round, use.Value(2, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers),
            Hostile: false, Dot: [], Key: $"trap:{use.SkillId}:{i}")
            {
                Grows = GroundGrowth(use.Modifiers, 0, 0),
                Stand = (k, t) => ApplyHitAilments(use.SkillId, s => use.Value(2, s), f => f == OnIgnitedGround || use.Has(2, f), use.Modifiers, k,
                    [(Poe2DamageType.Fire, Math.Max(1, (int)Math.Round(fire)))], t, attack: true),
            }, now)) yield return m;
    }

    private IEnumerable<byte[]> TrapHit(TrapWave wave, int i, double now)
    {
        var (use, from) = (wave.Use, wave.Cell);
        bool concussive = use.Gem.Effect.Id == "ConcussiveTrapPlayer", shatters = concussive && FrozenForSkills(i, now),
            burns = concussive && HasBuff(MonsterId(i), "ignited", now);
        int stun = use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0;
        var (min, max) = use.Damage(0);
        foreach (var m in HitMonster(i, min, max, stun, from, melee: false, now, use, 0))
            yield return m;
        if (use.Gem.Effect.Id == "NullTrapPlayer") foreach (var m in Engulf(use.SkillId, i, now)) yield return m;
        if (burns) foreach (var m in EmberCone(wave, i, now)) yield return m;
        if (!shatters) yield break;
        // "Frozen enemies hit": the freeze is consumed and an explosion bursts from the monster.
        foreach (var m in ConsumeFreeze(i, now)) yield return m;
        foreach (var m in AttackArea(use, 1, MonsterCell(i, now), SetRadius(use, 1), now)) yield return m;
    }
}
