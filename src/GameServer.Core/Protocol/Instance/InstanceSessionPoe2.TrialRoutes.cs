using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Campaign reserves trial keys and the first class choice across area changes.
// Encounter also runs the route in one of the trial areas.
public enum TrialModePoe2 { Off, Campaign, Encounter }

// Campaign trial rehearsal. The server uses real key items and validates objective identity,
// actor, area, attempt and lifetime separately. No travel order counts as a kill.
public sealed partial class InstanceSessionPoe2
{
    private readonly TrialModePoe2 _trialMode;
    private bool TrialsEnabled => _trialMode != TrialModePoe2.Off;
    private bool TrialRoutesOn => _trialMode == TrialModePoe2.Encounter;
    public bool TrialChallengesOn { get; init; }
    public bool TrialExpeditionsOn { get; init; }
    public bool TrialSelectorOn { get; init; }
    public (int X, int Y)? SekhemasRewardLanding { get; init; }

    public const string SekhemasBoss = "Metadata/Monsters/SaltGolem/SaltGolemBoss";
    public const string SekhemasBossSlot = "sekhemas/floor1/boss";
    private const string SekhemasQuestKey = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    private const string RelicDevice = "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice";
    private const string RelicDummy = RelicDevice + "Dummy";
    // Only the real device is targetable once the shrine introduction has hidden its dummy.
    public static ServerObjectPoe2 PrepareRelicDevice(ServerObjectPoe2 device, IReadOnlySet<string> flags, bool higher = false) =>
        device.TypePath == RelicDevice && flags.Contains("A2AscendancyQuestBegun") &&
        (!flags.Contains("AscendancyDevice1Used") || higher && flags.Contains("AscendancyPoints2") &&
            (!flags.Contains("AscendancyPoints4") || flags.Contains(RepeatPass) || flags.Contains(RepeatActive)))
            ? device.ForFlags(flags).WithState("enabletargetable", 1) : device;

    private const int TrialDeviceReach = 10; // The first shrine has no walk cell within the usual NPC reach.
    private const string FirstAltar = "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1";
    private const string Foyer = "Sanctum_1_Foyer_1";
    private const string Floor = "Sanctum_1";
    // Ordinary kill rewards must stay off even after a failed attempt drops its live guardian references.
    private bool ExpeditionGuardian(int i) => _area?.Id switch
    {
        Floor => _monsters[i].Placement == SekhemasBossSlot,
        var id when Poe2HigherTrials.IsFloor(id) => _monsters[i].Placement == Poe2HigherTrials.Slot(_monsters[i].VarietyId),
        _ => false
    };

    private int? _trialGuardian;
    private bool _trialEntered;
    private bool _trialDenied;
    private bool ClearedFirstFloor => _questFlags.Contains(Poe2PassiveTree.FirstTrialFlag)
        && _questFlags.Contains("Sanctum-KillFloorBossCompleted");
    private bool HasBarya => _quests.QuestItemOf(SekhemasQuestKey) is { Held: "SanctumIntroNewHaveQuestTexts", Used: "SanctumDeleteQuestKey" } key
        && _questFlags.Contains(key.Held) && !_questFlags.Contains("SanctumDeleteQuestKey")
        && _itemTypes.TryGetValue(SekhemasQuestKey, out var type)
        && _mainInventory.Items.Count(e => e.Item.TypeHash == type.Hash && e.Item.StackSize == 1) == 1;
    private bool FirstTrialAdmission => !_questFlags.Contains("AscendancyDevice1Used") &&
        !_questFlags.Contains("AscendancyPoints1") && (ClearedFirstFloor || HasBarya);

