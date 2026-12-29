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
                return [InstanceShopPoe2.ChatLine($"试炼进度 {previous.Cleared}/8，荣誉 {previous.Pools.Honour}/{previous.Pools.Maximum}。/试炼 继续 或 /试炼 放弃")];
            if (AscendancyPointsTotal() == 8) return ReplayOptions();
            return [InstanceShopPoe2.ChatLine("点击圣物祭坛开启试炼。断线后回到此处，输入 /试炼 继续 或点击祭坛。")];
        }
        if (_area?.Id != Floor && !Poe2HigherTrials.IsFloor(_area?.Id)) return [];
        var sent = new List<byte[]>();
        if (_sekhemas is { } run) sent.Add(HonourLine(run, "/试炼 地图   /试炼 下一步   /试炼 离开"));
        if (TrialRoomResting)
        {
            sent.AddRange(TrialPathPreview());
            sent.Add(InstanceShopPoe2.ChatLine(TrialPathOptions.Count > 1 ? "选房 /试炼 左 或 /试炼 右" : "继续 /试炼 下一步"));
        }
        else if (SekhemasApproaching) sent.Add(RoomHint(now));
        if (_market is { } market && HasMarket && MarketRoomOpen(market))
        {
            sent.Add(MarketStatus(market));
            if (market.Offer is RoomOffer.Merchant or RoomOffer.Reward)
                sent.Add(InstanceShopPoe2.ChatLine("查看商品 /试炼 商店，购买示例 /试炼 购买 1"));
            if (market.Offer is RoomOffer.Cache or RoomOffer.Reward)
                sent.Add(InstanceShopPoe2.ChatLine("查看宝箱 /试炼 宝箱，开启示例 /试炼 宝箱 铜 1"));
        }
        if (ZarokhRewardPending) sent.Add(InstanceShopPoe2.ChatLine("清理背包后 /试炼 领奖，再使用传送门。"));
        if (_area?.Id == Floor && ClearedFirstFloor)
            sent.Add(InstanceShopPoe2.ChatLine(_questFlags.Contains(FirstDevice.Points) ? "升华点数已领取。/试炼 离开"
                : !NeedsTrialClass ? "职业已确认。再次点击升华祭坛领取两点升华点数。"
                : "点击升华祭坛后输入 /试炼 职业编号，再点祭坛领取点数。取消选择 /试炼 取消"));
        return sent.Count != 0 ? sent : [InstanceShopPoe2.ChatLine("试炼已结束。/试炼 离开")];
    }
}
