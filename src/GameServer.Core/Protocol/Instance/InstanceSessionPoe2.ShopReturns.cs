using System.Globalization;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The paid price is for the full purchase. Only the hashes added by that purchase are reversible.
    private sealed record ShopReceipt(string Id, string Name, uint Paid, HashSet<uint> Added);
    private readonly Dictionary<uint, ShopReceipt> _shopReceipts = [];
    private uint _lastReceipt;

    private void RetireShopReceipts(IEnumerable<uint> hashes)
    {
        if (_shopReceipts.Count == 0) return;
        var granted = hashes.ToHashSet();
        foreach (var id in _shopReceipts.Where(r => r.Value.Added.Overlaps(granted)).Select(r => r.Key).ToArray())
            _shopReceipts.Remove(id);
    }

    private IReadOnlyList<byte[]> ReceiptMessages(string id, string name, uint paid, IEnumerable<uint> added)
    {
        var messages = OwnedListMessages();
        if (paid == 0 || _lastReceipt == uint.MaxValue) return messages;
        uint ticket = ++_lastReceipt;
        _shopReceipts.Add(ticket, new(id, name, paid, added.ToHashSet()));
        if (!ExplainOfflineShopFailures) return messages;
        return [.. messages, PanelNotice($"Return new parts before leaving this area with /shopback {ticket}. Unequip them first.",
            $"已购买 {name}。离开本区前，卸下本次新增外观后输入 /shopback {ticket} 可退回 {Number(paid)} 点。")];
    }

    private bool TrySaveShop(uint points, IReadOnlyList<uint> owned)
    {
        try
        {
            _onShop?.Invoke(points, owned);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            ShopLog?.Invoke($"shop save rejected ({error.GetType().Name})");
            return false;
        }
    }

    private static byte[] ShopSaveError() =>
        PanelNotice("Could not save the shop change. Balance and ownership unchanged.", "商城保存失败，余额和已购商品未变动。");

    private IReadOnlyList<byte[]>? ShopReturnChat(string text)
    {
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals("/shopback", StringComparison.OrdinalIgnoreCase)) return null;
        if (words.Length == 1 || words[1].Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            const int perPage = 5;
            int page = 1, pages = Math.Max(1, (_shopReceipts.Count + perPage - 1) / perPage);
            if (words.Length > 3 || (words.Length == 3 && (!int.TryParse(words[2], NumberStyles.None,
                CultureInfo.InvariantCulture, out page) || page < 1 || page > pages)))
                return [PanelNotice($"Use /shopback list 1 to {pages}.", $"可用 /shopback list 页码 查看第 1 至 {pages} 页。")];
            var result = new List<byte[]> { PanelNotice(
                "Use /shopback <number> for a cosmetic or cosmetic pack. Unequip new parts first. Receipts expire on leaving.",
                "输入 /shopback 编号 可退回本区新购的个人外观或纯外观礼包。请先卸下新增部件，换区后失效。") };
            if (_shopReceipts.Count == 0) result.Add(PanelNotice("Nothing eligible.", "没有可退回的商品。"));
            foreach (var (ticket, entry) in _shopReceipts.OrderByDescending(r => r.Key).Skip((page - 1) * perPage).Take(perPage))
                result.Add(PanelNotice($"/shopback {ticket}  {entry.Name}  ({entry.Paid} points)",
                    $"/shopback {ticket}  {entry.Name}  （{entry.Paid} 点）"));
            if (page < pages) result.Add(PanelNotice($"Next page: /shopback list {page + 1}", $"下一页请输入 /shopback list {page + 1}"));
            return result;
        }
        if (words.Length != 2 || !uint.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !_shopReceipts.TryGetValue(id, out var receipt) || !receipt.Added.IsSubsetOf(_ownedMtx))
            return [PanelNotice("No current receipt. Use /shopback to list eligible items.", "编号无效或已失效。输入 /shopback 查看可退商品。")];
        if (_worn.Values.Any(w => receipt.Added.Contains(w.Hash)))
            return [PanelNotice("Unequip the new parts first.", "请先卸下本次新增的外观，再退回。")];
        if (receipt.Paid > InstanceShopPoe2.MaxPoints - _shopPoints)
            return [PanelNotice("Return would exceed the point limit.", "退回后余额将超过上限，商品已保留。")];

        uint next = _shopPoints + receipt.Paid;
        if (!TrySaveShop(next, [.. _ownedMtx.Where(hash => !receipt.Added.Contains(hash))])) return [ShopSaveError()];
        _shopReceipts.Remove(id);
        _ownedMtx.ExceptWith(receipt.Added);
        _shopPoints = next;
        measure?.Emit("shop_return", observationTime, PlayerId, null, new { receipt.Id, receipt.Paid, parts = receipt.Added.Count });
        ShopLog?.Invoke($"returned {receipt.Id} for {receipt.Paid} offline points, balance {next}");
        return [.. OwnedListMessages(), PanelNotice($"Returned {receipt.Name} for {receipt.Paid} points. Balance {Number(next)}.",
            $"已退回 {receipt.Name}，返还 {receipt.Paid} 点。当前余额 {Number(next)} 点。"), InstanceShopPoe2.Balance(next, GuildPoints)];
    }
}
