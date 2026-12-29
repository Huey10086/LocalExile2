using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Gold is picked up by walking past it, without a click; no other item is. The server starts it: in 173 logs of real
/// clients every one of 366 heaps taken was named only by the click on it, and the client has no code of its own for the
/// coin but its label, its counter and its place outside the gamepad's "nearest item" (0x1411ab05e). The amount and the
/// sound come from the total alone (S→C 0x2db; the inventory panel's listener 0x140a49190 shows the change).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // How near is OUR CHOICE: no distance for gold is in the client's code, GameConstants or the coin's files. It is the
    // reach in which the client takes a clicked item without a step (PickupReach, with the client's line of sight, so not
    // through a wall). It runs before the tick's kills, so a heap is on the client before it is taken.
    private IEnumerable<byte[]> GoldTick(double now)
    {
        if (_playerLife <= 0 || _groundItems.Count == 0 || !_itemTypes.TryGetValue(Poe2Items.GoldCoin, out var coin)) return [];
        List<byte[]>? sent = null;
        var from = Walk.Cell(now);
        foreach (var (id, ground) in _groundItems)
        {
            if (ground.Item.TypeHash != coin.Hash || _falling.Contains(id) || !InRangeOf(from, (ground.GridX, ground.GridY), ItemObjectSize, ItemReach)) continue;
            AddGold(ground);
            (sent ??= []).AddRange(GroundItemGone(id));
        }
        if (sent is null) return [];
        // However many heaps: one total, and one save.
        sent.Add(GoldMessage());
        ProgressChanged();
        return sent;
    }

    // For the tests: an item lying in the area.
    internal uint LayDown(Item item, int x, int y)
    {
        lock (_lock)
        {
            _groundItems[_nextItemId] = new(x, y, item);
            return _nextItemId++;
        }
    }

    private void AddGold(WorldItemObjectPoe2 heap) => _gold = (uint)Math.Min(uint.MaxValue, (ulong)_gold + heap.Item.StackSize);
}
