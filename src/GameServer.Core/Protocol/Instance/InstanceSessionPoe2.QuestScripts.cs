using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Act 1 quest triggers of wave 97 (the quest audit): the NPC "met" flags, quest items handed over, the NPCTalk
/// script calls the server carries out (EnableWaypoint, AreaTransitionTo, ForceInteractWithNPC) and the bosses' "seen"
/// flags (<see cref="Poe2QuestTriggers"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether an NPCTalk script's AreaTransitionTo sends the player there (the Hooded One's "Travel East" to the
    /// Vastiri Outskirts at the end of Act 1), when the area is served. On; Game_POE2_QUEST_TRAVEL=0 only activates the
    /// area's waypoint. The World panel is no way on then: MapPins shows G2_1's pin with Visited-G2_1, which only
    /// entering it sets (that it stays hidden with a lit waypoint is inferred from the camp's pin, live 2026-11-04).</summary>
    public bool QuestTravel { get; set; } = true;

    /// <summary>The area's server objects as last created for the player's flags (their states and Transitionable).</summary>
    public IReadOnlyList<ServerObjectPoe2> ServerObjects { get { lock (_lock) return [.. _objects]; } }

    // When a dialogue ends: the NPC's "met" flag (NPCs QuestFlags: Met-Renly), which gossip options need (Finn's
    // "Met-Renly") and which moves Renly from the camp gate to the forge (Poe2QuestTriggers.TransitionFlags).
    private IEnumerable<byte[]> MetNpc(uint npc)
    {
        if (ServerObjectIndex(npc) is not int i || !_objects[i].IsNpc || _quests.NpcMetFlag(_objects[i].NpcRow) is not { } met) return [];
        return SetQuestFlags([met]);
    }

    // The flags a dialogue script's Delay sets later (on the session's clock, which a pause stops: DelayIgnoringPause is the
    // scripts' other one), and the ones of the open talk, which start with its Continue.
    private readonly List<(double At, string Flag)> _delayedFlags = [];
    private IReadOnlyList<(string Flag, double Seconds)> _acceptDelayed = [];

    private static IReadOnlyList<(string Flag, double Seconds)> DelaysOf(NpcTalk talk) => [.. talk.DelayedFlags.Select(f => (f.Flag, f.Seconds))];

    private void DelayFlags(IEnumerable<(string Flag, double Seconds)> flags, double now) =>
        // One already set or waited for keeps its time.
        _delayedFlags.AddRange(flags.Where(f => !_questFlags.Contains(f.Flag) && !_delayedFlags.Any(d => d.Flag == f.Flag))
            .Select(f => (now + f.Seconds, f.Flag)).ToList());

    private IEnumerable<byte[]> DelayedFlagTick(double now)
    {
        if (_delayedFlags.Count == 0 || _pausedAt is not null) return [];
        string[] due = [.. _delayedFlags.Where(d => now >= d.At).OrderBy(d => d.At).Select(d => d.Flag)];
        _delayedFlags.RemoveAll(d => now >= d.At);
        return due.Length == 0 ? [] : SetQuestFlags(due);
    }

    // The delayed flags of options picked on an earlier visit that ended before the delay did: the option does not show
    // again (Una's song needs UnaGrimTangleOpenRoots unset), so without them the roots would stay shut for good.
    private IEnumerable<string> MissedDelayedFlags(IEnumerable<ServerObjectPoe2> objects) =>
        objects.SelectMany(o => o.Talks.Values)
            .Where(t => t.DelayedFlags.Count > 0 && t.StartFlags.Any() && t.StartFlags.All(_questFlags.Contains) && t.Spent(_questFlags))
            .SelectMany(t => t.DelayedFlags.Select(d => d.Flag))
            // The Hooded One's option opens Cedrus' next one by itself; a player who left between the two is past both.
            .Concat(_questFlags.Contains("CedrusIntroductionInterrogationSeen") ? [Poe2QuestObjects.TownDirections] : [])
            // The last stake in, and gone before the Hooded One was released.
            .Concat(Poe2QuestObjects.AfterUse(_questFlags) is { Count: > 0 } released ? [.. released, Poe2QuestObjects.TreeWayOpen] : (string[])[])
            .Where(f => !_questFlags.Contains(f)).Distinct();

    // The quest items whose "used" flag was just set leave the main inventory, and their held flags go: a quest item
    // handed to an NPC (Una's lute, the Runed Artifacts to Renly, the Count's ring to Una). Their removals (0xde).
    private List<byte[]> DeliverQuestItems(IReadOnlyList<string> added)
    {
        var sent = new List<byte[]>();
        foreach (string flag in added)
            foreach (string itemId in _quests.QuestItemsUsedBy(flag))
            {
                if (!_itemTypes.TryGetValue(itemId, out var type)) continue;
                foreach (var entry in _mainInventory.Items.Where(e => e.Item.TypeHash == type.Hash).ToList())
                    if (_mainInventory.Remove(entry.Id) is { } removed) sent.Add(removed);
                if (_quests.QuestItemOf(itemId) is { } quest) _questFlags.Remove(quest.Held);
            }
        if (sent.Count > 0) ItemsChanged();
        return sent;
    }

    // An option's script calls, after its flags: EnableWaypoint(area) activates the area's waypoint (0x5a), and
    // AreaTransitionTo(area) sends the player there when QuestTravel is on and the area is served (0x2f1), arriving by its
    // waypoint. Not from the camp to the Vastiri Outskirts: there Act 2 begins at the dock, by the way in from Act 1
    // (QuestStates 121 "Speak to the Hooded One", 120 "Find a caravan": inferred, the script's "false" is not decoded).
    private IEnumerable<byte[]> RunTalkScript(NpcTalk talk, int npc)
    {
        foreach (var m in SetOwnStates(talk, npc)) yield return m;
        if (Poe2WoundedMan.StartsScene(talk.Script)) foreach (var m in StabSequence(npc)) yield return m;
        bool changed = false;
        foreach (string area in Poe2QuestTriggers.EnabledWaypoints(talk.Script))
            if (_quests.WaypointBit(area) is not null && _waypoints.Add(area)) changed = true;
        if (changed)
        {
            _onWaypoints?.Invoke([.. _waypoints]);
            yield return WaypointsMessage();
            foreach (var m in WaypointsCounted()) yield return m;
        }
        if (QuestTravel && LeavingTo is null && Poe2QuestTriggers.AreaTransition(talk.Script) is { } to
            && _quests.WaypointBit(to) is int bit && _quests.Waypoints[bit].Hash is var hash && hash != _area?.Hash)
        {
            if (Poe2Areas.ByHash(hash) is null) TravelRefused = NotServed(to);
            else
            {
                (LeavingTo, LeavingAtWaypoint, TravelRefused) = (hash, !(_area?.Id == "G1_town" && to == "G2_1"), null);
                yield return InstanceProtocolPoe2.ChangeArea(hash);
            }
        }
        if (TravelsToHub(talk))
            foreach (var m in ToHub()) yield return m;
        foreach (var m in DeliverBenchTools(talk)) yield return m;   // waves 102, 106: Renly takes the smithing tools back
    }

    // globals.endgame_transition.TriggerInteraction( triggerer ), Doryani's "Travel to Utzaal" on the beach: the way to the refuge
    // that his first talk opened, taken as by a click on it. Null when it is not here (the option then only talks). That the
    // official server travels at once is inferred from the script.
    private AreaTransitionObjectPoe2? EndgameWay(NpcTalk talk) =>
        QuestTravel && LeavingTo is null && _playerLife > 0 && Poe2ScriptedWays.TakesEndgameWay(talk.Script)
            ? _exits.FirstOrDefault(e => e.OpenFlag == Poe2ScriptedWays.EndgameWayFlag && e.InAreaTarget is null && e.Open(_questFlags, _openers)) : null;

    // SetStateTo( state, value ) on the NPC itself (NpcTalk.OwnStates): the state changes on the server's object and
    // goes to the client in a StateMachine component update (0x2f9, the creation layout with 0x02 per state, as the
    // checkpoints'), whose on_state_<state>_<value> scripts then run on the client: Finn in the Hunting Grounds plays
    // FinnWildLeavingHuntingGrounds and leaves (depart 1). A state the type does not define is ignored.
    private IEnumerable<byte[]> SetOwnStates(NpcTalk talk, int npc)
    {
        if (npc < 0 || npc >= _objects.Length || talk.OwnStates.Count == 0) yield break;
        var before = _objects[npc];
        foreach (var (state, value) in talk.OwnStates) _objects[npc] = _objects[npc].WithState(state, value);
        if (ReferenceEquals(before, _objects[npc]) || _objects[npc].ComponentIndex("StateMachine") is not (>= 0 and var component))
            yield break;
        yield return InstanceProgressionPoe2.ComponentUpdate(ServerObjectId(npc), (byte)component, _objects[npc].StateMachineData());
    }

    // ForceInteractWithNPC(globals.una_injured): once the dialogue has ended, the named NPC's dialogue opens (0xa3), as
    // a click opens it (the injured Hooded One hands over to Una and back while he wakes): with its next talk at once, else
    // with the options (official, 28 Dec, 1.0.1: 3 talks and the list at the end).
    private IEnumerable<byte[]> ForceInteract(NpcTalk talk)
    {
        if ((Poe2QuestTriggers.ForcedNpc(talk.Script) ?? LaterForcedNpc(talk.Script)) is not { } name) yield break;   // wave 103: Act 3's
        int i = Array.FindIndex(_objects, o => o.IsNpc && o.TypePath.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) yield break;
        (_talkingTo, _inNpcTalk, _finishFlag, _acceptFlags, _finishAfterTalk, _directTalk) = (ServerObjectId(i), false, null, [], null, false);
        _lastTalk = null;
        if (TalkGoesOn) foreach (var m in NextTalk(observationTime)) yield return m;
        else yield return InstanceNpcsPoe2.Talk(ServerObjectId(i));
    }

    // globals.X.TriggerInteraction( triggerer ), after the script's Delay: the named NPC's dialogue opens by itself (0xa3). The
    // Hooded One's confession in the caravan's shrine is told so: from its first part to its last the client keeps him
    // from being clicked (HoodedMentorReveal.ot sin_sequence_start 1 without sin_sequence_end), on a later entry too.
    // A player who left in between is met again when he comes back into the NPC's range (ours: the .ot's server part has
    // a ControlZone there, whose script no client file holds). Only one who stands: the client closes a window that opens
    // while its player walks (0xb1 53 and 63 ms after the 0xa3, 2026-12-25), and he cannot be clicked instead.
    private (int Npc, double At)? _triggeredTalk;
    private int _toldOff = -1;   // the NPC whose dialogue opened by itself and was closed: not again before the player has moved

    private void TriggerInteraction(NpcTalk talk, double now)
    {
        if (!LaterActsQuests || Poe2QuestTriggers.TriggeredInteraction(talk.Script) is not { } next) return;
        int i = Array.FindIndex(_objects, o => o.IsNpc && o.TypePath.EndsWith("/" + next.Npc, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) (_triggeredTalk, _toldOff) = ((i, now + next.Seconds), -1);
    }

    private IEnumerable<byte[]> TriggeredTalkTick(double now)
    {
        if (!LaterActsQuests || _pausedAt is not null || _talkingTo != 0) yield break;
        if (_triggeredTalk is { } waiting && now < waiting.At) yield break;
        int i = _triggeredTalk?.Npc ?? Array.FindIndex(_objects, o => o.IsNpc && Unfinished(o));
        _triggeredTalk = null;
        if (i < 0 || !_objects[i].Present(_questFlags) || !Unfinished(_objects[i])) yield break;
        var o = _objects[i];
        bool near = Poe2ClientReach.InRange(Walk.Cell(now), (o.GridX, o.GridY), 0, Poe2ClientReach.InteractionMaximum(o.InteractionSize, o.InteractionDistance),
            Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(o.InteractionSize), needsLineOfSight: false);
        bool moving = PlayerWalksNow(now);
        if (!near || moving) _toldOff = -1;
        if (!near || moving || _toldOff == i) yield break;
        (_talkingTo, _inNpcTalk, _finishFlag, _acceptFlags, _finishAfterTalk, _directTalk, _toldOff) = (ServerObjectId(i), false, null, [], null, false, i);
        _lastTalk = null;
        if (TalkGoesOn) foreach (var m in NextTalk(now)) yield return m;
        else yield return InstanceNpcsPoe2.Talk(ServerObjectId(i));
    }

    // Whether the player walks: the walk estimate, or, while the client walks it up to something (an attack, a talk, a pickup, a chest,
    // a portal, an exit), whether that way still goes on.
    private bool PlayerWalksNow(double now)
    {
        if (_roll is { } roll && now < roll.End) return true;
        if ((_approach ?? _attack?.Way ?? _exitWalk?.Way ?? _talk?.Way ?? _pickup?.Way ?? _chestAction?.Way ?? _portalWalk?.Way) is { } ground && ground.Walks)
            return now < ground.Arrive;
        return Walk.Peek(now).Walking;
    }

    // Whether the NPC has told a part that its script goes on from, and the next one not yet.
    private bool Unfinished(ServerObjectPoe2 npc) => npc.Talks.Values.Any(t => t.StartFlags.Any() && t.StartFlags.All(_questFlags.Contains)
        && Poe2QuestTriggers.TriggeredInteraction(t.Script) is { } next && npc.TypePath.EndsWith("/" + next.Npc, StringComparison.OrdinalIgnoreCase)
        && npc.Talks.Values.Any(u => u.Excludes?.Length > 0 && t.StartFlags.All(f => u.Requires?.Contains(f) == true) && u.Available(_questFlags)));

    // When a boss's fight starts: the seen flags of its kill flags ("Kill the Devourer" in the tracker).
    private IEnumerable<byte[]> BossSeenFlags(IEnumerable<string> killFlags) =>
        SetQuestFlags(ExitLock && killFlags.Contains(Poe2QuestObjects.FreythornBossDefeated)
            ? [.. Poe2QuestTriggers.SeenFor(killFlags), ExitsOff] : Poe2QuestTriggers.SeenFor(killFlags));

    /// <summary>The exits are off while the King in the Mists is fought (flag <see cref="ExitsOff"/>, which goes with his death or the
    /// player's): recorded on the official server, 28 Dec, 1.0.1 (once; there also at each of the three altars, which are not served).
    /// <c>Game_POE2_EXIT_LOCK=0</c>: open, as until then.</summary>
    public static bool ExitLock { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EXIT_LOCK") != "0";
    public const string ExitsOff = "DisableAreaTransitions";
    private bool ExitsLocked => _questFlags.Contains(ExitsOff);

    /// <summary>A new character on the Riverbank: <c>WashedUp</c> with her first step, <c>G1_1AudioStandUp</c> 2.0 s after it. Recorded on
    /// the official server, 28 Dec, 1.0.1 (once). <c>Game_POE2_ARRIVAL_FLAGS=0</c>: never set, as until then.</summary>
    public static bool ArrivalFlags { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ARRIVAL_FLAGS") != "0";
    public const double StandUpSeconds = 2.0;
    private const string WashedUp = "WashedUp", StandUpFlag = "G1_1AudioStandUp";

    private IEnumerable<byte[]> ArrivalTick(double now)
    {
        if (!ArrivalFlags || _area?.Id != "G1_1" || _questFlags.Contains(StandUpFlag) || _quests.FlagRow(StandUpFlag) is null || _delayedFlags.Any(d => d.Flag == StandUpFlag)
            || !_questFlags.Contains(WashedUp) && !PlayerWalksNow(now)) return [];
        DelayFlags([(StandUpFlag, _questFlags.Contains(WashedUp) ? 0 : StandUpSeconds)], now);
        return SetQuestFlags([WashedUp]);
    }
}
