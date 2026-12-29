namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's own timed work at its time, not at the next 33 ms tick (Agents/docs/poe2-hit-latency.md).
///
/// The session's timed work (a cast's release, a projectile's hits, a melee hit, a held skill's next action, a use that
/// waited for the action in progress) ran in <see cref="Tick"/>, which the Gateway called on a 33 ms beat: live
/// 2026-12-01 (logs/combat-20261201-141935, the recorder's due time against its host clock) releases, spell impacts and
/// hits ran a median 16–17 ms after their time (up to 33 ms, 61 ms with a late beat), while the client played the cast's
/// contact on its own clock. <see cref="PlayerDueAt"/> tells the Gateway when the player's next piece of work is due and
/// <see cref="DueTick"/> runs only that work then (with <see cref="Poe2FrameClock.Flush"/> its messages are read at once).
/// The monsters' work stays on the beat: their hits are timed against the frames the beat makes (the queued hit's two
/// frames, the deferred damage's one, InstanceSessionPoe2.AnimationClock.cs and .Monsters.cs).
///
/// What counts as the player's: what the use's handling and the player's ticks schedule (<see cref="_playerWork"/>), and
/// the scheduled entries those run schedule in turn; the pending melee and bolt hits, ground bolts, skill hits, area hits
/// and attack projectiles not released yet; the held skill's next action at the end of the last one; the waiting use at
/// the moments the client's queue rule can change its answer (.ActionQueue.cs); what an attack projectile in flight meets
/// before the next beat (<see cref="FlightDueAt"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the Gateway ends frames as long as the time they cover, and ends one at once around the answers
    /// to the client's messages and around the player's due work (<see cref="Poe2FrameClock"/>; env
    /// <c>Game_POE2_PRECISE_FRAMES</c>, on unless "0", which brings back the fixed 33 ms beat).</summary>
    public static bool PreciseFramesDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PRECISE_FRAMES") != "0";

    /// <summary>Whether the Gateway wakes for the player's due work (<see cref="PlayerDueAt"/>, <see cref="DueTick"/>;
    /// env <c>Game_POE2_PLAYER_DUE</c>, on unless "0": the work then waits for the beat's tick, as before). Needs
    /// <see cref="PreciseFramesDefault"/>.</summary>
    public static bool PlayerDueDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_DUE") != "0";

    /// <summary>Whether what the client sends waits for the next beat and is answered there, directly before the frame's end, and the player's due work
    /// runs there too (env <c>Game_POE2_ANSWERS_IN_BEAT</c>, on unless "0": each answer at once in a frame of its own, 1 ms long). Recorded on the official
    /// server, 28 Dec, 1.0.1: 9,810 echoes of a start, a turn or a stop and 1,974 actions, all directly before a frame's end, and 30.1 frames a second.
    /// The client walks one frame on after a stop: there 33 ms, in a frame of its own 1 ms, a cell less than the server counts
    /// (<see cref="GameServer.Core.World.DirectionWalk.StopOnTheBeat"/>).</summary>
    public static bool AnswersInBeat { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ANSWERS_IN_BEAT") != "0";

    /// <summary><see cref="Answer"/> for a message that has waited for the beat: its answers go into the frame the beat ends.</summary>
    public IReadOnlyList<byte[]> AnswerInBeat(ReadOnlySpan<byte> message, double now)
    {
        lock (_lock)
        {
            _onBeat = true;
            try { return Answer(message, now); }
            finally { _onBeat = false; }
        }
    }

    /// <summary>Whether the Gateway also ends the client's frame at a release that sends nothing (<see cref="ReleasesBy"/>,
    /// <see cref="Poe2FrameClock.Mark"/>; env <c>Game_POE2_RELEASE_FRAMES</c>, off unless "1": that the client else makes its projectile
    /// late is inferred, and the lab has not compared the two).</summary>
    public static bool ReleaseFrames { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RELEASE_FRAMES") == "1";

    /// <summary>Whether the player's arrows start their flight on the beat after they leave her hand and meet what they meet on beats, as the client makes and
    /// moves them (env <c>Game_POE2_ARROWS_ON_BEATS</c>, on unless "0": at their own time). Recorded on the official server, 28 Dec, 1.0.1: 633 hits came 11 ms
    /// (-7 to 26, the width of one beat) after the drawn arrow's touch; ours 28 ms before it (-37 to -12, seen in the client, 29 Dec). That the server's
    /// beats are the reason is inferred from that width.</summary>
    public static bool ArrowsOnBeats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ARROWS_ON_BEATS") != "0";

    // What the client has played of an action by the time the server sends it (ArrowsOnBeats). One sent on a beat (a press that waited for the last to end) goes into the frame that beat
    // ends, and the client plays that whole frame with it; one of a key press gets a frame of its own. Seen in our client (29 Dec, 1.0.1), 173 arrows: it draws
    // none before the frame end at which the lengths of the frames, the action's own counted, reach the release, and all but two 10 to 30 ms after it: for one
    // that waited a beat before the server's time.
    private double PlayedAhead(double now) => ArrowsOnBeats && (_onBeat || WholeFrames) && FramesReach is not null ? Math.Clamp(now - FrameBegins(), 0, FrameMs / 1000.0) : 0;

    // Set while the player's own work runs: what it schedules is the player's (Scheduled.Player).
    private bool _playerWork;

    // The work run as the player's, its messages taken at once (the flag must not outlive the call).
    internal List<byte[]> AsPlayer(Func<IEnumerable<byte[]>> work)
    {
        bool outer = _playerWork;
        _playerWork = true;
        try { return [.. work()]; }
        finally { _playerWork = outer; }
    }

    /// <summary>The earliest time, on the caller's clock, at which the player's own timed work is due (it may be at or before
    /// <paramref name="now"/>: due already), null when none is pending, the player is not in the world or the game is paused.</summary>
    public double? PlayerDueAt(double now)
    {
        lock (_lock)
        {
            if (!InWorld || LeavingTo is not null || _pausedAt is not null) return null;
            now = GameTime(now);
            double due = double.PositiveInfinity;
            void Take(double t) { if (t < due) due = t; }
            if (_heldBack.Count > 0) Take(now);   // what waits behind an action's start (InstanceSessionPoe2.NamedTargets.cs)
            foreach (var s in _scheduled) if (s.Player) Take(s.At);
            if (_attack is { } a) Take(a.Hit);
            foreach (var f in _flying) Take(f.Hit);
            foreach (var b in _groundBolts) Take(b.Release);
            foreach (var h in _skillHits) Take(h.At);
            foreach (var h in _areaHits) Take(h.At);
            if (_slamTravel is { } slam) Take(slam.Landed ? slam.End : slam.Contact);
            foreach (var p in _skillProjectiles)
                Take(p.Release > now || p.FromPlayer ? p.Release : ArrowsOnBeats ? double.PositiveInfinity : FlightDueAt(p) ?? double.PositiveInfinity);
            // The held skill's next action at the end of the last (HeldTick); a stun or a roll holding it ends on the beat.
            if (_held is not null && _attackFreeAt > now) Take(_attackFreeAt);
            if (_held is { } hold && SwapFreeAt(hold.SkillId) is { } swaps && FrameAfter(swaps) > now) Take(FrameAfter(swaps));
            if (QueueDueAt(now) is double queued) Take(queued);
            if (_manaRun is { } run) Take(run.End);
            return double.IsFinite(due) ? due + _pausedSeconds : null;
        }
    }

    /// <summary>Whether something of the player's leaves her hand by <paramref name="now"/>: an attack's arrow, a wand's bolt, a cast's release.
    /// The Gateway then ends the client's frame there (<see cref="Poe2FrameClock.Mark"/>), so that its own projectile starts at that time.</summary>
    public bool ReleasesBy(double now)
    {
        lock (_lock)
        {
            now = GameTime(now);
            return _skillProjectiles.Any(p => p.FromPlayer && p.Release <= now) || _groundBolts.Any(b => b.Release <= now)
                || _scheduled.Any(s => s is { Player: true, Cancellable: true } && s.At <= now);
        }
    }

    // When an arrow in flight next meets something within the coming beat: a body it touches, ground closed to it, or the end of its way.
    // The client flies it by its own clock, so a strike that waited for the beat came up to 33 ms late, and was then shown at the start of
    // the beat's frame, up to 33 ms before the drawn arrow was there (Agents/docs/poe2-hit-latency.md, section 7). The points looked at are the
    // ones ProjectilesTick takes from where the arrow is. Null when the beat finds nothing.
    private double? FlightDueAt(SkillProjectile p)
    {
        if (p.CellsPerSecond <= 0) return null;
        double span = Math.Min(p.Length - p.Flown, (FrameMs + 2) / 1000.0 * p.CellsPerSecond);
        double from = p.Release + p.Flown / p.CellsPerSecond, untouched = NoTouchCells(p.Use?.Modifiers);
        (double X, double Y) at = (p.X + p.Ux * p.Flown, p.Y + p.Uy * p.Flown);
        List<int>? near = null;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MeetsShots(i) || p.Struck.Contains(i) || p.Own.Contains(i)) continue;
            // Near the way at all: its body, the arrow's, and what the monster itself may walk in a beat (8 cells, more than any walks).
            var cell = MonsterCell(i, from);
            double dx = cell.X - at.X, dy = cell.Y - at.Y, along = Math.Clamp(dx * p.Ux + dy * p.Uy, 0, Math.Max(0, span));
            double room = MonsterBody(i).Size + p.CollisionRadius + ProjectileWidth + 8;
            if (Math.Pow(dx - p.Ux * along, 2) + Math.Pow(dy - p.Uy * along, 2) <= room * room) (near ??= []).Add(i);
        }
        var open = ShotOpen(p.CollisionRadius);
        for (double along = p.Flown + FlightStep; along < p.Flown + span; along += FlightStep)
        {
            double t = p.Release + along / p.CellsPerSecond;
            var (x, y) = WayPoint(p, along);
            var cell = ((int)Math.Round(x), (int)Math.Round(y));
            if (along >= 1 && open?.Invoke(cell.Item1, cell.Item2) == false) return t + FlightRounding;
            int? size = SizeAt(p, cell, along);
            if (MeetsAnObject(p, size, x, y, t)) return t + FlightRounding;
            if (near is null || p.Before + along <= untouched || size is null) continue;
            foreach (int i in near)
                if (ProjectileGeometry ? ProjectileTouches(i, cell, size.Value, t) : WithinProjectileWidth(MonsterPosition(i, t), x, y)) return t + FlightRounding;
        }
        return p.Flown + span >= p.Length ? p.Release + p.Length / p.CellsPerSecond + FlightRounding : null;
    }

    // What else than a body ProjectilesTick lets an arrow meet at a point of its way: a tornado, a conduit, a tempest, a rod, a crystal, ice.
    private bool MeetsAnObject(SkillProjectile p, int? size, double x, double y, double t) =>
        _tornados.Count > 0 && TornadoAt(p, x, y, t) is not null
        || _thrownWeapons.Count > 0 && (TempestAt(p, x, y) is not null || ConduitsAt(p, x, y).Any())
        || size is int own && (_rods.Count > 0 && RodStruckBy(p, own, x, y, t) is not null || CrystalStruckBy(p, own, x, y) is not null
            || IceAt(((int)Math.Round(x), (int)Math.Round(y)), own, t) is not null);

    // Past the point by a millionth of a second, so that the tick's own way, worked out from the time, has reached it.
    private const double FlightRounding = 1e-6;

    // The next moment after now at which the waiting use's answer can change (ReadyTime's candidates) or it expires.
    private double? QueueDueAt(double now)
    {
        if (_queuedUse is not { } q) return null;
        var times = new List<double> { q.Expires };
        if (SwapFreeAt(q.Use.SkillId) is { } free) return Math.Min(q.Expires, Math.Max(now, FrameAfter(free)));      // it swaps the weapons first (InstanceSessionPoe2.SkillSets.cs)
        if (_playerAction is { } a)
        {
            times.Add(a.Start + ActionStartLockout);
            times.Add(a.End);
            if (ActionLocks(a) is { } locks) times.AddRange(locks.Select(w => a.Start + w.To + 1e-6));
        }
        if (SprintHolds(q.Use, q.At) is { } sprint) times.Add(sprint);
        double next = times.Where(t => t > now).DefaultIfEmpty(double.PositiveInfinity).Min();
        return double.IsFinite(next) ? next : null;
    }

    // The queued action must see the same landing cell on precise and regular ticks.
    private List<byte[]> LandAndRunQueue(double now)
    {
        var landing = SlamTravelTick(now);
        var sent = AsPlayer(() => QueueTick(now));
        if (landing is not null) sent.Insert(0, landing);
        return sent;
    }

    /// <summary>The player's own timed work due by <paramref name="now"/> (<see cref="PlayerDueAt"/>): the waiting use,
    /// the held skill's next action, the melee and bolt hits, the player's scheduled entries (a release, a projectile's
    /// hits), the area and skill hits. Its messages are what <see cref="Tick"/> would have sent for that work. Empty
    /// otherwise and after the player has left.</summary>
    public IReadOnlyList<byte[]> DueTick(double now)
    {
        lock (_lock)
        {
            var sent = AfterStarts(Stepping(() => KeepingSheet(() => DueTickLocked(now))));
            CallOver(tick: false);
            return sent;
        }
    }

    private IReadOnlyList<byte[]> DueTickLocked(double now)
    {
        now = GameTime(now);
        _clock = now;
        observationTime = Math.Max(observationTime, now);
        if (!InWorld || LeavingTo is not null) return [];
        RollTick(now);
        ApproachTick(now);
        var sent = LandAndRunQueue(now);
        sent.AddRange(AsPlayer(() => HeldTick(now)));
        sent.AddRange(AsPlayer(() => AttackTick(now)));
        sent.AddRange(ScheduledTick(now, playerOnly: true));
        LandAimTurn(now);
        sent.AddRange(AsPlayer(() => AreaHitTick(now)));
        sent.AddRange(AsPlayer(() => SkillAttackTick(now)));
        sent.AddRange(StateStatsChanged(now));
        NotePlayerActions(sent, now);
        ShieldUpkeep(sent, now);
        if (measure is not null) MeasurePackets(sent, now);
        return sent;
    }
}
