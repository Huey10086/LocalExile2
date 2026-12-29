using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Server-local alternative to item drops. Each marker is persisted once per character in the
    // existing save scope. Poe2Quests.FlagRows only writes known table rows to the wire.
    public bool TrialTicketDrops { get; init; }
    private static string? HigherTicket(string? zone) => zone switch
    {
        Poe2HigherTrials.Twins or Poe2HigherTrials.Ashar => "local:sekhemas:ticket:6",
        Poe2HigherTrials.Zarokh => "local:sekhemas:ticket:8",
        _ => null
    };

    private bool HasHigherTicket(string? zone) => !TrialExpeditionsOn ||
        HigherTicket(zone) is { } ticket && _quests.FlagRow(ticket) is null && _questFlags.Contains(ticket);

    // Called in FinishHigherTrial's SaveTrial immediately before SetQuestFlags writes the award.
    // Travelling between the two intermediate floors or failing the challenge never spends a pass.
    private void SpendHigherTicket(string? zone)
    {
        if (TrialExpeditionsOn && HigherTicket(zone) is { } ticket && _quests.FlagRow(ticket) is null)
            _questFlags.Remove(ticket);
    }

    private IReadOnlyList<byte[]> EarnTrialTicket(int i)
    {
        if (!TrialTicketDrops || _trialMode != TrialModePoe2.Campaign || !InWorld || LeavingTo is not null ||
            _playerLife <= 0 || _area is not { Town: false } area || _monsterLife[i] != 0 ||
            (_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity) is not (MonsterRarity.Rare or MonsterRarity.Unique) ||
            area.Id is "G2_13" or Poe2ChaosTrial.Arena or Poe2ChaosTrial.Airlock ||
            area.Id.StartsWith("Sanctum_", StringComparison.Ordinal) ||
            area.Id.StartsWith("G3_10_", StringComparison.Ordinal) ||
            area.Id.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase) ||
            area.Id.Contains("Trialmaster", StringComparison.OrdinalIgnoreCase)) return [];

        int level = MapRun?.AreaLevel ?? area.Level;
        int points = AscendancyPointsTotal();
        bool repeat = points == 8 && level >= 75 && TrialCheckpoint is not null;
        bool upgrade = repeat && level >= 80 && !_questFlags.Contains(RepeatElite) && _quests.FlagRow(RepeatElite) is null;
        if (level < 60 || points != 4 && !(points == 6 && level >= 75) && !repeat) return [];
        string zone = points == 4 ? Poe2HigherTrials.Twins : Poe2HigherTrials.Zarokh;
        if ((repeat ? RepeatPass : HigherTicket(zone)) is not { } ticket || _questFlags.Contains(ticket) && !upgrade ||
            repeat && _questFlags.Contains(RepeatActive) || _quests.FlagRow(ticket) is not null ||
            !_questFlags.Contains(Poe2PassiveTree.HaveAscendancyFlag) || !_passiveRules || !_ascendancyOn ||
            !CanBecome(_passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass))) return [];
        for (int n = 1; n <= 4; n++)
        {
            bool earned = n <= points / 2;
            if (_questFlags.Contains($"AscendancyDevice{n}Used") != earned ||
                _questFlags.Contains($"AscendancyPoints{n}") != earned) return [];
        }
        return SaveTrial<IReadOnlyList<byte[]>>(() =>
        {
            _questFlags.Add(ticket);
            if (upgrade) _questFlags.Add(RepeatElite);
            _onQuestFlags?.Invoke([.. _questFlags]);
            return [InstanceShopPoe2.ChatLine(repeat
                ? $"Local Zarokh rematch pass ({(upgrade ? 80 : 75)}). At the Relic Altar use /trial repeat or /trial relic. No extra points."
                : $"Local Sekhemas pass earned for {points + 2} points. Return to the Relic Altar.")];
        });
    }
}
