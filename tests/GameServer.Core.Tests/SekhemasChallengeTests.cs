using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class SekhemasChallengeTests
{
    const string Running = "QuestSanctumInProgress", Clear = Poe2PassiveTree.FirstTrialFlag;
    const string Barya = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    const string Relic = "Metadata/Items/Relics/SanctumRelic1x2";
    const string Held = "SanctumIntroNewHaveQuestTexts", Spent = "SanctumDeleteQuestKey";
    const string Points = "AscendancyPoints1", Timer = "Sanctum-TimerArena", Explore = "Sanctum-Explore";
    static readonly Poe2Quests Quests = new(
        [Running, Clear, "HaveAscendancy", Held, Spent, Points, "AscendancyDevice1Used", "Sanctum-KillFloorBossCompleted",
         "Sanctum-KillFloorBossEntered", "SanctumFirstAreaEntered", "G2_2SaltGolemBossSeen", "SanctumInProgress",
         Timer + "Entered", Timer + "Completed", Explore + "Entered", Explore + "Completed"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Barya] = new(Held, Spent, "grant_quest_flag_trigger_npc_audio") });
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Barya] = new(Barya, 1, "Barya", 18300, 1, 1, 1, 1, ["Base", "Quest"]),
        [Relic] = new(Relic, 2, "Urn Relic", 18301, 1, 2, 1, 1, ["Base", "LocalStats", "Mods"], ClassName: "Relic")
    };
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1), new(3, "B", "B", 6, 1)],
        new Dictionary<string, int> { [Points] = 2 });

    static Session Enter(int x = 240, uint shield = 0, int relics = 0, bool challenges = true,
        string area = "Sanctum_1", IReadOnlyList<SavedItem>? bag = null, bool expedition = false, bool oldClear = false)
    {
        var inv = InstanceInventoriesPoe2.InventoryId(0);
        List<SavedItem> items = [new(inv, 0, 0, 18300, 1)];
        for (byte i = 1; i <= relics; i++) items.Add(new(inv, i, 0, 18301, 1));
        var boss = new Poe2Monster(Session.SekhemasBoss, 1, 22, new MonsterObjectPoe2(x, 200, 60, MonsterObjectPoe2.BaseComponents))
            { Placement = Session.SekhemasBossSlot };
        var monsters = new List<Poe2Monster> { boss };
        var rooms = new List<Poe2TrialRoom>();
        if (expedition)
            foreach (string kind in new[] { "endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual" })
            {
                int y = 200 + 200 * rooms.Count;
                var r = new Poe2TrialRoom(kind, (200, y), (220, y), [(220, y), (240, y)], [(230, y), (250, y), (270, y), (290, y)]);
                foreach (var (cell, j) in r.Guards.Select((cell, j) => (cell, j)))
                    monsters.Add(new Poe2Monster("Guard", 1, 22, new MonsterObjectPoe2(cell.X, cell.Y, 60, MonsterObjectPoe2.BaseComponents))
                        { Dormant = true, Placement = Poe2TrialRoom.Slot(rooms.Count, j) });
                rooms.Add(r);
            }
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 200, EnergyShield: shield, Mana: 100, ClassRow: 1),
            area: new Poe2Areas.Area(area, 110, 22, [], Act: 2), monsters: monsters, quests: Quests, itemTypes: Types,
            items: bag ?? items, questFlags: [Held, Running, "SanctumFirstAreaEntered", "SanctumInProgress", .. oldClear ? new[] { Clear } : Array.Empty<string>()], trialMode: TrialModePoe2.Encounter)
            { LaterActsTravel = true, TrialChallengesOn = challenges, SekhemasRewardLanding = (204, 194),
                TrialExpeditionsOn = expedition, TrialRooms = rooms, TrialBossEntry = (200, 100) };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    static void Chat(Session s, string action, double now) => s.Handle(
        new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/sekhemas " + action).U8(0).ToArray(), now);
    static void Hit(Session s, int damage, double now) =>
        _ = s.BossHitPlayer(0, _ => true, (damage, damage), now).ToList();
    [Fact]
    public void Old_single_flag_requires_the_real_first_floor_before_repairing_completion()
    {
        var s = Enter(oldClear: true);
        Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas));
        Assert.DoesNotContain("Sanctum-KillFloorBossCompleted", s.QuestFlags);
        Chat(s, "1", 0.1);
        s.Tick(13);
        Strike(s, 14);
        Assert.Contains("Sanctum-KillFloorBossCompleted", s.QuestFlags);
        Assert.Contains(Spent, s.QuestFlags);
        Assert.DoesNotContain(Points, s.QuestFlags);
        Assert.Empty(s.MainInventory);
    }

    static void Strike(Session s, double now) => _ = s.DamageMonsterQuietly(0, 300, now).ToList();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_timed_out_or_abandoned_room_retires_survivors_without_spending_or_granting_credit(bool timeout)
    {
        var s = Enter(x: 600, expedition: true);
        Assert.True(s.IsDormant(1));
        Strike(s, 0.5);
        Assert.True(s.MonsterAlive(0));
        Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas));
        s.Walk.SetCell(240, 200, 1);
        s.Tick(1);
        Assert.True(s.MonsterAlive(1));
        Assert.True(s.IsDormant(4));
        s.Tick(9.5);
        Assert.True(s.MonsterAlive(4));
        s.Tick(31.1);
        Assert.Equal((200, 400), s.Walk.Cell(31.1));
        Assert.True(s.IsDormant(4));
        Assert.True(s.MonsterAlive(5));
        s.Walk.SetCell(220, 400, 32);
        s.Tick(32);
        s.Tick(67);
        Assert.Contains(Running, s.QuestFlags);
        if (timeout) s.Tick(82);
        else Chat(s, "abandon", 68);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.True(s.IsDormant(5));
        Strike(s, 83);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
        Assert.Single(s.MainInventory);
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Fact]
    public void Choice_protects_both_sides_and_only_an_actual_guardian_kill_after_the_objective_consumes_the_key()
    {
        var s = Enter();
        Hit(s, 70, 0.1);
        Strike(s, 0.2);
        Assert.Equal(200, s.PlayerLife);
        Assert.Equal(200, s.SekhemasHonour);
        Assert.True(s.MonsterAlive(0));
        Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas));
        Chat(s, "1", 0.3);
        Chat(s, "2", 0.4);
        Assert.Contains(Timer + "Entered", s.QuestFlags);
        Assert.DoesNotContain(Explore + "Entered", s.QuestFlags);
        Hit(s, 20, 1);
        Assert.Equal(175, s.SekhemasHonour);
        s.Tick(12);
        Strike(s, 12.1);
        Assert.True(s.MonsterAlive(0));
        s.Tick(12.4);
        Assert.Contains(Timer + "Completed", s.QuestFlags);
        Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas));
        Chat(s, "ward", 12.5);
        Hit(s, 25, 12.6);
        Assert.Equal(175, s.SekhemasHonour);
        Chat(s, "spring", 12.7);
        Hit(s, 10, 12.8);
        Assert.Equal(165, s.SekhemasHonour);
        Assert.Equal(145, s.PlayerLife);
        Strike(s, 13);
        Assert.Contains(Clear, s.QuestFlags);
        Assert.Contains(Spent, s.QuestFlags);
        Assert.DoesNotContain(Timer + "Completed", s.QuestFlags);
        Assert.DoesNotContain(Points, s.QuestFlags);
        Assert.Empty(s.MainInventory);
    }

    [Fact]
    public void Fractional_surcharge_accumulates_and_failure_while_alive_allows_a_fresh_attempt()
    {
        var s = Enter();
        Chat(s, "1", 0.1);
        for (int i = 1; i <= 4; i++) Hit(s, 1, i);
        Assert.Equal(195, s.SekhemasHonour);
        Hit(s, 156, 5);
        Assert.Equal(40, s.PlayerLife);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.DoesNotContain(Timer + "Entered", s.QuestFlags);
        Assert.Contains(Held, s.QuestFlags);
        var key = Assert.Single(s.MainInventory);
        s.Tick(15);
        Strike(s, 16);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        var retry = Enter(bag: [new(InstanceInventoriesPoe2.InventoryId(0), key.X, key.Y, key.Item.TypeHash, key.Item.StackSize)]);
        Assert.Equal(200, retry.SekhemasHonour);
        retry.Tick(10);
        Assert.Contains(Timer + "Entered", retry.QuestFlags);
        retry.Tick(22);
        Strike(retry, 22.1);
        Assert.Contains(Clear, retry.QuestFlags);
    }

    [Fact]
    public void Reach_drains_once_per_elapsed_second_and_spring_heals_only_once()
    {
        var s = Enter();
        Chat(s, "2", 0.1);
        Hit(s, 100, 0.2);
        for (int i = 1; i <= 49; i++) s.Tick(0.2 + 0.1 * i);
        Assert.DoesNotContain(Explore + "Completed", s.QuestFlags);
        s.Walk.SetCell(224, 200, 5.15);
        s.Tick(5.2);
        Assert.Contains(Explore + "Completed", s.QuestFlags);
        Assert.Equal(90, s.SekhemasHonour);
        Chat(s, "spring", 5.3);
        Chat(s, "spring", 5.4);
        Assert.Equal(150, s.SekhemasHonour);
        s.Tick(30);
        Assert.Equal(150, s.SekhemasHonour);
        Strike(s, 31);
        Assert.Contains(Clear, s.QuestFlags);
    }

    [Theory]
    [InlineData("1", 400)]
    [InlineData("2", 240)]
    [InlineData("abandon", 240)]
    public void Leaving_the_arena_timing_out_or_abandoning_resets_without_spending_the_key(string action, int x)
    {
        var s = Enter(x);
        Chat(s, action, 0.1);
        s.Tick(26);
        Strike(s, 27);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.DoesNotContain(Spent, s.QuestFlags);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        Assert.Single(s.MainInventory);
    }

    [Theory]
    [InlineData(0, 300)]
    [InlineData(1, 330)]
    [InlineData(2, 330)]
    public void Shield_hits_still_cost_honour_and_carried_relics_do_not_stack_or_disappear(int relics, int maximum)
    {
        var s = Enter(shield: 100, relics: relics);
        Assert.Equal(maximum, s.SekhemasHonour);
        Chat(s, "1", 0.1);
        Hit(s, 20, 0.2);
        Assert.Equal(maximum - 25, s.SekhemasHonour);
        Assert.Equal(80, s.PlayerEnergyShield);
        Assert.Equal(200, s.PlayerLife);
        s.Tick(13);
        Strike(s, 14);
        Assert.Contains(Clear, s.QuestFlags);
        Assert.Equal(relics, s.MainInventory.Count);
    }

    [Fact]
    public void Hostile_ground_drains_honour_without_consuming_the_next_hit_ward()
    {
        var s = Enter();
        Chat(s, "1", 0.1);
        s.Tick(13);
        Chat(s, "ward", 13.1);
        s.GroundEffectsEnabled = true;
        s.LayGround(new GroundSpecPoe2("CausticCloud", 0, (200, 200), 10, 2, Hostile: true,
            Dot: [(Poe2DamageType.Chaos, 8)]), 13.2);
        for (int i = 1; i <= 20; i++) s.Tick(13.2 + 0.05 * i);
        int remaining = s.PlayerLife;
        Assert.InRange(remaining, 191, 193);
        Assert.Equal(remaining, s.SekhemasHonour);
        Hit(s, 15, 14.3);
        Assert.Equal(remaining, s.SekhemasHonour);
        Assert.Equal(remaining - 15, s.PlayerLife);
    }

    [Fact]
    public void Fatal_damage_with_ward_active_ends_the_run_before_the_guardian_can_grant_credit()
    {
        var s = Enter();
        Chat(s, "1", 0.1);
        s.Tick(13);
        Chat(s, "ward", 13.1);
        Hit(s, 200, 13.2);
        Strike(s, 13.2);
        Assert.Equal(0, s.PlayerLife);
        Assert.Equal(0, s.SekhemasHonour);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        Assert.DoesNotContain(Spent, s.QuestFlags);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Single(s.MainInventory);
    }

    [Fact]
    public void Depleting_honour_from_timed_drain_at_the_target_still_fails()
    {
        var s = Enter();
        Chat(s, "2", 0.1);
        Hit(s, 180, 0.2);
        s.Tick(9.2);
        Assert.Equal(2, s.SekhemasHonour);
        s.Walk.SetCell(240, 200, 10.1);
        s.Tick(10.2);
        Strike(s, 10.3);
        Assert.Equal(20, s.PlayerLife);
        Assert.DoesNotContain(Explore + "Completed", s.QuestFlags);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.Single(s.MainInventory);
    }

    [Theory]
    [InlineData("Sanctum_1", false)]
    [InlineData("Sanctum_2", true)]
    public void Disabling_challenges_or_using_a_different_floor_preserves_normal_combat(string area, bool enabled)
    {
        var s = Enter(challenges: enabled, area: area);
        Assert.Equal(0, s.SekhemasHonour);
        Hit(s, 20, 0.1);
        Assert.Equal(180, s.PlayerLife);
        Strike(s, 1);
        Assert.False(s.MonsterAlive(0));
        Assert.Equal(!enabled, s.QuestFlags.Contains(Clear));
    }
}
