using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The campaign's one-time uncut gems (Poe2GemRewards), and the log of what drops (PORTING-POE2.md, wave 67).
public sealed partial class InstanceSessionPoe2
{
    // The one-time gems on the ground, by object id: the flag each sets when it is picked up.
    private readonly Dictionary<uint, string> _gemRewards = [];

    /// <summary>A line for each item a monster or a chest dropped, and one for a kill or an opened chest without any: the area,
    /// the source and its rarity, the item, its count, rarity and item level.</summary>
    public Action<string>? DropLog { get; set; }

    // The gem and the other items a monster or a chest gives this character once: until it has picked one up, and not while one lies here.
    // One without a flag comes beside the one before it.
    private List<(Item Item, string? Flag)> GemRewards(string source, int itemLevel)
    {
        List<(Item, string?)> given = [];
        if (MapRun is not null) return given;
        foreach (var other in Poe2GemRewards.Items.Where(r => r.Area == _area?.Id && r.Source.Equals(source, StringComparison.OrdinalIgnoreCase)))
        {
            if (TwinLives(other) || other.Recorded && !Poe2GemRewards.Recorded) continue;
            if (_questFlags.Contains(other.Flag) || _gemRewards.ContainsValue(other.Flag)
                || Poe2GemRewards.Roll(other, _itemTypes, _modTable, other.OfArea || other.Item == Poe2GemRewards.DjinnBarya ? _area!.Level : itemLevel, _random) is not { } item) continue;
            given.Add((item, other.Flag));
            if (other.With is not null && Poe2GemRewards.Roll(other with { Item = other.With, OneOf = null, Classes = null }, _itemTypes, _modTable, itemLevel, _random) is { } with) given.Add((with, null));
        }
        if (Poe2GemRewards.Of(_area?.Id, source) is not { } reward) return given;
        if (_questFlags.Contains(reward.Flag) || _gemRewards.ContainsValue(reward.Flag)) return given;
        if (_gemTable.UncutFor(reward.Kind, reward.Tier) is { } uncut && _itemTypes.TryGetValue(uncut.Id, out var type))
            given.Add((Poe2Items.Create(type), reward.Flag));
        return given;
    }

    private bool TwinLives(Poe2GemRewards.ItemReward reward) =>
        reward.Twin is { } twin && Enumerable.Range(0, _monsters.Count).Any(k => _monsterLife[k] > 0 && _monsters[k].VarietyId == twin);

    // The flags of a pair's defeat, with the second one's death.
    private IEnumerable<byte[]> PairDefeated(string varietyId) =>
        MapRun is null && Poe2GemRewards.Items.FirstOrDefault(r => r.BothDead is not null && r.Area == _area?.Id && r.Source.Equals(varietyId, StringComparison.OrdinalIgnoreCase)) is { } pair
            && !TwinLives(pair) ? SetQuestFlags(pair.BothDead!) : [];

    // The gem's flag goes to the client at once: its map marks the monster or the chest as done.
    private IEnumerable<byte[]> GemRewardTaken(uint item) => _gemRewards.Remove(item, out var flag) ? SetQuestFlags([flag]) : [];

    private void LogDrops(string source, string rarity, int itemLevel, IReadOnlyList<Item> drops)
    {
        if (DropLog is not { } log) return;
        string from = $"area {_area?.Id ?? "?"}, source {source} ({rarity})";
        if (drops.Count == 0) log($"{from}: nothing");
        foreach (var item in drops)
        {
            var type = _itemTypesByHash.GetValueOrDefault(item.TypeHash);
            log($"{from}: {type?.Name ?? "?"} x{Math.Max(1L, item.StackSize)} ({item.Rarity}, item level {itemLevel}) {type?.Id ?? $"0x{item.TypeHash:x8}"}");
        }
    }
}
