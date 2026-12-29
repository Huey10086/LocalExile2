using GameServer.Core.Protocol;
using GameServer.Core.World;
using Higher = GameServer.Core.World.Poe2HigherTrials;

namespace GameServer.Core.Protocol.Instance;

// Opt-in local rematch, not a fifth point award. A pass is spent only after entering
// the generated, validated fourth floor. The separate ledger is reset on each paid run.
public sealed partial class InstanceSessionPoe2
{
    private const string RepeatPass = "local:sekhemas:rematch:pass";
    private const string RepeatActive = "local:sekhemas:rematch:active";
    private const string RepeatElite = "local:sekhemas:rematch:80";
    private const string ReplayReceiptPrefix = "local:sekhemas:rematch:receipt:";
    private const uint Burden = 799197622, Seasons = 679098207, Alliance = 1965843454,
        Flame = 2077642937, Draught = 806415999;
    private const uint AgainstTheDarkness = 1113144135;
    private static readonly uint[] ChallengeRelics = [Burden, Seasons, Alliance, Flame, Draught];
    private static readonly uint[] ResolveRings = [4144159853, 1139555517, 1622751406];

    private sealed record RelicRequest(string Character, int Index, byte X, byte Y, double Until);
    private sealed record ZarokhReplay(uint Word, Poe2Items.ItemType? Relic, MarketItem? Prize);
    private RelicRequest? _pendingRelic;
    private ZarokhReplay? _replay;
    private MarketItem? _zarokhDrop;
    private bool _notifiedPendingZarokhReward;
    public bool TrialBranchingOn { get; init; }
    private bool ZarokhRewardPending => _higherRoomWon && _area?.Id == Higher.Zarokh &&
        _market is { Offer: RoomOffer.Reward } market && (
            _replay?.Prize is not null && !_questFlags.Contains(MarketReceipt(market, "challenge")) ||
            _zarokhDrop is not null && !_questFlags.Contains(MarketReceipt(market, "unique")));
    internal bool TrialBypassesAbsorption => UniqueTrialEffect(Flame);
    public static bool IsEliteTrial(IReadOnlyCollection<string> flags) =>
        flags.Contains(RepeatElite) && flags.Contains(HigherStarted) &&
        (flags.Contains(RepeatPass) || flags.Contains(RepeatActive)) &&
        flags.Contains("AscendancyPoints4") && flags.Contains("AscendancyDevice4Used");
    private bool UniqueTrialEffect(uint word) =>
        _replay?.Word == word && _area?.Id == Higher.Zarokh && _sekhemas is { Honour: > 0, Rewarded: false };

    private bool CanReplayZarokh => TrialCheckpoint is not null && _quests.FlagRow(RepeatPass) is null &&
        _quests.FlagRow(RepeatActive) is null && (_questFlags.Contains(RepeatPass) ||
        _questFlags.Contains(RepeatActive) && (_replay is not null || TrialCheckpoint.Read() is TrialSnapshot { Replay: not null }));

    private static string RelicSummary(uint word) => word switch
    {
        Burden => "Hidden map. Win a random Sekhema's Resolve ring.",
        Seasons => "No honour recovery. Win Sandstorm Visage.",
        Draught => "Armour, evasion and energy shield zero. Win a local rematch pass (Barya substitute).",
        Alliance => "Zarokh deals 100% more and takes 75% less damage. Win Against the Darkness.",
        Flame => "Needs an 80+ pass. Maximum honour 1, damage bypasses absorption. Win Temporalis.",
        _ => "Unknown relic."
    };

    private MarketItem? UniquePrize(uint word, int level)
    {
        var table = Poe2Uniques.Current;
        if (table.ByWord(word) is not { Legacy: false, Mods.Length: > 0 } row ||
            !_itemTypes.TryGetValue(row.Base, out var type) ||
            table.Create(row, _itemTypes, _random, itemLevel: level) is not { } item ||
            item.NameWords.Count != 1 || item.NameWords[0] != word) return null;
        if (word == AgainstTheDarkness && !ValidDarkness(type, item)) return null;
        return new(row.Name, 0, Type: type, Reward: item);
    }

