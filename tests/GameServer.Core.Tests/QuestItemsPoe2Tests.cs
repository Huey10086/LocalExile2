using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Act 1 quest reward items (PORTING-POE2.md, wave 50): Una's QuestReward option gives the Book of
/// Specialisation (QuestRewardOffers UnaLute), and a right-click on it in the main inventory (C→S 0x70) consumes it
/// and sets UnaSkillBookUsed, which grants its QuestStaticRewards points.</summary>
public class QuestItemsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Goodbye = Convert.FromHexString("00A400");
    static byte[] Option(int index) => Convert.FromHexString("00A100" + index.ToString("X2"));
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    // C→S 0x70: u8 route, u32 BE inventory id, u32 BE item id.
    static byte[] Use(uint inventory, uint item)
    {
        var m = new byte[11];
        m[1] = 0x70;
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(3), inventory);
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(7), item);
        return m;
    }

    const string BookId = "Metadata/Items/QuestItems/Gallows/Act1/UnaSkillBook";
    static readonly uint Main = InstanceInventoriesPoe2.InventoryId(0);

    static readonly Poe2Items.ItemType Book = new(BookId, 3662, "Book of Specialisation", 2543246992, 2, 2, 1, 44619, ["Base", "Quest"]);
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 10, "Scroll of Wisdom", 0x11111111, 1, 1, 1, 2,
        ["Base", "Usable", "Stack"], MaxStack: 40);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new() { [BookId] = Book, [Wisdom.Id] = Wisdom };

    static readonly string[] Flags = ["Visited-G1_town", "UnaLuteQuestDeliveredLute", "UnaLuteQuestRewardTaken", "UnasLuteRewardSeen",
        "UnaSkillBookHeld", "UnaSkillBookUsed"];

    static readonly Poe2Quests Quests = new(Flags, [new("G1_town", 0x3f70, 1, true)],
        new Dictionary<string, string[]> { ["G1_town"] = ["Visited-G1_town"] },
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward> { ["UnaSkillBookUsed"] = new(2, 2) },
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [BookId] = new("UnaSkillBookHeld", "UnaSkillBookUsed", "skill_book") },
        offers: [new("UnaLute", null, [(BookId, 1, 1)]), new("TheOutcast", "OminousAltarsQuestRewardTaken", [(BookId, 1, 1), (BookId, 1, 1)])]);

    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    // Una's NPCTalk row 17 (server-objects.json): QuestReward, offer UnaLute.
    static ServerObjectPoe2 Una(string offer = "UnaLute") => new("Metadata/NPC/Four_Act1/Una", 210, 200, NpcComponents, SharedStates: [1])
    {
        StateDefaults = [("visible", 1)],
        Talks = new Dictionary<int, NpcTalk>
        {
            [17] = new(17, "QuestReward", Requires: ["UnaLuteQuestDeliveredLute"], Excludes: ["UnaLuteQuestRewardTaken"],
                Start: ["UnasLuteRewardSeen"], Offer: offer),
        },
    };

    static InstanceSessionPoe2 Session(IEnumerable<string>? flags = null, string offer = "UnaLute") =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], itemTypes: Types,
            serverObjects: [Una(offer)], questFlags: flags ?? ["UnaLuteQuestDeliveredLute"], quests: Quests, area: Poe2Areas.ById("G1_town"));

    static List<byte[]> TakeReward(InstanceSessionPoe2 session)
    {
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        return [.. session.Handle(Option(17), 1)];
    }

    // Goodbye, then the NPC clicked and the option picked anew: a reward row has no text, so Goodbye ends the dialogue.
    static List<byte[]> AskAgain(InstanceSessionPoe2 session, double now)
    {
        session.Handle(Goodbye, now);
        session.Handle(Click(0x1001), now + 0.1);
        session.Handle(InstanceCombatPoe2Tests.Release, now + 0.1);
        session.Tick(now + 0.5);
        Assert.Equal(0x1001u, session.TalkingTo);
        return [.. session.Handle(Option(17), now + 0.6)];
    }

    [Fact]
    public void The_quest_table_reads_the_quest_items_and_the_reward_offers()
    {
        string path = Path.Combine(Path.GetTempPath(), $"quests-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, $$$$"""
                {"flags":["A"],"waypoints":[],"areas":{},"passiveRewards":{},
                 "questItems":{"{{{{BookId}}}}":{"held":"UnaSkillBookHeld","used":"UnaSkillBookUsed","script":"skill_book"},
                               "Metadata/Items/QuestItems/Key":{"held":"HaveKey","used":null,"script":""}},
                 "rewardOffers":{"UnaLute":{"taken":null,"direct":true,"rewards":[{"item":"{{{{BookId}}}}","level":1,"stack":1}]},
                                 "TheMiller":{"taken":"MillerRewardTaken","direct":false,"rewards":[{"item":"Gem","level":1,"stack":1}]}}}
                """);
            var loaded = Poe2Quests.Load(path);
            Assert.Equal(new Poe2Quests.QuestItem("UnaSkillBookHeld", "UnaSkillBookUsed", "skill_book"), loaded.QuestItemOf(BookId));
            Assert.Null(loaded.QuestItemOf("Metadata/Items/QuestItems/Key")!.Used);
            Assert.Null(loaded.QuestItemOf("Metadata/Items/Currency/CurrencyIdentification"));
            Assert.Null(loaded.Offer("UnaLute")!.Taken);
            Assert.Equal([(BookId, 1, 1)], loaded.Offer("UnaLute")!.Rewards);
            Assert.Equal("MillerRewardTaken", loaded.Offer("TheMiller")!.Taken);
            Assert.Null(loaded.Offer(null));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Unas_quest_reward_puts_the_book_in_the_main_inventory_and_closes_the_offer()
    {
        var session = Session();

        var sent = TakeReward(session);

        var book = Assert.Single(session.MainInventory, e => e.Item.TypeHash == Book.Hash);
        Assert.Contains(sent, m => m[1] == 0xde);
        Assert.Contains("UnaLuteQuestRewardTaken", session.QuestFlags);
        Assert.Contains("UnaSkillBookHeld", session.QuestFlags);
        Assert.Contains("UnasLuteRewardSeen", session.QuestFlags);
        // The option is gone: picking it again gives nothing.
        session.Handle(Goodbye, 2);
        Assert.Empty(session.Handle(Option(17), 3));
        Assert.Single(session.MainInventory, e => e.Item.TypeHash == Book.Hash);
        Assert.Equal(1, book.Item.StackSize);
    }

    [Fact]
    public void Using_the_book_consumes_it_and_grants_its_passive_points()
    {
        var session = Session();
        TakeReward(session);
        session.Handle(Goodbye, 2);
        var book = session.MainInventory.Single(e => e.Item.TypeHash == Book.Hash);
        Assert.Equal(0, session.QuestPassivePoints);

        var sent = session.Handle(Use(Main, book.Id), 3);

        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Book.Hash);
        Assert.Contains("UnaSkillBookUsed", session.QuestFlags);
        Assert.DoesNotContain("UnaSkillBookHeld", session.QuestFlags);
        Assert.Equal(0xde, sent[0][1]);
        Assert.Contains(sent, m => m[0] == 0 && m[1] == InstancePassivesPoe2.CharacterPassivesId);
        Assert.Equal(2, session.QuestPassivePoints);
        Assert.Equal(2, session.WeaponSetPassivePoints);
    }

    [Fact]
    public void A_book_already_used_or_any_other_item_is_not_consumed()
    {
        var session = Session(flags: ["UnaLuteQuestDeliveredLute", "UnaSkillBookUsed"]);
        TakeReward(session);
        session.Handle(Goodbye, 2);
        var book = session.MainInventory.Single(e => e.Item.TypeHash == Book.Hash);

        Assert.Empty(session.Handle(Use(Main, book.Id), 3));
        Assert.Empty(session.Handle(Use(Main, 0x7777), 3));
        Assert.Single(session.MainInventory, e => e.Item.TypeHash == Book.Hash);
    }

    [Fact]
    public void A_click_on_the_trials_key_keeps_it_and_the_way_to_another_one()
    {
        // QuestItems' row of Balbala's Barya: a "used" flag and a Script, as a book has, but the Script is not a book's.
        const string key = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest", held = "SanctumIntroNewHaveQuestTexts", used = "SanctumDeleteQuestKey";
        var type = new Poe2Items.ItemType(key, 1959, "Balbala's Barya", 3430458596, 1, 1, 22, 44993, ["Base", "Quest", "Usable", "Stack"]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [key] = type }, items: [new SavedItem(Main, 0, 0, type.Hash, 1)], questFlags: [held],
            quests: new([held, used], [], questItems: new Dictionary<string, Poe2Quests.QuestItem> { [key] = new(held, used, "grant_quest_flag_trigger_npc_audio") }),
            area: Poe2Areas.ById("G1_town"));
        session.Handle(AreaGenerated, 0);

        Assert.Empty(session.Handle(Use(Main, session.MainInventory.Single().Id), 1));

        Assert.Equal(type.Hash, session.MainInventory.Single().Item.TypeHash);
        Assert.Contains(held, session.QuestFlags);
        Assert.DoesNotContain(used, session.QuestFlags);
    }

    // An NPC with one QuestReward option of a direct offer without a "taken" flag, its book on the shape of the Beast's (2 x 2).
    const string Held = "BeastKilledSkillBookHeld", Used = "BeastKilled-InterludeFinalSkillBookUsed";

    static readonly Poe2Quests BeastQuests = new([Held, Used], [], offers: [new("A6BeastQuest", null, [(BookId, 1, 1)], Direct: true)],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [BookId] = new(Held, Used, "skill_book") });

    static InstanceSessionPoe2 Doryani(NpcTalk talk, IEnumerable<string>? flags = null, IEnumerable<SavedItem>? items = null,
        Action<IReadOnlyCollection<string>>? onFlags = null, string area = "G1_town", IEnumerable<SavedItem>? stash = null) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, itemTypes: Types, items: items, stash: stash,
            serverObjects: [Una() with { Talks = new Dictionary<int, NpcTalk> { [17] = talk } }], questFlags: flags, onQuestFlags: onFlags,
            quests: BeastQuests, area: Poe2Areas.ById(area));

    static int Books(InstanceSessionPoe2 session) => session.MainInventory.Count(e => e.Item.TypeHash == Book.Hash);

    [Fact]
    public void A_reward_without_room_keeps_its_option_until_the_item_is_given()
    {
        // server-objects-later.json, DoryaniEndgameTown 0: its start flag is the book's held flag, which also closes the option.
        var talk = new NpcTalk(17, "QuestReward", Excludes: [Held, Used], Start: [Held], Offer: "A6BeastQuest");
        SavedItem[] gaps = [.. from x in Enumerable.Range(0, 12) from y in Enumerable.Range(0, 5) where (x + y) % 2 == 0
            select new SavedItem(Main, (byte)x, (byte)y, Wisdom.Hash, 1)];   // free cells, but no 2 x 2
        IReadOnlyCollection<string> saved = [];
        var full = Doryani(talk, items: gaps, onFlags: flags => saved = flags);
        byte[] noRoom = InstanceSessionPoe2.InventoryFull();
        Assert.Single(TakeReward(full), m => m.SequenceEqual(noRoom));
        Assert.Single(AskAgain(full, 2), m => m.SequenceEqual(noRoom));   // still offered
        Assert.Equal(0, Books(full));
        Assert.DoesNotContain(Held, full.QuestFlags);
        Assert.DoesNotContain(Held, saved);

        // A new login with room: one book, and the option is closed.
        var room = Doryani(talk, saved, onFlags: flags => saved = flags);
        TakeReward(room);
        Assert.Equal(1, Books(room));
        Assert.Contains(Held, saved);
        Assert.Empty(AskAgain(room, 2));
        Assert.Equal(1, Books(room));
    }

    [Theory]
    [InlineData(true)]    // MarakethTrader 16 (FindTheSuicideNote): closed by the used flag alone
    [InlineData(false)]   // AlvaKingsmarchIntroOverBridge 1 (the Boat Charter): never closed
    public void A_quest_item_the_character_holds_is_not_given_again(bool closedByUse)
    {
        var session = Doryani(new NpcTalk(17, "QuestReward", Excludes: closedByUse ? [Used] : [], Offer: "A6BeastQuest"), area: "G1_2");
        TakeReward(session);
        var again = AskAgain(session, 2);
        Assert.NotEmpty(again);
        Assert.DoesNotContain(again, m => m.SequenceEqual(InstanceSessionPoe2.InventoryFull()));   // refused, but not for want of room
        Assert.Equal(1, Books(session));

        // Left on the ground outside a town, it is had again.
        session.Handle(Goodbye, 4);
        uint book = session.MainInventory.Single(e => e.Item.TypeHash == Book.Hash).Id;
        session.Handle(Convert.FromHexString($"003900{Main:X8}{book:X8}00000000FF0000"), 5);
        session.Handle(Convert.FromHexString("002B00"), 5);
        Assert.Equal(0, Books(session));
        Assert.DoesNotContain(Held, session.QuestFlags);
        AskAgain(session, 6);
        Assert.Equal(1, Books(session));

        session.Handle(Goodbye, 7);
        session.Handle(Use(Main, session.MainInventory.Single(e => e.Item.TypeHash == Book.Hash).Id), 8);
        AskAgain(session, 9);
        Assert.Equal(closedByUse ? 0 : 1, Books(session));
    }

    // A save with the held flag and no book anywhere (dropped before the drop took the flag back, or refused by a full backpack).
    [Theory]
    [InlineData(true)]    // the Beast's option, which the held flag closes
    [InlineData(false)]   // FindTheSuicideNote's, which it does not
    public void A_held_flag_without_its_item_does_not_keep_the_reward_back(bool closedByHeld)
    {
        var talk = new NpcTalk(17, "QuestReward", Excludes: closedByHeld ? [Held, Used] : [Used], Start: closedByHeld ? [Held] : null, Offer: "A6BeastQuest");
        IReadOnlyCollection<string> saved = [Held, "Met-Una"];
        var session = Doryani(talk, BeastQuests.WithoutLostItems([.. saved], Types, []), [], onFlags: flags => saved = flags);
        TakeReward(session);
        Assert.Equal(1, Books(session));
        Assert.Superset(new HashSet<string> { Held, "Met-Una" }, saved.ToHashSet());
        session.Handle(Goodbye, 2);
        session.Handle(Option(17), 3);
        Assert.Equal(1, Books(session));

        // In the stash it is not lost: refused, and the flag stays.
        SavedItem[] stash = [new(InstanceStashPoe2.TabInventoryId(0), 0, 0, Book.Hash, 1)];
        session = Doryani(talk, BeastQuests.WithoutLostItems([Held], Types, stash), [], stash: stash);
        TakeReward(session);
        Assert.Equal(0, Books(session));
        Assert.Contains(Held, session.QuestFlags);
        Assert.Single(session.StashTab(0));
    }

    [Fact]
    public void Only_a_direct_reward_known_to_be_nowhere_loses_its_held_flag()
    {
        Assert.Equal(["A", "B"], BeastQuests.WithoutLostItems(["A", Held, "B"], Types, [new(Main, 0, 0, Wisdom.Hash, 1)]));
        Assert.Equal([Held], BeastQuests.WithoutLostItems([Held], Types, [new(InstanceItemsPoe2.CursorInventoryId, 0, 0, Book.Hash, 1)]));
        Assert.Equal([Held, Used], BeastQuests.WithoutLostItems([Held, Used], Types, []));                   // used: nothing to give again
        Assert.Equal([Held], BeastQuests.WithoutLostItems([Held], new Dictionary<string, Poe2Items.ItemType>(), []));   // no item table
        Assert.Equal(["UnaSkillBookHeld"], Quests.WithoutLostItems(["UnaSkillBookHeld"], Types, []));        // here not a direct offer
        Poe2Quests key = new([], [], offers: [new("EndgameLeagueBreach", null, [(BookId, 1, 1)], Direct: true)],
            questItems: new Dictionary<string, Poe2Quests.QuestItem> { [BookId] = new("QuestBreachstoneHeld", null) });
        Assert.Equal(["QuestBreachstoneHeld"], key.WithoutLostItems(["QuestBreachstoneHeld"], Types, []));   // no used flag: spent or lost
    }

    [Fact]
    public void An_offer_of_several_items_gives_the_first_until_the_reward_window_is_known()
    {
        var session = Session(offer: "TheOutcast");

        var sent = TakeReward(session);

        // Wave 97: the first in RewardOrder (the choice window's PoE2 message is not found yet).
        Assert.Single(session.MainInventory, e => e.Item.TypeHash == Book.Hash);
        Assert.Contains("OminousAltarsQuestRewardTaken", session.QuestFlags);
        Assert.Contains(sent, m => m[1] == 0xde);
        // The row has no text to play: the options follow.
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1001), sent);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1001, 17), sent);
    }

    [Fact]
    public void The_flask_bars_0x70_still_uses_a_flask_and_the_main_inventorys_only_items()
    {
        var session = Session();
        session.Handle(AreaGenerated, 0);

        // No flask in the bar: nothing, and no item of the main inventory is touched by the bar's id.
        Assert.Empty(session.Handle(Use(InstanceFlasksPoe2.FlaskInventoryId, 1), 1));
    }

    [Fact]
    public void A_book_read_with_the_tree_open_gives_its_points_once()
    {
        var tree = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
            { [0x0f60] = new(0x0f60, "melee_damage1", "Melee Damage", []), [0x0f61] = new(0x0f61, "melee_damage2", "Melee Damage", []), [0x0f62] = new(0x0f62, "melee_damage3", "Melee Damage", []) });
        var allocated = new List<IReadOnlyList<int>>();
        InstanceSessionPoe2 Enter(IEnumerable<string> flags, IEnumerable<SavedItem> items, IEnumerable<int>? passives, int points) =>
            new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
                levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], itemTypes: Types, items: items, questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_town"),
                passiveNodes: tree, passives: passives, questPassivePoints: (ushort)points);
        byte[] Allocate(ushort node) => new GameServer.Core.Protocol.Login.LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(0).U16(0).U8(0).ToArray();
        var session = Enter(["UnaSkillBookHeld"], [new SavedItem(Main, 0, 0, Book.Hash, 1)], null, 0);
        session.Handle(AreaGenerated, 0);
        session.Handle(Allocate(0x0f60), 1);                  // no point yet
        Assert.Empty(session.SavedPassives());
        uint book = session.MainInventory.Single().Id;
        session.Handle(Use(Main, book), 2);
        Assert.Equal(2, session.QuestPassivePoints);
        session.Handle(Allocate(0x0f60), 3);
        session.Handle(Use(Main, book), 4);                   // the old item once more
        Assert.Equal(2, session.QuestPassivePoints);
        session.Handle(Allocate(0x0f61), 5);
        session.Handle(Allocate(0x0f62), 6);                  // a third point is not there
        Assert.Equal([0x0f60, 0x0f61], session.SavedPassives().Order());
        var again = Enter(session.QuestFlags, session.SavedItems, session.SavedPassives(), 0);
        again.Handle(AreaGenerated, 0);
        again.Handle(Allocate(0x0f62), 1);
        again.Handle(Use(Main, book), 2);
        Assert.Equal(2, again.QuestPassivePoints);
        Assert.Equal([0x0f60, 0x0f61], again.SavedPassives().Order());
    }
}
