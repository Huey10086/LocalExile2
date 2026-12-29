using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Wave 102, Act 1's missing quest pieces: the reward window (S→C 0xa8), SendOpenScreen (S→C 0x98 kinds), the quest
/// objects (obelisks, rune stakes, the Grim Tangle's summon, Leitis, the bench, the quest chests) and the proximity
/// triggers (the memorial gate, the skipped bosses).</summary>
public class Act1QuestObjectsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Option(int index) => Convert.FromHexString("00A100" + index.ToString("X2"));
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    static byte[] CtrlBuy(uint id) => Convert.FromHexString("00AD00" + id.ToString("X8") + "00");

    const string Ruby = "Metadata/Items/Flasks/FourCharm8", Sapphire = "Metadata/Items/Flasks/FourCharm9",
        Lute = "Metadata/Items/QuestItems/Gallows/Act1/Lute";

    static Poe2Items.ItemType Type(string id, uint hash, string[]? components = null) =>
        new(id, (int)(hash & 0xffff), id[(id.LastIndexOf('/') + 1)..], hash, 1, 1, 1, 1, components ?? ["Base", "Quest"]);

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Ruby] = Type(Ruby, 0x4000, ["Base"]),
        [Sapphire] = Type(Sapphire, 0x4001, ["Base"]),
        [Lute] = Type(Lute, 0x3000),
        [Poe2QuestObjects.Runes[0]] = Type(Poe2QuestObjects.Runes[0], 0x5001),
        [Poe2QuestObjects.Runes[1]] = Type(Poe2QuestObjects.Runes[1], 0x5002),
        [Poe2QuestObjects.Runes[2]] = Type(Poe2QuestObjects.Runes[2], 0x5003),
        [Poe2QuestObjects.BenchTools] = Type(Poe2QuestObjects.BenchTools, 0x7000),
    };

    static readonly string[] Flags =
    [
        "CanopyQuestRewardSeen", "OminousAltarsQuestRewardTaken", "UnaLuteSeenLute", "UnaLuteQuestHaveLute",
        "TreeOfSoulsRunesTakenFromRenly", "TreeOfSoulsMentorReleased", "TreeOfSoulsRuneSpiked", .. Poe2QuestObjects.SpikedFlags,
        .. Poe2QuestObjects.ObeliskFlags, Poe2QuestObjects.RustKingSlain, "GraveyardKey1Held", "GraveyardKey2Held", "GraveyardKeysUsed", "BitterGuyGraveyardGateOpened",
        "UnaHoodedOneInjuredGoToGrimTangle", "UnaWalkUnblock", "UnaGrimTangleSummonAllySummoned", "UnaLuteQuestDeliveredLute",
        "TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesPickedUp3", "TreeOfSoulsRedValeRunesForged", "ExecutionerSlain", "ExecutionerFemaleNPCReturnToClearfell",
        Poe2QuestObjects.UnaTreeSummoned, "UnaTreeIntroSeen", "UnaTreeQuestGiveSeen", "CraftingBenchToolsHeld",
    ];

    static readonly Poe2Quests Quests = new(Flags, [new("G1_town", 0x3f70, 1, true)],
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Lute] = new("UnaLuteQuestHaveLute", "UnaLuteQuestDeliveredLute"),
            [Poe2QuestObjects.Runes[0]] = new("TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesForged"),
            [Poe2QuestObjects.Runes[1]] = new("TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesForged"),
            [Poe2QuestObjects.Runes[2]] = new("TreeOfSoulsRedValeRunesPickedUp3", "TreeOfSoulsRedValeRunesForged"),
            [Poe2QuestObjects.BenchTools] = new("CraftingBenchToolsHeld", null),
        },
        offers: [new("TheOutcast", "OminousAltarsQuestRewardTaken", [(Ruby, 11, 1), (Sapphire, 11, 1)], Row: 5)]);

    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    static readonly Poe2ServerObjects.ObjectType FinnType = new("Metadata/NPC/Four_Act1/Finn", NpcComponents,
        Talk: [new(17, "QuestReward", Excludes: ["OminousAltarsQuestRewardTaken"], Start: ["CanopyQuestRewardSeen"], Offer: "TheOutcast")],
        NpcRow: 284);

    static readonly Poe2ServerObjects.ObjectType HoodedType = new("Metadata/NPC/Four_Act1/HoodedMentor", NpcComponents,
        Talk: [new(10, "RespecPassivePoints", Script: "triggerer.SendOpenScreen( CharacterPassiveTreeScreen, 1 );\r\ntriggerer.FinishNPCChat();")],
        NpcRow: 279);

    static System.Text.Json.JsonElement[] State(string name, int value) =>
        [System.Text.Json.JsonSerializer.SerializeToElement(name), System.Text.Json.JsonSerializer.SerializeToElement(value)];

    // quest-objects.json's rows (scripts/re/poe2/quest_objects.py, build 26744644).
    static readonly Poe2ServerObjects.ObjectType ObeliskType = new(Poe2QuestObjects.Obelisk,
        ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon", "ControlZone"],
        "Metadata/Terrain/Doodads/Woods/RedVale/ArmorspikeCollapse1.ao",
        [State("quest_drop", 0), State("activate", 0), State("unclickable", 0), State("helper_state", 0)]);

    static Poe2ServerObjects.ObjectType StakeType(int k) => new(Poe2QuestObjects.Stakes[k],
        ["Positioned", "BaseEvents", "Transitionable", "InteractionAction", "Animated", "MinimapIcon", "StateMachine", "Functions"],
        $"Metadata/Terrain/Woods/GrimTangle/areatransitions/Root{k + 1}_rune_glow.ao",
        [State("stabbed", 0), State("ready", 0), State("readyresume", 0)]);

    static readonly Poe2ServerObjects.ObjectType LeitisType = new(Poe2QuestObjects.Leitis,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "StateMachine", "Functions", "Transitionable"],
        "Metadata/NPC/NezMordanne/OghamFemale.ao",
        [State("headless", 0), State("released", 0), State("helper_state", 0), State("awakened", 0)], NpcRow: 318);

    static readonly Poe2ServerObjects.ObjectType SummonType = new(Poe2QuestObjects.SummonAllyGrimTangle,
        ["Positioned", "InteractionAction", "Animated", "StateMachine", "MinimapIcon", "BaseEvents", "ControlZone"], null,
        [State("activated", 0), State("visible", 1), State("initial_hide", 1)]);

    static readonly Poe2Chests.ChestType LuteboxType = new(Poe2QuestObjects.Lutebox,
        ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction", "MinimapIcon", "StateMachine"],
        "Metadata/Chests/Chests/TutorialChest.ao", "Una's Lute Box", 40, 4, SharedStates: [State("open", 0)]);

    // Ids: the first server object is 0x1001, the chests after them.
    static InstanceSessionPoe2 Session(IEnumerable<string> flags, Poe2ServerObjects.ObjectType[] types, IReadOnlyList<ChestObjectPoe2>? chests = null,
        bool window = false, bool screens = false, IReadOnlyList<Poe2QuestObjects.Trigger>? triggers = null,
        IEnumerable<int>? opened = null, Action<IReadOnlyList<int>>? onChests = null, string area = "G1_town", IEnumerable<GameServer.Core.Accounts.SavedItem>? items = null,
        IEnumerable<GameServer.Core.Accounts.SavedItem>? stash = null, Action<IReadOnlyCollection<string>>? onFlags = null) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], itemTypes: Types,
            serverObjects: [.. types.Select((t, i) => Poe2ServerObjects.Of(t, 210 + CellOf(types, i), 200))],
            questFlags: flags, quests: Quests, area: Poe2Areas.ById(area), chests: chests, openedChests: opened, onChests: onChests, items: items, stash: stash,
            onQuestFlags: onFlags)
        { RewardWindow = window, OpenScreens = screens, QuestTriggers = triggers ?? [] };

    // Each type at its own cell, a summoned ally at its summon point's (Poe2QuestObjects.SummonedAllies).
    static int CellOf(Poe2ServerObjects.ObjectType[] types, int i)
    {
        int point = Array.FindIndex(types, p => Poe2QuestObjects.Summons.GetValueOrDefault(p.Id)?.Npc == types[i].Id);
        return point >= 0 ? point : i;
    }

    static byte[] StatesSent(InstanceSessionPoe2 session, int i) => InstanceProgressionPoe2.ComponentUpdate((uint)(0x1001 + i),
        (byte)session.ServerObjects[i].ComponentIndex("StateMachine"), session.ServerObjects[i].StateMachineData());

    static List<byte[]> Use(InstanceSessionPoe2 session, uint id, double at = 0)
    {
        session.Handle(Click(id), at);
        session.Handle(InstanceCombatPoe2Tests.Release, at);
        return [.. session.Tick(at + 3)];
    }

    [Fact]
    public void Reward_window_message_is_0xa8_with_route_inventory_and_offer_row()
    {
        Assert.Equal(Convert.FromHexString("00A800" + "00000600" + "0005"), InstanceNpcsPoe2.QuestRewardWindow(0x600, 5));
        Assert.Equal(Convert.FromHexString("00A800" + "00000600" + "8005"), InstanceNpcsPoe2.QuestRewardWindow(0x600, 5, flag: true));
    }

    [Fact]
    public void An_offer_of_several_items_opens_the_reward_window_and_the_pick_gives_that_item()
    {
        var session = Session([], [FinnType], window: true);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        var opened = session.Handle(Option(17), 4);

        Assert.Contains(InstanceNpcsPoe2.QuestRewardWindow(InstanceNpcsPoe2.RewardInventoryId, 5), opened);
        Assert.Equal(2, session.RewardChoices.Count);
        Assert.DoesNotContain("OminousAltarsQuestRewardTaken", session.QuestFlags);
        Assert.Empty(session.MainInventory);

        uint sapphire = session.RewardChoices.Max();
        var claimed = session.Handle(CtrlBuy(sapphire), 5);

        Assert.Contains("OminousAltarsQuestRewardTaken", session.QuestFlags);
        Assert.Equal(Types[Sapphire].Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        Assert.Empty(session.RewardChoices);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0), claimed);      // the dialogue goes on (TalkGoesOn)
        Assert.Contains(InstanceNpcsPoe2.Talk(session.TalkingTo), claimed);
    }

    [Fact]
    public void Without_the_window_the_first_item_is_given_as_before()
    {
        var session = Session([], [FinnType]);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        var sent = session.Handle(Option(17), 4);

        Assert.DoesNotContain(sent, m => m[0] == 0 && m[1] == InstanceNpcsPoe2.QuestRewardWindowId);
        Assert.Equal(Types[Ruby].Hash, Assert.Single(session.MainInventory).Item.TypeHash);
    }

    [Fact]
    public void Screen_table_gives_the_respec_tree_and_the_currency_exchange()
    {
        Assert.Equal(((byte)0x41, 1u, 0u, 0u), Poe2Screens.Parse("triggerer.SendOpenScreen( CharacterPassiveTreeScreen, 1 );"));
        Assert.Equal(((byte)0x44, 0u, 0u, 0u), Poe2Screens.Parse("triggerer.SendOpenScreen( CurrencyExchangeWindow ); triggerer.FinishNPCChat();"));
        Assert.Equal((byte)0, Poe2Screens.Kinds["WaypointScreen"]);
        Assert.Equal((byte)1, Poe2Screens.Kinds["StashScreen"]);
        Assert.Equal((byte)2, Poe2Screens.Kinds["GuildStashScreen"]);
        Assert.Null(Poe2Screens.Parse("triggerer.FinishNPCChat();"));
    }

    [Fact]
    public void Respec_option_opens_the_passive_tree_in_refund_mode_only_with_the_switch()
    {
        var on = Session([], [HoodedType], screens: true);
        on.Handle(AreaGenerated, 0);
        Use(on, 0x1001);
        Assert.Contains(InstanceWaypointsPoe2.OpenUi(0x41, 1), on.Handle(Option(10), 4));

        var off = Session([], [HoodedType]);
        off.Handle(AreaGenerated, 0);
        Use(off, 0x1001);
        Assert.DoesNotContain(InstanceWaypointsPoe2.OpenUi(0x41, 1), off.Handle(Option(10), 4));
    }

    [Fact]
    public void Quest_object_types_serialise_with_their_ot_components()
    {
        foreach (var t in new[] { ObeliskType, StakeType(0), LeitisType, SummonType })
            Assert.True(ServerObjectPoe2.CanSerialize(t.Components), t.Id);
        Assert.True(ChestObjectPoe2.CanSerialize(LuteboxType.Components));
        Assert.NotEmpty(Poe2ServerObjects.Of(ObeliskType, 1, 1).Blob());
    }

    [Fact]
    public void Clicking_the_obelisks_opens_them_in_turn_and_drops_the_runes()
    {
        var session = Session([], [ObeliskType, ObeliskType]);
        session.Handle(AreaGenerated, 0);
        var first = Use(session, 0x1001);

        Assert.Contains("TreeOfSoulsRedValeObeliskSeen", session.QuestFlags);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);
        Assert.Equal(1, session.ServerObjects[0].State("quest_drop"));
        Assert.Single(session.GroundItems);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1001), first);      // changed in place: its .ot plays the change, not a creation

        Use(session, 0x1001, 5);                     // used already: nothing more
        Assert.Single(session.GroundItems);
        Use(session, 0x1002, 10);
        Assert.Contains("TreeOfSoulsRedValeObeliskSeenTwo", session.QuestFlags);
        Assert.Equal(2, session.ServerObjects[1].State("quest_drop"));
        Assert.Equal(2, session.GroundItems.Count);
    }

    // An obelisk with its fifteen soldiers kept back (monsters 0 to 14), a second one with fifteen more, and the third.
    static InstanceSessionPoe2 GuardedObelisks()
    {
        var level = new Poe2Monsters.LevelStats(5, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety("Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierOneHandSwordQuest", 386, MonsterObjectPoe2.BaseComponents,
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 11, ObjectSize: 2, MaxAgroRange: 105, AttackEffect: 7, AttackLevels: [[1, 1, 2]]);
        var attack = Poe2Monsters.AttackOf(v, level);
        Poe2Monster Soldier(int y) => new(v.Id, 386, 5, new MonsterObjectPoe2(210, y, 33, v.Components, SharedStates: v.SharedStates), v, level, attack)
            { Dormant = true, ObeliskSoldier = (210, y) };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100,
            itemTypes: Types, serverObjects: [.. new[] { 200, 204, 208 }.Select(y => Poe2ServerObjects.Of(ObeliskType, 210, y))], questFlags: [], quests: Quests,
            area: Poe2Areas.ById("G1_5"),
            monsters: [.. new[] { 200, 204 }.SelectMany(y => Enumerable.Range(0, InstanceSessionPoe2.ObeliskSoldiers).Select(_ => Soldier(y)))], random: new Random(3));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static void KillAwake(InstanceSessionPoe2 session, int from, int to, double now)
    {
        for (int k = from; k < to; k++)
            if (!session.IsDormant(k) && session.MonsterLife(k) > 0)
                _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [k, 5000, now])!).ToList();
    }

    // Both recorded fights (27 Dec 2026): five at 1.02 s, fifteen by 4.2 s, the artifact after the last death.
    [Fact]
    public void An_obelisk_calls_fifteen_soldiers_in_five_rings_and_opens_once_they_are_dead()
    {
        var session = GuardedObelisks();
        Use(session, session.ServerObjectId(0), 10);
        Assert.Contains(Poe2QuestObjects.ObeliskFlags[0], session.QuestFlags);
        Assert.Superset(new HashSet<string> { Poe2QuestTriggers.RunesSeen, Poe2QuestTriggers.ObeliskFightActive }, session.QuestFlags.ToHashSet());   // "Defeat the Monsters"
        Assert.Equal(1, session.ServerObjects[0].State("activate"));
        Assert.Equal(1, session.ServerObjects[0].State("unclickable"));
        Assert.Empty(session.GroundItems);
        int Awake() => Enumerable.Range(0, 15).Count(k => !session.IsDormant(k));

        double clicked = 10, first = 0, last = 0;
        for (double t = clicked; t < clicked + 12 && Awake() < 15; t += .02)
        {
            session.Tick(t);
            if (first == 0 && Awake() > 0) { first = t; Assert.Equal(5, Awake()); }
            if (Awake() == 15) last = t;
        }
        Assert.Equal(15, Awake());
        // The last of a call of k over d seconds comes at d * (k - 1) / k: 3.2 s in the fifth.
        Assert.InRange(last - first, 3.1, 3.3);
        Assert.All(Enumerable.Range(15, 15), k => Assert.True(session.IsDormant(k)));   // the other obelisk's stay back
        Assert.Empty(session.GroundItems);

        Use(session, session.ServerObjectId(0), last + 1);       // another click: nothing
        Assert.Equal(15, Awake());
        KillAwake(session, 0, 14, last + 2);
        session.Tick(last + 3);
        Assert.Empty(session.GroundItems);                       // one is left
        KillAwake(session, 14, 15, last + 4);
        session.Tick(last + 4.02);
        session.Tick(last + 4.3);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);
        Assert.DoesNotContain(Poe2QuestTriggers.ObeliskFightActive, session.QuestFlags);            // "Collect Runes of Power"
        Assert.Equal(1, session.ServerObjects[0].State("quest_drop"));
        Assert.Equal(Types[Poe2QuestObjects.Runes[0]].Hash, Assert.Single(session.GroundItems).Value.Item.TypeHash);
    }

    // The journal of the recorded visit: seen on the way to the first one, the runes counted in the vale only.
    [Fact]
    public void An_obelisk_is_seen_from_near_and_the_runes_count_in_the_vale_only()
    {
        var session = GuardedObelisks();
        Assert.DoesNotContain(Poe2QuestObjects.ObeliskFlags[0], session.QuestFlags);
        session.Tick(1);
        Assert.Contains(Poe2QuestObjects.ObeliskFlags[0], session.QuestFlags);
        Assert.DoesNotContain(Poe2QuestTriggers.RunesSeen, session.QuestFlags);

        string[] two = [Poe2QuestTriggers.RunesSeen, Poe2QuestTriggers.ObeliskFightActive, "TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2"];
        Assert.Equal([Poe2QuestTriggers.ObeliskFightActive, Poe2QuestTriggers.RunesSeen], Poe2QuestTriggers.RedValeEntered(two.ToHashSet(), "G1_town").Off);
        Assert.Equal([Poe2QuestTriggers.ObeliskFightActive], Poe2QuestTriggers.RedValeEntered(two.ToHashSet(), "G1_5").Off);
        Assert.Equal([Poe2QuestTriggers.RunesSeen], Poe2QuestTriggers.RedValeEntered(two.Skip(1).ToHashSet(), "G1_5").On);
        Assert.Empty(Poe2QuestTriggers.RedValeEntered(new HashSet<string>(), "G1_5").On);
    }

    [Fact]
    public void Two_obelisks_fought_at_once_give_different_runes()
    {
        var session = GuardedObelisks();
        Use(session, session.ServerObjectId(0), 10);
        Use(session, session.ServerObjectId(1), 11);
        Assert.Contains(Poe2QuestObjects.ObeliskFlags[1], session.QuestFlags);
        Use(session, session.ServerObjectId(2), 14.5);           // the last waits for them: it is the Rust King's
        Assert.Equal(0, session.ServerObjects[2].State("activate"));
        for (double t = 18; t < 28; t += .05) { session.Tick(t); KillAwake(session, 0, 30, t); }
        Assert.All(session.ServerObjects.Take(2), o => Assert.Equal(2, o.TransitionState));
        Assert.Equal(Poe2QuestObjects.Runes.Take(2).Select(r => Types[r].Hash).Order(),
            session.GroundItems.Values.Select(g => g.Item.TypeHash).Where(h => Poe2QuestObjects.Runes.Any(r => Types[r].Hash == h)).Order());     // (and what the soldiers dropped)
    }

    static readonly Poe2Bosses RustKingTable = Poe2Bosses.Parse($$"""
        {"bosses": [{"id":"{{Poe2QuestObjects.RustKing}}","row":278,"name":"The Rust King","areas":[{"area":"G1_5","level":5}],
          "bar":true,"lifeMultiplier":100,"damageMultiplier":100,
          "skills":[{"effect":200,"id":"RustKingMeleeClawSwipe","active":"melee","castMs":1000,"levels":[[1,900,950]]}]}]}
        """);

    // Three obelisks 4 cells apart (Click aims at the first one's cell), a Rust King kept back 20 cells beside each (monsters 0 to 2).
    static InstanceSessionPoe2 RedVale(params string[] flags)
    {
        var level = new Poe2Monsters.LevelStats(5, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(Poe2QuestObjects.RustKing, 278, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "pre_emerge_hidden", "dead"], AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 30,
            ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        var attack = Poe2Monsters.AttackOf(v, level);
        Poe2Monster King(int y) => new(v.Id, 278, 5, new MonsterObjectPoe2(230, y, 1000, v.Components, SharedStates: v.SharedStates,
            Skills: Poe2Bosses.SkillsFor(RustKingTable.Find(v.Id)!, 5, attack)), v, level, attack) { Dormant = true };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100,
            itemTypes: Types, serverObjects: [.. new[] { 200, 204, 208 }.Select(y => Poe2ServerObjects.Of(ObeliskType, 210, y))],
            questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_5"), monsters: [King(200), King(204), King(208)], random: new Random(3))
        { BossTable = RustKingTable };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(2, 0, 1)]
    [InlineData(1, 2, 0)]
    public void The_last_obelisk_calls_the_rust_king_beside_it_who_guards_the_final_rune(int first, int second, int last)
    {
        var session = RedVale();
        foreach (var (obelisk, at) in new[] { (first, 10.0), (second, 20.0) }) Use(session, session.ServerObjectId(obelisk), at);
        Assert.Equal(2, session.GroundItems.Count);
        Assert.All([0, 1, 2], k => Assert.True(session.IsDormant(k)));

        Use(session, session.ServerObjectId(last), 30);
        Assert.Equal([last], Enumerable.Range(0, 3).Where(k => !session.IsDormant(k)));
        Assert.Equal(2, session.GroundItems.Count);       // the rune waits
        Assert.Equal(1, session.ServerObjects[last].State("activate"));
        Use(session, session.ServerObjectId(last), 34);          // another click: nothing
        Assert.Equal(2, session.GroundItems.Count);
        Assert.Contains(Poe2QuestObjects.ObeliskFlags[2], session.QuestFlags);

        for (double t = 38; t < 60 && session.MonsterLife(last) > 0; t += .05)
        {
            session.Tick(t);
            _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [last, 5000, t])!).ToList();
        }
        Assert.Equal(0, session.MonsterLife(last));
        Assert.Contains(Poe2QuestObjects.RustKingSlain, session.QuestFlags);
        Assert.Equal(2, session.ServerObjects[last].TransitionState);
        Assert.Equal(3, session.GroundItems.Count);
        Assert.Equal(Poe2QuestObjects.Runes.Select(r => Types[r].Hash).Order(), session.GroundItems.Values.Select(g => g.Item.TypeHash).Order());
    }

    // The rune was left on the ground after his death: its obelisk gives it again without another fight.
    [Fact]
    public void A_slain_rust_king_does_not_come_back_for_the_rune_left_behind()
    {
        var session = RedVale("TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", Poe2QuestObjects.RustKingSlain);
        Use(session, session.ServerObjectId(2), 10);
        Assert.Single(session.GroundItems);
        Assert.All([0, 1, 2], k => Assert.True(session.IsDormant(k)));
    }

    [Fact]
    public void The_runes_are_seen_when_they_fall_and_una_knows_how_many_were_picked_up()
    {
        const string Seen = "TreeOfSoulsRedValeRunesSeen", Some = "TreeOfSoulsRedValeRunesPickedUp", All = "TreeOfSoulsRedValeAllRunesPickedUp";
        var session = Session([], [ObeliskType, ObeliskType, ObeliskType]);
        session.Handle(AreaGenerated, 0);
        Assert.DoesNotContain(Seen, session.QuestFlags);
        for (uint i = 0; i < 3; i++)
        {
            Use(session, 0x1001 + i, 20 * i);
            Assert.Contains(Seen, session.QuestFlags);
            Assert.Equal(i > 0, session.QuestFlags.Contains(Some));
            Use(session, Assert.Single(session.GroundItems).Key, 20 * i + 10);
            Assert.Empty(session.GroundItems);
            Assert.Contains(Some, session.QuestFlags);
            Assert.Equal(i == 2, session.QuestFlags.Contains(All));
        }
        // A save from before these flags.
        var saved = Session(["TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesPickedUp3"], []);
        Assert.Superset(new HashSet<string> { Some, All }, saved.QuestFlags.ToHashSet());
    }

    // The stash is the account's: another character of it left the artifact there.
    [Theory]
    [InlineData("00", false)]    // Ctrl + left click
    [InlineData("80", false)]    // Ctrl + right click: as much as fits
    [InlineData(null, false)]    // by the cursor
    [InlineData("00", true)]     // left over: this character's are forged
    [InlineData("80", true)]
    [InlineData(null, true)]
    public void An_artifact_out_of_the_stash_counts_as_picked_up(string? withdraw, bool forged)
    {
        const string Forged = "TreeOfSoulsRedValeRunesForged", Held = "TreeOfSoulsRedValeRunesPickedUp1", Some = "TreeOfSoulsRedValeRunesPickedUp";
        uint main = InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow), tab = InstanceStashPoe2.TabInventoryId(0);
        var session = Session(forged ? [Forged] : [], [ObeliskType], stash: [new(tab, 0, 0, Types[Poe2QuestObjects.Runes[0]].Hash, 1)]);
        session.Handle(AreaGenerated, 0);
        uint artifact = Assert.Single(session.StashTab(0)).Id;
        Assert.DoesNotContain(Held, session.QuestFlags);
        if (withdraw is null)
        {
            session.Handle(Convert.FromHexString($"003900{tab:X8}{artifact:X8}00000000FF0000"), 1);
            Assert.DoesNotContain(Held, session.QuestFlags);
            session.Handle(Convert.FromHexString($"003800{main:X8}000000000000000000FF0000"), 2);
        }
        else session.Handle(Convert.FromHexString($"0106000000{artifact:X8}{withdraw}A7CD"), 1);
        Assert.Single(session.MainInventory);
        Assert.Equal((!forged, !forged), (session.QuestFlags.Contains(Held), session.QuestFlags.Contains(Some)));
    }

    // Lifted out of the stash and still on the cursor when the player left, or in the backpack since before it was counted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_artifact_that_was_never_counted_counts_from_the_next_entry(bool onCursor)
    {
        const string Forged = "TreeOfSoulsRedValeRunesForged", Held = "TreeOfSoulsRedValeRunesPickedUp1", Some = "TreeOfSoulsRedValeRunesPickedUp";
        uint at = onCursor ? InstanceItemsPoe2.CursorInventoryId : InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
        GameServer.Core.Accounts.SavedItem[] items = [new(at, 0, 0, Types[Poe2QuestObjects.Runes[0]].Hash, 1)];
        IReadOnlyCollection<string>? saved = null;

        var session = Session([], [ObeliskType], items: items, onFlags: flags => saved = flags);
        Assert.Single(session.MainInventory);
        Assert.Superset(new HashSet<string> { Held, Some }, session.QuestFlags.ToHashSet());
        Assert.Superset(new HashSet<string> { Held, Some }, saved!.ToHashSet());
        Assert.Equal(2, session.ServerObjects[0].TransitionState);          // its obelisk is open

        Assert.DoesNotContain(Held, Session([Forged], [], items: items).QuestFlags);
        uint tab = InstanceStashPoe2.TabInventoryId(0);
        Assert.DoesNotContain(Held, Session([], [], stash: [items[0] with { InventoryId = tab }]).QuestFlags);   // still in the stash
    }

    // The smithing tools have no used flag: their hand-in is CraftingBenchToolsUsed. Held again, Renly's option stayed open for good.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tools_that_Renly_has_had_already_are_not_held_again(bool fromStash)
    {
        const string Held = "CraftingBenchToolsHeld";
        GameServer.Core.Accounts.SavedItem[] tools = [new(fromStash ? InstanceStashPoe2.TabInventoryId(0)
            : InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow), 0, 0, Types[Poe2QuestObjects.BenchTools].Hash, 1)];
        InstanceSessionPoe2 With(params string[] flags)
        {
            var session = Session(flags, [], items: fromStash ? null : tools, stash: fromStash ? tools : null, area: "G1_2");
            session.Handle(AreaGenerated, 0);
            if (fromStash) session.Handle(Convert.FromHexString($"0106000000{Assert.Single(session.StashTab(0)).Id:X8}00A7CD"), 1);
            Assert.Single(session.MainInventory);
            return session;
        }

        Assert.Contains(Held, With().QuestFlags);
        Assert.DoesNotContain(Held, With(Poe2Benches.ToolsUsed).QuestFlags);

        // Laid down outside a town and picked up again.
        InstanceSessionPoe2 PickedUpAgain(params string[] flags)
        {
            var session = With(flags);
            uint main = InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
            session.Handle(Convert.FromHexString($"003900{main:X8}{Assert.Single(session.MainInventory).Id:X8}00000000FF0000"), 2);
            session.Handle(Convert.FromHexString("002B00"), 2);
            Assert.Empty(session.MainInventory);
            Assert.DoesNotContain(Held, session.QuestFlags);
            Use(session, Assert.Single(session.GroundItems).Key, 3);
            Assert.Single(session.MainInventory);
            return session;
        }
        Assert.Contains(Held, PickedUpAgain().QuestFlags);
        Assert.DoesNotContain(Held, PickedUpAgain(Poe2Benches.ToolsUsed).QuestFlags);
    }

    [Fact]
    public void Obelisks_whose_artifact_was_picked_up_are_created_open()
    {
        var session = Session(["TreeOfSoulsRedValeObeliskSeen", "TreeOfSoulsRedValeRunesPickedUp1"], [ObeliskType, ObeliskType]);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);
        Assert.Equal(1, session.ServerObjects[1].TransitionState);
    }

    [Fact]
    public void An_artifact_left_behind_comes_out_of_an_obelisk_again_and_only_once()
    {
        var first = Session([], [ObeliskType, ObeliskType, ObeliskType]);
        first.Handle(AreaGenerated, 0);
        for (uint i = 0; i < 3; i++) Use(first, 0x1001 + i, 5 * i);
        Assert.Equal(3, first.GroundItems.Count);
        Assert.Superset(Poe2QuestObjects.ObeliskFlags.ToHashSet(), first.QuestFlags.ToHashSet());

        // The second was picked up, the area left: the other two are to be had again.
        var again = Session([.. first.QuestFlags, "TreeOfSoulsRedValeRunesPickedUp2"], [ObeliskType, ObeliskType, ObeliskType]);
        Assert.Equal([2, 1, 1], again.ServerObjects.Select(o => (int)o.TransitionState));
        again.Handle(AreaGenerated, 0);
        Use(again, 0x1002);
        Use(again, 0x1002, 5);                       // the same one: nothing more
        Assert.Equal(Types[Poe2QuestObjects.Runes[0]].Hash, Assert.Single(again.GroundItems.Values).Item.TypeHash);
        Use(again, 0x1003, 10);
        Assert.Equal([Types[Poe2QuestObjects.Runes[0]].Hash, Types[Poe2QuestObjects.Runes[2]].Hash],
            again.GroundItems.Values.Select(g => g.Item.TypeHash).Order());

        // Handed to Renly: no more of them.
        Assert.All(Session(["TreeOfSoulsRedValeRunesForged"], [ObeliskType, ObeliskType, ObeliskType]).ServerObjects,
            o => Assert.Equal(2, o.TransitionState));
    }

    [Fact]
    public void The_three_rune_stakes_release_the_hooded_one()
    {
        var none = Session([], [StakeType(0)]);
        none.Handle(AreaGenerated, 0);
        Use(none, 0x1001);
        Assert.DoesNotContain(Poe2QuestObjects.SpikedFlags[0], none.QuestFlags);

        var session = Session(["TreeOfSoulsRunesTakenFromRenly"], [StakeType(0), StakeType(1), StakeType(2)]);
        Assert.All(session.ServerObjects, o => Assert.Equal(1, o.State("ready")));
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        Use(session, 0x1002, 5);
        Assert.Contains(Poe2QuestObjects.SpikedFlags[1], session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[0].State("stabbed"));
        Assert.DoesNotContain("TreeOfSoulsMentorReleased", session.QuestFlags);
        // Official, 28 Dec, 1.0.1 (once): released 4.1 s after the last stake, the way open 0.8 s later.
        Use(session, 0x1003, 10);
        Assert.Contains(Poe2QuestObjects.SpikedFlags[2], session.QuestFlags);
        double stabbed = Enumerable.Range(0, 2000).Select(i => 10 + i * .01).First(t => { session.Tick(t); return session.QuestFlags.Contains("TreeOfSoulsMentorReleased"); });
        Assert.DoesNotContain("UnaWalkUnblock", session.QuestFlags);
        session.Tick(stabbed + .75);
        Assert.DoesNotContain("UnaWalkUnblock", session.QuestFlags);
        session.Tick(stabbed + .85);
        Assert.Contains("UnaWalkUnblock", session.QuestFlags);

        // Gone before the release: it is over at the next entry.
        var back = Session(["TreeOfSoulsRunesTakenFromRenly", .. Poe2QuestObjects.SpikedFlags], [StakeType(0), StakeType(1), StakeType(2)]);
        Assert.Contains("TreeOfSoulsMentorReleased", back.QuestFlags);
        Assert.Contains("UnaWalkUnblock", back.QuestFlags);
    }

    // Official, 28 Dec, 1.0.1 (once): the tools lay by Renly's toolbox and were there before the Blacksmith's Chest was opened, which
    // gave a rune and an orb, each with its own flag.
    [Fact]
    public void Renlys_tools_lie_by_his_toolbox()
    {
        var triggers = Poe2QuestObjects.ToolsTriggers([new Poe2Areas.PlacedObject(Poe2QuestObjects.ToolsPlace, null, null, 230, 200, 0)]).ToList();
        Assert.Single(triggers);
        var session = Session([], [], triggers: triggers);
        session.Handle(AreaGenerated, 0);
        session.Tick(1);
        Assert.Equal(Types[Poe2QuestObjects.BenchTools].Hash, Assert.Single(session.GroundItems).Value.Item.TypeHash);
        var had = Session(["CraftingBenchToolsHeld"], [], triggers: triggers);
        had.Handle(AreaGenerated, 0);
        had.Tick(1);
        Assert.Empty(had.GroundItems);
        Assert.Null(Poe2QuestObjects.Chests[Poe2QuestObjects.BlacksmithChest].Drop);
        Assert.Equal(["OghamVillageSoulCorePickedUp", "OghamVillageArtificerOrbPickedUp"], Poe2GemRewards.Items.Where(r => r.Source == Poe2QuestObjects.BlacksmithChest).Select(r => r.Flag));
    }

    [Fact]
    public void The_grim_tangle_summon_point_brings_una()
    {
        var session = Session([Poe2QuestObjects.GrimTangleSummonFlag], [SummonType, UnaGrimTangleType]);
        Assert.Equal(0, session.ServerObjects[1].State("spawned"));
        var entered = session.Handle(AreaGenerated, 0);
        // Not there before the click (before, she stood at the point from the area's start in spawned 0).
        Assert.DoesNotContain(InstanceProtocolPoe2.CreateObject(0x1002, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.UnaGrimTangle),
            session.ServerObjects[1].Blob()), entered);
        var summoned = Use(session, 0x1001);

        Assert.Contains("UnaGrimTangleSummonAllySummoned", session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[0].State("activated"));
        Assert.Contains(StatesSent(session, 0), summoned);                       // the portal, in place
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1001), summoned);
        Assert.Equal(0, session.ServerObjects[1].State("spawned"));             // portal_exit_01
        Assert.Contains(InstanceProtocolPoe2.CreateObject(0x1002, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.UnaGrimTangle),
            session.ServerObjects[1].Blob()), summoned);
        var shown = session.Tick(3 + Poe2QuestObjects.UnaPortalExitMs / 1000.0).ToList();   // the clip's end
        Assert.Equal(1, session.ServerObjects[1].State("spawned"));
        Assert.Contains(StatesSent(session, 1), shown);
    }

    // Monsters/NPC/UnaGrimTangleSummon.ot's states and her option 0 (NPCTalk "Fey Spirits": the song), whose script
    // sends her StateMachine in place (DirtyStateMachine()).
    static readonly Poe2ServerObjects.ObjectType UnaGrimTangleType = new(Poe2QuestObjects.UnaGrimTangle, NpcComponents, null,
        [State("spawned", 0), State("sing", 0)],
        [[.. State("sing", 1), System.Text.Json.JsonSerializer.SerializeToElement("UnaGrimTangleOpenRoots")]],
        Talk:
        [
            new(0, "Quests", Requires: [Poe2QuestObjects.GrimTangleSummonFlag], Excludes: ["UnaGrimTangleOpenRoots"],
                Start: ["UnaGrimTangleOpenRoots"], Finish: "UnaGrimTangleOpenRoots",
                Script: "Delay( 2.0, {ForEachOfType( \"Metadata/QuestObjects/Four_Act1/GrimTangleRoots\", (){ DirtyStateMachine(); } );});\r\nDirtyStateMachine();\r\ntriggerer.FinishNPCChat();\r\ntriggerer.Delay( 8.0, {SetQuestFlag(GrimTangleRootsUnblocked);});",
                Voiced: true),
        ],
        NpcRow: 288);

    [Fact]
    public void The_grim_tangle_una_sings_in_place_when_her_option_says_dirty_state_machine()
    {
        var session = Session([Poe2QuestObjects.GrimTangleSummonFlag, "UnaGrimTangleSummonAllySummoned"], [SummonType, UnaGrimTangleType]);
        Assert.Equal(1, session.ServerObjects[1].State("spawned"));             // summoned on an earlier entry
        Assert.Contains("UnaGrimTangleOpenRoots", session.ServerObjects[1].DirtyFlags);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1002);
        session.Handle(Option(0), 4);
        var sung = session.Handle(Convert.FromHexString("00A400"), 10);          // Continue: FinishNPCChat, the flags
        Assert.Contains("UnaGrimTangleOpenRoots", session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[1].State("sing"));
        Assert.Contains(StatesSent(session, 1), sung);                          // on_state_sing_1: sing_01, the song
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1002), sung);
    }

    [Fact]
    public void The_roots_open_eight_seconds_after_una_began_to_sing()
    {
        var session = Session([Poe2QuestObjects.GrimTangleSummonFlag, "UnaGrimTangleSummonAllySummoned"], [SummonType, UnaGrimTangleType]);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1002);
        session.Handle(Option(0), 4);
        session.Handle(Convert.FromHexString("00A400"), 10);
        session.Tick(17.9);
        Assert.Contains("UnaGrimTangleOpenRoots", session.QuestFlags);
        Assert.DoesNotContain("GrimTangleRootsUnblocked", session.QuestFlags);
        session.Tick(18);
        Assert.Contains("GrimTangleRootsUnblocked", session.QuestFlags);
    }

    [Fact]
    public void The_song_s_delay_waits_while_the_client_is_paused()
    {
        var session = Session([Poe2QuestObjects.GrimTangleSummonFlag, "UnaGrimTangleSummonAllySummoned"], [SummonType, UnaGrimTangleType]);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1002);
        session.Handle(Option(0), 4);
        session.Handle(Convert.FromHexString("00A400"), 10);
        session.Handle(Convert.FromHexString("01FF0001"), 12);
        session.Tick(30);
        session.Handle(Convert.FromHexString("01FF0000"), 40);      // 28 s paused
        session.Tick(45.9);
        Assert.DoesNotContain("GrimTangleRootsUnblocked", session.QuestFlags);
        session.Tick(46);
        Assert.Contains("GrimTangleRootsUnblocked", session.QuestFlags);
    }

    [Fact]
    public void A_player_who_left_during_the_song_finds_the_roots_open()
    {
        // Her option does not come again (Excludes UnaGrimTangleOpenRoots), so the flag must.
        IReadOnlyCollection<string>? saved = null;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), quests: Quests, area: Poe2Areas.ById("G1_town"),
            serverObjects: [Poe2ServerObjects.Of(UnaGrimTangleType, 210, 200)], questFlags: ["UnaGrimTangleOpenRoots"], onQuestFlags: f => saved = f);
        Assert.Contains("GrimTangleRootsUnblocked", session.QuestFlags);
        Assert.Contains("GrimTangleRootsUnblocked", saved!);
        Assert.DoesNotContain("GrimTangleRootsUnblocked", Session([], [SummonType, UnaGrimTangleType]).QuestFlags);
    }

    [Fact]
    public void Dirty_calls_on_the_npc_itself_send_in_place()
    {
        Assert.True(Poe2QuestTriggers.DirtyScript("DirtyTransition();"));
        Assert.True(Poe2QuestTriggers.DirtyScript("triggerer.FinishNPCChat(); triggerer.SetQuestFlag( X ); DirtyTransition();"));
        Assert.True(Poe2QuestTriggers.DirtyScript("DirtyStateMachine();\r\ntriggerer.FinishNPCChat();"));
        Assert.False(Poe2QuestTriggers.DirtyScript("globals.craftingbench.DirtyTransition(); triggerer.FinishNPCChat();"));
        Assert.False(Poe2QuestTriggers.DirtyScript("Delay( 2.0, {ForEachOfType( \"Metadata/QuestObjects/Four_Act1/GrimTangleRoots\", (){ DirtyStateMachine(); } );});"));
        Assert.False(Poe2QuestTriggers.DirtyScript("triggerer.FinishNPCChat();"));
        Assert.False(Poe2QuestTriggers.DirtyScript(null));
    }

    [Fact]
    public void Use_ring_convulses_una_and_the_hooded_one_in_place()
    {
        static System.Text.Json.JsonElement[] Rule(string state, int value, string flag) =>
            [.. State(state, value), System.Text.Json.JsonSerializer.SerializeToElement(flag)];
        var una = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act1/UnaHoodedOneInjured", NpcComponents, null,
            [State("visible", 1), State("hide", 0), State("convulse", 0)], [Rule("convulse", 1, "UnaRingAnimationPlayed")],
            Talk: [new(2, "Quests", Requires: ["RingOfTheCountUsed"], Excludes: ["UnaRingAnimationPlayed"], Start: ["UnaRingAnimationPlayed"],
                Finish: "UnaRingAnimationPlayed", Script: "DirtyStateMachine();\r\ntriggerer.FinishNPCChat();")], NpcRow: 289);
        var hooded = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act1/HoodedMentorInjured", NpcComponents, null,
            [State("visible", 1), State("hide", 0), State("convulse", 0)], [Rule("convulse", 1, "UnaRingAnimationPlayed")], NpcRow: 281);
        var session = Session(["RingOfTheCountUsed"], [una, hooded]);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        var sent = session.Handle(Option(2), 4);
        Assert.Equal((1, 1), (session.ServerObjects[0].State("convulse"), session.ServerObjects[1].State("convulse")));
        Assert.Contains(StatesSent(session, 0), sent);   // on_state_convulse_1: her convulse_01 and his
        Assert.Contains(StatesSent(session, 1), sent);
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(0x1001)) || m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(0x1002)));
    }

    [Fact]
    public void Leitis_leaves_through_her_portal_in_place()
    {
        var leitis = LeitisType with
        {
            Talk = [new(1, "Quests", Requires: ["ExecutionerFemaleNPCIntroduction"], Start: ["ExecutionerFemaleNPCReturnToClearfell"],
                Finish: "ExecutionerFemaleNPCReturnToClearfell",
                Script: "triggerer.FinishNPCChat(); triggerer.SetQuestFlag( ExecutionerFemaleNPCReturnToClearfell ); DirtyTransition();", Voiced: true)],
        };
        var session = Session(["ExecutionerSlain", "ExecutionerFemaleNPCIntroduction"], [leitis]);
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        session.Handle(Option(1), 4);
        var left = session.Handle(Convert.FromHexString("00A400"), 10);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);
        // on_transition: portal_enter_02, then hidden (create_transitioned would only hide her).
        Assert.Contains(InstanceProgressionPoe2.ComponentUpdate(0x1001, (byte)session.ServerObjects[0].ComponentIndex("Transitionable"), [2]), left);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1001), left);
    }

    [Fact]
    public void Una_waits_at_the_grim_tangle_summon_point()
    {
        Poe2Areas.PlacedObject[] objects = [new(Poe2QuestObjects.SummonAllyGrimTangle, null, null, 418, 292, 0.5f)];
        Assert.Equal((Poe2QuestObjects.UnaGrimTangle, 418, 292, 0.5f),
            Poe2QuestObjects.SummonedAllies(objects).Select(o => (o.Type, o.X, o.Y, o.Rotation)).Single());
        // Her serialisation_start_flag keeps her from a character without it.
        var una = Poe2ServerObjects.Of(UnaGrimTangleType with { BaseEvents = new(Poe2QuestObjects.GrimTangleSummonFlag) }, 418, 292);
        Assert.True(una.AwaitsSummon);
        Assert.False((una with { AwaitsSummon = false }).Present(new HashSet<string>()));
        Assert.True((una with { AwaitsSummon = false }).Present(new HashSet<string> { Poe2QuestObjects.GrimTangleSummonFlag }));
    }

    // quest-objects.json's Tree of Souls rows (quest_objects.py, build 26744644): the 1_4 summon point and the Una it
    // summons (NPCs row 286 under its Id, Monsters/NPC/UnaTreeSummon.ot's components, one shared timer), with her
    // NPCTalk rows 151 ("The Hooded One", Gossip) and 152 ("Gather the Runes", Quests, FinishNPCChat).
    static readonly Poe2ServerObjects.ObjectType TreeSummonType = new(Poe2QuestObjects.SummonAllyTree,
        ["Positioned", "InteractionAction", "Animated", "StateMachine", "MinimapIcon", "BaseEvents"], null,
        [State("activated", 0), State("visible", 1)],
        [[.. State("visible", 0), System.Text.Json.JsonSerializer.SerializeToElement("TreeOfSoulsMentorReleased")]]);

    static readonly Poe2ServerObjects.ObjectType UnaTreeType = new(Poe2QuestObjects.UnaTree,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine", "Pathfinding", "Stats"],
        "Metadata/NPC/Four_Act1/UnaTreeSummon.ao",
        [State("spawned", 0), State("walk", 0), State("visible", 1), State("usethespikes", 0), State("spikesused", 0)],
        Talk:
        [
            new(0, "Gossip", Excludes: ["TreeOfSoulsMentorReleased"], Start: ["UnaTreeIntroSeen"], Finish: "UnaTreeIntroSeen"),
            new(1, "Quests", Excludes: ["TreeOfSoulsRedValeAllRunesPickedUp", "TreeOfSoulsRedValeRunesForged"],
                Start: ["UnaTreeQuestGiveSeen"], Finish: "UnaTreeQuestGiveSeen", Script: "triggerer.FinishNPCChat();"),
        ],
        NpcRow: 286, TalkFrom: Poe2QuestObjects.UnaTree, Ot: "Metadata/Monsters/NPC/UnaTreeSummon", SharedTimers: 1);

    [Fact]
    public void The_tree_of_souls_summon_point_brings_una_with_the_tree_talk()
    {
        var session = Session([], [TreeSummonType, UnaTreeType]);
        var entered = session.Handle(AreaGenerated, 0);
        uint una = 0x1002;
        Assert.DoesNotContain(InstanceProtocolPoe2.CreateObject(una, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.UnaTree),
            session.ServerObjects[1].Blob()), entered);
        Assert.Contains(InstanceProtocolPoe2.CreateObject(0x1001, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.SummonAllyTree),
            session.ServerObjects[0].Blob()), entered);
        Assert.Empty(Use(session, una));         // not there yet: no talk

        var summoned = Use(session, 0x1001, 5);
        Assert.Contains(Poe2QuestObjects.UnaTreeSummoned, session.QuestFlags);
        Assert.Equal(1, session.ServerObjects[0].State("activated"));
        Assert.Contains(StatesSent(session, 0), summoned);                       // on_state_activated_1: the portal
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1001), summoned);
        Assert.Equal(0, session.ServerObjects[1].State("spawned"));             // portal_exit_01
        Assert.Contains(InstanceProtocolPoe2.CreateObject(una, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.UnaTree),
            session.ServerObjects[1].Blob()), summoned);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(una), summoned);
        var shown = session.Tick(8 + Poe2QuestObjects.UnaPortalExitMs / 1000.0).ToList();
        Assert.Equal(1, session.ServerObjects[1].State("spawned"));
        Assert.Contains(StatesSent(session, 1), shown);

        Assert.Contains(InstanceNpcsPoe2.Talk(una), Use(session, una, 10));
        Assert.Contains(InstanceNpcsPoe2.Talk(una, 0), session.Handle(Option(0), 14));   // "The Hooded One"
        session.Handle(Convert.FromHexString("00A400"), 15);
        Assert.Contains("UnaTreeIntroSeen", session.QuestFlags);
        session.Handle(Option(1), 16);                                                     // "Gather the Runes"
        Assert.Contains("UnaTreeQuestGiveSeen", session.QuestFlags);
    }

    [Fact]
    public void The_tree_una_is_there_on_entry_once_summoned_and_writes_her_shared_timer()
    {
        var session = Session([Poe2QuestObjects.UnaTreeSummoned], [TreeSummonType, UnaTreeType]);
        var una = session.ServerObjects[1];
        Assert.Contains(InstanceProtocolPoe2.CreateObject(0x1002, InstanceEntities.ObjectTypeHash(Poe2QuestObjects.UnaTree), una.Blob()),
            session.Handle(AreaGenerated, 0));
        Assert.Equal(1, una.State("spawned"));
        Assert.Equal(1, session.ServerObjects[0].State("activated"));
        // StateMachine: 5 states, 1 timer, 5 × (compact value, 0x02), then the timer's u32 0 and u8 0; then Pathfinding
        // (none), Stats (7 bytes) and the tasks byte.
        Assert.Equal(Convert.FromHexString("0501" + "0102" + "0002" + "0102" + "0002" + "0002" + "00000000" + "00"),
            una.StateMachineData());
    }

    [Fact]
    public void The_tree_una_stands_at_the_summon_point()
    {
        Poe2Areas.PlacedObject[] objects = [new(Poe2QuestObjects.SummonAllyTree, null, null, 1255, 539, 2.14f)];
        var una = Poe2QuestObjects.SummonedAllies(objects).Single();
        Assert.Equal((Poe2QuestObjects.UnaTree, 1255, 539, 2.14f), (una.Type, una.X, una.Y, una.Rotation));
        Assert.Empty(Poe2QuestObjects.SummonedAllies([]));
    }

    [Fact]
    public void The_tree_una_says_her_lines_and_walks_to_the_kneeling_una_in_place()
    {
        var una = UnaTreeType with
        {
            QuestFlagStates =
            [
                [.. State("visible", 0), System.Text.Json.JsonSerializer.SerializeToElement("TreeOfSoulsReturnToUnaInClearfell")],
                [.. State("spikesused", 1), System.Text.Json.JsonSerializer.SerializeToElement("TreeOfSoulsRuneSpiked")],
                [.. State("walk", 1), System.Text.Json.JsonSerializer.SerializeToElement("TreeOfSoulsMentorReleased")],
            ],
        };
        var session = Session([Poe2QuestObjects.UnaTreeSummoned, "TreeOfSoulsRunesTakenFromRenly"],
            [TreeSummonType, una, StakeType(0), StakeType(1), StakeType(2)]);
        session.Handle(AreaGenerated, 0);
        var first = Use(session, 0x1003);
        // on_state_spikesused_1: "Good. Now the others!" (UnaTreeKeepGoing); created again she would not say it.
        Assert.Equal(1, session.ServerObjects[1].State("spikesused"));
        Assert.Contains(StatesSent(session, 1), first);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1002), first);
        Use(session, 0x1004, 5);
        List<byte[]> released = [.. Use(session, 0x1005, 10), .. session.Tick(18)];   // 4.1 s after the last stake (TreeTimes)
        // on_state_walk_1: UnaNewWildMentorReleased and her walk to the kneeling Una.
        Assert.Equal(1, session.ServerObjects[1].State("walk"));
        Assert.Contains(StatesSent(session, 1), released);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(0x1002), released);
    }

    [Fact]
    public void The_tree_unas_place_is_free_once_she_has_walked_away()
    {
        const string Free = "UnaWalkUnblock";
        var una = UnaTreeType with { Blocking = new(4, Unblock: Free) };   // quest-objects.json's "blocking"
        InstanceSessionPoe2 At(params string[] flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(StakeType(0), 210, 200), Poe2ServerObjects.Of(StakeType(1), 211, 200), Poe2ServerObjects.Of(StakeType(2), 212, 200),
                Poe2ServerObjects.Of(TreeSummonType, 240, 200), Poe2ServerObjects.Of(una, 240, 200)],
            questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_4"));

        var session = At(Poe2QuestObjects.UnaTreeSummoned, "TreeOfSoulsRunesTakenFromRenly");
        session.Handle(AreaGenerated, 0);
        Use(session, 0x1001);
        Use(session, 0x1002, 5);
        Assert.True(session.QuestBlocked(240, 200));
        Assert.DoesNotContain(Free, session.QuestFlags);
        Use(session, 0x1003, 10);
        session.Tick(20);
        Assert.Contains(Free, session.QuestFlags);
        Assert.False(session.QuestBlocked(240, 200));

        // A save from before: free from the entry on.
        Assert.False(At(Poe2QuestObjects.UnaTreeSummoned, "TreeOfSoulsMentorReleased").QuestBlocked(240, 200));
    }

    [Fact]
    public void Leitis_is_released_after_the_executioner_and_leaves_with_her_return_flag()
    {
        var o = Poe2ServerObjects.Of(LeitisType, 0, 0);
        Assert.Equal(0, o.ForFlags(new HashSet<string>()).State("released"));
        Assert.Equal(3, o.ForFlags(new HashSet<string> { "ExecutionerSlain" }).State("released"));
        Assert.Equal(1, o.ForFlags(new HashSet<string> { "ExecutionerSlain" }).TransitionState);
        Assert.Equal(2, o.ForFlags(new HashSet<string> { "ExecutionerFemaleNPCReturnToClearfell" }).TransitionState);
    }

    [Fact]
    public void The_lute_box_gives_the_lute_once_and_is_created_open_afterwards()
    {
        var box = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string>(), new Random(1));
        Assert.False(box.Opened);
        Assert.True(Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string> { "UnaLuteQuestHaveLute" }, new Random(1)).Opened);

        var session = Session([], [], [box]);
        session.Handle(AreaGenerated, 0);
        Use(session, session.ChestId(0));

        Assert.Contains("UnaLuteSeenLute", session.QuestFlags);
        Assert.Equal(Types[Lute].Hash, Assert.Single(session.GroundItems.Values).Item.TypeHash);
    }

    [Fact]
    public void A_lute_left_on_the_ground_is_in_the_box_again_and_a_held_one_is_not()
    {
        ChestObjectPoe2 Box(params string[] flags) => Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, flags.ToHashSet(), new Random(1));
        IReadOnlyList<int> opened = [];
        var first = Session([], [], [Box()], onChests: l => opened = l);
        first.Handle(AreaGenerated, 0);
        Use(first, first.ChestId(0));
        Assert.Equal([0], opened);
        Use(first, first.ChestId(0), 5);
        Assert.Single(first.GroundItems);
        Assert.Empty(first.TakeGroundItems());       // the box gives it again

        // The same instance again without the lute: closed, and one lute.
        var again = Session(first.QuestFlags, [], [Box([.. first.QuestFlags])], opened: opened);
        Assert.False(again.Chests[0].Opened);
        again.Handle(AreaGenerated, 0);
        Use(again, again.ChestId(0));
        Use(again, again.ChestId(0), 5);
        Assert.Single(again.GroundItems);

        foreach (string had in new[] { "UnaLuteQuestHaveLute", "UnaLuteQuestDeliveredLute" })
        {
            var with = Session(["UnaLuteSeenLute", had], [], [Box("UnaLuteSeenLute", had)], opened: opened);
            Assert.True(with.Chests[0].Opened);
            with.Handle(AreaGenerated, 0);
            Use(with, with.ChestId(0));
            Assert.Empty(with.GroundItems);
        }
    }

    // An artifact kept on the ground would leave an obelisk too many, and the last one would not call the Rust King.
    [Fact]
    public void What_its_source_gives_again_is_not_kept_on_the_ground_and_other_quest_items_are()
    {
        var obelisks = Session([], [ObeliskType, ObeliskType]);
        obelisks.Handle(AreaGenerated, 0);
        Use(obelisks, 0x1001);
        Assert.Single(obelisks.GroundItems);
        Assert.Empty(obelisks.TakeGroundItems());

        var camp = Session([], []);                  // no box and no obelisk here: a dropped one is not given again
        camp.Handle(AreaGenerated, 0);
        foreach (string id in new[] { Lute, Poe2QuestObjects.Runes[0] }) camp.LayDown(Poe2Items.Create(Types[id], 1), 230, 230);
        Assert.Equal([Types[Lute].Hash, Types[Poe2QuestObjects.Runes[0]].Hash], camp.TakeGroundItems().Select(g => g.Item.TypeHash));
    }

    [Fact]
    public void A_quest_chest_closed_again_gives_its_item_without_its_other_loot()
    {
        var box = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string>(), new Random(1)) with { NoLoot = false };
        var other = box with { GridX = 215, QuestDrop = null, QuestFlags = [], NoLoot = true };
        IReadOnlyList<int> opened = [];
        var session = Session(["UnaLuteSeenLute"], [], [box, other], opened: [0], onChests: l => opened = l);
        Assert.True(session.Chests[0].NoLoot);
        session.Handle(AreaGenerated, 0);
        Use(session, session.ChestId(1));            // the caller's list keeps the first one
        Assert.Equal([0, 1], opened);
        Use(session, session.ChestId(0), 5);
        Assert.Equal(Types[Lute].Hash, Assert.Single(session.GroundItems.Values).Item.TypeHash);
    }

    [Fact]
    public void A_dropped_quest_item_is_no_longer_held_until_it_is_picked_up()
    {
        var box = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string> { "UnaLuteQuestHaveLute" }, new Random(1));
        var session = Session(["UnaLuteSeenLute", "UnaLuteQuestHaveLute"], [], [box], area: "G1_2", items: [new(1, 0, 0, Types[Lute].Hash, 1)]);
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString("002A00" + "00000001" + session.MainInventory.Single().Id.ToString("X8") + "000000"), 0);
        var sent = session.Handle(Convert.FromHexString("002B00"), 1);
        Assert.DoesNotContain("UnaLuteQuestHaveLute", session.QuestFlags);
        Assert.Contains(InstanceQuestsPoe2.PlayerQuestFlags(session.PlayerId, Quests.FlagRows(session.QuestFlags)), sent);
        Use(session, session.ChestId(0), 2);         // still on the ground: no second one
        uint lying = Assert.Single(session.GroundItems).Key;

        Use(session, lying, 10);
        Assert.Empty(session.GroundItems);
        Assert.Contains("UnaLuteQuestHaveLute", session.QuestFlags);
    }

    [Fact]
    public void A_quest_object_that_cannot_be_created_is_named_with_the_reason()
    {
        var withPreload = SummonType with { Components = [.. SummonType.Components, "Preload"] };
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase) { [withPreload.Id] = withPreload };
        string[] placed = [withPreload.Id, withPreload.Id, Poe2QuestObjects.Leitis, "Metadata/NPC/Four_Act1/Finn"];
        var missing = Poe2QuestObjects.NotCreated(placed, types).ToList();
        Assert.Equal([withPreload.Id, Poe2QuestObjects.Leitis], missing.Select(m => m.Type));
        Assert.Contains("baseEvents", missing[0].Reason);
        types[withPreload.Id] = withPreload with { BaseEvents = new(null) };
        Assert.Equal([Poe2QuestObjects.Leitis], Poe2QuestObjects.NotCreated(placed, types).Select(m => m.Type));
    }

    [Fact]
    public void The_lute_box_opens_with_its_animation_and_its_open_state_follows_the_delivered_lute()
    {
        // Lutebox.ot: per_player_quest_flag_state_open_1 = UnaLuteQuestDeliveredLute; on_or_create_state_open_1 jumps to
        // the end of the open clip. The opening is the Chest's 0x1e4 alone: open stays 0, no StateMachine update.
        var box = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string>(), new Random(1));
        Assert.Equal([("open", 1, "UnaLuteQuestDeliveredLute")], box.StateRules);   // chests.json without "questFlagStates"
        var sent = InstanceSessionPoe2.ChestOpenedMessages(0x1001, box, box.Open(), 0x1000).ToList();
        Assert.Equal([ChestObjectPoe2.OpenedMessage(0x1001, 0x1000)], sent);
        Assert.Equal(0, box.Open().States.Single().Value);

        // Held, not delivered: opened (bit 0), open 0. Delivered: open 1 (shown open, untargetable).
        var held = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string> { "UnaLuteQuestHaveLute" }, new Random(1));
        Assert.Equal((true, 0), (held.Opened, held.States.Single().Value));
        var delivered = Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, new HashSet<string> { "UnaLuteQuestDeliveredLute" }, new Random(1));
        Assert.Equal((true, 1), (delivered.Opened, delivered.States.Single().Value));

        // A chests.json with the rules (chests.py since 2026-12-03) gives the same; the camp chest's checkpoint state still
        // opens with it.
        var written = LuteboxType with { QuestFlagStates = [[.. State("open", 1), System.Text.Json.JsonSerializer.SerializeToElement("UnaLuteQuestDeliveredLute")]] };
        Assert.Equal([("open", 1, "UnaLuteQuestDeliveredLute")], written.Rules);
        var campsite = Poe2Chests.Of(new Poe2Chests.ChestType("Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest",
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction", "StateMachine"],
            SharedStates: [State("open", 0)]), 0, 0);
        Assert.Equal(1, campsite.Open().States.Single().Value);
    }

    [Fact]
    public void Near_the_memorial_gate_with_both_keys_the_keys_are_used()
    {
        Poe2Areas.PlacedObject[] objects = [new(Poe2QuestObjects.GateBlocker, null, null, 205, 205, 0)];
        var triggers = Poe2QuestObjects.GateTriggers(objects).ToList();

        var without = Session(["GraveyardKey1Held"], [], triggers: triggers);
        without.Handle(AreaGenerated, 0);
        without.Tick(1);
        Assert.DoesNotContain("GraveyardKeysUsed", without.QuestFlags);

        var session = Session(["GraveyardKey1Held", "GraveyardKey2Held"], [], triggers: triggers);
        session.Handle(AreaGenerated, 0);
        session.Tick(1);
        Assert.Contains("GraveyardKeysUsed", session.QuestFlags);
        Assert.Contains("BitterGuyGraveyardGateOpened", session.QuestFlags);
    }

    [Fact]
    public void A_skipped_boss_spot_sets_its_seen_and_kill_flags_and_drops_its_item()
    {
        var skip = Poe2QuestObjects.BossSkip(205, 200, ["ExecutionerSlain"], Lute)!;
        Assert.Equal(["ExecutionerSeen", "ExecutionerSlain"], skip.Sets);
        Assert.Null(Poe2QuestObjects.BossSkip(0, 0, [], null));

        var session = Session([], [], triggers: [skip]);
        session.Handle(AreaGenerated, 0);
        session.Tick(1);
        Assert.Contains("ExecutionerSlain", session.QuestFlags);
        Assert.Single(session.GroundItems);
        session.Tick(2);
        Assert.Single(session.GroundItems);
    }

    // ---- The Red Vale artifacts, from the obelisks to the stakes ----------------------------------------------------

    const string Spikes = "Metadata/Items/QuestItems/Gallows/Act1/Spikes";
    const string Forged = "TreeOfSoulsRedValeRunesForged", SpikesHeld = "TreeOfSoulsRunesTakenFromRenly", Released = "TreeOfSoulsMentorReleased";
    static readonly string[] ArtifactHeld = ["TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesPickedUp3"];

    // Their sizes in item-types.json, and their QuestItems rows: no Script, unlike the items a player uses.
    static readonly Dictionary<string, Poe2Items.ItemType> CarriedTypes = new()
    {
        [Poe2QuestObjects.Runes[0]] = Types[Poe2QuestObjects.Runes[0]] with { Width = 2 },
        [Poe2QuestObjects.Runes[1]] = Types[Poe2QuestObjects.Runes[1]] with { Height = 2 },
        [Poe2QuestObjects.Runes[2]] = Types[Poe2QuestObjects.Runes[2]] with { Width = 2, Height = 2 },
        [Spikes] = Type(Spikes, 0x5004) with { Width = 2, Height = 2 },
    };

    static readonly Poe2Quests CarryQuests = new([.. Flags, .. ArtifactHeld, Forged, "RenlyTreeOfSoulsRunesForgedSeen"], [new("G1_town", 0x3f70, 1, true)],
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Poe2QuestObjects.Runes[0]] = new(ArtifactHeld[0], Forged),
            [Poe2QuestObjects.Runes[1]] = new(ArtifactHeld[1], Forged),
            [Poe2QuestObjects.Runes[2]] = new(ArtifactHeld[2], Forged),
            [Spikes] = new(SpikesHeld, Released),
        },
        offers: [new("TreeOfSouls", null, [(Spikes, 1, 1)], Direct: true)]);

    // Renly's two options of this quest (server-objects.json): the hand-in, then the spikes.
    static readonly Poe2ServerObjects.ObjectType RenlyType = new("Metadata/NPC/Four_Act1/Renly", NpcComponents,
        Talk:
        [
            new(19, "Quests", Requires: ArtifactHeld, Excludes: [Forged], Start: [Forged], Finish: Forged, Voiced: true),
            new(20, "QuestReward", Requires: [Forged], Excludes: [SpikesHeld, Released], Start: ["RenlyTreeOfSoulsRunesForgedSeen"], Offer: "TreeOfSouls"),
        ],
        NpcRow: 273);

    /// <summary>One character. Entering an area makes a new session from nothing but the flags and items the last one
    /// gave to save, written as JSON and read back.</summary>
    sealed class Walker
    {
        string _flags = "[\"Met-Renly\"]", _items = "[]";
        double _now;

        public InstanceSessionPoe2 Session { get; private set; } = null!;

        public void Enter(string area, params Poe2ServerObjects.ObjectType[] types)
        {
            Session = new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
                levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], itemTypes: CarriedTypes,
                serverObjects: [.. types.Select((t, i) => Poe2ServerObjects.Of(t, 210 + i, 200))],
                questFlags: System.Text.Json.JsonSerializer.Deserialize<string[]>(_flags),
                onQuestFlags: flags => _flags = System.Text.Json.JsonSerializer.Serialize(flags),
                items: System.Text.Json.JsonSerializer.Deserialize<Accounts.SavedItem[]>(_items),
                onItems: items => _items = System.Text.Json.JsonSerializer.Serialize(items),
                quests: CarryQuests, area: Poe2Areas.ById(area));
            Session.Handle(AreaGenerated, _now = 0);
        }

        public void EnterRedVale() => Enter("G1_5", ObeliskType, ObeliskType, ObeliskType);
        public void EnterCamp() => Enter("G1_town", RenlyType);
        public void EnterGrelwood() => Enter("G1_4", StakeType(0), StakeType(1), StakeType(2));

        public List<byte[]> ClickOn(uint id) => Use(Session, id, _now += 10);
        public List<byte[]> ClickObject(int i) => ClickOn((uint)(0x1001 + i));
        public void Wait(double seconds) => Session.Tick(_now += seconds);
        public void TakeDrop() => ClickOn(Assert.Single(Session.GroundItems).Key);

        // An option of Renly's, with the Continue after its talk and the Goodbye.
        public List<byte[]> Ask(int option)
        {
            ClickObject(0);
            Assert.Equal(0x1001u, Session.TalkingTo);
            var sent = Session.Handle(Option(option), _now += 4).ToList();
            for (int left = 20; Session.TalkingTo != 0 && left > 0; left--)
            {
                // The spikes are taken in the reward window.
                if (Session.RewardChoices.Count > 0 && Session.RewardChoices.First() is var choice)
                    sent.AddRange(Session.Handle(Convert.FromHexString($"00A900{choice:X8}{InstanceInventoriesPoe2.InventoryId(0):X8}0000000000"), ++_now));
                else sent.AddRange(Session.Handle(Convert.FromHexString("00A400"), ++_now));
            }
            return sent;
        }

        // The right-click in the main inventory (C→S 0x70).
        public IReadOnlyList<byte[]> RightClick(uint item) =>
            Session.Handle(Convert.FromHexString($"007000{InstanceInventoriesPoe2.InventoryId(0):X8}{item:X8}"), ++_now);

        public string[] Backpack => [.. Session.MainInventory.Select(e => CarriedTypes.Values.Single(t => t.Hash == e.Item.TypeHash).Id).Order()];
        public int[] Stabbed => [.. Session.ServerObjects.Select(o => o.State("stabbed") ?? -1)];
        public bool Has(string flag) => Session.QuestFlags.Contains(flag);
    }

    static int InventoryChanges(IEnumerable<byte[]> sent) => sent.Count(m => m[0] == 0 && m[1] == 0xde && m[3] == 0);   // not the reward window's (manager 1)

    // The item ids the inventory changes (S→C 0xde) take away.
    static uint[] Removed(IEnumerable<byte[]> sent) => [.. sent.Where(m => m[0] == 0 && m[1] == 0xde && m[3] == 0).SelectMany(m =>
        Enumerable.Range(0, (int)BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(12))).Select(i => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(16 + 4 * i))))];

    // Una's options at the tree go by the count: "Gather more Runes" until all three are held, then "Forge the Runes".
    [Fact]
    public void A_dropped_artifact_is_taken_off_unas_count_until_it_is_picked_up_again()
    {
        const string Some = "TreeOfSoulsRedValeRunesPickedUp", All = "TreeOfSoulsRedValeAllRunesPickedUp";
        var walker = new Walker();
        walker.EnterRedVale();
        for (int i = 0; i < 3; i++) { walker.ClickObject(i); walker.TakeDrop(); }
        Assert.True(walker.Has(All));

        void Drop(string rune)
        {
            uint item = walker.Session.MainInventory.Single(e => e.Item.TypeHash == CarriedTypes[rune].Hash).Id;
            walker.Session.Handle(Convert.FromHexString($"002A00{InstanceInventoriesPoe2.InventoryId(0):X8}{item:X8}000000"), 200);
            walker.Session.Handle(Convert.FromHexString("002B00"), 201);
        }
        Drop(Poe2QuestObjects.Runes[1]);
        Assert.Equal((true, false), (walker.Has(Some), walker.Has(All)));
        walker.ClickOn(Assert.Single(walker.Session.GroundItems).Key);
        Assert.True(walker.Has(All));

        // Renly forges them: his hand-in takes the held flags, not the count.
        walker.EnterCamp();
        walker.Ask(19);
        Assert.Equal((true, false), (walker.Has(All), ArtifactHeld.Any(walker.Has)));
        walker.EnterCamp();
        Assert.True(walker.Has(All));

        // All three left behind, and a save from before the count was taken back.
        walker = new Walker();
        walker.EnterRedVale();
        for (int i = 0; i < 3; i++) { walker.ClickObject(i); walker.TakeDrop(); }
        foreach (string rune in Poe2QuestObjects.Runes) Drop(rune);
        Assert.Equal((false, false), (walker.Has(Some), walker.Has(All)));
        var saved = Session([Some, All, ArtifactHeld[0]], []);
        Assert.Contains(Some, saved.QuestFlags);
        Assert.DoesNotContain(All, saved.QuestFlags);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(2, 0, 1)]
    [InlineData(1, 2, 0)]
    public void One_character_takes_the_three_artifacts_to_renly_and_the_spikes_to_the_tree(int first, int second, int third)
    {
        var walker = new Walker();
        walker.EnterRedVale();
        for (int i = 0; i < 2; i++)
        {
            walker.ClickObject(i);
            walker.TakeDrop();
            Assert.Equal(Poe2QuestObjects.Runes[..(i + 1)], walker.Backpack);
            Assert.True(walker.Has(ArtifactHeld[i]));
        }

        // Restored after the second artifact: two obelisks stand open and give nothing more.
        walker.EnterRedVale();
        Assert.Equal([2, 2, 1], walker.Session.ServerObjects.Select(o => (int)o.TransitionState!));
        Assert.Equal(Poe2QuestObjects.Runes[..2], walker.Backpack);
        walker.ClickObject(0);
        walker.ClickObject(1);
        Assert.Empty(walker.Session.GroundItems);

        // Renly takes nothing for two artifacts, and has no spikes to give.
        walker.EnterCamp();
        Assert.Equal(0, InventoryChanges([.. walker.Ask(19), .. walker.Ask(20)]));
        Assert.Equal(Poe2QuestObjects.Runes[..2], walker.Backpack);
        Assert.False(walker.Has(Forged) || walker.Has(SpikesHeld));

        walker.EnterRedVale();
        walker.ClickObject(2);
        walker.TakeDrop();
        Assert.Equal(Poe2QuestObjects.Runes, walker.Backpack);

        // Each of the three leaves once; the spikes come once, by themselves at the end of Renly's speech.
        walker.EnterCamp();
        uint[] carried = [.. walker.Session.MainInventory.Select(e => e.Id)];
        Assert.Equal(carried.Order(), Removed(walker.Ask(19)).Order());
        Assert.True(walker.Has(Forged));
        Assert.DoesNotContain(ArtifactHeld, walker.Has);
        Assert.Equal([Spikes], walker.Backpack);
        Assert.Equal(0, InventoryChanges(walker.Ask(19)));
        Assert.Equal([Spikes], walker.Backpack);
        Assert.Equal(0, InventoryChanges(walker.Ask(20)));
        Assert.Equal([Spikes], walker.Backpack);

        // The same stake twice counts once.
        walker.EnterGrelwood();
        Assert.All(walker.Session.ServerObjects, o => Assert.Equal((1, 0), (o.State("ready"), o.State("stabbed"))));
        int[] stabbed = [0, 0, 0];
        foreach (int stake in new[] { first, first, second })
        {
            walker.ClickObject(stake);
            stabbed[stake] = 1;
            Assert.Equal(stabbed, walker.Stabbed);
        }

        // Restored after the second stake: both stay used, and using them again does not release the Hooded One.
        walker.EnterGrelwood();
        Assert.Equal(stabbed, walker.Stabbed);
        walker.ClickObject(first);
        walker.ClickObject(second);
        Assert.Equal(stabbed, walker.Stabbed);
        Assert.False(walker.Has(Released));
        Assert.Equal([Spikes], walker.Backpack);

        uint spikes = Assert.Single(walker.Session.MainInventory).Id;
        Assert.Equal([spikes], Removed(walker.ClickObject(third)));   // with the last stake; the release follows
        walker.Wait(10);
        Assert.True(walker.Has(Released));
        Assert.False(walker.Has(SpikesHeld));
        Assert.Empty(walker.Backpack);
        Assert.Equal([1, 1, 1], walker.Stabbed);

        // Nothing of it can be had again.
        walker.EnterGrelwood();
        Assert.Equal([1, 1, 1], walker.Stabbed);
        walker.EnterCamp();
        Assert.Equal(0, InventoryChanges([.. walker.Ask(19), .. walker.Ask(20)]));
        walker.EnterRedVale();
        for (int i = 0; i < 3; i++) walker.ClickObject(i);
        Assert.Empty(walker.Session.GroundItems);
        Assert.Empty(walker.Backpack);
        Assert.True(walker.Has(Released));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Renly_forges_nothing_while_any_artifact_is_missing(int missing)
    {
        var walker = new Walker();
        walker.EnterRedVale();
        for (int i = 0; i < 3; i++)
        {
            walker.ClickObject(i);
            if (i != missing) walker.ClickOn(walker.Session.GroundItems.Single(g => g.Value.Item.TypeHash == CarriedTypes[Poe2QuestObjects.Runes[i]].Hash).Key);
        }
        string[] carried = [.. Poe2QuestObjects.Runes.Where((_, i) => i != missing)];
        Assert.Equal(carried, walker.Backpack);

        walker.EnterCamp();
        Assert.Equal(0, InventoryChanges([.. walker.Ask(19), .. walker.Ask(20)]));
        Assert.Equal(carried, walker.Backpack);
        Assert.False(walker.Has(Forged) || walker.Has(SpikesHeld));
    }

    [Fact]
    public void A_right_click_on_an_artifact_or_the_spikes_does_not_stand_in_for_renly_or_the_stakes()
    {
        var walker = new Walker();
        walker.EnterRedVale();
        walker.ClickObject(0);
        walker.TakeDrop();
        Assert.Empty(walker.RightClick(Assert.Single(walker.Session.MainInventory).Id));
        Assert.Equal([Poe2QuestObjects.Runes[0]], walker.Backpack);
        Assert.True(walker.Has(ArtifactHeld[0]));
        Assert.False(walker.Has(Forged));

        for (int i = 1; i < 3; i++) { walker.ClickObject(i); walker.TakeDrop(); }
        walker.EnterCamp();
        walker.Ask(19);
        walker.Ask(20);
        Assert.Empty(walker.RightClick(Assert.Single(walker.Session.MainInventory).Id));
        Assert.Equal([Spikes], walker.Backpack);
        Assert.True(walker.Has(SpikesHeld));
        Assert.False(walker.Has(Released));
    }

    [Fact]
    public void A_lute_picked_up_is_carried_and_not_in_the_box_again()
    {
        ChestObjectPoe2 Box(IReadOnlyCollection<string> flags) => Poe2QuestObjects.ChestOf(LuteboxType, 210, 200, 0, flags.ToHashSet(), new Random(1));
        var first = Session([], [], [Box([])]);
        first.Handle(AreaGenerated, 0);
        Use(first, first.ChestId(0));
        Assert.Empty(first.MainInventory);
        Use(first, Assert.Single(first.GroundItems).Key, 5);
        Assert.Empty(first.GroundItems);
        Assert.Equal(Types[Lute].Hash, Assert.Single(first.MainInventory).Item.TypeHash);
        Assert.Contains("UnaLuteQuestHaveLute", first.QuestFlags);

        var again = Session(first.QuestFlags, [], [Box(first.QuestFlags)], items: first.SavedItems);
        Assert.True(again.Chests[0].Opened);
        again.Handle(AreaGenerated, 0);
        Use(again, again.ChestId(0));
        Assert.Empty(again.GroundItems);
        Assert.Equal(Types[Lute].Hash, Assert.Single(again.MainInventory).Item.TypeHash);
    }

    [Theory]
    [InlineData("GraveyardKey1Held", "GraveyardKey2Held")]
    [InlineData("GraveyardKey2Held", "GraveyardKey1Held")]
    public void The_memorial_gate_uses_no_single_key(string first, string second)
    {
        var triggers = Poe2QuestObjects.GateTriggers([new(Poe2QuestObjects.GateBlocker, null, null, 205, 205, 0)]).ToList();
        var walkOut = Convert.FromHexString("00630080B400000000");
        var session = Session([first], [], triggers: triggers);
        session.Handle(AreaGenerated, 0);
        session.Tick(1);
        Assert.Contains(first, session.QuestFlags);
        Assert.DoesNotContain("GraveyardKeysUsed", session.QuestFlags);
        session.Handle(walkOut, 1);
        session.Tick(12);
        _ = session.SetQuestFlags([second]).ToList();                      // the other key, taken far from the gate
        session.Tick(12.1);
        Assert.DoesNotContain("GraveyardKeysUsed", session.QuestFlags);
        var again = Session(session.QuestFlags, [], triggers: triggers);
        again.Handle(AreaGenerated, 0);
        var used = again.Tick(1);
        Assert.Contains("GraveyardKeysUsed", again.QuestFlags);
        Assert.Contains("BitterGuyGraveyardGateOpened", again.QuestFlags);
        Assert.NotEmpty(used);
        Assert.Empty(again.Tick(2));                          // once
        Assert.Equal(["BitterGuyGraveyardGateOpened", "GraveyardKeysUsed"], again.QuestFlags.Where(f => f.Contains("Gate") || f.Contains("KeysUsed")).Order());
    }

    [Fact]
    public void The_tree_una_left_in_the_middle_of_a_talk_is_there_once_on_the_next_visit()
    {
        InstanceSessionPoe2 Enter(IEnumerable<string> flags)
        {
            var s = Session(flags, [TreeSummonType, UnaTreeType]);
            s.Handle(AreaGenerated, 0);
            return s;
        }
        var first = Enter([Poe2QuestObjects.UnaTreeSummoned]);
        Use(first, 0x1002);
        Assert.Equal(0x1002u, first.TalkingTo);
        first.Handle(Option(0), 4);                           // her first lines, and the player leaves
        Assert.Contains("UnaTreeIntroSeen", first.QuestFlags);
        var back = Enter(first.QuestFlags);
        var fresh = Enter([Poe2QuestObjects.UnaTreeSummoned]);
        Assert.Equal(1, back.ServerObjects.Count(o => o.TypePath == Poe2QuestObjects.UnaTree && o.State("spawned") == 1));
        Assert.Equal((fresh.ServerObjects[1].GridX, fresh.ServerObjects[1].GridY), (back.ServerObjects[1].GridX, back.ServerObjects[1].GridY));
        Assert.Equal(fresh.ServerObjects[1].StateMachineData(), back.ServerObjects[1].StateMachineData());   // the shared timer too
        Use(back, 0x1002);
        back.Handle(Option(1), 4);
        Assert.Contains("UnaTreeQuestGiveSeen", back.QuestFlags);
    }

    [Fact]
    public void Leitis_is_gone_for_good_once_her_last_line_has_ended()
    {
        var leitis = LeitisType with
        {
            Talk = [new(1, "Quests", Requires: ["ExecutionerFemaleNPCIntroduction"], Start: ["ExecutionerFemaleNPCReturnToClearfell"],
                Finish: "ExecutionerFemaleNPCReturnToClearfell",
                Script: "triggerer.FinishNPCChat(); triggerer.SetQuestFlag( ExecutionerFemaleNPCReturnToClearfell ); DirtyTransition();", Voiced: true)],
        };
        (int? Released, int Transition) Visit(IEnumerable<string> flags, int steps, out IReadOnlyCollection<string> after)
        {
            var session = Session(flags, [leitis]);
            session.Handle(AreaGenerated, 0);
            var seen = (session.ServerObjects[0].State("released"), (int)session.ServerObjects[0].TransitionState);
            if (steps > 0) Use(session, 0x1001);
            if (steps > 1) session.Handle(Option(1), 4);
            if (steps > 2) session.Handle(Convert.FromHexString("00A400"), 10);
            after = [.. session.QuestFlags];
            return seen;
        }
        string[] freed = ["ExecutionerSlain", "ExecutionerFemaleNPCIntroduction"];
        Assert.Equal((3, 1), Visit(freed, 1, out var talking));                  // released, and left while her talk is open
        Assert.Equal((3, 1), Visit(talking, 2, out var chosen));                 // left while her last line plays: still there
        Assert.DoesNotContain("ExecutionerFemaleNPCReturnToClearfell", chosen);
        Assert.Equal((3, 1), Visit(chosen, 3, out var gone));
        Assert.Contains("ExecutionerFemaleNPCReturnToClearfell", gone);          // the lasting point: the end of that line, before her portal
        Assert.Equal((3, 2), Visit(gone, 0, out _));
    }
}
