using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;
using Higher = GameServer.Core.World.Poe2HigherTrials;

namespace GameServer.Core.Tests;

[CollectionDefinition(nameof(TrialCheckpointTests), DisableParallelization = true)]
public sealed class TrialCheckpointFixtures;

[Collection(nameof(TrialCheckpointTests))]
public sealed partial class TrialCheckpointTests : IDisposable
{
    private const string Six = "local:sekhemas:ticket:6", Eight = "local:sekhemas:ticket:8";
    private const string Barya = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    private const string Relic = "Metadata/Items/Relics/SanctumRelic1x2";
    private const string Held = "SanctumIntroNewHaveQuestTexts", Spent = "SanctumDeleteQuestKey";
    private const string Running = "QuestSanctumInProgress", HigherStarted = "Sanctum-KillBossEntered";
    private static readonly Poe2Areas.Area Temple = new("G2_13", 6100, 22, [], Act: 2);
    private static readonly Poe2Areas.Area First = new("Sanctum_1", 6101, 22, [], Act: 2);
    private static readonly Poe2Areas.Area Twins = new(Higher.Twins, 6102, 45, [], Act: 2);
    private static readonly Poe2Areas.Area Ashar = new(Higher.Ashar, 6103, 60, [], Act: 2);
    private static readonly Poe2Areas.Area Zarokh = new(Higher.Zarokh, 6104, 75, [], Act: 2);
    private static readonly string[] Campaign = ["HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2",
        "AscendancyDevice1Used", "AscendancyDevice2Used"];
    private static readonly Poe2Quests Quests = new(
        [.. Campaign, HigherStarted, "Sanctum-KillBossCompleted", "AscendancyPoints3", "AscendancyPoints4",
         "AscendancyDevice3Used", "AscendancyDevice4Used", Running, Held, Spent, Poe2PassiveTree.FirstTrialFlag,
         "Sanctum-KillFloorBossCompleted", "Sanctum-KillFloorBossEntered", "SanctumFirstAreaEntered",
         "G2_2SaltGolemBossSeen", "SanctumInProgress", "Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted",
         "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Barya] = new(Held, Spent, "grant_quest_flag_trigger_npc_audio") });
    private static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Barya] = new(Barya, 1, "Barya", 18300, 1, 1, 1, 1, ["Base", "Quest"]),
        [Relic] = new(Relic, 2, "Urn Relic", 18301, 1, 2, 1, 1, ["Base", "LocalStats", "Mods"], ClassName: "Relic"),
        [Poe2Currency.OrbOfTransmutation] = new(Poe2Currency.OrbOfTransmutation, 3, "Orb", 18302, 1, 1, 1, 1,
            ["Base", "Stack"], MaxStack: 20)
    };
    private static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1)],
        Enumerable.Range(1, 4).ToDictionary(i => $"AscendancyPoints{i}", i => 2));
    private readonly Poe2Areas.Area[] _prior = [.. Poe2Areas.LaterActs];
    private readonly SekhemasCheckpointPoe2 _store = new();
    private ulong _generation;
    private string[] _flags = [Held, Running, "SanctumFirstAreaEntered", "SanctumInProgress"];
    private IReadOnlyList<SavedItem> _items = [new(InstanceInventoriesPoe2.InventoryId(0), 0, 0, 18300, 1)];

    public TrialCheckpointTests() => Poe2Areas.ServeLaterActs([Temple, First, Twins, Ashar, Zarokh]);
    public void Dispose()
    {
        Poe2Areas.ServeLaterActs(_prior);
        Poe2Uniques.Current = _originalUniques;
    }

    private Session Load(Poe2Areas.Area area, uint? seed = 0, SekhemasCheckpointPoe2? store = null,
        SekhemasCheckpointPoe2.Lease? durable = null)
    {
        if (area == Zarokh && Session.IsEliteTrial(_flags)) area = area with { Level = 80 };
        var monsters = new List<Poe2Monster>();
        var rooms = new List<Poe2TrialRoom>();
        if (area != Temple && !(area == First && _flags.Contains(Spent)))
        {
            string[] guardians = area == First ? [Session.SekhemasBoss] : [.. Higher.Guardians(area.Id)];
            foreach (string id in guardians)
                monsters.Add(new Poe2Monster(id, 1, 22, new MonsterObjectPoe2(240 + monsters.Count, 100, 60, MonsterObjectPoe2.BaseComponents))
                    { Placement = area == First ? Session.SekhemasBossSlot : Higher.Slot(id) });
            foreach (string kind in new[] { "endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual" })
            {
                int y = 200 + 200 * rooms.Count;
                var room = new Poe2TrialRoom(kind, (200, y), (220, y), [(220, y), (240, y)], [(230, y), (250, y)])
                    { RouteSeed = seed, Traps = [(270, y)] };
                foreach (var (p, j) in room.Guards.Select((cell, j) => (cell, j)))
                    monsters.Add(new Poe2Monster("Guard", 1, 22, new MonsterObjectPoe2(p.X, p.Y, 60, MonsterObjectPoe2.BaseComponents))
                        { Dormant = true, Placement = Poe2TrialRoom.Slot(rooms.Count, j) });
                rooms.Add(room);
            }
        }
        var next = area == Twins ? Ashar : Temple;
        var connection = ++_generation;
        var session = new Session(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 100, ClassRow: 1),
            area: area, monsters: monsters, quests: Quests, itemTypes: _types, items: _items,
            questFlags: _flags, onQuestFlags: flags => { if (connection == _generation) _flags = [.. flags]; },
            onItems: items => { if (connection == _generation) _items = [.. items]; },
            passives: _flags.Contains("HaveAscendancy") ? [Poe2Passives.EncodeAscendancy(1)] : [],
            exits: [new(320, 200, next.Hash)], random: new Random(42), trialMode: TrialModePoe2.Encounter)
            { LaterActsTravel = true, TrialChallengesOn = true, SekhemasRewardLanding = (316, 200),
                TrialExpeditionsOn = true, TrialBranchingOn = seed.HasValue, TrialRooms = rooms, TrialBossEntry = (200, 100),
                TrialCheckpoint = durable ?? (store ?? _store).Open(connection) };
        session.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return session;
    }

    private static string[] Say(Session session, string command, double now) =>
        [.. session.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(command).U8(0).ToArray(), now)
            .Where(m => m[0] == 0 && m[1] == InstanceShopPoe2.ChatLineId).Select(m => Encoding.ASCII.GetString(m))];

    private static void Trap(Session s, double now)
    {
        var cell = s.TrialRooms[s.CurrentTrialRoomIndex].Traps.Single();
        s.Walk.SetCell(cell.X, cell.Y, now);
        s.Tick(now);
        s.Tick(now + 1.1);
    }

    private Session Resume(Poe2Areas.Area target, uint? seed = 7)
    {
        var lobby = Load(Temple);
        Say(lobby, "/trial resume", 1);
        Assert.Equal(target.Hash, lobby.LeavingTo);
        return Load(target, seed);
    }

    private static double ToBoss(Session session, int count = 1)
    {
        double now = 0;
        while (session.CurrentTrialRoomIndex >= 0)
        {
            if (!session.TrialRoomResting) now = TrialPathTests.FinishRoom(session, now, count);
            if (session.TrialRoomResting) Say(session, "/trial left", now += .1);
            Assert.True(now < 300);
        }
        Assert.Equal(7, session.TrialRoomsCleared);
        return now;
    }

    private static void Kill(Session s, int monster, double now)
    {
        _ = s.DamageMonsterQuietly(monster, 1000, now).ToList();
        s.Tick(now + .01);
    }

    private static void Exit(Session s, double now)
    {
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}000000D2000000C8"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now + .05);
        s.Tick(now + .4);
    }

    [Fact]
    public void Partial_room_restarts_at_entry_with_honour_loss_and_effects_including_same_floor_water_bonus()
    {
        var s = Load(First);
        Assert.True(s.GrantSekhemasEffect(55));
        Assert.True(s.GrantSekhemasEffect(3));
        Trap(s, .1);
        s.Walk.SetCell(240, 200, 2);
        s.Tick(2);
        Assert.True(s.MonsterAlive(1));
        int honour = s.SekhemasHonour;
        Assert.InRange(honour, 1, 999);
        var resumed = Resume(First);
        Assert.Equal(honour, resumed.SekhemasHonour);
        Assert.True(resumed.HasSekhemasEffect(55));
        Assert.True(resumed.HasSekhemasEffect(3));
        Assert.True(resumed.IsDormant(1));
        resumed.Tick(33);
        Assert.False(resumed.TrialRoomResting);
        TrialPathTests.FinishRoom(resumed, 34);
        Assert.Equal(400, resumed.SekhemasWater);
        Assert.True(resumed.TrialRoomResting);
        Assert.Equal(1, resumed.TrialRoomsCleared);
        Assert.Equal(0, resumed.CurrentTrialRoomIndex);
    }

    [Fact]
    public void Resting_choice_keeps_original_seed_and_does_not_repeat_water_or_allow_a_stale_session_to_replace_it()
    {
        var s = Load(First, 123);
        var now = TrialPathTests.FinishRoom(s, 0);
        var preview = Say(s, "/trial route", now);
        var choices = s.TrialPathOptions.ToArray();
        var resumed = Resume(First, 456);
        Assert.True(resumed.TrialRoomResting);
        Assert.Equal(preview, Say(resumed, "/trial route", .1));
        Assert.Equal(choices, resumed.TrialPathOptions);
        Assert.Equal(200, resumed.SekhemasWater);
        Say(s, "/trial leave", now + .5);
        var again = Load(First, 12);
        Assert.True(again.TrialRoomResting);
        Say(again, "/trial right", 1);
        Assert.Equal(choices[1], again.CurrentTrialRoomIndex);
        var inRoom = Resume(First, 77);
        Assert.False(inRoom.TrialRoomResting);
        Assert.Equal(choices[1], inRoom.CurrentTrialRoomIndex);
        Assert.Equal(1, inRoom.TrialRoomsCleared);
        Assert.Equal(200, inRoom.SekhemasWater);
        Assert.DoesNotContain("AscendancyPoints1", inRoom.QuestFlags);
    }

    [Fact]
    public void Chinese_path_and_market_aliases_keep_the_sold_slot_and_balance_after_reconnecting()
    {
        var s = Load(First, 123);
        double now = 0;
        for (int left = 7; left > 0; left--)
        {
            now = TrialPathTests.FinishRoom(s, now);
            if (s.CurrentTrialRoomIndex == 3) break;
            Say(s, "/试炼 左", now += .1);
        }
        Assert.True(s.TrialRoomResting);
        Assert.Equal(3, s.CurrentTrialRoomIndex);
        Assert.NotEmpty(Say(s, "/试炼", now + .1));
        Assert.Contains(Say(s, "/试炼 商店", now + .2), msg => msg.Contains("Balbala"));
        Assert.True(s.GrantSekhemasEffect(83));
        Assert.Contains(Say(s, "/试炼 购买 1", now + .3), msg => msg.Contains("Purchased"));
        Assert.Equal(2, _items.Count);
        var stock = Say(s, "/trial shop", now + .4);
        var restored = Resume(First, 777);
        Assert.Equal(stock, Say(restored, "/trial shop", 1));
        Assert.Contains(Say(restored, "/trial buy 1", 2), msg => msg.Contains("Sold."));
        Assert.Equal(2, _items.Count);
        Assert.Equal(s.SekhemasWater, restored.SekhemasWater);
    }

    [Fact]
    public void Fixed_route_resumes_in_the_unfinished_room_without_a_second_fountain()
    {
        var initial = Load(First, null);
        TrialPathTests.FinishRoom(initial, 0);
        initial.Walk.SetCell(220, 400, 32);
        initial.Tick(32);
        var resumed = Resume(First, null);
        Assert.Equal(1, resumed.CurrentTrialRoomIndex);
        Assert.Equal(200, resumed.SekhemasWater);
        resumed.Walk.SetCell(240, 400, 1);
        resumed.Tick(1);
        Assert.Equal(1, resumed.CurrentTrialRoomIndex);
        TrialPathTests.FinishRoom(resumed, 2);
        Assert.Equal(2, resumed.CurrentTrialRoomIndex);
        Assert.Equal(1, resumed.SekhemasKeys[0]);
    }

    [Theory]
    [InlineData("abandon")]
    [InlineData("leave")]
    [InlineData("fatal")]
    [InlineData("missing")]
    public void Abandonment_failure_or_missing_key_cannot_resume_a_partial_trial(string mode)
    {
        var s = Load(First);
        if (mode == "leave") Say(s, "/trial leave", 1);
        else if (mode == "fatal")
        {
            Assert.True(s.GrantSekhemasEffect(42));
            Trap(s, .1);
        }
        else if (mode == "missing") _items = [];
        var lobby = Load(Temple);
        if (mode == "abandon") Say(lobby, "/trial abandon", 1);
        Say(lobby, "/trial resume", 2);
        Assert.Null(lobby.LeavingTo);
        Assert.DoesNotContain(Spent, _flags);
        Assert.DoesNotContain("AscendancyPoints1", _flags);
        Assert.DoesNotContain(Running, _flags);
        Assert.Null(lobby.TrialCheckpoint!.Read());
    }

    [Fact]
    public void Restored_boss_must_be_defeated_and_a_first_floor_reward_cache_stays_spent()
    {
        ToBoss(Load(First, null));
        var s = Resume(First, null);
        Assert.Equal((200, 100), s.Walk.Cell(0));
        Kill(s, 0, .1);
        Assert.True(s.MonsterAlive(0));
        s.Tick(11);
        s.Tick(24);
        Kill(s, 0, 25);
        Assert.Contains(Spent, _flags);
        Assert.Contains(Poe2PassiveTree.FirstTrialFlag, _flags);
        Assert.DoesNotContain("AscendancyPoints1", _flags);
        Assert.True(s.SekhemasKeys[0] >= 1);
        Say(s, "/sekhemas chest bronze 1", 26);
        Assert.Contains("local:sekhemas:Sanctum_1:7:cache:0", _flags);
        int bronze = s.SekhemasKeys[0];
        var restored = Resume(First, null);
        var response = Say(restored, "/sekhemas chest bronze 1", .1);
        Assert.Contains(response, msg => msg.Contains("unavailable"));
        Assert.Equal(bronze, restored.SekhemasKeys[0]);
        Assert.DoesNotContain("AscendancyPoints1", _flags);
    }

    [Fact]
    public void Cleared_twins_and_portal_in_flight_require_a_real_run_and_keep_keys_until_Ashar_claim()
    {
        _flags = [.. Campaign, HigherStarted, Six];
        var s = Load(Twins, null);
        Assert.True(s.GrantSekhemasEffect(55));
        var now = ToBoss(s, 2);
        Kill(s, 0, now + .1);
        int water = s.SekhemasWater;
        var retry = Resume(Twins, null);
        Assert.True(retry.MonsterAlive(0));
        Assert.True(retry.MonsterAlive(1));
        Kill(retry, 0, 1);
        Assert.Equal(water, retry.SekhemasWater);
        Kill(retry, 1, 2);
        Assert.Contains(Six, _flags);
        Assert.DoesNotContain("AscendancyPoints3", _flags);
        var keys = retry.SekhemasKeys.ToArray();
        var won = Resume(Twins, null);
        Assert.False(won.MonsterAlive(0));
        Assert.False(won.MonsterAlive(1));
        Assert.Equal((316, 200), won.Walk.Cell(0));
        Assert.Equal(keys, won.SekhemasKeys);
        Exit(won, 1);
        Assert.Equal(Ashar.Hash, won.LeavingTo);
        Assert.Contains("Sanctum-KillBossCompleted", _flags);
        var ashar = Resume(Ashar, null);
        Assert.False(ashar.HasSekhemasEffect(55));
        Assert.Equal(keys, ashar.SekhemasKeys);
        Assert.Equal(retry.SekhemasWater, ashar.SekhemasWater);
        var mid = Resume(Ashar, null);
        var elapsed = ToBoss(mid);
        Kill(mid, 0, elapsed + 1);
        Assert.Contains(Six, _flags);
        Exit(mid, elapsed + 2);
        Assert.Equal(Temple.Hash, mid.LeavingTo);
        Assert.Contains("AscendancyPoints3", _flags);
        Assert.DoesNotContain(Six, _flags);
        Assert.Null(mid.TrialCheckpoint!.Read());
    }

    [Fact]
    public void The_fourth_floor_does_not_award_points_for_a_forged_or_interrupted_run()
    {
        _flags = [.. Campaign, HigherStarted, Eight, "AscendancyDevice3Used", "AscendancyPoints3"];
        var s = Load(Zarokh);
        TrialPathTests.FinishRoom(s, 0);
        var resumed = Resume(Zarokh);
        Assert.True(resumed.TrialRoomResting);
        Say(resumed, "/trial leave", 1);
        Assert.DoesNotContain("AscendancyPoints4", _flags);
        Assert.Contains(Eight, _flags);
        _flags = [.. _flags, HigherStarted, "local:sekhemas:room:won"];
        var noProof = Load(Temple, store: new SekhemasCheckpointPoe2());
        Say(noProof, "/trial resume", 1);
        Assert.Null(noProof.LeavingTo);
        Assert.Contains(Eight, _flags);
        Assert.DoesNotContain("AscendancyPoints4", _flags);
    }
}
