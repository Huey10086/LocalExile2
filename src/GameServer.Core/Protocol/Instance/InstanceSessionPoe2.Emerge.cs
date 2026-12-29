using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters that wait hidden and emerge when the player comes near (PORTING-POE2.md, wave 80; the data:
/// <see cref="Poe2MonsterEmerge"/>). The creation blob already puts them in their waiting state (Transitionable 1, shared
/// states 0), whose client script hides them (the Mud Burrow's larvae on the ceiling, invisible) or freezes them (the
/// ranged larvae in their burrow). Until now the server never started their emerge, so the client showed them only
/// when their first attack replaced the paused clip: they "spawned out of nowhere".
/// <list type="bullet">
/// <item>While a <b>hidden</b> one waits it counts as dead everywhere (no AI, no target, no hit, not a corpse), as a
/// boss's dormant add; a <b>lurking</b> one (visible, frozen) can be hit and rises when hit or aggroed.</item>
/// <item>It rises when the player comes within <see cref="Poe2MonsterEmerge.RiseCells"/>: S→C 0x1c8 starts its emerge
/// basic action in place (the client's <c>on_start_Emerge</c> shows it and plays the .act's Emerge clip), then the
/// component update 0x2f9 steps its Transitionable to 2 (reader 0x142190700 on build 26744644: it walks the state up one
/// at a time and runs each step's on_transition) or sets its waiting state to 1. It is busy for the clip, then fights
/// as any other.</item>
/// <item>"Aggro" varieties (no emerge; the Lumbering Drowned, the Quill Crabs …) get the Transitionable step to 2 when
/// they first aggro: their on_transition plays their aggro sound.</item>
/// </list>
/// A boss rises when its fight starts (<see cref="BossRise"/>). <c>Game_POE2_EMERGE=0</c> turns all of it off (the Gateway leaves the
/// entries out).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private enum EmergePhase : byte { None, Waiting, Risen }

    private EmergePhase[] _emerge = [];
    private bool[] _aggroStepped = [];

    /// <summary>Whether the i-th monster still waits to emerge.</summary>
    public bool IsWaitingToEmerge(int i) { lock (_lock) return i >= 0 && i < _emerge.Length && _emerge[i] == EmergePhase.Waiting; }

    /// <summary>Whether the i-th monster has emerged.</summary>
    public bool HasEmerged(int i) { lock (_lock) return i >= 0 && i < _emerge.Length && _emerge[i] == EmergePhase.Risen; }

    private bool WaitingToEmerge(int i) => i < _emerge.Length && _emerge[i] == EmergePhase.Waiting;

    // Whether the i-th monster is not in the world yet: its spawner has not let it out (World.Poe2RoomSpawners).
    private bool InItsSpawner(int i) => _monsters[i].ComesAfter is not null && (i >= _emerge.Length || _emerge[i] == EmergePhase.Waiting);

    // When one that its spawner has been told to let out comes.
    private readonly Dictionary<int, double> _comesOutAt = [];

    /// <summary>A monster that waits to emerge is in the way of all who walk, as in the client (env <c>Game_POE2_HIDDEN_BODIES</c>, on unless "0"): its
    /// object is there from the start with all its life (read from the client: animation 1376, WeaversTrap), its .ot only stops drawing it, and
    /// Monster.ot is blocking. Before, the server led monsters through the Mud Burrow's buried grubs; the client stopped them at 36 cells squared from one
    /// (our client: two at 221,1077) and the two went apart up to 35 cells.</summary>
    public static bool HiddenBodies { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIDDEN_BODIES") != "0";

    // Of the 477 kinds that wait, those whose .ot has blocking = false.
    private static readonly string[] WaitWithoutBody = ["Metadata/Monsters/MineBat/MineBatDesertCave", "Metadata/Monsters/HyenaMonster/HyenaCentaurSpear",
        "Metadata/Monsters/LeagueAbyss/Pit/CorpseStrider/CorpseStrider"];

    private readonly HashSet<int> _waitsWithoutBody = [];

    // Whether the j-th monster stands in the way at `t`: a living one, or one that waits to emerge.
    private bool InTheWay(int j, double t) => !_dormant[j] && _monsterStates[j].HasBody(t)
        && (WaitingToEmerge(j) ? HiddenBodies && !_waitsWithoutBody.Contains(j) : _monsterLife[j] > 0);

    // On entering the world, after the bosses are known: every emerge monster that is not a boss or a boss's kept-back
    // add waits; a hidden one counts as dead (and as a used corpse) until it rises.
    private void ArriveEmerge()
    {
        _emerge = new EmergePhase[_monsters.Count];
        _aggroStepped = new bool[_monsters.Count];
        for (int i = 0; i < _monsters.Count; i++) AwaitEmerge(i);
    }

    private void AwaitEmerge(int i)
    {
        if (_monsters[i].Emerge is not { Emerges: true } e || _bosses.ContainsKey(i) || _dormant[i] || _monsterLife[i] <= 0) return;
        _emerge[i] = EmergePhase.Waiting;
        _comesOutAt.Remove(i);
        if (_monsters[i].ComesAfter is not null || WaitWithoutBody.Any(k => _monsters[i].VarietyId.StartsWith(k, StringComparison.OrdinalIgnoreCase))) _waitsWithoutBody.Add(i);
        if (e.Hidden) { _monsterLife[i] = 0; _usedCorpses.Add(i); }
        if (_monsters[i].WaitStance is { } wait) _stances[_monsters[i]] = (wait.Name, null);
    }

    // Each tick, before the monsters decide: the waiting monsters the player has come near (or a lurking one that was hit)
    // rise.
    private IEnumerable<byte[]> EmergeTick((int X, int Y) player, double now)
    {
        for (int i = 0; i < _emerge.Length; i++)
        {
            if (_emerge[i] != EmergePhase.Waiting || IsAway(i)) continue;
            var e = _monsters[i].Emerge!;
            var s = _monsterStates[i];
            // A pose ends when it notices her (InstanceSessionPoe2.Stances.cs: WaitEnds); one of a spawner at its own distance.
            int? within = _monsters[i].RisesAt ?? (e.Via == Poe2MonsterEmerge.ViaPose ? null : Poe2MonsterEmerge.RiseCells);
            double far = Distance(MonsterCell(i, now), player);
            bool begun = now >= s.NextDecision - Stagger(i);
            bool near = begun && _playerLife > 0 && (within is int cells ? far <= cells : WaitEnds(i, far, now));
            bool provoked = !e.Hidden && (_monsters[i].RisesAt is null ? s.Aggro : _monsterLife[i] < _monsters[i].Object.Life);
            // Not before the monsters act (ArrivalSeconds after entering, moved on by pauses: its first decision).
            if (_comesOutAt.TryGetValue(i, out double comes) ? now < comes : !begun || !near && !provoked) continue;
            if (_monsters[i].ComesAfter is { AtMost: > 0 } after && _comesOutAt.TryAdd(i, now + after.AtLeast + _random.NextDouble() * (after.AtMost - after.AtLeast))) continue;
            foreach (var m in Rise(i, e, now)) yield return m;
        }
    }

    // Each tick, after the monsters decide: the aggro varieties that have aggroed step their Transitionable, once.
    private IEnumerable<byte[]> AggroStepTick()
    {
        for (int i = 0; i < _emerge.Length; i++)
        {
            if (_emerge[i] != EmergePhase.None || _aggroStepped[i] || _monsters[i].Emerge is not { Via: Poe2MonsterEmerge.ViaAggro }
                || _monsterLife[i] <= 0 || !_monsterStates[i].Aggro || TransitionUpdate(i) is not { } step) continue;
            _aggroStepped[i] = true;
            yield return step;
        }
    }

    // The rise: the emerge action in place (0x1c8), then the Transitionable at 2 or the waiting state at 1 (0x2f9); the
    // monster is alive and aggroed but busy for its clip.
    private IEnumerable<byte[]> Rise(int i, Poe2MonsterEmerge.Entry e, double now)
    {
        _emerge[i] = EmergePhase.Risen;
        if (e.Hidden)
        {
            _monsterLife[i] = (int)_monsters[i].Object.Life;
            _shieldLost.Remove(i);
            _usedCorpses.Remove(i);
        }
        var s = _monsterStates[i];
        if (_monsters[i].ComesAfter is not null)
        {
            var cell = StandingCell(i, (_monsters[i].Object.GridX, _monsters[i].Object.GridY), now);
            s.Walk.Place(cell, now);
            foreach (var m in MonsterCreated(i, CurrentObject(i) with { GridX = cell.X, GridY = cell.Y })) yield return m;
        }
        s.Aggro = true;
        var (sequence, seconds) = RiseRoll(i, e) ?? (0xffff, e.RiseSeconds);
        s.FreeAt = s.NextDecision = now + seconds;
        foreach (var m in RiseMessages(i, e, now, sequence)) yield return m;
    }

    /// <summary>Which of its emerge clips a monster rises with is drawn with its action's sequence, as in the client, and it is busy as long as that one
    /// lasts (env <c>Game_POE2_EMERGE_CLIPS</c>, on unless "0"): recorded on the official server (2026-12-27, build 1.0.1), 30 of the Devourer's 59 grubs
    /// rose in 0.6 s and 29 in 1.0 s. Before, each carried 0xffff, which draws the same one always.</summary>
    public static bool EmergeClips { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EMERGE_CLIPS") != "0";

    // Recorded there: a summoned grub lies hidden from 0.12 to 0.61 s before it rises, evenly spread, each of a wave on its own.
    private const string BuriedFirst = "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeEmergeSummoned";
    private const double BuriedAtLeast = 0.1, BuriedAtMost = 0.6;

    // Null: its clips are not known.
    private (ushort Sequence, double Seconds)? RiseRoll(int i, Poe2MonsterEmerge.Entry e)
    {
        if (!EmergeClips || e.Action is not { } action || AnimationClips.ActionSeconds(Stanced(i, action), action, 0, _monsters[i].Object.Model, 0) is null) return null;
        uint id = MonsterId(i);
        // A new monster's first is always the same number, so it is moved on by a drawn one.
        _actionSequences[id] = (ushort)((_actionSequences.GetValueOrDefault(id) + _random.Next(1024)) % 0x7ffe);
        ushort sequence = NextActionSequence(id);
        return AnimationClips.ActionSeconds(Stanced(i, action), action, sequence, _monsters[i].Object.Model, 0) is double s and > 0 ? (sequence, s) : null;
    }

    // A summoned one rises: at once, or (the grubs) after a moment under the ground.
    private IEnumerable<byte[]> SummonedRises(int k, Poe2MonsterEmerge.Entry e, double now)
    {
        var (sequence, seconds) = RiseRoll(k, e) ?? (0xffff, RiseLength(k, e));
        double up = now;
        if (EmergeClips && _monsters[k].VarietyId.StartsWith(BuriedFirst, StringComparison.OrdinalIgnoreCase)) up += BuriedAtLeast + _random.NextDouble() * (BuriedAtMost - BuriedAtLeast);
        BossBusy(k, up + seconds);
        if (up <= now) return RiseMessages(k, e, now, sequence);
        Schedule(up, t => _dormant[k] || _monsterLife[k] <= 0 ? [] : RiseMessages(k, e, t, sequence));
        return [];
    }

    private IEnumerable<byte[]> RiseMessages(int i, Poe2MonsterEmerge.Entry e, double now, ushort sequence = 0xffff)
    {
        var at = MonsterCell(i, now);
        yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, at.X, at.Y, e.ActionId, MonsterActionFlags, sequence: sequence);
        NoteStance(i, e.Action);
        if (e.Via == Poe2MonsterEmerge.ViaState && StateUpdate(i, e.State) is { } state) yield return state;
        // A pose's change is the action's own; its Transitionable plays the aggro sound.
        if ((e.Via == Poe2MonsterEmerge.ViaTransitionable || e.Via == Poe2MonsterEmerge.ViaPose && e.OnTransition) && TransitionUpdate(i) is { } step) yield return step;
    }

    // How long a boss or its add is busy rising: the ACT's clip of the action, else the entry's own estimate.
    private double RiseLength(int i, Poe2MonsterEmerge.Entry e) =>
        e.Action is { } action && AnimationClips.KeyLengthMs(Stanced(i, action), action) is int ms and > 0 ? ms / 1000.0 : e.RiseSeconds;

    // At the start of a fight: a boss its type creates hidden (the Devourer: create_untransitioned DisableRendering) rises.
    // Its Transitionable stays transitioned over a reset; a waiting state goes back to 0 with the others, so it rises again.
    private IEnumerable<byte[]> BossRise(int i, BossState b, double now)
    {
        if (_monsters[i].Emerge is not { Emerges: true } e) yield break;
        bool byState = e.Via == Poe2MonsterEmerge.ViaState;
        if (byState ? b.Object.State(e.State ?? "") != 0 : b.Risen) yield break;
        b.Risen = true;
        BossBusy(i, now + RiseLength(i, e));
        if (PhaseFlow) MakeUntargetable(i, RiseLength(i, e), now);   // (as in an entrance: ArrivesUnhurt)
        if (!byState)
        {
            foreach (var m in RiseMessages(i, e, now)) yield return m;
            yield break;
        }
        var at = MonsterCell(i, now);
        yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, at.X, at.Y, e.ActionId, MonsterActionFlags);
        foreach (var m in SetBossState(i, e.State!, 1)) yield return m;
    }

    // The component update stepping the i-th monster's Transitionable to its transitioned state (2), or null without one.
    private byte[]? TransitionUpdate(int i)
    {
        int index = _monsters[i].Object.ComponentIndex("Transitionable");
        return index < 0 ? null : InstanceProgressionPoe2.ComponentUpdate(MonsterId(i), (byte)index, [RisenTransitionState]);
    }

    // The component update setting the i-th monster's shared state to 1, or null without it.
    private byte[]? StateUpdate(int i, string? state)
    {
        var o = _monsters[i].Object;
        int index = o.ComponentIndex("StateMachine");
        if (state is null || index < 0 || o.State(state) is null) return null;
        return InstanceProgressionPoe2.ComponentUpdate(MonsterId(i), (byte)index, o.WithState(state, 1).StateMachineData());
    }

    /// <summary>The Transitionable state an emerged (or aggroed) monster is stepped to: the transitioned one (the .ot's
    /// default num_states).</summary>
    public const byte RisenTransitionState = 2;
}
