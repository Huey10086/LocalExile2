using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The cells the drops of a kill, a chest or an object fall on, and a thrown item (<see cref="Poe2DropCells"/>).</summary>
public sealed partial class InstanceSessionPoe2
{
    // One for each drop, in their order; a quest item gets the place itself, as it is what is looked for there. Free cells the player can
    // walk to straight from the place, so none behind a wall, a closed gate or in another room, and none where an item or gold lies.
    private IReadOnlyList<(int X, int Y)> DropCells((int X, int Y) at, IReadOnlyList<Item> drops)
    {
        if (drops.Count == 0) return [];
        var place = DropPlace(at);
        var cells = Poe2DropCells.Find(place, drops.Count, _groundItems.Values.Select(g => (g.GridX, g.GridY)), _playerWalkable,
            (from, to) => LineBlockedAt(from, to, _playerWalkable) is null);
        var sorted = new (int X, int Y)[drops.Count];
        int next = 0;
        foreach (int i in Enumerable.Range(0, drops.Count).OrderBy(i => IsQuestDrop(drops[i]) ? 0 : 1)) sorted[i] = cells[next++];
        return sorted;
    }

    private (int X, int Y) DropCell((int X, int Y) at, Item drop) => DropCells(at, [drop])[0];

    private bool IsQuestDrop(Item item) => _itemTypesByHash.GetValueOrDefault(item.TypeHash)?.Id is { } type && _quests.QuestItemOf(type) is not null;

    // The place itself. One nobody can stand on (a flying monster's over a pit): the nearest open cell, one the player
    // has a straight way to before others; far from any, it stays.
    private (int X, int Y) DropPlace((int X, int Y) at)
    {
        if (_playerWalkable is not { } open || open(at.X, at.Y)) return at;
        var player = Walk.Cell(observationTime);
        (int X, int Y)? near = null;
        for (int r = 1; r <= PickupReach; r++)
            for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x += Math.Abs(y) == r ? 1 : 2 * r)
                {
                    (int X, int Y) cell = (at.X + x, at.Y + y);
                    if (!open(cell.X, cell.Y)) continue;
                    if (LineBlockedAt(player, cell, open) is null) return cell;
                    near ??= cell;
                }
        return near ?? at;
    }
}
