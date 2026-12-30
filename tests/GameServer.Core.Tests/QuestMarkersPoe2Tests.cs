using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>2026-12-05, the campaign quest gap fill: the rooms' server-only quest markers (Poe2QuestMarkers) set the
/// "seen" / "nearby" / "entrance" steps, freeing Leitis is the click on her, a quest item's own reward flag
/// (QuestItems QuestFlagUsed) comes with its shared "used" flag, and the Water Goddess' Everburning Cinders burn her
/// and drop the Essence of Water.</summary>
public class QuestMarkersPoe2Tests
{
    [Fact]
    public void RatEaterNeedsBothBossFightsAndAnOpenedStashEvenAfterAllThreeConversations()
    {
        const string completed = "Act5UndercroftRafeQuestComplete";
        var s = Session(["A5PrisonerIntroduction2Seen", "A5PrisonerBlightedCryptQuestMapSeen",
            "A5PrisonerDenOfPleasureQuestMapSeen", "Act5PrisonerSuppliesQuestMapSeen"]);
        Assert.Contains("Act5UndercroftRafeCryptTopicDone", s.QuestFlags);
        Assert.Contains("Act5UndercroftRafeDenTopicDone", s.QuestFlags);
        Assert.Contains("Act5UndercroftRafeTreasureTopicDone", s.QuestFlags);
        Assert.DoesNotContain(completed, s.QuestFlags);
        _ = s.SetQuestFlags(["Act5DenOfPleasureBossKilledJustNow", "Act5BlightedCoreKilled", "Act5PrisonerSuppliesQuestComplete"]).ToList();
        Assert.DoesNotContain(completed, s.QuestFlags);
        _ = s.SetQuestFlags(["Act5BlightedBossKilled"]).ToList();
        Assert.Contains(completed, s.QuestFlags);
        var early = Session(["Act5DenOfPleasureBossKilled", "Act5BlightedCoreFightComplete", "Act5PrisonerSuppliesQuestComplete"]);
        Assert.DoesNotContain(completed, early.QuestFlags);
        _ = early.SetQuestFlags(["A5PrisonerIntroduction2Seen"]).ToList();
        Assert.Contains(completed, early.QuestFlags);
    }

