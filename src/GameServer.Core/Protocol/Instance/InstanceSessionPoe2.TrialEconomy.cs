using GameServer.Core.World;
using Effect = GameServer.Core.World.Poe2Relics.Effect;

namespace GameServer.Core.Protocol.Instance;

// Stored atomically with the one-use, character-bound Twins -> Ashar transfer.
// A failed run, a fresh pass, and the Chaos trial never inherit this wallet.
public sealed partial class SekhemasCarryPoe2
{
    internal sealed partial record State
    {
        internal int Water;
        internal int[] Keys = [0, 0, 0];
    }
}

public sealed partial class InstanceSessionPoe2
{
    // Trial of the Sekhemas: https://www.poe2wiki.net/wiki/Trial_of_the_Sekhemas
    // Local 1.0.1 SanctumPersistentEffects, Stats and MarakethSanctum chests.
    // Room distribution, water amounts, loot rolls and exchange rates are local.
    private enum RoomOffer { Fountain, Bronze, Shrine, Merchant, Silver, LargeFountain, Cache, Reward }
    private sealed class SekhemasMarket
    {
        internal int Water, Settled, Room = -1;
        internal int[] Keys = [0, 0, 0];
        internal HashSet<string> Kills = [];
        internal RoomOffer? Offer;
        internal bool Rerolled, ShrineUsed;
        internal List<MarketItem>? Stock;
        internal MarketItem?[]? Chests;
    }

    private sealed record MarketItem(string Name, int Cost, int? Boon = null,
        Poe2Items.ItemType? Type = null, Item? Reward = null)
    {
        internal bool Sold;
    }

    private SekhemasMarket? _market;
    private bool HasMarket => TrialRoutesOn && TrialChallengesOn && TrialExpeditionsOn && InWorld &&
        _playerLife > 0 && LeavingTo is null && _sekhemas is { Honour: > 0, Relics: not null } &&
        _market is not null && (_area?.Id == Floor || Poe2HigherTrials.IsFloor(_area?.Id));
    internal int SekhemasWater => HasMarket ? _market!.Water : 0;
    internal IReadOnlyList<int> SekhemasKeys => HasMarket ? _market!.Keys : [0, 0, 0];

    partial void StartSekhemasMarket() =>
        _market = new() { Water = Math.Max(0, RelicStat(Effect.StartingWater)) };

    partial void CarrySekhemasMarket(SekhemasCarryPoe2.State carry, bool restore)
    {
        if (_market is not { } market) return;
        if (restore)
        {
            market.Water = carry.Water;
            market.Keys = [.. carry.Keys];
        }
        else
        {
            carry.Water = market.Water;
            carry.Keys = [.. market.Keys];
        }
    }

    private bool MarketChance(int percent) => percent > 0 && _random.Next(100) < percent;

    // Only found water gets multipliers. Fixed grants (hits, relics) and costs don't.
    private void GainWater(int amount, bool found = false)
    {
        if (amount <= 0 || _market is not { } market || HasSekhemasEffect(53)) return;
        long value = amount;
        if (found)
        {
            if (HasSekhemasEffect(55)) value *= 2;
            if (HasSekhemasEffect(56)) value *= 2;
            if (HasSekhemasEffect(9)) value = value * 3 / 2;
            if (HasSekhemasEffect(4)) value /= 2;
        }
        market.Water = (int)Math.Min(market.Water + value, int.MaxValue);
    }

    partial void SekhemasWaterHit(int damage)
    {
        if (!HasMarket || damage <= 0 || _market is not { } market || market.Offer == RoomOffer.Reward) return;
        if (HasSekhemasEffect(10)) GainWater(2);
        if (HasSekhemasEffect(11)) market.Water = Math.Max(0, market.Water - 20);
    }

    private int RandomKey() => _random.Next(100) switch { < 65 => 0, < 92 => 1, _ => 2 };

    private void GainKey(int tier, bool pickup = true)
    {
        if (_market is not { } market || _sekhemas is not { } run) return;
        int count = 1;
        if (pickup)
        {
            if (MarketChance(RelicStat(Effect.AdditionalKey))) count++;
            if (HasSekhemasEffect(86)) count++;
            if (RemoveSekhemasEffect(77)) count++;
        }
        market.Keys[tier] += count;
        RestoreHonour(run, (long)count * RelicStat(Effect.KeyHonour));
    }

    partial void SekhemasAfflictionGranted()
    {
        if (HasMarket && HasSekhemasEffect(115)) GainKey(RandomKey(), pickup: false);
    }

    private void SekhemasMarketKill(int i)
    {
        if (!HasMarket || _market is not { } market || market.Offer == RoomOffer.Reward ||
            i < 0 || i >= _monsters.Count || _monsterLife[i] != 0) return;
        bool boss = SekhemasBossIndex(i);
        if (!boss && (!SekhemasApproaching || !IsRoomEnemy(i) || _dormant[i])) return;
        // Monster indices can change on reconnect. Trial placements are stable, unique slots.
        if (!market.Kills.Add(_monsters[i].Placement ?? $"legacy:{i}")) return;
        bool rare = (_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity) is MonsterRarity.Rare or MonsterRarity.Unique;
        if ((boss || rare) && !HasSekhemasEffect(13) && !HasSekhemasEffect(114))
            GainWater((boss ? 80 : 30) * (MarketChance(RelicStat(Effect.DoubleMonsterWater)) ? 2 : 1), found: true);
        if (_random.Next(10000) < (rare ? 8 : 2) * (100 + RelicStat(Effect.KeyDrop))) GainKey(RandomKey());
    }