    // 1.0.1 UniqueJewelRadius* rows of RadiusJewelType 1/2, excluding the legacy 1% life/mana lines.
    // Never exchange a relic for a placeholder, a normal jewel or a pair from another jewel family.
    private static bool ValidDarkness(Poe2Items.ItemType type, Item item)
    {
        if (type.Id != "Metadata/Items/Jewels/JewelRadiusDiamond" || item.TypeHash != 295950615 ||
            item.Mods.Count != 3 || !item.Mods.Any(m => m is { Section: ModSection.Implicit, Hash: 25584, Values: [1150] }))
            return false;
        var pair = item.Mods.Where(m => m.Section == ModSection.Explicit).ToArray();
        return pair.Length == 2 && pair[0].Hash != pair[1].Hash && pair.All(m => m.Values is [var v] &&
            m.Hash switch
            {
                19866 or 20019 => v == 8,
                46874 or 22746 or 22719 => v is >= 4 and <= 6,
                19287 or 31365 or 31805 or 34184 or 3652 or 15897 or 38640 => v is >= 2 and <= 4,
                31557 or 13106 or 33453 or 31983 => v is >= 2 and <= 3,
                58633 or 6588 or 35362 or 8271 => v == 1,
                61834 => v is >= 6 and <= 8,
                _ => false
            });
    }

    private Poe2Inventory.Entry? CarriedRelic(uint word, byte? x = null, byte? y = null)
    {
        if (Poe2Uniques.Current.ByWord(word) is not { Legacy: false } row ||
            !_itemTypes.TryGetValue(row.Base, out var type) || type.ClassName != "Relic" ||
            !new Poe2Relics().Place(type, 3)) return null;
        ushort[] required = word switch
        {
            Burden => [62089, 64998, 25940],
            Seasons => [63781, 23975, 25940],
            Alliance => [61362, 59638, 59544, 25940],
            Draught => [58982, 43096, 25940],
            Flame => [63261, 60383, 34213, 25940, 25442],
            _ => []
        };
        if (required.Length == 0) return null;
        return _mainInventory.Items.FirstOrDefault(e =>
            (!x.HasValue || e.X == x && e.Y == y) &&
            e.Item is { Rarity: ItemRarity.Unique, Identified: true, StackSize: 1, NameWords: [var id] } &&
            id == word && e.Item.TypeHash == type.Hash &&
            required.All(h => e.Item.Mods.Any(m => m.Hash == h && m.Values is [var v] &&
                v == (h switch { 34213 => 80, 59638 => 100, 59544 => -75, _ => 1 }))));
    }

    private bool CanOfferRelic(uint word) => word switch
    {
        Burden => TrialRoomsAreRandom && ResolveRings.All(id => PrizeAvailable(id)),
        Seasons => PrizeAvailable(4287684290),
        Alliance => PrizeAvailable(AgainstTheDarkness) &&
            Poe2Uniques.Current.ByWord(AgainstTheDarkness)!.Mods.Any(m => m.Implicit && m.Hash == 25584),
        Flame => _questFlags.Contains(RepeatElite) && (_area?.Id == "G2_13" || _area?.Level >= 80)
            && PrizeAvailable(3373720792),
        Draught => true,
        _ => false
    };

    // In the temple there is no generated room plan. The floor rechecks its actual mode before spending.
    private bool TrialRoomsAreRandom => _area?.Id == "G2_13" ? TrialBranchingOn : TrialRooms.FirstOrDefault()?.RouteSeed is not null;

    private bool PrizeAvailable(uint word) => Poe2Uniques.Current.ByWord(word) is { Legacy: false, Mods.Length: > 0 } row &&
        _itemTypes.TryGetValue(row.Base, out var type) && type.Components.Contains("Mods") && Item.CanSerialize(type.Components);

