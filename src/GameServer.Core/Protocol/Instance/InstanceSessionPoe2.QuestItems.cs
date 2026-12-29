using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The quest reward items (PORTING-POE2.md, wave 50): a QuestReward option whose offer holds one quest item
/// (Una's UnaLute: the Book of Specialisation) puts it in the main inventory, and a right-click on a quest item there
/// (C→S 0x70 with the main inventory) uses it: the item goes (0xde) and its "used" flag is set (QuestItems: UnaSkillBookUsed),
/// whose QuestStaticRewards row grants the passive points and stats through <see cref="SetQuestFlags"/>.</summary>
public sealed partial class InstanceSessionPoe2
{
    // A QuestReward option: the offer's single quest item into the main inventory, then the flags that close the offer
    // (the offer's QuestFlag: MillerRewardTaken; without one the option's excluded "...RewardTaken" flags:
    // UnaLuteQuestRewardTaken) and the item's held flag (UnaSkillBookHeld). Refused, and the option stays (ChooseTalk): no room
    // in the inventory, or a quest item the character still holds. The latter is inferred: most direct offers exclude their
    // item's held flag themselves, FindTheSuicideNote and the Boat Charter do not and gave another copy at each pick. A held flag
    // whose item is gone does not come in with the character (Poe2Quests.WithoutLostItems). Without room the character says so, as at
    // a pickup (PickupTick; inferred).
    private List<byte[]> GiveQuestReward(NpcTalk talk, out bool refused)
    {
        refused = false;
        var sent = new List<byte[]>();
        // Wave 97: an offer of several items (TheOutcast's Ruby, Sapphire and Topaz Charms) is a choice in the game's
        // reward window, whose PoE2 message is not found yet: the first in RewardOrder is given rather than nothing.
        if (_quests.Offer(talk.Offer) is not { Rewards: [var reward, ..] } offer) return sent;
        if (offer.Taken is { } done && _questFlags.Contains(done)) return sent;
        if (RewardItem(reward, offer.RarityOf(0)) is not var (type, item)) return sent;
        // A quest item (Una's book) sets its held flag too; any other reward (the Miller's Uncut Skill Gem, the
        // MudBurrower's Uncut Support Gem) is a plain item: live 2026-11-29 the Miller's reward gave nothing.
        var quest = _quests.QuestItemOf(type.Id);
        refused = true;
        if (quest is not null && _questFlags.Contains(quest.Held)) return sent;
        if (_mainInventory.Add(item, type.Width, type.Height, type.MaxStack) is not { } added) return [InventoryFull()];
        refused = false;
        sent.Add(added);
        using var together = SaveTogether();   // the item, its gold and the flag that closes the offer
        ItemsChanged();
        // The offer's gold (QuestRewardOffers _14: Treacherous Ground's 100, poe2db "100 Gold, Uncut Support Gem").
        if (offer.Gold > 0)
        {
            _gold = (uint)Math.Min(uint.MaxValue, (ulong)_gold + (ulong)offer.Gold);
            sent.Add(GoldMessage());
            ProgressChanged();
        }
        string[] taken = offer.Taken is { } flag ? [flag]
            : [.. (talk.Excludes ?? []).Where(f => f.EndsWith("RewardTaken", StringComparison.Ordinal))];
        sent.AddRange(SetQuestFlags(quest is null ? taken : [.. taken, quest.Held]));
        return sent;
    }

    // A quest item that comes into the main inventory from a stash or guild tab is held, as one picked up (PickupTick): without the
    // flag a Runed Artifact another character left in the stash was carried, but never counted. Not one the character has used or
    // handed over before; Renly's smithing tools have no used flag, their hand-in is CraftingBenchToolsUsed. Ours.
    private IEnumerable<byte[]> QuestItemHeld(Item item) =>
        _itemTypesByHash.GetValueOrDefault(item.TypeHash) is { } type && UncountedItemFlag(type.Id) is { } held ? SetQuestFlags([held]) : [];

    // After an item came into an inventory: saved, a quest item in the main one with its held flag in the same write.
    private IReadOnlyList<byte[]> ItemsChangedInto(Poe2Inventory into, Item item)
    {
        using var together = SaveTogether();
        ItemsChanged();
        return IsBag(into.InventoryId) ? [.. QuestItemHeld(item)] : [];
    }

    private string? UncountedItemFlag(string typeId) =>
        _quests.QuestItemOf(typeId) is { } quest && !_quests.HadItem(typeId, _questFlags)
            && !(typeId == CraftingBenchTools && _questFlags.Contains(Poe2Benches.ToolsUsed))
            && !Poe2LaterQuests.HandedOver.Any(h => h.Value == typeId && _questFlags.Contains(h.Key)) ? quest.Held : null;

