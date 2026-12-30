using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The character's quest flags and waypoints (PORTING-POE2.md, wave 27): kept per character by the Gateway
/// (Auth's account store), sent to the client (0x2f9 on the Player, 0x5a), and driving the NPCs' states and the travel
/// from the World panel (C→S 0x5b → 0x2f1).</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How near (in cells) the walk estimate must come to the area's waypoint to activate it, PoE1's rule.</summary>
    public const int WaypointActivationReach = 25;

    public Poe2Quests.Stage? QuestStage(string id) { lock (_lock) return _quests.CurrentStage(id, _questFlags); }

    public bool RequireMiller { get; init; }
    private bool CampLocked => RequireMiller && _area?.Id == "G1_1" && !_questFlags.Contains("MillerDefeated");

    private bool HubLocked(ushort destination)
    {
        if (Poe2Endgame.IsHub(destination))
            return !EndgameOn || !Poe2Endgame.Unlocked(_questFlags);

        // The quest catalogue can still list a saved hub waypoint when that destination is no longer served.
        return _quests.WaypointOf(destination)?.Id == (Poe2Endgame.Rules?.Hub ?? "G_Endgame_Town");
    }

    internal readonly HashSet<string> _questFlags = [];
    private readonly HashSet<string> _waypoints = [];
    internal Poe2Quests _quests = Poe2Quests.Empty;
    internal Poe2Areas.Area? _area;
    internal Action<IReadOnlyCollection<string>>? _onQuestFlags, _onWaypoints;
    internal ServerObjectPoe2[] _objects = [];
    private int _waypointObject = -1;
    private bool _waypointSettled;
    // Objects whose states changed while their dialogue was open: created again once it ends.
    private readonly HashSet<int> _staleObjects = [];

    /// <summary>The character's quest flags (QuestFlags Ids), the area's entry flag included.</summary>
    public IReadOnlySet<string> QuestFlags { get { lock (_lock) return new HashSet<string>(_questFlags); } }

    /// <summary>The character's activated waypoints (WorldAreas Ids).</summary>
    public IReadOnlySet<string> Waypoints { get { lock (_lock) return new HashSet<string>(_waypoints); } }

    /// <summary>The area the player is leaving for (its HASH16; the change area was sent), or null.</summary>
    public ushort? LeavingTo
    {
        get => _leavingTo;
        internal set { _leavingTo = value; if (value is not null) _leaving.TrySetResult(); }
    }
    private ushort? _leavingTo;
    private readonly TaskCompletionSource _leaving = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once the player leaves for another area (<see cref="LeavingTo"/>), whatever sent her: a message or a tick.</summary>
    public Task Leaving => _leaving.Task;

    /// <summary>Whether the player leaves by waypoint (it arrives by the destination's) rather than by an exit.</summary>
    public bool LeavingAtWaypoint { get; private set; }

    private void InitQuests(IReadOnlyList<ServerObjectPoe2>? objects, IEnumerable<string>? questFlags, IEnumerable<string>? waypoints,
        Poe2Quests? quests, Poe2Areas.Area? area, Action<IReadOnlyCollection<string>>? onQuestFlags, Action<IReadOnlyCollection<string>>? onWaypoints,
        IReadOnlySet<string>? bossKillFlags = null, IEnumerable<string>? carried = null, bool stays = true)
    {
        (_quests, _area, _onQuestFlags, _onWaypoints) = (quests ?? Poe2Quests.Empty, area, onQuestFlags, onWaypoints);
        _questFlags.UnionWith(questFlags ?? []);
        _questFlags.Remove(Poe2QuestObjects.DreamBarrierFlag);
        _questFlags.Remove(PrisonerKneeling);   // never restore a lever prompt from a previous arena
        _questFlags.Remove(ExitsOff);   // of a fight that is over
        _waypoints.UnionWith(waypoints ?? []);
        if (area is not null)
        {
            // Entering the area sets its flags (WorldAreas FlagOnEntered: Visited-G1_2 ...) and grants the ones the game
            // expects there (Poe2Quests.GrantedFlags: Visited-G1_1 and MillerDefeated in the camp, which Auth enters
            // directly; live 2026-11-04 the World panel hid the camp's pin without them). A town's waypoint is active
            // from the first visit, as PoE1's server does.
            // None of it for an area that sends the character on (stays: false).
            int entered = 0;
            // Wave 103 (Poe2LaterQuests.Granted): never NEVER_SET, and no town past Act 1 grants a flag-gated connection's visit,
            // nor an area past it a boss's death.
            if (stays)
                foreach (string flag in _quests.EnteredFlags(area.Id).Concat(Poe2LaterQuests.Granted(_quests, area, bossKillFlags))) if (_questFlags.Add(flag)) entered++;
            // The opening cinematic is absent. Start the tracker on entry, including saves from before
            // the fix, but never backfill a later stage or grant the encounter or reward.
            // Where the wounded man still lives his dying words start it (StabSequence); one who left during his scene has it here.
            if (stays && area.Id == "G1_1" && _quests.FlagRow("SamuelDyingWords") is not null && !Poe2WoundedMan.WordsAwaited(objects, _questFlags) &&
                !_questFlags.Overlaps(["MillerSeen", "MillerDefeated", "MillerRewardSeen", "MillerRewardTaken", "Visited-G1_town"]) &&
                _questFlags.Add("SamuelDyingWords")) entered++;
            // A quest item carried but never counted (QuestItemHeld): lifted out of a stash and still on the cursor when the player
            // left, or a save from before 2026-12-26. Before the objects are made: its obelisk is created open.
            foreach (string flag in Poe2LaterQuests.WithImplied((carried ?? [])
                // Only the opt-in routes reconcile trial keys explicitly in their lobbies.
                .Where(id => !TrialsEnabled || id is not (SekhemasQuestKey or Poe2ChaosTrial.Key)).Select(UncountedItemFlag).OfType<string>().ToList()))
                if (_questFlags.Add(flag)) entered++;
            // She left before the portal opened, or a save from before it did.
            if (AreaTransitionObjectPoe2.PortalExits && Poe2ScriptedWays.Portals.TryGetValue(area.Id, out var portal) && _questFlags.Contains(portal.Killed)
                && _questFlags.Add(portal.Flag)) entered++;
            // A save in which a rune was dropped before its count was taken back.
            foreach (string flag in Poe2QuestTriggers.Outdated(_questFlags)) if (_questFlags.Remove(flag)) entered++;
            // A save from before the runes' own flags (Poe2QuestTriggers.Implied), or from before the weapon pieces'.
            foreach (string flag in Poe2QuestTriggers.Implied(_questFlags).Concat(Poe2LaterQuests.Counted(_questFlags))) if (_questFlags.Add(flag)) entered++;
            var (on, off) = Poe2QuestTriggers.RedValeEntered(_questFlags, area.Id);
            foreach (string flag in on) if (_questFlags.Add(flag)) entered++;
            foreach (string flag in off) if (_questFlags.Remove(flag)) entered++;
            if (_questFlags.Remove(Poe2RitualAltars.ExitsShut)) entered++;   // left in the middle of a ritual
            if (entered > 0) _onQuestFlags?.Invoke([.. _questFlags]);
            if (stays && area.Town && _quests.WaypointBit(area.Hash) is not null && _waypoints.Add(area.Id)) _onWaypoints?.Invoke([.. _waypoints]);
        }
        if (MissedDelayedFlags(objects ?? []).ToList() is { Count: > 0 } missed)
        {
            _questFlags.UnionWith(missed);
            _onQuestFlags?.Invoke([.. _questFlags]);
        }
        // Wave 102: the obelisks whose Runed Artifacts the character has had are created open.
        _objects = Poe2QuestObjects.Prepare([.. (objects ?? []).Select(o => o.ForFlags(_questFlags))], _questFlags, _quests);
        _waypointObject = Array.FindIndex(_objects, o => Poe2Areas.IsAreaWaypointType(o.TypePath));
    }

    // On entering the world: the player's flags (its creation blob sends none) and the character's waypoints, after the
    // area's objects.
    private IEnumerable<byte[]> QuestMessages()
    {
        if (_questFlags.Count > 0 && _quests.FlagCount > 0) yield return InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags));
        if (_quests.Waypoints.Count > 0) yield return WaypointsMessage();
    }

    private byte[] WaypointsMessage() =>
        InstanceWaypointsPoe2.Waypoints(_waypoints.Select(_quests.WaypointBit).Where(b => b is not null).Select(b => b!.Value));

    // Takes quest flags back: a journal line that holds for a fight only.
    private IEnumerable<byte[]> ClearQuestFlags(params string[] flags)
    {
        if (flags.Count(_questFlags.Remove) == 0) yield break;
        _onQuestFlags?.Invoke([.. _questFlags]);
        if (_quests.FlagCount > 0) yield return InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags));
    }

    // Sets quest flags: the character's list (saved through the callback), the client's set (0x2f9), and the server
    // objects whose states the flags change, created again (0x2fa, 0x2f7). Nothing for flags already set.
    internal IEnumerable<byte[]> SetQuestFlags(IEnumerable<string> flags)
    {
        var added = WithLaterImplied(flags).Where(_questFlags.Add).ToList();   // wave 103: Act 2/3's implied flags
        if (added.Count == 0) yield break;
        // One still to come with its own delay (UnaWalkUnblock) is not implied before.
        added.AddRange(Poe2QuestTriggers.Implied(_questFlags).Concat(CountedFlags()).Where(f => !_delayedFlags.Any(d => d.Flag == f)).ToList().Where(_questFlags.Add));
        if (added.Contains(Poe2QuestObjects.NearRafeStash))
        {
            for (int k = 0; k < _chests.Length; k++)
            {
                var chest = _chests[k];
                if (chest.TypePath != Poe2QuestObjects.RafeStash || chest.Opened) continue;
                int component = chest.ComponentIndex("StateMachine");
                if (component < 0) continue;
                _chests[k] = chest.ForFlags(_questFlags);
                yield return InstanceProgressionPoe2.ComponentUpdate(ChestId(k), (byte)component, _chests[k].StateMachineData());
            }
        }
        if (added.Contains(Poe2QuestObjects.FreythornBossDefeated)) foreach (var m in ClearQuestFlags(ExitsOff)) yield return m;
        // A quest item handed over (wave 97: Una's lute for UnaLuteQuestDeliveredLute, the Runed Artifacts to Renly)
        // leaves the inventory with its held flag; using one from the inventory removed it already.
        foreach (var m in DeliverAndSave(added)) yield return m;
        if (_quests.FlagCount > 0) yield return InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags));
        // A flag with a QuestStaticRewards row (a skill book used, a Spirit Draught ...): the tree again with the new
        // point totals, and the player's stats again with the reward's stats. So for a flag that a node of the tree needs: the client
        // drops the node while the tree's own set lacks it.
        var rewards = _quests.PassivePoints(added);
        if (rewards.Points != 0 || rewards.WeaponSetPoints != 0 || AscendancyPointsOf(added) != 0
            || added.Any(f => _passiveTree.QuestFlags.Contains(f))) yield return PassivesMessage();
        if (_quests.RewardStats(added).Any()) foreach (var m in PassiveStatsMessages()) yield return m;
        // Another boss's face broken: Facebreaker hits harder.
        if (_quests.BrokenFaces(added) > 0 && FacebreakerDamage() is not null) foreach (var m in EquipmentChanged()) yield return m;
        for (int i = 0; i < _exits.Count; i++)
            if (_exits[i].OpenFlag is { } opens && added.Contains(opens))
                yield return _exits[i].StandsClosed
                    ? InstanceProgressionPoe2.ComponentUpdate(ExitId(i), AreaTransitionObjectPoe2.PortalTransitionable, [AreaTransitionObjectPoe2.Opened]) : ExitCreated(i);
        for (int i = 0; i < _objects.Length; i++)
        {
            // An ally not summoned yet has no object on the client (its point's click creates it).
            if (_objects[i].AwaitsSummon) continue;
            // A person whose part of the act is over leaves (Finn, with GoneFlags of his own, goes through his portal).
            if (Poe2QuestObjects.Windows.ContainsKey(_objects[i].TypePath) && _objects[i].GoneFlags.Any(_questFlags.Contains))
            {
                if (!_objects[i].GoneFlags.Any(added.Contains) || _objects[i].AppearFlag is { } came && (!_questFlags.Contains(came) || added.Contains(came))) continue;
                if (ServerObjectId(i) == _talkingTo) _staleObjects.Add(i);
                else yield return InstanceProtocolPoe2.RemoveObject(ServerObjectId(i));
                continue;
            }
            // An object sent only from a flag on (FarrowTreeOfSoulsSummon's serialisation_start_flag): created when its
            // flag comes, for the flags the character has then.
            if (_objects[i].AppearFlag is { } appear)
            {
                if (!_questFlags.Contains(appear)) continue;
                if (added.Contains(appear))
                {
                    _objects[i] = _objects[i].ForFlags(_questFlags);
                    yield return InstanceProtocolPoe2.CreateObject(ServerObjectId(i), InstanceEntities.ObjectTypeHash(_objects[i].CreationPath), _objects[i].Blob());
                    if (_objects[i].GhostOf is not null) foreach (var m in GhostLinks(i)) yield return m;
                    continue;
                }
            }
            // Only quest flag rules move a state here; the others (a lit checkpoint's) keep the server's value. A
            // transition flag (wave 97: Renly to the forge with Met-Renly) creates the object again too.
            if (!_objects[i].FollowsQuestFlags) continue;
            var updated = _objects[i].ForFlags(_questFlags);
            if (updated.SharedStates!.SequenceEqual(_objects[i].SharedStates ?? []) && updated.TransitionState == _objects[i].TransitionState) continue;
            if (Poe2QuestTriggers.TransitionedByClient.Contains(_objects[i].TypePath))
            {
                _objects[i] = updated;
                continue;
            }
            if (_objects[i].UpdatesInPlace(updated, added))
            {
                // The Tree of Souls' release (Poe2QuestTriggers.PlayedInPlace), an option's DirtyStateMachine() /
                // DirtyTransition() (Una's lute, her song, Leitis' portal): the client plays it from the change.
                if (Poe2QuestObjects.ThroughOne.GetValueOrDefault(updated.TypePath) is { } state && updated.State(state) == 2 && _objects[i].State(state) == 0)
                {
                    var one = _objects[i].WithState(state, 1);
                    foreach (var m in InPlaceUpdates(i, _objects[i], one)) yield return m;
                    _objects[i] = one;
                }
                foreach (var m in InPlaceUpdates(i, _objects[i], updated)) yield return m;
                _objects[i] = updated;
                continue;
            }
            _objects[i] = updated;
            // The NPC whose dialogue is open keeps its object until the dialogue ends.
            if (ServerObjectId(i) == _talkingTo) _staleObjects.Add(i);
            else
            {
                _staleObjects.Remove(i);
                foreach (var m in ObjectAgain(i)) yield return m;
            }
        }
    }

    // The items the new flags take, and the flags, in one save.
    private List<byte[]> DeliverAndSave(IReadOnlyList<string> added)
    {
        using var together = SaveTogether();
        var delivered = DeliverQuestItems(added);
        delivered.AddRange(HandOverLaterItems(added));   // wave 103: the Hammer of Kamasa to Oswald
        QuestFlagsChanged();
        return delivered;
    }

    private IEnumerable<byte[]> RefreshStaleObjects()
    {
        foreach (int i in _staleObjects.Where(i => ServerObjectId(i) != _talkingTo).ToList())
        {
            _staleObjects.Remove(i);
            foreach (var m in ObjectAgain(i)) yield return m;
        }
    }

    // A server object's quest flag change in place (S→C 0x2f9): its StateMachine's states (the layout of the creation
    // blob, as a checkpoint's) and its Transitionable's target state (u8, as an emerging monster's), each only when it
    // changed. The client runs the on_state_* and on_transition events.
    internal static IEnumerable<byte[]> InPlaceUpdates(uint objectId, ServerObjectPoe2 before, ServerObjectPoe2 after)
    {
        if (after.CannotInteract != before.CannotInteract && after.ComponentIndex("InteractionAction") is int click and >= 0)
            yield return InstanceProgressionPoe2.ComponentUpdate(objectId, (byte)click, [(byte)(after.CannotInteract ? 0 : 1)]);
        if (!(after.SharedStates ?? []).SequenceEqual(before.SharedStates ?? []) && after.ComponentIndex("StateMachine") is int machine and >= 0)
            yield return InstanceProgressionPoe2.ComponentUpdate(objectId, (byte)machine, after.StateMachineData());
        if (after.TransitionState != before.TransitionState && after.ComponentIndex("Transitionable") is int transitionable and >= 0)
            yield return InstanceProgressionPoe2.ComponentUpdate(objectId, (byte)transitionable, [after.TransitionState]);
        if (after.MapIcon is { } icon && icon != before.MapIcon && after.ComponentIndex("MinimapIcon") is int map and >= 0)
            yield return InstanceProgressionPoe2.ComponentUpdate(objectId, (byte)map, ServerObjectPoe2.MapIconData(icon, 0x01));
    }

    private IEnumerable<byte[]> InPlaceUpdates(int i, ServerObjectPoe2 before, ServerObjectPoe2 after) =>
        InPlaceUpdates(ServerObjectId(i), before, after);

    private IEnumerable<byte[]> ObjectAgain(int i)
    {
        yield return InstanceProtocolPoe2.RemoveObject(ServerObjectId(i));
        if (!_objects[i].Present(_questFlags)) yield break;   // gone while the dialogue was open (Poe2QuestObjects.Windows)
        yield return InstanceProtocolPoe2.CreateObject(ServerObjectId(i), InstanceEntities.ObjectTypeHash(_objects[i].CreationPath), _objects[i].Blob());
        // A new object has no GEAL variables: its links again (the fallen Hooded One's controller).
        foreach (var m in ObjectLinks(i)) yield return m;
    }

    // Activates the area's waypoint for the character: its list (saved through the callback) and the client's bitset
    // again (0x5a; the client plays the activation when the area's bit turns on). Nothing when it is active already or
    // the area has no waypoint.
    private IEnumerable<byte[]> ActivateWaypoint()
    {
        _waypointSettled = true;
        if (_area is null || _quests.WaypointBit(_area.Hash) is null) yield break;
        if (Poe2InstanceFlags.Enabled) foreach (var m in SetQuestFlags([Poe2InstanceFlags.NearWaypoint])) yield return m;   // 8 of 8, also at one lit before
        if (!_waypoints.Add(_area.Id)) yield break;
        _onWaypoints?.Invoke([.. _waypoints]);
        yield return WaypointsMessage();
        foreach (var m in WaypointsCounted()) yield return m;
    }

    /// <summary>The death of an act's boss opens the waypoint of the area behind him. Recorded on the official server, 28 Dec, 1.0.1, in the frame
    /// of the kill, once each: Lachlann's the Hunting Grounds', the Executioner's the Manor Ramparts'. <c>Game_POE2_KILL_WAYPOINTS=0</c>: only walking up to
    /// a waypoint does.</summary>
    public static bool KillWaypoints { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_KILL_WAYPOINTS") != "0";

    private IEnumerable<byte[]> WaypointsOfKill(IReadOnlyList<string> killFlags)
    {
        if (!KillWaypoints) yield break;
        foreach (string flag in killFlags)
        {
            if (Poe2QuestTriggers.KillWaypoints.GetValueOrDefault(flag) is not { } id || Poe2Areas.ById(id) is not { } area
                || _quests.WaypointBit(area.Hash) is null || !_waypoints.Add(id)) continue;
            _onWaypoints?.Invoke([.. _waypoints]);
            yield return WaypointsMessage();
            if (Poe2InstanceFlags.Enabled) foreach (var m in SetQuestFlags([Poe2InstanceFlags.NearWaypoint])) yield return m;
            foreach (var m in WaypointsCounted()) yield return m;
        }
    }

    // Walking up to the area's waypoint activates it, as PoE1's server does.
    private IEnumerable<byte[]> WaypointTick(double now)
    {
        if (_waypointSettled || _waypointObject < 0) yield break;
        var (x, y) = Walk.Cell(now);
        var w = _objects[_waypointObject];
        if (Math.Abs(w.GridX - x) > WaypointActivationReach || Math.Abs(w.GridY - y) > WaypointActivationReach) yield break;
        foreach (var m in ActivateWaypoint()) yield return m;
    }

    // C→S 0x5b: a pin of the World panel. As PoE1's server: the destination's waypoint must be activated (and not this
    // area's); then the change area (0x2f1) as for an exit, and the transfer arrives by the destination's waypoint.
    // Ctrl (PoE1's instance chooser) travels too. An area this server does not serve has no way out: refused.
    private IReadOnlyList<byte[]> Travel(InstanceWaypointsPoe2.Travel travel)
    {
        if (LeavingTo is not null || HubLocked(travel.AreaHash16)) return [];
        if (_quests.WaypointOf(travel.AreaHash16) is not { } destination || !_waypoints.Contains(destination.Id)
            || destination.Hash == _area?.Hash) return EndgameTravel(travel) ?? TownTravel(travel) ?? NoWayTo(travel);   // waves 105, 90
        if (Poe2Areas.ByHash(destination.Hash) is null)
        {
            TravelRefused = NotServed(destination.Id);
            return [];
        }
        (LeavingTo, LeavingAtWaypoint, TravelRefused) = (destination.Hash, true, null);
        return [InstanceProtocolPoe2.ChangeArea(destination.Hash)];
    }
}