    private IReadOnlyList<byte[]> ReplayOptions()
    {
        if (!CanAttemptHigher(Higher.Zarokh) || !_questFlags.Contains(RepeatPass))
            return [InstanceShopPoe2.ChatLine("After eight points, kill a rare or unique in a level 75+ area for a rematch pass.")];
        var lines = new List<byte[]> { InstanceShopPoe2.ChatLine("Zarokh rematch: /trial repeat spends one pass without a relic. No more points.") };
        for (int i = 0; i < ChallengeRelics.Length; i++)
        {
            uint word = ChallengeRelics[i];
            if (!_mainInventory.Items.Any(e => e.Item.NameWords is [var id] && id == word)) continue;
            bool ok = CarriedRelic(word) is not null && CanOfferRelic(word);
            string label = Poe2Uniques.Current.ByWord(word)?.Name ?? word.ToString();
            lines.Add(InstanceShopPoe2.ChatLine($"{label}. {RelicSummary(word)} " +
                (ok ? $"/trial relic {i + 1}" : "Inactive. No item will be spent.")));
        }
        return lines;
    }

    private IReadOnlyList<byte[]>? ZarokhCommand(string command, double now)
    {
        if (!TrialRoutesOn || !TrialChallengesOn || !TrialExpeditionsOn || TrialCheckpoint is null ||
            !InWorld || _playerLife <= 0 || LeavingTo is not null) return null;
        var args = command.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (args is ["loot"] && _area?.Id == Higher.Zarokh && _higherRoomWon) return ClaimZarokhLoot();
        if (args is ["forfeit"] && ZarokhRewardPending)
        {
            if (_replay is not null) _replay = _replay with { Prize = null };
            _zarokhDrop = null;
            _lastTrialSnapshot = null;
            return [InstanceShopPoe2.ChatLine("Unclaimed items forfeited. Use the floor portal.")];
        }
        if (_area?.Id != "G2_13" || args.Length == 0 || args[0] is not ("repeat" or "relic" or "confirm")) return null;
        if (EligibleCheckpoint() is not null)
            return [InstanceShopPoe2.ChatLine("Use /trial resume or /trial abandon before another attempt.")];
        if (AscendancyPointsTotal() != 8 || !_questFlags.Contains(RepeatPass) || !CanAttemptHigher(Higher.Zarokh) ||
            Poe2Areas.ById(Higher.Zarokh) is not { } map)
            return [InstanceShopPoe2.ChatLine("Requires eight earned points and one level 75+ local rematch pass.")];

        RelicRequest request;
        if (args is ["repeat"]) request = new(_player.Name, 0, 0, 0, now);
        else
        {
            if (args.Length != 2 || !int.TryParse(args[1], out int n) || n < 1 || n > ChallengeRelics.Length)
                return ReplayOptions();
            uint word = ChallengeRelics[n - 1];
            if (args[0] == "relic")
            {
                _pendingRelic = null;
                if (CarriedRelic(word) is not { } item || !CanOfferRelic(word))
                    return [InstanceShopPoe2.ChatLine($"{RelicSummary(word)} Cannot apply. Items unchanged.")];
                _pendingRelic = new(_player.Name, n, item.X, item.Y, now + 45);
                return [InstanceShopPoe2.ChatLine($"{Poe2Uniques.Current.ByWord(word)!.Name}: {RelicSummary(word)}"),
                    InstanceShopPoe2.ChatLine($"This destroys the relic and spends the pass at entry. /trial confirm {n} within 45s or /trial cancel.")];
            }
            if (_pendingRelic is not { } pending || pending.Index != n || now > pending.Until ||
                CarriedRelic(word, pending.X, pending.Y) is null)
                return [InstanceShopPoe2.ChatLine("Selection expired or item moved. Choose /trial relic again.")];
            request = pending;
        }
        _pendingRelic = null;
        if (LeaveFor(map.Hash) is not { } travel) return [];
        return SaveTrial<IReadOnlyList<byte[]>>(() =>
        {
            TrialCheckpoint.Write(request, inTransit: true);
            _questFlags.Remove(TwinsCleared);
            _questFlags.Remove(HigherStarted);
            return [.. SetQuestFlags([HigherStarted]), travel];
        });
    }