    private IReadOnlyList<byte[]> EnterTrialRoute(double now)
    {
        if (_trialEntered || !InWorld || !LaterActsTravel) return [];
        _trialEntered = true;
        if (TrialExpeditionsOn && (_area?.Id is "G2_13" or Floor || Poe2HigherTrials.IsFloor(_area?.Id)))
            ReadTrialCheckpoint();
        if (_area?.Id is Poe2ChaosTrial.Arena or Poe2ChaosTrial.Airlock) return EnterChaosTrial(now);
        if (TrialChallengesOn && Poe2HigherTrials.IsFloor(_area?.Id)) return StartHigherTrial(now);
        if (_area?.Id == "G2_13" && EligibleCheckpoint() is { } pending)
            return [InstanceShopPoe2.ChatLine($"Saved trial: {pending.Area}, {ProgressLabel(pending)}, honour " +
                $"{pending.Pools.Honour}/{pending.Pools.Maximum}. Touch the altar or /trial resume. /trial abandon discards this run.")];
        if (TrialChallengesOn && _area?.Id == "G2_13" && _questFlags.Contains(HigherStarted)) return EndHigherTrial();
        if (_area?.Id == "G2_13" && _questFlags.Contains("QuestSanctumInProgress") && !ClearedFirstFloor)
            return FailTrialRoute();
        if (_area?.Id != Floor) return [];
        if (ClearedFirstFloor)
            return SekhemasRewardLanding is not null ? RestoreTrialRoom(now) ?? [] : [];
        if (!FirstTrialAdmission || !HasBarya || !_questFlags.Contains("QuestSanctumInProgress") ||
            !_questFlags.Contains("SanctumFirstAreaEntered") || CampaignDevice(AscendancyTrialPoe2.Sekhemas) is null ||
            SekhemasRewardLanding is null) return FailTrialRoute();

        var matches = Enumerable.Range(0, _monsters.Count).Where(i =>
            _monsters[i].VarietyId == SekhemasBoss && _monsters[i].Placement == SekhemasBossSlot).ToArray();
        if (matches is not [var boss] || !MonsterAlive(boss)) return FailTrialRoute();
        _trialGuardian = boss;
        if (TrialChallengesOn && TrialExpeditionsOn && !PrepareTrialRooms()) return FailTrialRoute();
        if (RestoreTrialRoom(now) is { } resumed) return resumed;
        return [.. SetQuestFlags(["Sanctum-KillFloorBossEntered", "G2_2SaltGolemBossSeen"]),
            .. (TrialChallengesOn ? StartSekhemas(now) : Array.Empty<byte[]>()),
            .. StartTrialRoom(now)];
    }

