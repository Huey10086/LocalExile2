using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Local route between the real G3_10 entrance and reward markers, not a reconstruction
/// of the client's Ultimatum rooms. Never use its inaccessible Trialmaster arenas.</summary>
public sealed record Poe2ChaosRooms((int X, int Y) Entrance, (int X, int Y) First, (int X, int Y) Second,
    (int X, int Y) Third, (int X, int Y) Last, ChestObjectPoe2 Chest)
{
    public const string ChestType = "Metadata/Chests/VaalStoneChest01";
    public const string Claimable = "UltimatumRewardsClaimable", Taken = "UltimatumRewardsTaken",
        OrbTaken = "UltimatumQuestBossVaalOrbTaken";
    public const string GuardType = "Metadata/Monsters/VaalHumanoids/VaalHumanoidBladeHands/VaalHumanoidBladeHands";
    public static int GuardCount(int wave) => wave switch { 0 => 4, 1 => 9, 2 => 2, _ => 0 };
    public static string GuardSlot(int wave, int i) => $"chaos-trial/guard/{wave}/{i}";

    public (int X, int Y) Centre(int wave) => wave switch
    {
        0 => First, 1 => Second, 2 => Third, 3 => Last, _ => throw new ArgumentOutOfRangeException(nameof(wave))
    };

    public (int X, int Y) Landing(int wave) =>
        (Centre(wave).X - Math.Sign(Chest.GridX - Entrance.X) * 24, Centre(wave).Y);
    public (int X, int Y) RewardLanding => (Chest.GridX - Math.Sign(Chest.GridX - Entrance.X) * 6, Entrance.Y);
}

public sealed partial class InstanceSessionPoe2
{
    public Poe2ChaosRooms? ChaosRooms { get; init; }
    private bool ChaosExpedition => TrialExpeditionsOn && TrialChallengesOn && TrialRoutesOn;
    private bool ChaosRewardPending => ChaosExpedition && _questFlags.Contains(Trial.Cleared) &&
        _questFlags.Contains(Trial.Consumed) && _questFlags.Contains(Poe2ChaosRooms.Claimable) &&
        !_questFlags.Contains(Poe2ChaosRooms.Taken) && !_questFlags.Contains(Poe2ChaosRooms.OrbTaken) &&
        !_questFlags.Contains("UltimatumQuestRewardsTaken");
    private bool ChaosRewardData => _quests.FlagRow(Poe2ChaosRooms.Claimable) is not null &&
        _quests.FlagRow(Poe2ChaosRooms.Taken) is not null && _quests.FlagRow(Poe2ChaosRooms.OrbTaken) is not null &&
        _itemTypes.TryGetValue(Poe2Crafting.VaalOrb, out var orb) && orb.Width == 1 && orb.Height == 1 && orb.MaxStack > 0;
    private bool IsChaosChest(int i) => ChaosExpedition && _area?.Id == Trial.Arena &&
        i >= 0 && i == _chests.Length - 1 && ChaosRooms?.Chest is { } reward &&
        _chests[i] is { TypePath: Poe2ChaosRooms.ChestType, Breakable: false, NoLoot: true } chest &&
        chest.GridX == reward.GridX && chest.GridY == reward.GridY;

    private bool CanApproachChaosChest(int i, double now) =>
        _playerLife > 0 && LeavingTo is null && (ChaosRewardPending || _chaosWave == 2 && _chaosRun?.Chosen.Count == 3) &&
        Distance(Walk.Cell(now), (_chests[i].GridX, _chests[i].GridY)) <= 60;

    private bool ChaosRoomsReady => ChaosRooms is { } rooms && IsChaosChest(_chests.Length - 1) &&
        ChaosRewardData && (_playerWalkable is null ||
            new[] { rooms.Entrance, rooms.RewardLanding, rooms.First, rooms.Second, rooms.Third, rooms.Last,
                rooms.Landing(0), rooms.Landing(1), rooms.Landing(2), rooms.Landing(3) }.All(c => _playerWalkable(c.X, c.Y)));

    // The quest key has four trials: clear, survive, retrieve cores, then one boss.
    // The guard variety, spawns, pressure waves and core hand-off points are local rules.
    private sealed class ChaosObjectives(int[][] groups)
    {
        public readonly int[][] Guards = groups;
        public int Summoned;
        public double Started;
        public int Delivered;
        public double? PickedUp;
        public int Drain;
        public int Completed;
    }

    private ChaosObjectives? _chaosObjectives;

