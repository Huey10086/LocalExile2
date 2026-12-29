using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public enum AscendancyTrialPoe2 { Sekhemas, Chaos }

public enum TrialAltarStatusPoe2 { Unavailable, ChooseClass, Awarded, AlreadyClaimed }

public readonly record struct TrialAltarResultPoe2(TrialAltarStatusPoe2 Status, IReadOnlyList<byte[]> Messages);

public sealed partial class InstanceSessionPoe2
{
    // QuestStates 215 -> 214 -> 212/213 and 681 -> 694. Keep the spelling in QuestFlags for state 681.
    // These are the two campaign devices, not a schedule of rewards for arbitrary floors or repeated runs.
    private sealed record TrialReward(string Area, string Running, string Cleared, string Used, string Points, string ConsumeKey);

    private static readonly TrialReward FirstDevice = new("Sanctum_1", "QuestSanctumInProgress",
        Poe2PassiveTree.FirstTrialFlag, "AscendancyDevice1Used", "AscendancyPoints1", "SanctumDeleteQuestKey");
    private static readonly TrialReward SecondDevice = new("G3_10", "QuestUltimatumInProgress",
        "UtlimatumTrialComplete", "AscendancyDevice2Used", "AscendancyPoints2", "UltimatumDeleteQuestKey");
    private const string FloorBossCompleted = "Sanctum-KillFloorBossCompleted";

    // A window never survives leaving a session. Completion does, so cancel and re-entry are lossless.
    private bool _trialChoicePending;
    public ITrialSaveScopePoe2? TrialSaves { get; init; }

    private T SaveTrial<T>(Func<T> mutation) => TrialSaves is null ? mutation() : TrialSaves.SaveTrial(mutation);

    private TrialReward? CampaignDevice(AscendancyTrialPoe2 trial)
    {
        if (!TrialsEnabled || !_ascendancyOn || !_passiveRules || !InWorld || LeavingTo is not null || _playerLife <= 0) return null;
        var device = trial switch
        {
            AscendancyTrialPoe2.Sekhemas => FirstDevice,
            AscendancyTrialPoe2.Chaos => SecondDevice,
            _ => null
        };
        if (device is null || _area?.Id != device.Area || _quests.FlagRow(device.Running) is null ||
            _quests.FlagRow(device.Cleared) is null || _quests.FlagRow(device.Used) is null ||
            _quests.FlagRow(device.Points) is null || _quests.FlagRow(Poe2PassiveTree.HaveAscendancyFlag) is null ||
            _passiveTree.AscendancyPoints([device.Points]) != 2) return null;
        if (trial == AscendancyTrialPoe2.Sekhemas && _quests.FlagRow(FloorBossCompleted) is null) return null;
        return device;
    }

    /// <summary>Called only by the encounter after validating its last objective. A kill of the same
    /// monster in another area (notably Geode), entering the area and interacting with a device do not qualify.</summary>
    public IReadOnlyList<byte[]> CompleteAscendancyTrial(AscendancyTrialPoe2 trial)
    {
        lock (_lock) return SaveTrial(() => CompleteAscendancyTrialCore(trial));
    }

    private IReadOnlyList<byte[]> CompleteAscendancyTrialCore(AscendancyTrialPoe2 trial)
    {
        lock (_lock)
        {
            var device = CampaignDevice(trial);
            // Older saves may have only the shared kill flag. Require a fresh, completed
            // local encounter and the unspent quest item before repairing the missing proof.
            bool repair = device == FirstDevice && FirstFloorChallenge && !ClearedFirstFloor &&
                HasBarya && _sekhemas?.Stage == SekhemasStage.Won && _quests.FlagRow(FloorBossCompleted) is not null;
            if (device is null || !_questFlags.Contains(device.Running) || (_questFlags.Contains(device.Cleared) && !repair) ||
                _questFlags.Contains(device.Used) || _questFlags.Contains(device.Points) ||
                _quests.FlagRow(device.ConsumeKey) is null || _questFlags.Contains(device.ConsumeKey)) return [];
            if (TrialChallengesOn && (trial == AscendancyTrialPoe2.Sekhemas && !SekhemasObjectiveMet ||
                trial == AscendancyTrialPoe2.Chaos && !ChaosChallengesCompleted)) return [];
            if (trial == AscendancyTrialPoe2.Chaos &&
                (_questFlags.Contains("UltimatumFailedFromRuin") || _questFlags.Contains("UltimatumAllPlayersTakenRewardsEarly"))) return [];

            // The newly added clear flag makes SetQuestFlags persist both changes in the same snapshot.
            _questFlags.Remove(device.Running);
            if (trial == AscendancyTrialPoe2.Sekhemas)
            {
                _questFlags.Remove("SanctumInProgress");
                _questFlags.Remove("Sanctum-KillFloorBossEntered");
                if (TrialChallengesOn)
                    _questFlags.ExceptWith(["Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted",
                        "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted"]);
                return [.. SetQuestFlags([device.Cleared, FloorBossCompleted, device.ConsumeKey])];
            }
            _questFlags.Remove("UltimatumBossSpawned");
            _questFlags.Remove("UtlimatumMonstersSpawned");
            return [.. SetQuestFlags([device.Cleared, device.ConsumeKey])];
        }
    }

