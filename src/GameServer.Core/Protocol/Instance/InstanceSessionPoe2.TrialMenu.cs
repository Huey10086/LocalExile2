using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Reuse the verified chat handlers and the same altar, inventory and position checks.
    private static string TrialAlias(string text)
    {
        var args = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (args.Length < 2) return "/trial";
        args[0] = "/trial";
        args[1] = args[1] switch
        {
            "左" => "left", "右" => "right", "地图" => "route", "下一步" => "next", "状态" => "status",
            "商店" => "shop", "购买" => "buy", "宝箱" => "chest", "钥匙" => "market", "锻造" => "forge",
            "继续" => "resume", "放弃" => "abandon", "离开" => "leave", "取消" => "cancel",
            "重赛" => "repeat", "圣物" => "relic", "确认" => "confirm", "领奖" => "loot", _ => args[1]
        };
        if (args.Length >= 3 && args[1] == "chest")
            args[2] = args[2] switch { "铜" => "bronze", "银" => "silver", "金" => "gold", _ => args[2] };
        return string.Join(' ', args);
    }

    private IReadOnlyList<byte[]> TrialMenu(double now)
    {
        if (_playerLife <= 0 || LeavingTo is not null) return [];
        if (_area?.Id == "G2_13")
        {
            if (EligibleCheckpoint() is { } previous)
                return [InstanceShopPoe2.ChatLine($"Trial progress {previous.Cleared}/8, honour {previous.Pools.Honour}/{previous.Pools.Maximum}. /trial resume or /trial abandon")];
            if (AscendancyPointsTotal() == 8) return ReplayOptions();
            return [InstanceShopPoe2.ChatLine("Click the relic altar to begin the trial. After a disconnect come back here and use /trial resume or click the altar.")];
        }
        if (_area?.Id != Floor && !Poe2HigherTrials.IsFloor(_area?.Id)) return [];
        var sent = new List<byte[]>();
        if (_sekhemas is { } run) sent.Add(HonourLine(run, "/trial route   /trial next   /trial leave"));
        if (TrialRoomResting)
        {
            sent.AddRange(TrialPathPreview());
            sent.Add(InstanceShopPoe2.ChatLine(TrialPathOptions.Count > 1 ? "Choose a room: /trial left or /trial right" : "Go on: /trial next"));
        }
        else if (SekhemasApproaching) sent.Add(RoomHint(now));
        if (_market is { } market && HasMarket && MarketRoomOpen(market))
        {
            sent.Add(MarketStatus(market));
            if (market.Offer is RoomOffer.Merchant or RoomOffer.Reward)
                sent.Add(InstanceShopPoe2.ChatLine("See the goods: /trial shop. To buy: /trial buy 1"));
            if (market.Offer is RoomOffer.Cache or RoomOffer.Reward)
                sent.Add(InstanceShopPoe2.ChatLine("See the chests: /trial chest. To open one: /trial chest bronze 1"));
        }
        if (ZarokhRewardPending) sent.Add(InstanceShopPoe2.ChatLine("Make room in the inventory, use /trial loot, then the portal."));
        if (_area?.Id == Floor && ClearedFirstFloor)
            sent.Add(InstanceShopPoe2.ChatLine(_questFlags.Contains(FirstDevice.Points) ? "The ascendancy points are claimed. /trial leave"
                : !NeedsTrialClass ? "The class is confirmed. Click the ascendancy altar again to claim two points."
                : "Click the ascendancy altar, enter /trial and the number of the class, then click it again for the points. /trial cancel takes the choice back."));
        return sent.Count != 0 ? sent : [InstanceShopPoe2.ChatLine("The trial is over. /trial leave")];
    }
}