    private IReadOnlyList<byte[]> StartZarokhReplay(double now)
    {
        IReadOnlyList<byte[]> Deny() => [InstanceShopPoe2.ChatLine("Rematch not ready. No pass or relic was spent."), .. AbandonHigherTrial()];
        if (TrialCheckpoint?.Read() is not RelicRequest request || request.Character != _player.Name ||
            !_questFlags.Contains(RepeatPass) || _questFlags.Contains(RepeatActive) || _area!.Level < 75) return Deny();
        uint word = request.Index == 0 ? 0 : ChallengeRelics[request.Index - 1];
        Poe2Inventory.Entry? entry = null;
        Poe2Items.ItemType? type = null;
        MarketItem? prize = null;
        if (word != 0)
        {
            entry = CarriedRelic(word, request.X, request.Y);
            if (entry is null || !CanOfferRelic(word) || !_itemTypesByHash.TryGetValue(entry.Item.TypeHash, out type)) return Deny();
            if (word != Draught)
            {
                prize = UniquePrize(word switch { Seasons => 4287684290u, Alliance => AgainstTheDarkness, Flame => 3373720792u,
                    _ => ResolveRings[_random.Next(3)] }, AreaLevel);
                if (prize is null) return Deny();
            }
        }
        return SaveTrialRoom(() =>
        {
            var sent = new List<byte[]>();
            if (entry is not null)
            {
                if (_mainInventory.Remove(entry.Id) is not { } removed) return Deny();
                sent.Add(removed);
                ItemsChanged();
            }
            _replay = new(word, type, prize);
            _questFlags.Remove(RepeatPass);
            _questFlags.RemoveWhere(flag => flag.StartsWith(ReplayReceiptPrefix, StringComparison.Ordinal));
            _questFlags.Add(RepeatActive);
            _onQuestFlags?.Invoke([.. _questFlags]);
            sent.Add(InstanceShopPoe2.ChatLine("Rematch pass spent. No ascendancy points. " + (word == 0 ? "" : RelicSummary(word))));
            sent.AddRange(StartHigherHonour(now));
            sent.AddRange(StartTrialRoom(now));
            return sent;
        });
    }

    private IReadOnlyList<byte[]> PrepareZarokhLoot()
    {
        if (!_higherRoomWon || _market is not { Offer: RoomOffer.Reward } market) return [];
        // Local reward rate: one usable relic per clear while this build supports its item table.
        var available = ChallengeRelics.Where(id => CanOfferRelic(id) && PrizeAvailable(id)).ToArray();
        if (available.Length != 0) _zarokhDrop = UniquePrize(available[_random.Next(available.Length)], AreaLevel);
        if (_replay?.Word == Draught)
            SaveTrial(() =>
            {
                _questFlags.Add(RepeatPass);
                _onQuestFlags?.Invoke([.. _questFlags]);
                return true;
            });
        return ClaimZarokhLoot();
    }

    private IReadOnlyList<byte[]> ClaimZarokhLoot()
    {
        if (!_higherRoomWon || _area?.Id != Higher.Zarokh || _market is not { Offer: RoomOffer.Reward } market) return [];
        return SaveTrial<IReadOnlyList<byte[]>>(() =>
        {
            var sent = new List<byte[]>();
            void Deposit(MarketItem? item, string slot)
            {
                var receipt = MarketReceipt(market, slot);
                if (item is null || _questFlags.Contains(receipt)) return;
                if (GiveMarketItem(item, receipt) is { } delta)
                {
                    sent.Add(delta);
                    sent.Add(InstanceShopPoe2.ChatLine($"Zarokh: {item.Name} received."));
                }
                else sent.Add(InstanceShopPoe2.ChatLine($"Make room for {item.Name} and use /trial loot before leaving."));
            }
            Deposit(_replay?.Prize, "challenge");
            Deposit(_zarokhDrop, "unique");
            return sent;
        });
    }
}
