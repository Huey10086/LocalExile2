using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private int[]? _chaosRoster;
    private int _chaosWave;
    private bool _chaosEntered;

    private bool ChaosClaimed => _questFlags.Contains("AscendancyPoints2") || _questFlags.Contains("AscendancyDevice2Used");

    private bool HasChaosKey => _questFlags.Contains(Trial.Held) && !_questFlags.Contains(Trial.Consumed)
        && _quests.QuestItemOf(Trial.Key) is { Held: Trial.Held, Used: Trial.Consumed }
        && _itemTypes.TryGetValue(Trial.Key, out var type)
        && _mainInventory.Items.Count(e => e.Item.TypeHash == type.Hash && e.Item.StackSize == 1) == 1;

    private Item? ChaosTrialKeyDrop(string varietyId) =>
        TrialRoutesOn && _area?.Id == Trial.Wetlands && varietyId == Trial.Chimera &&
        !_questFlags.Contains(Trial.Cleared) && !ChaosClaimed && !HadQuestItem(Trial.Key) &&
        _quests.QuestItemOf(Trial.Key) is { Held: Trial.Held, Used: Trial.Consumed } &&
        _itemTypes.TryGetValue(Trial.Key, out var type) ? Poe2Items.Create(type) : null;

    internal bool CanEnterChaosTrial() =>
        TrialRoutesOn && LaterActsQuests && _area?.Id == Trial.Airlock &&
        (ChaosRewardPending || !ChaosClaimed && (_questFlags.Contains(Trial.Cleared) || HasChaosKey));

    // Entry by the existing exit substitutes for the unwired Temple Offering window.
    // Carry the key through the attempt. Only verified completion hands it in.
    internal IReadOnlyList<byte[]> EnterChaosTrial(double now)
    {
        if (!TrialRoutesOn || !LaterActsQuests || !InWorld || _chaosEntered) return [];
        _chaosEntered = true;
        if (_area?.Id == Trial.Airlock && _questFlags.Contains(Trial.Running)) return FailChaosTrial();
        if (_area?.Id != Trial.Arena) return [];
        if (ChaosExpedition && !ChaosRoomsReady)
            return [.. FailChaosTrial(), InstanceShopPoe2.ChatLine("No safe trial route or reward data. Your key and rewards are unchanged.")];
        if (ChaosRewardPending)
            return [.. FailChaosTrial(), .. ChaosTreasury(now)];
        if (ChaosClaimed || _questFlags.Contains(Trial.Cleared) || !HasChaosKey ||
            CampaignDevice(AscendancyTrialPoe2.Chaos) is null || _quests.FlagRow(Trial.Consumed) is null)
            return FailChaosTrial();

        // Bind to this session's exact roster. Neither a copied boss variety nor a saved
        // "in progress" bit can substitute for beating the active members in order.
        var roster = new List<int>();
        foreach (var wave in Trial.Waves)
        {
            var matches = Enumerable.Range(0, _monsters.Count)
                .Where(k => _monsters[k].Placement == wave.Placement && _monsters[k].VarietyId == wave.Variety).ToArray();
            if (matches is not [var i] || !_dormant[i] || _monsters[i].Object.Life == 0) return FailChaosTrial();
            roster.Add(i);
        }
        _chaosRoster = [.. roster];
        _chaosWave = 0;
        if (ChaosExpedition && !BindChaosRooms(roster))
            return [.. FailChaosTrial(), InstanceShopPoe2.ChatLine("Missing trial monsters. Your key has been kept.")];
        var sent = new List<byte[]>();
        sent.AddRange(ClearTrialFlags("UltimatumFailedFromRuin", "UltimatumAllPlayersTakenRewardsEarly"));
        if (TrialChallengesOn)
        {
            _chaosRun = new();
            if (ChaosExpedition) sent.AddRange(ClearTrialFlags("UltimatumEncounterSurvive", "UltimatumEncounterCollect"));
            sent.AddRange(ClearTrialFlags("UltimatumBossSpawned", "UtlimatumMonstersSpawned"));
            sent.AddRange(SetQuestFlags([Trial.Opened, Trial.Running]));
        }
        else sent.AddRange(SetQuestFlags([Trial.Opened, Trial.Running, "UltimatumBossSpawned", "UtlimatumMonstersSpawned"]));
        sent.AddRange(NextChaosWave(now));
        return sent;
    }

    private IReadOnlyList<byte[]> NextChaosWave(double now)
    {
        int i = _chaosRoster![_chaosWave];
        if (!_dormant[i]) return FailChaosTrial();
        if (_chaosRun is { } run && run.Chosen.Count == _chaosWave)
            return [.. ClearTrialFlags("UltimatumBossSpawned", "UtlimatumMonstersSpawned"), .. ChaosChoices(run)];
        if (_chaosObjectives is not null) return EnterChaosRoom(now);
        var boss = _monsters[i].Object;
        return [.. SetQuestFlags(["UltimatumBossSpawned", "UtlimatumMonstersSpawned"]),
            .. WakeDormant(i, (boss.GridX, boss.GridY), now),
            InstanceShopPoe2.ChatLine($"Trial of Chaos ({_chaosWave + 1}/{Trial.Waves.Count}): {Trial.Waves[_chaosWave].Name}")];
    }

    internal IReadOnlyList<byte[]> ChaosTrialKill(int monster, double now)
    {
        if (_chaosRoster is not { } roster || (_chaosObjectives is null ? roster[_chaosWave] != monster : !ChaosExpeditionEnemy(monster)) ||
            _dormant[monster] || _monsterLife[monster] != 0) return [];
        if (!HasChaosKey || !_questFlags.Contains(Trial.Running) || _questFlags.Contains(Trial.Cleared) ||
            _questFlags.Contains("UltimatumFailedFromRuin") || _questFlags.Contains("UltimatumAllPlayersTakenRewardsEarly") ||
            CampaignDevice(AscendancyTrialPoe2.Chaos) is null) return FailChaosTrial();
        if (TrialChallengesOn)
        {
            if (_chaosRun?.Chosen.Count != _chaosWave + 1) return FailChaosTrial();
            if (ChaosTimeOrBoundaryFailure(_chaosRun, now) is { } failure) return ChaosDefeat(failure);
        }
        if (_chaosObjectives is { } objectives && _chaosWave < 3)
        {
            if (_chaosWave != 0 || objectives.Guards[0].Any(k => _monsterLife[k] != 0 || _dormant[k])) return [];
            return FinishChaosObjective(now);
        }
        if (++_chaosWave < roster.Length) return NextChaosWave(now);
        var result = ChaosExpedition ? ClearChaosRooms() : CompleteAscendancyTrial(AscendancyTrialPoe2.Chaos);
        _chaosRoster = null;
        _chaosRun = null;
        _chaosObjectives = null;
        if (ChaosRewardPending) return [.. result, .. ChaosTreasury(now), ChaosClearMessage()];
        return TrialChallengesOn && _questFlags.Contains(Trial.Cleared)
            ? [.. result, ChaosClearMessage()] : result;
    }

    internal IReadOnlyList<byte[]> FailChaosTrial()
    {
        if (!TrialRoutesOn || _area?.Id is not (Trial.Arena or Trial.Airlock)) return [];
        _chaosRun = null;
        var sent = new List<byte[]>();
        if (ChaosExpedition)
        {
            sent.AddRange(RetireChaosGuards(observationTime));
            _chaosObjectives = null;
            sent.AddRange(ClearTrialFlags("UltimatumEncounterSurvive", "UltimatumEncounterCollect"));
        }
        if (_chaosRoster is { } roster)
        {
            int i = roster[_chaosWave];
            _chaosRoster = null;
            if (_monsterLife[i] > 0 && _bosses.TryGetValue(i, out var boss))
            {
                sent.AddRange(PutBackWoken(boss, observationTime));
                sent.AddRange(LeaveFight(i, observationTime));
                boss.Fighting = false;
                boss.Attempt++;
            }
            else if (TrialChallengesOn && _monsterLife[i] > 0 && !_dormant[i])
            {
                // Data-driven monsters without a boss script need the same cleanup as LeaveFight.
                _dormant[i] = true;
                _monsterLife[i] = 0;
                _usedCorpses.Add(i);
                _monsterStates[i].Walk.Stop(observationTime);
                sent.Add(RemoveWorldObject(MonsterId(i)));
            }
        }
        sent.AddRange(ClearTrialFlags(Trial.Running, "UltimatumBossSpawned", "UtlimatumMonstersSpawned"));
        return sent;
    }
}