    [Fact]
    public void SirenShellWaitsForTheLastAmbusherAndNeverGrantsThePearlTwice()
    {
        const string shell = Poe2QuestObjects.SirenShell, pearl = Poe2QuestObjects.SirenPearl;
        var marker = new Poe2Areas.PlacedObject(shell, null, null, 210, 200, 0);
        Assert.Equal(shell, Assert.Single(Poe2QuestObjects.ChestsIn([marker, marker,
            marker with { Type = Poe2QuestObjects.ChestTemplate(shell) }, marker with { Type = Poe2QuestObjects.SirenRoom + "EggRoomPackSpawner" }])).Type);
        var data = new Poe2Chests.ChestType(Poe2QuestObjects.ChestTemplate(shell),
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"]);
        ChestObjectPoe2 Box(params string[] flags) => Poe2QuestObjects.ChestOf(data, 210, 200, 0, flags.ToHashSet(), new Random(1), shell);
        Assert.True(Box("Act4SirenPearlHeld").Opened);
        Assert.True(Box("Act4SirenPearlGiven").Opened);
        Assert.True(Box("Act4SirenPearlRewardTaken").Opened);
        var pearlType = Type(pearl, 0x7011);
        static Poe2Monster Guard(int x) => new Poe2Monster("Metadata/Monsters/BrineMaiden/BrineMaiden", 11, 46,
            new MonsterObjectPoe2(x, 205, 100, MonsterObjectPoe2.BaseComponents)) { Dormant = true, SirenAmbusher = true };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10, chests: [Box()],
            area: new("G4_3_2", 1, 46, [], Act: 4), monsters: [Guard(221), Guard(223)],
            walkable: (x, y) => x is >= 165 and < 214 && y is >= 194 and <= 206,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [pearl] = pearlType });
        s.Handle(AreaGenerated, 0);
        void Open(double at)
        {
            s.Handle(Click(s.ChestId(0)), at);
            s.Handle(InstanceCombatPoe2Tests.Release, at);
            s.Tick(at + 2);
        }
        Open(1);
        Assert.False(Assert.Single(s.Chests).Opened);
        Assert.Empty(s.GroundItems);
        Assert.NotEqual(s.BossSpawnOf(0), s.BossSpawnOf(1));
        foreach (var (x, y) in new[] { s.BossSpawnOf(0), s.BossSpawnOf(1) })
        {
            Assert.InRange(x, 165, 213);
            Assert.InRange(y, 194, 206);
            Assert.NotEqual(s.PlayerCellAt(3), (x, y));
        }
        foreach (var _ in s.DamageMonster(0, 200, 3.1, mitigated: true)) { }
        Open(4);
        Assert.False(Assert.Single(s.Chests).Opened);
        foreach (var _ in s.DamageMonster(1, 200, 6.1, mitigated: true)) { }
        s.Tick(7);
        Assert.True(Assert.Single(s.Chests).Opened);
        Assert.Single(s.GroundItems, it => it.Value.Item.TypeHash == pearlType.Hash);
        Assert.DoesNotContain("Act4SirenPearlHeld", s.QuestFlags);
        Open(8);
        Assert.Single(s.GroundItems, it => it.Value.Item.TypeHash == pearlType.Hash);
    }

    [Theory]
    [InlineData("5_3_1", "StolenArtLandmarkChest", "Act5CisternStolenArtChestLooted")]
    [InlineData("5_8_2", "SarcophagusLandmarkChest_Rare", "Act5BlightedCryptSarcophagusLooted")]
    public void Landmark_is_marked_on_open_and_not_by_the_adjacent_ordinary_chest(string area, string name, string flag)
    {
        ChestObjectPoe2 Box(string id) => Poe2Chests.Of(new("Metadata/Terrain/Gallows/Act5/" + area + "/Objects/" + id,
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"]), 210, 200);
        Assert.Empty(Box("SarcophagusLandmarkChest_01").QuestFlags);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10,
            chests: [Box(name)], quests: new Poe2Quests([flag], []));
        s.Handle(AreaGenerated, 0);
        Assert.DoesNotContain(flag, s.QuestFlags);
        s.Handle(Click(s.ChestId(0)), 1);
        s.Handle(InstanceCombatPoe2Tests.Release, 1);
        s.Tick(3);
        Assert.Contains(flag, s.QuestFlags);
    }

    [Fact]
    public void LibraryDoctrineCompletesOnUseAndDoesNotGrantAPassive()
    {
        const string scroll = Poe2QuestObjects.CradleScroll, held = "Act5CradleLibraryScrollHeld", used = "Act5CradleLibraryScrollUsed";
        var type = Type(scroll, 0x7012);
        var chest = new Poe2Chests.ChestType(Poe2QuestObjects.CradleLibrary,
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"]);
        ChestObjectPoe2 Box(params string[] flags) => Poe2QuestObjects.ChestOf(chest, 210, 200, 0, flags.ToHashSet(), new Random(1));
        var quests = new Poe2Quests([held, used], [], questItems: new Dictionary<string, Poe2Quests.QuestItem> { [scroll] = new(held, used, "skill_book") });
        var types = new Dictionary<string, Poe2Items.ItemType> { [scroll] = type };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10,
            chests: [Box()], itemTypes: types, quests: quests);
        s.Handle(AreaGenerated, 0);
        s.Handle(Click(s.ChestId(0)), 1);
        s.Handle(InstanceCombatPoe2Tests.Release, 1);
        s.Tick(3);
        Assert.Equal(type.Hash, Assert.Single(s.GroundItems).Value.Item.TypeHash);
        Assert.DoesNotContain(used, s.QuestFlags);
        Assert.True(Box(held).Opened);
        var next = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), chests: [Box(held)], itemTypes: types,
            quests: quests, questFlags: [held], items: [new SavedItem(Main, 0, 0, type.Hash, 1)]);
        next.Handle(AreaGenerated, 0);
        int before = next.PassivePointsLeft;
        Assert.DoesNotContain(used, next.QuestFlags);
        next.Handle(UseItem(Main, Assert.Single(next.MainInventory).Id), 1);
        Assert.Contains(used, next.QuestFlags);
        Assert.DoesNotContain(held, next.QuestFlags);
        Assert.Equal(before, next.PassivePointsLeft);
        Assert.True(Box(used).Opened);
        Assert.Empty(next.MainInventory);
    }

    [Fact]
    public void WaterfallRevealsTheStashButOnlyOpeningItCounts()
    {
        const string type = Poe2QuestObjects.RafeStash, complete = "Act5PrisonerSuppliesQuestComplete";
        var controller = new Poe2Areas.PlacedObject(type + "Controller", null, null, 210, 200, 0);
        Assert.Equal(type, Assert.Single(Poe2QuestObjects.ChestsIn([controller, controller])).Type);
        var data = new Poe2Chests.ChestType(type, ["Positioned", "BaseEvents", "Animated", "Chest", "Stats",
            "ObjectMagicProperties", "InteractionAction", "StateMachine"],
            SharedStates: System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement[][]>("""[["opened",0],["chest_visible",0]]"""),
            QuestFlagStates: System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement[][]>("""[["chest_visible",1,"G5_3_1NearWaterfallLandmark"]]"""));
        ChestObjectPoe2 Box(IEnumerable<string> f) => Poe2QuestObjects.ChestOf(data, 210, 200, 0, f.ToHashSet(), new Random(1));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10, chests: [Box([])],
            questFlags: ["A5PrisonerIntroduction2Seen", "Act5BlightedCoreFightComplete", "Act5DenOfPleasureBossKilled"],
            area: new("G5_3_1", 1, 54, [], Act: 5), quests: Quests)
            { QuestTriggers = [.. Poe2QuestMarkers.Triggers([controller])], LaterActsTravel = true };
        Assert.Contains(("chest_visible", 0), Assert.Single(s.Chests).States);
        s.Handle(AreaGenerated, 0);
        s.Tick(1);
        Assert.Contains(("chest_visible", 1), Assert.Single(s.Chests).States);
        Assert.DoesNotContain(complete, s.QuestFlags);
        s.Handle(Click(s.ChestId(0)), 2);
        s.Handle(InstanceCombatPoe2Tests.Release, 2);
        s.Tick(4);
        Assert.Contains(complete, s.QuestFlags);
        Assert.Contains("Act5UndercroftRafeQuestComplete", s.QuestFlags);
        Assert.True(Box(s.QuestFlags).Opened);
    }

    [Fact]
    public void DoorMarkerNeedsTheEstatesEncounterAndAReachableMarker()
    {
        const string door = "Metadata/Terrain/Gallows/Act5/5_10/Objects/ElwynianDoorSequenceMarkerTemp";
        bool Seen(int x, params string[] flags)
        {
            var s = Session(flags, [.. Poe2QuestMarkers.Triggers([new(door, null, null, x, 200, 0)])]);
            s.Handle(AreaGenerated, 0);
            s.Tick(1);
            return s.QuestFlags.Contains("ElwynianDoorSequenceSeen");
        }
        Assert.False(Seen(210));
        Assert.False(Seen(290, "FallenEstatesCedrusElwynianSummonSeen"));
        Assert.True(Seen(210, "FallenEstatesCedrusElwynianSummonSeen"));
    }

    [Fact]
    public void ArenaAndDenFinishOnlyWithTheirOwnBooksAndObjectives()
    {
        const string arena = "Act5GladiatorArenaQuestComplete", den = "Act5DenOfPleasureQuestComplete";
        var s = Session(["Act5GladiatorArenaBossKilled", "Act5DenOfPleasureBossKilledJustNow",
            "CyclopsBossDropGiven", "Act5GladiatorArenaRewardTaken", "CyclopsBossSkillBookHeld", "DwarvenPipeBossSkillBookHeld"]);
        Assert.DoesNotContain(arena, s.QuestFlags);
        Assert.DoesNotContain(den, s.QuestFlags);
        _ = s.SetQuestFlags(["DwarvenPipeBossSkillBookUsed"]).ToList();
        Assert.DoesNotContain(arena, s.QuestFlags);
        Assert.Contains(den, s.QuestFlags);
        _ = s.SetQuestFlags(["CyclopsBossSkillBookUsed"]).ToList();
        Assert.Contains(arena, s.QuestFlags);
        var legacy = Session(s.QuestFlags.Except([arena, den]));
        Assert.Contains(arena, legacy.QuestFlags);
        Assert.Contains(den, legacy.QuestFlags);
        Assert.DoesNotContain(arena, Session(["CyclopsBossSkillBookUsed"]).QuestFlags);
        Assert.DoesNotContain(den, Session(["DwarvenPipeBossSkillBookUsed"]).QuestFlags);
    }

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    static readonly uint Main = InstanceInventoriesPoe2.InventoryId(0);

    static byte[] UseItem(uint inventory, uint item)
    {
        var m = new byte[11];
        m[1] = 0x70;
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(3), inventory);
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(7), item);
        return m;
    }

    const string Tomb = "Metadata/Terrain/Gallows/Act1/1_7/Objects/TombProximityTrigger";
    const string Volcanic = "Metadata/Terrain/Gallows/Act4/4_1_1/Objects/VolcanicWarrensEntranceQuestFlag";
    const string InTree = "Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree";
    const string Potion1 = "Metadata/Items/QuestItems/Gallows/Act3/SnakeLadyPotionConsumable";
    const string Potion2 = "Metadata/Items/QuestItems/Gallows/Act3/SnakeLadyPotionConsumable2";

    static Poe2Items.ItemType Type(string id, uint hash) =>
        new(id, (int)(hash & 0xffff), id[(id.LastIndexOf('/') + 1)..], hash, 1, 1, 1, 1, ["Base", "Quest"]);

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Potion1] = Type(Potion1, 0x7001),
        [Potion2] = Type(Potion2, 0x7002),
        [Poe2QuestObjects.EssenceOfWater] = Type(Poe2QuestObjects.EssenceOfWater, 0x7003),
    };

    // quests.json as quests.py writes it since 2026-12-05: the potions share SnakeLadyPotionUsedMaster and each has its
    // own QuestStaticRewards flag ("reward", QuestItems QuestFlagUsed).
    static readonly Poe2Quests Quests = new(["SnakeLadyPotionUsedMaster", "SnakeLadyPotionUsed1", "SnakeLadyPotionUsed2"],
        [new("G1_town", 0x3f70, 1, true)],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward>
        {
            ["SnakeLadyPotionUsed1"] = new(0, 0, [("stun_threshold_+%", 1u, 25)]),
            ["SnakeLadyPotionUsed2"] = new(0, 0, [("ailment_threshold_+%", 2u, 30)]),
        },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Potion1] = new("SnakeLadyPotionHeld", "SnakeLadyPotionUsedMaster", "skill_book", "SnakeLadyPotionUsed1"),
            [Potion2] = new("SnakeLadyPotionHeld2", "SnakeLadyPotionUsedMaster", "skill_book", "SnakeLadyPotionUsed2"),
            [Poe2QuestObjects.EssenceOfWater] = new("EssenceOfTheWaterGodHeld", "EssenceOfTheWaterGodUsed"),
        });

    static InstanceSessionPoe2 Session(IEnumerable<string> flags, IReadOnlyList<Poe2QuestObjects.Trigger>? triggers = null,
        IReadOnlyList<ServerObjectPoe2>? objects = null, IReadOnlyList<SavedItem>? items = null) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: Types, serverObjects: objects ?? [], questFlags: flags, quests: Quests,
            area: Poe2Areas.ById("G1_town"), items: items)
        { QuestTriggers = triggers ?? [], LaterActsTravel = true };

    [Fact]
    public void Every_marker_sets_its_own_flag_once_with_a_radius_from_the_files_or_the_title_card_default()
    {
        Assert.Equal(Poe2QuestMarkers.All.Count - 1, Poe2QuestMarkers.All.Select(m => m.Type).Distinct(StringComparer.OrdinalIgnoreCase).Count());   // the Corrupted Expanse's Hooded One has two steps
        Assert.Equal(Poe2QuestMarkers.All.Count - 2, Poe2QuestMarkers.All.Select(m => m.Sets[0]).Distinct().Count());   // the Titan Valley's three seals share one
        // One with a later flag can be over only with that: who left before it came starts again.
        Assert.All(Poe2QuestMarkers.All, m => Assert.Contains(m.Excludes, f => f == m.Sets[0] || f == m.Later?.Flag));
        Assert.All(Poe2QuestMarkers.All, m => Assert.False(string.IsNullOrWhiteSpace(m.Evidence)));
        Assert.Equal(80, Poe2QuestMarkers.Of(Volcanic)!.Radius);      // the marker's own client ProximityTrigger
        Assert.Equal(50, Poe2QuestMarkers.Of(InTree)!.Radius);        // the Hooded One's title-card trigger
        Assert.Equal(55, Poe2QuestMarkers.Of(Tomb)!.Radius);
        Assert.Equal(["BitterGuyTombNearby"], Poe2QuestMarkers.Of(Tomb.ToUpperInvariant())!.Sets);
        Assert.Null(Poe2QuestMarkers.Of("Metadata/MiscellaneousObjects/Checkpoint"));
    }

    [Fact]
    public void Markers_become_triggers_at_their_placed_cells()
    {
        Poe2Areas.PlacedObject[] placed =
        [
            new(Tomb, null, null, 1380, 449, 0),
            new("Metadata/MiscellaneousObjects/Checkpoint", null, null, 10, 10, 0),
            new(Poe2QuestBlocking.GrimTangleRoots, null, null, 426, 330, 0),
            new(Poe2QuestBlocking.GrimTangleRoots, null, null, 435, 330, 0),
        ];
        var triggers = Poe2QuestMarkers.Triggers(placed).ToList();

        Assert.Equal(3, triggers.Count);
        Assert.Equal((1380, 449, 55), (triggers[0].X, triggers[0].Y, triggers[0].Radius));
        Assert.Equal(["BitterGuyTombNearby"], triggers[0].Sets);
        Assert.Equal(["GrimTangleRootsSeen"], triggers[1].Sets);
        Assert.Contains("GrimTangleRootsUnblocked", triggers[1].Excludes);
    }

    [Fact]
    public void Coming_near_a_marker_sets_its_flag_and_far_away_does_not()
    {
        var near = Session([], [.. Poe2QuestMarkers.Triggers([new(Tomb, null, null, 240, 200, 0)])]);
        near.Handle(AreaGenerated, 0);
        near.Tick(1);
        Assert.Contains("BitterGuyTombNearby", near.QuestFlags);

        var far = Session([], [.. Poe2QuestMarkers.Triggers([new(Tomb, null, null, 260, 200, 0)])]);
        far.Handle(AreaGenerated, 0);
        far.Tick(1);
        Assert.DoesNotContain("BitterGuyTombNearby", far.QuestFlags);

        var wide = Session([], [.. Poe2QuestMarkers.Triggers([new(Volcanic, null, null, 270, 200, 0)])]);
        wide.Handle(AreaGenerated, 0);
        wide.Tick(1);
        Assert.Contains("VolcanicWarrensEntranceSeen", wide.QuestFlags);   // 70 cells: inside its own 80
    }

    [Fact]
    public void The_roots_are_seen_only_while_they_block()
    {
        var triggers = Poe2QuestMarkers.Triggers([new(Poe2QuestBlocking.GrimTangleRoots, null, null, 210, 200, 0)]).ToList();
        var open = Session(["GrimTangleRootsUnblocked"], triggers);
        open.Handle(AreaGenerated, 0);
        open.Tick(1);
        Assert.DoesNotContain("GrimTangleRootsSeen", open.QuestFlags);

        var closed = Session([], triggers);
        closed.Handle(AreaGenerated, 0);
        closed.Tick(1);
        Assert.Contains("GrimTangleRootsSeen", closed.QuestFlags);
    }

    static readonly Poe2ServerObjects.ObjectType LeitisType = new(Poe2QuestObjects.Leitis,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "StateMachine", "Functions", "Transitionable"],
        "Metadata/NPC/NezMordanne/OghamFemale.ao",
        System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement[][]>("""[["headless",0],["released",0],["helper_state",0],["awakened",0]]"""), NpcRow: 318);

    [Fact]
    public void Freeing_leitis_is_the_click_on_her_after_the_executioner()
    {
        Assert.Empty(Poe2QuestMarkers.InteractFlags(Poe2QuestObjects.Leitis, new HashSet<string>()));
        Assert.Equal(["ExecutionerFemaleNPCFreed"], Poe2QuestMarkers.InteractFlags(Poe2QuestObjects.Leitis, new HashSet<string> { "ExecutionerSlain" }));
        Assert.Empty(Poe2QuestMarkers.InteractFlags(Poe2QuestObjects.Leitis, new HashSet<string> { "ExecutionerSlain", "ExecutionerFemaleNPCFreed" }));

        var session = Session(["ExecutionerSlain"], objects: [Poe2ServerObjects.Of(LeitisType, 210, 200)]);
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = session.Tick(3).ToList();
        Assert.Contains("ExecutionerFemaleNPCFreed", session.QuestFlags);
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1001), sent);

        var before = Session([], objects: [Poe2ServerObjects.Of(LeitisType, 210, 200)]);
        before.Handle(AreaGenerated, 0);
        before.Handle(Click(0x1001), 0);
        before.Handle(InstanceCombatPoe2Tests.Release, 0);
        before.Tick(3);
        Assert.DoesNotContain("ExecutionerFemaleNPCFreed", before.QuestFlags);
    }

    [Fact]
    public void Using_one_of_servis_potions_sets_its_own_reward_flag_and_blocks_the_others()
    {
        var session = Session([], items: [new SavedItem(Main, 0, 0, Types[Potion1].Hash, 1), new SavedItem(Main, 1, 0, Types[Potion2].Hash, 1)]);
        session.Handle(AreaGenerated, 0);
        uint first = session.MainInventory.First(e => e.Item.TypeHash == Types[Potion1].Hash).Id;
        uint second = session.MainInventory.First(e => e.Item.TypeHash == Types[Potion2].Hash).Id;

        Assert.NotEmpty(session.Handle(UseItem(Main, first), 1));
        Assert.Contains("SnakeLadyPotionUsedMaster", session.QuestFlags);
        Assert.Contains("SnakeLadyPotionUsed1", session.QuestFlags);

        // One choice: the shared flag is set, so the other potion is no longer usable, and as any quest item whose "used"
        // flag comes (DeliverQuestItems) it leaves the inventory (the reward window gives only one of them anyway).
        Assert.Empty(session.Handle(UseItem(Main, second), 2));
        Assert.DoesNotContain("SnakeLadyPotionUsed2", session.QuestFlags);
        Assert.Empty(session.MainInventory);
    }

    [Fact]
    public void The_quest_table_reads_a_quest_items_own_reward_flag()
    {
        string path = Path.Combine(Path.GetTempPath(), $"quests-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, $$$$"""
                {"flags":["A"],"waypoints":[],"areas":{},"passiveRewards":{},
                 "questItems":{"{{{{Potion1}}}}":{"held":"SnakeLadyPotionHeld","used":"SnakeLadyPotionUsedMaster","script":"skill_book","reward":"SnakeLadyPotionUsed1"},
                               "{{{{Potion2}}}}":{"held":"SnakeLadyPotionHeld2","used":"SnakeLadyPotionUsedMaster","script":"skill_book"}},
                 "rewardOffers":{}}
                """);
            var loaded = Poe2Quests.Load(path);
            Assert.Equal("SnakeLadyPotionUsed1", loaded.QuestItemOf(Potion1)!.Reward);
            Assert.Null(loaded.QuestItemOf(Potion2)!.Reward);
        }
        finally { File.Delete(path); }
    }

    // quest-objects.json's row (quest_objects.py since 2026-12-05).
    static readonly Poe2ServerObjects.ObjectType CindersType = new(Poe2QuestObjects.WaterGoddessCinders,
        ["Positioned", "BaseEvents", "Transitionable", "Animated", "InteractionAction"], null);

    [Fact]
    public void The_water_goddess_cinders_open_with_her_plea_burn_her_and_drop_the_essence()
    {
        Assert.True(ServerObjectPoe2.CanSerialize(CindersType.Components));
        Assert.True(Poe2QuestObjects.IsUseObject(Poe2QuestObjects.WaterGoddessCinders));

        var before = Session([], objects: [Poe2ServerObjects.Of(CindersType, 210, 200)]);
        Assert.Equal(1, before.ServerObjects[0].TransitionState);
        before.Handle(AreaGenerated, 0);
        before.Handle(Click(0x1001), 0);
        before.Handle(InstanceCombatPoe2Tests.Release, 0);
        before.Tick(3);
        Assert.DoesNotContain("WaterGoddessBurned", before.QuestFlags);
        Assert.Empty(before.GroundItems);

        var session = Session(["WaterGoddessPleaMade"], objects: [Poe2ServerObjects.Of(CindersType, 210, 200)]);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);   // targetable (on_transition EnableTargetable)
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(3);
        Assert.Contains("WaterGoddessBurned", session.QuestFlags);
        Assert.Contains("WaterGoddessEssenceDropped", session.QuestFlags);
        Assert.Equal(Types[Poe2QuestObjects.EssenceOfWater].Hash, Assert.Single(session.GroundItems).Value.Item.TypeHash);

        session.Handle(Click(0x1001), 5);                              // burned: nothing more
        session.Handle(InstanceCombatPoe2Tests.Release, 5);
        session.Tick(8);
        Assert.Single(session.GroundItems);
    }

    // Her cinders' click does nothing twice, and what lies on the ground is gone with the visit.
    [Theory]
    [InlineData(1, "WaterGoddessPleaMade", "WaterGoddessBurned", "WaterGoddessEssenceDropped")]
    [InlineData(0, "WaterGoddessPleaMade")]
    [InlineData(0, "WaterGoddessPleaMade", "WaterGoddessBurned", "WaterGoddessEssenceDropped", "EssenceOfTheWaterGodHeld")]
    [InlineData(0, "WaterGoddessPleaMade", "WaterGoddessBurned", "WaterGoddessEssenceDropped", "EssenceOfTheWaterGodUsed")]
    public void An_essence_never_picked_up_falls_again_on_a_later_visit(int essences, params string[] flags)
    {
        var session = Session(flags, objects: [Poe2ServerObjects.Of(CindersType, 210, 200)]);
        session.Handle(AreaGenerated, 0);
        session.Tick(0.1);
        session.Tick(5);
        Assert.Equal(essences, session.GroundItems.Count);
        if (essences == 0) return;

        var (id, ground) = Assert.Single(session.GroundItems);
        Assert.Equal(Types[Poe2QuestObjects.EssenceOfWater].Hash, ground.Item.TypeHash);
        session.Handle(Click(id), 6);
        session.Handle(InstanceCombatPoe2Tests.Release, 6);
        session.Tick(9);
        Assert.Contains("EssenceOfTheWaterGodHeld", session.QuestFlags);
        session.Tick(20);
        Assert.Empty(session.GroundItems);
    }

    [Fact]
    public void An_essence_dropped_by_hand_and_left_comes_back_on_the_next_visit()
    {
        InstanceSessionPoe2 Visit(IEnumerable<string> flags) =>
            new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, levelStarts: [0, 1, 2],
                itemTypes: Types, serverObjects: [Poe2ServerObjects.Of(CindersType, 210, 200)], questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_2"))
            { LaterActsTravel = true };
        var session = Visit(["WaterGoddessPleaMade", "WaterGoddessBurned", "WaterGoddessEssenceDropped"]);
        session.Handle(AreaGenerated, 0);
        session.Tick(0.1);
        session.Handle(Click(Assert.Single(session.GroundItems).Key), 1);
        session.Handle(InstanceCombatPoe2Tests.Release, 1);
        session.Tick(4);
        session.Handle(Convert.FromHexString("002A00" + Main.ToString("X8") + Assert.Single(session.MainInventory).Id.ToString("X8") + "000000"), 5);
        session.Handle(Convert.FromHexString("002B00"), 6);
        session.Tick(7);
        Assert.Single(session.GroundItems);   // the one dropped by hand, no second
        Assert.DoesNotContain("EssenceOfTheWaterGodHeld", session.QuestFlags);

        var next = Visit(session.QuestFlags);
        next.Handle(AreaGenerated, 0);
        next.Tick(0.1);
        Assert.Single(next.GroundItems);
    }

    // Her altar: nothing within 24 cells of the cinders is walkable, and an item is taken from at most 24.
    [Fact]
    public void The_essence_falls_on_walkable_ground_once_the_player_is_near()
    {
        InstanceSessionPoe2 At(int y) => new(new PlayerObjectPoe2(GridX: 200, GridY: y, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            walkable: (cx, cy) => Math.Max(Math.Abs(cx - 200), Math.Abs(cy - 200)) > 24, levelStarts: [0, 1, 2], itemTypes: Types,
            serverObjects: [Poe2ServerObjects.Of(CindersType, 200, 200)], questFlags: ["WaterGoddessPleaMade", "WaterGoddessBurned"], quests: Quests,
            area: Poe2Areas.ById("G1_town"))
            { LaterActsTravel = true };
        var far = At(200 - Poe2QuestObjects.DropRadius - 1);
        far.Handle(AreaGenerated, 0);
        far.Tick(5);
        Assert.Empty(far.GroundItems);

        var session = At(200 - Poe2QuestObjects.DropRadius);
        session.Handle(AreaGenerated, 0);
        session.Tick(0.1);
        var (id, ground) = Assert.Single(session.GroundItems);
        Assert.Equal((200, 175), (ground.GridX, ground.GridY));
        session.Handle(Click(id), 1);
        session.Handle(InstanceCombatPoe2Tests.Release, 1);
        session.Tick(8);
        Assert.Contains("EssenceOfTheWaterGodHeld", session.QuestFlags);
    }

    // server-objects-later.json's states of the three goddesses; the shrine has two of them on one cell.
    static ServerObjectPoe2 Goddess(string type) => new(type, 210, 230, ["Positioned", "StateMachine"])
        { StateDefaults = [("relaxed", 0), ("burned", 0), ("late", 0), ("drop_item", 0)], SharedStates = [0, 0, 0, 0],
            StateRules = Poe2QuestObjects.ServerRulesFor(type), InPlaceParts = Poe2QuestTriggers.PlayedInPlace[type] };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // no goddess stands there to burn: the Essence falls at the click
    public void The_essence_falls_once_the_goddess_has_burned(bool burns)
    {
        ServerObjectPoe2[] shrine = [Poe2ServerObjects.Of(CindersType, 210, 200), .. burns ? Poe2QuestObjects.WaterGoddesses.Select(Goddess) : []];
        InstanceSessionPoe2 Visit(params string[] flags)
        {
            var s = Session(flags, objects: shrine);
            s.DropFlight = true;
            return s;
        }
        static void Came(IEnumerable<byte[]> messages, InstanceSessionPoe2 s, bool falling)
        {
            var (id, ground) = Assert.Single(s.GroundItems);
            Assert.Contains(messages, m => m.SequenceEqual(DropFlightPoe2Tests.Created(id, ground, falling)));
        }
        static bool About(byte[] m, string id, uint o) => Convert.ToHexString(m) is var hex && hex.StartsWith(id) && hex.Contains(o.ToString("X8"));

        var session = Visit("WaterGoddessPleaMade");
        session.Handle(AreaGenerated, 0);
        Assert.All(session.ServerObjects.Skip(1), g => Assert.Equal(0, g.State("burned")));
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = session.Tick(3);
        Assert.Contains("WaterGoddessBurned", session.QuestFlags);
        Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(0x1001)));   // the used cinders
        foreach (uint goddess in new uint[] { 0x1002, 0x1003, 0x1004 })
        {
            Assert.Equal(burns, sent.Any(m => About(m, "02F9", goddess)));   // in place: made again she would not burn
            // Without goddesses the first of these numbers is the fallen Essence's own.
            Assert.DoesNotContain(sent, m => burns && About(m, "02F7", goddess) || m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(goddess)));
        }
        Assert.All(session.ServerObjects.Skip(1), g => Assert.Equal(burns ? 1 : 0, g.State("burned")));
        Assert.Equal(burns ? 0 : 1, session.GroundItems.Count);
        Assert.Equal(!burns, session.QuestFlags.Contains("WaterGoddessEssenceDropped"));

        session.Handle(Convert.FromHexString("01FF0001"), 5);   // the client's pause
        session.Tick(20);
        session.Handle(Convert.FromHexString("01FF0000"), 20);
        double end = 18 + Poe2QuestObjects.GoddessBurnSeconds;
        session.Tick(end - 0.1);
        Assert.Equal(burns ? 0 : 1, session.GroundItems.Count);
        var burned = session.Tick(end + 0.1);
        Came(burns ? burned : sent, session, falling: true);
        Assert.Contains("WaterGoddessEssenceDropped", session.QuestFlags);

        // Left on the ground: a later visit finds her charred, the cinders gone, and the Essence at once.
        var next = Visit("WaterGoddessPleaMade", "WaterGoddessBurned", "WaterGoddessEssenceDropped");
        Assert.All(next.ServerObjects.Skip(1), g => Assert.Equal(burns ? 1 : 0, g.State("burned")));
        Assert.DoesNotContain(next.Handle(AreaGenerated, 0), m => About(m, "02F7", 0x1001));
        Came(next.Tick(0.1), next, falling: false);
    }

    [Fact]
    public void The_plea_transitions_the_cinders_in_place()
    {
        var cinders = Poe2ServerObjects.Of(CindersType, 210, 200);
        Assert.True(cinders.UpdatesInPlace(cinders.ForFlags(new HashSet<string> { "WaterGoddessPleaMade" }), ["WaterGoddessPleaMade"]));
    }
}
