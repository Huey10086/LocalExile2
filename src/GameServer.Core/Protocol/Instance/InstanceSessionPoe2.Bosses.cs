using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The boss framework (PORTING-POE2.md, wave 75; <c>bosses/B0-framework.md</c>): every monster of the area that is a boss of
/// <see cref="BossTable"/> (data/poe2/bosses.json) fights by its <see cref="BossScriptPoe2"/> (the registry's, else
/// <see cref="BossScriptPoe2.FromData"/>) instead of the generic swing: the start (its trigger, intro action and the big
/// life bar, BossBase.ot's <c>boss_life_bar</c> shared state), its phases by life, a weighted pick of its moves with
/// cooldowns and ranges, the moves' hits after their telegraph time, its adds (pre-placed dormant monsters woken), the
/// arena's reset, and its death (the kill quest flags, <c>dead</c>, the boss drop). The Gateway gives a session the table
/// only with <c>Game_POE2_BOSSES=1</c>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- The registry ------------------------------------------------------------------------------------------------

    /// <summary>The boss scripts, built once from each agent's partial method (B1 Act 1, B2 Acts 2â€“3, B3 Act 4,
    /// the interludes, the trials and the endgame).</summary>
    public static BossRegistryPoe2 BossScripts { get; private set; } = BuildBossScripts();

    /// <summary>Builds the scripts again after a switch they are built with has changed (<see cref="BossPartsPoe2.Enabled"/>,
    /// <c>Game_POE2_LASER_SPOTS</c>). A boss that stands already keeps its script.</summary>
    public static void RebuildBossScripts() => BossScripts = BuildBossScripts();

    static BossRegistryPoe2 BuildBossScripts()
    {
        var registry = new BossRegistryPoe2();
        RegisterAct1Bosses(registry);
        RegisterAct2And3Bosses(registry);
        RegisterLateBosses(registry);
        return registry;
    }

    static partial void RegisterAct1Bosses(BossRegistryPoe2 registry);       // B1
    static partial void RegisterAct2And3Bosses(BossRegistryPoe2 registry);   // B2
    static partial void RegisterLateBosses(BossRegistryPoe2 registry);       // B3

    // Per-session scripts that win over the registry's (tests, live experiments).
    private readonly Dictionary<string, BossScriptPoe2> _bossOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gives this session a script for a variety, in place of the registry's (tests, live experiments). Set
    /// before the player enters the world.</summary>
    public void OverrideBoss(string varietyId, BossScriptPoe2 script) { lock (_lock) { _bossOverrides[varietyId] = script; _playableScripts.Remove(varietyId); } }

    /// <summary>The bosses the session knows (data/poe2/bosses.json); <see cref="Poe2Bosses.Empty"/>: no boss framework,
    /// every monster fights generically.</summary>
    public Poe2Bosses BossTable { get; init; } = Poe2Bosses.Empty;

    /// <summary>Called (under the session's lock) when a boss dies, with its placement (<see cref="Poe2Monster.Placement"/>),
    /// or its variety Id when it has none (the Gateway remembers the kill for the instance).</summary>
    public Action<string>? OnBossKilled { get; init; }

    /// <summary>The script a variety fights with: the session's override, the registry's, else its data's; null when it
    /// is no boss of <see cref="BossTable"/>.</summary>
    /// Without the moves the client has no animation for (<see cref="Poe2ActionStart"/>).
    public BossScriptPoe2? ScriptFor(string varietyId)
    {
        if (_playableScripts.TryGetValue(varietyId, out var known) && known.Clips == AnimationClips) return known.Script;
        if (WholeScriptFor(varietyId) is not { } whole) return null;
        if (BossBodyMovesPoe2.Enabled && !BossBodyMovesPoe2.ShieldChargeStarts && BossTable.Find(varietyId) is { } data)
        {
            bool Charge(BossMovePoe2 m) => m.BodyMove && data.Skills.FirstOrDefault(k => k.Id == (m.Effect ?? m.Name)) is { } skill
                && BossBodyMovesPoe2.KindOf(skill.Active) == BossBodyMoveKind.ShieldCharge;
            if (whole.Phases.Any(p => p.Moves.Any(Charge)))
                whole = whole with { Phases = [.. whole.Phases.Select(p => p with { Moves = [.. p.Moves.Where(m => !Charge(m))] })] };
        }
        var (script, dropped) = Poe2ActionStart.Of(AnimationClips, BossTable.Find(varietyId), whole);
        Poe2ActionStart.Note(varietyId, dropped.Select(d => $"{d.Effect} ({d.Phase}: {d.Why})"));
        _playableScripts[varietyId] = (AnimationClips, script);
        return script;
    }

    private readonly Dictionary<string, (Poe2AnimationClips Clips, BossScriptPoe2 Script)> _playableScripts = new(StringComparer.OrdinalIgnoreCase);

    private BossScriptPoe2? WholeScriptFor(string varietyId) =>
        _bossOverrides.TryGetValue(varietyId, out var own) ? own
        : BossScripts.Find(varietyId) ?? (BossTable.Find(varietyId) is { } b ? BossScriptPoe2.FromData(b) : null);

    // ---- State -------------------------------------------------------------------------------------------------------

    private sealed partial class BossState
    {
        public required BossScriptPoe2 Script;
        public required Poe2Bosses.Boss? Data;
        public required (int X, int Y) Spawn;
        public MonsterObjectPoe2 Object = null!;
        public double? ActsUntil;       // when the action he plays is over
        // The object as the client created it (its start states): a reset sets every shared state back to it.
        public MonsterObjectPoe2 Initial = null!;
        public bool Fighting, Dead;
        public int Phase;
        public int? PendingPhase;
        // Until when the change he is in (or his entrance) plays, and how often a change cut an action of his short.
        public double ChangingUntil = double.NegativeInfinity;
        public int Cuts;
        public double UntargetableUntil = double.NegativeInfinity, OutSince = double.NaN;
        // (By the move itself, not field by field as records are: a tenth of the time, measured 27 Dec 2026.)
        public readonly Dictionary<BossMovePoe2, double> Ready = new(ReferenceEqualityComparer.Instance);
        public BossMoveCastPoe2? Current;
        // The move a chained move asked for next (BossMovePoe2.FollowUp), picked before any other.
        public BossMovePoe2? Queued;
        // The move the fight begins with, until it is used (BossScriptPoe2.Opens).
        public BossMovePoe2? Opening;
        public int OpeningsDone;
        // When the player came near enough for a fight that waits a while (BossIntroPoe2.WaitSeconds).
        public double NoticedAt = double.NaN;
        // A boss that keeps its heading: the way it faces (a unit vector; null until its first walk shows it), where it stood when it
        // last chose, and the way a turn left it, which a short walk gives the client's object too.
        public (double X, double Y)? Heading, Turned;
        // Where the entrance of a boss with a path ends (EntranceEnd).
        public (int X, int Y)? EntersAt;

        // When he was last heavy stunned: it ends the action that runs, and no contact of that comes any more.
        public double HeavyStunAt = double.NegativeInfinity;
        public (int X, int Y) HeadsFrom;
        // The move it has picked and walks into the client's distance for (BossGround), and since when.
        public (BossMovePoe2 Move, double Since)? Approach;
        public BossMovePoe2? OnOrder;       // the attack his client walks to and begins by itself (BossOrders.cs)
        // Something has moved it since the client's object was last brought to the server's cell (SettleBoss), and when that was.
        public bool MayDiffer;
        public double SettledAt = double.NegativeInfinity;
        // Where its walk has it and since when: a walk that goes nowhere on the server may go on on the client.
        public ((int X, int Y) Cell, double Since) Stands;
        // The player was found outside his field: not searched again before; and his fight goes on with the field open (she hit him from outside).
        public double OutsideUntil = double.NegativeInfinity;
        // Bumped by a reset: a hit or a script step scheduled in an earlier attempt finds it changed and does nothing.
        public int Attempt;
        // Its bar was taken away because the player is far off (BarByDistance).
        public bool BarAway;
        // The monsters this fight woke (summons, a hand-over): a reset puts them back (dormant, removed), killed ones too.
        public readonly List<int> Woken = [];
        // The fight left the stance the variety is created in (its intro stance change was sent).
        public bool LeftCreationStance;
        // A move of the fight has put it into another stance than the phase's (Balbala's hiding): a reset leaves that too.
        public bool OtherStance;
        // It has risen from the waiting state it is created hidden in (BossRise).
        public bool Risen;
        // One that cannot die took the hit that would have killed it (BossScriptPoe2.CannotDie).
        public bool Beaten;
        // The kneel that waits for a ballista's bolt (InstanceSessionPoe2.BallistaKneel.cs).
        public BallistaKneel? Kneel;
        // It turned into its next form and its object is gone (LeaveFight): kept back until a reset puts it back.
        public bool Away;
        // Until when the line of his that runs on the client may last, and its priority (InstanceSessionPoe2.BossVoices.cs).
        public double SpeaksUntil = double.NegativeInfinity, HeldSince = double.NaN;
        public readonly HashSet<BossMovePoe2> HeldBack = [];
        public int SpeaksPriority;
        // An attack was started whose pause is not drawn yet; the random part of the last pause, and until when he rests.
        public bool Rested;
        // How far she is from where the move asked about starts (BossRange).
        public double HerCells;
        // What a script keeps about this attempt (BossContextPoe2.Keeps).
        public (int Attempt, object? Value) Kept;
        public double Rest, RestsUntil = double.NegativeInfinity;
        // Where he is in his phase's Order, and which phase and attempt that was.
        public (int Phase, int Attempt, int At) Ordered;
    }

    private readonly Dictionary<int, BossState> _bosses = [];
    internal bool[] _dormant = [];

    /// <summary>Whether the i-th monster is a boss the framework runs.</summary>
    public bool IsBoss(int i) { lock (_lock) return _bosses.ContainsKey(i); }

    /// <summary>The i-th boss's phase (0-based), or -1.</summary>
    public int BossPhase(int i) { lock (_lock) return _bosses.TryGetValue(i, out var b) ? b.Phase : -1; }

    /// <summary>Whether the i-th boss's fight has started.</summary>
    public bool BossFighting(int i) { lock (_lock) return _bosses.TryGetValue(i, out var b) && b.Fighting; }

    /// <summary>A shared state of the i-th boss as the server has it, or null.</summary>
    public int? BossStateValue(int i, string state) { lock (_lock) return _bosses.TryGetValue(i, out var b) ? b.Object.State(state) : null; }

    /// <summary>Whether the i-th monster is kept back (a boss's add or second stage not woken yet).</summary>
    public bool IsDormant(int i) { lock (_lock) return _dormant[i]; }

    // The dormant monsters count as dead everywhere (no target, no AI) and as used corpses (nothing raises them), and
    // the bosses get their state; from the constructor, after InitMonsters.
    private void InitBosses()
    {
        _dormant = [.. _monsters.Select(m => m.Dormant)];
        _ambushers = [.. Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k] is { ComesAt: not null, Dormant: true, Killed: false })];
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_dormant[i] || _monsters[i].Killed) { _monsterLife[i] = 0; _usedCorpses.Add(i); }
        }
    }

    // On entering the world (BossTable and the overrides are set by then): each boss's state, its start states.
    private void ArriveBosses()
    {
        _bosses.Clear();
        _addObjects.Clear();
        if (BossTable.Count == 0 && _bossOverrides.Count == 0) return;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (ScriptFor(_monsters[i].VarietyId) is not { } script) continue;
            _bosses[i] = NewBossState(i, script);
        }
        FindArenaDoors();
        ArriveCrowbell();
    }

    // The i-th monster's boss state before any fight: its object with the script's start states.
    private BossState NewBossState(int i, BossScriptPoe2 script, int attempt = 0)
    {
        var o = _monsters[i].Object;
        foreach (var (state, value) in script.FixedStates.Concat(script.Intro?.StartStates ?? [])) o = o.WithState(state, value);
        return new BossState
        {
            Script = script, Data = BossTable.Find(_monsters[i].VarietyId), Spawn = (o.GridX, o.GridY), Object = o, Initial = o, Attempt = attempt,
            Dead = _monsters[i].Killed,
        };
    }

    // The creation blob of the i-th monster: a boss's with its current states.
    internal MonsterObjectPoe2 CurrentObject(int i) =>
        _bosses.TryGetValue(i, out var b) ? b.Object : _addObjects.TryGetValue(i, out var add) ? add : _monsters[i].Object;

    // ---- The fight ---------------------------------------------------------------------------------------------------

    /// <summary>The cells round a boss within which the player starts its fight when the script says none (and the
    /// variety has no MaxAgroRange).</summary>
    public const double BossTriggerCells = 50;

    // A boss's decision (from MonsterTick, at its decision time, when not frozen or dead): start the fight, reset it, or
    // pick a move; else chase.
    private IEnumerable<byte[]> BossDecide(int i, BossState b, Poe2Monsters.Variety variety, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        var at = MonsterCell(i, now);
        double d = Distance(at, player);
        if (CrowbellDecides(i, at, player)) yield break;
        if (!b.Fighting)
        {
            double trigger = b.Script.Intro?.TriggerCells is > 0 and var t ? t : variety.MaxAgroRange > 0 ? variety.MaxAgroRange : BossTriggerCells;
            if (!s.Aggro && CrowbellOf(i) is null && d > trigger && double.IsNaN(b.NoticedAt)) yield break;
            if (!s.Aggro && OutsideArena(i, b, player, now)) yield break;
            if (b.Script.Intro is { WaitSeconds: > 0 and var before } && !s.Aggro)
            {
                if (double.IsNaN(b.NoticedAt))
                {
                    b.NoticedAt = now;
                    if (b.Script.Intro.Medallion is { } medallion) foreach (var m in SetObjectState(ObjectOf(medallion), "activated", 1)) yield return m;
                }
                if (now < b.NoticedAt + before) { s.NextDecision = Math.Min(s.NextDecision, b.NoticedAt + before); yield break; }
            }
            foreach (var m in StartFight(i, b, at, player, now)) yield return m;
            yield break;
        }
        // The arena: a player out of it for long resets the fight. Behind a raised field he is in it, however far he stands.
        if (b.Script.Arena is { } arena)
        {
            if (Distance(b.Spawn, player) > arena.RadiusCells && !HeldInArena(i, player))
            {
                if (double.IsNaN(b.OutSince)) b.OutSince = now;
                else if (now - b.OutSince >= arena.ResetAfterSeconds)
                {
                    var (k, first) = FirstForm(i, b);
                    foreach (var m in ResetBoss(k, first, now)) yield return m;
                    yield break;
                }
            }
            else b.OutSince = double.NaN;
        }
        else if (CrowbellOf(i) is null) foreach (var m in BarByDistance(i, b, d, now)) yield return m;
        if (b.Script.KeepsHeading) (b.Heading, b.HeadsFrom) = (WalksTo(s) ?? b.Heading, at);
        if (now < s.FreeAt)
        {
            if (b.PendingPhase is null || !MayCut(i, b, now)) yield break;
            if (s.Walk.Stop(now) is { } halt) yield return SendWalk(MonsterId(i), s.Walk, halt, now);
            foreach (var m in EnterPhases(i, b, at, player, now)) yield return m;
            yield break;
        }
        if (BossesPause || b.Script.Rest is not null) Rests(b, s.FreeAt);
        if (!s.Walk.Walking || at != b.Stands.Cell) b.Stands = (at, now);
        if (!s.Walk.Walking && b.MayDiffer && !s.Walk.ByOrder && !(BossStraightOn && b.Approach is not null) || now - b.Stands.Since > StuckSeconds)
            if (SettleBoss(i, b, now) is { Count: > 0 } settled) { foreach (var m in settled) yield return m; yield break; }
        b.PendingPhase ??= PartnerPhase(b);
        if (b.PendingPhase is not null)
        {
            foreach (var m in EnterPhases(i, b, at, player, now)) yield return m;
            // (Nothing of the phase keeps him busy: his next action follows at once.)
            if (PhaseTakesNoTurn && b.PendingPhase is null && s.FreeAt <= now) s.NextDecision = now;
            yield break;
        }
        if (b.Script.KeepsHeading && (b.Turned is not null || b.Heading is null))
        {
            foreach (var m in LineUp(i, b, b.Turned, at, player, now)) yield return m;
            yield break;
        }
        if (b.Approach is { } walked && (now - walked.Since > BossStepSeconds || b.Phase >= b.Script.Phases.Count || !b.Script.Phases[b.Phase].Moves.Contains(walked.Move)))
        {
            b.Approach = null;
            b.Ready[walked.Move] = Math.Max(b.Ready.GetValueOrDefault(walked.Move), now + StepPauseSeconds);
        }
        bool rests = (BossesPause || b.Script.Rest is not null) && now < b.RestsUntil;
        if (rests) s.NextDecision = Math.Min(s.NextDecision, b.RestsUntil);
        // (Only on his way, and not a chained move: that one is in no choice again.)
        if (b.Script.Repicks && BossesRepick && s.Walk.Walking && b.Approach is { Move.Weight: > 0 } chosen && now - chosen.Since >= RepickSeconds) b.Approach = null;
        if (b.Approach is { } waits && StopsHisLine(i, b, waits.Move, now)) b.Approach = null;
        // On his way by an order: the attack begins, or he is told again, with a newly chosen one.
        if (s.Walk.HoldsOrder && b.OnOrder is { } held)
        {
            b.Approach = null;
            if (BossOrderBegins(i, b, held, at, player))
            {
                foreach (var m in StartMove(i, b, held, at, player, now)) yield return m;
                yield break;
            }
        }
        // One on his path walks to no move: what he may begin from here, facing along it, else on along the path.
        var path = PathOf(b);
        var move = rests ? null : b.Approach?.Move ?? PickMove(i, b, at, player, now, here: path is not null);
        if (path is not null && move is not null && OffPath(b, path, at) is { } along)
        {
            // He keeps to it: chosen anew he may find nothing, walk on to the path's middle, and be where he was (beside it with her body in his way he did so for a minute).
            b.Approach ??= (move, now);
            foreach (var m in LineUp(i, b, along, at, player, now)) yield return m;
            yield break;
        }
        if (path is null && move is not null && BossOrders(i, b, move) && !BossOrderBegins(i, b, move, at, player))
        {
            yield return OrderBoss(i, b, move, at, player, now);
            yield break;
        }
        bool starts = path is null && move is not null && BossOrders(i, b, move);
        var place = move is null ? at : BossPlace(i, b, move, at, player);
        bool near = place == at;
        if (move is not null && !starts && (!near || !BossLineClear(i, b, move, at, player)))
        {
            // The client starts it from nearer (or farther) only, or on a clear line, and would walk the boss there after the action's message.
            if ((near ? StepToLine(i, at, player, cell => BossLineClear(i, b, move, cell, player)) : StepInto(i, at, player, StartsWithin(i, b, move, at, place, player), now)) is { } leg)
            {
                b.Approach ??= (move, now);
                if (b.Script.Repicks && BossesRepick) s.NextDecision = Math.Min(s.NextDecision, now + RepickSeconds);
                s.Walk.Speed = variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
                if (TooShortALeg(s, leg, now)) leg = at;
                if (s.Walk.Go(leg, now, MonsterCorrectionSeconds, onlyWithAWay: true) is { } step) { b.MayDiffer = true; yield return SendWalk(MonsterId(i), s.Walk, step, now); }
                yield break;
            }
            b.Ready[move] = Math.Max(b.Ready.GetValueOrDefault(move), now + StepPauseSeconds);       // no way there: something else first
            (b.Approach, move) = (null, PickMove(i, b, at, player, now, here: true));
        }
        else if (move is not null && !starts && b.Approach is not null && !BossShapeReaches(i, b, move, at, player)) (b.Approach, move) = (null, PickMove(i, b, at, player, now, here: true));
        // At the edge of his reach, and she runs on: a little nearer first, and he keeps to the move.
        if (move is not null && !starts && !b.Script.KeepsHeading && SkillOf(b, move)?.Active == "melee" && BossGround(i, b, move) is { } edge && !InReachToo(i, at, player, edge.Far, now))
        {
            b.Approach ??= (move, now);
            move = null;
        }
        // A walk the move would cut off: the two come together first, and he keeps to the move.
        // (Straight on: the action's own cell does that. The client's object is within a cell of it, as the official server's are.)
        if (move is not null && b.MayDiffer && !s.Walk.ByOrder && !(BossStraightOn && (s.Walk.Walking || b.Approach is not null)) && SettleBoss(i, b, now) is { Count: > 0 } together)
        {
            b.Approach ??= (move, now);
            foreach (var m in together) yield return m;
            yield break;
        }
        if (move is not null)
        {
            b.Approach = null;
            foreach (var m in StartMove(i, b, move, at, player, now)) yield return m;
            yield break;
        }
        if (path is not null)
        {
            if (!rests && WalkPath(i, b, path, at, player, variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now), now) is { } on) yield return on;
            yield break;
        }
        if (b.Script.KeepsHeading && d <= MonsterReach(i))
        {
            // In reach but not before it, and no turn is ready: it steps towards the player.
            foreach (var m in LineUp(i, b, null, at, player, now)) yield return m;
            yield break;
        }
        if (d <= MonsterReach(i) && TurnsWhileWaiting(i, b, at, player, now))
        {
            foreach (var m in LineUp(i, b, null, at, player, now)) yield return m;
            yield break;
        }
        // MonsterVarieties MovementSpeed 0 (the King in the Mists): it changes place by its skills only.
        if (b.Script.Immobile || variety.MovementSpeed <= 0) yield break;
        // No move fits: on towards the player (round the walls with the walk map).
        double stopAt = Math.Max(1, MonsterReach(i) - 1);
        if (ChaseLegsJoin && PlayerMoves(now))
        {
            // One that has come near enough waits until she is some way off again; one that walks goes on, nearer than where it would stop
            // for one who stands: with nothing to strike with yet, each step of hers was a walk and a stop of his.
            // (Not a boss on his way to begin a move.)
            if (!s.Walk.Walking && d <= stopAt + RechaseCells && now - s.Walk.Arrive < CaughtUpSeconds && !(BossStraightOn && b.Approach is not null)) yield break;
            stopAt = Math.Clamp(Math.Max(MonsterBody(i).Size + Poe2ClientReach.Player.Size + 2, variety.MinimumAttackDistance), 1, stopAt);
            player = PlayerAhead(player, now);
            d = Distance(at, player);
        }
        (int X, int Y) target;
        if (_walkable is { } walkable) target = ChaseStep(i, walkable, at, player, stopAt);
        else
        {
            double share = d <= 0 ? 0 : Math.Max(0, (d - stopAt) / d);
            target = ((int)Math.Round(at.X + (player.X - at.X) * share), (int)Math.Round(at.Y + (player.Y - at.Y) * share));
        }
        s.Walk.Speed = variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
        target = FreeLeg(i, at, target, now);
        if (TooShortALeg(s, target, now)) target = at;
        if (s.Walk.Go(target, now, MonsterCorrectionSeconds, onlyWithAWay: true) is { } order) { b.MayDiffer = true; yield return SendWalk(MonsterId(i), s.Walk, order, now); }
    }

    private BossContextPoe2 Context(int i) => new(this, i);

    // How far a boss that keeps its heading walks to face another way (ours: enough for the client's object to turn).
    private const double LineUpCells = 4;

    private static (double X, double Y)? Unit(double x, double y) => Math.Sqrt(x * x + y * y) is > 0 and var length ? (x / length, y / length) : null;

    private static (double X, double Y)? WalksTo(MonsterState s) => s.Walk.Walking ? Unit(s.Walk.Direction.X, s.Walk.Direction.Y) : null;

    // A boss that keeps its heading faces another way: a short walk that way (null: towards the player), which turns the client's object as
    // every walk does. No message says a facing alone.
    private IEnumerable<byte[]> LineUp(int i, BossState b, (double X, double Y)? way, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        var to = way ?? Unit(player.X - at.X, player.Y - at.Y) ?? (0, 1);
        (b.Heading, b.Turned) = (to, null);
        double speed = (_monsters[i].Variety?.MovementSpeed ?? 0) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
        if (b.Script.Immobile || speed <= 0) yield break;
        s.FreeAt = Math.Max(s.FreeAt, now + LineUpCells / speed);
        s.Walk.Speed = speed;
        (int X, int Y) target = ((int)Math.Round(at.X + to.X * LineUpCells), (int)Math.Round(at.Y + to.Y * LineUpCells));
        if (s.Walk.Go(target, now, MonsterCorrectionSeconds, onlyWithAWay: true) is { } order) { b.MayDiffer = true; yield return SendWalk(MonsterId(i), s.Walk, order, now); }
    }

    // Whether the client leaves the boss facing as it does for this move (action_do_not_face_target; read from the stat's name).
    private static bool Holds(BossState b, BossMovePoe2 move) => b.Script.KeepsHeading && b.Heading is not null
        && SkillOf(b, move)?.Flags?.Contains("action_do_not_face_target", StringComparer.Ordinal) == true;

    /// <summary>The i-th monster's heading when it is a boss that keeps one (tests).</summary>
    public (double X, double Y)? BossHeading(int i) { lock (_lock) return _bosses.GetValueOrDefault(i)?.Heading; }

    // The cell a boss's part strikes at now: the player's, or as far away along the heading it keeps.
    internal (int X, int Y) BossStrikesAt(int i, double now)
    {
        var (at, player) = (MonsterCell(i, now), Walk.Cell(now));
        return _bosses.TryGetValue(i, out var b) && b is { Script.KeepsHeading: true, Heading: { } way } ? Along(at, way, Distance(at, player)) : player;
    }

    private static (int X, int Y) Along((int X, int Y) from, (double X, double Y) way, double cells) =>
        ((int)Math.Round(from.X + way.X * Math.Max(1, cells)), (int)Math.Round(from.Y + way.Y * Math.Max(1, cells)));

    /// <summary>How far from a boss without an arena of its script the player is, and for how long, before the big life bar goes. Ours,
    /// the numbers of most arenas of Act 1: the game takes the boss itself out of the client's sight, which this server does not.</summary>
    public const double BarCells = 80, BarSeconds = 8;

    // A boss that has no arena fights on when the player leaves; without this his bar stayed on the screen for as long as the player was in the
    // area (seen on 2026-12-27: Jamanra, the Risen King, 1300 cells away). Near again it is back; life and fight stay as they are.
    private IEnumerable<byte[]> BarByDistance(int i, BossState b, double distance, double now)
    {
        if (distance <= BarCells)
        {
            b.OutSince = double.NaN;
            if (!b.BarAway) return [];
            b.BarAway = false;
            return Context(i).SetState("disable_life_bar", 0);
        }
        if (double.IsNaN(b.OutSince)) b.OutSince = now;
        if (b.BarAway || now - b.OutSince < BarSeconds || b.Object.State("boss_life_bar") != 1 || b.Object.State("disable_life_bar") == 1) return [];
        b.BarAway = true;
        return Context(i).SetState("disable_life_bar", 1);
    }

    private IEnumerable<byte[]> StartFight(int i, BossState b, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        b.Fighting = true;
        s.Aggro = true;
        (b.Heading, b.Turned) = (null, null);
        (b.OpeningsDone, b.NoticedAt) = (0, double.NaN);
        b.Opening = BossWebMovesPoe2.Enabled && b.Script.Opens is { } opens && b.Script.Phases is [var first, ..] ? first.Moves.FirstOrDefault(m => m.Effect == opens) : null;
        var ctx = Context(i);
        if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
        // BossBase.ot's introsequence: a boss created in a stance of its own (MonsterVarieties Stance: Beira's "stance2",
        // whose ACT block holds only her pre-emerge Idle) "does change to stance1 when a proximity trigger is
        // triggered": the ChangeToStance1 basic action its .ot declares (HagBoss.ot).
        foreach (var m in BossIntroStanceChange(i, b, now)) yield return m;
        foreach (var m in BossRise(i, b, now)) yield return m;
        // A script's own intro action (Count Geonor's CTS1BossFightStart, whose on_effect_start plays his intro line), only
        // when the boss has that skill (an unknown effect would name its first skill, the melee). BossBase's stance change
        // aims at the boss's own cell, as BossIntroStanceChange's; any other intro at the player.
        if (b.Script.Intro is { Effect: { } intro } start && b.Data?.SkillId(intro) is not null)
        {
            foreach (var m in ctx.Action(intro, intro == IntroStanceEffect ? at : player, now, start.Seconds)) yield return m;
            foreach (var (state, _) in start.StartStates) foreach (var m in ctx.SetState(state, 0)) yield return m;
        }
        // BossBase.ot: boss_life_bar 1 shows the bar (on_state_boss_life_bar_1); a reset hid it with disable_life_bar 1
        // (on_state_disable_life_bar_1), which 0 undoes (on_state_disable_life_bar_0 shows it again).
        if (b.Object.State("disable_life_bar") == 1) foreach (var m in ctx.SetState("disable_life_bar", 0)) yield return m;
        if (b.Script.BarAfterSeconds > 0)
            ctx.Schedule(now + b.Script.BarAfterSeconds, t => MonsterAlive(i) && b.Fighting
                ? [.. b.Script.ShowBar ? ctx.SetState("boss_life_bar", 1) : [], .. ctx.SetState("first_aggro", 1), .. BeginTaper(i, b, t)] : []);
        else
        {
            if (b.Script.ShowBar) foreach (var m in ctx.SetState("boss_life_bar", 1)) yield return m;
            foreach (var m in ctx.SetState("first_aggro", 1)) yield return m;
            foreach (var m in BeginTaper(i, b, now)) yield return m;
        }
        if (b.Object.StateHeight is float z) foreach (var m in ctx.SetState("height", (int)MathF.Round(z))) yield return m;
        foreach (var m in BossSeenFlags(FightKillFlags(i))) yield return m;   // wave 97
        if (LaterBossSeenFlags(i).ToList() is { Count: > 0 } laterSeen) foreach (var m in SetQuestFlags(laterSeen)) yield return m;   // wave 103
        if (b.Script.Arena is { DoorType: > 0 } arena) foreach (var m in ctx.SetState("door_type", arena.DoorType)) yield return m;
        // (Hit from outside, he fights at once; whether the official server lets him is not recorded. The field waits for her.)
        foreach (var m in CloseArenaDoors(i, ctx)) yield return m;
        if (b.Script.OnAggro is { } onAggro) foreach (var m in onAggro(ctx, now)) yield return m;
        if (b.Phase == 0 && b.Script.Phases.Count > 0)
            foreach (var (state, value) in b.Script.Phases[0].States) foreach (var m in ctx.SetState(state, value)) yield return m;
        foreach (var move in b.Script.Phases.SelectMany(p => p.Moves).Where(m => m.FirstAfterSeconds > 0)) b.Ready[move] = now + move.FirstAfterSeconds;
        b.ChangingUntil = s.FreeAt;
        if (b.Script.FirstMoveAfter is { } wait) s.NextDecision = Math.Max(s.FreeAt, now + wait);
        foreach (var m in AlertMinions(i, now)) yield return m;
    }

    // The kill flags of the i-th boss's fight: its own and those of every later form. Only the last form of Count Geonor and of
    // the King in the Mists has one, but the quest has seen them when the first form's fight starts.
    private IEnumerable<string> FightKillFlags(int i)
    {
        var forms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (string? id = _monsters[i].VarietyId; id is not null && forms.Add(id);)
        {
            var script = ScriptFor(id);
            if (BossTable.Find(id)?.KillFlag is { } kill) yield return kill;
            foreach (string flag in script?.KillFlags ?? []) yield return flag;
            id = script?.NextVariety;
        }
    }

    // From how far the client starts a spell (BossGround).
    private const int SpellCells = 120;

    /// <summary>A boss who has walked to where a move starts begins it there and then (env <c>Game_POE2_BOSS_STRAIGHT_ON</c>, on unless "0"), without a
    /// glide to the server's cell first and the wait for his next decision after it. Recorded on the official server (27 Dec 2026, 1.0.1): of 463 actions
    /// after a walk 97 % at once, all 37 of the bosses; ours stood 0.2 to 0.3 s before 17 of the Miller's 20.</summary>
    public static bool BossStraightOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_STRAIGHT_ON") != "0";

    /// <summary>A boss whose script says so (<see cref="BossScriptPoe2.WalksToMoves"/>) chooses his next move from all he may do, also what starts nearer to her only,
    /// and walks there (env <c>Game_POE2_WALKS_TO_MOVES</c>, on unless "0": only what reaches her from where he stands, or his reach). Recorded: the Miller chose his tramples, slaps and backhands from up to 67 cells
    /// and ran to her, the Rust King his swipes, slashes and swords from up to 48. With the reach alone the Miller had only his slam left after each charge.</summary>
    public static bool WalksToMoves { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WALKS_TO_MOVES") != "0";

    // The farthest a move he walked for was chosen from in those recordings (the Miller's slam; of the melees his trample, 67).
    private const double ChosenCells = 82;

    /// <summary>Whether a boss whose script says so (<see cref="BossScriptPoe2.Repicks"/>) chooses anew on his way (env <c>Game_POE2_BOSS_REPICKS</c>, on unless "0").</summary>
    public static bool BossesRepick { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_REPICKS") != "0";

    /// <summary>How long one choice holds while he walks. Recorded on the official server, 28 Dec, 1.0.1: a new order every 6 frames of 33 ms (the
    /// Executioner's whole fight, 98 orders).</summary>
    public const double RepickSeconds = 0.198;

    // How long a boss walks for a move before it leaves it for another (ours).
    private const double BossStepSeconds = 4;

    // From which distances of the aimed cell the client starts a boss's attack at the ground (KitGround's rule: the hand's minimum - 1 to its
    // maximum + what the record adds - 1); a melee, which names the player, from the hand's minimum by the rule of a target that has a size up to
    // its reach (nearer, the client walks him away from her first: Siro and the Precursor Separator, 16 cells); a charge from the table by its row. Null: it starts from anywhere (spells: 120 cells),
    // or moves the boss itself. For a boss that never walks only the attacks at the ground are known: the client begins none from farther off
    // and, as he has no way there, drops it (the King in the Mists' GAVoodooKingVineSlam, 15 at most: refused at 19.8 and 20.2 cells, no swing and
    // no step until his next action; played at 11.2). So he uses it only from where it starts (PickMove).
    private (int Near, int Far)? BossGround(int i, BossState b, BossMovePoe2 move)
    {
        if (!Poe2GeometryAttack.StartDistance || move.BodyMove || move.StartsHere || SkillOf(b, move) is not { } skill
            || NeverWalks(i, b) && (skill.Active is "melee" or "table_charge" or DriveByCharge)) return null;
        if (skill.Active is "table_charge" or DriveByCharge) return ChargeStarts(i, skill);
        if (skill.Active == Shot) return ShotStart ? (0, Poe2ClientReach.Reach(ShotCells + skill.Stat("spell_maximum_action_distance_+%"), MonsterBody(i), Poe2ClientReach.Player)) : null;
        int known = skill.KnownDistance();
        if (skill.Active == "melee")
        {
            int least = LeastFrom(_monsters[i].Variety?.MinimumAttackDistance ?? 0), reach = (int)MonsterReach(i) + known;
            return (Math.Min(least, reach), reach);
        }
        if (!skill.Active.StartsWith("geometry_attack", StringComparison.Ordinal) && !skill.Active.StartsWith("empty_action_attack", StringComparison.Ordinal)
            && skill.Active != "effect_driven_attack") return null;     // (the three classes' slot +0x278 is the same function, 0x141d812f0)
        // (Where the two bodies touch before that, from there: AimOf then aims short, KitFarthest.)
        int near = KitMinimum(i), far = BossHand(i, skill), touch = MonsterBody(i).Size + Poe2ClientReach.Player.Size;
        if (KitWalksOn) far = (int)OrTouching(far, touch);
        return near <= far ? (near, far) : null;
    }

    // MonsterProjectileWeapon's longest distance (1.0.1 client, table 0x143820e68, slot +0x278, 0x141fa5430): 100 cells + its stat, for a row of MonsterProjectileAttack
    // whose fourth column is false (all 181 of the bosses' such skills); a row with it has the hand's. Told from farther off the client holds the action: the Devourer stood
    // idle for 5 of 5 shots at 106 to 115 cells and played all at up to 84 (our client, 29 Dec); officially his farthest was 94.
    private const string Shot = "monster_projectile_weapon";
    private const int ShotCells = 100;

    /// <summary>Whether a boss shoots only from where the client starts the shot (env <c>Game_POE2_SHOT_START</c>, on unless "0").</summary>
    public static bool ShotStart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHOT_START") != "0";

    private bool NeverWalks(int i, BossState b) => b.Script.Immobile || _monsters[i].Variety is not { MovementSpeed: > 0 };

    // From which distances of the player the client starts a charge from the table: those of its row, by the rule of a target that has a size
    // (Poe2ClientReach.InRange). Nearer than that it runs the boss away from her first (Rathbreaker's, row 23, from 60: he turned at 56.3 and
    // 56.6 cells). Null: a file without them.
    // A drive_by_charge's are its class's own: 30 cells (0x1415dde40) to 75 (0x14169fc80; the stat 0x10cb that lengthens it is not in the
    // data of these bosses). Recorded: beside her Rathbreaker was refused at 23.3 cells and began at 26.6 (tour-RathbreakerMA, 10.00 s).
    private (int Near, int Far)? ChargeStarts(int i, Poe2Bosses.Skill skill)
    {
        if (skill.Active == DriveByCharge) return (LeastFrom(30), Poe2ClientReach.Reach(75, MonsterBody(i), Poe2ClientReach.Player));
        if (!AnimationClips.TableCharges.TryGetValue(skill.SkillId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var row)
            || row is not { Near: int least, Far: int most }) return null;
        return (LeastFrom(least), Poe2ClientReach.Reach(most, MonsterBody(i), Poe2ClientReach.Player));
    }

    // The nearest to the player the client starts an action at her with this least distance (Poe2ClientReach.InRange).
    private static int LeastFrom(int minimum) => minimum <= 1 ? 0 : Math.Max(0, minimum - 1 - Poe2ClientReach.Player.TargetingSize);

    // How far from it the client lets the aimed cell of a boss's attack at the ground be.
    private int BossHand(int i, Poe2Bosses.Skill skill) =>
        (_monsters[i].Variety?.MaximumAttackDistance ?? 0) + skill.KnownDistance() - 1;

    private (int X, int Y) BossStartAim(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) aim) =>
        BossGround(i, b, move) is { } from && Distance(at, aim) <= from.Far && SkillOf(b, move) is { Active: not "melee" and not "table_charge" and not DriveByCharge and not Shot } skill ? StartAim(at, aim, BossHand(i, skill)) : aim;

    // Where the boss will stand when a move starts: here, or on the line to the player at the distance the client starts it from. (A move
    // aimed at itself or ahead of it has its aim within that distance: AimOf.)
    private (int X, int Y) BossPlace(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player)
    {
        var place = GroundPlace(i, b, move, at, player);
        // A shown part strikes in its own shape, which may end short of where the client starts the action (the Queen of Filth's slams: she stops 30 cells
        // off and they take her from 13 or 20). He comes as near as it takes, else he would never use it. Ours: the client starts it from farther off.
        if (move.Aim != BossAim.Target || ShownPart(b, move) is null || NeverWalks(i, b) || b.Script.KeepsHeading || BossShapeReaches(i, b, move, place, player)) return place;
        for (int cells = (int)Math.Ceiling(Distance(place, player)) - 1, least = MonsterBody(i).Size + Poe2ClientReach.Player.Size; cells >= least; cells--)
            if (BossToward(player, at, cells) is var nearer && BossShapeReaches(i, b, move, nearer, player)) return nearer;
        return place;
    }

    // The distances a move's own script line has him walk into (BossMovePoe2.WalksWithin).
    private (int Near, int Far)? WalksWithin(int i, BossState b, BossMovePoe2 move) =>
        WalksToMoves && b.Script.WalksToMoves && !NeverWalks(i, b) && move.WalksWithin is { } cells ? (0, (int)cells) : null;

    // The distances he walks into for a move that he starts from `place`.
    private (int Near, int Far) StartsWithin(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) place, (int X, int Y) player) =>
        place == GroundPlace(i, b, move, at, player) && (WalksWithin(i, b, move) ?? BossGround(i, b, move)) is { } from ? from : (0, Math.Max(1, (int)Distance(place, player)));

    // The same by the client's rule alone.
    private (int X, int Y) GroundPlace(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player)
    {
        double d = Distance(at, player);
        if (WalksWithin(i, b, move) is null && move.Aim != BossAim.Target && !MeleeAtItself(b, move) || (WalksWithin(i, b, move) ?? BossGround(i, b, move)) is not { } from || d >= from.Near && d <= from.Far) return at;
        double radius = StepRadius(d, from), share = d <= 0 ? 0 : radius / d;
        return d <= 0 ? (player.X + (int)Math.Ceiling(radius), player.Y)
            : ((int)Math.Round(player.X + (at.X - player.X) * share), (int)Math.Round(player.Y + (at.Y - player.Y) * share));
    }

    // Whether the client starts a move at the player from here as far as the line to her goes (StartLineClear). Not asked of a move whose
    // movement is the server's own (BodyMove: its class is not read), nor of a boss that never walks, nor of a skill whose class or flag needs none
    // (Poe2StartLine). A move aimed ahead of him names no target: its line goes to the cell it is aimed at.
    private bool BossLineClear(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player) =>
        !MonsterStartLine || move is { BodyMove: true, UnlessClipMoves: false } || move.Aim == BossAim.Self && !MeleeAtItself(b, move) || SkillOf(b, move) is not { } skill
        || !Poe2StartLine.Asks(skill.Active, skill.Flags) || b.Script.Immobile || _monsters[i].Variety is not { MovementSpeed: > 0 }
        || (move.Aim == BossAim.Ahead ? StartLineClear(i, at, AimOf(i, b, move, at, player), Poe2ClientReach.Player, named: false)
            : StartLineClear(i, at, player, Poe2ClientReach.Player, Poe2StartLine.OverGround(skill.Active), NamesPlayer(i, b, move, at, player)));

    // Whether the message of a move at the player will name her: not when the server turns its clip (StartMove, ActionStarted).
    private bool NamesPlayer(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player) =>
        SkillOf(b, move) is not { } skill || IsTableCharge(b, move) || move.OwnClock
        || ClipMoveFor(i, NextChainPart(i, KeyOfSkill(i, skill)), at, player, (int)Math.Round((move.ActionSeconds ?? 1) * 1000), UpcomingSequence(MonsterId(i)), true)
            is not { Move.Steered: true };

    // The class of RathbreakerCharge (1.0 client: vtable 0x143888100).
    private const string DriveByCharge = "drive_by_charge";

    private static bool IsTableCharge(BossState b, BossMovePoe2 move) => SkillOf(b, move)?.Active == "table_charge";

    // A melee skill whose shape the script puts round the boss itself: the client's action still needs the player as its target.
    private bool MeleeAtItself(BossState b, BossMovePoe2 move) => move.Aim == BossAim.Self && SkillOf(b, move)?.Active == "melee";

    // `here`: only what starts from where it stands.
    private BossMovePoe2? PickMove(int i, BossState b, (int X, int Y) at, (int X, int Y) player, double now, bool here = false)
    {
        here |= NeverWalks(i, b);
        bool Reaches(BossMovePoe2 m) => BossPlace(i, b, m, at, player) is var place && (!here || place == at && BossLineClear(i, b, m, at, player)) && BossShapeReaches(i, b, m, place, player);
        bool Has(BossMovePoe2 m) => HasOpened(i, b, m) && m.When?.Invoke(Context(i), now) != false;
        double distance = Distance(at, player);
        if (b.Phase >= b.Script.Phases.Count) return null;
        // A chained move goes first when it reaches (its range, not its cooldown); else it is dropped, as it is when the
        // move that chained it only on a miss hit the player.
        if (b.Queued is { } queued)
        {
            b.Queued = null;
            bool hit = b.Current is { Move.FollowUpOnMiss: true, Landed: true };
            double reach = MostCells(i, b, queued);
            if (!hit && Has(queued) && b.Script.Phases[b.Phase].Moves.Contains(queued) && distance >= queued.MinCells && distance <= reach && Reaches(queued))
            {
                if (!StopsHisLine(i, b, queued, now)) return queued;
                b.Queued = queued;      // when his line has ended; a silent attack may come first
            }
        }
        if (b.Opening is { } opening && !(b.Phase == 0 && StopsHisLine(i, b, opening, now)))
        {
            if (b.Phase > 0) b.Opening = null;
            else if (distance >= opening.MinCells && distance <= opening.MaxCells && Reaches(opening)) return opening;
            else if (distance > Math.Max(opening.MaxCells, MonsterReach(i)) || b.Script.OpensThen.Count > 0) return null;   // on towards the player first (a fixed row is not passed over)
            else b.Opening = null;
        }
        var choices = new List<BossMovePoe2>();
        foreach (var move in b.Script.Phases[b.Phase].Moves)
        {
            if (move.Where is { } where && b.Heading is { } way)
            {
                double dx = player.X - at.X, dy = player.Y - at.Y;
                if (!where(dx * way.X + dy * way.Y, dy * way.X - dx * way.Y)) continue;
            }
            if (move.Weight <= 0 || !Has(move) || (b.Ready.TryGetValue(move, out double ready) && now < ready)) continue;
            double max = MostCells(i, b, move);
            if (distance < move.MinCells || distance > max) continue;
            // A summon (or a triggered move that wakes monsters) with none of its variety left kept back.
            if (move.Variety is not null && DormantOf(move.Variety).Count + (move.WholeGroup ? DeadSummons(b, move.Variety).Count : 0)
                < (move.WholeGroup ? move.Count : 1)) continue;
            if (DaemonsAllOut(move.Effect) || !Reaches(move) || StopsHisLine(i, b, move, now)) continue;
            if (PathOf(b) is { } path && !HasRoom(i, b, path, move, at)) continue;
            choices.Add(move);
        }
        var picked = b.Script.Phases[b.Phase].Order is { Count: > 0 } order ? InOrder(b, order, choices) : PickByWeight(choices, distance, b.Current?.Move);
        if (picked is not null)
            BossChoiceLog?.Invoke(FormattableString.Invariant(
                $"boss-choice 0x{MonsterId(i):x} phase={b.Phase} pending={b.PendingPhase} life={_monsterLife[i]} cells={distance:0} here={here} took={picked.Effect ?? picked.Name} of={string.Join(',', choices.Select(m => m.Effect ?? m.Name))}"));
        return picked;
    }

    // The next move of the phase's Order among those he may use now: one he may not use is passed over.
    private static BossMovePoe2? InOrder(BossState b, IReadOnlyList<string> order, List<BossMovePoe2> choices)
    {
        int at = OrderedAt(b);
        for (int k = 0; k < order.Count; k++)
            if (choices.FirstOrDefault(m => m.Effect == order[(at + k) % order.Count]) is { } next) return next;
        return null;
    }

    private static int OrderedAt(BossState b) => b.Ordered.Phase == b.Phase && b.Ordered.Attempt == b.Attempt ? b.Ordered.At : 0;

    // A move of the Order is used: the next one is looked for behind it.
    private static void Follows(BossState b, BossMovePoe2 move)
    {
        if (b.Phase >= b.Script.Phases.Count || b.Script.Phases[b.Phase].Order is not { Count: > 0 } order) return;
        int at = OrderedAt(b);
        for (int k = 0; k < order.Count; k++)
            if (order[(at + k) % order.Count] == move.Effect) { b.Ordered = (b.Phase, b.Attempt, (at + k + 1) % order.Count); return; }
    }

    // Whether his life is down to the share from which he uses the move (BossAttackStepsPoe2). One he is not yet hurt enough for is not picked.
    private bool HasOpened(int i, BossState b, BossMovePoe2 move) => move.OpensBelow >= 1 || !BossAttackStepsPoe2.Enabled
        || _monsterLife[i] <= move.OpensBelow * Math.Max(1, (int)b.Object.Life);

    private BossMovePoe2? PickByWeight(List<BossMovePoe2> choices, double distance, BossMovePoe2? last)
    {
        if (choices.Count == 0) return null;
        int WeightOf(BossMovePoe2 m) => Math.Max(1, m.RepeatWeight is { } again && m == last ? again : m.WeightAt?.Invoke(distance) ?? m.Weight);
        int roll = _random.Next(choices.Sum(WeightOf));
        foreach (var m in choices)
        {
            if (roll < WeightOf(m)) return m;
            roll -= WeightOf(m);
        }
        return choices[^1];
    }

    // The farthest a move is picked from. A melee's without a range of its own is the boss's reach, also when its parts strike for it. No other's ends before
    // that reach, where the boss stops to walk (BossDecide): else he would stand there and never do it. The client has no such gap: it takes the action it is
    // told and walks on until its own test holds (0x1421fec50); BossPlace walks that way first where the class's distance is known.
    // A teleport is a spell (ActiveSkills' types), which the client starts from 120 cells: the only way back to her for a boss that never walks, once his
    // dashes have left her beyond all else he does (the King in the Mists: his next action never came). One without a distance leaves him where he is.
    // One whose script says so chooses whatever he may do next wherever she is, and walks to where it starts.
    private double MostCells(int i, BossState b, BossMovePoe2 move) => WalksToMoves && b.Script.WalksToMoves && !b.Script.KeepsHeading && !NeverWalks(i, b) && (WalksWithin(i, b, move) is not null || (move.Aim == BossAim.Target || MeleeAtItself(b, move))
        && SkillOf(b, move)?.Active != Shot && BossGround(i, b, move) is not null) ? Math.Max(ChosenCells, double.IsPositiveInfinity(move.MaxCells) ? 0 : move.MaxCells) : ReachedCells(i, b, move);

    private double ReachedCells(int i, BossState b, BossMovePoe2 move) => move.BodyMove && NeverWalks(i, b) && SkillOf(b, move) is { } skill
        && BossBodyMovesPoe2.KindOf(skill.Active) == BossBodyMoveKind.Teleport && skill.Stat(TeleportDistance) != 0 ? Poe2Spells.ActionRange
        : double.IsPositiveInfinity(move.MaxCells)
        && (move.Shape == BossShape.Melee || move.Shape == BossShape.Nothing && SkillOf(b, move)?.Active == "melee") ? MonsterReach(i)
        : _monsters[i].Variety is { MovementSpeed: > 0 } && !b.Script.Immobile ? Math.Max(move.MaxCells, MonsterReach(i)) : move.MaxCells;

    // Where a move aims from `at`: the player, the point its radius ahead (no farther than the client starts it from), or the boss's own cell.
    private (int X, int Y) AimOf(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player) => move.AimAt is { } aimed ? aimed(Context(i), at, player) : move.Aim switch
    {
        BossAim.Self => at,
        BossAim.Target when !move.AtPlayer && at == b.HeadsFrom && Holds(b, move) => Along(at, b.Heading!.Value, Distance(at, player)),
        BossAim.Ahead => ShortOfWall(i, b, move, at, player, BossToward(at, player, BossGround(i, b, move) is { } from ? Math.Min(move.RadiusCells, from.Far) : move.RadiusCells)),
        _ => BossStartAim(i, b, move, at, player),
    };

    // A cell ahead of the boss that lies past the player and past a wall behind her: the last one before that wall (ours, as the cell itself is; the
    // client would walk him to where he sees the far one). With the wall between the two it stays, and the move waits for a clear line.
    private (int X, int Y) ShortOfWall(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player, (int X, int Y) ahead)
    {
        if (!MonsterStartLine || SkillOf(b, move) is not { } skill || !Poe2StartLine.Asks(skill.Active, skill.Flags)
            || StartLineClear(i, at, ahead, Poe2ClientReach.Player, named: false) || Distance(at, ahead) <= Distance(at, player)
            || LineBlockedAt(at, player) is not null || LineBlockedAt(at, ahead) is not { } wall) return ahead;
        double cells = Distance(at, wall);
        for (double near = cells - 1; near > 0; near--)
            if (BossToward(at, player, near) is var cell && StartLineClear(i, at, cell, Poe2ClientReach.Player, named: false)) return cell;
        return ahead;
    }

    // Where the shape of a boss's move starts with this clip (Poe2GeometryAttack.StrikeAt), used from its least to its most distance.
    private StrikePlace? BossStrikeAt(int i, BossState b, BossMovePoe2 move, Poe2Bosses.Skill skill, Poe2AnimationClips.SwingTiming? clip, string? key, int attackMs,
        ushort sequence)
    {
        var contactAt = clip?.ContactAt;
        if (skill.GeometryShape is not { } g) return contactAt;
        var (least, most, ahead) = BossRange(i, b, move);
        var strikeAt = Poe2GeometryAttack.StrikeAt(skill.Id, g, null, BossScale(i), contactAt, least, most, ahead);
        return clip is null ? strikeAt : CarriedStrikeAt(i, key, attackMs, sequence, clip.ContactSeconds, skill, g, strikeAt, (least, most, ahead));
    }

    // Where the shape of a move's part starts whose event is at `place`, as a move's own (BossStrikeAt): at the boss when it takes nobody from there.
    internal StrikePlace? PartStrikesAt(int i, BossMovePoe2 move, Poe2Bosses.Skill part, StrikePlace? place)
    {
        if (part.GeometryShape is not { } g || !_bosses.TryGetValue(i, out var b)) return place;
        var (least, most, ahead) = BossRange(i, b, move);
        return Poe2GeometryAttack.StrikeAt(part.Id, g, null, BossScale(i), place, least, most, ahead);
    }

    // The least and the most distance a boss uses a move from, and how far ahead of it the move is aimed (null: at the player).
    private (int Least, int Most, int? Ahead) BossRange(int i, BossState b, BossMovePoe2 move)
    {
        int bodies = MonsterBody(i).Size + Poe2ClientReach.Player.Size, least = (int)Math.Max(bodies, Math.Ceiling(move.MinCells)),
            most = (int)Math.Min(double.IsPositiveInfinity(move.MaxCells) ? MonsterReach(i) : move.MaxCells, 200);
        // (Picked from farther off than the client starts it, it starts at the end of that walk: BossPlace.)
        if (move.Aim == BossAim.Target && BossGround(i, b, move) is { } from) 
        {
            // (What the skill itself adds to the hand's distance counts from beyond that only: nearer, the shapes lie as without it, where they take who stays.)
            int far = from.Far;
            if (SkillOf(b, move)?.KnownDistance() is > 0 and var more && b.HerCells <= far - more) far -= more;
            (least, most) = (least <= far ? least : bodies, Math.Min(most, far));
        }
        return (least, most, move.Aim switch { BossAim.Self => 0, BossAim.Ahead => (int)Math.Round(move.RadiusCells), _ => null });
    }

    private double BossScale(int i) => _monsters[i].Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1;

    // Whether a move started now takes a player who stays: its skill's shape from the contact of the clip its action will play. Yes for a
    // move without a shape of its own, for one that moves the boss, and with the rule off. Yes too for a shape that takes nobody who stays from
    // any distance the move is used from: a ring round the player, whose middle is safe (Aurelian's donut), is there to keep him in it.
    private bool BossShapeReaches(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player)
    {
        if (!Poe2GeometryAttack.StartDistance || !Poe2GeometryAttack.HitsEnabled || !move.OwnShape && move.Shape is not (BossShape.Circle or BossShape.Cone or BossShape.Line)
            || StrikesWith(b, move) is not { GeometryShape: { } shape } skill
            || move.BodyMove && BossBodyMovesPoe2.Enabled) return true;
        b.HerCells = Distance(at, player);
        var aim = AimOf(i, b, move, at, player);
        bool scripted = move.DelaySeconds is > 0;
        string? played = NextChainPart(i, KeyOfSkill(i, ShownPart(b, move) is null ? skill : SkillOf(b, move)!));   // (a shown part has no clip: the move's)
        var clip = !move.OwnClock && (!scripted || BossClipTimes) && played is { } key
            && ClockedSwing(_monsters[i], key, at, aim, (int)Math.Round((move.ActionSeconds ?? 1) * 1000), false, UpcomingSequence(MonsterId(i))) is { } clocked
            && (!scripted || clocked is { Source: "contact" or "sweep", ContactSeconds: > 0 }) ? clocked : null;
        // A breath that sweeps strikes who stands in any of its contacts' shapes; its first one is often to the side.
        if (clip is { ContactsAt.Count: > 1 } && Poe2GeometryAttack.StrikesEach(skill.Id))
        {
            if (clip.ContactsAt.Any(place => Poe2GeometryAttack.Reaches(shape, null, at, aim, player, BossScale(i), place))) return true;
            var (near, far, before) = BossRange(i, b, move);
            if (double.IsPositiveInfinity(move.MaxCells) && BossGround(i, b, move) is null) far = SpellCells;
            return clip.ContactsAt.All(place => Poe2GeometryAttack.StartsFrom(shape, null, BossScale(i), place, near, far, before) is null);
        }
        int attackMs = (int)Math.Round((move.ActionSeconds ?? 1) * 1000);
        var strikeAt = BossStrikeAt(i, b, move, skill, clip, played, attackMs, UpcomingSequence(MonsterId(i)));
        var (least, most, ahead) = BossRange(i, b, move);
        if (move.Aim == BossAim.Target && BossGround(i, b, move) is { } from) least = Math.Min(least, Math.Max(1, from.Near));   // nearer than its body: it still starts there
        if (clip is not null && ReachesAfterClipMove(i, played!, at, aim, player, attackMs, clip.ContactSeconds,
                skill, shape, strikeAt, (least, most, ahead)) is { } carried) return carried;
        if (Poe2GeometryAttack.Reaches(shape, null, at, aim, player, BossScale(i), strikeAt)) return true;
        return Poe2GeometryAttack.StartsFrom(shape, null, BossScale(i), strikeAt, least, most, ahead) is null;
    }

    // The damage range of one of the boss's hits: its melee's (level Damage Ã— DamageMultiplier Ã— the rarity, wave 23 / 66)
    // times the move's multiplier (by default 1 + the skill's BaseMultiplier / 10000).
    private (int Min, int Max) BossDamage(int i, BossState b, BossMovePoe2 move)
    {
        var attack = _monsters[i].Attack ?? _monsters[i].Ranged;
        if (attack is null) return (1, 1);
        double more = (move.DamageMore ?? 1 + (SkillOf(b, move)?.Multiplier ?? 0) / 10_000.0) * Poe2Bosses.HitRescale;
        int min = Math.Max(1, (int)Math.Round(attack.MinimumDamage * more));
        return (min, Math.Max(min, (int)Math.Round(attack.MaximumDamage * more)));
    }

    private static Poe2Bosses.Skill? SkillOf(BossState b, BossMovePoe2 move) =>
        move.Effect is { } e ? b.Data?.Skills.FirstOrDefault(s => s.Id == e) : null;

    private static int CooldownGroupOf(BossState b, BossMovePoe2 move) => move.CooldownGroup > 0 ? move.CooldownGroup : SkillOf(b, move)?.CooldownGroup ?? 0;

    // A use starts the skill's cooldown, so on every move of the script that is the same skill (the phases each have moves of their own, equal ones
    // too: the change of the phase forgot the cooldown), and on those of its group.
    private static void StartsCooldown(BossState b, BossMovePoe2 move, double now)
    {
        double ready = b.Ready[move] = move.OncePerPhase ? double.PositiveInfinity : now + move.CooldownSeconds;
        if (move.CooldownSeconds <= 0 || move.OncePerPhase) return;
        int group = SharedCooldowns ? CooldownGroupOf(b, move) : 0;
        foreach (var other in b.Script.Phases.SelectMany(p => p.Moves))
            if (!ReferenceEquals(other, move) && other.CooldownSeconds > 0 && (move.Effect is not null && other.Effect == move.Effect || group > 0 && CooldownGroupOf(b, other) == group))
                b.Ready[other] = Math.Max(b.Ready.GetValueOrDefault(other), ready);
    }

    // The skill whose shape a move strikes with: its own, or the part its action fires when that strikes at every contact of the clip
    // (the Vermin Lord's EAARatKingRollingSlam fires GARatKingRollingSlam; both play GroundSlam).
    private static Poe2Bosses.Skill? StrikesWith(BossState b, BossMovePoe2 move) =>
        move.HitEffect is { } part && part != move.Effect && move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line && Poe2GeometryAttack.StrikesEach(part)
            && b.Data?.Skills.FirstOrDefault(s => s.Id == part) is { GeometryShape: not null } fired ? fired
        : move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line && ShownPart(b, move) is { GeometryShape: not null } shown && !Leaps(SkillOf(b, move)) ? shown : SkillOf(b, move);

    // The Actor skill id a move's action names: the effect's place among the boss's skills, else the first skill.
    private static uint SkillIdOf(BossState b, string? effect) =>
        effect is not null && b.Data?.SkillId(effect) is uint id ? id : ActorSkillsPoe2.FirstSkillId;

    /// <summary>Whether the clip a boss plays also times the moves whose script gives a time of its own (env
    /// <c>Game_POE2_BOSS_CLIP_TIMES</c>, on unless "0"): a melee and the move's own GeometryAttack shape strike at the clip's
    /// contact, that shape from where the contact is; everything else (what the move triggers) not before it.</summary>
    public static bool BossClipTimes { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_CLIP_TIMES") != "0";

    /// <summary>Whether the end of a monster's or boss's channelled skill (active skill <c>..._channelled</c>) is told to the client
    /// (S→C 0x1cc, env <c>Game_POE2_MONSTER_CHANNEL_ENDS</c>, on unless "0"; seen in the real client on 2026-12-27 with the King). Without it the client loops
    /// the skill's Channel clip for good and plays no later action: the King in the Mists stood so for 15 and for 25 s of two films.</summary>
    public static bool MonsterChannelEnds { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CHANNEL_ENDS") != "0";

    private static bool Channels(string active) => active.EndsWith("_channelled", StringComparison.Ordinal);

    // The client is told at `at` that the i-th monster's channel is over, unless another channel has begun before that time: the message ends
    // whichever runs. An action begun at that time or later waits on the client behind the looping one, so the end is sent all the same.
    private void EndsChannel(int i, ushort sequence, double now, double at)
    {
        var s = _monsterStates[i];
        (double Began, ushort Sequence) mine = s.Channel = (now, sequence);
        Schedule(at, _ => MonsterAlive(i) && (s.Channel == mine || s.Channel.Began >= at) ? [InstanceSkillsPoe2.FinishChannel(MonsterId(i), sequence)] : []);
    }

    // Moves whose clip has its contact at 0 ms and which keep the time they have without one, until the real client has been seen (open):
    // the Queen of Filth's curses and the auras she summons.
    private static readonly HashSet<string> NotAtTheStart = new(StringComparer.Ordinal)
    {
        "GSAntiAttackDebuff", "GSAntiCasterDebuff", "GSAntiMinionDebuff",
        "SSMQueenOfFilthVulnerability", "SSMQueenOfFilthEnfeeble", "SSMQueenOfFilthTempChains",
    };

    // Combos whose clip names no stat set for its sweeps, and which strike with each of them all the same: Jamanra's three slashes, 1.6 and 1.2 s apart.
    // (The client notes whom a pattern takes once for each pattern, 0x141a166c0. That the official server deals each is inferred, as for the named ones.)
    private static readonly HashSet<string> EachSweepStrikes = new(StringComparer.Ordinal)
    {
        "MAASPerennialKingTripleSlash",
        // Recorded on the official server (27 Dec 2026, 1.0.1): both sweeps hit one player, at 1.36 and 1.76 s, each as hard as his single slash.
        "RustKingMeleeCombo",
        // The other combos of the campaign's bosses whose patterns are blows of their own by the data: none of them leaves out whom the one before
        // struck (previous_patterns_to_exclude_from), or a turn of several patterns does so within itself only (the Forsaken Son's five, the Husband's and the Wife's pairs).
        "MAASBaronBossSword", "BitterGuySweepMelee", "CrowbellMeleeCombo", "CrowbellMeleeBellCombo", "CrowbellMeleeComboEnraged", "MAASExecutionerBoss",
        "HusbandMonsterComboAttack", "WifeMonsterComboAttack", "ForsakenCyclone", "EAAQuadrillaBossSpin", "MAASTitanBossArmSweepSlam", "MAASTitanBossArmSweepSlamLeft",
        "MAASViperNapuatziStepSweep", "MeleeAtAnimationSpeedMutantBirdFace", "MAASFallenGodSwipeCombo", "MAASSharkBossMeleeCombo", "MAASSharkBossMeleeCombo2",
    };

    // Whether a skill's action lasts the attack time where the clip does not decide it. Measured on the client (2026-12-27, Geonor and Tavakai,
    // attack time 1.5 s): melee, geometry_attack and monster_projectile_weapon 1.48 s; empty_action_attack 0.98 s, its cast time.
    // geometry_projectiles_attack is inferred from its like.
    private static bool TakesAttackTime(Poe2Bosses.Skill skill) =>
        skill.Active is "melee" or "geometry_attack" or "monster_projectile_weapon" or "geometry_projectiles_attack";

    private IEnumerable<byte[]> StartMove(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        if (b.Script.KeepsHeading) (b.Heading, b.HeadsFrom) = (WalksTo(s) ?? b.Heading, at);
        if (move == b.Opening) b.Opening = b.OpeningsDone < b.Script.OpensThen.Count && b.Phase == 0 && b.Script.OpensThen[b.OpeningsDone++] is var next
            ? b.Script.Phases[0].Moves.FirstOrDefault(m => m.Effect == next) : null;
        b.HerCells = Distance(at, player);
        bool ordered = s.Walk.HoldsOrder && b.OnOrder == move;      // the client begins it by itself
        b.OnOrder = null;
        if (StandsToAct(i, s, now) is { } stop) yield return stop;
        if (move.Before is { } before) foreach (var m in before(Context(i), now)) yield return m;
        // The client is told his speed first: a slow that came or went since the last look would be in this action's time and be added again when it is told.
        foreach (var m in TellMonsterSpeed(i, now)) yield return m;
        double slow = MonsterActionSpeed(i, now) * MonsterAttackSpeed(i, effect: move.Effect);
        var attack = _monsters[i].Attack ?? _monsters[i].Ranged;
        var skill = SkillOf(b, move);
        // An actor that does not time its actions by their clips attacks in its attack time (Count Geonor and Tavakai, but for their skills' own flags).
        bool byClip = _monsters[i].Variety is not { } kind || AnimationClips.TimesByClip(kind.Id, skill?.Played ?? DefaultMeleeKey);
        double seconds = (move.ActionSeconds ?? (skill is { CastMs: > 0 } k && (byClip || !TakesAttackTime(k)) ? k.CastMs / 1000.0
            : (attack?.AttackMs ?? Poe2Monsters.DefaultAttackMs) / 1000.0)) / slow;
        double delay = (move.DelaySeconds is double given && given > 0 ? given
            : move.Shape == BossShape.Melee && attack is { ContactMs: > 0 } a && a.ContactMs < a.AttackMs ? a.ContactMs / 1000.0
            : seconds * slow * 0.6) / slow;
        var aim = AimOf(i, b, move, at, player);
        // A body move (a leap, a teleport): the client's action moves the boss; its 0x1c8 aims where the AI sends it.
        var body = PlanBodyMove(i, b, move, skill, at, player, slow);
        if (body is not null) aim = body.Aim;
        // A move without a telegraph read from its clips by hand: the animation clock of its skill's clip (its contact,
        // its melee sweep), which also gives its length when the move has none. The action's own sequence seeds the clip.
        s.SwingSequence = ordered ? s.Order : s.Walk.ByOrder ? NextOrderNumber(MonsterId(i)) : NextActionSequence(MonsterId(i));
        IReadOnlyList<double>? contacts = null;
        SweptSwing? sweep = null;
        StrikePlace? contactPoint = null;
        IReadOnlyList<StrikePlace?>? eachAt = null;
        // (A skill whose GrantedEffects row names no Animation plays Melee, row 1: DefaultMeleeKey.)
        // (A drive_by_charge plays the charge's three rows of its own: StartTableCharge.)
        string? clipKey = TakeChainPart(i, move.OwnClock ? null : (skill is null ? null : KeyOfSkill(i, skill, body is not null)) ?? (skill is not null && move.Shape == BossShape.Melee ? DefaultMeleeKey : null), now);
        // A scripted time is kept where the clip says nothing: no contact, or one at 0 (the Queen of Filth's curse).
        bool scripted = move.DelaySeconds is > 0, needsLater = scripted || NotAtTheStart.Contains(skill?.Id ?? "");
        if (!move.OwnClock && (!scripted || BossClipTimes && body is null) && skill is not null && (BossClipTimes || skill.Played is not null ? clipKey : null) is { } key
            && ClockedSwing(_monsters[i], key, at, aim, (int)Math.Round(seconds * slow * 1000), move.Shape == BossShape.Melee,
                s.SwingSequence, near: !scripted) is { } clocked && (!needsLater || clocked is { Source: "contact" or "sweep", ContactSeconds: > 0 }))
        {
            if (scripted && move.Shape != BossShape.Melee)
            {
                bool own = skill.GeometryShape is not null && Poe2GeometryAttack.HitsEnabled;
                delay = (own ? clocked.ContactSeconds : Math.Max(move.DelaySeconds!.Value, clocked.ContactSeconds)) / slow;
                contactPoint = own ? BossStrikeAt(i, b, move, skill, clocked, key, (int)Math.Round(seconds * slow * 1000), s.SwingSequence) : null;
            }
            else
            {
                // A combo's strikes have their own shares, unless the script says what the move deals or how often it hits.
                sweep = SweepOf(clocked, key, at, aim, (int)Math.Round(seconds * slow * 1000), s.SwingSequence,
                    AnimationClips.SweepHits && EachSweepStrikes.Contains(skill.Id) ? [.. clocked.SweepSets.Select(_ => 1.0)]
                    : (move.DamageMore is null || move.OwnDamage) && move.Hits <= 1 && !move.HitPerContact ? AnimationClips.StrikeShares(skill.Id, clocked.SweepSets) : null, defers: DefersSwing(skill.Flags));
                if (move.ActionSeconds is null) seconds = clocked.DurationSeconds / slow;
                // (Its hits come within the move's time, as the delay below.) A body move's hit is not its sweep's.
                sweep = body is null && sweep is not null ? sweep with { Rate = slow, Lasts = Math.Min(sweep.Lasts, seconds * slow) } : null;
                delay = Math.Min(clocked.ContactSeconds / slow, seconds);
                contactPoint = BossStrikeAt(i, b, move, skill, clocked, key, (int)Math.Round(seconds * slow * 1000), s.SwingSequence);
                if (clocked.ContactAt is null && skill.GeometryShape?.Data is { } g && (g.Origin == 3 || g.From == 3 || g.To == 3))
                    Poe2AnimationClips.NoteGap($"{b.Data?.Id} {key} {clocked.Clip}",
                        "no contactAt (regenerate animation-clips.json): the skill's shape is placed at the caster's cell");
                if (move.HitPerContact) contacts = [.. clocked.ContactsSeconds.Select(c => now + Math.Min(c / slow, seconds))];
            }
        }
        // Every contact a blow (StrikesEach): at the clip's own times, whatever time the script gave the move.
        if (contacts is null && body is null && StrikesWith(b, move) is { GeometryShape: not null } strikes && move.Hits <= 1 && Poe2GeometryAttack.StrikesEach(strikes.Id)
            && (move.OwnShape || move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line) && clipKey is { } blows
            && ClockedSwing(_monsters[i], blows, at, aim, (int)Math.Round(seconds * slow * 1000), false, s.SwingSequence)
                is { Source: "contact", ContactsSeconds.Count: > 1 } each)
        {
            contacts = [now + delay, .. each.ContactsSeconds.Skip(1).Select(c => now + c / slow)];
            eachAt = [.. Enumerable.Range(0, each.ContactsSeconds.Count).Select(n => BlowAt(strikes.Id, each.ContactsAt, n))];
        }
        // The action lasts at least its clip on the client: Metadata/Monsters/Monster.ot sets
        // action_attack_or_cast_time_uses_animation_length = 1. A walk sent before the clip ends is not walked: with an
        // action current, a direction that does not turn back leaves the object where it is (Actor 0x141e5e000, the
        // dot-product test at 0x141e5e341) and the next stop clears it (live 2026-12-01: the Carnivorous Plant Eater
        // stood at (884, 1278) while the server walked it 30 cells, its 0x105 clip still playing).
        double clip = ClipSecondsOf(i, clipKey, seconds * slow, s.SwingSequence) / slow;
        // (A table charge's parts play at their own length for every actor.)
        if (!byClip && skill is { Active: "table_charge" or DriveByCharge } && clipKey is not null && Poe2AnimationClips.Enabled
            && AnimationClips.PlayedClip(Stanced(i, clipKey), clipKey, s.SwingSequence, _monsters[i].Object.Model, seconds * slow) is { } part)
            clip = part.Clip.Length / 1000.0 / slow;
        double busy = Math.Max(seconds, clip);
        ChainEnds(i, now + (clip > 0 ? clip : busy));
        // A channelled skill's action has no end of its own on the client: after its first clip it loops until the server ends it.
        // (Ours: it ends with that first clip. Neither the skills' data nor a guide says how long a boss channels.)
        double? channelEnds = MonsterChannelEnds && skill is not null && Channels(skill.Active) ? now + busy : null;
        if (channelEnds is not null) busy += ClipSecondsOf(i, "ChannelEnd", seconds * slow, s.SwingSequence) / slow;
        uint skillId = SkillIdOf(b, move.Effect);
        // A leap's hit lands when it lands (hit_ground); a teleport's keeps the move's own time, at its target cell.
        if (body is { Kind: BossBodyMoveKind.DashToTarget }) delay = Math.Min(body.Land, busy);
        // The dash of a script that does not move the boss (the map copies') strikes when its clip lands too.
        else if (body is null && !scripted && !move.OwnClock && skill is not null && BossBodyMovesPoe2.KindOf(skill.Active) == BossBodyMoveKind.DashToTarget
                 && Context(i).SkillEventSeconds(move.Effect ?? move.Name, BossBodyMovesPoe2.HitGround) is [var lands, ..])
            delay = Math.Min(lands / slow, busy);
        // A charge keeps the boss busy for its run and hits when it runs into the player (its collision callback
        // 0x141c7cce0: the target object hit in passing, the run going on), else at its end.
        if (body is { Kind: BossBodyMoveKind.ShieldCharge, End: { } chargeEnd })
        {
            busy = Math.Max(busy, body.Land);
            delay = BossBodyMovesPoe2.ShieldChargeContact(at, chargeEnd, player, body.Speed, MonsterReach(i)) ?? body.Land;
        }
        if (body is { Kind: BossBodyMoveKind.Burrow })
        {
            busy = Math.Max(busy, body.Land + BurrowEmergeSeconds / slow);
            delay = body.Land + BurrowContactSeconds / slow;
        }
        var hitTimes = contacts ?? [.. Enumerable.Range(0, Math.Max(1, move.Hits)).Select(h => now + delay + h * move.RepeatSeconds)];
        var cast = new BossMoveCastPoe2(move, skillId, at, aim, now, now + delay, seconds, BossDamage(i, b, move))
        {
            HitTimes = hitTimes, Sequence = s.SwingSequence, Sweep = sweep, ContactAt = contactPoint, EachAt = eachAt,
            Shot = skill?.Flags?.Contains("base_is_projectile", StringComparer.Ordinal) == true,
            Body = body is null ? null : new BossBodyMoveState { Kind = body.Kind, From = at },
        };
        b.Current = cast;
        bool differed = b.MayDiffer && !BossStraightOn;      // a walk this action cut off (straight on: the action has put him on his cell)
        b.MayDiffer = true;
        StartsCooldown(b, move, now);
        Follows(b, move);
        // A move the fight chains after this one (the Miller's swipe after his charge: web:poe2wiki.net): the next pick.
        b.Queued = BossWebMovesPoe2.Enabled && move.FollowUp is { } then && b.Phase < b.Script.Phases.Count
            ? FollowUpOf(b.Script.Phases[b.Phase], then) : b.Queued == move ? null : b.Queued;    // (one that waits for his line stays)
        b.Rested = true;
        Speaks(i, move.Effect ?? move.Name, VoiceOf(i, move.Effect, s.SwingSequence), now, s.SwingSequence, Waited(b, now));
        if (move.ChargeLine)
            measure?.Emit("boss_charge_start", now, MonsterId(i), PlayerId, new
            {
                effect = move.Effect, sequence = cast.Sequence, from = new { at.X, at.Y },
                aim = new { aim.X, aim.Y }, scheduled_s = cast.HitAt
            }, skillId);
        s.FreeAt = s.NextDecision = now + busy;
        b.ActsUntil = s.FreeAt;
        (s.SwingFrom, s.Throw, s.AimAt, s.Hit) = (at, false, aim, null);
        s.ClipMove = null;
        // (The client's melee needs a target outside its least distance: aimed at its own cell it walks away from it and looks
        // back, the Miller's trample on 2026-12-26. It names the player.)
        bool faces = MeleeAtItself(b, move);
        if (faces) aim = player;
        bool holds = Holds(b, move);
        if (b.Script.KeepsHeading)
        {
            if (!holds) b.Heading = Unit(aim.X - at.X, aim.Y - at.Y) ?? b.Heading;
            if (move.TurnsDegrees != 0 && b.Heading is { } was)
            {
                var (sin, cos) = Math.SinCos(move.TurnsDegrees * Math.PI / 180);
                b.Turned = (was.X * cos - was.Y * sin, was.X * sin + was.Y * cos);
            }
        }
        if (body is null && StartTableCharge(i, skill, move.ChargeLine, at, aim, s.SwingSequence, slow, now)) s.ClipMove!.Hits = cast;
        else if (body is null) StartClipMove(i, clipKey, at, aim, (int)Math.Round(seconds * slow * 1000), s.SwingSequence, slow, now, steer: true);
        // An action whose clip moves nobody leaves him where he stood: no glide to his own cell after it, which cost him a decision (0.27 s) after nearly every
        // attack; the official server's next one follows within 0.04 s (recorded once, 27 Dec 2026, 1.0.1: the Devourer 52 of 57, Beira 18 of 19).
        if (SettleOnlyMoved && !differed && body is null && s.ClipMove is null) b.MayDiffer = false;
        if (holds) aim = player;     // the action names the player and does not turn to it
        // A teleport to the 0x1c8's target cell names no target object (0x141517c10); one with a rule of its own does. Nor does a clip the server turns.
        // (Without one the client's test of the least distance is to that cell, and it would walk back first: farther on, the same way.)
        if (s.ClipMove is { Move.Steered: true } && Distance(at, aim) < KitMinimum(i) + 1) aim = BossToward(at, aim, KitMinimum(i) + 1);
        if (move.Submerges) s.NoBody = Submerged(i, move, body, now, slow);
        TurnsTo(i, aim.X - at.X, aim.Y - at.Y);
        NoteStance(i, skill?.Active);
        if (!ordered)
        {
            byte[] told = InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, aim.X, aim.Y, skillId, s.Walk.ByOrder ? AttackOrderFlags : move.StartsHere ? (ushort)(MonsterActionFlags | InstanceSkillsPoe2.InPlaceFlag) : MonsterActionFlags,
                (move.Aim == BossAim.Target || faces) && body is not ({ Kind: BossBodyMoveKind.Teleport, Variation: 0 } or { Kind: BossBodyMoveKind.Burrow })
                && s.ClipMove is not { Move.Steered: true } ? PlayerId : null, s.SwingSequence, s.Walk.ByOrder ? OrderLast : (byte)0);
            yield return s.Walk.ByOrder ? Decided(MonsterId(i), told) : told;
        }
        if (s.Walk.ByOrder) yield return OrderBegins(MonsterId(i), !ordered || now - s.OrderAt < HalfAFrame);
        // (Not through the context: a fight that was reset leaves the client's action looping all the same.)
        if (channelEnds is { } over) EndsChannel(i, s.SwingSequence, now, over);
        var ctx = Context(i);
        if (body is not null) StartBodyMove(i, b, cast, body, skill!, now);
        // A charge whose skill deals no damage (base_deal_no_damage: the Miller's three) hits nothing itself, unless the
        // script gives it the damage of a part it triggers (the Crowbell's CrowbellBellChargeTriggerGA).
        bool harmless = move.Harmless || body is { Kind: BossBodyMoveKind.ShieldCharge } && move.DamageMore is null
            && skill?.Flags?.Contains("base_deal_no_damage", StringComparer.Ordinal) == true;
        string? deals = move.HitEffect ?? move.Effect;
        if (!holds && s.ClipMove is not { Move.Steered: true }) FollowAim(i, b, cast, clipKey, seconds * slow, slow, now);   // before its hits
        bool daemons = false;
        if (LaserSpots && body is null) WithBossHit(deals, () => { daemons = ShowDaemons(ctx, cast, harmless); return []; });
        bool points = !daemons && !harmless && FiresAtPoints(i, b, cast);
        if (!daemons && !points && !harmless) ShowPart(i, b, cast);
        if (!daemons && !points && !harmless && s.ClipMove?.Hits is null) WithBossHit(deals, () => { for (int n = 0; n < cast.HitTimes.Count; n++) ScheduleBossHit(i, b, cast, cast.HitTimes[n], n); return []; });
        BossMoveLeavesGround(i, b, cast);   // wave 81: a ground skill's ground (InstanceSessionPoe2.GroundEffects.cs)
        if (move.Shape == BossShape.Summon && move.Variety is { } variety)
        {
            // A skill that summons at each contact of its clip (GeometryTrigger → its triggered summon, one monster each):
            // one woken per contact, at that contact, handed to the move's OnSummoned.
            if (move.HitPerContact && contacts is { Count: > 0 })
                foreach (double contactAt in contacts.Take(Math.Max(1, move.Count)))
                    ctx.Schedule(contactAt, t => MonsterAlive(i) && b.Fighting
                        ? ctx.Summon(variety, 1, aim, 8, t, move.OnSummoned is { } woken ? (k, wt) => woken(ctx, cast, k, wt) : null, skill: skill)
                        : []);
            else foreach (var m in ctx.Summon(variety, move.Count, aim, 8, now,
                move.OnSummoned is { } woken ? (k, wt) => woken(ctx, cast, k, wt) : null, move.WholeGroup, skill)) yield return m;
        }
        if (!daemons && !points && move.Use is { } use) foreach (var m in WithBossHit(deals, () => use(ctx, cast))) yield return m;
        // (Last: a stance it sets back would take the clip's events from the parts above.)
        if (move.After is { } after) foreach (var m in after(ctx, now)) yield return m;
    }

    // The move a FollowUp names in the phase: its Effect (else Name), or for AnyMelee one of the phase's melee moves by
    // their weights.
    private BossMovePoe2? FollowUpOf(BossPhasePoe2 phase, string then)
    {
        if (then != BossMovePoe2.AnyMelee) return phase.Moves.FirstOrDefault(m => (m.Effect ?? m.Name) == then);
        return PickByWeight([.. phase.Moves.Where(m => m.Shape == BossShape.Melee && m.Weight > 0)], 0, null);
    }

    private static (int X, int Y) BossToward((int X, int Y) from, (int X, int Y) to, double cells)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) return from;
        return ((int)Math.Round(from.X + dx / length * cells), (int)Math.Round(from.Y + dy / length * cells));
    }

    // A move's hit at its time, by its shape; dropped when the boss died, was reset or (for a melee) was stunned off it.
    private void ScheduleBossHit(int i, BossState b, BossMoveCastPoe2 cast, double at, int blow = 0)
    {
        var ctx = Context(i);
        var move = cast.Move;
        // Through the context: dropped when the fight was reset since the move started; and only while the boss lives
        // and fights.
        // An area, cone or line move whose skill is a geometry skill hits in the client's shape (Poe2GeometryAttack),
        // whatever radius its script gave it; the boss must live and fight at the contact.
        if (move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line && StrikesWith(b, move) is { GeometryShape: not null } geometry
            && Poe2GeometryAttack.HitsEnabled)
        {
            var goesOn = cast.EachAt is not null && blow > 0 ? StillActs(i, cast.Start) : null;
            var strikeAt = cast.EachAt is { } places ? places[blow] : cast.ContactAt;
            ctx.Schedule(at, t =>
            {
                if (MonsterAlive(i) && b.Fighting && b.HeavyStunAt < cast.Start && goesOn?.Invoke(t) != false)
                {
                    var (from, to, facing) = HitsFrom(i, cast);
                    ctx.HitGeometry(geometry, from, to, cast.Damage, t, cast.Shot ? cast.Sequence : null, strikeAt, cast.From, facing: facing, takes: cast.Takes(geometry.Id), of: cast);
                }
                return [];
            });
            return;
        }
        switch (move.Shape)
        {
            case BossShape.Melee:
                IEnumerable<byte[]> Strike(double t, double share) => cast.IsOf(b.Current) && MonsterAlive(i) && !IsMonsterFrozen(i, t) && !IsTimeStopped(i, t)
                    ? Landed(cast, BossHitPlayer(i, p => Distance(HitsFrom(i, cast).From, p) <= MonsterReach(i) + DodgeSlack, ShareOf(cast.Damage, share), t,
                        shape: new("melee", "reach", HitsFrom(i, cast).From, MonsterReach(i) + DodgeSlack), action: cast.Sequence, skill: move.HitEffect ?? move.Effect)) : [];
                // A swept one strikes when one of its sweeps comes to where the player is then (SweptSwing).
                if (cast.Sweep is { } sweep)
                    ScheduleSweep(i, sweep, at - (cast.HitAt - cast.Start), 0, MonsterReach(i) + DodgeSlack, ctx.Schedule,
                        t => cast.IsOf(b.Current) && MonsterAlive(i) ? InSwing(i, cast, Walk.Cell(t)) : null, (t, _, share) => Strike(t, share),
                        missed: t => TraceBlow(i, move.HitEffect ?? move.Effect, cast.Sequence, new("melee", "reach", HitsFrom(i, cast).From, MonsterReach(i) + DodgeSlack), t, inside: false));
                else ctx.Schedule(at, t => Strike(t, 1));
                break;
            case BossShape.Circle:
                // A body move's circle is where the boss lands (a leap's landing is known once it leaves the ground).
                ctx.Schedule(at, t => MonsterAlive(i) && b.Fighting
                    ? Landed(cast, ctx.HitCircle(cast.Body?.Landing ?? cast.AimNow, move.RadiusCells, cast.Damage, t)) : []);
                break;
            case BossShape.Cone:
                ctx.Schedule(at, t => MonsterAlive(i) && b.Fighting
                    ? Landed(cast, ctx.HitCone(cast.From, (cast.AimNow.X - cast.From.X, cast.AimNow.Y - cast.From.Y), move.RadiusCells, move.AngleDegrees, cast.Damage, t,
                        cast.Shot ? cast.Sequence : null)) : []);
                break;
            case BossShape.Line:
                // A body move's line is its course, from where it left to the cell it dashed at (it lands short of it,
                // its cut reaching on: Draven's dash_cleave after hit_ground).
                ctx.Schedule(at, LineHit);
                List<byte[]> LineHit(double t)
                {
                    if (!MonsterAlive(i) || !b.Fighting) return [];
                    // A charge needs its wind-up whole and an open way to the player.
                    string? refusal = !move.ChargeLine ? null : !cast.IsOf(b.Current) ? "interrupted"
                        : ShotLineClear(cast.From, Walk.Cell(t)) ? null : "blocked";
                    int before = _playerLife;
                    List<byte[]> hits = refusal is not null ? [] : Landed(cast, cast.Body is { Landing: { } landing } course
                        ? ctx.HitLine(course.From, course.Target ?? landing, move.WidthCells, cast.Damage, t)
                        : ctx.HitLine(cast.From, BossToward(cast.From, cast.AimNow, move.RadiusCells), move.WidthCells, cast.Damage, t));
                    if (move.ChargeLine && measure is not null)
                    {
                        var boss = MonsterCell(i, t);
                        var player = Walk.Cell(t);
                        measure.Emit("boss_charge_check", t, MonsterId(i), PlayerId, new
                        {
                            effect = move.Effect, sequence = cast.Sequence, start_s = cast.Start, refusal,
                            boss = new { boss.X, boss.Y }, player = new { player.X, player.Y },
                            life_lost = before - _playerLife,
                            landing = cast.Body?.Landing is { } cell ? new { cell.X, cell.Y } : null
                        }, cast.SkillId);
                    }
                    return hits;
                }
                break;
            case BossShape.Projectile:
                ctx.Schedule(at, t =>
                {
                    if (!MonsterAlive(i) || !b.Fighting) return [];
                    var shown = ShownShot(i, move, cast.AimNow);
                    ctx.Shoot(move.Effect ?? move.Name, cast.AimNow, move.SpeedCells, move.WidthCells, move.RadiusCells, cast.Damage, t, shown?.Sequence);
                    return shown is { } shot ? [shot.Message] : [];
                });
                break;
        }
    }

    // A move's hit messages, marking the cast as having reached the player when there are any (a FollowUpOnMiss reads it).
    private static List<byte[]> Landed(BossMoveCastPoe2 cast, IEnumerable<byte[]> hit)
    {
        var sent = hit.ToList();
        if (sent.Count > 0) cast.Landed = true;
        return sent;
    }

    // Whether a step scheduled in attempt `attempt` of the i-th boss's fight still applies: the fight not reset since.
    internal bool BossAttemptLive(int i, int attempt) => !_bosses.TryGetValue(i, out var b) || b.Attempt == attempt;

    internal int BossAttempt(int i) => _bosses.TryGetValue(i, out var b) ? b.Attempt : 0;

    // A monster a boss's fight woke (a summon, a hand-over): a reset puts it back.
    internal void NoteWoken(int boss, int k)
    {
        if (_bosses.TryGetValue(boss, out var b) && !b.Woken.Contains(k)) b.Woken.Add(k);
        if (HelpersGiveNone && !(_bosses.TryGetValue(k, out var form) && form.Script.ShowBar)) _noExperience.Add(k);
    }

    /// <summary>What a boss calls gives no experience, whatever its skill's flags say: recorded on the official server, 28 Dec, 1.0.1
    /// (184 deaths without any, the called ones of every boss of Act 1 among them). What they drop was not compared.
    /// <c>Game_POE2_BOSS_HELPERS_NONE=0</c>: only by the flags, as until then.</summary>
    public static bool HelpersGiveNone { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_HELPERS_NONE") != "0";
    private readonly HashSet<int> _noExperience = [];

    private bool BossTakesNone(int i, double now) => _daemons.Contains(i) || _onBalconies.Contains(i) || _hidden.Contains(i) || BossUntargetable(i, now) || SpiritHides(i);

    // Damage on a boss before it lands (from DamageMonster): none while it is untargetable or dormant, and not past the
    // next phase's threshold before that phase is entered.
    private int BossAdjustDamage(int i, int damage, double now)
    {
        // A boss's daemon takes none (InvisibleFire.ot: base_cannot_be_damaged = 1).
        if (_daemons.Contains(i) || _onBalconies.Contains(i) || _hidden.Contains(i) || MonsterImmune(i, now) || SpiritHides(i)) return 0;
        if (!_bosses.TryGetValue(i, out var b)) return damage;
        if (now < b.UntargetableUntil) return 0;   // first: a form that gave way stays out of the fight after its end too
        if (b.Dead) return damage;
        if (CrowbellTakes(i, damage, now) is int taken) return taken;
        for (int next = b.PendingPhase ?? b.Phase + 1; next < b.Script.Phases.Count; next++)
        {
            var phase = b.Script.Phases[next];
            if (phase.PartnerDies is not null) continue;
            int floor = FloorOf(b, next);
            if (_monsterLife[i] - damage > floor) break;
            if (b.PendingPhase is null && phase.OnReached is { } reached) { var ctx = Context(i); Schedule(now, t => MonsterAlive(i) ? reached(ctx, t) : []); }
            b.PendingPhase ??= next;
            if (HoldsAt(phase)) damage = Math.Max(0, _monsterLife[i] - Math.Max(1, floor));
            if (PhaseFlow && phase.IsChange && i < _monsterStates.Length && MayCut(i, b, now)) _monsterStates[i].NextDecision = Math.Min(_monsterStates[i].NextDecision, now);
            if (!PhaseFlow || phase.IsChange) break;
        }
        if (b.Script.CannotDie && damage >= _monsterLife[i])
        {
            b.Beaten = true;
            damage = _monsterLife[i] - 1;
        }
        return damage;
    }

    // Whether a phase holds him at its threshold and may cut his action short (BossPhasePoe2.IsChange): a step that only adds moves does neither.
    private bool HoldsAt(BossPhasePoe2 phase) => phase.HoldAtThreshold && (!PhaseFlow || phase.IsChange);

    /// <summary>Whether a phase that is no real change lets hits through, a real one cuts the boss's action short instead of waiting for its
    /// end, and a boss takes no damage in his entrance (env <c>Game_POE2_BOSS_PHASE_FLOW=0</c>: as before 2026-12-27, held at every
    /// threshold until his action is over).</summary>
    public static bool PhaseFlowDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_PHASE_FLOW") != "0";

    /// <summary>Whether a phase that starts nothing of its own costs him no turn (env <c>Game_POE2_PHASE_NO_TURN</c>, on unless "0": then he stands for
    /// 0.13 to 0.38 s). Recorded on the official server, 28 Dec, 1.0.1: 0.00 to 0.03 s between two of his actions, also over a threshold (Beira, the Rust King).</summary>
    public static bool PhaseTakesNoTurn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PHASE_NO_TURN") != "0";

    /// <summary>Whether a move he only walks to is chosen anew when his life passes a threshold (env <c>Game_POE2_PHASE_CHOOSES_ANEW</c>, on unless "0": he keeps to
    /// it when the new phase has it too). Recorded on the official server, 28 Dec, 1.0.1, t 390.42 to 391.67: the Miller walked, passed 80 % on the way, and the
    /// phase's own call was his next action.</summary>
    public static bool PhaseChoosesAnew { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PHASE_CHOOSES_ANEW") != "0";

    /// <summary>This session's <see cref="PhaseFlowDefault"/>.</summary>
    public bool PhaseFlow { get; set; } = PhaseFlowDefault;

    // Whether the change may cut short what the boss does now. Not one with a clip of his own (PlaysItsAction), not while he is stunned or
    // changes already, nor in a leap, a teleport or a charge: the two sides would leave him at two places. (A clip's own moves stop
    // where the server has followed them to.)
    private bool MayCut(int i, BossState b, double now) =>
        PhaseFlow && !(b.PendingPhase is int next && PlaysItsAction(i, b.Script.Phases[next])) && b.Current is { Body: null } && now >= b.ChangingUntil && PoiseOf(i).StunnedUntil <= now
        && _monsterStates[i].ClipMove is not { Done: false, Move: Poe2TableCharge };

    // Whether the phase begins with a clip of his, told by a 0x1c8. The client never cut a monster's action for one (every record of 2026-12-27: the
    // Crowbell's swipe, the Miller's combo and trample, the Executioner's slam and taunt, the King's shot all ran out first); it plays the new one late or
    // drops it. So the change waits until he has finished, held at the threshold. (our client, 19:05:49: the Executioner's change to two hands
    // was sent 1.46 s before his axe was down; the slam after it came too early, by then she was far off and the client walked him 37 cells to her.)
    private bool PlaysItsAction(int i, BossPhasePoe2 phase) =>
        phase.EnterEffect is not null || BossBasicActionsPoe2.ForPhase(_monsters[i].VarietyId, phase, CreationStance(i)) is not null;

    // The phases whose thresholds his life has passed, one after the other as far as the first real change. One without a clip of its own that keeps him
    // busy ends the action in progress and the hits still to come of it; a step, or one that does not, leaves him to finish it (one with a clip: MayCut).
    private List<byte[]> EnterPhases(int i, BossState b, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        var sent = new List<byte[]>();
        while (b.PendingPhase is int next)
        {
            bool change = !PhaseFlow || b.Script.Phases[next].IsChange;
            var (cast, free, decides) = (b.Current, s.FreeAt, s.NextDecision);
            bool cuts = change && now < free;
            var carried = s.ClipMove;
            if (cuts) (b.Current, s.FreeAt) = (null, now);
            sent.AddRange(EnterPhase(i, b, next, at, player, now));
            if (cuts && s.FreeAt <= now && b.Kneel is null) (b.Current, s.FreeAt, s.NextDecision) = (cast, free, Math.Max(decides, free));
            else if (cuts)
            {
                if (cast is not null) cast.CutAt = now;
                b.Cuts++;
                b.Approach = null;
                s.Hit = null;
                if (s.ClipMove is { Done: false } && s.ClipMove == carried) (s.ClipMove, b.MayDiffer) = (null, true);
                ChainCut(i, now);
            }
            if (PhaseChoosesAnew) b.Approach = null;
            if (b.PendingPhase is not null) break;     // (a kneel first)
            if (change) { b.ChangingUntil = s.FreeAt; break; }
            int after = next + 1;
            if (after < b.Script.Phases.Count && b.Script.Phases[after].PartnerDies is null && _monsterLife[i] <= FloorOf(b, after)) b.PendingPhase = after;
        }
        return sent;
    }

    // The phase that the death of the other boss of his fight brings (BossPhasePoe2.PartnerDies), or null: also after a reset, with that one still dead.
    private int? PartnerPhase(BossState b)
    {
        for (int next = b.Phase + 1; next < b.Script.Phases.Count; next++)
            if (b.Script.Phases[next].PartnerDies is { } partner
                && _bosses.Any(o => o.Value.Dead && _monsters[o.Key].VarietyId.StartsWith(partner, StringComparison.OrdinalIgnoreCase))) return next;
        return null;
    }

    private static int FloorOf(BossState b, int phase) => (int)Math.Ceiling(b.Script.Phases[phase].EnterBelow * Math.Max(1, (int)b.Object.Life));

    /// <summary>Whether the i-th boss is out of the fight's damage now: in his entrance, a change, a flight (tests).</summary>
    public bool BossUnhurt(int i, double now) { lock (_lock) return BossTakesNone(i, now); }

    // The cast whose scheduled part runs now (the context's Schedule): one cut short before its last hit was due deals nothing more.
    private BossMoveCastPoe2? _castRunning;
    private bool _inSchedule;

    internal BossMoveCastPoe2? CastOf(int i) => _inSchedule ? _castRunning : _bosses.GetValueOrDefault(i)?.Current;

    internal List<byte[]> AsPartOf(BossMoveCastPoe2? cast, Func<IEnumerable<byte[]>> run)
    {
        var outer = (_castRunning, _inSchedule);
        (_castRunning, _inSchedule) = (cast, true);
        try { return [.. run()]; }
        finally { (_castRunning, _inSchedule) = outer; }
    }

    private bool CutShort => _castRunning is { } cast && cast.CutAt < cast.LastHitAt;

    // Whether anything may be aimed at the i-th monster: it lives, is no daemon (InvisibleFire.ot: untargetable_by_monster_ai)
    // and no boss that takes no damage now: one in a transformation, beaten, or given way to its next form.
    internal bool MonsterTargetable(int i, double now) => _monsterLife[i] > 0 && !IsAway(i) && !BossTakesNone(i, now);

    // Whether a shot, a chain or a single strike may meet the i-th monster: it lives, and is no form of a boss that has given
    // way to the next or is beaten, though its object may still stand there. A boss that is away for a moment is still met.
    private bool MeetsShots(int i) => MonsterAlive(i) && !IsAway(i) && !(_bosses.TryGetValue(i, out var b) && double.IsPositiveInfinity(b.UntargetableUntil));

    private IEnumerable<byte[]> EnterPhase(int i, BossState b, int next, (int X, int Y) at, (int X, int Y) player, double now, bool struck = false)
    {
        if (!struck && Kneels(b.Script.Phases[next]))
        {
            // He kneels already, until his kneel's own end.
            if (b.Kneel is null) foreach (var m in KneelDown(i, b, next, player, now)) yield return m;
            yield break;
        }
        b.Phase = next;
        b.PendingPhase = null;
        var phase = b.Script.Phases[next];
        var ctx = Context(i);
        var s = _monsterStates[i];
        if (phase.UntargetableSeconds > 0) b.UntargetableUntil = now + phase.UntargetableSeconds;
        foreach (var (state, value) in phase.States) foreach (var m in ctx.SetState(state, value)) yield return m;
        // Struck by a ballista he changes his stance by the effect of that (BoltStrikes).
        if (!struck) foreach (var m in BossPhaseBasicAction(i, phase, next, now)) yield return m;
        if (phase.EnterEffect is { } effect)
        {
            double seconds = phase.EnterSeconds, stance = !struck && s.FreeAt > now && BossBasicActionsPoe2.ForPhase(_monsters[i].VarietyId, phase, CreationStance(i)) is { } change
                && StanceSeconds(i, change) > 0 ? s.FreeAt : now;
            if (ctx.SkillData(effect) is { } own)      // no shorter than its clip, as a move (StartMove)
                seconds = Math.Max(seconds, own.Active.StartsWith("change_to_stance", StringComparison.Ordinal) ? StanceSeconds(i, "ChangeToStance" + own.Active["change_to_stance".Length..])
                    : ClipSecondsOf(i, KeyOfSkill(i, own), seconds, s.SwingSequence));
            seconds /= MonsterActionSpeed(i, now);
            foreach (var m in ctx.Action(effect, player, now, seconds)) yield return m;
            s.FreeAt = Math.Max(s.FreeAt, stance + seconds);      // one after the other
            // The client moves him by its clip as by any other (our client: 10 cells in the Executioner's, 1h_to_2h_taunt_01; the server's
            // stayed behind, and his next action began there). The message names no object, so the clip keeps to the cell.
            if (stance <= now && ctx.SkillData(effect) is { } played && !played.Active.StartsWith("change_to_stance", StringComparison.Ordinal))
            {
                double pace = MonsterActionSpeed(i, now);
                StartClipMove(i, KeyOfSkill(i, played), at, player, (int)Math.Round(seconds * pace * 1000), NoActionSequence, pace, now);
                if (s.ClipMove is { } carried) (carried.Follows, b.MayDiffer) = (false, true);
            }
            s.NextDecision = Math.Max(s.NextDecision, s.FreeAt);
            b.ActsUntil = s.FreeAt;
            if (b.Script.Phases.SelectMany(p => p.Moves).FirstOrDefault(m => m.Effect == effect && m.CooldownSeconds > 0) is { } used) StartsCooldown(b, used, now);
        }
        if (phase.OnEnter is { } onEnter) foreach (var m in onEnter(ctx, now)) yield return m;
    }

    // Whether the hit being dealt beat the i-th monster, a boss that cannot die (from DamageMonster).
    private bool BossBeaten(int i) => _bosses.TryGetValue(i, out var b) && b is { Beaten: true, Dead: false };

    // After a hit on a monster (from DamageMonster): a boss's death, or the end of one that cannot die.
    private IEnumerable<byte[]> BossAfterDamage(int i, double now)
    {
        if (!_bosses.TryGetValue(i, out var b) || b.Dead) yield break;
        if (_monsterLife[i] > 0 && !b.Beaten)
        {
            while (b.LifeStep < b.Script.LifeSteps.Count && _monsterLife[i] <= b.Script.LifeSteps[b.LifeStep] * Math.Max(1, (int)b.Object.Life))
            {
                int step = b.LifeStep++;
                if (b.Script.OnLifeStep is { } onStep) foreach (var m in onStep(Context(i), step, now)) yield return m;
            }
            yield break;
        }
        b.Dead = true;
        b.Current = null;
        var ctx = Context(i);
        if (b.Beaten)
        {
            // Alive but out of the fight for good: no more damage, no decision, nothing it still had scheduled.
            b.UntargetableUntil = double.PositiveInfinity;
            b.Attempt++;
            var s = _monsterStates[i];
            double free = Math.Max(now, s.FreeAt);
            (s.Aggro, s.Hit, s.FreeAt, s.NextDecision) = (false, null, double.PositiveInfinity, double.PositiveInfinity);
            if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
            // Nor do his daemons fly on: what would have ended their ways is dropped with the rest.
            foreach (int k in b.Woken.Where(_daemons.Contains).ToList()) foreach (var m in ReleaseDaemon(k, now)) yield return m;
            foreach (var (state, value) in b.Script.BeatenStates) foreach (var m in ctx.SetState(state, value)) yield return m;
            if (b.Script.Flight is { } flight) TakeFlight(i, b, flight, free, now);
        }
        else foreach (var m in ctx.SetState("dead", 1)) yield return m;
        foreach (var m in CrowbellFalls(i)) yield return m;
        foreach (var m in OpenArenaDoors(i, ctx)) yield return m;
        foreach (var m in OpenStage(i)) yield return m;
        var flags = new List<string>(b.Script.KillFlags);
        if (b.Data?.KillFlag is { } kill) flags.Insert(0, kill);
        flags.AddRange(LaterBossKillFlags(i));   // wave 103: the Act 2/3 quests' kill flags
        if (flags.Count > 0 && Poe2InstanceFlags.Enabled) flags.Add(Poe2InstanceFlags.BossDefeated);
        if (flags.Count > 0) foreach (var m in SetQuestFlags(flags)) yield return m;
        foreach (var m in WaypointsOfKill(flags)) yield return m;
        if (AreaTransitionObjectPoe2.PortalExits && _area is { } here && Poe2ScriptedWays.Portals.TryGetValue(here.Id, out var portal) && flags.Contains(portal.Killed))
            DelayFlags([(portal.Flag, portal.Seconds)], now);
        foreach (var m in GuardedObeliskFreed(i)) yield return m;
        foreach (var m in OpenWays(_monsters[i].VarietyId)) yield return m;
        FightWon(i, b);
        if (Poe2BossesLate.RefillsFlasks.Contains(_monsters[i].VarietyId) && _playerLife > 0) foreach (var m in RefillFlaskCharges()) yield return m;
        OwnObjectsEnd(i, now);
        if (b.Script.OnDeath is { } onDeath) foreach (var m in onDeath(ctx, now)) yield return m;
        if (b.Script.NextVariety is { } nextVariety) foreach (var m in ctx.HandOver(now, nextVariety)) yield return m;
    }

    // A beaten boss's way out (BossScriptPoe2.Flight), from the end of the action he is in: the client plays them one by one.
    private void TakeFlight(int i, BossState b, BossFlightPoe2 flight, double free, double now)
    {
        var ctx = Context(i);
        double fall = free + (b.Phase >= flight.FromPhase ? flight.StanceSeconds : 0), gone = fall + flight.Seconds;
        ctx.Schedule(free, t => BossBasicActionsPoe2.Message(MonsterId(i), MonsterCell(i, t), flight.Stance) is { } m ? [m] : []);
        ctx.Schedule(fall, _ =>
        {
            _monsterLife[i] = 0;
            return [InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(InstanceCombatPoe2.HideMiniLifeBar, 1)]), InstanceCombatPoe2.LifeUpdate(MonsterId(i), 0)];
        });
        // Ours: his items lie there once he is gone (the client's data names no moment for them). The session may end before
        // (TakeGroundItems).
        if (!_noRewards.Contains(i) && DropContext(i, now, critical: false) is { } context) _dropsToCome[i] = context;
        ctx.Schedule(gone, t => flight.GoneStates.SelectMany(s => ctx.SetState(s.State, s.Value))
            .Concat(_dropsToCome.Remove(i, out var drops) ? DropLootNow(i, drops, t) : []).ToList());
    }

    // The boss is beaten, and with it the forms that gave way to it while alive (Count Geonor, the King in the Mists): the
    // instance does not place them again, and Resurrect at Checkpoint does not start their fight again. Such a form leaves no
    // corpse; the credit is the last form's.
    private void FightWon(int i, BossState b)
    {
        b.Dead = true;
        OnBossKilled?.Invoke(_monsters[i].Placement ?? _monsters[i].VarietyId);
        foreach (var (k, before) in _bosses.ToList())
            if (!before.Dead && before.Woken.Contains(i) && !before.Script.FightsBesideNext && string.Equals(before.Script.NextVariety, _monsters[i].VarietyId, StringComparison.OrdinalIgnoreCase))
            {
                before.Current = null;
                _monsterLife[k] = 0;
                _usedCorpses.Add(k);
                FightWon(k, before);
            }
    }

    // The fight starts again: back to the spawn, full life, phase 1, the bar and the start states as at the creation.
    private IEnumerable<byte[]> ResetBoss(int i, BossState b, double now)
    {
        var s = _monsterStates[i];
        var ctx = Context(i);
        int phaseBefore = b.OtherStance ? Math.Max(1, b.Phase) : b.Phase;
        b.OtherStance = false;
        bool leftStance = b.LeftCreationStance;
        (b.Fighting, b.Phase, b.PendingPhase, b.OutSince, b.Current, b.ChangingUntil) = (false, 0, null, double.NaN, null, double.NegativeInfinity);
        (b.UntargetableUntil, b.LeftCreationStance, b.BarAway, b.LifeStep) = (double.NegativeInfinity, false, false, 0);
        foreach (var m in EndTaper(i, b)) yield return m;
        b.Attempt++;   // what the attempt scheduled (hits, telegraphs, script steps) is dropped
        // Projectiles already in flight are advanced separately from the scheduled callbacks.
        _monsterShots.RemoveAll(shot => shot.Monster == i);
        b.Ready.Clear();
        (b.Heading, b.Turned, b.Opening) = (null, null, null);
        (b.SpeaksUntil, b.RestsUntil, b.Rested) = (double.NegativeInfinity, double.NegativeInfinity, false);
        (b.Rest, b.HeldSince) = (0, double.NaN);
        b.HeldBack.Clear();
        (b.Queued, b.Approach, b.MayDiffer, b.SettledAt) = (null, null, false, double.NegativeInfinity);   // the way he was on, and what it left
        if (b.Kneel is not null)
        {
            b.Kneel = null;
            s.NextDecision = now;
            foreach (var m in Levers(ready: false)) yield return m;
        }
        (s.Aggro, s.Hit, s.FreeAt, s.Target, s.SwingTarget, s.Grudge, s.Clock) = (false, null, now, null, null, null, null);
        foreach (var m in OpenArenaDoors(i, ctx)) yield return m;
        // The monsters the fight woke go back (removed, dormant again: the next attempt summons them afresh).
        foreach (var m in PutBackWoken(b, now)) yield return m;
        foreach (var m in BossPropsGone(i)) yield return m;
        foreach (var m in ForgetAgony(i)) yield return m;
        if (b.Away)
        {
            // One that turned into its next form is created again, as at the start.
            b.Away = false;
            b.Object = CreatedAgain(b);
            foreach (var m in WakeDormant(i, b.Spawn, now, emerge: false)) yield return m;
            s.Aggro = false;
            yield break;
        }
        if (_monsterLife[i] > 0)
        {
            if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
            s.Walk.Place(b.Spawn, now);
            yield return InstanceMovementPoe2.Teleport(MonsterId(i), b.Spawn.X, b.Spawn.Y);
            foreach (var m in EndFightEffects(i)) yield return m;   // else the lost attempt's burning goes on, and its curses
            foreach (var m in FillLife(i)) yield return m;
            foreach (var m in BossResetBasicAction(i, phaseBefore, leftStance, now)) yield return m;
        }
        // The big bar goes: BossBase.ot has no handler for boss_life_bar 0 (the client keeps the bar it showed: live
        // 2026-12-01, Beira's bar stayed after the player's death); disable_life_bar 1 runs
        // SetStaticLifeBarVisibilty( False ). Every other shared state goes back to its value at the creation (the
        // phases' states, first_aggro, door_type, the intro states); the checkpoint states stay as they are.
        foreach (var m in RestoreBossStates(i, b)) yield return m;
        foreach (var m in CrowbellAgain(i, b)) yield return m;
    }

    // A living boss's shield and life are full again.
    internal IEnumerable<byte[]> FillLife(int i)
    {
        if (_monsterLife[i] <= 0) yield break;
        foreach (var m in FillShield(i)) yield return m;
        int full = (int)BossMaxLifeOf(i);
        if (_monsterLife[i] == full) yield break;
        _monsterLife[i] = full;
        yield return InstanceCombatPoe2.LifeUpdate(MonsterId(i), full);
    }

    // A reset's states: the creation's (the server's start states; every other one back to the type's .ot default), with
    // disable_life_bar 1 and the checkpoint states as they are; one StateMachine update.
    private IEnumerable<byte[]> RestoreBossStates(int i, BossState b)
    {
        var restored = (CreatedAgain(b) with { GridX = b.Object.GridX, GridY = b.Object.GridY }).WithState("disable_life_bar", 1);
        b.Object = restored;
        int component = restored.ComponentIndex("StateMachine");
        if (component < 0 || _dormant[i] || restored.SharedStates is not { Count: > 0 }) yield break;
        yield return InstanceProgressionPoe2.ComponentUpdate(MonsterId(i), (byte)component, restored.StateMachineData());
    }

    // The boss's object as at its creation, but with what its type keeps for the character's checkpoint
    // (define_shared_checkpoint_state: BossBase.ot's "dead", and the script's own).
    private static MonsterObjectPoe2 CreatedAgain(BossState b)
    {
        var o = b.Initial;
        foreach (string state in b.Script.CheckpointStates.Prepend("dead"))
            if (b.Object.State(state) is int kept and not 0) o = o.WithState(state, kept);
        return o;
    }

    // A reset's woken monsters: they are removed (0x2fa) and kept back again, the dead ones too, or each attempt would have
    // fewer left to call (a boss that died stays dead: its kill counted); a woken boss's own state is as
    // before its fight (Count Geonor's wolf form goes back, and Geonor fights again), all of it, since the next attempt
    // creates it anew: a middle form that gave way (Tavakai, the Fallen) is otherwise still out of the fight for good and
    // created with the states that hid it.
    private IEnumerable<byte[]> PutBackWoken(BossState b, double now)
    {
        foreach (int k in b.Woken)
        {
            _monsterShots.RemoveAll(shot => shot.Monster == k);
            bool away = _bosses.TryGetValue(k, out var own) && own.Away;   // a middle form whose object is gone (LeaveFight)
            if (_dormant[k] && !away) continue;
            if (own is not null)
            {
                if (_monsterLife[k] <= 0 && !away) continue;
                foreach (var m in PutBackWoken(own, now)) yield return m;
                own.Fighting = false;   // for what still holds the old state
                _bosses[k] = NewBossState(k, own.Script, own.Attempt + 1);   // what the attempt scheduled is dropped
            }
            foreach (var m in KeepBackAgain(k, now)) yield return m;
        }
        b.Woken.Clear();
    }

    // The k-th monster goes back among the ones not called yet: dormant, its object removed unless a corpse skill took it.
    private IEnumerable<byte[]> KeepBackAgain(int k, double now)
    {
        _dormant[k] = true;
        _monsterLife[k] = 0;
        _usedCorpses.Add(k);
        _addObjects.Remove(k);   // the next call creates it with its type's states again
        ForgetMonster(k);        // its on-death skills are not done, its aggro step (AggroStepTick) comes again
        _onBalconies.Remove(k);
        _agonies.Remove(k);
        _noRewards.Remove(k);
        _noExperience.Remove(k);
        var s = _monsterStates[k];
        (s.Aggro, s.Hit, s.Target, s.SwingTarget, s.Grudge, s.Clock) = (false, null, null, null, null, null);
        if (_daemons.Remove(k)) (s.NextDecision, s.FreeAt) = (now, now);
        s.Walk.Stop(now);
        if (!_monsterGone.Contains(k)) yield return RemoveWorldObject(MonsterId(k));
    }

    // The monsters whose object the client no longer has (RemoveWorldObject: a raised or exploded corpse, one kept back again).
    private readonly HashSet<int> _monsterGone = [];

    // The monsters called by a skill that gives them no drops and no experience (Poe2Bosses.Skill.NoRewards).
    private readonly HashSet<int> _noRewards = [];

    // The monsters of a variety this fight called that lie dead, the first called first; also a part of the boss with a script of its own but no bar (the
    // Devourer's tail: recorded, each of its visits is a new object).
    private List<int> DeadSummons(BossState b, string variety) => [.. b.Woken.Where(k => !_dormant[k] && _monsterLife[k] <= 0
        && (!_bosses.TryGetValue(k, out var own) || !own.Script.ShowBar) && string.Equals(_monsters[k].VarietyId, variety, StringComparison.OrdinalIgnoreCase))];

    // Makes `count` monsters of a variety ready for the i-th boss's call, dead ones of its earlier calls where too few are left:
    // the data gives such a call no limit per fight, the pool's size only bounds how many live at once.
    internal List<byte[]> CallAgain(int i, string variety, int count, double now)
    {
        var sent = new List<byte[]>();
        if (!_bosses.TryGetValue(i, out var b)) return sent;
        foreach (int k in DeadSummons(b, variety).Take(count - DormantOf(variety).Count))
        {
            if (_bosses.TryGetValue(k, out var own)) _bosses[k] = NewBossState(k, own.Script, own.Attempt + 1);
            sent.AddRange(KeepBackAgain(k, now));
            b.Woken.Remove(k);
        }
        return sent;
    }

    internal void NoRewards(int k) => _noRewards.Add(k);

    // The i-th boss has turned into its next form (Count Geonor at his clip's remove_me): its object is removed (0x2fa)
    // and it is kept back until a reset. Hidden only, the client went on aiming at it instead of the next form in the
    // same place, also with the hidden_monster buff (live, build 27491293).
    internal IEnumerable<byte[]> LeaveFight(int i, double now)
    {
        if (!_bosses.TryGetValue(i, out var b) || b.Dead || b.Away || _dormant[i]) yield break;
        (b.Away, b.Current, b.Queued, b.Approach, b.MayDiffer) = (true, null, null, null, false);
        _dormant[i] = true;
        _monsterLife[i] = 0;
        _usedCorpses.Add(i);
        ForgetFightEffects(i);
        var s = _monsterStates[i];
        (s.Aggro, s.Hit, s.Target, s.SwingTarget, s.Grudge, s.Clock) = (false, null, null, null, null, null);
        s.Walk.Stop(now);
        yield return RemoveWorldObject(MonsterId(i));
    }

    // The boss whose fight a reset of the i-th one starts again: the first of the forms that turned into it, if any.
    private (int I, BossState Boss) FirstForm(int i, BossState b)
    {
        foreach (var (k, first) in _bosses)
            if (first.Away && !first.Dead && first.Woken.Contains(i)) return FirstForm(k, first);
        return (i, b);
    }

    // Resurrect at Checkpoint resets every live boss's fight (a kept-back one's is cleared by its waker's reset, but one
    // that turned into its next form is the start of that fight).
    private IEnumerable<byte[]> ResetBosses(double now)
    {
        foreach (var (i, b) in _bosses.ToList())
            if (!b.Dead && b.Fighting && (b.Away || !_dormant[i])) foreach (var m in ResetBoss(i, b, now)) yield return m;
    }

    // ---- What the context does -----------------------------------------------------------------------------------------

    internal List<int> DormantOf(string? variety) =>
        variety is null ? [] : [.. Enumerable.Range(0, _monsters.Count).Where(k => _dormant[k] && string.Equals(_monsters[k].VarietyId, variety, StringComparison.OrdinalIgnoreCase))];

    // Wakes the k-th dormant monster at a cell: alive at full life, created (0x2f7, its hands), aggro; its own boss state
    // when it is a boss; its Emerge unless the caller plays its entrance itself (emerge false); already in an action with acting (BornActing).
    internal IEnumerable<byte[]> WakeDormant(int k, (int X, int Y) cell, double now, bool emerge = true, ActingPoe2? acting = null)
    {
        if (k >= _monsters.Count || !_dormant[k]) yield break;
        _dormant[k] = false;
        ForgetStance(k);
        _usedCorpses.Remove(k);
        _monsterGone.Remove(k);
        var o = CurrentObject(k) with { GridX = cell.X, GridY = cell.Y };
        if (_bosses.TryGetValue(k, out var own)) { own.Object = o; own.Initial = o; own.Spawn = cell; }
        else if (ScriptFor(_monsters[k].VarietyId) is { } script)
        {
            foreach (var (state, value) in script.Intro?.StartStates ?? []) o = o.WithState(state, value);
            _bosses[k] = new BossState { Script = script, Data = BossTable.Find(_monsters[k].VarietyId), Spawn = cell, Object = o, Initial = o };
        }
        _monsterLife[k] = (int)o.Life;
        _shieldLost.Remove(k);
        var s = _monsterStates[k];
        s.Walk.Place(cell, now);
        (s.Aggro, s.NextDecision, s.FreeAt) = (true, now + DecisionSeconds, now);
        foreach (var m in FreePrisoner(k, cell, o) ?? WokenObject(k, acting is null ? o : o with { Acting = acting })) yield return m;
        if (!emerge) yield break;
        // An obelisk's soldier stands hidden for a moment first (recorded, 1.0.1: 0.29 to 0.31 s, the Rust King's own rise at once).
        if (_monsters[k].ObeliskSoldier is not null && EmergeClips)
        {
            BossBusy(k, now + ObeliskSoldierHidden + EmergeSeconds(k));
            Schedule(now + ObeliskSoldierHidden, t => _dormant[k] || !MonsterAlive(k) ? [] : Rises(t));
        }
        else foreach (var m in Rises(now)) yield return m;
        foreach (var m in WakeStance(k, now)) yield return m;
        // A fight's next form takes no damage while it rises (the Putrid Wolf, 6.8 s; the King's treant, 10.5 s), as Tavakai's later forms in their
        // change (LaterFormArrives). Inferred: hurt then, it was held at its next threshold until it had risen, every blow for nothing (film mid6).
        if (IsNextForm(k)) MakeUntargetable(k, s.FreeAt - now, now);

        // One its type hides until it rises (the Devourer's grubs); the others' Emerge as before.
        IEnumerable<byte[]> Rises(double at) => _monsters[k].Emerge is { Emerges: true } waits ? SummonedRises(k, waits, at) : WakeBasicAction(k, at);
    }

    private const double ObeliskSoldierHidden = 0.3;

    // Whether the k-th monster is the form another boss's fight goes on with, not one that joins it.
    private bool IsNextForm(int k) => _bosses.ContainsKey(k) && _bosses.Any(b => b.Key != k && !b.Value.Script.FightsBesideNext
        && string.Equals(b.Value.Script.NextVariety, _monsters[k].VarietyId, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<byte[]> WokenObject(int k, MonsterObjectPoe2 o)
    {
        _fought.Remove(k);
        yield return InstanceProtocolPoe2.CreateObject(MonsterId(k), InstanceEntities.ObjectTypeHash(_monsters[k].TypePath), CreationBlob(k, o));
        if (o.Skills is { Count: > 0 }) yield return InstanceSkillsPoe2.WeaponRecords(MonsterId(k), o.MainHandType, o.OffHandType);
    }

    internal IEnumerable<byte[]> SetBossState(int i, string state, int value)
    {
        if (!_bosses.TryGetValue(i, out var b) || b.Object.State(state) is not int old
            || old == value && b.Object.ServerSet.Contains(b.Object.SharedStates!.ToList().IndexOf(state))) yield break;   // one never set has the type's default, not 0
        b.Object = b.Object.WithState(state, value);
        int component = b.Object.ComponentIndex("StateMachine");
        if (component < 0 || _dormant[i] || CrowbellRising(i)) yield break;
        yield return InstanceProgressionPoe2.ComponentUpdate(MonsterId(i), (byte)component, b.Object.StateMachineData());
    }

    internal void MakeUntargetable(int i, double seconds, double now)
    {
        if (_bosses.TryGetValue(i, out var b)) b.UntargetableUntil = Math.Max(b.UntargetableUntil, now + seconds);
    }

    // Whether the i-th monster is a boss that takes no damage and is no target now (an intermission, a flight).
    private bool BossUntargetable(int i, double now) => _bosses.TryGetValue(i, out var b) && now < b.UntargetableUntil;

    // A use on an object as the same use at the ground of the object's cell.
    private byte[] AtTheGround(UseSkillPoe2 use, double now)
    {
        var from = Walk.Cell(now);
        return new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(use.SkillId).U16(use.Flags).U8(use.Sequence)
            .U8((byte)(use.Options & ~InstanceSkillsPoe2.TargetOption)).U32((uint)(use.X - from.X)).U32((uint)(use.Y - from.Y)).ToArray();
    }

    internal IEnumerable<byte[]> BossQuestFlags(IEnumerable<string> flags) => SetQuestFlags(flags);

    /// <summary>The flags of a boss's triggered part (S→C 0x1f9): the server's action flags and 0x10, which the reader
    /// moves to +0x3e so the Actor handler (0x14215b000) skips its "can start" check: the part runs while the boss's own
    /// action is current, as the client's GeometryTrigger action uses its part.</summary>
    public const ushort TriggeredPartFlags = MonsterActionFlags | 0x10;

    // The i-th boss runs one of its skills as a triggered part at a point (S→C 0x1f9 with a sequence of its own).
    internal byte[] BossTriggeredPart(int i, string effect, (int X, int Y) at, (int X, int Y)? start = null) =>
        InstanceSkillsPoe2.TriggeredAction(MonsterId(i), BossSkillId(i, effect), NextActionSequence(MonsterId(i)), at.X, at.Y,
            TriggeredPartFlags, start: start);

    internal byte[] BossPartAtEvent(int i, string effect, ClipEventPoe2 on, (int X, int Y) at) =>
        InstanceSkillsPoe2.TriggeredAtEvent(MonsterId(i), BossSkillId(i, effect), NextActionSequence(MonsterId(i)), on, at.X, at.Y);

    // The skill (GrantedEffects Id) whose damage types the boss hits made or scheduled now have; null: the boss's own attack.
    private string? _bossHitEffect;

    /// <summary>The skill whose hits <paramref name="run"/> makes or schedules, for <see cref="WithBossHit"/>.</summary>
    internal string? BossHitEffect => _bossHitEffect;

    /// <summary>Runs <paramref name="run"/>, whose hits are <paramref name="effect"/>'s; with a skill that deals no hit of its
    /// own (a trigger), or none, they stay the skill's that is set.</summary>
    internal List<byte[]> WithBossHit(string? effect, Func<IEnumerable<byte[]>> run)
    {
        string? outer = _bossHitEffect;
        if (HitTypes.Knows(effect)) _bossHitEffect = effect;
        try { return [.. run()]; }
        finally { _bossHitEffect = outer; }
    }

    // A boss hit on the player when it stands in the area at time t: the action hit (0x1cd from the boss) and the damage
    // (energy shield, life, the death screen). With shotSequence (a projectile skill's hit) the 0x1cd names that action's
    // first detached clone (MonsterProjectileHit), else no action (kind 0x01).
    internal IEnumerable<byte[]> BossHitPlayer(int i, Func<(int X, int Y), bool> inside, (int Min, int Max) damage, double now,
        ushort? shotSequence = null, BlowShape? shape = null, ushort? action = null, string? skill = null, byte clone = InstanceSkillsPoe2.FirstDetachedClone)
    {
        if (_playerLife <= 0 || !MonsterAlive(i) || CutShort) yield break;
        var player = Walk.Cell(now);
        if (!inside(player))
        {
            if (shape is { } missed) TraceBlow(i, skill ?? _bossHitEffect, action ?? shotSequence, missed, now, inside: false);
            yield break;
        }
        var from = MonsterCell(i, now);
        var attack = (_monsters[i].Attack ?? _monsters[i].Ranged ?? new Poe2Monsters.Attack(1, 1, 1000, 1, 0, 0)) with
        {
            MinimumDamage = damage.Min, MaximumDamage = Math.Max(damage.Min, damage.Max), Effect = _bossHitEffect,
        };
        byte angle = InstanceSkillsPoe2.HitAngle(player.X - from.X, player.Y - from.Y);
        var hit = shotSequence is ushort sequence
            ? MonsterProjectileHit(i, sequence, angle, clone)
            : InstanceSkillsPoe2.ActionHit(MonsterId(i), PlayerId, MonsterShotHitFlags, angle, sequence: null);
        var sent = HitOnPlayer(hit, DamagePlayer(Weakened(i, attack, now) with { Sequence = action ?? shotSequence }, now, i));
        TraceBlow(i, skill ?? _bossHitEffect, action ?? shotSequence, shape ?? new("shape", "other", from, 0), now, inside: true);
        foreach (var m in sent.Concat(RetaliateToAnyHit(i, now))) yield return m;
    }

    // ---- Monsters a fight woke that are no boss (a summon's adds): their states and basic actions ----------------------

    // The creation object of a woken add whose states the fight set (Beira's wolves' "raising"); a boss keeps its own.
    private readonly Dictionary<int, MonsterObjectPoe2> _addObjects = [];

    /// <summary>Sets a StateMachine shared state of the k-th monster (a boss's through <see cref="SetBossState"/>): kept for
    /// its creation blob while it is dormant, sent as a component update (0x2f9) once it is in the world. Nothing when its
    /// type lacks the state or the value is unchanged. Eager: the state is set when called.</summary>
    internal List<byte[]> SetMonsterState(int k, string state, int value)
    {
        if (_bosses.ContainsKey(k)) return [.. SetBossState(k, state, value)];
        var o = _addObjects.TryGetValue(k, out var own) ? own : _monsters[k].Object;
        if (o.State(state) is not int old || old == value && o.ServerSet.Contains(o.SharedStates!.ToList().IndexOf(state))) return [];
        o = o.WithState(state, value);
        _addObjects[k] = o;
        int component = o.ComponentIndex("StateMachine");
        if (component < 0 || _dormant[k]) return [];
        return [InstanceProgressionPoe2.ComponentUpdate(MonsterId(k), (byte)component, o.StateMachineData())];
    }

    internal void BossShoot(int i, string projectile, (int X, int Y) to, double speedCells, double widthCells, double rangeCells,
        (int Min, int Max) damage, double now, ushort? sequence = null, MonsterDot? dot = null)
    {
        if (CutShort) return;
        var from = MonsterCell(i, now);
        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) (dx, dy, length) = (0, 1, 1);
        string? effect = HitTypes.Knows(projectile) ? projectile : _bossHitEffect;
        // No speed of its own: the variety's projectile (its monster_projectile_variation's Projectiles row: Beira's
        // CarrionCroneIceSpear, 2100 units/s, CollisionRadius 2).
        Poe2MonsterVolley? volley = null;
        if (speedCells <= 0 && _monsters[i].Ranged?.Projectile is { } own)
            (projectile, speedCells, widthCells, volley) = (own.Id, own.CellsPerSecond, own.Width, own.Volley is { } one ? one with { Count = 1, Distributes = false } : null);   // a script fires one per call
        // A skill whose own projectile the data names (a Soulrend) fires its whole volley, from where its clip has its contact.
        StrikePlace? contactAt = null;
        if (_bosses.TryGetValue(i, out var b) && b.Data?.Skills.FirstOrDefault(s => s.Id == projectile) is { Projectile: { } shot } skill && skill.Volley() is { } fan)
        {
            if (skill.Played is { } key && _monsters[i].Variety is not null)
                contactAt = AnimationClips.PlayedClip(Stanced(i, key), key, sequence ?? _monsterStates[i].SwingSequence, _monsters[i].Object.Model, 0)?.Clip.Strike(0);
            (projectile, speedCells, volley) = (shot.Id, fan.CellsPerSecond, fan);
        }
        var attack = new Poe2Monsters.Attack(damage.Min, Math.Max(damage.Min, damage.Max), 1000, (int)rangeCells, 0, 0,
            Projectile: new Poe2Monsters.ShotProjectile(projectile, Math.Max(1, speedCells), Math.Max(0.5, widthCells), volley)) { Effect = effect };
        // The variety's own projectile flies as the client's (Poe2MonsterVolley: its row's range, steps and touch); a
        // script's own speed and width keep the earlier line.
        // The boss's action in progress fired it (released at its telegraph's end): its hit names that action's clone; a shot of a triggered
        // action of its own (0x1f9) names that action's.
        ushort action = sequence ?? _monsterStates[i].SwingSequence;
        if (LaunchVolley(i, attack, from, to, now, action, dot: dot, contactAt: contactAt) is not null) return;
        _monsterShots.Add(new MonsterShot
        {
            Monster = i, Attack = attack, X = from.X, Y = from.Y, Ux = dx / length, Uy = dy / length, Length = rangeCells, Release = now,
            Sequence = action, Dot = dot,
        });
    }

    /// <summary>The level's places of <see cref="BossMarkerType"/> (and ...Serialized2), which a boss's burrows and leaps end at.</summary>
    public IReadOnlyList<Poe2Areas.PlacedObject> BossMarkers { get; init; } = [];
    public const string BossMarkerType = "Metadata/MiscellaneousObjects/BossTargetMarkerSerialized";

    /// <summary>Whether a placed object is one of <see cref="BossMarkers"/>: those, the middle of the Rotten Druid's swamp, and where the captured souls rise.</summary>
    public static bool IsBossMarker(string type) => type.StartsWith(BossMarkerType, StringComparison.Ordinal) || type is Act1BossScripts.SwampMarker or SoulPlace;

    internal T BossKeeps<T>(int i) where T : class, new()
    {
        if (!_bosses.TryGetValue(i, out var b)) return new T();
        if (b.Kept.Value is not T kept || b.Kept.Attempt != b.Attempt) b.Kept = (b.Attempt, kept = new T());
        return kept;
    }

    internal (string? Effect, bool Free) BossLast(int k, double now) =>
        (_bosses.GetValueOrDefault(k)?.Current?.Move.Effect, now >= _monsterStates[k].FreeAt);

    // One woken again fights as if new: no cooldown and no action of its last visit.
    internal void BossAnew(int k)
    {
        if (!_bosses.TryGetValue(k, out var b)) return;
        b.Ready.Clear();
        (b.Current, b.Queued) = (null, null);
    }

    internal double BossLifeOf(int i) => _monsterLife[i];
    internal double BossMaxLifeOf(int i) => _bosses.TryGetValue(i, out var b) ? b.Object.Life : _monsters[i].Object.Life;
    internal int BossPhaseOf(int i) => _bosses.TryGetValue(i, out var b) ? b.Phase : -1;
    internal Random BossRandom => _random;
    internal (int X, int Y) PlayerCellAt(double now) => Walk.Cell(now);
    internal Poe2Monster MonsterAt(int i) => _monsters[i];
    internal (int X, int Y) BossSpawnOf(int i) => _bosses.TryGetValue(i, out var b) ? b.Spawn : MonsterCell(i, 0);
    internal uint BossSkillId(int i, string? effect) => _bosses.TryGetValue(i, out var b) ? SkillIdOf(b, effect) : ActorSkillsPoe2.FirstSkillId;
    internal bool WalkableCell(int x, int y) => _walkable?.Invoke(x, y) ?? true;

    /// <summary>The client's reachability test (<c>0x141d1d070</c> with the size a GeometryTrigger gives it, 1:
    /// <c>0x141a0b1a9</c>, <c>0x141a0b5aa</c>, <c>0x141a0b73a</c>): every cell of the straight line between the two is
    /// walkable, both ends too.</summary>
    internal bool StraightWay((int X, int Y) from, (int X, int Y) to)
    {
        if (_walkable is null) return true;
        foreach (var (x, y) in ClientPathfinder.Line(from, to))
            if (!_walkable(x, y)) return false;
        return true;
    }

    internal bool MonsterAliveInWorld(int k) => k >= 0 && k < _monsters.Count && !_dormant[k] && MonsterAlive(k);

    // The named event's times (ms) in the clip the i-th boss plays for one of its skills (bosses.json Animation key).
    internal int[]? BossSkillEventMs(int i, string effect, string eventName) =>
        _bosses.TryGetValue(i, out var b) && b.Data?.Skills.FirstOrDefault(s => s.Id == effect)?.Played is { } key
            ? AnimationClips.KeyEventMs(Stanced(i, key), key, eventName) : null;
    // Where on him each of these is (Poe2AnimationClips.KeyEventPlaces).
    internal IReadOnlyList<StrikePlace?>? BossSkillEventPlaces(int i, string effect, string eventName) =>
        _bosses.TryGetValue(i, out var b) && b.Data?.Skills.FirstOrDefault(s => s.Id == effect)?.Played is { } key
            ? AnimationClips.KeyEventPlaces(Stanced(i, key), key, eventName) : null;
    // The named event's times (ms) in the clip the i-th boss plays for an ACT key in the stance he is in.
    internal int[]? BossKeyEventMs(int i, string key, string eventName) => AnimationClips.KeyEventMs(Stanced(i, key), key, eventName);
    // One of the i-th boss's skills (bosses.json), by GrantedEffects Id or row.
    internal World.Poe2Bosses.Skill? BossSkillData(int i, string effect) =>
        _bosses.TryGetValue(i, out var b) ? b.Data?.Skills.FirstOrDefault(s => s.Id == effect) : null;
    internal World.Poe2Bosses.Skill? BossSkillData(int i, int effectRow) =>
        _bosses.TryGetValue(i, out var b) ? b.Data?.Skills.FirstOrDefault(s => s.Effect == effectRow) : null;
    internal void BossBusy(int i, double until)
    {
        var s = _monsterStates[i];
        s.FreeAt = Math.Max(s.FreeAt, until);
        s.NextDecision = Math.Max(s.NextDecision, until);
    }
}