    private bool BindChaosRooms(List<int> bosses)
    {
        int[][] groups = new int[3][];
        for (int wave = 0; wave < groups.Length; wave++)
        {
            groups[wave] = new int[Poe2ChaosRooms.GuardCount(wave)];
            for (int n = 0; n < groups[wave].Length; n++)
            {
                var slot = Poe2ChaosRooms.GuardSlot(wave, n);
                var found = Enumerable.Range(0, _monsters.Count).Where(i =>
                    _monsters[i].Placement == slot && _monsters[i].VarietyId == Poe2ChaosRooms.GuardType).ToArray();
                if (found is not [var k] || !_dormant[k] || _monsters[k].Object.Life == 0) return false;
                groups[wave][n] = k;
            }
        }
        _chaosObjectives = new(groups);
        _chaosRoster = [groups[0][0], groups[1][0], groups[2][0], bosses[_random.Next(bosses.Count)]];
        return true;
    }

    private bool ChaosExpeditionEnemy(int monster) => _chaosObjectives is { } objectives &&
        (_chaosWave < 3 ? objectives.Guards[_chaosWave].Contains(monster) : _chaosRoster![3] == monster);

    private IReadOnlyList<byte[]> SpawnChaosGuards(int count, double now)
    {
        var run = _chaosObjectives!;
        var group = run.Guards[_chaosWave];
        var sent = new List<byte[]>();
        while (count-- > 0 && run.Summoned < group.Length)
        {
            var i = group[run.Summoned++];
            var o = _monsters[i].Object;
            sent.AddRange(WakeDormant(i, (o.GridX, o.GridY), now));
        }
        return sent;
    }

    private IReadOnlyList<byte[]> RetireChaosGuards(double now)
    {
        if (_chaosObjectives is not { } run || _chaosWave >= 3) return [];
        var sent = new List<byte[]>();
        foreach (int i in run.Guards[_chaosWave])
        {
            if (_dormant[i] || _monsterLife[i] == 0) continue;
            _dormant[i] = true;
            _monsterLife[i] = 0;
            _usedCorpses.Add(i);
            _monsterStates[i].Walk.Stop(now);
            sent.Add(RemoveWorldObject(MonsterId(i)));
        }
        return sent;
    }

    private IReadOnlyList<byte[]> EnterChaosRoom(double now)
    {
        var run = _chaosObjectives!;
        run.Summoned = 0;
        run.Started = now;
        var sent = TakeInAreaTransition(ChaosRooms!.Landing(_chaosWave), now).ToList();
        if (_chaosWave == 3)
        {
            int boss = _chaosRoster![3];
            var name = Trial.Waves.Single(w => w.Variety == _monsters[boss].VarietyId).Name;
            sent.AddRange(SetQuestFlags(["UltimatumBossSpawned", "UtlimatumMonstersSpawned"]));
            sent.AddRange(WakeDormant(boss, ChaosRooms.Last, now));
            sent.Add(InstanceShopPoe2.ChatLine($"Trial 4/4: defeat {name}."));
            return sent;
        }
        if (_chaosWave == 1) sent.AddRange(SetQuestFlags(["UltimatumEncounterSurvive"]));
        if (_chaosWave == 2) sent.AddRange(SetQuestFlags(["UltimatumEncounterCollect"]));
        sent.AddRange(SetQuestFlags(["UtlimatumMonstersSpawned"]));
        sent.AddRange(SpawnChaosGuards(_chaosWave == 1 ? 3 : run.Guards[_chaosWave].Length, now));
        sent.Add(InstanceShopPoe2.ChatLine(ChaosGoal(run, now)));
        return sent;
    }

    private string ChaosGoal(ChaosObjectives run, double now) => _chaosWave switch
    {
        0 => $"Trial 1/4: defeat all monsters. {run.Guards[0].Count(i => _monsterLife[i] > 0)} left.",
        1 => $"Trial 2/4: survive for {Math.Max(0, Math.Ceiling(90 - now + run.Started))}s.",
        2 when run.PickedUp.HasValue => "Carrying a soul core! Return 48 cells towards the entrance to deliver it.",
        2 => $"Trial 3/4: bring three cores from the Vaal chest back to your landing. {run.Delivered}/3 delivered.",
        _ => "Trial 4/4: defeat the boss."
    };

    private IReadOnlyList<byte[]> FinishChaosObjective(double now)
    {
        var sent = RetireChaosGuards(now).ToList();
        sent.AddRange(ClearTrialFlags("UltimatumEncounterSurvive", "UltimatumEncounterCollect"));
        _chaosObjectives!.Completed++;
        _chaosWave++;
        sent.AddRange(NextChaosWave(now));
        return sent;
    }

