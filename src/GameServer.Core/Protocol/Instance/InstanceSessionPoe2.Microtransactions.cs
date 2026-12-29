using System.Buffers.Binary;
using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The in-game microtransaction shop (PORTING-POE2.md, wave 56; <see cref="InstanceShopPoe2"/> has the messages): the
/// account's shop points and owned microtransactions, kept by Auth with the account. The shop asks for the balance
/// (0x144 → 0x14a) and the owned lists (0x225 → 0x227, 0x229 + 0x228); a purchase (0x140) pays the catalogue's price from
/// the points and grants the microtransaction (0x141, then the new balance and lists). Equip (0x22c) wears an owned one in
/// a MicrotransactionSlot, saved with the character and sent as the worn table (0x226) then and on entering an area.
/// There is no way to earn points: the chat command <c>/points</c> adds them (the client's Buy Points goes to Steam, which
/// the server cannot answer).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private uint _shopPoints;
    private readonly SortedSet<uint> _ownedMtx = [];
    private Poe2Microtransactions _mtxTable = Poe2Microtransactions.Empty;
    private Action<uint, IReadOnlyList<uint>>? _onShop;
    private bool _shopHinted;

    /// <summary>Gives the session the account's shop points and owned microtransactions (MtxTypes HASH32s, from its save)
    /// and the table purchases grant from; <paramref name="onShop"/> gets the whole new state to save after each change
    /// (a purchase, a <c>/points</c>). Without a table every purchase is refused (MicrotransactionDoesNotExist).</summary>
    public void SetUpShop(uint points, IEnumerable<uint>? owned, Poe2Microtransactions? table, Action<uint, IReadOnlyList<uint>>? onShop)
    {
        lock (_lock)
        {
            _shopReceipts.Clear();
            _shopHinted = false;
            _shopPoints = points;
            _ownedMtx.Clear();
            foreach (uint hash in owned ?? []) _ownedMtx.Add(hash);
            _mtxTable = table ?? Poe2Microtransactions.Empty;
            _onShop = onShop;
        }
    }

    /// <summary>The account's shop points as the session has them.</summary>
    public uint ShopPoints { get { lock (_lock) return _shopPoints; } }

    /// <summary>The account's owned microtransactions (MtxTypes HASH32s), in order.</summary>
    public IReadOnlyList<uint> OwnedMicrotransactions { get { lock (_lock) return [.. _ownedMtx]; } }

    /// <summary>Gets one line per shop event (a purchase and what came of it, a <c>/points</c>), for the Gateway's log.</summary>
    public Action<string>? ShopLog { get; set; }

    private static readonly bool ChineseShopNotices =
        Environment.GetEnvironmentVariable("Game_POE2_PANEL_LANGUAGE")?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;

    private static byte[] PanelNotice(string english, string chinese) =>
        InstanceShopPoe2.ChatLine(ChineseShopNotices ? chinese : english);

    /// <summary>Add an offline-specific explanation before the native shop result.</summary>
    public bool ExplainOfflineShopFailures { get; set; }

    // The catalogue sells decorations as collection records. They never dress a character.
    private static bool HideoutDecoration(string id) =>
        id.EndsWith("MapDevice", StringComparison.Ordinal) || id.EndsWith("Decoration", StringComparison.Ordinal)
        || id.EndsWith("Waypoint", StringComparison.Ordinal) || id.EndsWith("WarpRune", StringComparison.Ordinal)
        || id.EndsWith("PeddlersRain", StringComparison.Ordinal) || id.EndsWith("CraftingBench", StringComparison.Ordinal)
        || id is "HideoutDisplayCase" or "SwordmasterMerchant" or "UndyingSyndicateMerchant"
            or "AstrolabeMapStash" or "CurrencyCofferStash" or "CurioDisplayUniqueStash"
            or "ColossalSnakeEggStash" or "ColossalHatchlingSalvageBench" or "ColossalHatchlingWell";

    private static byte[] CollectionNotice() =>
        PanelNotice("Hideout decoration added to the collection. Offline placement is unavailable.",
            "藏身处装饰已收藏，离线版暂不能摆放，不能装备到角色身上。");

    private static byte[]? UnavailableProduct(string itemId)
    {
        bool guildItem = itemId.StartsWith("Guild", StringComparison.Ordinal);
        string id = guildItem ? itemId[5..] : itemId;
        return id switch
        {
            _ when Poe2OfflineShopCatalogue.IsHideout(id) => PanelNotice(
                "Offline hideout selection and travel are unavailable. No points spent.",
                "离线版暂不支持选择和进入藏身处，未扣点。"),
            "SkinTransfer" or "SkinTransferPack10" or "SkinTransferPack50" => PanelNotice(
                "Skin transfer, use and restoration are unavailable offline. No points spent.",
                "离线版暂不支持装备塑形和还原，未扣点。"),
            "HideoutMusicPlayer" => PanelNotice(
                "No compatible music player record is available. No points spent.",
                "本地数据缺少可用的藏身处音乐盒记录，未扣点。"),
            "MemberSlotBundle" when guildItem => PanelNotice(
                "This offline guild has one local member. Additional member slots are unavailable. No points spent.",
                "离线公会只有本地成员，暂不支持新增成员名额，未扣点。"),
            _ => null
        };
    }

    private IReadOnlyList<byte[]> ShopPurchase(InstanceShopPoe2.Purchase purchase)
    {
        // The guild catalogue uses Guild-prefixed IDs. A stale guild selection must never
        // resolve through Find's personal fallback and spend the wrong account's points.
        bool guildItem = purchase.ItemId.StartsWith("Guild", StringComparison.Ordinal);
        bool mismatch = guildItem != purchase.Guild;
        // A cosmetic record cannot stand in for travel, consumable quantities or guild membership.
        if (!mismatch && (!purchase.Guild || HasGuild))
        {
            var unavailable = UnavailableProduct(purchase.ItemId);
            // Check every part before either wallet or any ownership record is changed.
            if (unavailable is null && _shopBundles.Find(purchase.ItemId) is { } bundle)
                unavailable = bundle.Parts.Select(p => UnavailableProduct(p.Id)).FirstOrDefault(m => m is not null);
            if (unavailable is null && (PersonalOffer(purchase.ItemId) is { } offer && Unsupported(offer.Hash)
                || _shopBundles.Find(purchase.ItemId) is { } pack && pack.Parts.Any(p => p.Hash != 0
                    && Unsupported(_mtxTable.Find(p.Id)?.Hash ?? p.Hash))))
                unavailable = PanelNotice("This product includes an incompatible model. No points spent.",
                    "商品包含当前版本无法显示的外观，未扣点。");
            if (unavailable is not null)
            {
                var refusal = InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist);
                return ExplainOfflineShopFailures ? [unavailable, refusal] : [refusal];
            }
        }
        IReadOnlyList<byte[]> result = purchase.Guild && !HasGuild
            ? [InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.NotEnoughPoints)]
            : mismatch ? [InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist)]
            : Buy(purchase);
        if (!ExplainOfflineShopFailures || result.Count != 1) return result;
        byte[]? notice = null;
        if (purchase.Guild && !HasGuild)
            notice = PanelNotice("Join a guild before buying guild items. No points spent.", "购买公会商品需要先加入公会，未扣点。");
        else if (mismatch)
            notice = PanelNotice("Reopen the correct personal or guild shop. No points spent.", "商品与个人或公会商店不匹配，请重新打开商店。未扣点。");
        else if (result[0].AsSpan().SequenceEqual(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.NotEnoughPoints)))
        {
            string command = purchase.Guild ? "/myguild points" : "/points";
            string price = Number(purchase.Price), balance = Number(purchase.Guild ? GuildPoints : _shopPoints);
            notice = PanelNotice($"Costs {price}, {(purchase.Guild ? "guild" : "personal")} balance {balance}. Add offline points with {command} <amount>.",
                $"需要 {price} 点，{(purchase.Guild ? "公会" : "个人")}余额 {balance} 点。可用 {command} 数量 增加离线点数。未扣点。");
            return [notice, InstanceShopPoe2.Balance(_shopPoints, GuildPoints), .. result];
        }
        else if (result[0].AsSpan().SequenceEqual(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.AlreadyOwned)))
        {
            notice = PanelNotice("Already owned. No points spent.", "该商品已拥有，未扣点。");
            if (!SendOwnedLists) return [notice, .. result];
            return purchase.Guild
                ? [notice, InstanceShopPoe2.Owned(GuildOwnedRecords(), InstanceMicrotransactions.StoreSecond), .. result]
                : [notice, .. OwnedListMessages(), .. result];
        }
        else if (result[0].AsSpan().SequenceEqual(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist)))
            notice = !purchase.Guild && InstanceStashTabsPoe2.Find(_stashLayouts, purchase.ItemId) is { } tab
                && _stashTabs.Count + tab.Count > InstanceStashTabsPoe2.MaxTabs
                ? PanelNotice("Stash tab limit reached. No points spent.", "仓库页已达上限，未扣点。")
                : PanelNotice("The offline shop cannot deliver this item. No points spent.", "离线商店暂时无法发放该商品，未扣点。");
        return notice is null ? result : [notice, .. result];
    }

    // The shop's messages, or null for any other: called from HandleLocked.
    private IReadOnlyList<byte[]>? HandleShop(ReadOnlySpan<byte> message)
    {
        if (HandleMysteryBox(message) is { } box) return box;
        if (InstanceShopPoe2.IsBalanceRequest(message))
        {
            // The first time the shop opens in a session, a chat line says how to get points: the shop's own Buy
            // Points goes to Steam's checkout, which the server cannot answer.
            if (_shopHinted) return [InstanceShopPoe2.Balance(_shopPoints, GuildPoints)];
            _shopHinted = true;
            return [InstanceShopPoe2.Balance(_shopPoints, GuildPoints), PanelNotice(
                $"Offline shop points: {Number(_shopPoints)}. Steam checkout is unavailable. Use /points <amount> in chat (limit {Number(InstanceShopPoe2.MaxPoints)}). /shopback lists returns. Hideout decorations are collection-only.",
                $"离线商城余额 {Number(_shopPoints)} 点。这里不支持 Steam 付款。可在聊天框输入 /points 数量，余额上限 {Number(InstanceShopPoe2.MaxPoints)}。/shopback 查看可退商品。藏身处暂不可进入，装饰只能收藏。塑形、音乐盒和公会扩员暂不可用。")];
        }
        if (InstanceShopPoe2.ReadListsRequest(message) is { } lists)
            return SendOwnedLists ? [.. InstanceShopPoe2.AnswerLists(lists, OwnedRecords(),
                lists.HasFlag(InstanceMicrotransactions.Lists.GuildStore) ? GuildOwnedRecords() : null)] : [];
        if (InstanceShopPoe2.ReadPurchase(message) is { } purchase)
        {
            var reply = ShopPurchase(purchase);
            if (measure is not null && reply.Count > 0 && reply[^1].Length == 5
                && BinaryPrimitives.ReadUInt16BigEndian(reply[^1]) == InstanceShopPoe2.PurchaseResultId)
            {
                // Keep only resolved catalogue IDs. Never record the request text, extra field or chat.
                string? product = _shopBundles.Find(purchase.ItemId)?.Id ?? PersonalOffer(purchase.ItemId)?.Id;
                measure.Emit("shop_purchase", observationTime, PlayerId, null,
                    new { product, purchase.Guild, purchase.Price, result = BinaryPrimitives.ReadUInt16BigEndian(reply[^1].AsSpan(3)) });
            }
            return reply;
        }
        // The catalogue identifies this as a keyed skill effect, distinct from wearing a character cosmetic.
        // Until its keys can be resolved, never apply its stats to the player or overwrite a different skill.
        if (message.Length == 12 && BinaryPrimitives.ReadUInt16BigEndian(message) == 0x7c)
        {
            measure?.Emit("shop_cosmetic", observationTime, PlayerId, null, new { reason = "skill_binding_unavailable" });
            return ExplainOfflineShopFailures ? [PanelNotice(
                "This effect cannot be bound to a specific skill offline. Use /shopback for eligible returns.",
                "该特效暂不能绑定到指定技能，原搭配未改动。可输入 /shopback 查看可退商品。")] : [];
        }
        if (InstanceShopPoe2.ReadPickCosmetic(message) is { } pick) return PickCosmetic(pick.Slot, pick.RecordId, pick.Option);
        if (InstanceShopPoe2.ReadChat(message) is { } text)
        {
            if (InstanceShopPoe2.ParsePointsCommand(text) is { } command)
                return PointsCommand(command.Action, command.Amount, command.Error);
            if (InstanceShopPoe2.ParseGoldCommand(text) is { } gold)
                return GoldCommand(gold.Action, gold.Amount, gold.Error);
            if (text.TrimStart().StartsWith('/'))
                return ShopReturnChat(text);
        }
        return null;
    }

    /// <summary>Whether the owned lists (0x227 / 0x228 / 0x229) and the worn table (0x226) go out. Live 2026-11-29,
    /// opening the shop with 0x227 and 0x228 (both empty) crashed the client in its hideout test (0x1408d65e0 →
    /// 0x1408d66a5): not the record layout, which the reader 0x142172360 / 0x141f40c20 confirms, but the hideout unlock
    /// bitset (local player +0x4020), which only S→C 0x229 sizes and which the 0x228 made the shop read
    /// (<see cref="InstanceShopPoe2.HideoutUnlocks"/>); an 0x229 now goes before every 0x228. On by default; off, the
    /// shop works without them but a bought item is not known as owned (no Equip).</summary>
    public bool SendOwnedLists { get; set; } = true;

    private readonly SortedDictionary<byte, (uint Hash, byte Option)> _worn = [];
    private Action<IReadOnlyList<SavedCosmeticPoe2>>? _onWorn;

    /// <summary>Gives the session the character's worn cosmetics (from its save) and <paramref name="onWorn"/>, which
    /// gets the whole list to save after each change (a 0x22c). A slot out of range is dropped; one whose
    /// microtransaction is not owned is kept but not sent.</summary>
    public void SetUpCosmetics(IEnumerable<SavedCosmeticPoe2>? worn, Action<IReadOnlyList<SavedCosmeticPoe2>>? onWorn)
    {
        lock (_lock)
        {
            _worn.Clear();
            foreach (var w in worn ?? [])
                if (w.Slot is > 0 and < InstanceShopPoe2.WornSlotCount) _worn[w.Slot] = (w.Hash, w.Option);
            _onWorn = onWorn;
        }
    }

    /// <summary>The character's worn cosmetics as the session has them, by slot.</summary>
    public IReadOnlyList<SavedCosmeticPoe2> WornCosmetics { get { lock (_lock) return SavedWorn(); } }

    private List<SavedCosmeticPoe2> SavedWorn() => [.. _worn.Select(w => new SavedCosmeticPoe2(w.Key, w.Value.Hash, w.Value.Option))];

    /// <summary>Slot constraints also apply when drawing custom model components is disabled.</summary>
    public Poe2CosmeticLooks? CosmeticSlotRules { get; set; }

    private bool FitsCosmeticSlot(byte slot, uint hash) =>
        (CosmeticSlotRules ?? CosmeticLooks)?.CanWear(slot, hash) ?? true;

    // The worn slots the client can be told of: an owned microtransaction the table knows (its record id is its row + 1).
    private List<InstanceShopPoe2.WornCosmetic> WornEntries() =>
        [.. _worn.Where(w => _ownedMtx.Contains(w.Value.Hash) && !Unsupported(w.Value.Hash) && FitsCosmeticSlot(w.Key, w.Value.Hash))
            .Select(w => (w.Key, w.Value.Option, Mtx: _mtxTable.ByHash(w.Value.Hash)))
            .Where(w => w.Mtx is not null)
            .Select(w => new InstanceShopPoe2.WornCosmetic(w.Key, (uint)w.Mtx!.Row + 1, w.Mtx.Hash, w.Option))];

    // A cosmetic PoE2 cannot show (Poe2CosmeticLooks.Look.Unsupported): offered greyed, never worn or drawn. None without the
    // table: then no cosmetic is drawn.
    private bool Unsupported(uint hash) =>
        (CosmeticSlotRules ?? CosmeticLooks)?.Of(hash) is { Unsupported: true };

    // The worn table with the worn items' own records (upserted by id into the records list, so they are known even if
    // the shop's 0x227 never came; the whole owned list goes by 0x227, whose count is a u32, not this message's u8).
    private byte[] WornMessage()
    {
        var worn = WornEntries();
        var ids = worn.Select(w => w.RecordId).ToHashSet();
        return InstanceShopPoe2.Worn([.. OwnedRecords().Where(r => ids.Contains(r.Id))], worn);
    }

    /// <summary>On entering an area: the worn table (0x226, with the worn items' records) when something is worn.</summary>
    private IEnumerable<byte[]> CosmeticMessages()
    {
        if (SendOwnedLists && WornEntries().Count > 0) yield return WornMessage();
        // Drawn on the model, as stats and as pets (wave 94, InstanceSessionPoe2.CosmeticLooks.cs; off without a table).
        if (SendOwnedLists) foreach (var m in CosmeticDrawMessages(null)) yield return m;
    }

    // The Equip / Unequip of a cosmetic (0x22c): record 0 empties the slot; any other must be an owned microtransaction's
    // record (its MtxTypes row + 1). The answer is always the whole worn table (0x226), so a refused pick leaves the
    // client as it was.
    private IReadOnlyList<byte[]> PickCosmetic(byte slot, uint recordId, byte option)
    {
        IReadOnlyList<byte[]> Refuse(string reason, string english, string chinese)
        {
            ShopLog?.Invoke($"cosmetic pick refused: {reason}, slot {slot}, record {recordId}");
            measure?.Emit("shop_cosmetic", observationTime, PlayerId, null, new { slot, recordId, reason });
            var reply = new List<byte[]>();
            if (SendOwnedLists) reply.Add(WornMessage());
            if (ExplainOfflineShopFailures) reply.Add(PanelNotice(english, chinese));
            return reply;
        }

        if (slot is 0 or >= InstanceShopPoe2.WornSlotCount)
            return Refuse("slot", "Unavailable cosmetic slot.", "这个外观栏位暂不可用，原搭配已保留。");
        bool had = _worn.TryGetValue(slot, out var was);
        bool changed;
        if (recordId == 0) changed = _worn.Remove(slot);
        else
        {
            var item = _ownedMtx.Select(h => _mtxTable.ByHash(h)).FirstOrDefault(m => m is not null && (uint)m.Row + 1 == recordId);
            if (item is null)
                return Refuse("ownership", "This cosmetic is not in your collection.", "个人收藏中没有这件外观，原搭配已保留。");
            if (HideoutDecoration(item.Id))
                return Refuse("decoration", "Hideout decorations cannot be worn.", "藏身处装饰只能收藏，无法装备到角色身上。");
            if (Unsupported(item.Hash))
                return Refuse("model", "This model is incompatible.", "当前版本不支持这件外观，原搭配已保留。");
            if (!FitsCosmeticSlot(slot, item.Hash))
                return Refuse("fit", "This cosmetic does not fit this slot.", "这件外观与栏位不匹配，原搭配已保留。");
            changed = !had || was != (item.Hash, option);
            _worn[slot] = (item.Hash, option);
        }
        if (changed)
        {
            try { _onWorn?.Invoke(SavedWorn()); }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                if (had) _worn[slot] = was;
                else _worn.Remove(slot);
                return Refuse("save", "Could not save this cosmetic change.", "外观保存失败，已恢复原搭配。");
            }
            ShopLog?.Invoke($"cosmetic slot {slot}, record {recordId}, option {option}");
        }
        measure?.Emit("shop_cosmetic", observationTime, PlayerId, null,
            new { slot, recordId, option, changed, draw = CosmeticLooks is not null });
        if (!SendOwnedLists) return [];
        var updates = new List<byte[]> { WornMessage() };
        if (changed) updates.AddRange(CosmeticDrawMessages(slot));
        if (changed && recordId != 0 && ExplainOfflineShopFailures && CosmeticLooks is { } looks
            && looks.Worn(slot, _worn[slot].Hash) is (var target, var look) && look.Pet is null
            && (slot == Poe2CosmeticLooks.SkillGemEffectSlot || (look.Stats.Count == 0
                && (target.Model is null || (target.WeaponEffect ? look.Effect : look.Visual) == 0))))
            updates.Add(PanelNotice("Selection saved. This effect is not drawn on the character model by the offline server.",
                "已保存外观选择，离线服务端暂不能在角色模型上显示此效果。可输入 /shopback 查看可退商品。"));
        return updates;
    }

    private IReadOnlyList<InstanceMicrotransactions.Record> GuildOwnedRecords() =>
        [.. GuildMicrotransactions.Distinct().Select(h => _mtxTable.ByHash(h)).OfType<Poe2Microtransactions.Mtx>()
            .OrderBy(m => m.Row).Select(Poe2Microtransactions.Record)];

    private IReadOnlyList<InstanceMicrotransactions.Record> OwnedRecords() =>
        [.. _ownedMtx.Select(h => _mtxTable.ByHash(h)).OfType<Poe2Microtransactions.Mtx>().OrderBy(m => m.Row).Select(m => Poe2Microtransactions.Record(m) with
            { Flags8 = Unsupported(m.Hash) ? InstanceMicrotransactions.NotSupported : (byte)0 }), .. MysteryBoxRecords()];

    // These personal offers in the 1.0.1 catalogue share their hash with a Guild-named row.
    // Require both identifiers. Never infer aliases for unrelated guild offers.
    private Poe2Microtransactions.Mtx? PersonalOffer(string id)
    {
        if (_mtxTable.Find(id) is { } direct) return direct;
        uint hash = id switch
        {
            "TransmutedPeddlersRain" => 3485038435u,
            "ExaltedPeddlersRain" => 1175625017u,
            "ChaoticPeddlersRain" => 4252646805u,
            _ => 0u
        };
        return hash != 0 && _mtxTable.ByHash(hash) is { } alias && alias.Id == "Guild" + id ? alias : null;
    }

    // One item of a purchase: refused (0x141 with a BackendErrors code, nothing changes) for a guild item (no guild, no
    // guild points), an item the server cannot grant (a bundle, a mystery box, a stash tab: not an MtxTypes row), one
    // already owned, or a price above the balance; else the price is paid, the item owned and saved, and the client gets
    // both owned lists, the new balance and the result, in that order (InstanceShopPoe2.Completed).
    private IReadOnlyList<byte[]> Buy(InstanceShopPoe2.Purchase purchase)
    {
        // A guild item with a guild: paid from the guild's points (IGuildPoints, InstanceSessionPoe2.Guild.cs; wave 60).
        if (purchase.Guild && HasGuild) return BuyForGuild(purchase);
        if (BuyStashTabs(purchase) is { } tabs) return tabs;   // a stash tab (InstanceSessionPoe2.StashTabs.cs, wave 57)
        // The specific products first: the bundle table also lists the mystery box bundles and CharacterSlotBundle, which
        // their own branches grant (a bundle would refuse them: no part grant for a box or a slot).
        if (BuyMysteryBox(purchase) is { } boxes) return boxes;   // InstanceSessionPoe2.MysteryBoxes.cs (wave 58)
        if (BuyAccountService(purchase) is { } service) return service;   // InstanceSessionPoe2.ShopServices.cs (wave 59)
        if (BuyBundle(purchase) is { } bundle) return bundle;   // InstanceSessionPoe2.Bundles.cs
        var offer = PersonalOffer(purchase.ItemId);
        ushort refused = purchase.Guild ? InstanceShopPoe2.NotEnoughPoints
            : offer is not { } mtx ? InstanceShopPoe2.DoesNotExist
            : _ownedMtx.Contains(mtx.Hash) ? InstanceShopPoe2.AlreadyOwned
            : purchase.Price > _shopPoints ? InstanceShopPoe2.NotEnoughPoints
            : InstanceShopPoe2.Success;
        if (refused != InstanceShopPoe2.Success)
        {
            ShopLog?.Invoke($"purchase of {purchase.ItemId} for {purchase.Price} points{(purchase.Guild ? " (guild)" : "")} refused: " +
                $"code {refused}, balance {_shopPoints}");
            return [InstanceShopPoe2.PurchaseResult(refused)];
        }
        var bought = offer!;
        uint next = _shopPoints - purchase.Price;
        if (!TrySaveShop(next, [.. _ownedMtx.Append(bought.Hash).Order()]))
            return [ShopSaveError(), InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist)];
        _shopPoints = next;
        _ownedMtx.Add(bought.Hash);
        ShopLog?.Invoke($"bought {purchase.ItemId} ({bought.Name}, MtxTypes row {bought.Row}) for {purchase.Price} points; balance {_shopPoints}");
        var messages = ReceiptMessages(bought.Id, bought.Name, purchase.Price, [bought.Hash]);
        if (ExplainOfflineShopFailures && HideoutDecoration(bought.Id)) messages = [.. messages, CollectionNotice()];
        return InstanceShopPoe2.Completed(messages, _shopPoints, GuildPoints);
    }

    // Both owned lists (0x227 records and store owned), for a purchase's answer: they go before its 0x141, whose handler
    // refreshes the shop page's Equip button from the records (InstanceShopPoe2.Completed). None with the lists off.
    private IReadOnlyList<byte[]> OwnedListMessages()
    {
        if (!SendOwnedLists) return [];
        var records = OwnedRecords();
        return [InstanceShopPoe2.Owned(records, InstanceMicrotransactions.Records), InstanceShopPoe2.Owned(records, InstanceMicrotransactions.StoreOwned)];
    }

    // /points [set] <amount>: adds (or sets) the account's points, clamped to the client's u32; /points alone shows them.
    // The answer is a chat line and the balance (the shop's label follows it).
    private IReadOnlyList<byte[]> PointsCommand(InstanceShopPoe2.PointsAction action, uint amount, string? error)
    {
        if (error is not null) return [PanelNotice($"Points: {error}. Usage: /points <amount> or /points set <amount>",
            "请输入有效的点数。/points 数量 增加点数，/points set 数量 设置余额。")];
        uint before = _shopPoints;
        uint next = InstanceShopPoe2.Apply(action, before, amount);
        if (next != before && !TrySaveShop(next, [.. _ownedMtx]))
            return [ShopSaveError(), InstanceShopPoe2.Balance(before, GuildPoints)];
        _shopPoints = next;
        string line = action == InstanceShopPoe2.PointsAction.Show
            ? $"Points: {Number(_shopPoints)}. Add more with /points <amount> (up to {Number(InstanceShopPoe2.MaxPoints)} in all)."
            : $"Points: {Number(before)} -> {Number(_shopPoints)}" + (_shopPoints == InstanceShopPoe2.MaxPoints ? " (the most the balance holds)." : ".");
        if (_shopPoints != before)
            ShopLog?.Invoke($"/points {action.ToString().ToLowerInvariant()} {amount}: {before} -> {_shopPoints}");
        string zh = action == InstanceShopPoe2.PointsAction.Show
            ? $"离线商城余额 {Number(next)} 点。可用 /points 数量 增加点数。"
            : $"离线商城余额由 {Number(before)} 变为 {Number(next)} 点。" + (next == InstanceShopPoe2.MaxPoints ? "已达上限。" : "");
        return [PanelNotice(line, zh), InstanceShopPoe2.Balance(next, GuildPoints)];
    }

    private static string Number(uint n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private void ShopChanged() => _onShop?.Invoke(_shopPoints, [.. _ownedMtx]);
}