    private static string SekhemasRoomReward(int roomIndex, string kind) => (RoomOffer)roomIndex switch
    {
        RoomOffer.Fountain => "Water Fountain", RoomOffer.Bronze => "Bronze Key",
        RoomOffer.Shrine => "Maraketh Shrine", RoomOffer.Merchant => "Merchant",
        RoomOffer.Silver => "Silver Key", RoomOffer.LargeFountain => "Large Water Fountain",
        RoomOffer.Cache => "Bonus Cache", _ => ""
    };

    private static void BeginMarketRoom(SekhemasMarket market, RoomOffer offer)
    {
        market.Offer = offer;
        market.Room = (int)offer;
        market.Stock = null;
        market.Chests = null;
        market.Rerolled = market.ShrineUsed = false;
    }

    private void MarketRoomEffects(SekhemasMarket market)
    {
        GainWater(RelicStat(Effect.WaterPerRoom));
        if (HasSekhemasEffect(85)) GainWater(market.Water / 10);
        if (HasSekhemasEffect(12)) market.Water = Math.Max(0, market.Water - 30);
    }

    private IReadOnlyList<byte[]> SettleSekhemasRoom(int roomIndex, string kind)
    {
        if (!HasMarket || _market is not { } market || market.Offer == RoomOffer.Reward ||
            roomIndex < 0 || roomIndex >= 7 || _roomIndex != roomIndex || TrialRooms.Count != 7 ||
            TrialRooms[roomIndex].Kind != kind || (market.Settled & (1 << roomIndex)) != 0) return [];
        market.Settled |= 1 << roomIndex;
        BeginMarketRoom(market, (RoomOffer)roomIndex);
        switch (market.Offer)
        {
            case RoomOffer.Fountain:
            case RoomOffer.LargeFountain:
                // Row 22 says chests, but the underlying stat is sanctum_no_gold_from_fountains.
                if (!HasSekhemasEffect(22))
                    GainWater((market.Offer == RoomOffer.Fountain ? 200 : 320) *
                        (MarketChance(RelicStat(Effect.DoubleFountainWater)) ? 2 : 1), found: true);
                break;
            case RoomOffer.Bronze: GainKey(0); break;
            case RoomOffer.Silver: GainKey(1); break;
        }
        MarketRoomEffects(market);
        return [MarketStatus(market)];
    }

    private IReadOnlyList<byte[]> FinishSekhemasMarket()
    {
        if (!HasMarket || _market is not { } market || market.Offer == RoomOffer.Reward ||
            (_area?.Id == Floor ? _sekhemas?.Stage != SekhemasStage.Won || !ClearedFirstFloor : !_higherRoomWon))
            return [];
        BeginMarketRoom(market, RoomOffer.Reward);
        GainKey(_area?.Id is Poe2HigherTrials.Ashar or Poe2HigherTrials.Zarokh ? 2 : 1);
        MarketRoomEffects(market);
        if (HasSekhemasEffect(34)) market.Water = 0;
        if (MarketChance(RelicStat(Effect.UpgradeKey)))
        {
            int tier = market.Keys[0] > 0 ? 0 : 1;
            if (market.Keys[tier] > 0) { market.Keys[tier]--; market.Keys[tier + 1]++; }
        }
        return [MarketStatus(market), InstanceShopPoe2.ChatLine(_area?.Id == Poe2HigherTrials.Twins
            ? "Water and keys will travel to Ashar. Spend or save before taking the portal."
            : "Spend your water and keys before leaving. Unspent balances expire.")];
    }

    private bool MarketRoomOpen(SekhemasMarket market) =>
        market.Offer == RoomOffer.Reward || market.Room >= 0 && (_trialPath is null || TrialRoomResting);

    private static string MarketBalance(SekhemasMarket market) =>
        $"Sacred Water {market.Water}. Keys: {market.Keys[0]} bronze / {market.Keys[1]} silver / {market.Keys[2]} gold.";

    private byte[] MarketStatus(SekhemasMarket market) => InstanceShopPoe2.ChatLine(MarketBalance(market) +
        (!MarketRoomOpen(market) ? "" : market.Offer switch
        {
            RoomOffer.Merchant => " Balbala: /sekhemas shop.",
            RoomOffer.Shrine => " /sekhemas shrine (5 water).",
            RoomOffer.Cache => " /sekhemas chest (bonus room).",
            RoomOffer.Reward => " /sekhemas shop, /sekhemas forge or /sekhemas chest.",
            _ => " /sekhemas market."
        }));

    private IReadOnlyList<byte[]>? TrialEconomyChat(string line, double now)
    {
        if (!TrialRoutesOn || !TrialChallengesOn || !TrialExpeditionsOn || _area?.Id != Floor &&
            !Poe2HigherTrials.IsFloor(_area?.Id)) return null;
        var words = line.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words[0] != "/sekhemas" ||
            words[1] is not ("market" or "water" or "shop" or "buy" or "reroll" or "shrine" or "forge" or "chest")) return null;
        if (!HasMarket || _market is not { } market) return [InstanceShopPoe2.ChatLine("No active trial market.")];
        if (!MarketRoomOpen(market)) return [MarketStatus(market)];
        return words[1] switch
        {
            "shop" or "buy" or "reroll" when market.Offer is RoomOffer.Merchant or RoomOffer.Reward => Trade(market, words),
            "shrine" when market.Offer == RoomOffer.Shrine => Venerate(market, words),
            "forge" when market.Offer == RoomOffer.Reward => ForgeKeys(market, words),
            "chest" when market.Offer is RoomOffer.Cache or RoomOffer.Reward => OpenKeyChest(market, words, now),
            _ => [MarketStatus(market)]
        };
    }
}