    private IReadOnlyList<byte[]> TrialMonsterKilled(int i, double now)
    {
        if (_area?.Id == Poe2ChaosTrial.Arena) return ChaosTrialKill(i, now);
        if (TrialExpeditionsOn && _monsterLife[i] == 0 && _sekhemas is not null) SekhemasMarketKill(i);
        if (TrialChallengesOn && _higherGuardians is not null) return HigherGuardianKilled(i, now);
        if (_area?.Id != Floor || _trialGuardian != i || _monsterLife[i] != 0) return [];
        if (TrialChallengesOn && !SekhemasCanClear(i, now)) return FailTrialRoute();
        if (!HasBarya || _playerLife <= 0 || LeavingTo is not null || SekhemasRewardLanding is not { } landing)
            return FailTrialRoute();
        var boss = TrialExpeditionsOn ? CompleteSekhemasBoss(i) : [];
        if (TrialExpeditionsOn && (_sekhemas is null || _playerLife <= 0)) return boss;
        _trialGuardian = null;
        var clear = SaveTrialRoom(() =>
        {
            var messages = CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas);
            return TrialExpeditionsOn && ClearedFirstFloor ? [.. messages, .. FinishSekhemasMarket()] : messages;
        });
        if (!ClearedFirstFloor || (_playerWalkable is not null && !_playerWalkable(landing.X, landing.Y))) return clear;
        return [.. boss, .. clear, .. TakeInAreaTransition(landing, now), .. SekhemasRelicReward(landing)];
    }

    private IReadOnlyList<byte[]> FailTrialRoute()
    {
        CancelTrialAltar();
        if (TrialChallengesOn && Poe2HigherTrials.IsFloor(_area?.Id)) return EndHigherTrial();
        if (_area?.Id is Floor or Foyer or "G2_13") ForgetTrialCheckpoint();
        var restore = RetireTrialGuards(observationTime);
        if (TrialChallengesOn) restore.AddRange(ResetSekhemas());
        _roomIndex = -1;
        if (_area?.Id is Poe2ChaosTrial.Arena or Poe2ChaosTrial.Airlock) return FailChaosTrial();
        _trialGuardian = null;
        if (_area?.Id is not ("G2_13" or Foyer or Floor) || ClearedFirstFloor) return [];
        return [.. restore, .. ClearTrialFlags("QuestSanctumInProgress", "SanctumAscendancyTrialBegun", "SanctumInProgress",
            "SanctumFirstAreaEntered", "Sanctum-KillFloorBossEntered", "G2_2SaltGolemBossSeen",
            "Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted", "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted")];
    }

    private bool IsTrialDevice(int i) => TrialRoutesOn && LaterActsTravel &&
        (_area?.Id == "G2_13" && _objects[i].TypePath is RelicDevice or RelicDummy ||
         _area?.Id == Floor && _objects[i].TypePath == FirstAltar);

    private IReadOnlyList<byte[]> UseTrialDevice(int i, double now)
    {
        if (!InWorld || LeavingTo is not null || _playerLife <= 0 || !_passiveRules || !_ascendancyOn ||
            !IsTrialDevice(i) || !_objects[i].Present(_questFlags)) return [];
        var o = _objects[i];
        if (Distance(Walk.Cell(now), (o.GridX, o.GridY)) > TrialDeviceReach) return [];
        if (_area?.Id == "G2_13")
        {
            if (EligibleCheckpoint() is { } pending) return ResumeAtTemple(pending);
            if (TrialChallengesOn && _questFlags.Contains("AscendancyPoints1")) return SaveTrial(OpenHigherTrial);
            if (!FirstTrialAdmission) return [InstanceShopPoe2.ChatLine("A quest Barya is required for an unfinished first trial.")];
            if (Poe2Areas.ById(Foyer) is not { } foyer || Poe2Areas.ById(Floor) is null) return [];
            var sent = new List<byte[]>();
            if (TrialExpeditionsOn && HasBarya) sent.AddRange(SaveTrial(OfferFreeRelic));
            if (!ClearedFirstFloor)
                sent.AddRange(SetQuestFlags(["SanctumRelicAltarSeen", "SanctumRelicAltarUsed",
                    "SanctumAscendancyTrialBegun", "QuestSanctumInProgress", "SanctumInProgress"]));
            if (LeaveFor(foyer.Hash) is { } move) sent.Add(move);
            return sent;
        }
        if (!ClearedFirstFloor) return [];
        var result = UseTrialAltar(AscendancyTrialPoe2.Sekhemas);
        if (result.Status != TrialAltarStatusPoe2.ChooseClass) return result.Messages;
        var choices = _passiveTree.Ascendancies.Where(a => a.Base is null && CanBecome(a)
            && (_ascendancyClass == 0 || _ascendancyClass == a.ClassNo))
            .Select(a => $"{a.Name} (/trial {a.ClassNo})");
        var prompt = InstanceShopPoe2.ChatLine("Choose by number: " + string.Join(", ", choices) + ". /trial cancel");
        // The first-use argument is unverified. Explicit opt-in to the existing no-argument
        // OpenUi primitive; never send the documented paid-change mode (2) here.
        if (TrialExpeditionsOn && OpenScreens && TrialSelectorOn && FirstDeviceReady)
            return [prompt, InstanceWaypointsPoe2.OpenUi(Poe2Screens.Kinds["AscendancyClassSelectorWindow"])];
        return [prompt];
    }

    // The first selector argument is unknown. This opt-in prompt uses the normal paid/earned
    // validator, never the developer command. Re-check position on submit and expire on death.
    private IReadOnlyList<byte[]>? TrialChoiceChat(string text, double now)
    {
        var line = text.Trim();
        if (TrialExpeditionsOn && TrialChallengesOn && (line == "/试炼" || line.StartsWith("/试炼 ", StringComparison.Ordinal)))
            line = TrialAlias(line);
        if (TrialExpeditionsOn && TrialChallengesOn && line.Equals("/trial", StringComparison.OrdinalIgnoreCase))
            return TrialMenu(now);
        // The first room's arena is isolated from its reward portal until a clear.
        // Honour failure or resurrection must never trap a character on that side.
        if (line.Equals("/trial leave", StringComparison.OrdinalIgnoreCase) &&
            _playerLife > 0 && LeavingTo is null && LaterActsTravel)
        {
            if (ZarokhRewardPending)
                return [InstanceShopPoe2.ChatLine("Make space and /trial loot, or /trial forfeit before leaving.")];
            if (TrialChallengesOn && Poe2HigherTrials.IsFloor(_area?.Id)) return AbandonHigherTrial();
            if (TrialExpeditionsOn && _area?.Id == Poe2ChaosTrial.Arena && Poe2Areas.ById(Poe2ChaosTrial.Airlock) is { } lobby)
            {
                var exit = LeavingTrialRoute(lobby.Hash).ToList();
                if (LeaveFor(lobby.Hash) is { } transfer) exit.Add(transfer);
                return exit;
            }
            if (_area?.Id is Floor or Foyer && Poe2Areas.ById("G2_13") is { } home)
            {
                var sent = FailTrialRoute().ToList();
                if (LeaveFor(home.Hash) is { } move) sent.Add(move);
                return sent;
            }
        }
        if (!line.StartsWith("/trial ", StringComparison.OrdinalIgnoreCase)) return null;
        var argument = line[7..].Trim();
        if (TrialExpeditionsOn && TrialChallengesOn && TrialEconomyChat("/sekhemas " + argument, now) is { } market)
            return market;
        if (CheckpointCommand(argument) is { } checkpoint) return checkpoint;
        if (ZarokhCommand(argument, now) is { } replay) return replay;
        if (SekhemasApproaching && _playerLife > 0 && LeavingTo is null)
        {
            if (TrialPathChat(argument, now) is { } choice) return choice;
            if (argument.Equals("status", StringComparison.OrdinalIgnoreCase)) return [RoomHint(now)];
            if (argument.Equals("next", StringComparison.OrdinalIgnoreCase)) return WalkToTrialGoal(now);
        }
        if (TrialExpeditionsOn && argument.Equals("recover", StringComparison.OrdinalIgnoreCase))
            return SaveTrial(RecoverTrialKeyFlag);
        if (argument.Equals("cancel", StringComparison.OrdinalIgnoreCase)) { _pendingRelic = null; CancelTrialAltar(); return []; }
        if (!FirstDeviceReady || !ClearedFirstFloor ||
            !int.TryParse(argument, out int number)) return [];
        var picked = _passiveTree.Ascendancies.FirstOrDefault(a => a.Base is null && CanBecome(a) && a.ClassNo == number);
        if (picked is not { Row: >= 0 and <= 255 }) return [];
        return AscendancyPicked((byte)picked.Row, change: false);
    }

    // A legacy save can contain only one side of the item/held pair. At the player's request
    // repair only a flag backed by existing evidence. Missing items still require fresh drops.
    private IReadOnlyList<byte[]> RecoverTrialKeyFlag()
    {
        if (!TrialRoutesOn || !TrialChallengesOn || !LaterActsTravel || !InWorld || LeavingTo is not null ||
            _playerLife <= 0 || _area?.Id is not ("G2_13" or Poe2ChaosTrial.Airlock)) return [];
        bool first = _area.Id == "G2_13";
        var reward = first ? FirstDevice : SecondDevice;
        if (_questFlags.Contains(reward.Used) != _questFlags.Contains(reward.Points))
        {
            // Never infer missing points, even from an apparently used device.
            if (_questFlags.Contains(reward.Points) && _quests.FlagRow(reward.Used) is not null &&
                _questFlags.Contains(reward.ConsumeKey) && _questFlags.Contains(reward.Cleared) &&
                !_questFlags.Contains(reward.Running) && (!first || ClearedFirstFloor) &&
                _questFlags.Contains(Poe2PassiveTree.HaveAscendancyFlag) &&
                CanBecome(_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)) &&
                _passiveTree.AscendancyPoints([reward.Points]) == 2)
                return [.. SetQuestFlags([reward.Used]), InstanceShopPoe2.ChatLine("Reconciled a previously earned device flag.")];
            return [InstanceShopPoe2.ChatLine("Trial points and device disagree. Insufficient evidence. No changes.")];
        }
        string id = first ? SekhemasQuestKey : Poe2ChaosTrial.Key;
        string held = first ? "SanctumIntroNewHaveQuestTexts" : Poe2ChaosTrial.Held;
        if (_quests.QuestItemOf(id) is not { } quest || quest.Held != held || quest.Used != reward.ConsumeKey ||
            _quests.FlagRow(held) is null || !_itemTypes.TryGetValue(id, out var type) ||
            new[] { reward.Running, reward.Cleared, reward.ConsumeKey, reward.Used, reward.Points }.Any(_questFlags.Contains) ||
            first && _questFlags.Contains(FloorBossCompleted)) return [];

        int carried = SaveItems().Count(e => e.TypeHash == type.Hash);
        if (carried > 1 || _groundItems.Values.Any(g => g.Item.TypeHash == type.Hash) ||
            _savedStash.Concat(_savedGuildStash).Any(e => e.TypeHash == type.Hash) ||
            SaveStash().Concat(SaveGuildStash()).Any(e => e.TypeHash == type.Hash) ||
            carried == 1 && !_mainInventory.Items.Any(e => e.Item.TypeHash == type.Hash && e.Item.StackSize == 1))
            return [InstanceShopPoe2.ChatLine("Check the cursor, stash or duplicate keys. Nothing changed.")];

        if (carried == 1 && !_questFlags.Contains(held))
            return [.. SetQuestFlags([held]), InstanceShopPoe2.ChatLine("Restored the held flag for your quest key.")];
        if (carried == 0 && _questFlags.Remove(held))
        {
            _onQuestFlags?.Invoke([.. _questFlags]);
            return [InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags)),
                InstanceShopPoe2.ChatLine("Cleared a stale held flag. Defeat the campaign boss again for a new key.")];
        }
        return [InstanceShopPoe2.ChatLine("Key and held flag already agree.")];
    }

    // The two lobbies have doors beyond a single local search window. Only retry an
    // explicit door click. All legs must pass the ordinary player collision checks.
    private IReadOnlyList<(int X, int Y)> TrialEntrancePath((int X, int Y) from, (int X, int Y) goal,
        IReadOnlyList<(int X, int Y)> direct, IReadOnlyList<Poe2Pathfinder.Body> bodies)
    {
        bool ReachesDoor(IReadOnlyList<(int X, int Y)> path) => path.Count > 0 &&
            Math.Max(Math.Abs(path[^1].X - goal.X), Math.Abs(path[^1].Y - goal.Y)) <= ExitReach;
        int dx = goal.X - from.X, dy = goal.Y - from.Y;
        int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (ReachesDoor(direct) || distance is < 136 or > 384) return direct;
        int legs = (distance + 127) / 128;
        foreach (bool followAxis in new[] { true, false })
        {
            var path = new List<(int X, int Y)>();
            var start = from;
            for (int i = 1; i < legs; i++)
            {
                int x = followAxis && Math.Abs(dx) < Math.Abs(dy) ? from.X : from.X + dx * i / legs;
                int y = followAxis && Math.Abs(dx) >= Math.Abs(dy) ? from.Y : from.Y + dy * i / legs;
                var segment = PlayerPath(start, (x, y), bodies);
                if (segment.Count == 0 || segment[^1] == start) break;
                path.AddRange(segment.SkipWhile(p => p == start));
                start = segment[^1];
            }
            if (start == from) continue;
            var last = PlayerPath(start, goal, bodies);
            if (ReachesDoor(last)) return [.. path, .. last.SkipWhile(p => p == start)];
        }
        return direct;
    }

    private IReadOnlyList<byte[]>? TrialExit(ushort destination)
    {
        if (ZarokhRewardPending)
        {
            if (_notifiedPendingZarokhReward) return [];
            _notifiedPendingZarokhReward = true;
            return [InstanceShopPoe2.ChatLine("Make space and /trial loot. Use /trial forfeit to leave the unclaimed items.")];
        }
        if (TrialChallengesOn && Poe2HigherTrials.IsFloor(_area?.Id) && !CanLeaveHigher(destination)) return [];
        if (_area?.Id == Poe2ChaosTrial.Airlock && Poe2Areas.ByHash(destination)?.Id == Poe2ChaosTrial.Arena &&
            (!CanEnterChaosTrial() || _playerLife <= 0))
        {
            if (_trialDenied) return [];
            _trialDenied = true;
            return [InstanceShopPoe2.ChatLine("An Inscribed Ultimatum is required for an unfinished Trial of Chaos.")];
        }
        if (_area?.Id == Foyer && Poe2Areas.ByHash(destination)?.Id == Floor &&
            (_playerLife <= 0 || !FirstTrialAdmission || !ClearedFirstFloor && !_questFlags.Contains("QuestSanctumInProgress")))
            return [];
        return null;
    }

    private IReadOnlyList<byte[]> LeavingTrialRoute(ushort destination)
    {
        if (_area?.Id == Foyer && Poe2Areas.ByHash(destination)?.Id == Floor) return [];
        if (TrialChallengesOn && Poe2HigherTrials.IsFloor(_area?.Id)) return SaveTrial(() => FinishHigherTrial(destination));
        // Also support full inventories, older clears and players who completed Chaos before Sekhemas.
        if (_area?.Id == Poe2ChaosTrial.Arena && _questFlags.Contains(Poe2ChaosTrial.Cleared))
            return UseTrialAltar(AscendancyTrialPoe2.Chaos).Messages;
        return _area?.Id is Floor or Foyer or Poe2ChaosTrial.Arena ? FailTrialRoute() : [];
    }
}
