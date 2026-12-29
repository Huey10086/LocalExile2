using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>What one action of the player changes is saved in one write: an item, its gold, its quest flags and the passive nodes
/// are all there on the next login, or none of them. The session saves through the Gateway's queue and Auth's directory.</summary>
public sealed partial class Poe2InventorySavesTestsOverlap
{
    /// <summary>What becomes of an action's save: stored, refused by Auth, or stored with its answer lost.</summary>
    public enum Answer { Saved, Refused, Lost }

    const uint Bag = 1;
    const string Uncut = "Metadata/Items/Gems/SkillGemUncutQuest1", Book = "Metadata/Items/QuestItems/Test/Book",
        Lute = "Metadata/Items/QuestItems/Test/Lute", Horn = "Metadata/Items/QuestItems/Test/Horn", Tools = InstanceSessionPoe2.CraftingBenchTools;
    const ushort PlainNode = 0x0f60, GrantNode = 0x5c12;

    static Poe2Gems.Gem GemOf(string id, int row, uint hash, string kind) => new("Metadata/Items/Gems/" + id, row, id, hash, row, row, 1, kind, 1, 0, 0, 0,
        new Poe2Gems.Effect(row, id + "Player", hash + 1, kind == Poe2Gems.SupportKind ? null : "slam", id),
        [.. Enumerable.Range(1, 20).Select(l => new Poe2Gems.Level(l, (uint)(row * 100 + l), [7797], new Poe2Gems.Combat(1000, 20, [new(0, 14)], 14,
            Support: kind == Poe2Gems.SupportKind ? new Poe2Gems.Support(120, 25, 0, 0) : null)))]);