    private IReadOnlyList<byte[]> ChaosObjectiveTick(ChaosObjectives run, double now)
    {
        if (_chaosWave == 1)
        {
            double elapsed = now - run.Started;
            if (elapsed >= 90) return FinishChaosObjective(now);
            if (elapsed >= run.Summoned * 10 && run.Summoned < 9)
                return [.. SpawnChaosGuards(3, now), InstanceShopPoe2.ChatLine(ChaosGoal(run, now))];
        }
        if (_chaosWave != 2 || ChaosRooms is not { } rooms) return [];
        var at = Walk.Cell(now);
        if (run.PickedUp is null)
        {
            if (Distance(at, (rooms.Chest.GridX, rooms.Chest.GridY)) > 9) return [];
            run.PickedUp = now;
            run.Drain = 0;
            return [InstanceShopPoe2.ChatLine(ChaosGoal(run, now))];
        }
        var sent = new List<byte[]>();
        while (run.Drain + 1 <= now - run.PickedUp && _playerLife > 0)
        {
            int loss = Math.Max(1, (int)((long)_maximumLife * Math.Min(100, ++run.Drain) / 100));
            sent.AddRange(GroundDamagePlayer(loss, now));
        }
        if (_playerLife <= 0) return [.. sent, .. FailChaosTrial()];
        if (Distance(at, rooms.Landing(2)) > 9) return sent;
        run.PickedUp = null;
        if (++run.Delivered == 3) return [.. sent, .. FinishChaosObjective(now)];
        return [.. sent, InstanceShopPoe2.ChatLine(ChaosGoal(run, now))];
    }

    // One atomic write: a qualified clear, consumption of the quest key and an unclaimed reward.
    private IReadOnlyList<byte[]> ClearChaosRooms() => SaveTrial<IReadOnlyList<byte[]>>(() =>
    {
        var result = CompleteAscendancyTrial(AscendancyTrialPoe2.Chaos);
        if (!_questFlags.Contains(Trial.Cleared) || !_questFlags.Contains(Trial.Consumed)) return result;
        return [.. result, .. SetQuestFlags([Poe2ChaosRooms.Claimable])];
    });

    private IReadOnlyList<byte[]> ChaosTreasury(double now) => [.. TakeInAreaTransition(ChaosRooms!.RewardLanding, now),
        InstanceShopPoe2.ChatLine("Local reward: click the Vaal stone chest for one Vaal Orb. /chaos return goes back to the entrance.")];

    // No ground drop and no instance-wide opened-chest cache. Claimability belongs to the character.
    private IReadOnlyList<byte[]> OpenChaosChest(int i)
    {
        if (!IsChaosChest(i) || !CanApproachChaosChest(i, observationTime) ||
            Distance(Walk.Cell(observationTime), (_chests[i].GridX, _chests[i].GridY)) > 10) return [];
        if (!ChaosRewardPending || !ChaosRewardData || _questFlags.Contains(Trial.Running) ||
            CampaignDevice(AscendancyTrialPoe2.Chaos) is null) return [];
        return SaveTrial<IReadOnlyList<byte[]>>(() =>
        {
            var type = _itemTypes[Poe2Crafting.VaalOrb];
            if (_mainInventory.Add(Poe2Items.Create(type, 1), type.Width, type.Height, type.MaxStack) is not { } added)
                return [InstanceShopPoe2.ChatLine("No space. Make room and retry the chest, or come back later.")];
            ItemsChanged();
            _questFlags.Remove(Poe2ChaosRooms.Claimable);
            var closed = _chests[i];
            _chests[i] = closed.Open();
            // The verified local chest interaction is also a claim point. Keep the exit for
            // players with a full inventory, an older clear or a delayed first ascendancy.
            var taken = SetQuestFlags([Poe2ChaosRooms.OrbTaken, Poe2ChaosRooms.Taken]).ToArray();
            var claim = UseTrialAltar(AscendancyTrialPoe2.Chaos);
            string reward = claim.Status == TrialAltarStatusPoe2.Awarded
                ? "Vaal Orb and two ascendancy points received." : "Vaal Orb received.";
            return [added, .. taken, .. claim.Messages,
                .. ChestOpenedMessages(ChestId(i), closed, _chests[i], PlayerId),
                InstanceShopPoe2.ChatLine(reward + " Use /chaos return, then take the exit.")];
        });
    }
}
