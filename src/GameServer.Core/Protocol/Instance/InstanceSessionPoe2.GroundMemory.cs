using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The items on the ground across the entries into an area instance (<see cref="Poe2InstanceItems"/> keeps them in between).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The bosses killed whose drops have not fallen yet (DropDelayMs).
    private readonly Dictionary<int, Poe2DropContext> _dropsToCome = [];

    /// <summary>A one-time item left on the ground still sets its flag when it is picked up at a later entry, and its source gives no second one
    /// meanwhile (env <c>Game_POE2_ONCE_ITEMS_KEPT</c>, on unless "0"; ours, not recorded).</summary>
    public static bool OnceItemsKept { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ONCE_ITEMS_KEPT") != "0";

    /// <summary>Takes everything off the ground for the instance's next entry, a killed boss's drops still to fall included:
    /// nothing is left here. Without what its source gives again then (<see cref="GivenAgain"/>).</summary>
    public IReadOnlyList<WorldItemObjectPoe2> TakeGroundItems()
    {
        lock (_lock)
        {
            foreach (var (monster, context) in _dropsToCome) _ = DropLootNow(monster, context, observationTime).Count();
            _dropsToCome.Clear();
            List<WorldItemObjectPoe2> left = [.. _groundItems.OrderBy(g => g.Key).Where(g => !GivenAgain(g.Key, g.Value.Item))
                .Select(g => OnceItemsKept && _gemRewards.TryGetValue(g.Key, out var flag) ? g.Value with { Once = flag } : g.Value)];
            _groundItems.Clear();
            _gemRewards.Clear();
            _unseenItems.Clear();
            _falling.Clear();
            return left;
        }
    }

    /// <summary>Lays down what an earlier entry left in this instance; before the world is entered, whose messages create it.</summary>
    public void LayGroundItems(IReadOnlyList<WorldItemObjectPoe2> items)
    {
        lock (_lock)
            foreach (var item in items)
            {
                if (item.Once is { } flag && !_questFlags.Contains(flag)) _gemRewards[_nextItemId] = flag;
                _groundItems[_nextItemId++] = item.Once is null ? item : item with { Once = null };
                // A drop that fell as its session ended: its "dropped" flag may not have been saved. The entry sends the flags.
                if (_itemTypesByHash.GetValueOrDefault(item.Item.TypeHash) is { } type) _ = QuestItemDropped(type.Id).Count();
            }
    }

    // What is closed again at the next entry and gives its item anew: a quest chest (InitChests), the obelisks
    // (Poe2QuestObjects.Prepare: an artifact on the ground would let the last one open without the Rust King), and the wounded
    // man's weapon (WoundedManMessages).
    private bool GivenAgain(uint id, Item item)
    {
        if (id == _firstWeapon || _chestItems.ContainsKey(id)) return true;
        if (_itemTypesByHash.GetValueOrDefault(item.TypeHash)?.Id is not { } type || _quests.QuestItemOf(type) is null || _quests.HadItem(type, _questFlags)) return false;
        return _openedChests.Any(k => string.Equals(_chests[k].QuestDrop, type, StringComparison.OrdinalIgnoreCase))
            || Poe2QuestObjects.Runes.Contains(type) && _objects.Any(o => string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase));
    }

    // Those that lie there at the entry; the wounded man's weapon has its message already.
    private IEnumerable<byte[]> GroundItemMessages() =>
        _groundItems.Where(g => g.Key != _firstWeapon).SelectMany(g => GroundItemMessage(g.Key, g.Value, falls: false));
}
