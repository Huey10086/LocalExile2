using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The cells the drops of a kill, a chest or an object fall on, and a thrown item (<see cref="Poe2DropCells"/>).</summary>
public sealed partial class InstanceSessionPoe2
{
    // With OneCell all on the place, gold round it. Else one for each drop, in their order; a quest item gets the place itself, as it is what is looked for there. Free cells the player can
    // walk to straight from the place, so none behind a wall, a closed gate or in another room, and none where an item or gold lies.
    private IReadOnlyList<(int X, int Y)> DropCells((int X, int Y) at, IReadOnlyList<Item> drops, bool thrown = false)
    {
        if (drops.Count == 0) return [];
        var place = DropPlace(at);
        if (Poe2DropCells.OneCell && !thrown)
            return Poe2DropCells.Together(place, [.. drops.Select(IsGold)], _playerWalkable, (from, to) => LineBlockedAt(from, to, _playerWalkable) is null);
        var cells = Poe2DropCells.Find(place, drops.Count, _groundItems.Values.Select(g => (g.GridX, g.GridY)), _playerWalkable,
            (from, to) => LineBlockedAt(from, to, _playerWalkable) is null);
        var sorted = new (int X, int Y)[drops.Count];
        int next = 0;
        foreach (int i in Enumerable.Range(0, drops.Count).OrderBy(i => IsQuestDrop(drops[i]) ? 0 : 1)) sorted[i] = cells[next++];
        return sorted;
    }

    // What the character throws goes to a free cell: where the official server lays it was not recorded.
    private (int X, int Y) DropCell((int X, int Y) at, Item drop) => DropCells(at, [drop], thrown: true)[0];

    /// <summary>Env <c>Game_POE2_DROPS_IN_TURN</c>, on unless "0": what a boss, a chest or a strongbox drops falls one after the other, a boss's or
    /// chest's guaranteed piece last. Recorded on the official server, 28 Dec, 1.0.1: 104 of 106 gaps were 3 or 4 of its frames of 33 ms.</summary>
    public static bool DropsInTurn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DROPS_IN_TURN") != "0";
    public const double DropTurnSeconds = 0.1;

    // The items that lie there for the server but have not fallen for the client: leaving in between loses none.
    private readonly HashSet<uint> _falling = [];

    // The order in which they fall: the best piece last.
    private static List<Item> InTurn(List<Item> drops) => DropsInTurn ? [.. drops.OrderBy(d => d.Rarity)] : drops;

    // The n-th thing of a source comes to the ground: at once, or in its turn.
    private IEnumerable<byte[]> FallInTurn(uint id, WorldItemObjectPoe2 ground, int n, double now)
    {
        if (n == 0 || !DropsInTurn) return GroundItemMessage(id, ground);
        _falling.Add(id);
        Schedule(now + n * DropTurnSeconds, _ => _falling.Remove(id) && _groundItems.TryGetValue(id, out var there) ? GroundItemMessage(id, there) : []);
        return [];
    }

    /// <summary>Env <c>Game_POE2_FULL_BAG_FALLS</c>, on unless "0": an item there is no room for falls again on its cell, as a new object. Recorded on
    /// the official server, 28 Dec, 1.0.1, seven of seven.</summary>
    public static bool FullBagFalls { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FULL_BAG_FALLS") != "0";

    // The new object takes over what is remembered of the old one's source.
    private IEnumerable<byte[]> FallsAgain(uint id, WorldItemObjectPoe2 ground)
    {
        uint again = _nextItemId++;
        _groundItems[again] = ground;
        if (_gemRewards.Remove(id, out var gem)) _gemRewards[again] = gem;
        if (_chestItems.Remove(id, out var chest)) _chestItems[again] = chest;
        if (_firstWeapon == id) _firstWeapon = again;
        if (StrongboxItems.Remove(id)) StrongboxItems.Add(again);
        return [.. GroundItemMessage(again, ground), .. GroundItemGone(id)];
    }

    private bool IsGold(Item item) => _itemTypesByHash.GetValueOrDefault(item.TypeHash)?.Id == Poe2Items.GoldCoin;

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
