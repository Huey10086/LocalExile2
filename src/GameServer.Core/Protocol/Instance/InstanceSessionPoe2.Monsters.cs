using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The area's monsters fighting back (PORTING-POE2.md, wave 23): they chase the player (or one of its minions,
/// wave 51) within their aggro range and attack in reach; their hits take the player's life, and at 0 the player dies.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The 0x1c8 flags of the server's monster actions (PoE1's 0x0408). A swing's order has others
    /// (<see cref="AttackOrderFlags"/>, <see cref="ChaseByOrder"/>). The Move action's skill is <see cref="MoveSkillId"/>; with PoE1's 0x2909
    /// PoE2's monsters stood (live 2026-11-04). Bosses walk by direction moves (0x64); MoveTo (0x1e0) only glides.</summary>
    public const ushort MonsterActionFlags = 0x0408;

    /// <summary>How often a monster decides (seconds), and the cells its target must move before it re-orders a chase.</summary>
    public const double DecisionSeconds = 0.25;
    public const int RechaseCells = 3;

    /// <summary>Cells added to a monster's attack distance for its reach (the bodies' sizes), and to that again before a
    /// swing in progress misses a player who walked off.</summary>
    public const int ReachSlack = 2, DodgeSlack = 3;

    // Each monster's estimate (MonsterWalk: what the client walks from the server's moves) and fight state.
    private sealed class MonsterState
    {
        public required MonsterWalk Walk;
        public bool Aggro;
        public double NextDecision, FreeAt;
        // It does nothing in a client's frame that begins before (InstanceSessionPoe2.ClientFrames.cs).
        public double FrameFrom = double.NegativeInfinity;
        // Under the ground meanwhile: its body is in nobody's way (BossMovePoe2.Submerges).
        public (double From, double Until) NoBody = (double.PositiveInfinity, double.NegativeInfinity);
        public bool HasBody(double t) => t < NoBody.From || t >= NoBody.Until;
        // The end (MonsterWalk.Arrive) of the last leg at which it was asked for the next one (InstanceSessionPoe2.ChaseLegs.cs).
        public double LegAsked = double.NaN;
        public int NarrowSteps;     // legs still to come before a way wide enough is looked for again (InstanceSessionPoe2.MonsterSync.cs)
        // The place round the player it took (ChaseGoal): cells from the player, and where the player stood then.
        public (int X, int Y, (int X, int Y) Player)? Place;
        // Where and since when its chase has come no farther than a few cells, and what stood round it when it gave up (StandsBehind).
        public ((int X, int Y) Cell, double Since) Chasing;
        public long? Behind;
        // Who it goes for, who its swing in progress is at, and who hit it last (and when): a minion's id, null (or the
        // player's id for Grudge) for the player (InstanceSessionPoe2.Minions.cs).
        public uint? Target, SwingTarget, Grudge;
        public double GrudgeAt;
        // The segment of the player's Shield Wall in its way, which it strikes at (BarredBy).
        public WallSegment? Barred;
        public double? Hit;
        public (int X, int Y) SwingFrom;
        // The clip in progress moves the monster itself (InstanceSessionPoe2.ClipMoves.cs), and one did since its last order.
        public ClipMoveRun? ClipMove;
        public (int X, int Y)? ClipMovedFrom;
        // The action in progress is a throw (its ranged attack) aimed at AimAt, not a swing.
        public bool Throw;
        public (int X, int Y) AimAt;
        // Where a throw whose clip takes the aim along aims by now (InstanceSessionPoe2.MonsterAim.cs).
        public FollowedAim? ThrowAim;
        // The throw's contacts (seconds of action time, on the clock or already at the throw's speed), the next one to
        // release at and how many projectiles the action has released.
        public IReadOnlyList<double> ThrowContacts = [];
        public IReadOnlyList<StrikePlace?> ThrowContactsAt = [];
        public int ThrowContact, ThrowFired;
        // The swing on the animation clock (InstanceSessionPoe2.AnimationClock.cs): its clip's contact and length in
        // action time; Hit and FreeAt follow the clock's rate.
        public ActionClock? Clock;
        public double ClockContact, ClockDuration;
        /// <summary>The attack speed the swing began with (<see cref="MonsterAttackSpeed"/>); the client reads it once, at the start.</summary>
        public double SwingSpeed = 1;
        // The sweeps of a swing timed by its damage patterns, and how far they have been followed (FollowSweep).
        public SweptSwing? Sweep;
        public (ushort Sequence, double Angle)? Faced;      // the way its action's clip has turned its body (FollowSwing, FollowAim)
        public SweepFollower? Follower;
        // The action sequence of the swing or throw in progress (its 0x1c8's; its melee hit 0x1cd carries it).
        public ushort SwingSequence = NoActionSequence;
        public ushort? BlowTold;   // lab only: the swing whose blow has its line (InstanceSessionPoe2.BlowTrace.cs)
        // The chain of clips its last swing was a part of (InstanceSessionPoe2.ClipChains.cs).
        public ClipChain Chain;
        // The last channelled action begun (Bosses.cs EndsChannel).
        public (double Began, ushort Sequence) Channel;
        // The action whose clip moves it (InstanceSessionPoe2.MonsterClipMoves.cs).
        public ushort? MovesIn;
        public CombatMeasurementPoe2.Link? Trace;
        // The swing's hit on the player goes queued, two frames before its contact (MonsterHitSync).
        public bool HitQueued;
        // The client's per-object walk speed roll (Poe2MonsterSpeedRoll): a factor on its MovementSpeed.
        public double SpeedRoll = 1;
        // Where it last turned to (radians), and where its corpse goes (InstanceSessionPoe2.CorpseMoves.cs).
        public double? Facing;
        public IReadOnlyList<(double At, (int X, int Y) Cell)>? CorpseWay;
        // The curse it is casting, until the cast's contact (KitCurse, InstanceSessionPoe2.PlayerDebuffs.cs); a stun or a
        // freeze drops it with the swing.
        public World.MonsterCurse? Curse;
        // Its last attack order: number, time, whom it names (InstanceSessionPoe2.ChaseOrders.cs).
        public ushort Order;
        public (int X, int Y)? OrderCell;
        public int? LifeSeen;                          // (GivesUp: when it was hurt last)
        public double HurtAt = double.NegativeInfinity;
        public double OrderAt = double.NegativeInfinity, LedUntil = double.NegativeInfinity, StandsSince = double.NaN, FarSince = double.NaN;
        public uint? OrderFoe;
        public MonsterMove? OrderMove;      // the kit's move it is ordered to; null: its plain swing
        public long OrderRound;
        public bool OrderWaits;     // it was given during a stun and begins after it
    }

    /// <summary>A factor on every monster's and minion's MovementSpeed (cells/s) for the server's estimate, to match the
    /// client's walk once measured (scripts/re/poe2/track_monsters.py); 1 = MovementSpeed as is.</summary>
    public double MonsterSpeedScale { get; set; } = 1;

    /// <summary>How often a walking monster's or minion's move is sent again as a correction (seconds; infinity: only
    /// on a turn, as before <see cref="MonsterWalk"/>).</summary>
    public double MonsterCorrectionSeconds { get; set; } = MonsterWalk.CorrectionSeconds;

    /// <summary>Called (under the session's lock) with a line for each move sent to a monster or minion and the estimate it
    /// starts: "move &lt;object id&gt; &lt;dx&gt;,&lt;dy&gt; at &lt;x&gt;,&lt;y&gt; pos &lt;x&gt;,&lt;y&gt; to &lt;x&gt;,&lt;y&gt; speed &lt;cells/s&gt; in &lt;seconds&gt;"
    /// (the Gateway logs it with Game_POE2_TRACE=1, for track_monsters.py's compare).</summary>
    public Action<string>? MonsterTrace { get; set; }

    // The 0x64 for an order of a monster's or minion's walk, traced.
    private byte[] SendWalk(uint id, MonsterWalk walk, MonsterWalk.Order order, double now)
    {
        if (MonsterTrace is { } trace)
        {
            var (px, py) = walk.Position(now);
            trace(FormattableString.Invariant(
                $"move {id} {order.Dx},{order.Dy} at {order.X},{order.Y} pos {px:0.##},{py:0.##} to {walk.To.X},{walk.To.Y} speed {walk.Speed:0.##} in {Math.Max(0, walk.Arrive - now):0.###}"));
        }
        if (!order.IsStop && MonsterIndex(id) is int turned) TurnsTo(turned, order.Dx, order.Dy);
        if (walk.ByOrder) return MoveOrder(id, walk, order);
        return InstanceMovementPoe2.DirectionMoveEcho(id, order.Dx, order.Dy, order.X, order.Y);
    }

    // The body radius (cells) a route keeps clear beside it: half the variety's ObjectSize, at most 2 (a whole size kept
    // monsters out of the narrow ways they walk through).
    private static double BodyRadius(Poe2Monsters.Variety? v) => Math.Min(2, (v?.ObjectSize ?? 0) / 2.0);

    /// <summary>Seconds after the player enters the area before the monsters act, without <see cref="WaitForClient"/> (the client is still loading).</summary>
    public const double ArrivalSeconds = 2;

    /// <summary>The monsters rest until the player's first step or use in the area. Officially she is protected so long (recorded twice, 27 Dec, 1.0.1:
    /// in_grace_period and cannot_be_damaged, gone as she set off 1.65 and 0.80 s after her arrival).</summary>
    public bool WaitForClient { get; set; }

    // Sent once, in the frame in which the client takes its loading screen's state off and shows the area (1.0.1: 0x1411ea420).
    private const ushort LoadedId = 0x221;
    // For one who only stands there. How long the official protection lasts then is not recorded.
    private const double ArrivalGraceSeconds = 3;
    private bool _firstAct;
    private double _clientReadyAt = double.PositiveInfinity, _enteredAt = double.NaN;

    private void NoteClientReady(double now)
    {
        if (double.IsPositiveInfinity(_clientReadyAt)) _clientReadyAt = now;
    }

    private void NoteFirstAct(ReadOnlySpan<byte> message)
    {
        if (!_firstAct) _firstAct = InstanceMovementPoe2.ReadDirectionMove(message, out _) is { IsStop: false } || InstanceSkillsPoe2.ReadUseSkill(message, out _) is not null;
    }

    private double ArrivalRest => WaitForClient ? 0 : ArrivalSeconds;      // (HoldMonsters holds them)

    private bool HoldMonsters(double now)
    {
        if (!WaitForClient || (_firstAct |= Walk.Walking)) return false;
        if (double.IsNaN(_enteredAt)) _enteredAt = now;
        // A missing notification must not freeze the encounter indefinitely.
        if (now - _enteredAt > 90) NoteClientReady(now);
        return now < _clientReadyAt + ArrivalGraceSeconds;
    }

    private MonsterState[] _monsterStates = [];
    internal int _playerLife, _energyShieldNow;

    // "Cannot have Energy Shield" (0x1427d94c0 beside "starts at zero"): the maximum stays, none of it is there.
    internal int _playerEnergyShield
    {
        get => _energyShieldNow;
        set => _energyShieldNow = value > 0 && NoCurrentShield() ? 0 : value;
    }

    private bool NoCurrentShield() => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "cannot_have_current_energy_shield") != 0;

    /// <summary>The player's current energy shield (the server's).</summary>
    public int PlayerEnergyShield { get { lock (_lock) return _playerEnergyShield; } }

    /// <summary>The energy shield's recharge: it starts this long after the last damage, then gains this share of the
    /// maximum per second: GameConstants BaseShieldRegenCooldownTimeMs 4000 and Character.ot
    /// energy_shield_recharge_rate_per_minute_% 750 (wave 104; the delay was 2 s, PoE1's). With Game_POE2_COMBAT_RULES
    /// energy_shield_delay_-% and energy_shield_recharge_rate_+% apply.</summary>
    public const double EnergyShieldRechargeDelay = Poe2CombatRules.EnergyShieldRechargeDelaySeconds,
        EnergyShieldRechargePerSecond = Poe2CombatRules.EnergyShieldRechargePerSecond;

    // When the recharge was last put off: the last loss of energy shield (KeywordPopups row 253: "Further loss of Energy
    // Shield resets this delay"), with Eternal Youth, whose life recharges in its place, also of life.
    private double _lastHitAt = double.NegativeInfinity, _rechargeFrom;

    // Damage on the player of which `chaos` is chaos: what the energy shield loses and what is left for life. Chaos damage
    // removes twice its value from the shield (KeywordPopups rows 5 and 90). A shield too small for the hit takes the chaos
    // part first (Path of Building PoE2, CalcDefence reducePoolsByDamage: the damage types from Chaos down to Physical).
    private (int Shield, int Left) ShieldTakes(int damage, int chaos)
    {
        int past = PastShield(damage);
        if (past > 0)
        {
            chaos -= PastShield(chaos);
            var (taken, left) = ShieldTakesOf(damage - past, Math.Min(chaos, damage - past));
            return (taken, left + past);
        }
        return ShieldTakesOf(damage, chaos);
    }

    private (int Shield, int Left) ShieldTakesOf(int damage, int chaos) => ShieldTakesOf(damage, chaos, _playerEnergyShield);

    // Puts the recharge off when the damage took what recharges.
    private void PutOffRecharge(int shield, int left, double now)
    {
        if (shield > 0 || left > 0) BreakMeditation();
        if (shield <= 0 && !(left > 0 && Poe2PassiveStats.Enabled && (Poe2PassiveStats.Has(PassiveStatBag(), Poe2PassiveStats.EternalYouth) || LifeRechargesToo))) return;
        if (_convalescing is not null || RechargeHolds(now)) return;
        _lastHitAt = now;
        interruption = measure?.Emit("recharge_reset", now, null, PlayerId, new { shield_before = _playerEnergyShield });
    }

    // Whether the shield recharges, and when that began.
    private bool _recharging;
    private double _rechargeBegunAt = double.NegativeInfinity;

    // The energy shield recharged a second once it recharges: none with the keystones that end it or give it to life.
    private double ShieldRechargePerSecond(double now) => Keystone(ScarredFaith) || Poe2PassiveStats.Enabled && PassiveStatBag() is var s
        && (Poe2PassiveStats.Has(s, Poe2PassiveStats.ZealotsOath) || Poe2PassiveStats.Has(s, Poe2PassiveStats.EternalYouth))
            ? 0 : _maximumEnergyShield * EnergyShieldRechargePerSecond * RechargeFactor(now);

    // The energy shield's recharge since the last tick: S→C 0x1cf on the shield pool, in whole points.
    private IEnumerable<byte[]> EnergyShieldTick(double now)
    {
        ForgiveFullPools();
        // Zealot's Oath: "Energy Shield does not Recharge"; Eternal Youth: "Life Recharges instead of Energy Shield".
        var keystones = PassiveStatBag();
        if (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(keystones, Poe2PassiveStats.ZealotsOath) || Keystone(ScarredFaith)) { _rechargeFrom = now; yield break; }
        if (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(keystones, Poe2PassiveStats.EternalYouth))
        {
            foreach (var m in LifeRechargeTick(now)) yield return m;
            yield break;
        }
        if (LifeRechargesToo) foreach (var m in LifeRechargeTick(now)) yield return m;
        // "You lose {0}% of maximum Energy Shield per second": the shield does not recharge then (0x1427d94c0).
        if (Poe2PassiveStats.Enabled && S(keystones, "energy_shield_lost_per_minute_%") is > 0 and var lost)
        {
            foreach (var m in LoseEnergyShield(lost, now)) yield return m;
            yield break;
        }
        if (NoCurrentShield()) yield break;
        double start = Math.Max(_lastHitAt, _shieldInterruptedAt) + RechargeDelay(now);
        if (_playerLife <= 0 || _playerEnergyShield >= _maximumEnergyShield || now < start) { (_rechargeFrom, _recharging) = (now, false); yield break; }
        if (!_recharging)
        {
            (_recharging, _rechargeBegunAt) = (true, Math.Max(_rechargeFrom, start));
            foreach (var m in ArchonOnRecharge(now).ToList()) yield return m;
        }
        double from = Math.Max(_rechargeFrom, start), rate = ShieldRechargePerSecond(now);
        if (rate <= 0) yield break;
        int gain = (int)((now - from) * rate);
        if (gain <= 0) yield break;
        _rechargeFrom = from + gain / rate;
        int before = _playerEnergyShield;
        _playerEnergyShield = Math.Min(_maximumEnergyShield, before + gain);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "es", cause = "recharge", before, after = _playerEnergyShield,
            maximum = _maximumEnergyShield, rate, eligible = double.IsFinite(start) ? (double?)start : null, integrated_from = from,
            interruption = interruption?.Id });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
    }

    // Eternal Youth's recharge: life, at the energy shield's rate and delay, of the maximum life (the description's
    // "Life Recharges instead of Energy Shield"; the rate as a share of the pool recharged is the ES recharge's).
    private IEnumerable<byte[]> LifeRechargeTick(double now)
    {
        double start = _lastHitAt + RechargeDelay(now);
        if (_playerLife <= 0 || _playerLife >= LifeKept() || LifeHeld || now < start || double.IsNaN(_lifeRechargeFrom)) { _lifeRechargeFrom = now; yield break; }
        double from = Math.Max(_lifeRechargeFrom, start), rate = _maximumLife * EnergyShieldRechargePerSecond * LifeRechargeFactor(now);
        if (rate <= 0) yield break;
        int gain = (int)((now - from) * rate);
        if (gain <= 0) yield break;
        _lifeRechargeFrom = from + gain / rate;
        int before = _playerLife;
        _playerLife = Math.Min(LifeKept(), before + gain);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "life", cause = "recharge", before, after = _playerLife, maximum = _maximumLife, rate });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
    }

    /// <summary>The player's current life (the server's).</summary>
    public int PlayerLife { get { lock (_lock) return _playerLife; } }

    private void InitMonsters()
    {
        _playerLife = LifeKept();
        _playerEnergyShield = _maximumEnergyShield;
        _playerWard = _maximumWard;
        _monsterStates = [.. _monsters.Select((m, i) =>
        {
            double roll = MonsterSpeedRollOf(i);
            return new MonsterState
            {
                Walk = new MonsterWalk(m.Object.GridX, m.Object.GridY, Math.Max(1, m.Variety?.MovementSpeed ?? 1) * roll),
                SpeedRoll = roll,
            };
        })];
    }

    /// <summary>The i-th monster's walk speed roll as the client draws it (Poe2MonsterSpeedRoll: keyed by its object id
    /// and the type hash its 0x2f7 names); 1 when off or its variety has no range.</summary>
    internal double MonsterSpeedRollOf(int i) =>
        Poe2MonsterSpeedRoll.WalkFactor(MonsterId(i), InstanceEntities.ObjectTypeHash(_monsters[i].TypePath), _monsters[i].Variety);

    // Monsters of a pack start deciding a little apart, so that they do not all swing on the same frame. Whole intervals alone
    // let all of them decide in the same tick ever after: 28 path searches held the session 38 ms, every 8th tick (live
    // 2026-12-26). So each four are an eighth of the interval (about a tick) behind the four before.
    internal static double Stagger(int i) => (i % 4 + i / 4 % DecisionPhases / (double)DecisionPhases) * DecisionSeconds;

    private const int DecisionPhases = 8;

    // The monster's next decision: its own place in the interval, whenever it decided last. Counted from now, a late tick (or a
    // shared start) put monsters together and nothing parted them again: 54 of 63 decided in one tick (live 2026-12-26).
    // At least half an interval off, so that one decision that came at another time (a swing's end) is not followed at once.
    internal static double DecisionAfter(int i, double now)
    {
        double place = i % DecisionPhases / (double)DecisionPhases * DecisionSeconds;
        return place + Math.Ceiling((now + DecisionSeconds / 2 - place) / DecisionSeconds) * DecisionSeconds;
    }

    private void ArriveMonsters(double now)
    {
        for (int i = 0; i < _monsterStates.Length; i++) _monsterStates[i].NextDecision = now + ArrivalRest + Stagger(i);
        ArriveBosses();
        ArriveEmerge();     // after the bosses: they keep their own intro (InstanceSessionPoe2.Emerge.cs)
    }

    /// <summary>Where the server estimates the i-th monster is at <paramref name="now"/>.</summary>
    public (int X, int Y) MonsterCell(int i, double now) => _monsterStates[i].Walk.Cell(now);

    // Where the i-th monster's present walk has it at a later time.
    private (int X, int Y) MonsterCellAhead(int i, double now, double then) => _monsterStates[i].Walk.CellAhead(now, then);

    /// <summary>The i-th monster's walk estimate (tests walk a monster without its AI).</summary>
    internal MonsterWalk MonsterWalkOf(int i) => _monsterStates[i].Walk;

    /// <summary>The same in fractional cells (a projectile's line is checked against it).</summary>
    public (double X, double Y) MonsterPosition(int i, double now) => _monsterStates[i].Walk.Position(now);

    internal static double Distance((int X, int Y) a, (int X, int Y) b) =>
        Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A hit on the monster wakes it up (whatever its aggro range) and turns it on the hitter (the player, or the
    /// minion <paramref name="by"/>) for a while (<see cref="GrudgeSeconds"/>; the time is taken at its next decision).</summary>
    private void Provoke(int i, uint? by = null) =>
        (_monsterStates[i].Aggro, _monsterStates[i].Grudge, _monsterStates[i].GrudgeAt) = (true, by ?? PlayerId, double.NaN);

    private IEnumerable<byte[]> MonsterTick(double now)
    {
        if (_pausedAt is not null || HoldMonsters(now)) yield break;
        var player = Walk.Cell(now);
        KeepMonstersApart(now);
        foreach (var m in MonsterShotsTick(player, now)) yield return m;
        foreach (var m in EmergeTick(player, now)) yield return m;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0 || IsAway(i) || WaitingToEmerge(i) || _onBalconies.Contains(i) || _monsters[i] is not { Variety: { } variety } monster) continue;
            // A monster with a kit throws its projectiles through it (InstanceSessionPoe2.MonsterSkills.cs, wave 96).
            var kit = KitOf(i);
            var (attack, ranged) = (kit?.SuppressBasicSwing == true ? null : monster.Attack, kit is null ? monster.Ranged : null);
            if (attack is null && ranged is null && kit is null)
            {
                // One that never attacks (a practice target) is carried by its heavy stun as any other: seen in the client, 8 cells.
                if (_monsterStates[i].ClipMove is { Stun: true }) StepClipMove(i, now);
                continue;
            }
            var s = _monsterStates[i];
            s.Walk.ByOrder = ChaseByOrder && !_daemons.Contains(i) && (BossLegsByOrder || !_bosses.ContainsKey(i) || BossWalksByOrder(i));
            RetimeSwing(i, now);
            if (FrameBegins() < s.FrameFrom) BossBusy(i, now + 1e-6);
            if (StepClipMove(i, now) is { } turned) yield return turned;
            // Frozen (InstanceSessionPoe2.SpellAilments.cs): it stands until it thaws.
            if (IsMonsterFrozen(i, now) || IsTimeStopped(i, now))
            {
                if (s.Walk.Stop(now) is { } frozen) yield return SendWalk(MonsterId(i), s.Walk, frozen, now);
                continue;
            }
            // A queued hit is decided and sent two frames before its contact (InstanceSessionPoe2.AnimationClock.cs).
            // A throw's contacts that are all due by now release in one tick (a clip can have several at one moment).
            while (s.Hit is double hitAt && now >= hitAt - (s.HitQueued ? QueuedHitLeadSeconds : 0))
            {
                using var ancestry = measure?.Enter(s.Trace);
                s.Hit = null;
                if (s.Throw && ranged is not null)
                {
                    Throw(i, ranged, hitAt);
                    // The clip's next contact releases again (Poe2MonsterVolley.CountAt).
                    if (++s.ThrowContact < s.ThrowContacts.Count)
                    {
                        double next = s.ThrowContacts[s.ThrowContact];
                        if (s.Clock is { } running) (s.ClockContact, s.Hit) = (next, running.Deadline(next));
                        else s.Hit = hitAt + next - s.ThrowContacts[s.ThrowContact - 1];
                    }
                }
                else if (attack is not null)
                {
                    var struck = ShareOf(attack, StrikeOf(s) * (kit?.SwingMultiplier ?? 1));
                    if (_standing.Count > 0) foreach (var m in SwingReachesCrystals(i, struck, s.SwingFrom, s.SwingTarget is uint at0 && FindMinion(at0) is { } swungAt ? MinionCell(swungAt, now) : player, now)) yield return m;
                    if (_shieldWall.Count > 0) foreach (var m in SwingReachesWall(i, struck, s.SwingFrom, s.SwingTarget is uint at1 && FindMinion(at1) is { } swungTo ? MinionCell(swungTo, now) : player, now)) yield return m;
                    foreach (var m in OfSweep(i, s is { Clock: not null, Sweep: { } swept } ? swept with { From = s.SwingFrom } : null,
                            s.Follower?.Last ?? -1, s.Clock?.Rate ?? 1, () => s.SwingTarget is uint minion ? MonsterHitMinion(i, struck with { Sequence = s.SwingSequence }, minion, now) : MonsterHit(i, struck, player, now, hitAt)))
                        yield return m;
                    NextStrike(i, s, now);
                }
            }
            if (DecidesAtLegEnd(i, s, player, now)) s.NextDecision = now;
            else if (s.Walk.Tick(now) is { } arrived)
            {
                yield return SendWalk(MonsterId(i), s.Walk, arrived, now);
                foreach (var m in ResyncIfDrifted(i, now)) yield return m;
            }
            foreach (var m in StartsToRun(i, s, now)) yield return m;
            if (s.Walk.HoldsOrder)
            {
                if (_playerLife <= 0) { if (s.Walk.Stop(now) is { } peace) yield return SendWalk(MonsterId(i), s.Walk, peace, now); }
                else if (_bosses.ContainsKey(i)) { if (BossOrderDecides(i, player, now)) s.NextDecision = now; }
                else if (FollowOrder(i, s, player, now, out bool decides) is { } again) yield return again;
                else if (decides) s.NextDecision = now;
            }
            if (now < s.NextDecision || _playerLife <= 0) continue;
            s.NextDecision = DecisionAfter(i, now);
            if (PlaceAfterClipMove(i, now) is { } placed) yield return placed;
            if (_capturedSouls.TryGetValue(i, out int master))
            {
                foreach (var m in SoulDecides(i, master, now)) yield return m;
                continue;
            }
            if (RunsBurning(i) is { } bursts)
            {
                foreach (var m in PigDecides(i, bursts, player, now)) yield return m;
                continue;
            }
            // Nobody it knows of (InstanceSessionPoe2.Stealth.cs).
            if (_stealthUntil is not null && (_bosses.ContainsKey(i) || _minions.Count == 0)) continue;
            // A boss decides by its script (InstanceSessionPoe2.Bosses.cs, wave 75).
            if (_bosses.TryGetValue(i, out var boss))
            {
                foreach (var m in BossDecide(i, boss, variety, player, now)) yield return m;
                continue;
            }
            var at = MonsterCell(i, now);
            // The player or a minion (the nearest, or the one that hit it: InstanceSessionPoe2.Minions.cs); a ranged
            // monster's throw stays at the player.
            var foe = MonsterTarget(i, at, player, now);
            if (_stealthUntil is not null && s.Target is null) continue;
            double d = Distance(at, foe), toPlayer = Distance(at, player);
            if (!s.Aggro && StillWaits(i))
            {
                if (!WaitEnds(i, d, now)) continue;
            }
            else if (!s.Aggro && d > NoticeRange(variety))
            {
                foreach (var m in Wander(i, s, at, toPlayer, now)) yield return m;
                continue;
            }
            if (GivesUp(i, s, variety, d, now))
            {
                foreach (var m in ComesUp(i, now)) yield return m;
                foreach (var m in StopsRunning(i, now)) yield return m;
                if (s.Walk.Stop(now) is { } leaves) yield return SendWalk(MonsterId(i), s.Walk, leaves, now);
                continue;
            }
            if (!s.Aggro) foreach (var m in AlertMinions(i, now)) yield return m;
            s.Aggro = true;
            foreach (var m in WanderEnds(i, now)) yield return m;
            s.Barred = BarredBy(i, at, foe, now);
            if (s.Barred is { } stone) foe = stone.Cell;
            foreach (var m in ModHelpersFollow(i, toPlayer, now)) yield return m;
            if (now < s.FreeAt || s.Throw && s.Hit is not null) continue;   // mid-swing, or a throw with a contact left
            if (kit is not null)
            {
                var (acted, kitSent) = KitDecide(i, kit, at, foe, player, now);
                foreach (var m in kitSent) yield return m;
                if (acted) continue;
            }
            if (attack is not null && !monster.NoSwing && (s.Barred is not null
                || MonsterSwingInRange(i, at, foe, s.Target, now) && (s.Target is not null || s.Walk.ByOrder || InReachToo(i, at, foe, MonsterReach(i), now))))
            {
                bool ordered = s.Walk.HoldsOrder && s.OrderMove is null && s.OrderFoe == s.Target && s.Barred is null;
                foreach (var m in StopsRunning(i, now)) yield return m;
                if (StandsToAct(i, s, now) is { } stop) yield return stop;
                foreach (var m in ResyncIfDrifted(i, now)) yield return m;
                (s.SwingFrom, s.Throw) = (at, false);
                s.SwingTarget = s.Target;
                // At the swing's contact (its melee trail; live 2026-11-29 the half-way point was ~0.6 s late), else half-way.
                // Temporal Chains slows its actions (InstanceSessionPoe2.Curses.cs).
                double slow = MonsterActionSpeed(i, now);
                s.SwingSpeed = MonsterAttackSpeed(i, variety.AttackEffect);
                s.SwingSequence = ordered ? s.Order : s.Walk.ByOrder ? NextOrderNumber(MonsterId(i)) : NextActionSequence(MonsterId(i));
                s.Trace = measure?.Emit("monster_action", now, MonsterId(i), s.Target ?? PlayerId,
                    new { sequence = s.SwingSequence }, attack.SkillId, action: true);
                s.HitQueued = false;
                string? swingKey = TakeChainPart(i, AnimationKeyOf(monster, variety.AttackEffect), now);
                StartClipMove(i, swingKey, at, foe, attack.AttackMs, s.SwingSequence, slow * s.SwingSpeed, now);
                // (With a bow or crossbow in its hand and no kit shot, the client's action is the projectile class of ActionTypes Melee
                // (World.MonsterHeld.Shoots: vtable 0x1431fc388, a ProjectileAction), not the Melee class whose sweep plays a
                // queued hit: only a contact event is counted on.)
                if (ClockedHit(monster, swingKey, at, foe, attack.AttackMs, melee: true,
                        s.SwingSequence, meleeAction: monster.Object.Held is not { Shoots: true }) is { } clocked)
                {
                    // The clip the client plays: its contact and its length, at the monster's action speed.
                    (s.Clock, s.ClockContact, s.ClockDuration) = (new ActionClock(now, slow * s.SwingSpeed), clocked.Contact, clocked.Duration);
                    s.Hit = s.Clock.Deadline(clocked.Contact);
                    s.FreeAt = s.NextDecision = s.Clock.Deadline(clocked.Duration);
                    s.HitQueued = s.Barred is null && QueuesHit(i, clocked.Queueable, s.Target);
                    (s.Sweep, s.Follower) = (clocked.Sweep, clocked.Sweep is { } swept ? new(swept.Sweeps.Count) : null);
                    FollowSwing(i, clocked.Sweep, slow * s.SwingSpeed, at, foe, s.Target, now);
                }
                else
                {
                    // A gap of the clock (logged once): the averaged contactMs of monster_varieties.py, else half-way.
                    (s.Clock, s.Sweep) = (null, null);
                    slow *= AuraSpeedMore(i);       // its own speed is in the attack's times already
                    s.Hit = now + (attack.ContactMs > 0 ? attack.ContactMs / 1000.0 : attack.AttackMs / 1000.0 * ContactPoint) / slow;
                    s.FreeAt = s.NextDecision = now + attack.AttackMs / 1000.0 / slow;
                }
                ChainEnds(i, s.FreeAt);
                if (kit?.Moves.FirstOrDefault(m => m is { Generic: true, EndsIt: true }) is { } last) EndsBySwing(i, last, at, foe, now);
                MonsterClipMoves(i, swingKey, attack.AttackMs / 1000.0, at, foe, s.SwingSequence,
                    t => MonsterActionSpeed(i, t) * s.SwingSpeed, now);
                TurnsTo(i, foe.X - at.X, foe.Y - at.Y);
                foreach (var m in LosesRocks(i)) yield return m;
                if (!ordered)
                {
                    byte[] told = InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, foe.X, foe.Y,
                        attack.SkillId, s.Walk.ByOrder ? AttackOrderFlags : MonsterActionFlags, s.Barred?.Id ?? s.Target ?? PlayerId, s.SwingSequence, s.Walk.ByOrder ? OrderLast : (byte)0);
                    yield return s.Walk.ByOrder ? Decided(MonsterId(i), told) : told;
                }
                if (s.Walk.ByOrder) yield return OrderBegins(MonsterId(i), !ordered || now - s.OrderAt < HalfAFrame);
                if (s.Target is null) foreach (var m in AlertMinions(i, now)) yield return m;
                continue;
            }
            // In range of its projectile with a clear line: it stops where it is and throws at the player's cell (a
            // ranged monster keeps its distance; only a player in melee reach gets its melee).
            if (ranged is not null && toPlayer <= ranged.Reach && ShotLineClear(at, player))
            {
                if (StandsToAct(i, s, now) is { } stop) yield return stop;
                foreach (var m in ResyncIfDrifted(i, now)) yield return m;
                (s.SwingFrom, s.AimAt, s.Throw, s.HitQueued) = (at, player, true, false);
                // The shot leaves at the throw's contact (the clip's "contact" event), else half-way.
                double slowThrow = MonsterActionSpeed(i, now);
                s.SwingSpeed = MonsterAttackSpeed(i, variety.Ranged?.Effect ?? -1);
                s.SwingSequence = TellsAsRecorded(s) ? NextOrderNumber(MonsterId(i)) : NextActionSequence(MonsterId(i));
                s.Trace = measure?.Emit("monster_action", now, MonsterId(i), PlayerId,
                    new { sequence = s.SwingSequence }, ranged.SkillId, action: true);
                string? throwKey = TakeChainPart(i, AnimationKeyOf(monster, variety.Ranged?.Effect ?? -1), now);
                if (variety.Ranged is not null
                    && ClockedSwing(monster, throwKey, at, player, ranged.AttackMs, melee: false,
                        s.SwingSequence) is { } clocked)
                {
                    (s.Clock, s.ClockContact, s.ClockDuration) = (new ActionClock(now, slowThrow * s.SwingSpeed), clocked.ContactSeconds, clocked.DurationSeconds);
                    s.Hit = s.Clock.Deadline(clocked.ContactSeconds);
                    s.FreeAt = s.NextDecision = s.Clock.Deadline(clocked.DurationSeconds);
                    (s.ThrowContacts, s.ThrowContactsAt) = (clocked.ContactsSeconds, clocked.ContactsAt);
                }
                else
                {
                    (s.Clock, s.ThrowContactsAt) = (null, []);
                    slowThrow *= s.SwingSpeed;
                    s.Hit = now + (ranged.ContactMs > 0 ? ranged.ContactMs / 1000.0 : ranged.AttackMs / 1000.0 * ContactPoint) / slowThrow;
                    s.FreeAt = s.NextDecision = now + ranged.AttackMs / 1000.0 / slowThrow;
                    s.ThrowContacts = ranged.ContactMs > 0 && variety.Ranged?.ContactsMs is { Length: > 1 } each
                        ? [.. each.Select(ms => ms / 1000.0 / slowThrow)] : [];
                    // The action lasts to its last contact at least (the clip's length is not known here).
                    s.FreeAt = s.NextDecision = Math.Max(s.FreeAt, s.ThrowContacts.Count > 0 ? now + s.ThrowContacts[^1] : s.Hit.Value);
                }
                (s.ThrowContact, s.ThrowFired) = (0, 0);
                ChainEnds(i, s.FreeAt);
                MonsterClipMoves(i, throwKey, ranged.AttackMs / 1000.0, at, player, s.SwingSequence,
                    t => MonsterActionSpeed(i, t) * s.SwingSpeed, now);
                s.ThrowAim = FollowMonsterAim(i, throwKey, ranged.AttackMs / 1000.0, slowThrow * (s.Clock is null ? 1 : s.SwingSpeed), at, player, null, s.SwingSequence,
                    [.. s.ThrowContacts.Select(c => now + (s.Clock is null ? c : c / (slowThrow * s.SwingSpeed))), s.Hit!.Value], now);
                TurnsTo(i, player.X - at.X, player.Y - at.Y);
                if (TellsAsRecorded(s) && (s.ThrowAim is not null || !BendsWhenNamed(i, throwKey, ranged.AttackMs / 1000.0, s.SwingSequence)))
                {
                    foreach (var m in ToldAsRecorded(i, at, player, ranged.SkillId, PlayerId, s.SwingSequence)) yield return m;
                    continue;
                }
                yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, player.X, player.Y,
                    ranged.SkillId, MonsterActionFlags, RangedTargetsPlayer || s.ThrowAim is not null ? PlayerId : null, s.SwingSequence);
                continue;
            }
            // Chase: with the walk map, the next leg of a route round the walls (GridPath, keeping the body clear of them),
            // planned again at every decision; without it, to the edge of its reach on the line to the player. The goal
            // is moved round the player off the other monsters' (the server's AI; the client does not keep them apart). A
            // ranged monster out of range walks only into it (ShotApproach of its range); in range with the line blocked, on
            // towards the player.
            if (ChasesByOrder(i, s, kit, now))
            {
                if (OrderDue(i, s, foe, now)) yield return OrderAttack(i, s, foe, now);
                continue;
            }
            bool intoRange = ranged is not null && toPlayer > ranged.Reach;
            double stopAt = intoRange ? ranged!.Reach * ShotApproach : attack is not null ? MonsterReach(i, s.Target) - 1
                : kit?.Moves.FirstOrDefault(m => m.EndsIt) is { } explosion ? Math.Max(1, explosion.MaxCells - 1) : 1;
            // (Near enough, but a wall in the line: on round it, to the target itself. A place round it can lie behind the wall too.)
            // (One without a swing of its own hits at the ground only, which bodies that touch do not excuse from the line.)
            bool names = kit is not { BasicShape: true } && attack is not null && !monster.NoSwing || kit?.Moves.Any(m => m.Kind == MonsterMoveKind.Melee) == true;
            bool barred = MonsterStartLine && (intoRange ? !StartLineClear(i, at, player, TargetBody(null)) : !StartLineClear(i, at, foe, TargetBody(s.Target), named: names || ranged is not null));
            if (barred) stopAt = 1;
            // (She walks on: near enough that the swing starts within its reach, InReachToo.)
            else if (!intoRange && attack is not null && s.Target is null && ChaseLegsJoin && PlayerMoves(now)) stopAt = Math.Clamp(stopAt - 2, Math.Min(NearestCells(i), stopAt), stopAt);
            var chased = intoRange || s.Target is null && !barred && s.Barred is null ? PlayerAhead(player, now) : foe;
            var goal = intoRange || barred ? chased : ChaseGoal(i, at, chased, now);
            double dc = Distance(at, chased);
            (int X, int Y) target;
            if (_walkable is { } walkable)
                target = intoRange ? ChaseInSight(i, walkable, at, goal, stopAt) : ChaseStep(i, walkable, at, goal, goal == chased ? stopAt : 0);
            else
            {
                double share = goal == chased ? (dc - stopAt) / dc : 1;
                target = ((int)Math.Round(at.X + (goal.X - at.X) * share), (int)Math.Round(at.Y + (goal.Y - at.Y) * share));
            }
            // Chill (K1) and Temporal Chains (K3) both slow the walk (MonsterActionSpeed).
            s.Walk.Speed = Math.Max(1, variety.MovementSpeed) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            target = FreeLeg(i, at, target, now);
            if (StandsBehind(i, at, chased, now))
            {
                if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
                continue;
            }
            if (TooShortALeg(s, target, now)) target = RunsAlong(s, at, player, now) ?? at;
            if (s.Walk.Go(target, now, MonsterCorrectionSeconds, onlyWithAWay: OnlyWithAWay) is { } order) yield return SendWalk(MonsterId(i), s.Walk, order, now);
        }
        foreach (var m in AggroStepTick()) yield return m;
        foreach (var m in LeaveWaits(now)) yield return m;
    }

    /// <summary>Whether the time of an action counts as none of a chase that brings a monster nowhere (env <c>Game_POE2_WAITS_AFTER_CHASE</c>, on unless "0").</summary>
    public bool WaitsOnlyAfterAChase { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WAITS_AFTER_CHASE") != "0";

    // Whether the i-th monster stands and waits behind others: its chase brought it nowhere for a while (from one cell the client's search
    // finds a way round the others, from the next one none and leads it back), and whoever is round it still stands as then. Ours: the
    // official server's AI is not in the client.
    private bool StandsBehind(int i, (int X, int Y) at, (int X, int Y) chased, double now)
    {
        if (!MonsterBodiesEnabled || _monsters.Count < 2) return false;
        const double Cells = 3, Near = 30;
        var s = _monsterStates[i];
        long Round()
        {
            long hash = 17;
            Add(chased.X, chased.Y);
            for (int j = 0; j < _monsters.Count; j++)
                if (j != i && _monsterLife[j] > 0 && !WaitingToEmerge(j) && _monsterStates[j].Walk.StandsOn(now) is var cell && Distance(cell, at) <= Near) Add(j, cell.X, cell.Y);
            return hash;
            void Add(params ReadOnlySpan<int> parts) { foreach (int part in parts) hash = unchecked(hash * 1_000_003 + part); }
        }
        if (s.Behind is { } then)
        {
            if (Round() == then) return true;
            (s.Behind, s.Chasing) = (null, (at, now));
        }
        // (What it did in between was no chase: one that struck from about the same place was taken for one that comes no nearer, and stood ten cells
        // from her without a step or a blow until something moved.)
        if (s.Chasing.Since <= 0 || WaitsOnlyAfterAChase && s.FreeAt > s.Chasing.Since || Distance(at, s.Chasing.Cell) >= Cells || now - s.Chasing.Since > BehindSeconds + 2 * DecisionSeconds + 2 * Cells / s.Walk.Speed)
        {
            s.Chasing = (at, now);
            return false;
        }
        if (now - s.Chasing.Since < Math.Max(BehindSeconds, 2 * Cells / s.Walk.Speed)) return false;
        s.Behind = Round();
        return true;
    }

    private const double BehindSeconds = 1;

    // Where the i-th monster heads for: the player, or, when another live monster's goal already lies where this one
    // would stop (their bodies overlapping), a point at the same distance turned round the player, the nearest free one.
    // This spread is the server's own AI (the official one is not in the client). Two monsters stand at least their
    // two bodies apart on the client (Poe2Bodies.Blocks), so a nearer place is never reached. A place once taken is kept
    // while it is free and the player stays near: taken anew from each cell it walked to, two places could each be the
    // nearest from the other's side, and it went to and fro between them.
    private (int X, int Y) ChaseGoal(int i, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        double d = Distance(at, player), reach = MonsterReach(i) - 1;
        if (s.Place is { } kept && Distance(kept.Player, player) <= SpreadCells)
        {
            var place = (player.X + kept.X, player.Y + kept.Y);
            if (PlaceFree(i, place, now)) return place;
        }
        s.Place = null;
        if (d <= 0 || d > reach + SpreadCells || _monsters[i].Kit is { } kit && kit.Moves.Any(m => m.EndsIt)) return player;   // a volatile goes straight at him
        double ax = (at.X - player.X) / d, ay = (at.Y - player.Y) / d;
        foreach (int degrees in (int[])[0, 30, -30, 60, -60, 90, -90, 120, -120, 150, -150, 180])
        {
            double r = degrees * Math.PI / 180, cx = ax * Math.Cos(r) - ay * Math.Sin(r), cy = ax * Math.Sin(r) + ay * Math.Cos(r);
            var stop = ((int)Math.Round(player.X + cx * reach), (int)Math.Round(player.Y + cy * reach));
            if (!PlaceFree(i, stop, now)) continue;
            if (degrees == 0) return player;
            s.Place = (stop.Item1 - player.X, stop.Item2 - player.Y, player);
            return stop;
        }
        return player;
    }

    // Whether the i-th monster could stand on the cell: ground, no other monster on its way there, and none standing there.
    private bool PlaceFree(int i, (int X, int Y) cell, double now)
    {
        if (_walkable is { } walkable && !walkable(cell.X, cell.Y)) return false;
        int size = MonsterBody(i).Size;
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (j == i || _monsterLife[j] <= 0 || !_monsterStates[j].Aggro) continue;
            double apart = size + MonsterBody(j).Size;
            if (Distance(cell, _monsterStates[j].Walk.To) < apart || Distance(cell, MonsterCell(j, now)) < apart) return false;
        }
        return true;
    }

    /// <summary>Within this many cells beyond its reach a monster picks a free place round the player (ChaseGoal).</summary>
    public const double SpreadCells = 8;

    // Resurrect at Checkpoint, as PoE1's server: the death screen hidden, back to full life beside the checkpoint
    // or waypoint reached last (RespawnCell), else where the player entered the area (life from 0 runs the client's
    // revive, then the teleport), and the monsters calm down and heal, the killed ones back in their places (Tips row 2:
    // "Dying in an area will send you back to your most recent checkpoint, respawning all enemies"; ClientStrings 7312).
    // The same for a living player, from the Escape menu ("Area progress will be reset", row 7573): its actions end.
    // After a death the area is loaded again (ReloadsAfterDeath).
    private IReadOnlyList<byte[]> Resurrect(double now) =>
        ReloadsAfterDeath && _playerLife <= 0 && LeavingTo is null && _area is not null && PortalInstance != 0 && MapRun is null
            ? ReloadAtCheckpoint(now) : ResurrectInPlace(now);

    /// <summary>Resurrect at Checkpoint after a death loads the area again: a change area (0x2f1) to the same area and seed, and the
    /// player arrives by the current checkpoint. Recorded on the official server, 28 Dec, 1.0.1 (one death; no hidden death screen, life
    /// or teleport came before it). A map keeps the respawn in place: none was recorded. <c>Game_POE2_DEATH_RELOADS=0</c>: in place, as
    /// until then.</summary>
    public static bool ReloadsAfterDeath { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DEATH_RELOADS") != "0";

    // What the respawn in place does to the area (the enemies back, the fights at their start) is what the next entry into this
    // instance finds; its messages are for a client that stays.
    private IReadOnlyList<byte[]> ReloadAtCheckpoint(double now)
    {
        ResurrectInPlace(now);
        if (Poe2InstanceFlags.Enabled) foreach (var _ in ClearQuestFlags([.. Poe2InstanceFlags.LostByDeath])) { }   // the next entry sends them
        (LeavingBy, LeavingTo, LeavingAtWaypoint, LeavingByPortal) = (null, _area!.Hash, false, new PortalTravel(PortalInstance, RespawnCell()));
        return [InstanceProtocolPoe2.ChangeArea(_area.Hash)];
    }

    private IReadOnlyList<byte[]> ResurrectInPlace(double now)
    {
        bool died = _playerLife <= 0;
        _minionsLeftBehind = !died;   // a death unsummons them (MinionTick)
        if (!died) EndPlayerActions(now);
        _playerLife = LifeKept();
        (_playerEnergyShield, _shieldOwed) = (_maximumEnergyShield, 0);
        var (rx, ry) = RespawnCell();
        PlaceFar(rx, ry, now);
        var sent = new List<byte[]>();
        if (died) sent.Add(InstanceCombatPoe2.DeathScreen(InstanceCombatPoe2.HideDeathScreen));
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        if (_maximumEnergyShield > 0) sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
        sent.AddRange(FillWard());
        sent.AddRange(FillDivinity());
        sent.Add(InstanceMovementPoe2.Teleport(PlayerId, rx, ry));
        int manaBefore = _playerMana;
        sent.AddRange(RefillFlasks());
        // Wave 107: the mana refilled above reaches the client too (it was set on the server only).
        if (_playerMana != manaBefore) sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
        sent.AddRange(ClearPlayerAilments(now));
        LiftPlayerStun(now);

        _monsterShots.Clear();
        // Peace as on entering an area: the pack that killed the player is still round the checkpoint.
        if (WaitForClient) (_clientReadyAt, _firstAct) = (now + 1, false);
        // The bosses' fights start again (back to their spawn, the bar hidden: InstanceSessionPoe2.Bosses.cs).
        sent.AddRange(ResetBosses(now));
        sent.AddRange(ClearQuestFlags(ExitsOff));
        sent.AddRange(PutBackSummons(now));
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_bosses.TryGetValue(i, out var beaten) && beaten.Dead) continue;   // a won fight's earlier forms stay as they are
            var s = _monsterStates[i];
            (s.Aggro, s.Hit, s.FreeAt, s.Throw, s.Target, s.SwingTarget, s.Grudge, s.Clock, s.MovesIn, s.Curse) = (false, null, now, false, null, null, null, null, null, null);
            if (s.Walk.Stop(now) is { } stop) sent.Add(SendWalk(MonsterId(i), s.Walk, stop, now));
            s.NextDecision = now + ArrivalRest + Stagger(i);
            if (Respawns(i)) { sent.AddRange(RespawnMonster(i, now)); continue; }
            sent.AddRange(PutBackLiving(i, now));
            int full = (int)_monsters[i].Object.Life;
            if (_monsterLife[i] > 0) sent.AddRange(FillShield(i));
            if (_monsterLife[i] <= 0 || _monsterLife[i] == full) continue;
            _monsterLife[i] = full;
            sent.Add(InstanceCombatPoe2.LifeUpdate(MonsterId(i), full));
        }
        return sent;
    }

    /// <summary>Whether the i-th monster was killed: life 0, and not kept back (a boss's add) or waiting hidden.</summary>
    public bool MonsterDead(int i) { lock (_lock) return _monsterLife[i] <= 0 && !_dormant[i] && !WaitingToEmerge(i); }

    /// <summary>Whether the i-th monster stays gone when the player comes back to the instance: killed, or a boss that is beaten
    /// though it did not die itself (one that gave way to its next form, one that cannot die).</summary>
    public bool MonsterBeaten(int i) { lock (_lock) return MonsterDead(i) || _bosses.TryGetValue(i, out var b) && b.Dead; }

    // The monsters killed on an earlier visit (Poe2Monster.Killed) that this session has put in the world.
    private readonly HashSet<int> _respawned = [];

    // A killed monster that comes back: not a boss (its kill flag, reward and quest stand), a boss's add or a unique one,
    // and not one that only waits hidden.
    private bool Respawns(int i) => MonsterDead(i) && !_monsters[i].Dormant && !_monsters[i].Object.Dead && !_bosses.ContainsKey(i)
        && _monsters[i].Object.Rarity != MonsterRarity.Unique;

    // The i-th monster as the area was entered: its corpse removed (0x2fa), its object created again (0x2f7) at its place
    // with full life, everything the server kept about the dead one forgotten.
    private IEnumerable<byte[]> RespawnMonster(int i, double now)
    {
        if (!_monsters[i].Killed || !_respawned.Add(i)) yield return InstanceProtocolPoe2.RemoveObject(MonsterId(i));
        ForgetMonster(i);
        ObjectiveRespawned(i);
        _usedCorpses.Remove(i);
        _contagiousCorpses.Remove(i);
        if (_monsters[i].RevivalBand is not null) _noRewards.Remove(i);
        _monsterLife[i] = (int)_monsters[i].Object.Life;
        _monsterStates[i].Walk.Place((_monsters[i].Object.GridX, _monsters[i].Object.GridY), now);
        if (i < _emerge.Length) AwaitEmerge(i);
        if (!InItsSpawner(i)) foreach (var m in MonsterCreated(i)) yield return m;
    }

    // The children the monsters' own summons woke (InstanceSessionPoe2.MonsterSkills.cs).
    private readonly HashSet<int> _summoned = [];

    // Those children, living or dead, removed (0x2fa) and kept back again: a summoner raises from them afresh, as when the
    // area was entered. A boss's adds are its reset's (PutBackWoken).
    private IEnumerable<byte[]> PutBackSummons(double now)
    {
        foreach (int k in _summoned) yield return KeepBack(k, now);
        _summoned.Clear();
    }

    /// <summary>A monster that the i-th boss woke, living or dead, is removed and kept back for his next call; nothing when it already is.</summary>
    internal IEnumerable<byte[]> KeepBackWoken(int i, int k, double now)
    {
        if (_dormant[k] || !_bosses.TryGetValue(i, out var b) || !b.Woken.Remove(k)) return [];
        return [KeepBack(k, now)];
    }

    // A monster that was woken, living or dead, removed and dormant again.
    private byte[] KeepBack(int k, double now)
    {
        ForgetMonster(k);
        _dormant[k] = true;
        _monsterLife[k] = 0;
        _usedCorpses.Add(k);
        _monsterStates[k].Walk.Stop(now);
        return InstanceProtocolPoe2.RemoveObject(MonsterId(k));
    }

    // Everything the server kept about the i-th monster's last life.
    private void ForgetMonster(int i)
    {
        uint id = MonsterId(i);
        ForgetBuffs(id);
        ForgetFightEffects(i);
        _inPresence.Remove(i);
        _leftPresenceAt.Remove(i);
        _shieldLost.Remove(i);
        _ignitedFor.Remove(i);
        _shieldTook.Remove(i);
        _easyTargets.Remove(i);
        ForgetRegeneration(i);
        _monsterEvasion.Remove(i);
        _kitStates.Remove(i);
        _hidden.Remove(i);
        _running.Remove(i);
        _lastHitSkill.Remove(i);
        if (i < _emerge.Length) (_emerge[i], _aggroStepped[i]) = (EmergePhase.None, false);
    }

    // What the fight put on the i-th monster for a time: its damage over time, curses, ailments, stun and freeze build-up and
    // the other debuffs. Nothing is sent (EndFightEffects does).
    private void ForgetFightEffects(int i)
    {
        // Nor does the clip it is in move it on from where it was (InstanceSessionPoe2.ClipMoves.cs).
        (_monsterStates[i].ClipMove, _monsterStates[i].ClipMovedFrom) = (null, null);
        ForgetFightHealing(i);
        _spellDots.RemoveAll(d => d.Monster == i);
        _decay.Remove(i);        // told by the damage over time's next tick (ShowDecay)
        _debuffs.Remove(i);
        _spellAilments.Remove(i);
        _freezeBars.Remove(i);
        _electrocuteBars.Remove(i);
        _electrocutedUntil.Remove(i);
        _thresholdModifiers.Remove(i);
        _trackedHits.Remove(i);
        foreach (var e in _exposed.Keys.Where(e => e.Monster == i).ToList()) _exposed.Remove(e);
        ForgetPin(i);
        ForgetBlood(i);
        _armourBroken.Remove(i);
        _armourOverbroken.Remove(i);
        _armourFullyBrokenUntil.Remove(i);
        foreach (var until in new[] { _intimidated, _debilitated, _maimedUntil, _hinderedUntil, _timeStopped }) until.Remove(i);
        _withered.Remove(i);
        _criticalWeakness.Remove(i);
        _impales.Remove(i);
        _openWounds.Remove(i);
        _riven.Remove(i);
        _brokenStance.Remove(i);
        _blighted.Remove(i);
        _agonies.Remove(i);
        _wasting.Remove(i);
        _jolts.Remove(i);
        _joltsShown.Remove(i);
        _stormfire.Remove(i);
        _heavyStunShown.Remove(MonsterId(i));
        _primedForViper.Remove(i);
        if (i < _monsterPoise.Length) _monsterPoise[i] = new();
    }

    // The same on a living monster whose fight starts again, and the client told: its timed buffs, the broken armour's, the
    // heavy stun and the electrocution end.
    private IEnumerable<byte[]> EndFightEffects(int i)
    {
        uint id = MonsterId(i);
        foreach (int row in _buffs.Where(b => b.Key.Object == id && double.IsFinite(b.Value.Ends)).Select(b => b.Key.Row).ToList())
            foreach (var m in RemoveBuffNow(id, row)) yield return m;
        foreach (var m in RemoveBuff(id, ArmourBreakBuff)) yield return m;
        if (_heavyStunShown.ContainsKey(id)) yield return InstanceCombatPoe2.StatsUpdate(id, [(StunPoe2.IsHeavyStunnedKey, 0)]);
        if (_electrocutedUntil.ContainsKey(i)) yield return InstanceCombatPoe2.StatsUpdate(id, [(IsElectrocutedKey, 0)]);
        if (_primedForViper.Contains(i)) yield return InstanceCombatPoe2.StatsUpdate(id, [(PrimedForVipersBiteKey, 0)]);
        ForgetFightEffects(i);
    }

    // Resurrect at Checkpoint: "Area progress will be reset" (ClientStrings 7573). A living monster goes back to the place
    // the area gave it, not healed where its chase ended, beside the player's way; what the fight put on it for a time
    // ends. A boss has its own reset (ResetBosses), one kept back or waiting to emerge has not left its place.
    private IEnumerable<byte[]> PutBackLiving(int i, double now)
    {
        foreach (var m in ForgetAgony(i)) yield return m;
        if (_monsterLife[i] <= 0 || _dormant[i] || _bosses.ContainsKey(i) || WaitingToEmerge(i)) yield break;
        bool untold = _monsterStates[i].ClipMovedFrom is not null;   // a clip moved it, and its place was still to be sent
        foreach (var m in EndFightEffects(i)) yield return m;
        var o = CurrentObject(i);
        var place = (X: o.GridX, Y: o.GridY);
        if (MonsterCell(i, now) == place && !untold) yield break;
        _monsterStates[i].Walk.Place(place, now);
        yield return InstanceMovementPoe2.Teleport(MonsterId(i), place.X, place.Y);
    }

    // What a strike of a combo deals: its stat set's share of the attack's hit (SweptSwing.Shares).
    private static World.Poe2Monsters.Attack ShareOf(World.Poe2Monsters.Attack attack, double share)
    {
        if (share == 1) return attack;
        var (min, max) = ShareOf((attack.MinimumDamage, attack.MaximumDamage), share);
        return attack with { MinimumDamage = min, MaximumDamage = max };
    }

    private static (int Min, int Max) ShareOf((int Min, int Max) damage, double share) => share == 1 ? damage
        : (Math.Max(1, (int)Math.Round(damage.Min * share)), Math.Max(1, (int)Math.Round(damage.Max * share)));

    // The swing lands if the player is still in reach (and, for a swept one, in its arc: FollowSweep): the damage roll off the player's life (S→C 0x1cf on the player).
    private IEnumerable<byte[]> MonsterHit(int i, World.Poe2Monsters.Attack attack, (int X, int Y) player, double now, double strikeAt)
    {
        var from = StrikesFrom(i, player, strikeAt);
        if (_playerLife <= 0) return [];
        double reach = MonsterReach(i) + DodgeSlack;
        bool inside = Distance(from, player) <= reach;
        var sent = !inside ? [] : MeleeHitOnPlayer(i, from, player, DamagePlayer(Weakened(i, attack, now) with { Sequence = _monsterStates[i].SwingSequence }, now, i, strikeAt: strikeAt),
            queued: _monsterStates[i].HitQueued, strikeAt: strikeAt);
        if (MonsterTrace is not null)
        {
            _monsterStates[i].BlowTold = _monsterStates[i].SwingSequence;
            TraceBlow(i, attack.Effect, _monsterStates[i].SwingSequence, new("melee", "reach", from, reach), now, inside);
        }
        return inside ? sent.Concat(StrikeBack(i, now)) : [];
    }

    /// <summary>Whether a monster's melee hit on the player also sends the action hit (S→C 0x1cd from the monster), which
    /// plays the hit's sound and flinch on the player, as the monsters' shots do (env Game_POE2_MONSTER_HIT_EVENT=0 turns
    /// it off). Without it only the life update (0x1cf) told the client.</summary>
    public static bool MonsterHitEvent { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HIT_EVENT") != "0";

    // The action hit before the damage, when the hit landed (not evaded or blocked: DamagePlayer then sends nothing).
    // Queued (MonsterHitSync), the client holds it for the swing's own contact frame, and the damage's messages wait for
    // the server's strike (`strikeAt`, DeferredDamage).
    internal IEnumerable<byte[]> MeleeHitOnPlayer(int i, (int X, int Y) from, (int X, int Y) player, IEnumerable<byte[]> damage,
        bool queued = false, double? strikeAt = null)
    {
        var sent = DamageCarryingStun(damage);
        if (MonsterHitEvent && (sent.Count > 0 || _playerHitStun != StunPoe2.Outcome.None))   // a blocked hit deals nothing but its stun
        {
            // The hit carries the stun the damage put on the player (InstanceSessionPoe2.Stun.cs) and the swing's own
            // action sequence (real monster sequences, Game_POE2_ACTION_SEQUENCES).
            var sequence = MeleeHitSequence(i);
            bool held = queued && sequence is not null;
            var hit = CarryPlayerStun(InstanceSkillsPoe2.ActionHit(MonsterId(i), PlayerId, InstanceSkillsPoe2.MeleeHitFlags,
                InstanceSkillsPoe2.HitAngle(player.X - from.X, player.Y - from.Y), sequence: sequence,
                applyNow: !held)).ToList();
            if (held && DeferredDamage && strikeAt is double strike)
            {
                var later = sent;
                Schedule(strike - DeferredDamageLeadSeconds, _ => RefreshPlayerPools(later));
                return hit;
            }
            sent.InsertRange(0, hit);
        }
        return sent;
    }

    /// <summary>
    /// Whether the damage of a queued monster hit (the player's life and energy shield updates, the ailments, the death
    /// screen) waits for the strike instead of going with the hit two frames before it (env
    /// Game_POE2_MONSTER_HIT_DAMAGE_AT_STRIKE=0: with the hit, as before). The life update cannot ride in the hit: the
    /// 0x1cd carries no amount (reader 0x1419a3de0: flags, kind, sequence, index, part, miss, target, build-ups), and the
    /// 0x1cf handler (0x141d9c120 → 0x141d965e0) sets the pool when it is read, whatever hits are queued. So the life
    /// update sent with a queued hit dropped the life two frames before the strike. It now goes
    /// <see cref="DeferredDamageLeadSeconds"/> before the server's strike. A swing the client first walked into range
    /// still strikes later than that: the server cannot see the walk (PORTING-POE2.md, "Monster hits on the client's
    /// contact frame").
    /// </summary>
    public static bool DeferredDamage { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HIT_DAMAGE_AT_STRIKE") != "0";

    /// <summary>How long before the server's strike a queued hit's damage goes (seconds): one server frame. The client's
    /// clip runs ahead of the server's count from the 0x1c8 by up to a client frame (it already advances in the frame that
    /// reads the 0x1c8, and an event fires in the frame whose advance crosses it: live 2026-12-01 contact events 0–28 ms
    /// before their clip time), so the server frame before the strike's is read in the client's strike frame.
    /// scripts/re/poe2/monster_hit_sync_check.py on logs/combat-client-20261201b.log, swings started at once: the life read
    /// 0–18 ms after the client's contact or sweep (n 6; hit-timing-session3 −3 to −2 ms, n 2), where the strike's own
    /// frame was 31–51 ms after it and the hit's, two frames ahead, 15–35 ms before.</summary>
    public const double DeferredDamageLeadSeconds = FrameMs / 1000.0;

    // The deferred damage messages with the player's life and energy shield updates taken at the time they go out (a
    // later hit may have changed them since the damage was decided).
    internal IEnumerable<byte[]> RefreshPlayerPools(List<byte[]> messages)
    {
        var life = InstanceCombatPoe2.LifeUpdate(PlayerId, 0);
        var shield = InstanceCombatPoe2.LifeUpdate(PlayerId, 0, InstanceCombatPoe2.EnergyShieldPool);
        var ward = InstanceCombatPoe2.LifeUpdate(PlayerId, 0, InstanceCombatPoe2.WardPool);
        foreach (var m in messages)
            yield return SamePoolUpdate(m, ward) ? WardUpdate() : SamePoolUpdate(m, life) ? InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)
                : SamePoolUpdate(m, shield) ? InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)
                : m;
    }

    // Whether `m` is a 0x1cf of the same object and pool as `template` (the bytes before the value: id, object, header,
    // flags and pool, reason).
    private static bool SamePoolUpdate(byte[] m, byte[] template) =>
        m.Length >= LifeUpdateHeader && template.Length >= LifeUpdateHeader && m.AsSpan(0, LifeUpdateHeader).SequenceEqual(template.AsSpan(0, LifeUpdateHeader));

    // InstanceCombatPoe2.LifeUpdate's bytes before the compact value: u16 id, u32 object, u32, u8, u16, u8 flags | pool, u8 reason.
    private const int LifeUpdateHeader = 2 + 4 + 4 + 1 + 2 + 1 + 1;

    /// <summary>A ranged monster out of its range walks until the player is this share of its range away.</summary>
    public const double ShotApproach = 0.8;

    /// <summary>Cells a monster's shot flies past its range before it is dropped (it does not stop at the aimed cell).</summary>
    public const double ShotOvershootCells = 10;

    /// <summary>The 0x1cd flags of a monster's projectile hit: a hit that dealt damage, from the main hand (PoE1's Sand
    /// Spitter hits were 0x4201 on the official servers, ranged-monster-actions-port.md).</summary>
    public const ushort MonsterShotHitFlags = InstanceSkillsPoe2.MeleeHitFlags;

    /// <summary>Whether a monster's throw names the player as its target object (0x1c8 flag 0x80). Off by default: the
    /// throw goes at the player's cell when it starts, the line the server checks, so a player who walks off it is
    /// missed. Env Game_POE2_RANGED_TARGET=1 turns it on, to compare live in case the client then aims the shot at the
    /// player's place at its release instead.</summary>
    public static bool RangedTargetsPlayer { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RANGED_TARGET") == "1";

    // A monster's projectile on its way: it left (X, Y) at Release along (Ux, Uy) and is checked up to Flown cells.
    // Sequence: the 0x1c8 sequence of the action that fired it, which its hit names (MonsterProjectileHit).
    private sealed class MonsterShot
    {
        public required int Monster;
        public required World.Poe2Monsters.Attack Attack;
        public required double X, Y, Ux, Uy, Length;
        public double Release, Flown;
        public ushort Sequence = NoActionSequence;
        public CombatMeasurementPoe2.Link? Trace;
        // The client's flight (Poe2MonsterVolley): the cells it steps into, each at Release + its time, the next to test,
        // its row's CollisionRadius and its detached clone (2 + its place in the volley). Null: the earlier line.
        public World.Poe2MonsterVolley.Flight? Flight;
        public int NextCell, CollisionRadius;
        public bool Left;   // who stood where it was made has been asked
        public double Nearest = double.PositiveInfinity;   // lab only: the nearest it came to the player
        // Its volley's hit list: the volley hits the player once.
        public VolleyHitsPoe2 Hits = new();
        // What it leaves on the player in place of a hit (MonsterMove.Dot: a Soulrend), or null.
        public World.MonsterDot? Dot;
    }

    /// <summary>The flights the last monster volley released (tests, logs).</summary>
    internal IReadOnlyList<World.Poe2MonsterVolley.Flight> LastMonsterVolley { get; private set; } = [];

    /// <summary>Every monster volley as it leaves, with its action's sequence (tests): a clip may have several contacts at one moment, each a
    /// release, of which <see cref="LastMonsterVolley"/> shows only the last after a tick.</summary>
    internal Action<ushort, IReadOnlyList<World.Poe2MonsterVolley.Flight>>? MonsterVolleyReleased { get; set; }

    private void VolleyReleased(ushort sequence, IReadOnlyList<World.Poe2MonsterVolley.Flight> flights)
    {
        LastMonsterVolley = flights;
        MonsterVolleyReleased?.Invoke(sequence, flights);
    }

    // A contact event's place on the i-th monster: the client scales it by the actor's scale (an event that names no bone).
    private (float X, float Y)? ActorScaled(int i, (float X, float Y)? contactAt) =>
        contactAt is { } at && _monsters[i].Variety is { ModelSizeMultiplier: > 0 and var percent } ? (at.X * percent / 100f, at.Y * percent / 100f) : contactAt;

    /// <summary>
    /// A monster's volley at its release (the contact of its action, <paramref name="release"/>): each projectile of the
    /// client's volley (<see cref="World.Poe2MonsterVolley.Fly"/>) becomes a shot that steps its cells and strikes the
    /// player if it touches the player's cell when it gets there. For a clip with several <paramref name="contacts"/>, the
    /// volley of the one before which the action <paramref name="fired"/> that many. How many it released, or null when
    /// the projectile has no volley (a boss script's own shot) or the flight is off: the caller flies the earlier line.
    /// </summary>
    private int? LaunchVolley(int i, World.Poe2Monsters.Attack attack, (int X, int Y) from, (int X, int Y) aim, double release,
        ushort sequence, CombatMeasurementPoe2.Link? trace = null, World.MonsterDot? dot = null,
        int contacts = 1, int fired = 0, (float X, float Y)? contactAt = null)
    {
        if (!World.Poe2MonsterVolley.Enabled || attack.Projectile?.Volley is not { } plain) return null;
        var volley = VolleyOf(i, plain);
        if (volley.NeedsContact && contactAt is null)
            World.Poe2AnimationClips.NoteGap($"monster {_monsters[i].VarietyId} {attack.Projectile.Id} contact position",
                "no contact position for this clip: the projectiles start 30 units ahead of the monster's cell (Poe2MonsterVolley)");
        var flights = volley.Fly(from, aim, contacts, fired, ActorScaled(i, contactAt), ShotOpen());
        VolleyReleased(sequence, flights);
        var together = new VolleyHitsPoe2();
        foreach (var f in flights)
            _monsterShots.Add(new MonsterShot
            {
                Monster = i, Attack = attack, X = from.X, Y = from.Y, Ux = 0, Uy = 0, Length = 0, Release = release,
                Sequence = sequence, Trace = trace, Flight = f, CollisionRadius = volley.CollisionRadius, Dot = dot, Hits = together.For(volley.CanShotgun),
            });
        return flights.Count;
    }

    // A client-flown shot since the last tick: each cell it has reached by now, in order, unless a wall (ShotOpen)
    // stops it before it enters; a cell whose touch test holds against the player's
    // cell at that moment strikes the player (Poe2Projectiles.Touches with the player's body). Done at a hit, a wall or
    // its last cell; `hitAt` the moment it struck.
    private (bool Done, double? HitAt) StepShot(MonsterShot shot, double now)
    {
        var f = shot.Flight!;
        // The player in the cell it is made in is struck as it leaves (Poe2Projectiles.StartTouches).
        if (!shot.Left)
        {
            if (shot.Release > now) return (false, null);
            shot.Left = true;
            if (Poe2Projectiles.StartTouches(f.Start, Walk.Cell(shot.Release), World.Poe2MonsterVolley.PlayerSize)
                && shot.Hits.Struck.Add(VolleyHitsPoe2.Player)) return (true, shot.Release);
        }
        var open = ShotOpen(shot.CollisionRadius);
        for (; shot.NextCell < f.Cells.Count; shot.NextCell++)
        {
            double t = shot.Release + f.Times[shot.NextCell];
            if (t > now) return (false, null);
            var cell = f.Cells[shot.NextCell];
            if (open?.Invoke(cell.X, cell.Y) == false) return (true, null);
            if (MonsterTrace is not null) shot.Nearest = Math.Min(shot.Nearest, Distance(cell, Walk.Cell(t)));
            if (Poe2Projectiles.Touches(cell, shot.CollisionRadius, Walk.Cell(t), World.Poe2MonsterVolley.PlayerSize)
                && shot.Hits.Struck.Add(VolleyHitsPoe2.Player)) return (true, t);
        }
        return (true, null);
    }

    /// <summary>
    /// The action hit (0x1cd) of a monster's projectile on the player: bound to the projectile's owner on the client, the
    /// first detached clone (<see cref="InstanceSkillsPoe2.FirstDetachedClone"/>) of the action that fired it, by that
    /// action's 0x1c8 sequence (kind 0x31). The client's projectile action (ProjectileAction OnContact 0x141b190f0, reached
    /// through the contact event 0x141a48fd0 → vtable +0x7b8) clones itself at the release and detaches the clone, which
    /// owns the client-drawn projectile (Metadata/Projectiles/Projectile.ot: BaseEvents no_serialise, never sent by a
    /// server); a hit naming it plays with that action (its stats, hit events, the projectile's impact), one without a
    /// sequence with no action at all. GGG's server did the same for a monster's projectile: PoE1 live 2026-10-30, every
    /// Sand Spitter mortar hit was kind 3 with skill index 2 and the sequence of the spit that fired it
    /// (Agents/docs/dev/ranged-monster-actions-port.md). Without a sequence of its own (0xffff, Game_POE2_ACTION_SEQUENCES=0)
    /// or with <see cref="ProjectileHitAction"/> off, the plain kind 0x01 hit as before.
    /// </summary>
    /// <remarks>A volley's k-th projectile is the k-th clone (<paramref name="clone"/> = 2 + k, 0x141b2ba50 from the cast's
    /// counter 0x14142b780), so its hit names that clone.</remarks>
    private byte[] MonsterProjectileHit(int monster, ushort sequence, byte angle, byte clone = InstanceSkillsPoe2.FirstDetachedClone) =>
        ProjectileHitAction && sequence != NoActionSequence
            ? HitPlacesPoe2.Placed(InstanceSkillsPoe2.ActionHit(MonsterId(monster), PlayerId, MonsterShotHitFlags, angle, sequence, clone), sequence, MonsterId(monster), clone)
            : InstanceSkillsPoe2.ActionHit(MonsterId(monster), PlayerId, MonsterShotHitFlags, angle, sequence: null);

    private readonly List<MonsterShot> _monsterShots = [];
    internal IReadOnlyList<(string Projectile, World.Poe2MonsterVolley.Flight? Flight)> MonsterShotsFlying => [.. _monsterShots.Select(s => (s.Attack.Projectile!.Id, s.Flight))];

    /// <summary>The BuffDefinitions implementation of the Soulrend debuffs (rows soulrend, soulrend_cold,
    /// soulrend_physical: one stat each, base_&lt;type&gt;_damage_taken_per_minute).</summary>
    public const string SoulrendDebuff = "SoulrendDebuff";

    // A Soulrend projectile on the player: no hit (its stat set has no hit damage), its damage over time for its
    // duration, shown by the SoulrendDebuff row of its damage type (the Undertaker's cold: soulrend_cold). No table we
    // read links the skill to that row (the real server applies it); it is the one row of that implementation with the
    // type's stat. Ours: a second projectile's does not stack, it replaces a weaker one and refreshes the time (the
    // stacking rule is the real server's and not in the client). It is taken as the other damage over time on the
    // player is (PlayerAilmentTick: not mitigated).
    private IEnumerable<byte[]> ShotDotOnPlayer(World.MonsterDot dot, double now)
    {
        string kind = "soulrend_" + dot.Type;
        string buff = Buffs.FindByStat(SoulrendDebuff, $"base_{dot.Type}_damage_taken_per_minute")?.Id ?? kind;
        return AddPlayerDot(kind, dot.PerSecond, dot.Seconds, stacks: false, buff, now);
    }

    // The throw's release: the shot leaves the monster's cell towards the cell it was aimed at, as far as the range and a
    // little more.
    private void Throw(int i, World.Poe2Monsters.Attack ranged, double release)
    {
        var s = _monsterStates[i];
        // The projectile's own damage in place of the hand's hit.
        if (ranged.Projectile?.Damage is { } own) ranged = ranged with { MinimumDamage = own.Min, MaximumDamage = own.Max };
        var trace = measure?.Emit("release", release, MonsterId(i), PlayerId, new { s.AimAt, ranged.EffectsPerLevelRow });
        // The client's flight (Poe2MonsterVolley), from the cell the throw started at towards the cell it aimed at.
        var from = ActionCell(i, s.SwingFrom, s.SwingSequence, release);
        var aim = StillAhead(s.SwingFrom, s.ThrowAim?.Cell ?? s.AimAt, from);
        if (LaunchVolley(i, ranged, from, aim, release, s.SwingSequence, trace,
                contacts: Math.Max(1, s.ThrowContacts.Count), fired: s.ThrowFired,
                contactAt: s.ThrowContact < s.ThrowContactsAt.Count ? s.ThrowContactsAt[s.ThrowContact] : null) is int fired)
        {
            s.ThrowFired += fired;
            return;
        }
        double dx = aim.X - from.X, dy = aim.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) (dx, dy, length) = (0, 1, 1);
        _monsterShots.Add(new MonsterShot
        {
            Monster = i, Attack = ranged, X = from.X, Y = from.Y, Ux = dx / length, Uy = dy / length,
            Length = ranged.Reach + ShotOvershootCells, Release = release, Sequence = s.SwingSequence,
            Trace = trace,
        });
    }

    // The shots' flight since the last tick: each strikes the player when its path passes within its width of the
    // player's cell, stops at a wall (an unwalkable cell), and is dropped past its length. A hit is the action hit from
    // the monster (0x1cd, applied at once: the throw's action may be over) and the damage.
    private IEnumerable<byte[]> MonsterShotsTick((int X, int Y) player, double now)
    {
        if (_playerLife <= 0) { _monsterShots.Clear(); yield break; }
        for (int k = 0; k < _monsterShots.Count; k++)
        {
            var shot = _monsterShots[k];
            if (shot.Flight is { } flight)
            {
                // The client's flight: the damage when (and only if) the projectile reaches the player.
                var (finished, hitAt) = StepShot(shot, now);
                if (!finished) continue;
                _monsterShots.RemoveAt(k--);
                if (shot.Attack.Projectile!.DealsNothing) continue;
                if (hitAt is not double at)
                {
                    bool taken = shot.Hits.Struck.Contains(VolleyHitsPoe2.Player);
                    TraceShot(shot, flight.Start, double.IsFinite(shot.Nearest) ? shot.Nearest : Distance(flight.Start, player), now, taken, taken ? "volley" : null);
                    continue;
                }
                using var flown = measure?.Enter(shot.Trace);
                if (shot.Dot is { } left)
                {
                    foreach (var m in ShotDotOnPlayer(left, at)) yield return m;
                    TraceShot(shot, flight.Start, shot.CollisionRadius, now, inside: true, "dot");
                    continue;
                }
                var p = Walk.Cell(at);
                byte facing = InstanceSkillsPoe2.HitAngle(p.X - flight.Start.X, p.Y - flight.Start.Y);
                var hit = HitOnPlayer(MonsterProjectileHit(shot.Monster, shot.Sequence, facing, flight.CloneIndex),
                    DamagePlayer(Weakened(shot.Monster, Flown(shot.Monster, shot.Attack, Distance(p, flight.Start)), now) with { Sequence = shot.Sequence }, now, shot.Monster));
                TraceShot(shot, flight.Start, shot.CollisionRadius, now, inside: true);
                foreach (var m in hit.Concat(RetaliateToAnyHit(shot.Monster, now))) yield return m;
                if (_playerLife <= 0) { _monsterShots.Clear(); yield break; }
                continue;
            }
            var projectile = shot.Attack.Projectile!;
            double reach = Math.Min(shot.Length, (now - shot.Release) * projectile.CellsPerSecond);
            bool done = reach >= shot.Length, struck = false;
            for (double along = shot.Flown; along <= reach; along = along >= reach ? double.PositiveInfinity : Math.Min(reach, along + FlightStep))
            {
                double bx = shot.X + shot.Ux * along, by = shot.Y + shot.Uy * along;
                if (along >= 1 && ShotOpen()?.Invoke((int)Math.Round(bx), (int)Math.Round(by)) == false) { done = true; break; }
                if ((player.X - bx) * (player.X - bx) + (player.Y - by) * (player.Y - by) <= projectile.Width * projectile.Width)
                {
                    (done, struck) = (true, true);
                    break;
                }
            }
            shot.Flown = reach;
            if (!done) continue;
            _monsterShots.RemoveAt(k--);
            if (!struck && !projectile.DealsNothing) TraceShot(shot, (shot.X, shot.Y), projectile.Width, now, inside: false);
            if (!struck || projectile.DealsNothing) continue;
            using var shotSource = measure?.Enter(shot.Trace);
            if (shot.Dot is { } debuff)
            {
                foreach (var m in ShotDotOnPlayer(debuff, now)) yield return m;
                TraceShot(shot, (shot.X, shot.Y), projectile.Width, now, inside: true, "dot");
                continue;
            }
            byte angle = InstanceSkillsPoe2.HitAngle((int)Math.Round(player.X - shot.X), (int)Math.Round(player.Y - shot.Y));
            var blow = HitOnPlayer(MonsterProjectileHit(shot.Monster, shot.Sequence, angle),
                DamagePlayer(Weakened(shot.Monster, shot.Attack, now) with { Sequence = shot.Sequence }, now, shot.Monster));
            TraceShot(shot, (shot.X, shot.Y), projectile.Width, now, inside: true);
            foreach (var m in blow.Concat(RetaliateToAnyHit(shot.Monster, now))) yield return m;
            if (_playerLife <= 0) { _monsterShots.Clear(); yield break; }
        }
    }

    // Whether a shot from `from` reaches `to` without crossing a cell closed to projectiles (true without a map).
    internal bool ShotLineClear((int X, int Y) from, (int X, int Y) to)
    {
        if (ShotOpen() is not { } open) return true;
        double d = Distance(from, to);
        for (double along = 1; along < d; along += FlightStep)
            if (!open((int)Math.Round(from.X + (to.X - from.X) * along / d), (int)Math.Round(from.Y + (to.Y - from.Y) * along / d)))
                return false;
        return true;
    }

    // A monster's hit on the player: the damage roll off the energy shield, then life (S→C 0x1cf on the player), and the
    // death screen at 0. With the i-th monster as the attacker (`monster`), the hit has its types and ailments
    // (InstanceSessionPoe2.PlayerAilments.cs, Game_POE2_PLAYER_AILMENTS). `avoidable` false: a kit's area or death blast,
    // which this server lets neither evasion nor block stop.
    internal IEnumerable<byte[]> DamagePlayer(World.Poe2Monsters.Attack attack, double now, int monster = -1, bool avoidable = true,
        double? strikeAt = null)
    {
        LastDefence = DefenceOutcome.None;
        if (InScene(now) || CannotBeDamaged) yield break;   // a scene, a Divine Shrine: no roll, no stun, no ailment
        if (_pacified.ContainsKey(monster) || OutOfStolenReach(monster, now)) yield break;
        if (TrialRoutesOn && TrialChallengesOn && (SekhemasChoosing || SekhemasImmune(now))) yield break;
        if (RollAvoids(attack, monster, avoidable, Math.Max(now, strikeAt ?? now))) { LastDefence = DefenceOutcome.Rolled; yield break; }
        if (attack.ColdDot is { } cold)
        {
            // A projectile contact applies one non-stacking drain. There is no
            // physical impact, stun, chill, reflection or fictitious client buff.
            double rate = CombatRules ? DotTaken(Poe2DamageType.Cold, cold.PerSecond, now) : cold.PerSecond;
            foreach (var packet in AddPlayerDot("soulrend", rate, cold.Seconds, false, null, now)) yield return packet;
            yield break;
        }
        int rolled = _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1);
        // The Lesser Harm, "Damage of Enemies Hitting you is Unlucky": rolled twice, the worse for the enemy counts.
        bool unlucky = Keystone("damage_taken_from_hits_is_unlucky") || PlayerOnLowLife && S(PassiveStatBag(), "enemy_extra_damage_rolls_when_on_low_life") < 0
            || Roll(S(PassiveStatBag(), "enemy_extra_damage_rolls_chance_%")) || UnluckyEnemy(monster);
        if (unlucky) rolled = Math.Min(rolled, _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1));
        // A hit that is unlucky as a whole is not so a second time by its lightning or physical part.
        RollUnluckyLightning(attack, unlucky ? 0 : rolled, now);
        (_hitDeflected, _physicalLuck) = (false, unlucky ? 1 : PhysicalLuck(attack, rolled));
        // Wave 104 (Game_POE2_COMBAT_RULES): an evaded or blocked hit deals nothing.
        uint? actor = monster < 0 ? null : MonsterId(monster);
        using var hit = measure?.Enter(measure.Emit("hit", now, actor, PlayerId, new { rolled, minimum = attack.MinimumDamage,
            maximum = attack.MaximumDamage, attack.EffectsPerLevelRow }, attack.SkillId));
        if (avoidable && MissesLeap(attack, now)) { LastDefence = DefenceOutcome.Evaded; yield break; }
        if (avoidable && TakesBait(monster, attack, now))   // InstanceSessionPoe2.Duplicity.cs
        {
            LastDefence = DefenceOutcome.Blocked;
            foreach (var m in SpringBait(monster, attack, rolled, now)) yield return m;
            yield break;
        }
        bool active = avoidable && ActivelyBlocks(monster, attack, now), parried = active && Parrying;
        bool refuted = avoidable && !active && Refutes(monster, now);
        // A blast keeps its source for the mitigation but does not roll melee avoidance.
        LastDefence = active || refuted ? DefenceOutcome.Blocked : CombatRules && avoidable && !attack.AreaImpact ? AvoidHit(monster, now, attack.Projectile is not null, SpellOfMonster(monster, attack), attack.Sequence) : DefenceOutcome.Hit;
        if (refuted && _refutation is { } refutes) foreach (var m in ParryMonster(monster, now, refutes.SkillId, refutes.Parried)) yield return m;
        if (parried) StrikeBackFromParry(monster, near: attack.Projectile is null, now);
        if (parried && Poe2PassiveStats.Has(PassiveStatBag(), "companions_gain_onslaught_when_you_parry"))
            foreach (var c in _minions.Where(m => m.Companion).ToList()) foreach (var m in GiveOnslaught(c, OnslaughtSeconds, now)) yield return m;
        measure?.Emit("defence_outcome", now, actor, PlayerId, new { outcome = LastDefence.ToString() });
        if (LastDefence != DefenceOutcome.Evaded && monster >= 0) DeadlyResolve(monster, now);
        if (LastDefence != DefenceOutcome.Evaded && monster >= 0) foreach (var m in RecoverMissingLife()) yield return m;
        if (LastDefence != DefenceOutcome.Evaded) foreach (var m in ForeseenHit(now)) yield return m;
        if (LastDefence != DefenceOutcome.Evaded)
            rolled = MonsterCritical(monster, attack, rolled, now);
        if (_plates > 0 && monster >= 0 && LastDefence != DefenceOutcome.Evaded) Schedule(now, t => PlateBacklash(monster, t));
        // Warbringer's Turtle Charm: "You take {0}% of damage from Blocked Hits" (Poe2PassiveStats.Block).
        int blockedTaken = LastDefence == DefenceOutcome.Blocked ? BlockedTakenPercent(now) : 0;
        bool light = !active || parried, bubble = active && InBubble;
        int pools = PlayerPools;
        // KeywordPopups row 72: "You will still take any Stun from the Blocked hit": the one it had put on the player
        // unblocked.
        int stopped = LastDefence == DefenceOutcome.Blocked ? PlayerHitTaken(monster, attack, rolled, now) : 0;
        if (LastDefence == DefenceOutcome.Blocked) foreach (var m in Blocked(monster, stopped, now)) yield return m;
        if (active) foreach (var m in AfterActiveBlock(now)) yield return m;
        _lastHitBy = monster;
        if (LastDefence == DefenceOutcome.Blocked && blockedTaken <= 0)
        {
            NotePush(monster, attack, Math.Max(now, strikeAt ?? now));
            if (!(active && !bubble && EvadesBuildup(monster, now)))
                foreach (var m in StunPlayer(monster, stopped, attack, now, light)) yield return m;
            yield break;
        }
        if (LastDefence == DefenceOutcome.Evaded) yield break;
        _lastBlow = now;   // InstanceSessionPoe2.Stun.cs
        NotePush(monster, attack, Math.Max(now, strikeAt ?? now));   // InstanceSessionPoe2.PlayerPushes.cs
        // Pain Attunement on 1.0: a hit by an enemy "while on Low Life", so the life it finds, not the life it leaves.
        if (monster >= 0 && _playerLife > 0 && Poe2PassiveStats.PainAttunes(PassiveStatBag(), PlayerOnLowLife))
            foreach (var m in ApplyBuff(PlayerId, Poe2PassiveStats.PainAttunementBuff, Poe2PassiveStats.PainAttunementSeconds, now)) yield return m;
        if (blockedTaken > 0) rolled = (int)Math.Round(rolled * blockedTaken / 100.0, MidpointRounding.AwayFromZero);
        // The energy shield takes the hit first, the rest goes to life (mana first with Mind Over Matter).
        int damage = BulwarkTakes(DeflectHit(monster, PlayerHitTaken(monster, attack, rolled, now), now), now);
        foreach (var m in CompanionTakes(ref damage, now)) yield return m;
        foreach (var m in WearShadowcloak(now)) yield return m;
        foreach (var m in HitBreaksStealth(damage, now)) yield return m;
        NoteRecoup(damage, now);
        AffinitiesAfterHit(damage, now);
        RecoupPrevented(now);
        foreach (var m in Deflected(damage, now)) yield return m;
        foreach (var m in DanceHit(damage, now)) yield return m;
        ScarredFaithRecoups(monster, damage, now);
        WeaknessRecoups(monster, damage, now);
        PhasedForm(monster, damage, now);
        if (damage > 0) HoldRage(now);
        if (monster >= 0) _hitSpeedShare = AilmentRandom.Next(101);   // "Gain 0% to {0}% increased Movement Speed at random when Hit"
        if (monster >= 0) foreach (var m in RageFor("gain_x_rage_when_hit", now)) yield return m;
        if (monster >= 0 && FlaskDuring("local_flask_gain_x_rage_when_hit_during_effect") is > 0 and var flaskRage) foreach (var m in GainRage(flaskRage, now)) yield return m;
        if (monster >= 0 && LastMonsterCritical) foreach (var m in RageFor("gain_x_rage_when_taken_crit", now)) yield return m;
        if (monster >= 0) foreach (var m in ReflectMelee(monster, attack, now)) yield return m;
        if (monster >= 0) foreach (var m in HitByMonster(monster, now)) yield return m;
        foreach (var m in LoseOnHit(now)) yield return m;
        if (monster >= 0) foreach (var m in SpendRegrowth(now)) yield return m;
        measure?.Emit("mitigation", now, actor, PlayerId, new { damage,
            raw = _playerHitRaw.Select(p => new { type = p.Type.ToString(), p.Amount }).ToArray(),
            mitigated = _playerHitParts.Select(p => new { type = p.Type.ToString(), p.Amount }).ToArray() });
        if (measure?.Detail(actor, PlayerId, measure.Current?.Skill) == true && CombatRules)
            measure.Emit("defences", now, actor, PlayerId, new { armour = PlayerArmour(now), evasion = PlayerEvasion(now),
                block = PlayerBlockChance(now), resistances = Enum.GetValues<Poe2DamageType>().ToDictionary(t => t.ToString(), t => PlayerResistanceLocked(t, now)),
                player_buffs = BuffsOn(PlayerId), stats = new Dictionary<string, int>(CombatStatsLocked(now)) });
        StoreInComposure(damage, now);
        var hurt = new Hurt { Damage = damage };
        foreach (var m in BubbleTakes(hurt, monster, now)) yield return m;
        foreach (var m in TotemTakes(hurt, now)) yield return m;
        foreach (var m in ShadeTakes(hurt, now)) yield return m;
        // The Shades this hit makes stand after it.
        foreach (var m in IntoTheShadows(now)) yield return m;
        foreach (var m in Scapegoat(now)) yield return m;
        damage = hurt.Damage;
        if (TrialRoutesOn && TrialChallengesOn)
        {
            damage = ChaosIncomingDamage(monster, damage);
            if (TrialExpeditionsOn && _sekhemas is not null)
                damage = SekhemasDamageToPlayer(monster, damage, now);
            if (damage == 0) yield break;
        }
        if (!TrialBypassesAbsorption) SorceryWardTakes(ref damage, now);
        if (SorceryWardImpact(monster, now) is { } impact) yield return impact;
        int guarded = TrialBypassesAbsorption ? 0 : GuardTakes(ref damage, now);
        if (guarded > 0)
        {
            measure?.Emit("pool", now, null, PlayerId, new { pool = "guard", cause = "damage", before = _guard + guarded, after = _guard });
            if (_guard == 0) foreach (var m in HideBuff(PlayerId, GuardBuff, now)) yield return m;
        }
        // Embrace the Night's Nightguard is reserved for what the shield and life would lose, so not for mana's share.
        // What the Nightguard saves is no loss, so it does not put the recharge off.
        _hitPastShield = HitPastShield();
        var (shield, toLife) = ShieldTakes(damage, Math.Min(damage, HitPart(Poe2DamageType.Chaos)));
        _hitPastShield = 0;
        shield -= ReserveNightguard(shield, now);
        PutOffRecharge(shield, toLife, now);
        if (shield > 0)
        {
            _playerEnergyShield -= shield;
            measure?.Emit("pool", now, null, PlayerId, new { pool = "es", cause = "damage", before = _playerEnergyShield + shield, after = _playerEnergyShield, maximum = _maximumEnergyShield });
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            foreach (var m in ShieldDepleted(now)) yield return m;
            if (monster >= 0) foreach (var m in GrowBark(shield, now)) yield return m;
            if (monster >= 0) GainBarrierEnergy(shield, monster, now);
        }
        foreach (var m in TakeFromManaFirst(ref toLife, now, ElementalShareOfHit(), hit: true)) yield return m;
        if (LifeHeld) toLife = 0;
        toLife -= ReserveNightguard(toLife, now);
        toLife -= SpreadLifeLoss(toLife, now);
        bool reachedLife = toLife != 0;
        if (reachedLife)
        {
            foreach (var m in WardTakes(ref toLife, now)) yield return m;
            toLife = Undying(AvoidDeath(toLife + PlayerBloodLoss(toLife)), now);
        }
        // Retaliation must not complete a failed trial, but a hit absorbed by mana,
        // Nightguard or another defence is not a lethal hit.
        if (TrialRoutesOn && TrialChallengesOn && damage > 0)
        {
            foreach (var m in ChaosTrialHit(monster, now, toLife)) yield return m;
            foreach (var m in ResolveSekhemasDamage(damage, toLife, now, monster: monster)) yield return m;
        }
        if (!reachedLife)
        {
            if (shield > 0 && _sekhemas is not null)
                foreach (var m in AfterSekhemasHit(monster, damage, now)) yield return m;
            if (bubble) foreach (var m in BubbleLosesWard(pools - PlayerPools, now)) yield return m;
            // A shield that took it all keeps no stun off: "Any Hit has a chance to cause a Light Stun" (KeywordPopups rows 57, 58), and the
            // client's cannot_be_stunned (0x142778880) asks for the shield only with a stat of its own
            // (occultist_immune_to_stun_while_has_energy_shield). GUESSED: at the whole chance (Path of Building halves it).
            foreach (var m in StunPlayer(monster, Math.Max(damage, stopped), attack, now, light)) yield return m;
            foreach (var m in AilmentsFrom(monster, now)) yield return m;
            yield break;
        }
        int before = _playerLife;
        _playerLife = Math.Max(0, _playerLife - toLife);
        LostLife(before - _playerLife);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "life", cause = "damage", before, after = _playerLife, maximum = _maximumLife });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (_playerLife > 0) foreach (var m in OnLifeLostToHit(before - _playerLife, now)) yield return m;
        if (_playerLife > 0)
        {
            if (_sekhemas is not null)
                foreach (var m in AfterSekhemasHit(monster, damage, now)) yield return m;
            // A big hit stuns the player (InstanceSessionPoe2.Stun.cs, Game_POE2_STUN), its types inflict their ailments.
            if (bubble) foreach (var m in BubbleLosesWard(pools - PlayerPools, now)) yield return m;
            foreach (var m in StunPlayer(monster, Math.Max(damage, stopped), attack, now, light)) yield return m;
            foreach (var m in AilmentsFrom(monster, now)) yield return m;
            yield break;
        }
        _attack = null;
        yield return InstanceCombatPoe2.DeathScreen();
    }
}