/// <summary>
/// What a boss script works with (<c>bosses/B0-framework.md</c>): the boss (index <see cref="Index"/>, object
/// <see cref="Id"/>), its place, life and phase, and the actions, hits, summons and states the framework sends. Hit
/// helpers schedule the hit and return nothing; the others return the messages to send now.
/// </summary>
public sealed class BossContextPoe2
{
    readonly InstanceSessionPoe2 _session;

    internal BossContextPoe2(InstanceSessionPoe2 session, int index) => (_session, Index) = (session, index);

    /// <summary>The session (helpers of other files: the grounds, BossGroundPoe2).</summary>
    internal InstanceSessionPoe2 Session => _session;

    /// <summary>The boss's index among the area's monsters.</summary>
    public int Index { get; }
    public uint Id => _session.MonsterId(Index);
    public (int X, int Y) Cell(double now) => _session.MonsterCell(Index, now);
    public (int X, int Y) PlayerCell(double now) => _session.PlayerCellAt(now);
    /// <summary>Where what it does now goes: the player's cell, or as far off along the heading it keeps.</summary>
    public (int X, int Y) StrikesAt(double now) => _session.BossStrikesAt(Index, now);
    /// <summary>The table charge it runs: whether the run has begun and whether its end plays; null without one that is followed.</summary>
    public (bool Began, bool Ending)? Charge => _session.ChargeOf(Index);
    public (int X, int Y) Spawn => _session.BossSpawnOf(Index);
    public double Life => _session.BossLifeOf(Index);
    public double MaxLife => _session.BossMaxLifeOf(Index);
    public double LifeFraction => MaxLife <= 0 ? 0 : Life / MaxLife;
    public int Phase => _session.BossPhaseOf(Index);
    public Random Random => _session.BossRandom;
    public Poe2Monster Monster => _session.MonsterAt(Index);
    public int Level => Monster.Level;
    /// <summary>One plain hit of the boss (its melee's damage range) at the boss damage scale
    /// (<see cref="Poe2Bosses.HitRescale"/>).</summary>
    public (int Min, int Max) Hit => Monster.Attack is { } a
        ? (Math.Max(1, (int)Math.Round(a.MinimumDamage * Poe2Bosses.HitRescale)), Math.Max(1, (int)Math.Round(a.MaximumDamage * Poe2Bosses.HitRescale)))
        : (1, 1);
    public bool Walkable(int x, int y) => _session.WalkableCell(x, y);

