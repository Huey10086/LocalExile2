using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The course of the Crowbell's fight through his three arenas (<see cref="Poe2CrowbellArena"/>; env <c>Game_POE2_CROWBELL_COURSE=0</c>: he fights on one
/// spot, as before). At 85 % of his life he ends his attack, roars and runs to the gate of the second arena, where he bangs on it until she comes; at 45 % he
/// takes his bell, breaks that gate and runs to the third. Every time, place and value here is recorded on the official server, 28 Dec, 1.0.1:
/// the first change twice, the second once.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Crowbell's arenas in this level, or null: then he has his script's phases.</summary>
    public Poe2CrowbellArena? CrowbellArena { get; init; }

    private enum CrowbellStep
    {
        Waits, Rises, First,
        EndsFirst, Roars, RunsToGate, Bangs, Rages, Second,
        EndsSecond, Calms, ToBell, TakesBell, ToDoor, BreaksDoor, RunsToEnd, Hides, Third,
    }

    private sealed class CrowbellFight
    {
        public required int Boss;
        public CrowbellStep Step;
        public double Until;
        // The run: its markers (none: straight to the goal), where to, the one he runs to now, the client's way there and when the next order is due.
        public IReadOnlyList<(int X, int Y)> Markers = [];
        public (int X, int Y) Goal, To;
        public Queue<(int X, int Y)> Way = [];
        public double NextOrder;
        public (int X, int Y)? OrderedAt;
        public bool Runs, Sprints;
        public readonly Dictionary<int, ushort> Buffs = [];
    }

    private CrowbellFight? _crowbell;

    /// <summary>Where the Crowbell is in his course (tests, the log), or null without one.</summary>
    public string? CrowbellDoes { get { lock (_lock) return _crowbell?.Step.ToString(); } }

    /// <summary>From how far he rises: she was 48.2 and 48.3 cells away.</summary>
    public const double CrowbellRisesCells = 48;
    private const double CrowbellRisesSeconds = 4.03, CrowbellRageSeconds = 2.02, CrowbellRageShown = 0.76, CrowbellBellSeconds = 3.33, CrowbellBellTaken = 1.684,
        CrowbellDoorBreaks = 0.853, CrowbellDoorSeconds = 4.02;

    // Shares of his life: where he changes, and how low he can be brought before the next arena (the stat cannot_drop_below_%_life, 3041).
    private const double CrowbellFirstChange = 0.85, CrowbellSecondChange = 0.45;

    /// <summary>What he takes of all damage while he changes: the buff kitava_heart_damage_taken, whose values are in no message. The same buff begins at
    /// 0.20 on ritual monsters (315 hits); his own 22 to 37 hits give 0.21 and 0.16 to 0.22.</summary>
    public const double CrowbellChangeTakes = 0.20;

    /// <summary>sprinting: base_movement_velocity_+% 25 (47.6 cells/s recorded, 38 x 1.25).</summary>
    private const double CrowbellRunFaster = 1.25;

    // A new order every six frames; the next marker's turn this near to the one he runs to; there; where he is hidden before the end of his second run.
    private const double CrowbellOrderSeconds = 0.198, CrowbellTurnCells = 11, CrowbellThereCells = 3, CrowbellHidesCells = 14;

    // How near she is to the gate she comes in by when it opens (148 and, just risen, 120 cells); to the second one when that opens and the first shuts behind
    // her (46 to 51); to the triggers of the second and third arena.
    private const double CrowbellGateOpens = 148, CrowbellGateShuts = 50, CrowbellMiddleCells = 52, CrowbellFinalCells = 32;

    private const ushort HiddenMonsterBuff = 152, KitavaHeartBuff = 832, PhasingBuff = 334, SprintingBuff = 4;
    private static readonly uint[] CrowbellHidden = [136, 715, 869, 1175, 5959, 6818, 6819, 17885], CrowbellSteady = [715, 1175, 6818, 6819], CrowbellPhases = [4199, 12751];
    private const uint MovementStat = 237, LifeFloorStat = 3041;

    private void ArriveCrowbell()
    {
        _crowbell = null;
        if (CrowbellArena is null || !Poe2CrowbellArena.Enabled) return;
        foreach (var (i, b) in _bosses)
            if (_monsters[i].VarietyId == Act1BossScripts.Crowbell && !b.Dead && !_dormant[i])
            {
                b.Script = RecordedBossesPoe2.Apply(_monsters[i].VarietyId, Act1BossScripts.CrowbellArenaScript);     // (no pauses, as every recorded boss)
                b.UntargetableUntil = CrowbellNever;
                _crowbell = new() { Boss = i };
                return;
            }
    }

    // (Not infinite: that is a boss who is beaten, whom shots pass.)
    private const double CrowbellNever = 1e12;

    private CrowbellFight? CrowbellOf(int i) => _crowbell is { } c && c.Boss == i ? c : null;

    // Whether the i-th monster is the Crowbell on his way between two arenas: he cannot be stunned then.
    private bool CrowbellChanges(int i) => CrowbellOf(i) is { Step: not (CrowbellStep.First or CrowbellStep.Second or CrowbellStep.Third) };

    // How much of a hit he takes, or null when he is not the Crowbell with his arenas.
    private int? CrowbellTakes(int i, int damage, double now)
    {
        if (CrowbellOf(i) is not { } c) return null;
        double most = Math.Max(1, BossMaxLifeOf(i));
        if (CrowbellChanges(i)) damage = (int)Math.Round(damage * CrowbellChangeTakes);
        int floor = (int)Math.Ceiling(most * CrowbellFloor(c.Step));
        damage = Math.Clamp(damage, 0, Math.Max(0, _monsterLife[i] - floor));
        int left = _monsterLife[i] - damage;
        if (c.Step == CrowbellStep.First && left <= most * CrowbellFirstChange || c.Step == CrowbellStep.Second && left <= most * CrowbellSecondChange)
            c.Until = Math.Min(c.Until, now);       // CrowbellTick begins the change with this tick
        return damage;
    }

    private static double CrowbellFloor(CrowbellStep step) => step switch
    {
        <= CrowbellStep.First => 0.80, <= CrowbellStep.Rages => 0.55, CrowbellStep.Second => 0.35, <= CrowbellStep.RunsToEnd => 0.05, _ => 0,
    };

    private IEnumerable<byte[]> CrowbellTick(double now)
    {
        if (_crowbell is not { } c || CrowbellArena is not { } arena || !_bosses.TryGetValue(c.Boss, out var b) || b.Dead || _pausedAt is not null || _playerLife <= 0) yield break;
        var (i, player) = (c.Boss, Walk.Cell(now));
        foreach (var m in CrowbellEntrance(c, arena, player)) yield return m;
        if (c.Runs) foreach (var m in CrowbellRuns(c, now)) yield return m;
        var s = _monsterStates[i];
        var ctx = Context(i);
        switch (c.Step)
        {
            case CrowbellStep.Waits when !c.Buffs.ContainsKey(HiddenMonsterBuff):
                yield return CrowbellFaces(c, CrowbellWaitsFacing, StancePhase, 3);
                foreach (var m in CrowbellHides(c, b)) yield return m;
                break;
            case CrowbellStep.Rises when now >= c.Until:
                (c.Step, c.Until) = (CrowbellStep.First, double.PositiveInfinity);
                foreach (var m in CrowbellShown(c, b)) yield return m;
                foreach (var m in ctx.SetState("hiddenz", 0)) yield return m;      // with the states set meanwhile: the bar, first_aggro
                yield return CrowbellStats((LifeFloorStat, 80));
                foreach (var m in BeginTaper(i, b, now)) yield return m;     // recorded: 4.03 s after the order, with his first attack's
                break;
            case CrowbellStep.First or CrowbellStep.Second when now >= c.Until:
                bool second = c.Step == CrowbellStep.Second;
                foreach (var m in CrowbellBeginsChange(c, second ? 5 : 55)) yield return m;
                if (second)
                {
                    foreach (var m in ctx.SetState("second_arena_complete", 1)) yield return m;
                    foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate2, "open", 2, shut: false)) yield return m;
                }
                c.Step = second ? CrowbellStep.EndsSecond : CrowbellStep.EndsFirst;
                break;
            case CrowbellStep.EndsFirst when now >= s.FreeAt:
                c.Step = CrowbellStep.Roars;
                foreach (var m in CrowbellActs(c, "Emerge2", 2.0, now)) yield return m;
                break;
            case CrowbellStep.Roars when now >= s.FreeAt:
                c.Step = CrowbellStep.RunsToGate;
                // (Ours: open already for one who came through it. She may be here without that, by a portal she left; his way must not be shut.)
                if (CrowbellPart(Poe2CrowbellArena.Gate2)?.State("open") == 1)
                    foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate2, "open", 2, shut: false)) yield return m;
                foreach (var m in CrowbellRunTo(c, arena.AtTheGate, arena.FirstPath, now)) yield return m;
                break;
            case CrowbellStep.RunsToGate when !c.Runs:
                c.Step = CrowbellStep.Bangs;
                foreach (var m in CrowbellActs(c, "ChangeToStance4Immediate", 0, now)) yield return m;
                yield return InstanceSkillsPoe2.SetStance(MonsterId(i), 4);
                foreach (var m in CrowbellHides(c, b)) yield return m;
                foreach (var m in ctx.SetState("hiddenz", 1)) yield return m;
                break;
            case CrowbellStep.Bangs when Distance(player, arena.MiddleTrigger) <= CrowbellMiddleCells:
                foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate2, "open", 1, shut: true)) yield return m;
                foreach (var m in ctx.SetState("first_arena_complete", 1)) yield return m;
                c.Step = CrowbellStep.Rages;
                c.Until = now + CrowbellRageSeconds;
                foreach (var m in CrowbellActs(c, "ChangeToStance2Immediate", CrowbellRageSeconds, now)) yield return m;
                ctx.Schedule(now + CrowbellRageShown, _ => ctx.SetState("enrage", 1));
                break;
            case CrowbellStep.Rages when now >= c.Until:
                foreach (var m in CrowbellShown(c, b)) yield return m;
                foreach (var m in CrowbellEndsChange(c)) yield return m;
                foreach (var m in ctx.SetState("hiddenz", 0)) yield return m;
                yield return CrowbellStats((LifeFloorStat, 35));
                CrowbellFights(c, b, CrowbellStep.Second, 1, now);
                break;
            case CrowbellStep.EndsSecond when now >= s.FreeAt:
                c.Step = CrowbellStep.Calms;
                foreach (var m in ctx.SetState("enrage", 0)) yield return m;
                foreach (var m in CrowbellActs(c, "ChangeToStance1Immediate", 1.976, now)) yield return m;
                break;
            case CrowbellStep.Calms when now >= s.FreeAt:
                c.Step = CrowbellStep.ToBell;
                foreach (var m in CrowbellRunTo(c, arena.AtTheBell, [], now)) yield return m;
                break;
            case CrowbellStep.ToBell when !c.Runs:
                c.Step = CrowbellStep.TakesBell;
                foreach (var m in CrowbellGate(Poe2CrowbellArena.Bell, "bellgrab", 1, shut: null)) yield return m;
                yield return CrowbellFaces(c, (0, 1), 0, 8);        // to the bell's frame
                foreach (var m in CrowbellActs(c, "ChangeToStance3Immediate", CrowbellBellSeconds, now)) yield return m;
                ctx.Schedule(now + CrowbellBellTaken, _ => [.. ctx.SetState("with_bell", 1), .. CrowbellGate(Poe2CrowbellArena.Bell, "bellgrab", 2, shut: null)]);
                break;
            case CrowbellStep.TakesBell when now >= s.FreeAt:
                c.Step = CrowbellStep.ToDoor;
                foreach (var m in CrowbellRunTo(c, arena.BeforeTheDoor, [], now)) yield return m;
                break;
            // (He struck from 14 cells before the marker, at the gate behind it.)
            case CrowbellStep.ToDoor when !c.Runs || Distance(MonsterCell(i, now), arena.BeforeTheDoor) <= CrowbellHidesCells:
                CrowbellStops(c, now);
                c.Step = CrowbellStep.BreaksDoor;
                BossBusy(i, now + CrowbellDoorSeconds);
                var at = MonsterCell(i, now);
                if (Poe2CrowbellArena.OwnUpdate)
                {
                    yield return CrowbellOrders(i, InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, arena.BeforeTheDoor.X, arena.BeforeTheDoor.Y,
                        BossSkillId(i, "CrowbellSmashDoor"), 0, null, NextOrderNumber(MonsterId(i)), OrderLast), DecidesPhase, 0);
                    yield return CrowbellOrders(i, InstanceSkillsPoe2.ActionBegins(MonsterId(i)), DecidesPhase, 9);
                }
                else yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, arena.BeforeTheDoor.X, arena.BeforeTheDoor.Y,
                    BossSkillId(i, "CrowbellSmashDoor"), MonsterActionFlags);
                // (With an empty header our client never began the recorded form, four fights on 29 Dec: he stood 4 s in his idle.)
                ctx.Schedule(now + CrowbellDoorBreaks, _ => CrowbellGate(Poe2CrowbellArena.Gate1, "open", 3, shut: false));
                break;
            case CrowbellStep.BreaksDoor when now >= s.FreeAt:
                c.Step = CrowbellStep.RunsToEnd;
                foreach (var m in CrowbellRunTo(c, arena.End, arena.SecondPath, now)) yield return m;
                break;
            case CrowbellStep.RunsToEnd when !c.Runs || Distance(MonsterCell(i, now), arena.End) <= CrowbellHidesCells:
                c.Step = CrowbellStep.Hides;
                foreach (var m in CrowbellEndsChange(c)) yield return m;
                foreach (var m in CrowbellHides(c, b)) yield return m;
                // To her (inferred: the recorded angle, 5.839, fits her cell within half a cell).
                if (MonsterCell(i, now) is var hides && hides != player) yield return CrowbellFaces(c, (player.X - hides.X, player.Y - hides.Y), DecidesPhase, 0);
                foreach (var m in ctx.SetState("hiddenz", 2)) yield return m;
                yield return CrowbellStats((LifeFloorStat, 0));
                break;
            case CrowbellStep.Hides when !c.Runs && Distance(player, arena.FinalTrigger) <= CrowbellFinalCells:
                foreach (var m in CrowbellGate(Poe2CrowbellArena.RootDoor, null, 2, shut: true)) yield return m;
                foreach (var m in CrowbellShown(c, b)) yield return m;
                foreach (var m in ctx.SetState("hiddenz", 0)) yield return m;
                CrowbellFights(c, b, CrowbellStep.Third, 2, now);
                break;
        }
    }

    // His decision (from BossDecide): whether the course decides for him. He begins the fight by her distance only.
    private bool CrowbellDecides(int i, (int X, int Y) at, (int X, int Y) player) =>
        CrowbellOf(i) is { } c && (c.Step == CrowbellStep.Waits ? Distance(at, player) > CrowbellRisesCells : CrowbellChanges(i) || double.IsFinite(c.Until));

    /// <summary>Whether he comes out of the ground: no state is told before the end of that (recorded: the next 0x2f9 came 4.03 s after the order). In our
    /// client the bar's state right behind the order left him standing in his next idle.</summary>
    private bool CrowbellRising(int i) => CrowbellOf(i) is { Step: CrowbellStep.Rises };

    // Recorded: his order aims at himself, flags 0x880, and has its number.
    private const ushort CrowbellRiseFlags = 0x880;

    // Where in his own update the client applies what he does, as recorded (28 Dec, 1.0.1): the rise 4443.466, the blow at the gate 4584.878, the stance 4443.500.
    private const byte DecidesPhase = 0x0a, RisesPhase = 0x10, StancePhase = 0x09;

    private static readonly (int X, int Y) CrowbellWaitsFacing = (-1, 0);

    /// <summary>He is turned (0x1df), not locked: recorded three times in his third fight (28 Dec, 1.0.1), as he waits in the ground (4556.462, 3/2 pi), as he takes the
    /// bell (4580.950, pi) and as he hides before the last arena (4596.430).</summary>
    private byte[] CrowbellFaces(CrowbellFight c, (int X, int Y) to, byte phase, ushort step) =>
        CrowbellOrders(c.Boss, InstanceMovementPoe2.Orientation(MonsterId(c.Boss), to.X, to.Y, locked: false), phase, step);

    /// <summary>A message about him, applied during his own update of the frame (before it with <see cref="Poe2CrowbellArena.OwnUpdate"/> off).</summary>
    private byte[] CrowbellOrders(int i, byte[] message, byte phase, ushort step) =>
        Poe2CrowbellArena.OwnUpdate ? InstanceSkillsPoe2.During(message, MonsterId(i), phase, step) : message;

    /// <summary>How much faster than his walk he is now: part of his speed as every slow is, so that the client is told both in one (SpeedTold).</summary>
    private double CrowbellFaster(int i) => CrowbellOf(i) is { Sprints: true } ? CrowbellRunFaster : 1;

    // His speed as a change begins or ends, noted as told: the next look at the speeds does not take it back.
    private (uint Key, int Value)[] CrowbellSpeed(CrowbellFight c, bool sprints, double now)
    {
        c.Sprints = sprints;
        if (!SpeedTold) return [(MovementStat, sprints ? (int)Math.Round((CrowbellRunFaster - 1) * 10000) : 0)];
        return SpeedList(_speedTold[c.Boss] = MonsterSpeedNow(c.Boss, now));
    }

    // The start of his fight (from BossIntroStanceChange): he comes out of the ground.
    private IEnumerable<byte[]> CrowbellRises(CrowbellFight c, BossState b, double now)
    {
        (c.Step, c.Until) = (CrowbellStep.Rises, now + CrowbellRisesSeconds);
        var (reborn, hides) = CrowbellReborn(c, now);        // before his stance is noted as changed: he is made anew in the one he waits in
        // The order itself is the recorded one; what goes before it (a walk's end) stays.
        foreach (var m in CrowbellActs(c, "ChangeToStance1Immediate", CrowbellRisesSeconds, now).ToList().SkipLast(1)) yield return m;
        var at = MonsterCell(c.Boss, now);
        foreach (var m in reborn) yield return m;
        if (reborn.Count == 0) yield return CrowbellOrders(c.Boss, InstanceSkillsPoe2.ActionStarted(MonsterId(c.Boss), at.X, at.Y, at.X, at.Y, BossBasicActionsPoe2.SkillId("ChangeToStance1Immediate")!.Value,
            CrowbellRiseFlags, MonsterId(c.Boss), NextOrderNumber(MonsterId(c.Boss)), OrderLast), RisesPhase, 0);
        if (reborn.Count == 0) yield return CrowbellOrders(c.Boss, InstanceSkillsPoe2.ActionBegins(MonsterId(c.Boss)), RisesPhase, 6);
        uint id = MonsterId(c.Boss);
        // Recorded: the stance one frame behind it. What he lost with the object waits for that frame, too: officially nothing is said of an object in the frame it is made in.
        Context(c.Boss).Schedule(now + FrameMs / 1000.0, _ => [CrowbellOrders(c.Boss, InstanceSkillsPoe2.SetStance(id, 1), StancePhase, 2), .. hides.SelectMany(row => CrowbellBuff(c, row, true))]);
        b.LeftCreationStance = true;
        IntroCarries(c.Boss, b, MonsterCell(c.Boss, now), CrowbellRisesSeconds, now);
    }

    // Taken away and made again at once, where he is and hidden as he was, already in his rise: our client ends the ordered one in the frame it begins in
    // (Poe2CrowbellArena.RebornRising). Empty: he is to be ordered. Hides: the buffs that went with the object.
    private (List<byte[]> Sent, List<ushort> Hides) CrowbellReborn(CrowbellFight c, double now)
    {
        var at = MonsterCell(c.Boss, now);
        if (!Poe2CrowbellArena.RebornRising || BornActing(c.Boss, at, BossBasicActionsPoe2.SkillId("ChangeToStance1Immediate"), ActingPoe2.ChangeToStance1Row) is not { } rise) return ([], []);
        List<byte[]> sent = [InstanceProtocolPoe2.RemoveObject(MonsterId(c.Boss))];
        ForgetMonster(c.Boss);
        _speedTold.Remove(c.Boss);
        sent.AddRange(MonsterCreated(c.Boss, CurrentObject(c.Boss) with { GridX = at.X, GridY = at.Y, Acting = rise, Rotation = (float)(Math.Atan2(CrowbellWaitsFacing.Y, CrowbellWaitsFacing.X) + Math.PI / 2) }));
        var hides = c.Buffs.Keys.Select(k => (ushort)k).ToList();
        c.Buffs.Clear();
        return (sent, hides);
    }

    // The gates while she comes: the first opens for her and shuts behind her as the second opens.
    private IEnumerable<byte[]> CrowbellEntrance(CrowbellFight c, Poe2CrowbellArena arena, (int X, int Y) player)
    {
        if (c.Step > CrowbellStep.First) yield break;
        int? first = CrowbellPart(Poe2CrowbellArena.Gate1)?.State("open"), second = CrowbellPart(Poe2CrowbellArena.Gate2)?.State("open");
        if (first is 0 && Distance(player, arena.FirstGate) <= CrowbellGateOpens)
            foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate1, "open", 1, shut: false)) yield return m;
        else if (second is not 2 && first is not 0 && Distance(player, arena.SecondGate) <= CrowbellGateShuts)
        {
            foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate1, "open", 2, shut: true)) yield return m;
            foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate2, "open", 2, shut: false)) yield return m;
        }
    }

    private ServerObjectPoe2? CrowbellPart(string type) => _objects.FirstOrDefault(o => string.Equals(o.TypePath, type, StringComparison.OrdinalIgnoreCase));

    // A part of the arena in another state (null: its Transitionable), its ground shut or open on both sides (null: it closes none).
    private List<byte[]> CrowbellGate(string type, string? state, int value, bool? shut)
    {
        var sent = new List<byte[]>();
        for (int o = 0; o < _objects.Length; o++)
        {
            if (!string.Equals(_objects[o].TypePath, type, StringComparison.OrdinalIgnoreCase)) continue;
            var before = _objects[o];
            var after = state is null ? before with { TransitionState = (byte)value } : before.WithState(state, value);
            // A gate whose ground the server does not know stays open on the client too: both sides agree.
            var grounds = DoorGrounds.Where(g => string.Equals(g.Door, type, StringComparison.OrdinalIgnoreCase)).ToList();
            if (shut is { } closes && grounds.Count > 0)
            {
                foreach (var g in grounds) if (closes) g.Shut(); else g.Open();
                if (before.Shut != closes) sent.Add(ChestObjectPoe2.BlockageMessage(ServerObjectId(o), closes));
                after = after with { Shut = closes };
            }
            _objects[o] = after;
            sent.AddRange(InPlaceUpdates(o, before, after));
        }
        return sent;
    }

    private byte[] CrowbellStats(params (uint Key, int Value)[] stats) => InstanceCombatPoe2.StatsUpdate(MonsterId(_crowbell!.Boss), stats);

    private IEnumerable<byte[]> CrowbellBuff(CrowbellFight c, ushort row, bool on)
    {
        uint id = MonsterId(c.Boss);
        if (!on) { if (c.Buffs.Remove(row, out ushort old)) yield return InstanceBuffsPoe2.RemoveBuff(id, old); }
        else if (!c.Buffs.ContainsKey(row)) yield return InstanceBuffsPoe2.AddBuff(id, c.Buffs[row] = NextBuffInstance(id), row);
    }

    private IEnumerable<byte[]> CrowbellBeginsChange(CrowbellFight c, int floor)
    {
        if (_monsterStates[c.Boss].Walk.Stop(observationTime) is { } stop) yield return SendWalk(MonsterId(c.Boss), _monsterStates[c.Boss].Walk, stop, observationTime);
        foreach (var m in EndFightEffects(c.Boss)) yield return m;      // his ailments and the stun bar
        yield return CrowbellStats([.. CrowbellSteady.Select(k => (k, 1))]);
        yield return CrowbellStats((LifeFloorStat, floor));
        foreach (ushort row in (ushort[])[KitavaHeartBuff, PhasingBuff, SprintingBuff]) foreach (var m in CrowbellBuff(c, row, true)) yield return m;
        yield return CrowbellStats([.. CrowbellPhases.Select(k => (k, 1)), .. CrowbellSpeed(c, true, observationTime)]);
        if (_bosses.TryGetValue(c.Boss, out var b)) b.Approach = null;
        c.Until = double.PositiveInfinity;
    }

    private IEnumerable<byte[]> CrowbellEndsChange(CrowbellFight c)
    {
        foreach (ushort row in (ushort[])[KitavaHeartBuff, PhasingBuff, SprintingBuff]) foreach (var m in CrowbellBuff(c, row, false)) yield return m;
        yield return CrowbellStats([.. CrowbellPhases.Select(k => (k, 0)), .. CrowbellSpeed(c, false, observationTime)]);
    }

    private MonsterObjectPoe2 CrowbellBorn(int i, MonsterObjectPoe2 o) => Poe2CrowbellArena.BornHidden && !o.Dead && CrowbellOf(i) is { Step: CrowbellStep.Waits or CrowbellStep.Rises }
        ? o with { ExtraStats = [.. o.ExtraStats, .. CrowbellHidden.Select(k => (k, 1))] } : o;

    private IEnumerable<byte[]> CrowbellHides(CrowbellFight c, BossState b)
    {
        b.UntargetableUntil = CrowbellNever;
        foreach (var m in CrowbellBuff(c, HiddenMonsterBuff, true)) yield return m;
        yield return CrowbellStats([.. CrowbellHidden.Select(k => (k, 1))]);
    }

    private IEnumerable<byte[]> CrowbellShown(CrowbellFight c, BossState b)
    {
        b.UntargetableUntil = double.NegativeInfinity;
        foreach (var m in CrowbellBuff(c, HiddenMonsterBuff, false)) yield return m;
        yield return CrowbellStats([.. CrowbellHidden.Select(k => (k, 0))]);
    }

    private void CrowbellFights(CrowbellFight c, BossState b, CrowbellStep step, int phase, double now)
    {
        (c.Step, c.Until, b.Phase, b.PendingPhase) = (step, double.PositiveInfinity, phase, null);
        var s = _monsterStates[c.Boss];
        (s.FreeAt, s.NextDecision) = (now, now);
    }

    private IEnumerable<byte[]> CrowbellActs(CrowbellFight c, string action, double seconds, double now) => PlayBasicAction(c.Boss, action, now, seconds);

    // ---- His runs ------------------------------------------------------------------------------------------------------

    private IEnumerable<byte[]> CrowbellRunTo(CrowbellFight c, (int X, int Y) goal, IReadOnlyList<(int X, int Y)> markers, double now)
    {
        (c.Goal, c.Markers, c.Runs, c.OrderedAt) = (goal, markers, true, null);
        c.To = markers.Count == 0 ? goal : Poe2CrowbellArena.Start(markers, MonsterCell(c.Boss, now));
        return CrowbellOrders(c, now);
    }

    // An order to run to the marker: a Move of his own (0x1c8), which the client walks by itself; the server walks the client's way at his speed.
    private IEnumerable<byte[]> CrowbellOrders(CrowbellFight c, double now)
    {
        c.NextOrder = now + CrowbellOrderSeconds;
        var walk = _monsterStates[c.Boss].Walk;
        var at = MonsterCell(c.Boss, now);
        c.Way = new((walk.ClientPath?.Invoke(now, at, c.To) ?? [at, c.To]).Skip(1));
        walk.Speed = (_monsters[c.Boss].Variety?.MovementSpeed ?? 38) * MonsterSpeedScale * _monsterStates[c.Boss].SpeedRoll * MonsterMoveSpeed(c.Boss, now);
        CrowbellNextLeg(c, now, now);
        yield return InstanceSkillsPoe2.ActionStarted(MonsterId(c.Boss), at.X, at.Y, c.To.X, c.To.Y, ActorSkillsPoe2.BasicActionId(MoveActionId), 0, null, NextOrderNumber(MonsterId(c.Boss)), OrderLast);
    }

    // The next straight piece of the way, which began at `from` (the last one's end lies between two ticks).
    private void CrowbellNextLeg(CrowbellFight c, double from, double now)
    {
        var walk = _monsterStates[c.Boss].Walk;
        if (!c.Way.TryDequeue(out var next)) return;
        var (x, y) = walk.Position(now);
        double cells = Math.Sqrt((next.X - x) * (next.X - x) + (next.Y - y) * (next.Y - y));
        walk.Glide(next, now, from + cells / Math.Max(1, walk.Speed));
    }

    private IEnumerable<byte[]> CrowbellRuns(CrowbellFight c, double now)
    {
        var walk = _monsterStates[c.Boss].Walk;
        while (now >= walk.Arrive && c.Way.Count > 0) CrowbellNextLeg(c, walk.Arrive, now);
        var at = MonsterCell(c.Boss, now);
        if (Distance(at, c.Goal) <= CrowbellThereCells)
        {
            CrowbellStops(c, now);
            yield break;
        }
        if (now < c.NextOrder) yield break;
        // (Ours: he has not moved since the last order, so his way ends short of it. On to the next one, and at the last he is there: the fight must not hang.)
        bool held = c.OrderedAt == at;
        if (held && c.To == c.Goal)
        {
            CrowbellStops(c, now);
            yield break;
        }
        c.OrderedAt = at;
        if (c.To != c.Goal && (held || Distance(at, c.To) <= CrowbellTurnCells)) c.To = Poe2CrowbellArena.Next(c.Markers, c.To, c.Goal);
        foreach (var m in CrowbellOrders(c, now)) yield return m;
    }

    private void CrowbellStops(CrowbellFight c, double now)
    {
        c.Runs = false;
        c.Way.Clear();
        _monsterStates[c.Boss].Walk.Place(MonsterCell(c.Boss, now), now);
    }

    // ---- Its ends ------------------------------------------------------------------------------------------------------

    // Beaten: the last arena's state and the way out.
    private IEnumerable<byte[]> CrowbellFalls(int i)
    {
        if (CrowbellOf(i) is null) yield break;
        foreach (var m in Context(i).SetState("third_arena_complete", 1)) yield return m;
        foreach (var m in CrowbellGate(Poe2CrowbellArena.RootDoor, null, 1, shut: false)) yield return m;
    }

    // She died: he waits in his first arena again, the gates as at the start. (The official server makes a new area then; this one keeps the instance.)
    private IEnumerable<byte[]> CrowbellAgain(int i, BossState b)
    {
        if (CrowbellOf(i) is not { } c) yield break;
        foreach (var m in CrowbellEndsChange(c)) yield return m;
        c.Runs = false;
        c.Way.Clear();
        (c.Step, c.Until) = (CrowbellStep.Waits, 0);
        yield return CrowbellFaces(c, CrowbellWaitsFacing, StancePhase, 3);
        foreach (var m in CrowbellHides(c, b)) yield return m;
        foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate1, "open", 0, shut: true)) yield return m;
        foreach (var m in CrowbellGate(Poe2CrowbellArena.Gate2, "open", 1, shut: true)) yield return m;
        foreach (var m in CrowbellGate(Poe2CrowbellArena.RootDoor, null, 1, shut: false)) yield return m;
        foreach (var m in CrowbellGate(Poe2CrowbellArena.Bell, "bellgrab", 0, shut: null)) yield return m;
    }
}