    // Failure and retry may remove encounter state, never an earned clear, class or reward.
    internal IReadOnlyList<byte[]> ClearTrialFlags(params string[] flags)
    {
        lock (_lock)
        {
            bool changed = false;
            foreach (var flag in flags)
                if (flag is "QuestSanctumInProgress" or "SanctumAscendancyTrialBegun" or "Sanctum-KillFloorBossEntered"
                    or "SanctumFirstAreaEntered" or "G2_2SaltGolemBossSeen" or "SanctumInProgress"
                    or "Sanctum-TimerArenaEntered" or "Sanctum-TimerArenaCompleted" or "Sanctum-ExploreEntered" or "Sanctum-ExploreCompleted"
                    or "Sanctum-KillBossEntered" or "Sanctum-KillBossCompleted"
                    or "Sanctum-KillMonstersEntered" or "Sanctum-KillMonstersCompleted"
                    or "QuestUltimatumInProgress" or "UltimatumFailedFromRuin" or "UltimatumAllPlayersTakenRewardsEarly"
                    or "UltimatumBossSpawned" or "UtlimatumMonstersSpawned"
                    or "UltimatumEncounterSurvive" or "UltimatumEncounterCollect")
                    changed |= _questFlags.Remove(flag);
            if (!changed) return [];
            _onQuestFlags?.Invoke([.. _questFlags]);
            return _quests.FlagCount == 0 ? [] : [InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags))];
        }
    }

    /// <summary>Use after the area has validated an interaction with its altar. ChooseClass is an intent
    /// for the caller, not a guess at the client's initial selector screen argument.</summary>
    public TrialAltarResultPoe2 UseTrialAltar(AscendancyTrialPoe2 trial)
    {
        lock (_lock) return SaveTrial(() => UseTrialAltarCore(trial));
    }

    private TrialAltarResultPoe2 UseTrialAltarCore(AscendancyTrialPoe2 trial)
    {
        lock (_lock)
        {
            var device = CampaignDevice(trial);
            if (device is null || _questFlags.Contains(device.Running) || !_questFlags.Contains(device.Cleared))
                return new(TrialAltarStatusPoe2.Unavailable, []);
            if (_questFlags.Contains(device.Used) || _questFlags.Contains(device.Points))
                return new(TrialAltarStatusPoe2.AlreadyClaimed, []);

            // State 694 proves the second pair. It does not establish how to substitute a first reward
            // for a player who did Chaos first. Leave that clear available while the first pair is missing.
            if (trial == AscendancyTrialPoe2.Chaos && !_questFlags.Contains(FirstDevice.Points))
                return new(TrialAltarStatusPoe2.Unavailable, []);

            if (NeedsTrialClass)
            {
                if (trial != AscendancyTrialPoe2.Sekhemas || !CanConfirmTrialClass ||
                    !_passiveTree.Ascendancies.Any(a => a.Base is null && CanBecome(a) &&
                        (_ascendancyClass == 0 || a.ClassNo == _ascendancyClass)))
                    return new(TrialAltarStatusPoe2.Unavailable, []);
                _trialChoicePending = true;
                return new(TrialAltarStatusPoe2.ChooseClass, []);
            }

            if (!CanBecome(_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)) ||
                AscendancyPointsTotal() + _passiveTree.AscendancyPoints([device.Points]) > 8)
                return new(TrialAltarStatusPoe2.Unavailable, []);

            return new(TrialAltarStatusPoe2.Awarded, [.. SetQuestFlags([device.Used, device.Points])]);
        }
    }

    public void CancelTrialAltar()
    {
        lock (_lock) _trialChoicePending = false;
    }

    // The older, choice-only mode accepts the kill flag. With campaign trials active the same flag cannot
    // substitute for a floor clear, including when an old character loads in another area.
    private bool NeedsFirstDevice => TrialsEnabled && _questFlags.Contains(FirstDevice.Cleared) &&
        !_questFlags.Contains(FirstDevice.Points);

    // A partial legacy save may have kept HaveAscendancy without the encoded class.
    // Do not guess the class or discard any allocated ascendancy nodes during recovery.
    private bool NeedsTrialClass => !_questFlags.Contains(HaveAscendancyFlag) || TrialRoutesOn && _ascendancyClass == 0;
    private bool CanConfirmTrialClass => !_questFlags.Contains(HaveAscendancyFlag) ||
        TrialRoutesOn && _ascendancyClass == 0 && ClearedFirstFloor &&
        _questFlags.Contains(FirstDevice.ConsumeKey) && !_questFlags.Contains("SanctumIntroNewHaveQuestTexts") &&
        !_questFlags.Contains(FirstDevice.Points) && AscendancyNodes().Count == 0;

    private bool FirstDeviceReady
    {
        get
        {
            if (!_trialChoicePending || CampaignDevice(AscendancyTrialPoe2.Sekhemas) is null ||
                _questFlags.Contains(FirstDevice.Running) || _questFlags.Contains(FirstDevice.Used)) return false;
            if (!TrialRoutesOn) return true;
            if (!LaterActsTravel || !ClearedFirstFloor || !CanConfirmTrialClass) return false;
            var at = Walk.Cell(observationTime);
            return _objects.Any(o => o.TypePath == FirstAltar && o.Present(_questFlags)
                && Distance(at, (o.GridX, o.GridY)) <= TrialDeviceReach);
        }
    }
}
