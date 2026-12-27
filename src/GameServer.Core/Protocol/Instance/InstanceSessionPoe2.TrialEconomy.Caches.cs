using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private static readonly string[] ChestTiers = ["bronze", "silver", "gold"];

    // A single Keth Forge interaction converts all leftover water. The guaranteed
    // minimum, rates and order are a local substitute for the unknown server roll.
    private IReadOnlyList<byte[]> ForgeKeys(SekhemasMarket market, string[] words)
    {
        if (_sekhemas is not { } run) return [];
        int gold = Math.Min(3, market.Water / 600);
        int silver = Math.Min(3, (market.Water - gold * 600) / 300);
        int bronze = Math.Min(3, (market.Water - gold * 600 - silver * 300) / 100);
        if (gold + silver + bronze == 0) return [HonourLine(run, "Keth Forge needs at least 100 water.")];
        if (words is not [_, "forge", "all"])
            return [HonourLine(run, $"/sekhemas forge all: consume ALL {market.Water} water for " +
                $"{bronze} bronze, {silver} silver, {gold} gold keys. Check /sekhemas chest before exchanging.")];
        market.Water = 0;
        for (int i = 0; i < bronze; i++) GainKey(0, pickup: false);
        for (int i = 0; i < silver; i++) GainKey(1, pickup: false);
        for (int i = 0; i < gold; i++) GainKey(2, pickup: false);
        return [HonourLine(run, MarketBalance(market))];
    }

    // Local subset of 1.0.1 MarakethSanctum caches: currency, mysterious, relic.
    // Grant ordinary stackable currency or a rolled magic relic with existing serializers.
    private MarketItem?[] ChestContents()
    {
        MarketItem? Currency(string id)
        {
            if (!_itemTypes.TryGetValue(id, out var t) || t.Id != id || t.Width != 1 || t.Height != 1 ||
                t.MaxStack <= 1 || t.DropLevel > AreaLevel || !t.Components.Contains("Base") ||
                !t.Components.Contains("Stack")) return null;
            return new(t.Name, 0, Type: t, Reward: Poe2Items.Create(t, 1));
        }
        return [
            Currency(Poe2Currency.OrbOfTransmutation), Currency(Poe2Currency.OrbOfAugmentation), MarketRelic(),
            Currency(Poe2Crafting.RegalOrb), Currency(Poe2Crafting.OrbOfAlchemy), MarketRelic(),
            Currency(Poe2Crafting.ExaltedOrb), Currency(Poe2Crafting.ChaosOrb), MarketRelic()
        ];
    }

    private IReadOnlyList<byte[]> OpenKeyChest(SekhemasMarket market, string[] words, double now)
    {
        if (_sekhemas is not { } run) return [];
        string receipt(int i) => MarketReceipt(market, market.Offer == RoomOffer.Cache ? "bonus" : $"cache:{i}");
        market.Chests ??= ChestContents();
        bool available(int i) => market.Chests[i] is not null && !_questFlags.Contains(receipt(i));
        bool pledge = HasSekhemasEffect(112) && !_questFlags.Contains(MarketReceipt(market, "guile"));
        int tier = words.Length >= 3 ? Array.IndexOf(ChestTiers, words[2]) : -1;
        if (tier < 0)
        {
            var sent = new List<byte[]> { HonourLine(run, MarketBalance(market) +
                (market.Offer == RoomOffer.Cache ? " Pick one bonus cache." : "")) };
            for (int n = 0; n < 3; n++)
            {
                var names = Enumerable.Range(n * 3, 3).Where(available).Select(i => $"{i % 3 + 1} {market.Chests[i]!.Name}");
                sent.Add(InstanceShopPoe2.ChatLine($"/sekhemas chest {ChestTiers[n]} N: {string.Join(", ", names.DefaultIfEmpty("none"))}"));
            }
            if (pledge) sent.Add(InstanceShopPoe2.ChatLine("Append 'free' to open without a key once. Costs 100 physical damage."));
            return sent;
        }
        int index = -1;
        if (words.Length == 3) index = Enumerable.Range(tier * 3, 3).FirstOrDefault(available, -1);
        else if (int.TryParse(words[3], out int choice) && choice is >= 1 and <= 3)
            index = tier * 3 + choice - 1;
        bool free = words is [_, _, _, _, "free"];
        if (index < 0 || !available(index) || words.Length > 4 && !free)
            return [HonourLine(run, "Cache unavailable. Check /sekhemas chest.")];
        if (free ? !pledge : market.Keys[tier] <= 0)
            return [HonourLine(run, free ? "No keyless opening available." : $"Requires a {ChestTiers[tier]} key.")];
        if (free && SekhemasChoosing)
            return [HonourLine(run, "Choose your guardian challenge before opening a cache without a key.")];

        return SaveTrial<IReadOnlyList<byte[]>>(() =>
        {
            var item = market.Chests[index]!;
            if (GiveMarketItem(item, receipt(index)) is not { } delta)
                return [HonourLine(run, "Make space and retry. Cache and key kept.")];
            var sent = new List<byte[]> { delta };
            if (free)
            {
                _questFlags.Add(MarketReceipt(market, "guile"));
                _onQuestFlags?.Invoke([.. _questFlags]);
                int cost = CombatRules ? MitigatePart(Poe2DamageType.Physical, 100, now) : 100;
                sent.AddRange(GroundDamagePlayer(cost, now));
            }
            else market.Keys[tier]--;
            if (HasMarket && market.Offer == RoomOffer.Cache && !HasSekhemasEffect(22)) GainWater(35, found: true);
            sent.Add(InstanceShopPoe2.ChatLine("Cache: " + item.Name + (HasMarket ? ". " + MarketBalance(market) : "")));
            return sent;
        });
    }
}