    /// <inheritdoc cref="InstanceSessionPoe2.StraightWay"/>
    public bool StraightWay((int X, int Y) from, (int X, int Y) to) => _session.StraightWay(from, to);

    /// <summary>The boss's action (0x1c8) with one of its skills (GrantedEffects Id) at a cell; it is busy for
    /// <paramref name="seconds"/>.</summary>
    public IEnumerable<byte[]> Action(string effect, (int X, int Y) at, double now, double seconds)
    {
        var from = Cell(now);
        _session.BossBusy(Index, now + seconds);
        if (SkillData(effect) is { } skill && !skill.Active.StartsWith("change_to_stance", StringComparison.Ordinal)
            && (Poe2ActionStart.NoContact(_session.AnimationClips, _session.Stanced(Index), skill.Active, skill.Effect, skill.Animation)
                ?? Poe2ActionStart.Refusal(_session.AnimationClips, _session.MonsterAt(Index).VarietyId, skill.Effect, skill.Animation, Poe2ActionStart.AnyStance)) is { } why)
        {
            Poe2ActionStart.Note($"{_session.MonsterAt(Index).VarietyId} {effect}", [why]);
            yield break;
        }
        if (_session.HaltsWalk(Index, now) is { } halt) yield return halt;
        _session.BossSpeaks(Index, effect, now);
        _session.NoteStance(Index, SkillData(effect)?.Active);
        yield return InstanceSkillsPoe2.ActionStarted(Id, from.X, from.Y, at.X, at.Y, _session.BossSkillId(Index, effect),
            InstanceSessionPoe2.MonsterActionFlags);
    }

