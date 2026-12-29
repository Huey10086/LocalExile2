using GameServer.Core.World;
using Effect = GameServer.Core.World.Poe2Relics.Effect;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Local marked caches and relic offers stay spent across a failed pass/reconnect.
    // The game has at most one successful pass per floor; these markers have no client rows.
    private string MarketReceipt(SekhemasMarket market, string slot) =>
        $"{(_replay is null ? "local:sekhemas:" : ReplayReceiptPrefix)}{_area!.Id}:{market.Room}:{slot}";

    private byte[]? GiveMarketItem(MarketItem item, string receipt)
    {
        if (item.Type is not { } type || item.Reward is not { } reward || _questFlags.Contains(receipt) ||
            _quests.FlagRow(receipt) is not null || _mainInventory.Add(reward, type.Width, type.Height, type.MaxStack) is not { } delta)
            return null;
        _questFlags.Add(receipt);
        ItemsChanged();
        _onQuestFlags?.Invoke([.. _questFlags]);
        return delta;
    }

    private MarketItem? MarketRelic()
    {
        if (Poe2Relics.Roll(_itemTypes, AreaLevel, _random) is not { } relic) return null;
        // Wiki merchant prices by size. Use a single pre-rolled item for display and purchase.
        var type = relic.Type;
        return new(type.Name, (type.Width * type.Height + 1) * 100, Type: type, Reward: relic.Item);
    }

    private int MarketPrice(MarketItem item)
    {
        if (HasSekhemasEffect(83)) return 0;
        int percent = 100 + RelicStat(Effect.MerchantCost) +
            (HasSekhemasEffect(30) ? 50 : 0) - (HasSekhemasEffect(31) ? 50 : 0);
        int divisor = HasSekhemasEffect(114) ? 200 : 100;
        return Math.Max(0, (item.Cost * percent + divisor - 1) / divisor);
    }

    private List<MarketItem> MerchantStock(SekhemasMarket market)
    {
        int size = 5 + RelicStat(Effect.MerchantOptions);
        if (HasSekhemasEffect(91)) size = (size + 1) / 2;
        if (HasSekhemasEffect(105)) size = 1;
        var stock = new List<MarketItem>();
        bool final = market.Offer == RoomOffer.Reward && _area?.Id != Poe2HigherTrials.Twins;
        if (!_questFlags.Contains(MarketReceipt(market, "relic")) && MarketRelic() is { } relic) stock.Add(relic);
        if (final) return stock;
        stock.Add(new("Restore 25% Honour", 80));
        int[] pool = SekhemasPool(boon: true);
        _random.Shuffle(pool.AsSpan());
        foreach (int row in pool)
        {
            if (stock.Count >= size) break;
            // Boon prices and stock composition are local tuning.
            stock.Add(new(SekhemasEffectName(row), 100 + row % 4 * 25, row));
        }
        if (size == 1) return [stock[_random.Next(stock.Count)]];
        return stock;
    }

    private IReadOnlyList<byte[]> Trade(SekhemasMarket market, string[] words)
    {
        if (_sekhemas is not { } run) return [];
        market.Stock ??= MerchantStock(market);
        if (words is [_, "reroll"])
        {
            if (market.Rerolled || !HasSekhemasEffect(84))
                return [HonourLine(run, "Requires Chipped Dice. One reroll per shop.")];
            market.Rerolled = true;
            market.Stock = MerchantStock(market);
        }
        if (words is not [_, "buy", var number] || !int.TryParse(number, out int n) || n < 1 || n > market.Stock.Count)
        {
            var sent = new List<byte[]> { HonourLine(run, $"Balbala: {market.Water} water. /sekhemas buy N" +
                (HasSekhemasEffect(84) && !market.Rerolled ? " or /sekhemas reroll." : ".")) };
            int k = 0;
            foreach (var item in market.Stock)
                sent.Add(InstanceShopPoe2.ChatLine($"{++k}. {item.Name}: " + (item.Sold ? "sold" : $"{MarketPrice(item)} water")));
            if (k == 0) sent.Add(InstanceShopPoe2.ChatLine("No stock left. Use /sekhemas forge to exchange water for keys."));
            return sent;
        }

        var choice = market.Stock[n - 1];
        int cost = MarketPrice(choice);
        if (choice.Sold || market.Water < cost)
            return [HonourLine(run, choice.Sold ? "Sold." : $"Need {cost} water. Balance: {market.Water}.")];
        return SaveTrialRoom(() =>
        {
            var sent = new List<byte[]>();
            bool free = HasSekhemasEffect(83), interest = HasSekhemasEffect(85);
            if (choice.Reward is not null)
            {
                if (GiveMarketItem(choice, MarketReceipt(market, "relic")) is not { } delta)
                    return [HonourLine(run, "Make space and retry. No water spent.")];
                sent.Add(delta);
            }
            else if (choice.Boon is { } row)
            {
                if (!GrantSekhemasEffect(row)) return [HonourLine(run, "Boon unavailable. No water spent.")];
            }
            else if (RestoreHonour(run, Math.Max(1, run.Maximum / 4)) == 0)
                return [HonourLine(run, "Cannot restore honour. No water spent.")];

            if (free) RemoveSekhemasEffect(83);
            if (interest) RemoveSekhemasEffect(85);
            market.Water -= cost;
            choice.Sold = true;
            return [.. sent, .. TrialEffectMessages(run), HonourLine(run, $"Purchased {choice.Name}. {MarketBalance(market)}")];
        });
    }

    private IReadOnlyList<byte[]> Venerate(SekhemasMarket market, string[] words)
    {
        if (_sekhemas is not { } run) return [];
        if (market.ShrineUsed) return [HonourLine(run, "Shrine already used.")];
        if (words is not [_, _, "tabina" or "ahkeli" or "balbala" or "galai"])
            return [HonourLine(run, "/sekhemas shrine tabina: restore 10%, ahkeli: 25% and an affliction. Cost: 5 water."),
                InstanceShopPoe2.ChatLine(_area?.Id is Poe2HigherTrials.Ashar or Poe2HigherTrials.Zarokh
                    ? "Higher floor: /sekhemas shrine galai: restore 50%, gain a boon and cleanse an affliction."
                    : "/sekhemas shrine balbala: restore 10% and gain a boon.")];
        bool high = _area?.Id is Poe2HigherTrials.Ashar or Poe2HigherTrials.Zarokh;
        string name = words[2];
        if (name == "galai" && !high || name == "balbala" && high) return [HonourLine(run, "Shrine unavailable.")];
        if (market.Water < 5) return [HonourLine(run, "Need 5 water.")];
        int percent = name switch { "galai" => 50, "ahkeli" => 25, _ => 10 };
        if (HasSekhemasEffect(80)) percent += 30;
        bool holy = HasSekhemasEffect(79), costly = HasSekhemasEffect(93);
        int restored = RestoreHonour(run, Math.Max(1L, run.Maximum * (long)percent / 100) + RelicStat(Effect.Spring));
        if (restored == 0 && name is "tabina" or "ahkeli" && !holy)
            return [HonourLine(run, "Cannot restore honour. No water spent.")];
        market.Water -= 5;
        market.ShrineUsed = true;
        var sent = new List<byte[]>();
        void Grant(bool boon)
        {
            int row = RandomSekhemasEffect(boon);
            if (row >= 0 && GrantSekhemasEffect(row)) sent.Add(InstanceShopPoe2.ChatLine("Shrine: " + SekhemasEffectName(row)));
        }
        if (name == "galai")
        {
            var curses = run.Active.Rows.Where(r => SekhemasEffectsByRow.TryGetValue(r, out var e) && e.Category is 1 or 3).ToArray();
            if (curses.Length > 0)
            {
                int row = curses[_random.Next(curses.Length)];
                if (RemoveSekhemasEffect(row)) sent.Add(InstanceShopPoe2.ChatLine("Cleansed: " + SekhemasEffectName(row)));
            }
        }
        if (name == "ahkeli") Grant(false);
        if (name is "balbala" or "galai") Grant(true);
        if (holy) Grant(true);
        if (costly) Grant(false);
        return [.. sent, .. TrialEffectMessages(run), HonourLine(run, $"Shrine restored {restored}. {MarketBalance(market)}")];
    }
}
