using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public partial class SekhemasRelicTests
{
    private const string Held = "SanctumIntroNewHaveQuestTexts", Consumed = "SanctumDeleteQuestKey";
    private const string Running = "QuestSanctumInProgress", Taken = "SanctumFreeRelicTaken";
    private const string Key = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    private const string Root = "Metadata/Items/Relics/SanctumRelic";
    private static readonly uint Bag = InstanceInventoriesPoe2.InventoryId(0);
    private static readonly Poe2Quests Quests = new(
        [Held, Taken, Running, Consumed, "SanctumFirstAreaEntered", "SanctumInProgress", "Sanctum-KillFloorBossEntered",
         "G2_2SaltGolemBossSeen", "Sanctum-KillFloorBossCompleted", "Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted",
         "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted", Poe2PassiveTree.FirstTrialFlag,
         "HaveAscendancy", "AscendancyDevice1Used", "AscendancyPoints1"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Key] = new(Held, Consumed, "grant_quest_flag_trigger_npc_audio") });
    private static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "Witch1", "Infernalist", 1, 1)],
        new Dictionary<string, int> { ["AscendancyPoints1"] = 2 });
    private static Poe2Items.ItemType Base(byte width, byte height) => new(Root + $"{width}x{height}", 2, "Relic",
        (uint)(200 + width * 10 + height), width, height, 1, 10, ["Base", "LocalStats", "Mods"], ClassName: "Relic");
    private static readonly Poe2Items.ItemType Small = Base(1, 2), Medium = Base(3, 1), Large = Base(2, 2), Wide = Base(4, 1);
    private static readonly Poe2Items.ItemType Barya = new(Key, 1, "Barya", 101, 1, 1, 1, 1, ["Base", "Quest"]);
    private static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Barya, Small, Medium, Large, Wide }.ToDictionary(t => t.Id);
    private static SavedItem Magic(Poe2Items.ItemType type, byte x, params SavedMod[] mods) =>
        new(Bag, x, 0, type.Hash, 1, 80, (byte)ItemRarity.Magic, Mods: mods);

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void Set(Session s, string field, object value) => typeof(Session).GetField(field, Private)!.SetValue(s, value);
    private static void Call(Session s, string method, params object[] args) =>
        typeof(Session).GetMethod(method, Private)!.Invoke(s, args);

    // No generated terrain in these tests. Supply room transitions explicitly and keep the
    // actual item deserialiser, chat, damage, objective, completion and reward code paths.
    private static Session Enter(IReadOnlyList<SavedItem>? bag = null, int distance = 60, bool mind = false,
        string area = "Sanctum_1", bool taken = false, bool key = true, SekhemasCarryPoe2? carry = null, Random? random = null,
        uint shield = 0, int bypass = 0)
    {
        List<SavedItem> items = key ? [new(Bag, 0, 0, Barya.Hash, 1)] : [];
        items.AddRange(bag ?? []);
        var flags = new List<string> { Held };
        if (taken) flags.Add(Taken);
        if (area == "Sanctum_1") flags.AddRange([Running, "SanctumFirstAreaEntered", "SanctumInProgress", "Sanctum-KillFloorBossEntered"]);
        var boss = new Poe2Monster(Session.SekhemasBoss, 1, 22,
            new MonsterObjectPoe2(200 + distance, 200, 600, MonsterObjectPoe2.BaseComponents)) { Placement = Session.SekhemasBossSlot };
        var guard = new Poe2Monster("Guard", 1, 22, new MonsterObjectPoe2(260, 200, 500, MonsterObjectPoe2.BaseComponents))
            { Placement = Poe2TrialRoom.Slot(0, 0) };
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node> {
            [60000] = new(60000, "test_bypass", "Shield split", [("base_all_damage_bypass_energy_shield_%", 0, bypass)]),
            [45918] = new(45918, "passive_keystone_mind_over_matter", "Mind Over Matter", [("keystone_mana_shield", 1893, 1)], Keystone: true)
        });
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 200, Mana: 100, EnergyShield: shield, Name: "Trial", ClassRow: 1,
                Stats: mind && Poe2Build.Is100 ? [(Poe2Build.Stat(24989), 55)] : null),
            area: new Poe2Areas.Area(area, 110, 22, [], Act: 2), monsters: [boss, guard], quests: Quests, itemTypes: Types,
            passiveNodes: nodes, passives: bypass != 0 ? [60000] : mind ? [45918] : [], items: items, questFlags: flags, random: random ?? new Random(18), trialMode: TrialModePoe2.Encounter)
            { TrialChallengesOn = true, TrialExpeditionsOn = true, SekhemasCarry = carry, SekhemasRewardLanding = (204, 194) };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        if (area == "G2_13") return s;
        Set(s, "_roomIndex", 0);
        if (area == "Sanctum_1")
        {
            Set(s, "_trialGuardian", 0);
            Call(s, "StartSekhemas", 0d);
        }
        else
        {
            Set(s, "_higherGuardians", new HashSet<int> { 0 });
            Call(s, "StartHigherHonour", 0d);
        }
        return s;
    }

    private static void Chat(Session s, string action, double now) => s.Handle(
        new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/sekhemas " + action).U8(0).ToArray(), now);
    private static void Hit(Session s, int amount, int i = 0, double now = 1) =>
        _ = s.BossHitPlayer(i, _ => true, (amount, amount), now).ToList();
    private static void Guardian(Session s)
    {
        Set(s, "_roomIndex", -1);
        Call(s, "BeginSekhemasGuardianRoom", 40d);
        Chat(s, "1", 41);
        Call(s, "TickSekhemas", 54d);
    }

    [Fact]
    public void Starter_needs_a_real_key_and_free_space_and_is_not_repeated_on_reload()
    {
        var noKey = Enter(area: "G2_13", key: false);
        Call(noKey, "OfferFreeRelic");
        Assert.DoesNotContain(Taken, noKey.QuestFlags);
        var full = Enter([.. from x in Enumerable.Range(0, 12) from y in new[] { 1, 3 }
            select new SavedItem(Bag, (byte)x, (byte)y, Small.Hash, 1)], area: "G2_13");
        Call(full, "OfferFreeRelic");
        Assert.DoesNotContain(Taken, full.QuestFlags);
        var s = Enter(area: "G2_13");
        Call(s, "OfferFreeRelic");
        Call(s, "OfferFreeRelic");
        Assert.Contains(Taken, s.QuestFlags);
        var relic = Assert.Single(s.SavedItems, m => m.TypeHash == Small.Hash);
        Assert.Equal((byte)ItemRarity.Magic, relic.Rarity);
        Assert.Equal(new ushort[] { 13878, 24587 }, relic.Mods!.Select(m => m.Hash));
        var returned = Enter([relic], area: "G2_13", taken: true);
        Call(returned, "OfferFreeRelic");
        Assert.Single(returned.MainInventory, m => m.Item.TypeHash == Small.Hash);
        var again = Enter([relic]);
        Assert.Equal(200 + relic.Mods![0].Values[0] * 2, again.SekhemasHonour);
    }

    [Fact]
    public void Every_supported_tier_accepts_its_exact_range_size_and_level_but_not_an_invalid_instance()
    {
        Assert.Equal(138, Poe2Relics.Tiers.Count);
        foreach (var (hash, tier) in Poe2Relics.Tiers)
        {
            var type = tier.Size == 2 ? Small : tier.Size == 3 ? Medium : Large;
            var mod = new ItemMod(ModSection.Explicit, hash, [tier.Min]);
            var item = Poe2Items.Create(type) with { ItemLevel = (byte)tier.Level, Rarity = ItemRarity.Magic, Mods = [mod] };
            var packed = new Poe2Relics();
            Assert.True(packed.Add(type, item, 0));
            Assert.Equal(tier.Min, packed[tier.Stat]);
            Assert.True(Poe2Relics.Fits(type, mod with { Values = [tier.Max] }));
            Assert.False(Poe2Relics.Fits(type, mod with { Values = [tier.Max + 1] }));
            Assert.False(Poe2Relics.Fits(type, mod with { Values = [tier.Min - 1] }));
            Assert.False(Poe2Relics.Fits(type, mod with { Section = ModSection.Implicit }));
            Assert.False(Poe2Relics.Fits(type == Small ? Large : Small, mod));
            Assert.False(packed.Add(type, item with { ItemLevel = (byte)(tier.Level - 1) }, 4));
            Assert.False(packed.Add(type, item with { Identified = false }, 4));
            Assert.False(packed.Add(type, item with { Rarity = ItemRarity.Unique }, 4));
            Assert.False(packed.Add(type, item with { Mods = [mod, mod] }, 4));
            Assert.Equal(1, packed.Count);
        }
    }

    [Fact]
    public void Initial_grid_fits_three_urns_and_rejects_unidentified_oversized_and_unallocated_items()
    {
        var urn = Magic(Small, 1, new SavedMod(13878, [10]), new SavedMod(24587, [10]));
        var s = Enter([urn with { X = 6 }, urn with { X = 5 }, urn, urn with { X = 4 }, urn with { X = 3, Unidentified = true }]);
        Assert.Equal(260, s.SekhemasHonour);
        Hit(s, 100);
        Assert.Equal(190, s.SekhemasHonour);
        Assert.Equal(100, s.PlayerLife);
        Assert.Equal(6, s.MainInventory.Count);
        Assert.Equal(6, s.SavedItems.Count);
        var longBase = Base(1, 4);
        var item = Poe2Items.Create(longBase) with { ItemLevel = 80, Rarity = ItemRarity.Magic,
            Mods = [new(ModSection.Explicit, 32055, [12])] };
        var loadout = new Poe2Relics();
        Assert.False(loadout.Add(longBase, item, 0));
        Assert.True(loadout.Add(longBase, item, 1));
    }

    [Fact]
    public void Damage_to_life_and_to_honour_are_independent_and_resistance_has_a_cap()
    {
        var relic = Magic(Medium, 1, new SavedMod(51462, [-5]), new SavedMod(25843, [40]));
        var s = Enter([relic, relic with { Y = 1 }]);
        Hit(s, 100);
        Assert.Equal(100, s.PlayerLife);
        Assert.Equal(178, s.SekhemasHonour); // two boss reductions, then resistance limited to 75%
        Hit(s, 2);
        Assert.Equal(178, s.SekhemasHonour);
        Hit(s, 1);
        Assert.Equal(177, s.SekhemasHonour);
    }

    [Fact]
    public void Higher_floor_grid_permits_a_resistance_cap_relic_but_it_never_grants_resistance_by_itself()
    {
        var cap = Magic(Wide, 1, new SavedMod(61415, [3]));
        var resistance = Magic(Medium, 1, new SavedMod(25843, [40]));
        var bare = Enter([cap], area: Poe2HigherTrials.Zarokh);
        Hit(bare, 100);
        Assert.Equal(100, bare.SekhemasHonour);
        var full = Enter([cap, resistance with { Y = 1 }, resistance with { Y = 2 }], area: Poe2HigherTrials.Zarokh);
        Hit(full, 100);
        Assert.Equal(178, full.SekhemasHonour);
    }

    private sealed class AlwaysProc : GameServer.TestSupport.SteadyRandom
    {
        public override int Next(int maxValue) => 0;
    }

    [Fact]
    public void Avoidance_does_not_erase_a_pledge_and_preventing_zero_does_not_resurrect_life()
    {
        var relic = Magic(Large, 1, new SavedMod(61653, [5]), new SavedMod(63792, [7]));
        var s = Enter([relic], random: new AlwaysProc());
        Chat(s, "boon 4", 0.1);
        Assert.Equal(200, s.SekhemasHonour);
        var next = Enter([relic], random: new AlwaysProc());
        Chat(next, "boon 7", 0.1);
        Hit(next, 101);
        Assert.Equal(1, next.SekhemasHonour);
        Assert.Equal(99, next.PlayerLife);
        Hit(next, 99);
        Assert.Equal(0, next.PlayerLife);
        Assert.Equal(0, next.SekhemasHonour);
    }

    [Fact]
    public void Guard_reduction_only_applies_to_guard_attacks_and_does_not_reduce_real_health_loss()
    {
        var s = Enter([Magic(Medium, 1, new SavedMod(39114, [-5]))]);
        Hit(s, 100, 1);
        Assert.Equal(100, s.PlayerLife);
        Assert.Equal(105, s.SekhemasHonour);
        Hit(s, 20);
        Assert.Equal(85, s.SekhemasHonour);
    }

    [Fact]
    public void Life_bonus_is_applied_once_then_removed_on_abandon_and_ward_and_mana_are_real_inputs()
    {
        var s = Enter([Magic(Small, 1, new SavedMod(7678, [8]))]);
        Assert.Equal(216, s.PlayerLife);
        Assert.Equal(216, s.SekhemasHonour);
        _ = s.Sheet;
        Chat(s, "abandon", 1);
        Assert.Equal(200, s.PlayerLife);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.Equal(Poe2Build.Is100 ? 355 : 300, Enter(mind: true).SekhemasHonour);
    }

    [Theory]
    [InlineData(10, 135)]
    [InlineData(60, 100)]
    public void Close_range_only_reduces_honour_loss(int distance, int honour)
    {
        var s = Enter(distance: distance);
        Hit(s, 100);
        Assert.Equal(honour, s.SekhemasHonour);
        Assert.Equal(100, s.PlayerLife);
    }

    [Theory]
    [InlineData(1, 130, 150)]
    [InlineData(2, 80, 60)]
    public void First_pact_changes_real_damage_in_both_directions_and_cannot_be_replaced(int choice, int hurt, int dealt)
    {
        var s = Enter();
        Chat(s, "boon " + choice, 0.1);
        Chat(s, "boon 4", 0.2);
        Hit(s, 100);
        Assert.Equal(200 - hurt, s.PlayerLife);
        Assert.Equal(200 - hurt, s.SekhemasHonour);
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 100, 55).ToList();
        Assert.Equal(600 - dealt, s.MonsterLife(0));
    }

    [Fact]
    public void Boss_and_guard_modifiers_distinguish_the_actual_target()
    {
        var s = Enter([Magic(Medium, 1, new SavedMod(15606, [15])), Magic(Medium, 1, new SavedMod(63326, [11])) with { Y = 1 }]);
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 100, 55).ToList();
        _ = s.DamageMonsterQuietly(1, 100, 55).ToList();
        Assert.Equal(485, s.MonsterLife(0));
        Assert.Equal(389, s.MonsterLife(1));
    }

    [Fact]
    public void Garukhan_ignores_one_hit_per_room_but_the_reduced_capacity_persists()
    {
        var s = Enter();
        Chat(s, "boon 4", 0.1);
        Hit(s, 20);
        Assert.Equal(200, s.PlayerLife);
        Assert.Equal(150, s.SekhemasHonour);
        Hit(s, 20);
        Assert.Equal(180, s.PlayerLife);
        Call(s, "CompleteSekhemasRoom");
        Hit(s, 20);
        Assert.Equal(180, s.PlayerLife);
        Assert.Equal(130, s.SekhemasHonour);
        Call(s, "CompleteSekhemasRoom");
        Call(s, "CompleteSekhemasRoom");
        Hit(s, 20);
        Hit(s, 20);
        Assert.Equal(130, s.SekhemasHonour);
        Hit(s, 10);
        Assert.Equal(120, s.SekhemasHonour);
    }

    [Fact]
    public void A_pact_can_revive_honour_once_but_never_prevent_real_death()
    {
        var s = Enter();
        Chat(s, "boon 5", 0.1);
        Guardian(s);
        Call(s, "DamageSekhemas", 190, 55d, true, -1);
        Call(s, "DamageSekhemas", 10, 56d, true, -1);
        Assert.Equal(200, s.SekhemasHonour);
        Hit(s, 15, now: 57);
        Chat(s, "spring", 58);
        Assert.Equal(185, s.SekhemasHonour);
        Call(s, "DamageSekhemas", 100, 59d, true, -1);
        Call(s, "DamageSekhemas", 85, 60d, true, -1);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.DoesNotContain(Running, s.QuestFlags);
        var dead = Enter();
        Chat(dead, "boon 5", 0.1);
        Hit(dead, 200);
        Assert.Equal(0, dead.PlayerLife);
        Assert.Equal(0, dead.SekhemasHonour);
    }

    [Fact]
    public void Fountain_and_room_affixes_heal_honour_not_life()
    {
        var s = Enter([Magic(Medium, 1, new SavedMod(22396, [20]), new SavedMod(11180, [30]))]);
        Chat(s, "boon 3", 0.1);
        Assert.Equal(250, s.SekhemasHonour);
        Hit(s, 140);
        Guardian(s);
        Chat(s, "spring", 55);
        Assert.Equal(183, s.SekhemasHonour);
        Assert.Equal(60, s.PlayerLife);
        var room = Enter([Magic(Large, 1, new SavedMod(41836, [-6]), new SavedMod(32055, [10]))]);
        Hit(room, 100);
        Call(room, "CompleteSekhemasRoom");
        Assert.Equal(116, room.SekhemasHonour);
        Assert.Equal(106, room.PlayerLife);
    }

    [Fact]
    public void Failure_cannot_turn_a_nonlethal_hit_into_a_real_death_when_the_relic_expires()
    {
        var s = Enter([Magic(Small, 1, new SavedMod(7678, [8]))]);
        Chat(s, "boon 7", 0.1);
        Hit(s, 201);
        Assert.Equal(15, s.PlayerLife);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
    }

    [Fact]
    public void Low_life_curse_and_restoration_boon_both_apply()
    {
        var s = Enter();
        Chat(s, "boon 6", 0.1);
        Hit(s, 140);
        Hit(s, 10);
        Assert.Equal(40, s.PlayerLife);
        Guardian(s);
        Chat(s, "spring", 55);
        Assert.Equal(130, s.SekhemasHonour);
        Assert.Equal(40, s.PlayerLife);
    }

    [Fact]
    public void Leathers_revive_with_half_capacity_and_adrenaline_only_triggers_on_entering_the_boss_room()
    {
        var s = Enter();
        Chat(s, "boon 8", 0.1);
        Hit(s, 10);
        Assert.Equal(187, s.PlayerLife);
        Call(s, "DamageSekhemas", 180, 2d, true, -1);
        Call(s, "DamageSekhemas", 7, 3d, true, -1);
        Assert.Equal(100, s.SekhemasHonour);
        Assert.Equal(100, s.SekhemasMaximumHonour);
        var next = Enter();
        Chat(next, "boon 9", 0.1);
        Hit(next, 100);
        Guardian(next);
        Assert.Equal(160, next.SekhemasHonour);
        Call(next, "BeginSekhemasGuardianRoom", 55d);
        Assert.Equal(160, next.SekhemasHonour);
        _ = next.DamageMonsterQuietly(0, 100, 56).ToList();
        Assert.Equal(540, next.MonsterLife(0));
    }

    [Fact]
    public void Winning_drops_one_real_relic_at_the_landing_and_pickup_survives_serialisation()
    {
        var s = Enter();
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 1000, 55).ToList();
        Assert.Contains(Consumed, s.QuestFlags);
        Call(s, "SekhemasRelicReward", (204, 194));
        var (id, drop) = Assert.Single(s.GroundItems, p => p.Value.Item.Rarity == ItemRarity.Magic);
        Assert.Equal((204, 194), (drop.GridX, drop.GridY));
        Assert.NotEmpty(drop.Item.Mods);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}000000CC000000C2"), 56);
        s.Tick(56.5);
        var saved = Assert.Single(s.SavedItems, item => item.TypeHash == drop.Item.TypeHash);
        var next = Enter([saved]);
        var actual = Assert.Single(next.MainInventory, e => e.Item.TypeHash == drop.Item.TypeHash).Item;
        Assert.Equal(drop.Item.Mods.Select(m => (m.Hash, m.Values.Single())), actual.Mods.Select(m => (m.Hash, m.Values.Single())));
    }

    [Fact]
    public void The_pledge_and_honour_loss_cross_the_twins_to_Ashar_transition_only_once()
    {
        var carry = new SekhemasCarryPoe2();
        var s = Enter(area: Poe2HigherTrials.Twins, carry: carry);
        Chat(s, "boon 7", 0.1);
        Hit(s, 25);
        Assert.Equal(150, s.SekhemasHonour);
        Call(s, "CarrySekhemasToAshar");
        var next = Enter(area: Poe2HigherTrials.Ashar, carry: carry);
        Assert.Equal(150, next.SekhemasHonour);
        Set(next, "_roomIndex", -1);
        Call(next, "BeginSekhemasGuardianRoom", 2d);
        Hit(next, 40, now: 3);
        Assert.Equal(130, next.SekhemasHonour);
        Assert.Equal(0, Enter(area: Poe2HigherTrials.Ashar, carry: carry).SekhemasHonour);
    }
}