    static readonly Poe2Gems.Gem Granted = GemOf("Granted", 589, 1001, Poe2Gems.SkillKind), Support = GemOf("Support", 4100, 1003, Poe2Gems.SupportKind);
    static readonly Poe2Gems GemTable = new([Granted, Support], []);
    static readonly Dictionary<string, Poe2Items.ItemType> ItemTypes = new Poe2Items.ItemType[]
    {
        new(Poe2Items.GoldCoin, 7, "Gold", 0x3400, 1, 1, 1, 7, ["Base", "Stack"], MaxStack: 100000),
        new(Uncut, 1, "Uncut Skill Gem", 0x2100, 1, 1, 1, 1, ["Base"]),
        new(Book, 2, "Book", 0x3100, 1, 1, 1, 2, ["Base", "Quest"]), new(Lute, 3, "Lute", 0x3200, 1, 1, 1, 3, ["Base", "Quest"]),
        new(Tools, 4, "Tools", 0x3300, 1, 1, 1, 4, ["Base", "Quest"]), new(Horn, 8, "Horn", 0x3500, 1, 1, 1, 8, ["Base", "Quest"]),
        new(Granted.Id, Granted.Row, Granted.Name, Granted.Hash, 1, 1, 1, 5, ["Base", "SkillGem", "Quality", "Sockets"]),
        new(Support.Id, Support.Row, Support.Name, Support.Hash, 1, 1, 1, 6, ["Base", "SkillGem", "Quality"]),
    }.ToDictionary(t => t.Id);
    static readonly Poe2Passives Nodes = new(new Dictionary<ushort, Poe2Passives.Node>
    {
        [PlainNode] = new(PlainNode, "plain", "Plain", [("melee_damage_+%", 100, 10)]),
        [GrantNode] = new(GrantNode, "grant", "Grant", [], GrantedGem: Granted.Id),
    }, respecPrices: [15]);
    static readonly Poe2Quests Quests = new(["WindowTaken", "DirectTaken", "BookHeld", "BookUsed", "LuteHeld", "LuteGiven", "HornHeld", "Met"], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Book] = new("BookHeld", "BookUsed", "skill_book"), [Lute] = new("LuteHeld", "LuteGiven"), [Horn] = new("HornHeld", null) },
        offers: [new("Window", "WindowTaken", [(Uncut, 1, 1)], Gold: 50, Row: 0), new("Direct", "DirectTaken", [(Horn, 1, 1)], Gold: 50, Row: 1, Direct: true)]);
    static readonly ServerObjectPoe2 Una = new("Metadata/NPC/Four_Act1/Una", 210, 200,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"], SharedStates: [1])
    {
        StateDefaults = [("visible", 1)],
        Talks = new Dictionary<int, NpcTalk>
        {
            [1] = new(1, "QuestReward", Excludes: ["WindowTaken"], Offer: "Window"), [2] = new(2, "QuestReward", Excludes: ["DirectTaken"], Offer: "Direct"),
            [3] = new(3, "Gossip", Start: ["LuteGiven"]), [4] = new(4, "Gossip", Start: ["Met"]),
            [5] = new(5, "Gossip", Script: "globals.craftingbench.DirtyTransition();"), [21] = new(21, "BuyItems"),
        },
    };

    static byte[] Hex(string message) => Convert.FromHexString(message);
    static byte[] Click(uint id, int x) => Hex($"01A5002000C2660400FF08{id:X8}{x:X8}000000C8");
    static byte[] Option(int index) => Hex($"00A100{index:X2}");

    static void Talk(InstanceSessionPoe2 session)
    {
        session.Handle(Click(0x1001, 210), 0);
        session.Handle(Hex("01AC00"), 0);
        session.Tick(3).ToList();
        Assert.Equal(0x1001u, session.TalkingTo);
    }

    static uint InBag(InstanceSessionPoe2 session, string type) => session.MainInventory.Single(e => e.Item.TypeHash == ItemTypes[type].Hash).Id;

    static void DropBook(InstanceSessionPoe2 session)
    {
        Assert.NotEmpty(session.Handle(Hex($"002A00{Bag:X8}{InBag(session, Book):X8}000000"), 1));
        Assert.NotEmpty(session.Handle(Hex("002B00"), 2));
    }

    // The horn lies in the account's stash, so this character has no flag for it yet.
    static uint InStash(InstanceSessionPoe2 session) => Assert.Single(session.StashTab(0)).Id;

    // Each action: what comes before it, itself, and how much it changes the gold.
    static readonly Dictionary<string, (Action<InstanceSessionPoe2>? Before, Action<InstanceSessionPoe2> Act, int Gold)> Actions = new()
    {
        ["the reward window"] = (s => { Talk(s); s.Handle(Option(1), 4); }, s => s.Handle(Hex($"00A900{Assert.Single(s.RewardChoices):X8}{Bag:X8}0502000000"), 5), 50),
        ["a reward of one quest item"] = (s => { Talk(s); s.Handle(Option(2), 4); }, s => s.Handle(Hex($"00A900{Assert.Single(s.RewardChoices):X8}{Bag:X8}0502000000"), 5), 50),
        ["a quest item used"] = (null, s => s.Handle(Hex($"007000{Bag:X8}{InBag(s, Book):X8}"), 1), 0),
        ["a quest item handed in"] = (Talk, s => s.Handle(Option(3), 4), 0),
        ["the bench's tools handed in"] = (Talk, s => s.Handle(Option(5), 4), 0),
        ["a quest item dropped"] = (s => s.Handle(Hex($"002A00{Bag:X8}{InBag(s, Book):X8}000000"), 1), s => s.Handle(Hex("002B00"), 2), 0),
        ["a quest item picked up"] = (DropBook, s => { s.Handle(Click(s.GroundItems.Single().Key, 200), 3); s.Tick(4).ToList(); }, 0),
        ["a quest item out of the stash"] = (null, s => s.Handle(Hex($"0106000000{InStash(s):X8}00A7CD"), 1), 0),
        ["a quest item out of the stash by the cursor"] = (s => s.Handle(Hex($"003900{Tab:X8}{InStash(s):X8}00000000FF0000"), 1),
            s => s.Handle(Hex($"003800{Bag:X8}000000080000000200FF0000"), 2), 0),
        ["a refund"] = (null, s => s.Handle(Hex($"003E00{PlainNode:X4}00"), 1), -15),
        ["a refund that gives a support back"] = (null, s => s.Handle(Hex($"003E00{GrantNode:X4}00"), 1), -15),
        ["a refund of every node"] = (null, s => s.Handle(Hex("003F00"), 1), -30),
    };

    public static TheoryData<string, Answer> ActionsAndAnswers()
    {
        var all = new TheoryData<string, Answer>();
        foreach (string action in Actions.Keys)
            foreach (var answer in Enum.GetValues<Answer>()) all.Add(action, answer);
        return all;
    }

    // The character in the world, wired as the Gateway does it; every request to Auth goes to `sent` and gets the answer asked for.
    async Task<(InstanceSessionPoe2 Session, Client Client)> Play(List<ControlRequest> sent, Func<Answer> answer, Poe2VendorStocks? stocks = null)
    {
        Assert.True(_accounts.SetItems("First",
            [new(Bag, 0, 0, ItemTypes[Book].Hash, 1), new(Bag, 1, 0, ItemTypes[Lute].Hash, 1), new(Bag, 2, 0, ItemTypes[Tools].Hash, 1)],
            stash: [new(Tab, 0, 0, ItemTypes[Horn].Hash, 1)], progress: new(0, 100),
            gems: [new(Granted.Hash, 1, InstanceGemsPoe2.FirstAscendancySlot), new(Support.Hash, 1, InstanceGemsPoe2.FirstAscendancySlot, 0)],
            questFlags: ["BookHeld", "LuteHeld", "CraftingBenchToolsHeld"], passives: [PlainNode, GrantNode]).Ok);
        var loaded = (await Enter("Shared", 0, "First")).Loaded;
        var client = new Client(loaded, request =>
        {
            sent.Add(request);
            var what = answer();
            if (what == Answer.Refused) return Task.FromResult(new ControlResponse { Error = "refused" });
            var reply = Ask(request);
            Assert.True(reply.Ok, reply.Error);
            return Task.FromResult(what == Answer.Lost ? new() { Error = "no reply" } : reply);
        });
        var saves = client.Saves;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            itemTypes: ItemTypes, serverObjects: [Una], questFlags: loaded.QuestFlags, quests: Quests, passives: loaded.Passives, passiveNodes: Nodes,
            gold: loaded.Gold, savedGems: loaded.SkillGems, gemTable: GemTable, items: loaded.Items, stash: loaded.Stash, onStashMove: (items, stash) => saves.Save(items, stash),
            onQuestFlags: flags => saves.Report(new() { Op = "set_quest_flags", Flags = [.. flags] }, _ => { }),
            onPassives: nodes => saves.Report(new() { Op = "set_passives", Values = [.. nodes] }, _ => { }),
            onGems: gems => saves.Report(new() { Op = "set_gems", SkillGems = [.. gems] }, _ => { }),
            onProgress: saves.SaveProgress, onItems: items => saves.Save(items))
        {
            RewardWindow = true, QuestObjectsOn = true, VendorStocks = stocks ?? new(), OnNextItemsLost = saves.IfNextItemsLost,
            OnTrade = saves.SaveTrade, OnGemsWithItems = saves.GemsWithNextItems, OnWithItems = saves.WithNextItems,
        };
        session.Handle(AreaGenerated, 0);
        Assert.Equal(Support.Hash, Assert.Single(session.AscendancySkills).Item.Sockets[0].Gem!.TypeHash);
        return (session, client);
    }

    static readonly byte[] AreaGenerated = Hex("009A003533F5D53A64F181");

    static string State(uint gold, IEnumerable<SavedItem> items, IEnumerable<string> flags, IEnumerable<int> passives, IEnumerable<SavedGem> gems) =>
        JsonSerializer.Serialize(new
        {
            gold, items = items.Select(i => $"{i.InventoryId} {i.X},{i.Y} {i.TypeHash} {i.Stack}").Order(StringComparer.Ordinal), flags = flags.Order(StringComparer.Ordinal),
            passives = passives.Order(), gems = gems.Select(g => $"{g.TypeHash} {g.Slot} {g.Socket}").Order(StringComparer.Ordinal),
        });

    string StoredState()
    {
        var c = _accounts.FindCharacter("First")!;
        return State(c.Gold, c.Items!, c.QuestFlags!, c.Passives!, c.SkillGems!);
    }

    [Theory]
    [MemberData(nameof(ActionsAndAnswers))]
    public async Task What_an_action_changes_is_saved_whole_or_not_at_all(string action, Answer answer)
    {
        var sent = new List<ControlRequest>();
        var now = Answer.Saved;
        var (session, client) = await Play(sent, () => now);
        var (prepare, act, gold) = Actions[action];
        prepare?.Invoke(session);
        Assert.True(await client.Saves.Drain());
        string before = StoredState();
        uint had = session.Gold;

        now = answer;
        sent.Clear();
        act(session);

        Assert.Equal(answer == Answer.Saved, await client.Saves.Drain());
        Assert.Equal("set_items", Assert.Single(sent).Op);
        Assert.Equal(gold, (int)session.Gold - (int)had);
        string after = State(session.Gold, session.SavedItems, session.QuestFlags, session.Passives, session.SavedGems);
        Assert.NotEqual(before, after);
        Assert.Equal(answer == Answer.Refused ? before : after, StoredState());
        Assert.Equal(answer == Answer.Saved ? 0 : 1, client.Errors.Count);   // the Gateway then closes the session
    }

    // The vendors' stocks are the Gateway's, for all sessions of a character. Of two purchases at once the second is never sent
    // after a lost first.
    [Theory]
    [InlineData(Answer.Saved)]
    [InlineData(Answer.Refused)]
    [InlineData(Answer.Lost)]
    public async Task A_line_sold_once_is_offered_again_when_its_purchase_was_not_saved(Answer answer)
    {
        Poe2Shops.Offer first = new(Uncut, 1, 10, Restock: false), stays = new(Lute, 1, 20, Restock: false), alone = new(Uncut, 1, 30, Restock: false);
        ushort row = Poe2Shops.ShopRow(Una.TypePath);
        var stocks = new Poe2VendorStocks();
        stocks.Set(row, new(Una.TypePath, 1, [new("Weapons", [first, stays]), new("Armour", [alone])]));
        string Lines() => string.Join(" ", stocks.Get(row)!.Tabs.Select(t => $"{t.Name}:{string.Join(",", t.Offers.Select(o => o.Gold))}"));
        const string all = "Weapons:10,20 Armour:30";
        var sent = new List<ControlRequest>();

        async Task Buy(Answer answer, params int[] lines)
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var (session, client) = await Play(sent, () => answer, stocks);
            Talk(session);
            session.Handle(Option(21), 4);
            var ids = session.ShopItems.Order().ToList();
            Assert.Equal(3, ids.Count);
            client.Hold = hold;
            foreach (int line in lines) Assert.NotEmpty(session.Handle(Hex($"00A900{ids[line]:X8}{Bag:X8}{5 + line:X2}02000000"), 5));
            Assert.Equal("Weapons:20", Lines()[..10]);   // gone for as long as the save is under way
            hold.SetResult();
            Assert.Equal(answer == Answer.Saved, await client.Saves.Drain());
        }
        await Buy(answer, 0, 2);

        Assert.Equal(answer == Answer.Saved ? 2 : 1, sent.Count);
        Assert.Equal(answer == Answer.Saved ? "Weapons:20" : all, Lines());
        if (answer == Answer.Saved) return;
        await Buy(Answer.Saved, 0);
        Assert.Equal("Weapons:20 Armour:30", Lines());
    }

    // Nothing hangs on a flag alone: the save after a lost one still goes out, and the next flag sends the whole list again.
    [Fact]
    public async Task A_flag_without_an_item_is_saved_alone_and_a_lost_one_stops_nothing()
    {
        var sent = new List<ControlRequest>();
        var now = Answer.Refused;
        var (session, client) = await Play(sent, () => now);
        Talk(session);
        session.Handle(Option(4), 4);
        Assert.True(await client.Saves.Drain());
        Assert.Equal("set_quest_flags", Assert.Single(sent).Op);
        now = Answer.Saved;
        session.Handle(Option(3), 5);
        Assert.True(await client.Saves.Drain());
        Assert.Contains("Met", _accounts.FindCharacter("First")!.QuestFlags!);
        Assert.Empty(client.Errors);
    }
}
