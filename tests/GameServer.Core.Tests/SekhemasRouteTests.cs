using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class SekhemasRouteTests
{
    const string Running = "QuestSanctumInProgress", Cleared = Poe2PassiveTree.FirstTrialFlag;
    const string Barya = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    const string Held = "SanctumIntroNewHaveQuestTexts", Spent = "SanctumDeleteQuestKey";
    const string Points = "AscendancyPoints1", Have = "HaveAscendancy";
    static readonly byte[] Generated = Convert.FromHexString("009A000000000000000000");
    static readonly Poe2Quests Quests = new(
        [Running, Cleared, Have, Held, Spent, Points, "AscendancyDevice1Used", "Sanctum-KillFloorBossCompleted",
         "Sanctum-KillFloorBossEntered", "SanctumFirstAreaEntered", "G2_2SaltGolemBossSeen", "SanctumInProgress"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Barya] = new(Held, Spent, "grant_quest_flag_trigger_npc_audio") });
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Barya] = new(Barya, 1, "Barya", 18300, 1, 1, 1, 1, ["Base", "Quest"])
    };
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1), new(3, "B", "B", 6, 1)],
        new Dictionary<string, int> { [Points] = 2 });
    static byte[] Chat(string s) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(s).U8(0).ToArray();
    static void Click(Session s, double now)
    {
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ServerObjectId(0):X8}000000D2000000C8"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        s.Tick(now + 0.4);
    }

    sealed class Character
    {
        public string[] Flags = [Held, Running, "SanctumFirstAreaEntered", "SanctumInProgress"];
        public int[] Nodes = [];
        public IReadOnlyList<SavedItem> Items = [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, 18300, 1)];
        public Session Enter(string area = "Sanctum_1", bool enabled = true, bool placed = true, bool reload = false,
            bool selector = false, bool screens = false, bool expeditions = false)
        {
            var boss = new Poe2Monster(Session.SekhemasBoss, 1, 22, new MonsterObjectPoe2(240, 200, 60, MonsterObjectPoe2.BaseComponents))
                { Placement = placed ? Session.SekhemasBossSlot : null };
            var altar = new ServerObjectPoe2("Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1",
                200, 200, ["Positioned", "InteractionAction"]);
            var s = new Session(new PlayerObjectPoe2(204, 194, Life: 200, Mana: 100, ClassRow: 1),
                area: new Poe2Areas.Area(area, 110, 22, [], Act: 2),
                monsters: reload ? [] : [boss], serverObjects: [altar], quests: Quests, itemTypes: Types,
                items: Items, onItems: x => Items = [.. x], questFlags: Flags, onQuestFlags: x => Flags = [.. x],
                passives: Nodes, onPassives: x => Nodes = [.. x], trialMode: enabled ? TrialModePoe2.Encounter : TrialModePoe2.Off)
                { LaterActsTravel = true, SekhemasRewardLanding = (204, 194),
                    TrialChallengesOn = expeditions, TrialExpeditionsOn = expeditions, OpenScreens = screens, TrialSelectorOn = selector };
            s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
            s.Handle(Generated, 0);
            return s;
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Selector_request_requires_all_switches_and_a_live_altar(bool selector, bool screens, bool expeditions)
    {
        var saved = new Character();
        var first = saved.Enter();
        _ = first.DamageMonsterQuietly(0, 300, 1).ToList();
        var s = saved.Enter(reload: true, selector: selector, screens: screens, expeditions: expeditions);
        byte[] open = InstanceWaypointsPoe2.OpenUi(Poe2Screens.Kinds["AscendancyClassSelectorWindow"]);
        byte[] choice = [0, 0x40, 0, 12];
        s.Handle(choice, 0.2);
        Assert.Empty(saved.Nodes);
        var messages = new List<byte[]>();
        messages.AddRange(s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ServerObjectId(0):X8}000000D2000000C8"), 1));
        messages.AddRange(s.Handle(InstanceCombatPoe2Tests.Release, 1));
        messages.AddRange(s.Tick(1.4));
        Assert.Equal(selector && screens && expeditions ? 1 : 0, messages.Count(m => m.SequenceEqual(open)));
        Assert.Equal(0, s.AscendancyPoints);
        s.Handle(Chat("/trial cancel"), 1.6);
        s.Handle(choice, 1.7);
        Assert.Empty(saved.Nodes);
        Click(s, 2);
        s.Walk.Place(400, 400, 2.6);
        s.Handle(choice, 2.7);
        Assert.Empty(saved.Nodes);
        s.Walk.Place(204, 194, 2.8);
        Click(s, 3);
        s.Handle(choice, 3.5);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Equal(0, s.AscendancyPoints);
        Click(s, 4);
        Click(s, 5);
        Assert.Equal(2, saved.Enter(reload: true).AscendancyPoints);
    }

    [Fact]
    public void A_shared_kill_flag_outside_the_floor_cannot_authorize_a_first_choice_with_campaign_trials_enabled()
    {
        var saved = new Character { Flags = [Cleared], Items = [] };
        var s = saved.Enter("MapGeode", reload: true, selector: true, screens: true, expeditions: true);
        s.Handle([0, 0x40, 0, 12], .1);
        s.Handle([0, 0x41, 0, 12], .2);
        Assert.Equal(0, s.AscendancyClass);
        Assert.Empty(saved.Nodes);
        Assert.DoesNotContain(Have, saved.Flags);
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Walking_away_and_back_expires_a_choice_without_losing_the_clear(bool fallback)
    {
        var saved = new Character { Flags = [Cleared, "Sanctum-KillFloorBossCompleted", Spent], Items = [] };
        var s = saved.Enter(reload: true, selector: true, screens: true, expeditions: true);
        byte[] choice = fallback ? Chat("/试炼 1") : [0, 0x40, 0, 12];
        Click(s, 1);
        s.Walk.Place(400, 400, 1.5);
        s.Tick(1.6);
        s.Walk.Place(204, 194, 1.7);
        s.Handle(choice, 1.8);
        Assert.Empty(saved.Nodes);
        Assert.DoesNotContain(Have, saved.Flags);
        Click(s, 2);
        s.Handle(Chat("/试炼 取消"), 2.5);
        s.Handle(choice, 2.6);
        Assert.Empty(saved.Nodes);
        Click(s, 3);
        s = saved.Enter(reload: true, selector: true, screens: true, expeditions: true);
        s.Handle(choice, .5);
        Assert.Empty(saved.Nodes);
        Click(s, 1);
        var confirmed = s.Handle(choice, 1.5);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Contains(Have, saved.Flags);
        Assert.Equal(0, s.AscendancyPoints);
        byte[] hint = InstanceShopPoe2.ChatLine("Class confirmed. Touch the altar again to collect two points.");
        Assert.Single(confirmed, packet => packet.SequenceEqual(hint));
        Assert.DoesNotContain(s.Handle(choice, 1.6), packet => packet.SequenceEqual(hint));
        var pending = s.Handle(Chat("/试炼"), 1.7);
        Assert.Contains(pending, packet => packet.SequenceEqual(InstanceShopPoe2.ChatLine("The class is confirmed. Click the ascendancy altar again to claim two points.")));
        Click(s, 2);
        Click(s, 3);
        Assert.Equal(2, saved.Enter(reload: true).AscendancyPoints);
        var claimed = s.Handle(Chat("/试炼"), 4);
        Assert.Contains(claimed, packet => packet.SequenceEqual(InstanceShopPoe2.ChatLine("The ascendancy points are claimed. /trial leave")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_orphan_class_flag_requires_a_live_altar_and_keeps_the_clear_and_ordinary_nodes(bool chat)
    {
        var saved = new Character
        {
            Flags = [Cleared, "Sanctum-KillFloorBossCompleted", Spent, Have], Items = [], Nodes = [456]
        };
        var s = saved.Enter(reload: true, expeditions: true);
        byte[] choice = chat ? Chat("/trial 1") : [0, 0x40, 0, 12];
        s.Handle(choice, .1);
        Assert.Equal(0, s.AscendancyClass);
        Click(s, 1);
        s.Handle(Chat("/trial cancel"), 1.5);
        s.Handle(choice, 1.6);
        Assert.Equal(0, s.AscendancyClass);
        Click(s, 2);
        s.Handle([0, 0x41, 0, 12], 2.5);
        Assert.Equal(0, s.AscendancyClass);
        s.Handle(choice, 2.6);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Contains(456, saved.Nodes);
        Assert.Equal(0, s.AscendancyPoints);
        var again = saved.Enter(reload: true, expeditions: true);
        Assert.Equal(1, again.AscendancyClass);
        Click(again, 1);
        Click(again, 2);
        Assert.Equal(2, again.AscendancyPoints);
        Assert.Contains(456, saved.Nodes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_class_flag_with_missing_or_contradictory_key_receipts_cannot_be_recovered(bool consumed, bool held)
    {
        var flags = new List<string> { Cleared, "Sanctum-KillFloorBossCompleted", Have };
        if (consumed) flags.Add(Spent);
        if (held) flags.Add(Held);
        var saved = new Character { Flags = [.. flags], Items = [] };
        var s = saved.Enter(reload: true, expeditions: true);
        Click(s, 1);
        s.Handle(Chat("/trial 1"), 1.5);
        s.Handle([0, 0x40, 0, 12], 1.6);
        Assert.Empty(saved.Nodes);
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Fact]
    public void Missing_expedition_does_not_fall_back_to_a_single_guardian()
    {
        var saved = new Character();
        var s = saved.Enter(expeditions: true, selector: true, screens: true);
        Assert.DoesNotContain(Running, saved.Flags);
        _ = s.DamageMonsterQuietly(0, 300, 1).ToList();
        Click(s, 2);
        s.Handle([0, 0x40, 0, 12], 3);
        Assert.Empty(saved.Nodes);
        Assert.DoesNotContain(Cleared, saved.Flags);
        Assert.Single(saved.Items);
    }

    [Fact]
    public void The_first_shrine_keeps_a_cancelled_clear_and_grants_points_only_on_the_next_click()
    {
        var saved = new Character();
        var s = saved.Enter();
        Assert.Contains("G2_2SaltGolemBossSeen", saved.Flags);
        Click(s, 0.1);
        s.Handle(Chat("/trial 1"), 0.6);
        Assert.Equal(0, s.AscendancyClass);
        Assert.Single(s.MainInventory);
        _ = s.DamageMonsterQuietly(0, 300, 1).ToList();
        Assert.Contains(Cleared, saved.Flags);
        Assert.DoesNotContain(Running, saved.Flags);
        Assert.Empty(saved.Items);
        Assert.Contains(Spent, saved.Flags);
        Assert.DoesNotContain(Held, saved.Flags);
        s.Handle(Chat("/trial 1"), 1.1);
        Assert.Empty(saved.Nodes);
        Click(s, 2);
        s.Handle(Chat("/trial cancel"), 3);
        s.Handle(Chat("/trial 1"), 3.1);
        Assert.Empty(saved.Nodes);

        s = saved.Enter(reload: true);
        Click(s, 0.1);
        s.Handle(Chat("/trial 9"), 0.7);
        Assert.Empty(saved.Nodes);
        s.Handle(Chat("/trial 1"), 1);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Contains(Have, saved.Flags);
        Assert.Equal(0, s.AscendancyPoints);
        Assert.DoesNotContain("AscendancyDevice1Used", saved.Flags);
        Click(s, 2);
        Assert.Equal(2, s.AscendancyPoints);
        Click(s, 3);
        var returned = saved.Enter(reload: true);
        Assert.Equal(2, returned.AscendancyPoints);
        Assert.Contains(Cleared, returned.QuestFlags);
        Assert.Contains("AscendancyDevice1Used", returned.QuestFlags);
        Assert.DoesNotContain("AscendancyPoints2", returned.QuestFlags);
    }

    [Fact]
    public void Death_invalidates_the_guardian_even_if_a_late_hit_lands()
    {
        var saved = new Character();
        var s = saved.Enter();
        s.Tick(0.1);
        _ = s.BossHitPlayer(0, _ => true, (10000, 10000), 0.4).ToArray();
        Assert.Equal(0, s.PlayerLife);
        s.Tick(0.5);
        Assert.DoesNotContain(Running, saved.Flags);
        _ = s.DamageMonsterQuietly(0, 300, 0.6).ToList();
        Assert.DoesNotContain(Cleared, saved.Flags);
        Assert.Single(saved.Items);
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Theory]
    [InlineData("MapGeode", true, true, true, true)]
    [InlineData("Sanctum_1", false, true, true, true)]
    [InlineData("Sanctum_1", true, false, true, true)]
    [InlineData("Sanctum_1", true, true, false, true)]
    [InlineData("Sanctum_1", true, true, true, false)]
    public void Neither_a_shared_boss_nor_a_missing_attempt_can_give_credit(string area, bool enabled, bool placed, bool key, bool started)
    {
        var saved = new Character();
        if (!key) saved.Items = [];
        if (!started) saved.Flags = [Held];
        var s = saved.Enter(area, enabled, placed);
        _ = s.DamageMonsterQuietly(0, 300, 1).ToList();
        Assert.DoesNotContain(Cleared, saved.Flags);
        Assert.DoesNotContain(Spent, saved.Flags);
        Assert.Equal(key ? 1 : 0, s.MainInventory.Count);
        Assert.Equal(0, s.AscendancyPoints);
    }
}