    /// <summary>At <paramref name="at"/>: the player takes a roll of <paramref name="damage"/> when within
    /// <paramref name="radiusCells"/> of <paramref name="centre"/>.</summary>
    public IEnumerable<byte[]> HitCircle((int X, int Y) centre, double radiusCells, (int Min, int Max) damage, double at) =>
        _session.BossHitPlayer(Index, p => Dist(p, centre) <= radiusCells + InstanceSessionPoe2.AreaToPlayer, damage, at,
            shape: new("circle", "circle", centre, radiusCells + InstanceSessionPoe2.AreaToPlayer));

    /// <summary>A circle of <paramref name="effect"/>'s that lies on the ground, or is on its way to it, until it strikes at <paramref name="at"/>:
    /// <see cref="HitCircle"/> then.</summary>
    public void HitCircleLater(string effect, (int X, int Y) centre, double radiusCells, (int Min, int Max) damage, double at)
    {
        HitAs(effect, () => { Schedule(at, t => HitCircle(centre, radiusCells, damage, t)); return []; });
    }

    /// <summary>The same in a cone from <paramref name="from"/> along <paramref name="direction"/>.</summary>
    /// <paramref name="shotSequence"/>: the cone is a projectile skill's volley (<see cref="BossMoveCastPoe2.Shot"/>), whose
    /// hit names that action's detached clone.
    public IEnumerable<byte[]> HitCone((int X, int Y) from, (double X, double Y) direction, double rangeCells, double halfAngle,
        (int Min, int Max) damage, double at, ushort? shotSequence = null)
    {
        double cos = Math.Cos(halfAngle * Math.PI / 180), length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        return _session.BossHitPlayer(Index, p =>
        {
            double dx = p.X - from.X, dy = p.Y - from.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d > rangeCells + InstanceSessionPoe2.AreaToPlayer) return false;
            return d <= InstanceSessionPoe2.AreaToPlayer || length == 0 || (dx * direction.X + dy * direction.Y) / (d * length) >= cos;
        }, damage, at, shotSequence, new("shape", "cone", from, rangeCells + InstanceSessionPoe2.AreaToPlayer, Arc: 2 * halfAngle, Way: length == 0 ? default : (direction.X / length, direction.Y / length)));
    }

    /// <summary>The same on the segment <paramref name="from"/> â†’ <paramref name="to"/>, <paramref name="widthCells"/> either side.</summary>
    public IEnumerable<byte[]> HitLine((int X, int Y) from, (int X, int Y) to, double widthCells, (int Min, int Max) damage, double at) =>
        _session.BossHitPlayer(Index, p =>
        {
            double sx = to.X - from.X, sy = to.Y - from.Y, l2 = sx * sx + sy * sy;
            double t = l2 == 0 ? 0 : Math.Clamp(((p.X - from.X) * sx + (p.Y - from.Y) * sy) / l2, 0, 1);
            double cx = from.X + sx * t - p.X, cy = from.Y + sy * t - p.Y;
            return cx * cx + cy * cy <= widthCells * widthCells;
        }, damage, at, shape: new("shape", "line", from, Dist(from, to), 2 * widthCells, Way: Dist(from, to) is > 0 and var l ? ((to.X - from.X) / l, (to.Y - from.Y) / l) : default));

    /// <summary>
    /// A geometry skill's hit in the client's shape (<see cref="Poe2GeometryAttack"/>; PORTING-POE2.md, "GeometryAttack
    /// and GeometrySpell: the record and the shape"): placed at the contact <paramref name="contact"/> from the boss at
    /// <paramref name="from"/> facing <paramref name="to"/>, the player taken once at the first collection (the contact or
    /// a step of the expansion) whose shape holds the player's cell with its targeting size. False (nothing scheduled) when
    /// the skill has no shape the server tests: the caller keeps its own.
    /// </summary>
    /// <param name="rule">The skill whose damage types and block rule the hit has, when not this one.</param>
    /// <param name="contactAt">Where the contact event of the action's clip is, when known (<see cref="BossMoveCastPoe2.ContactAt"/>).</param>
    /// <param name="takes">Asked when the shape has the player: false spares him.</param>
    /// <param name="of">The cast whose own hit it is: marked when it reaches the player (<see cref="BossMoveCastPoe2.Landed"/>).</param>
    public bool HitGeometry(Poe2Bosses.Skill? skill, (int X, int Y) from, (int X, int Y) to, (int Min, int Max) damage, double contact,
        ushort? shotSequence = null, StrikePlace? contactAt = null, (int X, int Y)? start = null, bool seen = false,
        (double X, double Y)? facing = null, string? rule = null, Func<double, bool>? takes = null, BossMoveCastPoe2? of = null,
        byte clone = InstanceSkillsPoe2.FirstDetachedClone)
    {
        if (!Poe2GeometryAttack.HitsEnabled || skill?.GeometryShape is not { } geometry) return false;
        double scale = Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1;
        if (geometry.Place(from, to, scale, contactAt, start, facing) is not { } cast) return false;
        bool done = false;
        var steps = Poe2GeometryAttack.Steps(cast, _session.MonsterActionSpeed(Index, contact));
        int left = steps.Count;   // lab only: after the last step the blow has missed
        void Told(double t, double seconds, bool inside, string? result = null)
        {
            if (_session.MonsterAlive(Index)) _session.TraceBlow(Index, rule ?? skill.Id, of?.Sequence ?? shotSequence, InstanceSessionPoe2.BlowShape.Of(cast, seconds), t, inside, result);
        }
        foreach (var (seconds, band) in steps)
            Schedule(contact + seconds, t =>
            {
                left--;
                if (done || !Poe2GeometryAttack.Contains(cast, PlayerCell(t), Poe2ClientReach.Player.TargetingSize, band))
                {
                    if (!done && left == 0) Told(t, seconds, inside: false);
                    return [];
                }
                done = true;
                if (takes?.Invoke(t) == false)
                {
                    Told(t, seconds, inside: true, "spared");
                    return [];
                }
                // (A skill that deals nothing only pushes: InstanceSessionPoe2.PlayerPushes.cs.)
                var hit = damage.Max <= 0 ? _session.BossPushesPlayer(Index, skill.Id, t) : _session.WithBossHit(rule ?? skill.Id, () => _session.BossHitPlayer(Index, _ => true, damage, t, shotSequence,
                    InstanceSessionPoe2.BlowShape.Of(cast, seconds), of?.Sequence, rule ?? skill.Id, clone));
                if (of is not null && hit.Count > 0) of.Landed = true;
                return hit;
            });
        return true;
    }

    /// <summary>The hit of a cast's own skill in the client's shape, or one at each contact of its clip (<see cref="Poe2GeometryAttack.StrikesEach"/>),
    /// while the boss still acts; false when the skill has no shape the server tests.</summary>
    internal bool HitGeometry(Poe2Bosses.Skill? skill, BossMoveCastPoe2 cast, (int Min, int Max) damage)
    {
        // (With a clip that carries him or takes his aim along, from where he is and aims at the contact.)
        bool carried = _session.HitsFrom(Index, cast).Facing is not null || cast.AimFollows;
        if (cast.EachAt is null && !carried) return HitGeometry(skill, cast.From, cast.At, damage, cast.HitAt, contactAt: cast.ContactAt, of: cast);
        if (!Poe2GeometryAttack.HitsEnabled || skill?.GeometryShape is not { } geometry) return false;
        if (cast.EachAt is not { } places)
        {
            Schedule(cast.HitAt, t => { if (_session.MonsterAlive(Index)) Strike(t, cast.ContactAt); return []; });
            return true;
        }
        var goesOn = _session.StillActs(Index, cast.Start);
        for (int n = 0; n < places.Count; n++)
        {
            int blow = n;
            Schedule(cast.HitTimes[n], t =>
            {
                if (blow == 0 ? _session.MonsterAlive(Index) : goesOn(t)) Strike(t, places[blow]);
                return [];
            });
        }
        return true;

        void Strike(double t, StrikePlace? place)
        {
            var (from, to, facing) = carried ? _session.HitsFrom(Index, cast) : (cast.From, cast.At, null);
            HitGeometry(skill, from, to, damage, t, contactAt: place, start: carried ? cast.From : null, facing: facing, takes: cast.Takes(skill.Id), of: cast);
        }
    }

    /// <summary>The hit of what a cast's action fires at its aim: from the boss, or round the aim itself (<paramref name="atTarget"/>).</summary>
    internal bool HitGeometry(Poe2Bosses.Skill? skill, BossMoveCastPoe2 cast, bool atTarget, (int Min, int Max) damage)
    {
        if (!cast.AimFollows) return HitGeometry(skill, atTarget ? cast.At : cast.From, cast.At, damage, cast.HitAt);
        if (!Poe2GeometryAttack.HitsEnabled || skill?.GeometryShape is not { } geometry || geometry.Place(cast.From, cast.At) is null) return false;
        Schedule(cast.HitAt, t =>
        {
            HitGeometry(skill, atTarget ? cast.AimNow : cast.From, cast.AimNow, damage, t);
            return [];
        });
        return true;
    }

    /// <summary>A straight shot from the boss towards <paramref name="to"/>, as a monster's (wave 45): it strikes the
    /// player within its width, stops at a wall.</summary>
    public void Shoot(string projectile, (int X, int Y) to, double speedCells, double widthCells, double rangeCells,
        (int Min, int Max) damage, double now, ushort? sequence = null, MonsterDot? dot = null) =>
        _session.BossShoot(Index, projectile, to, speedCells, widthCells, rangeCells, damage, now, sequence, dot);

    /// <summary>The boss runs one of its skills (GrantedEffects Id) as a triggered action of its own (S→C 0x1f9) at
    /// <paramref name="at"/>, at the player as its target object when <paramref name="atPlayer"/>; the message to send
    /// now and the action's sequence (what a shot of it names).</summary>
    public (byte[] Message, ushort Sequence) TriggeredAction(string effect, (int X, int Y) at, bool atPlayer) =>
        _session.BossTriggeredAction(Index, effect, at, atPlayer);

    /// <summary>Wakes a dormant monster of <paramref name="variety"/> at <paramref name="cell"/> as the boss's daemon (no AI,
    /// no damage taken, no Emerge): its index and the messages, or null when none is left. With <paramref name="owner"/> it is
    /// created as that object's.</summary>
    public (int K, List<byte[]> Sent)? WakeDaemon(string variety, (int X, int Y) cell, double now, uint? owner = null, double waits = 0) =>
        _session.WakeDaemon(Index, variety, cell, now, owner, waits);

    /// <summary>How many monsters of <paramref name="variety"/> are kept back dormant (pre-placed adds not yet woken).</summary>
    public int DormantCount(string variety) => _session.DormantOf(variety).Count;

    /// <summary>The k-th daemon walks straight to <paramref name="to"/> at its variety's speed.</summary>
    public IEnumerable<byte[]> WalkDaemon(int k, (int X, int Y) to, double now) => _session.WalkDaemon(k, to, now).ToList();

    /// <summary>The k-th daemon is removed and kept back for the next use.</summary>
    public IEnumerable<byte[]> ReleaseDaemon(int k, double now) => _session.ReleaseDaemon(k, now).ToList();

    /// <summary>Where the k-th monster is at <paramref name="now"/> (the server's estimate).</summary>
    public (int X, int Y) MonsterCell(int k, double now) => _session.MonsterCell(k, now);

    /// <summary>Wakes up to <paramref name="count"/> dormant monsters of <paramref name="variety"/> (pre-placed by the
    /// Gateway from <see cref="BossScriptPoe2.Adds"/>) on walkable cells round <paramref name="around"/>. With
    /// <paramref name="onWoken"/> each woken monster (its index, the time) is handed to it in place of its Emerge. With
    /// <paramref name="again"/> the dead of the fight's earlier calls are called again when too few are left;
    /// <paramref name="skill"/> is the summoning skill, which may give its monsters no drops and no experience.</summary>
    public IEnumerable<byte[]> Summon(string variety, int count, (int X, int Y) around, double radiusCells, double now,
        Func<int, double, IEnumerable<byte[]>>? onWoken = null, bool again = false, World.Poe2Bosses.Skill? skill = null)
    {
        var sent = again ? _session.CallAgain(Index, variety, count, now) : [];
        var pool = _session.DormantOf(variety);
        for (int n = 0; n < Math.Min(count, pool.Count); n++)
        {
            double angle = (n + Random.NextDouble() * 0.5) * 2 * Math.PI / Math.Max(1, count);
            var cell = around;
            for (double r = radiusCells; r >= 0; r -= 2)
            {
                var c = ((int)Math.Round(around.X + Math.Cos(angle) * r), (int)Math.Round(around.Y + Math.Sin(angle) * r));
                if (Walkable(c.Item1, c.Item2)) { cell = c; break; }
            }
            sent.AddRange(_session.WakeDormant(pool[n], _session.StandingCell(pool[n], cell, now), now, emerge: onWoken is null));
            _session.NoteWoken(Index, pool[n]);
            if (skill?.NoRewards == true) _session.NoRewards(pool[n]);
            if (onWoken is not null) sent.AddRange(onWoken(pool[n], now));
        }
        return sent;
    }

    /// <summary>The k-th monster, one this boss woke, is removed (living or dead) and kept back for the next call.</summary>
    public IEnumerable<byte[]> KeepBack(int k, double now) => _session.KeepBackWoken(Index, k, now);

    /// <summary>A shared state of the k-th monster (a woken add's; see <see cref="InstanceSessionPoe2.SetMonsterState"/>).</summary>
    public IEnumerable<byte[]> SetMonsterState(int k, string state, int value) => _session.SetMonsterState(k, state, value);

    /// <summary>A basic action (an .ot <c>basic_action</c>: a stance change) of the k-th monster, which is busy for
    /// <paramref name="seconds"/>; nothing when its variety does not declare it.</summary>
    public IEnumerable<byte[]> BasicAction(int k, string action, double now, double seconds) =>
        _session.PlayBasicAction(k, action, now, seconds).ToList();

    /// <summary>Keeps the k-th monster from deciding until <paramref name="until"/>.</summary>
    public void MonsterBusy(int k, double until) => _session.BossBusy(k, until);

    /// <summary>Whether the k-th monster is alive and in the world.</summary>
    public bool MonsterAlive(int k) => _session.MonsterAliveInWorld(k);

    /// <summary>The times (seconds after the action's start, at the clip's own rate) of a named event of the clip the boss
    /// plays for one of its skills (GrantedEffects Id), from data/poe2/animation-clips.json; null when the data has none.</summary>
    public IReadOnlyList<double>? SkillEventSeconds(string effect, string eventName) =>
        _session.BossSkillEventMs(Index, effect, eventName) is { } ms ? [.. ms.Select(t => t / 1000.0)] : null;

    /// <summary>Where on the boss each of <see cref="SkillEventSeconds"/> is.</summary>
    public IReadOnlyList<StrikePlace?>? SkillEventPlaces(string effect, string eventName) => _session.BossSkillEventPlaces(Index, effect, eventName);

    /// <summary>One of the boss's skills (data/poe2/bosses.json), by GrantedEffects Id, or null.</summary>
    public World.Poe2Bosses.Skill? SkillData(string effect) => _session.BossSkillData(Index, effect);

    /// <summary>One of the boss's skills by GrantedEffects row (a trigger's part), or null.</summary>
    public World.Poe2Bosses.Skill? SkillData(int effectRow) => _session.BossSkillData(Index, effectRow);

    /// <summary>Creates a server object (0x2f7) of <paramref name="typePath"/> with its creation blob, removed (0x2fa)
    /// after <paramref name="seconds"/>; the message to send now.</summary>
    public byte[] CreateObject(string typePath, byte[] blob, double now, double seconds) =>
        _session.SpawnObject(typePath, blob, now, seconds).Create;

    /// <summary>The unused corpses within <paramref name="cells"/> of a cell; one's cell; one taken; one removed from the client.</summary>
    public IReadOnlyList<int> CorpsesWithin((int X, int Y) centre, double cells, double now) => _session.CorpsesWithin(centre, cells, now);
    public (int X, int Y) CorpseCell(int corpse, double now) => _session.CorpseCell(corpse, now);
    public void TakeCorpse(int corpse) => _session.TakeCorpse(corpse);
    public byte[] RemoveCorpse(int corpse) => _session.RemoveCorpse(corpse);

    /// <summary>An effect (an .ao) the server puts in the world for so many seconds.</summary>
    public byte[] ShowEffect(string ao, (int X, int Y) at, double now, double seconds) => _session.ShowEffect(ao, at, now, seconds);

    /// <summary>An object that stays in his arena until it is told to go or his fight starts over: made, in another shared state, faded out, gone.</summary>
    public (uint Id, byte[] Create) StandProp(ServerObjectPoe2 prop, double now) => _session.StandProp(Index, prop, now);
    public IEnumerable<byte[]> PropState(uint id, string state, int value) => _session.PropState(id, state, value);
    public IEnumerable<byte[]> PropStates(uint id, params (string Name, int Value)[] states) => _session.PropStates(id, states);
    public IEnumerable<byte[]> PropFades(uint id, double now, double seconds) => _session.PropFades(id, now, seconds);
    public byte[]? PropGone(uint id) => _session.PropGone(id);
    public IEnumerable<byte[]> PropBlocks(uint id, string model, double now) => _session.PropBlocks(id, model, now);
    public byte[]? PropOpens(uint id) => _session.PropOpens(id);

    /// <summary>The same for an object that goes with the boss when he dies before.</summary>
    public byte[] CreateOwnObject(string typePath, byte[] blob, double now, double seconds) => _session.SpawnOwnObject(Index, typePath, blob, now, seconds);

    /// <summary>The length (seconds) of a named clip of the k-th monster's variety (all its AOFiles agreeing), or null.</summary>
    public double? ClipSeconds(int k, string clip) =>
        _session.AnimationClips.ClipLengthMs(_session.MonsterAt(k).VarietyId, clip) is int ms ? ms / 1000.0 : null;

    /// <summary>The length (seconds) of the clip the k-th monster plays for an ACT key in the stance it is in, or null.</summary>
    public double? KeySeconds(int k, string key) =>
        _session.AnimationClips.KeyLengthMs(_session.Stanced(k, key), key) is int ms ? ms / 1000.0 : null;

    /// <summary>The seconds of a named event in the clip the boss plays for an ACT key in the stance he is in, or null.</summary>
    public IReadOnlyList<double>? KeyEventSeconds(string key, string eventName) =>
        _session.BossKeyEventMs(Index, key, eventName) is { } ms ? [.. ms.Select(t => t / 1000.0)] : null;

    /// <summary>Wakes the variety the fight continues with (<see cref="BossScriptPoe2.NextVariety"/>, or
    /// <paramref name="variety"/>) at the boss's cell.</summary>
    /// <param name="appears">Handed the woken form (its index, the time) in place of its Emerge.</param>
    public IEnumerable<byte[]> HandOver(double now, string? variety = null, Func<int, double, IEnumerable<byte[]>>? appears = null, bool? emerge = null)
    {
        var pool = _session.DormantOf(variety ?? Monster.VarietyId);
        if (pool.Count == 0) return [];
        var sent = _session.WakeDormant(pool[0], _session.StandingCell(pool[0], Cell(now), now), now, emerge ?? appears is null).ToList();
        _session.NoteWoken(Index, pool[0]);
        if (appears is not null) sent.AddRange(appears(pool[0], now));
        if (_session.ScriptFor(Monster.VarietyId)?.FightsBesideNext == true) return sent;
        sent.AddRange(_session.OpenArenaDoors(Index, this));   // the fight goes on elsewhere ("Follow Tavakai")
        return sent;
    }

    /// <summary>The boss runs one of its skills (GrantedEffects Id: a GeometryTrigger's part) as a triggered action at
    /// <paramref name="at"/> (S→C 0x1f9); the message to send now.</summary>
    public byte[] TriggeredPart(string effect, (int X, int Y) at, (int X, int Y)? start = null) => _session.BossTriggeredPart(Index, effect, at, start);

    /// <summary>The same with the clip's event that set it off (S→C 0x1fa).</summary>
    public byte[] PartAtEvent(string effect, ClipEventPoe2 on, (int X, int Y) at) => _session.BossPartAtEvent(Index, effect, on, at);

    /// <summary>He stands in another stance of his ACT from now on (S→C 0x1da).</summary>
    /// <param name="begins">An action was ordered in this frame: it is told to begin after the stance (<see cref="InstanceSessionPoe2.BeginsAfterStance"/>).</param>
    public IEnumerable<byte[]> TellStance(int stance, bool begins = false) =>
        [.. _session.TellStance(Index, stance), .. begins && InstanceSessionPoe2.BeginsAfterStance ? [InstanceSkillsPoe2.ActionBegins(_session.MonsterId(Index))] : (byte[][])[]];

    /// <summary>A StateMachine shared state of the boss (0x2f9 component update); nothing when its type lacks the state
    /// or the value is unchanged.</summary>
    public IEnumerable<byte[]> SetState(string state, int value) => _session.SetBossState(Index, state, value);

    /// <summary>Sets quest flags (saved, sent; the server objects they move are created again).</summary>
    public IEnumerable<byte[]> SetQuestFlags(params string[] flags) => _session.BossQuestFlags(flags);

    /// <summary>Runs <paramref name="run"/> at time <paramref name="at"/> (the session's scheduler), unless the fight was
    /// reset in between (a telegraph or a script step of an attempt the player's death ended does nothing). Its hits are those
    /// of the skill that scheduled it (<see cref="HitAs"/>).</summary>
    public void Schedule(double at, Func<double, IEnumerable<byte[]>> run)
    {
        int attempt = _session.BossAttempt(Index);
        string? effect = _session.BossHitEffect;
        var cast = _session.CastOf(Index);
        _session.Schedule(at, t => _session.BossAttemptLive(Index, attempt) ? _session.WithBossHit(effect, () => _session.AsPartOf(cast, () => run(t))) : []);
    }

    /// <summary>Runs <paramref name="run"/>, whose hits (scheduled ones too) have the damage types of the boss's skill
    /// <paramref name="effect"/> (GrantedEffects Id) instead of the move's: a part the move triggers.</summary>
    public IEnumerable<byte[]> HitAs(string? effect, Func<IEnumerable<byte[]>> run) => _session.WithBossHit(effect, run);

    /// <summary>The boss has turned into its next form: its object is removed (0x2fa) and it is out of the fight until a
    /// reset puts it back.</summary>
    public IEnumerable<byte[]> Leave(double now) => _session.LeaveFight(Index, now);

    /// <summary>No damage taken for <paramref name="seconds"/>.</summary>
    public void Untargetable(double seconds, double now) => _session.MakeUntargetable(Index, seconds, now);

    /// <summary>Puts the boss at another place at once (0x1dd), for one that is not seen meanwhile.</summary>
    public IEnumerable<byte[]> StandAt((int X, int Y) cell, double now) => [_session.StandBossAt(Index, cell, now)];

    /// <summary>The cooldown of its move <paramref name="effect"/> begins now.</summary>
    public void StartCooldown(string effect, double now) => _session.StartBossCooldown(Index, effect, now);

    /// <summary>The boss's shield and life are full again.</summary>
    public IEnumerable<byte[]> FillLife() => _session.FillLife(Index);

    /// <summary>What the script keeps about this fight: a new one after each reset.</summary>
    public T Keeps<T>() where T : class, new() => _session.BossKeeps<T>(Index);

    /// <summary>The points of the arena that its room places for the boss's moves (<see cref="InstanceSessionPoe2.BossMarkers"/>), those within
    /// <paramref name="cells"/> of where he stood at first; <paramref name="type"/> ends the type's name.</summary>
    public IReadOnlyList<(int X, int Y)> Markers(string type, double cells) =>
        [.. _session.BossMarkers.Where(m => m.Type.EndsWith(type, StringComparison.Ordinal) && Dist((m.X, m.Y), Spawn) <= cells).Select(m => (m.X, m.Y))];

    /// <summary>The skill the k-th monster, a boss of its own, used last since it was woken, and whether it is free again.</summary>
    public (string? Effect, bool Free) LastOf(int k, double now) => _session.BossLast(k, now);

    /// <summary>Keeps the boss from deciding until <paramref name="until"/>.</summary>
    public void Busy(double until) => _session.BossBusy(Index, until);

    static double Dist((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));
}
