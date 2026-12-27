using GameServer.Core.World;
using Higher = GameServer.Core.World.Poe2HigherTrials;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Local continuation after the two campaign awards. The game data supplies the
    // bosses, areas and two-point flags. Portal-based progression is a server variant.
    private const string HigherStarted = "Sanctum-KillBossEntered";
    private const string TwinsCleared = "Sanctum-KillBossCompleted";
    private HashSet<int>? _higherGuardians;
    private bool _higherRoomWon;

    private bool CanAttemptHigher(string? zone)
    {
        if (!TrialRoutesOn || !TrialChallengesOn || !LaterActsTravel || !_ascendancyOn || !_passiveRules ||
            !InWorld || _playerLife <= 0 || LeavingTo is not null || !Higher.IsFloor(zone) ||
            !_questFlags.Contains(Poe2PassiveTree.HaveAscendancyFlag) ||
            !CanBecome(_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass)) ||
            _quests.FlagRow(HigherStarted) is null || _quests.FlagRow(TwinsCleared) is null) return false;
        bool replay = TrialExpeditionsOn && zone == Higher.Zarokh && AscendancyPointsTotal() == 8;
        int device = replay ? 5 : zone == Higher.Zarokh ? 4 : 3;
        for (int n = 1; n <= 4; n++)
        {
            string used = $"AscendancyDevice{n}Used", points = $"AscendancyPoints{n}";
            if (_quests.FlagRow(points) is null || _quests.FlagRow(used) is null ||
                _passiveTree.AscendancyPoints([points]) != 2 ||
                _questFlags.Contains(used) != (n < device) || _questFlags.Contains(points) != (n < device))
                return false;
        }
        return AscendancyPointsTotal() == 2 * (device - 1) &&
            (replay ? CanReplayZarokh : !TrialExpeditionsOn || HasHigherTicket(zone));
    }

    private IReadOnlyList<byte[]> OpenHigherTrial()
    {
        if (TrialExpeditionsOn && AscendancyPointsTotal() == 8) return ReplayOptions();
        string zone = _questFlags.Contains("AscendancyPoints3") ? Higher.Zarokh : Higher.Twins;
        if (TrialExpeditionsOn && _questFlags.Contains("AscendancyPoints2") && !_questFlags.Contains("AscendancyPoints4")
            && !HasHigherTicket(zone))
            return [InstanceShopPoe2.ChatLine($"Earn a local pass by killing a rare or unique monster in a level {(zone == Higher.Twins ? 60 : 75)}+ area.")];
        if (!CanAttemptHigher(zone) || Poe2Areas.ById(zone) is not { } target ||
            zone == Higher.Twins && Poe2Areas.ById(Higher.Ashar) is null)
            return [InstanceShopPoe2.ChatLine("The next challenge needs both campaign rewards and an eligible class.")];
        _questFlags.Remove(TwinsCleared);
        _questFlags.Remove(HigherStarted);
        var sent = SetQuestFlags([HigherStarted]).ToList();
        if (LeaveFor(target.Hash) is { } move) sent.Add(move);
        return sent;
    }

    private IReadOnlyList<byte[]> StartHigherTrial(double now)
    {
        string? zone = _area?.Id;
        if (!CanAttemptHigher(zone) || !_questFlags.Contains(HigherStarted) ||
            (zone == Higher.Ashar) != _questFlags.Contains(TwinsCleared) ||
            SekhemasRewardLanding is not { } landing || _playerWalkable?.Invoke(landing.X, landing.Y) == false)
            return AbandonHigherTrial();
        var roster = new HashSet<int>();
        foreach (string id in Higher.Guardians(zone))
        {
            var matches = Enumerable.Range(0, _monsters.Count).Where(i =>
                _monsters[i].Placement == Higher.Slot(id) && _monsters[i].VarietyId == id).ToArray();
            if (matches is not [var index] || !MonsterAlive(index) || !roster.Add(index)) return AbandonHigherTrial();
        }
        _higherGuardians = roster;
        if (TrialExpeditionsOn)
        {
            if (!PrepareTrialRooms()) return AbandonHigherTrial();
            if (RestoreTrialRoom(now) is { } resumed) return resumed;
            if (zone == Higher.Zarokh && AscendancyPointsTotal() == 8) return StartZarokhReplay(now);
            var start = StartHigherHonour(now);
            return _sekhemas is null || LeavingTo is not null ? start : [.. start, .. StartTrialRoom(now)];
        }
        string objective = zone switch
        {
            Higher.Twins => "Defeat both sentinels, then take the portal to Ashar.",
            Higher.Ashar => "Defeat Ashar, then take the portal for your third pair of points.",
            _ => "Defeat Zarokh, then take the portal for your fourth pair of points."
        };
        return [InstanceShopPoe2.ChatLine(objective + " /trial leave ends the attempt.")];
    }

    private IReadOnlyList<byte[]> HigherGuardianKilled(int i, double now)
    {
        if (_higherGuardians is not { } targets || _monsterLife[i] != 0 || !targets.Contains(i)) return [];
        if (!CanAttemptHigher(_area?.Id) || SekhemasRewardLanding is not { } landing ||
            !_questFlags.Contains(HigherStarted) || _playerWalkable?.Invoke(landing.X, landing.Y) == false)
            return FailTrialRoute();
        var boss = TrialExpeditionsOn ? CompleteSekhemasBoss(i) : [];
        if (TrialExpeditionsOn && (_sekhemas is null || _playerLife <= 0)) return boss;
        targets.Remove(i);
        if (targets.Count != 0) return [.. boss, InstanceShopPoe2.ChatLine("One sentinel remains.")];
        _higherGuardians = null;
        _higherRoomWon = true;
        return [.. boss, .. (TrialExpeditionsOn ? SaveTrial(FinishSekhemasMarket) : Array.Empty<byte[]>()),
            .. (TrialExpeditionsOn && _area?.Id == Higher.Zarokh ? PrepareZarokhLoot() : Array.Empty<byte[]>()),
            .. TakeInAreaTransition(landing, now),
            InstanceShopPoe2.ChatLine("Challenge complete. Use the floor portal to continue.")];
    }

    private bool CanLeaveHigher(ushort destination) =>
        _higherRoomWon && CanAttemptHigher(_area?.Id) && _questFlags.Contains(HigherStarted) &&
        (_area?.Id == Higher.Ashar) == _questFlags.Contains(TwinsCleared) &&
        Poe2Areas.ByHash(destination)?.Id == (_area?.Id == Higher.Twins ? Higher.Ashar : "G2_13");

    private IReadOnlyList<byte[]> FinishHigherTrial(ushort destination)
    {
        if (!CanLeaveHigher(destination)) return [];
        _higherRoomWon = false;
        if (_area?.Id == Higher.Twins)
        {
            if (TrialExpeditionsOn) CarrySekhemasToAshar();
            return [.. SetQuestFlags([TwinsCleared])];
        }
        if (_replay is not null)
        {
            ForgetTrialCheckpoint();
            _questFlags.Remove(RepeatActive);
            _questFlags.Remove(RepeatElite);
            return ClearTrialFlags(HigherStarted, TwinsCleared);
        }
        if (TrialExpeditionsOn) SpendHigherTicket(_area?.Id);
        ForgetTrialCheckpoint();
        int device = _area?.Id == Higher.Ashar ? 3 : 4;
        _questFlags.Remove(HigherStarted);
        _questFlags.Remove(TwinsCleared);
        return [.. SetQuestFlags([$"AscendancyDevice{device}Used", $"AscendancyPoints{device}"])];
    }

    private IReadOnlyList<byte[]> EndHigherTrial()
    {
        if (_questFlags.Remove(RepeatActive)) _questFlags.Remove(RepeatElite);
        ForgetTrialCheckpoint();
        _higherGuardians = null;
        _higherRoomWon = false;
        var retired = RetireTrialGuards(observationTime);
        _roomIndex = -1;
        return [.. retired, .. ResetSekhemas(), .. ClearTrialFlags(HigherStarted, TwinsCleared)];
    }

    private IReadOnlyList<byte[]> AbandonHigherTrial()
    {
        var sent = EndHigherTrial().ToList();
        if (Poe2Areas.ById("G2_13") is { } home && LeaveFor(home.Hash) is { } move) sent.Add(move);
        return sent;
    }
}