    // The items a save has in the backpack or on the cursor, by BaseItemTypes Id: InitQuests counts the quest items among them. One
    // lifted out of a stash comes in on the cursor and goes into the backpack without a move (InitItems).
    private IEnumerable<string> CarriedTypes(IEnumerable<SavedItem>? items, IReadOnlyDictionary<string, Poe2Items.ItemType>? types)
    {
        var carried = (items ?? []).Where(i => i.InventoryId == _mainInventory.InventoryId || i.InventoryId == _chest.InventoryId || i.InventoryId == _cursor.InventoryId)
            .Select(i => i.TypeHash).ToHashSet();
        return (types ?? new Dictionary<string, Poe2Items.ItemType>()).Where(t => carried.Contains(t.Value.Hash)).Select(t => t.Key);
    }

    // The item a QuestRewards row gives. The untiered "Uncut Skill Gem" / "Uncut Support Gem" with a RewardLevel is the
    // tiered uncut gem that item level reaches (wave 97; Poe2Drops.UncutFor, as a drop): poe2db lists Treacherous
    // Ground's as "Uncut Support Gem (iLv4)" and The Trail of Corruption's as "Uncut Skill Gem Level 5 (iLv15)". The
    // untiered item cut nothing (its tier 0 is below every gem's). Other items: the type at its stack and item level.
    private (Poe2Items.ItemType Type, Item Item)? RewardItem((string Item, int Level, int Stack) reward, ItemRarity rarity)
    {
        if (!_itemTypes.TryGetValue(reward.Item, out var type)) return null;
        if (_gemTable.UncutGems.FirstOrDefault(u => u.Id == reward.Item) is { Tier: 0 } untiered
            && Poe2Drops.UncutFor(new Poe2DropTables(_itemTypes, _gemTable), untiered.Kind, Math.Max(1, reward.Level)) is { } tiered
            && _itemTypes.TryGetValue(tiered.Id, out var tieredType))
            type = tieredType;
        var item = type.Flask is not null ? Poe2Items.CreateFlask(type) : Poe2Items.Create(type, reward.Stack);   // a charm too
        if (reward.Level > 1) item = item with { ItemLevel = (byte)Math.Clamp(reward.Level, 1, 100) };
        // Magic and rare (QuestRewards RewardRarity: Servi's belts, the Outskirts' rings) are rolled at the reward's level and come
        // unidentified, as Maxroll's "Campaign Secrets" has it of the belts (web).
        return (type, rarity == ItemRarity.Normal ? item
            : Poe2Currency.RollDropRarity(item with { RequiredLevel = type.DropLevel }, type, _modTable, _random, 0, rarity, rarity));
    }

    private const string VoicedKeyScript = "grant_quest_flag_trigger_npc_audio";

    // C→S 0x70 from the main inventory (the inventory panel's right-click, 0x140479ffd → 0x14211f5f0): a quest item with a
    // "used" flag the character does not have yet is consumed (0xde removal) and the flag set; the held flag goes with
    // the last item of its type. Only an item whose QuestItems row has a Script is used this way (the client builds just
    // those with the Usable component); the others' "used" flag is their hand-in's, so a right-click on one Runed Artifact
    // must not forge all three. Anything else (a currency, an item already used, an unknown id) changes nothing.
    // Not Balbala's Barya either, the one row with VoicedKeyScript: by its name the click has an NPC speak (not served), and the Relic
    // Altar takes the key. Its "used" flag also hides Balbala's "Attempt Trials Again", the only way to another key.
    private IReadOnlyList<byte[]> UseItem(uint itemId)
    {
        if (_mainInventory.Find(itemId) is not { } entry || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type) return [];
        if (TrialsEnabled && type.Id is SekhemasQuestKey or Poe2ChaosTrial.Key) return [];
        if (IsOmen(type)) return ToggleOmen(entry);   // wave 72
        if (_quests.QuestItemOf(type.Id) is not { Used: { } used, Script.Length: > 0 } quest || _questFlags.Contains(used)) return [];
        if (quest.Script == VoicedKeyScript) return [];
        if (_mainInventory.Remove(entry.Id) is not { } removed) return [];
        using var together = SaveTogether();   // the item is gone only with what it gave
        ItemsChanged();
        if (!_mainInventory.Items.Any(e => e.Item.TypeHash == entry.Item.TypeHash)) _questFlags.Remove(quest.Held);
        // The item's own reward flag with the shared one (QuestItems QuestFlagUsed: SnakeLadyPotionUsed1 beside
        // SnakeLadyPotionUsedMaster), whose QuestStaticRewards row grants its stats.
        return [removed, .. SetQuestFlags(quest.Reward is { } reward ? [used, reward] : [used])];
    }
}
