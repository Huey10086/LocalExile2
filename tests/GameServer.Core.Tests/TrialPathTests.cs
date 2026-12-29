using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class TrialPathTests
{
    private const string Running = "QuestSanctumInProgress", Clear = Poe2PassiveTree.FirstTrialFlag;
    private const string Barya = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    private const string Relic = "Metadata/Items/Relics/SanctumRelic";
    private const string Held = "SanctumIntroNewHaveQuestTexts", Spent = "SanctumDeleteQuestKey";
    private const string Points = "AscendancyPoints1", Timer = "Sanctum-TimerArena", Explore = "Sanctum-Explore";
    private static readonly Poe2Quests Quests = new(
        [Running, Clear, "HaveAscendancy", Held, Spent, Points, "AscendancyDevice1Used", "Sanctum-KillFloorBossCompleted",
         "Sanctum-KillFloorBossEntered", "SanctumFirstAreaEntered", "G2_2SaltGolemBossSeen", "SanctumInProgress",
         Timer + "Entered", Timer + "Completed", Explore + "Entered", Explore + "Completed"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Barya] = new(Held, Spent, "grant_quest_flag_trigger_npc_audio") });
    private static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Barya] = new(Barya, 1, "Barya", 18300, 1, 1, 1, 1, ["Base", "Quest"]),
        [Relic + "2x1"] = new(Relic + "2x1", 2, "Relic", 18301, 2, 1, 1, 1, ["Base", "LocalStats", "Mods"], ClassName: "Relic"),
        [Relic + "3x1"] = new(Relic + "3x1", 2, "Relic", 18302, 3, 1, 1, 1, ["Base", "LocalStats", "Mods"], ClassName: "Relic")
    };
    private static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1), new(3, "B", "B", 6, 1)],
        new Dictionary<string, int> { [Points] = 2 });

    private static Session Enter(uint? seed = 0, bool relics = false, (int X, int Y)? shut = null, List<string>? log = null)
    {
        var inv = InstanceInventoriesPoe2.InventoryId(0);
        List<SavedItem> items = [new(inv, 0, 0, 18300, 1)];
        if (relics)
        {
            items.Add(new(inv, 1, 0, 18301, 1, 80, (byte)ItemRarity.Magic, Mods: [new SavedMod(45865, [-8])]));
            items.Add(new(inv, 3, 0, 18302, 1, 80, (byte)ItemRarity.Magic, Mods: [new SavedMod(39256, [1])]));
        }
        var boss = new Poe2Monster(Session.SekhemasBoss, 1, 22, new MonsterObjectPoe2(240, 100, 60, MonsterObjectPoe2.BaseComponents))
            { Placement = Session.SekhemasBossSlot };
        var monsters = new List<Poe2Monster> { boss };
        var rooms = new List<Poe2TrialRoom>();
        foreach (string kind in new[] { "endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual" })
        {
            int y = 200 + 200 * rooms.Count;
            var r = new Poe2TrialRoom(kind, (200, y), (220, y), [(220, y), (240, y)], [(230, y), (250, y), (270, y), (290, y)])
                { RouteSeed = seed, Traps = [(270, y)] };
            foreach (var (cell, j) in r.Guards.Select((cell, j) => (cell, j)))
                monsters.Add(new Poe2Monster("Guard", 1, 22, new MonsterObjectPoe2(cell.X, cell.Y, 60, MonsterObjectPoe2.BaseComponents))
                    { Dormant = true, Placement = Poe2TrialRoom.Slot(rooms.Count, j) });
            rooms.Add(r);
        }
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 100, ClassRow: 1),
            area: new Poe2Areas.Area("Sanctum_1", 110, 22, [], Act: 2), monsters: monsters, quests: Quests, itemTypes: Types,
            items: items, questFlags: [Held, Running, "SanctumFirstAreaEntered", "SanctumInProgress"], random: new Random(42), trialMode: TrialModePoe2.Encounter,
            walkable: shut is null ? null : (x, y) => (x, y) != shut)
            { LaterActsTravel = true, TrialChallengesOn = true, SekhemasRewardLanding = (204, 194),
                TrialExpeditionsOn = true, TrialRooms = rooms, TrialBossEntry = (200, 100), TrialLog = log is null ? null : log.Add };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    private static string[] Chat(Session s, string action, double now) =>
        [.. s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial " + action).U8(0).ToArray(), now)
            .Where(m => m[0] == 0 && m[1] == InstanceShopPoe2.ChatLineId).Select(m => Encoding.ASCII.GetString(m))];

    internal static double FinishRoom(Session s, double now, int bosses = 1)
    {
        int index = s.CurrentTrialRoomIndex;
        var r = s.TrialRooms[index];
        void Stand((int X, int Y) p)
        {
            s.Walk.SetCell(p.X, p.Y, now += .1);
            s.Tick(now);
        }
        if (r.Kind == "endure")
        {
            Stand(r.Objectives[1]);
            s.Tick(now += 31);
        }
        else if (r.Kind is "ritual" or "lair")
        {
            if (r.Kind == "lair") Stand(r.Centre);
            int first = bosses + s.TrialRooms.Take(index).Sum(a => a.Guards.Count);
            for (int j = 0; j < r.Guards.Count; j++)
                _ = s.DamageMonsterQuietly(first + j, 1000, now += .1).ToList();
            s.Tick(now += .1);
        }
        else foreach (var p in r.Objectives) Stand(p);
        return now;
    }

    // The first floor ended without a word when the ground of a goal was closed.
    [Theory]
    [InlineData(220, 400, "Sanctum_1 REFUSED, the run ends: room 2 (reach), closed ground at (220, 400); entry (200, 400)")]
    [InlineData(200, 100, "Sanctum_1 REFUSED, the run ends: the guardian's room, its entry (200, 100) is closed ground")]
    public void A_floor_that_cannot_be_played_says_which_place_is_closed(int x, int y, string said)
    {
        var log = new List<string>();
        Assert.Equal(-1, Enter(shut: (x, y), log: log).CurrentTrialRoomIndex);
        Assert.Equal(said, Assert.Single(log));
        log.Clear();
        Assert.Equal(0, Enter(shut: (210, 777), log: log).CurrentTrialRoomIndex);
        Assert.Empty(log);
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(11u, true)]
    [InlineData(4294967295u, true)]
    public void Both_paths_use_each_room_once_and_keep_the_boss_locked_until_all_seven_are_complete(uint seed, bool right)
    {
        var s = Enter(seed);
        HashSet<int> seen = [];
        double now = 0;
        for (int i = 0; i < 7; i++)
        {
            int room = s.CurrentTrialRoomIndex;
            Assert.True(seen.Add(room));
            Assert.Equal(s.TrialRooms[room].Entry, s.Walk.Cell(now));
            _ = s.DamageMonsterQuietly(0, 1000, now += .1).ToList();
            Assert.True(s.MonsterAlive(0));
            Chat(s, "left", now += .1);
            Assert.Equal(room, s.CurrentTrialRoomIndex);
            now = FinishRoom(s, now);
            Assert.True(s.TrialRoomResting);
            Assert.Equal(i + 1, s.TrialRoomsCleared);
            Assert.Equal(Math.Min(6 - i, 2), s.TrialPathOptions.Count);
            s.Tick(now += .1);
            Assert.Equal(i + 1, s.TrialRoomsCleared);
            if (s.TrialPathOptions.Count == 2)
            {
                Chat(s, "next", now += .1);
                Assert.True(s.TrialRoomResting);
                Chat(s, right ? "right" : "left", now += .1);
            }
            else Chat(s, "next", now += .1);
            Assert.False(s.TrialRoomResting);
        }
        Assert.Equal((200, 100), s.Walk.Cell(now));
        Assert.Equal(-1, s.CurrentTrialRoomIndex);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        s.Tick(now += 11);
        s.Tick(now += 13);
        _ = s.DamageMonsterQuietly(0, 1000, now += .1).ToList();
        Assert.Contains(Clear, s.QuestFlags);
        Assert.Contains(Spent, s.QuestFlags);
    }

    [Fact]
    public void Route_seed_is_reproducible_and_previews_do_not_roll_new_outcomes()
    {
        var a = Enter(123);
        var b = Enter(123);
        var now = FinishRoom(a, 0);
        FinishRoom(b, 0);
        var choices = a.TrialPathOptions.ToArray();
        var preview = Chat(a, "route", now);
        Assert.Equal(3, preview.Length);
        Assert.Equal(preview, Chat(a, "route", now + .1));
        Assert.Equal(preview, Chat(b, "route", now + .1));
        Assert.Equal(choices, b.TrialPathOptions);
        Chat(a, "left", now + .2);
        Chat(b, "right", now + .2);
        Assert.Equal(choices[0], a.CurrentTrialRoomIndex);
        Assert.Equal(choices[1], b.CurrentTrialRoomIndex);
        Assert.NotEqual(a.CurrentTrialRoomIndex, b.CurrentTrialRoomIndex);
    }

    [Fact]
    public void Both_doors_can_carry_the_advertised_affliction_and_only_the_selected_card_is_applied()
    {
        var sides = new HashSet<int>();
        for (uint seed = 0; seed < 12; seed++)
        {
            var s = Enter(seed);
            var now = FinishRoom(s, 0);
            int water = s.SekhemasWater;
            var cards = Chat(s, "route", now).Skip(1).ToArray();
            Assert.Equal(2, cards.Length);
            var marked = Assert.Single(cards, c => !c.Contains("No affliction"));
            int index = Array.IndexOf(cards, marked);
            sides.Add(index);
            string name = marked.Split(" | ")[^1].Split('\0')[0];
            bool chooseMarked = seed % 2 == 0;
            s.Tick(now += .1);
            var result = Chat(s, (index == 0) == chooseMarked ? "left" : "right", now + .1);
            Assert.Equal(chooseMarked, result.Any(m => m.Contains($"Affliction: {name}.")));
            Assert.True(s.SekhemasWater <= water);
            Assert.Equal(1, s.TrialRoomsCleared);
        }
        Assert.Equal(2, sides.Count);
    }

    [Fact]
    public void Deceptive_mirror_redirects_only_some_seeds_and_only_to_the_other_available_room()
    {
        var starts = new HashSet<int>();
        var redirected = new HashSet<bool>();
        for (uint seed = 0; seed < 20; seed++)
        {
            var s = Enter(seed);
            Assert.True(s.GrantSekhemasEffect(57));
            var now = FinishRoom(s, 0);
            var options = s.TrialPathOptions.ToArray();
            starts.Add(options[0]);
            var text = Chat(s, "left", now + .1);
            bool changed = text.Any(m => m.Contains("changed the destination"));
            redirected.Add(changed);
            Assert.Equal(options[changed ? 1 : 0], s.CurrentTrialRoomIndex);
        }
        Assert.True(starts.Count > 1);
        Assert.Equal(2, redirected.Count);
    }

    [Theory]
    [InlineData(28, "unknown room")]
    [InlineData(38, "unknown room")]
    [InlineData(39, "Unknown encounter")]
    [InlineData(40, "Unknown reward")]
    [InlineData(41, "Unknown affliction")]
    public void All_seeing_eye_restores_every_obscured_card(int row, string hidden)
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(row));
        var cards = Chat(s, "route", .1);
        Assert.Equal(3, cards.Length);
        Assert.All(cards.Skip(1), line => Assert.Contains(hidden, line));
        Assert.True(s.GrantSekhemasEffect(59));
        var revealed = Chat(s, "route", .2);
        Assert.Equal(7, revealed.Length);
        Assert.All(revealed, line => Assert.DoesNotContain(hidden, line));
    }

    [Fact]
    public void Scrying_and_relic_visibility_stack_and_magic_relic_reduces_actual_trap_damage()
    {
        var s = Enter(relics: true);
        Assert.Equal(4, Chat(s, "route", .1).Length);
        Assert.True(s.GrantSekhemasEffect(29));
        Assert.Equal(5, Chat(s, "route", .2).Length);
        s.Walk.SetCell(270, 200, .3);
        s.Tick(.3);
        s.Tick(1.4);
        Assert.Equal(945, s.PlayerLife);
    }

    [Theory]
    [InlineData(-1, 1.2, 60)]
    [InlineData(2, 1.2, 180)]
    [InlineData(3, 1.2, 120)]
    [InlineData(6, .9, 60)]
    [InlineData(32, 1.2, 0)]
    [InlineData(60, 1.2, 0)]
    [InlineData(60, 1.7, 60)]
    [InlineData(82, 1.2, 30)]
    public void Trap_modifiers_affect_timing_and_real_life_and_honour_loss(int row, double now, int damage)
    {
        var s = Enter();
        if (row >= 0) Assert.True(s.GrantSekhemasEffect(row));
        s.Walk.SetCell(270, 200, .1);
        s.Tick(.1);
        Assert.Equal(1000, s.PlayerLife);
        int honour = s.SekhemasHonour;
        s.Tick(now);
        Assert.Equal(1000 - damage, s.PlayerLife);
        Assert.Equal(damage > 0, s.SekhemasHonour < honour);
    }

    [Fact]
    public void Fatal_trap_retires_the_route_without_spending_the_key_or_allowing_a_later_choice()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(42));
        s.Walk.SetCell(270, 200, .1);
        s.Tick(.1);
        s.Tick(1.2);
        Assert.True(s.PlayerLife > 0);
        Assert.DoesNotContain(Running, s.QuestFlags);
        Assert.DoesNotContain(Spent, s.QuestFlags);
        Assert.DoesNotContain(Clear, s.QuestFlags);
        Chat(s, "left", 1.3);
        Assert.Empty(s.TrialPathOptions);
        Assert.Equal(-1, s.CurrentTrialRoomIndex);
        Assert.True(s.MonsterAlive(0));
    }

    [Fact]
    public void Sidestepping_cancels_a_pulse_and_unseeded_rooms_have_no_trap_or_pausing()
    {
        var s = Enter();
        s.Walk.SetCell(270, 200, .1);
        s.Tick(.1);
        s.Walk.SetCell(200, 200, .5);
        s.Tick(1.2);
        Assert.Equal(1000, s.PlayerLife);
        var old = Enter(null);
        old.Walk.SetCell(270, 200, .1);
        old.Tick(.1);
        old.Tick(1.2);
        Assert.Equal(1000, old.PlayerLife);
        FinishRoom(old, 2);
        Assert.False(old.TrialRoomResting);
        Assert.Equal(1, old.CurrentTrialRoomIndex);
    }
}
