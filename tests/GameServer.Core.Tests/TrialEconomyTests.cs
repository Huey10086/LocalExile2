using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class TrialEconomyTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void Set(Session session, string name, object value) =>
        typeof(Session).GetField(name, Private)!.SetValue(session, value);
    private static T Get<T>(Session session, string name) =>
        (T)typeof(Session).GetField(name, Private)!.GetValue(session)!;
    private static void Call(Session session, string method, params object[] args) =>
        typeof(Session).GetMethod(method, Private)!.Invoke(session, args);
    private static readonly uint Bag = InstanceInventoriesPoe2.InventoryId(0);
    private static readonly Poe2Items.ItemType Relic = new("Metadata/Items/Relics/SanctumRelic1x2", 2, "Urn Relic",
        202, 1, 2, 1, 10, ["Base", "LocalStats", "Mods"], ClassName: "Relic");
    private static readonly Poe2Items.ItemType Filler = new("Filler", 3, "Filler", 203, 1, 1, 1, 11, ["Base"]);
    private static Poe2Items.ItemType Orb(string id, uint hash) =>
        new(id, (int)hash, id, hash, 1, 1, 1, 12, ["Base", "Stack"], MaxStack: 20);
    private static readonly Poe2Items.ItemType Bronze = Orb(Poe2Currency.OrbOfTransmutation, 101),
        Silver = Orb(Poe2Crafting.RegalOrb, 102), Gold = Orb(Poe2Crafting.ExaltedOrb, 103);
    private static readonly Dictionary<string, Poe2Items.ItemType> Items =
        new[] { Bronze, Silver, Gold, Relic, Filler }.ToDictionary(t => t.Id);
    private static readonly string[] Rooms = ["endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual"];

    private sealed class Saves : ITrialSaveScopePoe2
    {
        public bool Saving;
        public int Pairs;
        public IReadOnlyList<SavedItem> Items = [];
        public IReadOnlyCollection<string> Flags = [];
        public T SaveTrial<T>(Func<T> mutation)
        {
            var oldFlags = Flags;
            var oldItems = Items;
            Saving = true;
            try
            {
                T result = mutation();
                if (oldItems != Items)
                {
                    Assert.NotSame(oldFlags, Flags);
                    Pairs++;
                }
                return result;
            }
            finally { Saving = false; }
        }
    }

    // Enter the higher trial at the same point as the room tests. Drive all player
    // choices via real chat frames and inspect the serialized main bag.
    private static Session Enter(SekhemasCarryPoe2? carry = null, string zone = Poe2HigherTrials.Twins,
        Saves? saves = null, IEnumerable<SavedItem>? bag = null, string player = "Player", bool enabled = true,
        IReadOnlyDictionary<string, Poe2Items.ItemType>? types = null, Random? random = null)
    {
        var boss = new Poe2Monster("Boss", 1, 68, new MonsterObjectPoe2(260, 200, 400, MonsterObjectPoe2.BaseComponents));
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 400, Mana: 100, Name: player, ClassRow: 1),
            area: new Poe2Areas.Area(zone, 110, 68, [], Act: 2), monsters: [boss], gold: 321, itemTypes: types ?? Items,
            items: bag ?? saves?.Items, questFlags: saves?.Flags, random: random ?? new Random(15),
            onQuestFlags: saved => { if (saves is not null) saves.Flags = saved; },
            onItems: saved => { if (saves is not null) { Assert.True(saves.Saving); saves.Items = saved; } }, trialMode: TrialModePoe2.Encounter)
        {
            TrialChallengesOn = true, TrialExpeditionsOn = enabled,
            SekhemasCarry = carry, TrialSaves = saves,
            TrialRooms = [.. Rooms.Select(k => new Poe2TrialRoom(k, (1, 1), (2, 2), [], []))]
        };
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        Set(s, "_roomIndex", 0);
        Set(s, "_higherGuardians", new HashSet<int> { 0 });
        Call(s, "StartHigherHonour", 0d);
        return s;
    }

    private static void Complete(Session s, params int[] rooms)
    {
        foreach (int i in rooms)
        {
            Set(s, "_roomIndex", i);
            Call(s, "SettleSekhemasRoom", i, Rooms[i]);
        }
    }

    private static void Clear(Session s)
    {
        Set(s, "_roomIndex", -1);
        Set(s, "_higherRoomWon", true);
        Call(s, "FinishSekhemasMarket");
    }

    private static void Chat(Session s, string command) => s.Handle(
        new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/sekhemas " + command).U8(0).ToArray(), 1);

    [Fact]
    public void Locked_off_legacy_and_disabled_routes_cannot_redeem_offers_or_spend_gold()
    {
        foreach (var s in new[] { Enter(enabled: false), Enter(zone: "G3_10"), Enter() })
        {
            Chat(s, "buy 1");
            Chat(s, "forge all");
            Chat(s, "chest silver");
            Call(s, "FinishSekhemasMarket");
            Assert.Equal(0, s.SekhemasWater);
            Assert.Equal(0, s.SekhemasKeys.Sum());
            Assert.Equal(321u, s.Gold);
            Assert.Empty(s.SavedItems);
        }
    }

    [Fact]
    public void Fountains_room_effects_and_key_duplication_settle_once()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(9));
        Assert.True(s.GrantSekhemasEffect(55));
        Assert.True(s.GrantSekhemasEffect(12));
        Complete(s, 0, 0);
        Assert.Equal(570, s.SekhemasWater);
        Assert.True(s.GrantSekhemasEffect(77));
        Complete(s, 1, 1);
        Assert.Equal(2, s.SekhemasKeys[0]);
        Assert.False(s.HasSekhemasEffect(77));
        Assert.True(s.GrantSekhemasEffect(86));
        Complete(s, 4);
        Assert.Equal(2, s.SekhemasKeys[1]);
        Assert.True(s.GrantSekhemasEffect(22));
        Complete(s, 5);
        Assert.Equal(480, s.SekhemasWater);
        Assert.True(s.GrantSekhemasEffect(34));
        Clear(s);
        Clear(s);
        Assert.Equal(0, s.SekhemasWater);
        Assert.Equal(4, s.SekhemasKeys[1]);
    }

    [Fact]
    public void Shop_does_not_take_water_for_insufficient_money_full_honour_or_sold_offers()
    {
        var s = Enter();
        Complete(s, 0, 3);
        Chat(s, "shop");
        Chat(s, "buy 1");
        Chat(s, "buy 2");
        Assert.Equal(200, s.SekhemasWater);
        Assert.Empty(s.SavedItems);
        Assert.True(s.GrantSekhemasEffect(31));
        Chat(s, "buy 1");
        Chat(s, "buy 1");
        Assert.Equal(50, s.SekhemasWater);
        Assert.Single(s.SavedItems, i => i.TypeHash == Relic.Hash && i.Mods?.Count > 0);
        Assert.True(s.GrantSekhemasEffect(83));
        Chat(s, "buy 2");
        Assert.True(s.HasSekhemasEffect(83));
        Chat(s, "buy 3");
        Assert.False(s.HasSekhemasEffect(83));
        Assert.Equal(50, s.SekhemasWater);
        Assert.Equal(321u, s.Gold);
    }

    [Fact]
    public void Full_bag_retries_both_purchases_and_cache_then_serialized_receipts_block_replay()
    {
        var saves = new Saves();
        var full = from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 12)
                   select new SavedItem(Bag, (byte)x, (byte)y, Filler.Hash, 1);
        var s = Enter(saves: saves, bag: full);
        var bag = Get<Poe2Inventory>(s, "_mainInventory");
        Complete(s, 0, 5, 3);
        Chat(s, "buy 1");
        Assert.Equal(520, s.SekhemasWater);
        Assert.Equal(0, saves.Pairs);
        foreach (var e in bag.Items.Where(i => i.X == 0 && i.Y < 2).ToArray()) bag.Remove(e.Id);
        Chat(s, "buy 1");
        Assert.Equal(220, s.SekhemasWater);
        Assert.Equal(1, saves.Pairs);
        Complete(s, 1, 6);
        Chat(s, "chest bronze 1");
        Assert.Equal(1, s.SekhemasKeys[0]);
        Assert.Equal(1, saves.Pairs);
        bag.Remove(bag.Items.First(i => i.X == 1).Id);
        Chat(s, "chest bronze 1");
        Chat(s, "chest bronze 1");
        Assert.Equal(0, s.SekhemasKeys[0]);
        Assert.Equal(2, saves.Pairs);
        Assert.Single(saves.Items, i => i.TypeHash == Bronze.Hash && i.Stack == 1);
        var retry = Enter(saves: saves);
        Complete(retry, 0, 5, 1, 6);
        Chat(retry, "chest bronze 1");
        Assert.Equal(1, retry.SekhemasKeys[0]);
        Assert.Equal(2, saves.Pairs);
        Assert.Single(retry.SavedItems, i => i.TypeHash == Bronze.Hash && i.Stack == 1);
    }

    [Fact]
    public void Twin_wallet_transfers_once_to_Ashar_including_unspent_keys_and_permits_forge_only_after_victory()
    {
        var carry = new SekhemasCarryPoe2();
        var twins = Enter(carry);
        Complete(twins, 0, 1, 4, 5);
        Chat(twins, "forge all");
        Assert.Equal(520, twins.SekhemasWater);
        Assert.True(twins.GrantSekhemasEffect(55));
        Clear(twins);
        Chat(twins, "chest silver 1");
        Assert.Equal(new[] { 1, 1, 0 }, twins.SekhemasKeys);
        Call(twins, "CarrySekhemasToAshar");
        var next = Enter(carry, Poe2HigherTrials.Ashar);
        Assert.Equal(520, next.SekhemasWater);
        Assert.Equal(new[] { 1, 1, 0 }, next.SekhemasKeys);
        Assert.False(next.HasSekhemasEffect(55));
        Complete(next, 0);
        Clear(next);
        Chat(next, "forge");
        Assert.Equal(720, next.SekhemasWater);
        Chat(next, "forge all");
        Chat(next, "forge all");
        Assert.Equal(0, next.SekhemasWater);
        Assert.Equal(new[] { 2, 1, 2 }, next.SekhemasKeys);
        Chat(next, "chest gold 1");
        Chat(next, "chest gold 1");
        Assert.Single(next.SavedItems, i => i.TypeHash == Gold.Hash && i.Stack == 1);
        Assert.Equal(1, next.SekhemasKeys[2]);
        var replay = Enter(carry, Poe2HigherTrials.Ashar);
        Assert.Equal(0, replay.SekhemasWater);
        Assert.Equal(0, replay.SekhemasKeys.Sum());
    }

    [Fact]
    public void Shrine_is_one_use_and_real_hits_obey_water_and_affliction_effects()
    {
        var s = Enter();
        Complete(s, 0, 2);
        Chat(s, "boon 12");
        Assert.True(s.HasSekhemasEffect(115));
        Assert.True(s.GrantSekhemasEffect(10));
        Assert.True(s.GrantSekhemasEffect(11));
        Assert.Equal(1, s.SekhemasKeys.Sum());
        Assert.False(s.GrantSekhemasEffect(11));
        Assert.Equal(1, s.SekhemasKeys.Sum());
        _ = s.BossHitPlayer(0, _ => true, (50, 50), 1).ToList();
        Assert.Equal(182, s.SekhemasWater);
        int damaged = s.SekhemasHonour;
        Chat(s, "shrine tabina");
        Assert.Equal(damaged + 36, s.SekhemasHonour);
        Assert.Equal(177, s.SekhemasWater);
        Chat(s, "shrine balbala");
        Assert.Equal(177, s.SekhemasWater);
        Assert.True(s.GrantSekhemasEffect(53));
        Complete(s, 5);
        Assert.Equal(177, s.SekhemasWater);
    }

    [Fact]
    public void Shrine_restores_the_fitted_fountain_relic_bonus_and_fountain_of_youth_once()
    {
        var type = Relic with { Id = "Metadata/Items/Relics/SanctumRelic3x1", Width = 3, Height = 1, Hash = 227 };
        var items = new Dictionary<string, Poe2Items.ItemType>(Items) { [type.Id] = type };
        var relic = new SavedItem(Bag, 0, 0, type.Hash, 1, 80, (byte)ItemRarity.Magic,
            Mods: [new SavedMod(11180, [30])]);
        var s = Enter(types: items, bag: [relic]);
        Complete(s, 0, 2);
        Assert.True(s.GrantSekhemasEffect(80));
        _ = s.BossHitPlayer(0, _ => true, (250, 250), 1).ToList();
        Chat(s, "shrine tabina");
        Chat(s, "shrine tabina");
        Assert.Equal(340, s.SekhemasHonour); // 400 - 250 + 400 * (10% + 30%) + 30
        Assert.Equal(195, s.SekhemasWater);
    }

    [Fact]
    public void Pledge_applies_one_real_damage_cost_each_room_and_cannot_open_again()
    {
        var s = Enter();
        Chat(s, "boon 10");
        Complete(s, 6);
        Chat(s, "chest gold 1");
        Assert.Empty(s.SavedItems);
        Chat(s, "chest gold 1 free");
        Chat(s, "chest silver 1 free");
        Assert.Equal(300, s.PlayerLife);
        Assert.Single(s.SavedItems, x => x.TypeHash == Gold.Hash);
        Assert.DoesNotContain(s.SavedItems, x => x.TypeHash == Silver.Hash);
        Clear(s);
        Chat(s, "chest bronze 1 free");
        Chat(s, "chest silver 1 free");
        Assert.Equal(200, s.PlayerLife);
        Assert.Equal(1, s.SekhemasKeys[1]);
        Assert.Single(s.SavedItems, x => x.TypeHash == Bronze.Hash);
        Assert.DoesNotContain(s.SavedItems, x => x.TypeHash == Silver.Hash);
    }

    [Fact]
    public void Starting_water_is_not_added_twice_and_failure_destroys_the_wallet()
    {
        var carry = new SekhemasCarryPoe2();
        var starter = new SavedItem(Bag, 0, 0, Relic.Hash, 1, 80, (byte)ItemRarity.Magic,
            Mods: [new SavedMod(20085, [35])]);
        var twins = Enter(carry, bag: [starter]);
        Assert.Equal(35, twins.SekhemasWater);
        Complete(twins, 0, 1);
        Clear(twins);
        Call(twins, "CarrySekhemasToAshar");
        var ashar = Enter(carry, Poe2HigherTrials.Ashar, bag: [starter]);
        Assert.Equal(235, ashar.SekhemasWater);
        Assert.Equal(2, ashar.SekhemasKeys.Sum());
        Set(ashar, "_roomIndex", -1);
        Call(ashar, "FailTrialRoute");
        Assert.Equal(0, ashar.SekhemasWater);
        Assert.Equal(0, ashar.SekhemasKeys.Sum());
        Chat(ashar, "chest bronze 1");
        Assert.DoesNotContain(ashar.SavedItems, item => item.TypeHash == Bronze.Hash);
        Assert.Equal(35, Enter(carry, bag: [starter]).SekhemasWater);
    }

    [Fact]
    public void Monster_drop_is_once_only_and_Pledge_to_the_Deserted_suppresses_it()
    {
        var s = Enter();
        Call(s, "SekhemasMarketKill", 0);
        Assert.Equal(0, s.SekhemasWater);
        Get<int[]>(s, "_monsterLife")[0] = 0;
        Call(s, "SekhemasMarketKill", 0);
        Call(s, "SekhemasMarketKill", 0);
        Assert.Equal(80, s.SekhemasWater);
        var blocked = Enter();
        Chat(blocked, "boon 11");
        Get<int[]>(blocked, "_monsterLife")[0] = 0;
        Call(blocked, "SekhemasMarketKill", 0);
        Assert.Equal(0, blocked.SekhemasWater);
        Complete(blocked, 0, 3);
        Chat(blocked, "buy 1");
        Assert.Equal(50, blocked.SekhemasWater);
    }

    [Fact]
    public void The_real_three_tiers_of_cache_loot_serialize_and_reload()
    {
        if (!Poe2Build.Is100 || VendorsPoe2Tests.RealData() is not { } dir) return;
        var types = Poe2Items.Load(Path.Combine(dir, "item-types.json"));
        string[][] expected =
        [
            [Poe2Currency.OrbOfTransmutation, Poe2Crafting.RegalOrb, Poe2Crafting.ExaltedOrb],
            [Poe2Currency.OrbOfAugmentation, Poe2Crafting.OrbOfAlchemy, Poe2Crafting.ChaosOrb]
        ];
        foreach (int choice in new[] { 1, 2, 3 })
        {
            var s = Enter(zone: Poe2HigherTrials.Zarokh, types: types);
            Complete(s, 1, 4);
            Clear(s);
            foreach (string tier in new[] { "bronze", "silver", "gold" })
            {
                Chat(s, $"chest {tier} {choice}");
                Chat(s, $"chest {tier} {choice}");
            }
            Assert.Equal(3, s.SavedItems.Count);
            Assert.Equal(0, s.SekhemasKeys.Sum());
            var reload = Enter(zone: Poe2HigherTrials.Zarokh, types: types, bag: s.SavedItems);
            Assert.Equal(3, reload.MainInventory.Count);
            if (choice == 3)
            {
                Assert.All(reload.MainInventory, entry =>
                {
                    var type = types.Values.Single(t => t.Hash == entry.Item.TypeHash);
                    Assert.Equal("Relic", type.ClassName);
                    Assert.Equal(ItemRarity.Magic, entry.Item.Rarity);
                    Assert.NotEmpty(entry.Item.Mods);
                    Assert.All(entry.Item.Mods, mod => Assert.True(Poe2Relics.Fits(type, mod)));
                });
            }
            else
                Assert.Equal(expected[choice - 1].Select(id => types[id].Hash).Order(),
                    reload.MainInventory.Select(entry => entry.Item.TypeHash).Order());
        }
    }

    private sealed class Proc : GameServer.TestSupport.SteadyRandom
    {
        public override int Next(int maxValue) => 0;
    }

    [Fact]
    public void Fitted_relic_stats_change_pickups_room_income_honour_and_keys_on_floor_clear()
    {
        var large = Relic with { Id = "Metadata/Items/Relics/SanctumRelic4x1", Width = 4, Height = 1, Hash = 225 };
        var types = new Dictionary<string, Poe2Items.ItemType>(Items) { [large.Id] = large };
        SavedItem Magic(ushort prefix, int a, ushort suffix, int b) =>
            new(Bag, 0, 0, large.Hash, 1, 80, (byte)ItemRarity.Magic,
                Mods: [new SavedMod(prefix, [a]), new SavedMod(suffix, [b])]);
        var s = Enter(zone: Poe2HigherTrials.Zarokh, types: types, random: new Proc(), bag: [Magic(22961, 8, 25395, 30)]);
        _ = s.BossHitPlayer(0, _ => true, (100, 100), 1).ToList();
        Assert.Equal(300, s.SekhemasHonour);
        Complete(s, 1);
        Assert.Equal(2, s.SekhemasKeys[0]);
        Assert.Equal(360, s.SekhemasHonour);
        var other = Enter(zone: Poe2HigherTrials.Zarokh, types: types, random: new Proc(), bag: [Magic(6617, 4, 16671, 12)]);
        Complete(other, 1);
        Assert.Equal(12, other.SekhemasWater);
        Assert.Equal(1, other.SekhemasKeys[0]);
        Clear(other);
        Assert.Equal(24, other.SekhemasWater);
        Assert.Equal(new[] { 0, 1, 1 }, other.SekhemasKeys);
    }

    [Fact]
    public void Merchant_uses_real_relic_cost_and_choice_modifiers_and_dice_cannot_restock_a_sold_relic()
    {
        var medium = Relic with { Id = "Metadata/Items/Relics/SanctumRelic3x1", Width = 3, Height = 1, Hash = 226 };
        var items = new Dictionary<string, Poe2Items.ItemType>(Items) { [medium.Id] = medium };
        var relic = new SavedItem(Bag, 0, 0, medium.Hash, 1, 80, (byte)ItemRarity.Magic,
            Mods: [new SavedMod(23196, [1]), new SavedMod(23705, [-7])]);
        var s = Enter(zone: Poe2HigherTrials.Zarokh, types: items, random: new Proc(), bag: [relic]);
        Complete(s, 0, 5, 3);
        Assert.True(s.GrantSekhemasEffect(84));
        Chat(s, "buy 1");
        Assert.Equal(520 - 279, s.SekhemasWater);
        Assert.Single(s.SavedItems, x => x.TypeHash == Relic.Hash);
        Chat(s, "buy 6");
        Assert.True(s.SekhemasWater < 241);
        Chat(s, "reroll");
        Chat(s, "buy 1");
        Assert.Single(s.SavedItems, x => x.TypeHash == Relic.Hash);
    }
}
