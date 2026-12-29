using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every form a save has had for the gems in the skill slots, as the server of its time wrote it, and that a save
/// loses nothing of a gem. (The rows of client 0.5.5: GameServer.Gateway.Tests, Poe2SavedGemsTests.)</summary>
public class SavedGemFormsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, Slots = 63;

    static Poe2Gems.Gem Gem(string id, int row, uint hash, string kind, params string[] types) => new("Metadata/Items/Gems/" + id, row, id, hash, row, row, 1, kind, 1, 0, 0, 0,
        new Poe2Gems.Effect(row, id + "Player", hash + 1, kind == Poe2Gems.SupportKind ? null : "slam", id, Types: types),
        [.. Enumerable.Range(1, 40).Select(l => new Poe2Gems.Level(l, (uint)(row * 100 + l), [7797], new Poe2Gems.Combat(1000, 20, [new(0, 14)], 14,
            Support: kind == Poe2Gems.SupportKind ? new Poe2Gems.Support(120, 25, 0, 0) : null)))])
    {
        Experience = Poe2Gems.RegularExperience,   // of 20 levels of its own: no character level asked for
        QualityStats = kind == Poe2Gems.SupportKind ? [] : [("base_skill_effect_duration", 1000, [0])],
    };

    static readonly Poe2Gems.Gem Arrow = Gem("Arrow", 589, 1001, Poe2Gems.SkillKind), Mirage = Gem("Mirage", 700, 1002, Poe2Gems.SpiritKind, "Meta"),
        Support = Gem("Support", 4100, 1003, Poe2Gems.SupportKind);
    static readonly Poe2Gems Table = new([Arrow, Mirage, Support], []);
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Types = Table.Gems.ToDictionary(g => g.Id, g =>
        new Poe2Items.ItemType(g.Id, g.Row, g.Name, g.Hash, 1, 1, 1, 9450,
            g.Kind == Poe2Gems.SupportKind ? ["Base", "SkillGem", "Quality"] : ["Base", "SkillGem", "Quality", "Sockets"]));

    // Two ascendancies of the class (rows 3 and 4) with a node each: the one grants the Arrow, the other the Mirage.
    const ushort Root = 100, ArrowStart = 200, ArrowNode = 201, MirageStart = 300, MirageNode = 301;
    const string Points = "AscendancyPoints1";
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>
    {
        [Root] = new(Root, [ArrowStart, MirageStart]),
        [ArrowStart] = new(ArrowStart, [Root, ArrowNode], Ascendancy: 3, AscendancyStart: true), [ArrowNode] = new(ArrowNode, [ArrowStart], Ascendancy: 3),
        [MirageStart] = new(MirageStart, [Root, MirageNode], Ascendancy: 4, AscendancyStart: true), [MirageNode] = new(MirageNode, [MirageStart], Ascendancy: 4),
    }, new Dictionary<ushort, IReadOnlyList<int>> { [Root] = [6] }, [new(3, "Warrior1", "First", 6, 1), new(4, "Warrior2", "Second", 6, 2)],
        new Dictionary<string, int> { [Points] = 2 });
    static readonly Poe2Passives Nodes = new(new Dictionary<ushort, Poe2Passives.Node>
    {
        [ArrowNode] = new(ArrowNode, "a", "A", [], GrantedGem: Arrow.Id), [MirageNode] = new(MirageNode, "m", "M", [], GrantedGem: Mirage.Id),
    });

    sealed class Character
    {
        public string? Gems;
        public int[]? Rows;
        public string Items = "[]";

        public Character(string? gems = null) => Gems = gems;

        // A new session from the character's JSON, as a relog makes it; without a gem as an item type or as a gem of the table.
        // The gems that lost their place come back once the tree is set up, as the Gateway does before the player enters.
        public InstanceSessionPoe2 Enter(Poe2Gems.Gem? noType = null, Poe2Gems.Gem? noGem = null, bool tree = false, int[]? passives = null)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6), itemTypes: Types.Where(t => t.Key != noType?.Id).ToDictionary(), gems: Rows,
                savedGems: Gems is null ? null : JsonSerializer.Deserialize<SavedGem[]>(Gems), onGems: g => Gems = JsonSerializer.Serialize(g), gemTable: new([.. Table.Gems.Where(g => g != noGem)], []),
                items: JsonSerializer.Deserialize<SavedItem[]>(Items), onItems: i => Items = JsonSerializer.Serialize(i),
                passives: passives, passiveNodes: Nodes, questPassivePoints: 9, gold: 1_000_000,
                questFlags: tree ? [InstanceSessionPoe2.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag, Points] : null);   // what a change of the ascendancy asks for
            if (tree) s.SetUpPassiveRules(Tree, rules: false, ascendancy: true);
            s.Handle(AreaGenerated, 0);
            return s;
        }
    }

    static byte[] Take(uint inventory, uint item) => Convert.FromHexString($"002A00{inventory:X8}{item:X8}000000");
    static byte[] Put(uint inventory, uint x) => Convert.FromHexString($"002C00{inventory:X8}{x:X8}00000000000000");

    static (int Quality, int Sockets, int Level, uint? InSecond) Of(InstanceSessionPoe2 s, Poe2Gems.Gem gem)
    {
        var item = s.SkillSlots.Single(e => e.Item.TypeHash == gem.Hash).Item;
        return (item.Quality, item.Sockets.Count, gem.ItemLevel(item.GemExperience), item.Sockets[1].Gem?.TypeHash);
    }

    static void StaysTheSame(InstanceSessionPoe2 first)
    {
        var again = new Character(JsonSerializer.Serialize(first.SavedGems)).Enter();
        Assert.Equal(JsonSerializer.Serialize(first.SkillSlots.Select(e => new { e.X, e.Item })), JsonSerializer.Serialize(again.SkillSlots.Select(e => new { e.X, e.Item })));
        Assert.Equal(JsonSerializer.Serialize(first.SavedGems), JsonSerializer.Serialize(again.SavedGems));
    }

    // Before loose gems used InherentSupports, Sockets was a list of hashes and GemSupports held the full records.
    const string LegacyBagGem = """
        [{"InventoryId":1,"X":0,"Y":0,"TypeHash":1001,"Stack":1,"Craft":{"Sockets":[0,1003,0,0],
          "GemSupports":{"1":{"InventoryId":0,"X":0,"Y":0,"TypeHash":1003,"Stack":1,"GemExperience":23,
            "Craft":{"Quality":12,"Corrupted":true}}}}}]
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_legacy_bag_gem_keeps_its_support_and_empty_sockets_through_relogin(bool missingType)
    {
        var c = new Character { Items = LegacyBagGem };
        var first = c.Enter(noType: missingType ? Support : null);
        if (missingType) Assert.Null(Assert.Single(first.MainInventory).Item.Sockets[1].Gem);
        var craft = Assert.Single(first.SavedItems).Craft!;
        Assert.Null(craft.Sockets);
        Assert.Equal(4, craft.GemSockets);
        Assert.Equal(23, craft.InherentSupports![1].GemExperience);
        c.Items = JsonSerializer.Serialize(first.SavedItems);
        Assert.DoesNotContain("GemSupports", c.Items);
        var second = c.Enter();
        var sockets = Assert.Single(second.MainInventory).Item.Sockets;
        Assert.Equal(4, sockets.Count);
        Assert.All(sockets, s => Assert.Equal(Poe2Items.SupportSocketColour, s.Colour));
        var support = Assert.Single(sockets, s => s.Gem is not null).Gem!;
        Assert.Same(support, sockets[1].Gem);
        Assert.Equal((Support.Hash, 23, 12, true), (support.TypeHash, support.GemExperience, (int)support.Quality, support.Corrupted));
        Assert.Equal(c.Items, JsonSerializer.Serialize(second.SavedItems));
    }

    [Fact]
    public void A_legacy_bag_gem_with_only_hashes_or_unresolved_records_keeps_both()
    {
        var c = new Character { Items = LegacyBagGem.Replace("GemSupports", "Jewels").Replace("[0,1003", "[1003,1003") };
        var first = c.Enter(noGem: Support);
        c.Items = JsonSerializer.Serialize(first.SavedItems);
        var slots = Assert.Single(c.Enter().MainInventory).Item.Sockets;
        Assert.Equal(Support.Hash, slots[0].Gem!.TypeHash);
        Assert.Equal(23, slots[1].Gem!.GemExperience);
    }

    [Theory]
    [InlineData("[0,1003", "[0,1002")]
    [InlineData("[0,1003", "[0,0")]
    [InlineData("[0,1003", "[0,0,0,0,1003")]
    [InlineData("\"1\":", "\"9\":")]
    [InlineData("\"1\":", "\"invalid\":")]
    [InlineData("\"GemSupports\":", "\"InherentSupports\":{\"1\":{\"TypeHash\":1003,\"GemExperience\":8}},\"GemSupports\":")]
    [InlineData("\"GemSupports\":", "\"Jewels\":{\"1\":{\"TypeHash\":1002}},\"GemSupports\":")]
    public void Conflicting_legacy_sockets_stay_unresolved_without_blocking_entry(string before, string after)
    {
        var c = new Character { Items = LegacyBagGem.Replace(before, after) };
        var original = JsonSerializer.Serialize(JsonSerializer.Deserialize<SavedItem[]>(c.Items)![0].Craft);
        for (int pass = 0; pass < 2; pass++)
        {
            var session = c.Enter();
            var gem = Assert.Single(session.MainInventory);
            Assert.True(gem.Item.HasUnresolvedSocket);
            Assert.DoesNotContain(gem.Item.Sockets, socket => socket.Gem is not null);
            session.Handle(Take(Main, gem.Id), 0);
            Assert.Empty(session.Handle(Put(Slots, 0), 0));
            Assert.NotNull(session.Held);
            var saved = Assert.Single(session.SavedItems);
            Assert.Equal(original, JsonSerializer.Serialize(saved.Craft));
            c.Items = JsonSerializer.Serialize(session.SavedItems);
        }
    }

    // The first form: rows of the gem table.
    [Fact]
    public void Rows_load()
    {
        var s = new Character { Rows = [Poe2Gems.Encode(589, 12, 2), Poe2Gems.EncodeSupport(4100, 3, 2, 1)] }.Enter();
        Assert.Equal((0, 2, 12, Support.Hash), Of(s, Arrow));
        StaysTheSame(s);
    }

    // Version 1.0.1 row saves with a level-15 entry beside a tagged high level (#242).
    static int Tagged(int row, int level, int slot, int socket) =>
        int.MinValue | (slot | 0x30) << 24 | (level & 15) << 20 | (socket | (level >> 4) << 1) << 16 | row;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paired_high_support_levels_survive_row_import_and_relogin(bool descending)
    {
        int[] rows = [Poe2Gems.Encode(Arrow.Row, 12, 2),
            Poe2Gems.EncodeSupport(Support.Row, 15, 2, 0), Tagged(Support.Row, 16, 2, 0),
            Poe2Gems.EncodeSupport(Support.Row, 15, 2, 1), Tagged(Support.Row, 40, 2, 1),
            Poe2Gems.EncodeSupportState(17, true, 2, 0), Poe2Gems.EncodeSupportState(7, false, 2, 1)];
        Array.Sort(rows);
        if (descending) Array.Reverse(rows);
        var imported = Poe2GemRows055.Read(rows, Table, before100: false);
        Assert.NotNull(imported);
        Assert.Equal(3, imported.Count);
        foreach (var c in new[] { new Character { Rows = rows }, new Character(JsonSerializer.Serialize(imported)) })
        {
            var session = c.Enter();
            Assert.Equal(3, session.SavedGems.Count);
            foreach (var (socket, level, quality, corrupted) in new[] { (0, 16, 17, true), (1, 40, 7, false) })
            {
                var saved = Assert.Single(session.SavedGems, g => g.Slot == 2 && g.Socket == socket);
                Assert.Equal(Support.Hash, saved.TypeHash);
                Assert.Equal(level, saved.Level);
                Assert.Equal(level, saved.Item!.GemExperience);
                Assert.Equal(quality, saved.Item.Craft!.Quality);
                Assert.Equal(corrupted, saved.Item.Craft.Corrupted);
            }
            StaysTheSame(session);
        }
    }

    [Fact]
    public void Support_tags_need_the_same_level_15_fallback_and_leave_modern_rows_alone()
    {
        int[] rows = [Poe2Gems.Encode(Arrow.Row, 12, 2),
            Poe2Gems.EncodeSupport(Support.Row, 7, 2, 0), Tagged(Support.Row, 16, 2, 0),
            Poe2Gems.EncodeSupport(Support.Row, 15, 2, 1), Tagged(Support.Row + 1, 40, 2, 1),
            Poe2Gems.EncodeSupport(Support.Row, 40, 2, 4), Poe2Gems.EncodeSupport(Support.Row, 37, 17, 1)];
        var sockets = InstanceGemsPoe2.SavedSupports(Table, rows);
        Assert.Equal(7, sockets[2][0].Level);
        Assert.Equal(15, sockets[2][1].Level);
        Assert.Equal(40, sockets[2][4].Level);
        Assert.Equal(37, sockets[17][1].Level);
    }

    // bot/main: hash, level, slot, socket.
    [Fact]
    public void Gems_by_hash_load()
    {
        var s = new Character("""[{"TypeHash":1001,"Level":12,"Slot":2,"Socket":null},{"TypeHash":1003,"Level":1,"Slot":2,"Socket":1}]""").Enter();
        Assert.Equal((0, 2, 12, Support.Hash), Of(s, Arrow));
        StaysTheSame(s);
    }

    // build/deadeye from c42e9f65 to c2252827: the quality as the gem again in socket 15, a skill gem in a meta gem, five sockets.
    [Fact]
    public void Quality_in_the_fifteenth_socket_loads_and_is_saved_with_the_item()
    {
        var c = new Character("""
            [{"TypeHash":1001,"Level":18,"Slot":0,"Socket":null},{"TypeHash":1002,"Level":19,"Slot":3,"Socket":null},{"TypeHash":1001,"Level":20,"Slot":0,"Socket":15},
             {"TypeHash":1003,"Level":1,"Slot":0,"Socket":4},{"TypeHash":1001,"Level":17,"Slot":3,"Socket":0},{"TypeHash":1003,"Level":1,"Slot":3,"Socket":1}]
            """);
        var s = c.Enter();
        Assert.Equal((20, 5, 18, null), Of(s, Arrow));
        Assert.Equal((0, 2, 19, Support.Hash), Of(s, Mirage));
        Assert.Equal((Arrow.Hash, 17), (s.SkillSlots.Single(e => e.X == 3).Item.Sockets[0].Gem!.TypeHash, Arrow.ItemLevel(s.SkillSlots.Single(e => e.X == 3).Item.Sockets[0].Gem!.GemExperience)));
        Assert.DoesNotContain(s.SavedGems, g => g.Socket == Poe2Gems.QualitySocket);
        Assert.Equal(20, s.SavedGems.Single(g => g is { Slot: 0, Socket: null }).Item!.Craft!.Quality);
        StaysTheSame(s);
    }

    // bot/integration from 009ecfc7: the item beside the gem.
    [Fact]
    public void Gems_with_their_items_load()
    {
        var s = new Character("""
            [{"TypeHash":1001,"Level":12,"Slot":2,"Socket":null,"Item":{"InventoryId":63,"X":2,"Y":0,"TypeHash":1001,"Stack":1,"ItemLevel":0,"Rarity":0,"RequiredLevel":null,
              "Mods":null,"Implicits":null,"Name":null,"Unidentified":false,"Craft":{"Quality":13,"Corrupted":true,"Fractured":0,"Mirrored":false,"Enchants":null,"Sockets":null,
              "DefenceRoll":0,"Jewels":null,"InherentSupports":null,"Sanctified":false,"DesecratedMinimumLevel":0,"Toggled":false,"GemSockets":4},"Note":null,"GemExperience":0}},
             {"TypeHash":1003,"Level":1,"Slot":2,"Socket":1,"Item":null}]
            """).Enter();
        Assert.Equal((13, 4, 12, Support.Hash), Of(s, Arrow));
        Assert.True(s.SkillSlots[0].Item.Corrupted);
        StaysTheSame(s);
    }

    // A corrupted meta gem of five sockets, in it a corrupted skill gem with quality that has a support itself, and a support
    // with quality: through the slot, the hand, the bag and back, with a relog at every step.
    [Fact]
    public void Nothing_of_a_gem_is_lost()
    {
        SavedItem Loose(Poe2Gems.Gem gem, int level, SavedCraft craft) => new(0, 0, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(level), Craft: craft);
        var nested = Loose(Arrow, 17, new(Quality: 20, Corrupted: true, GemSockets: 3, InherentSupports: new Dictionary<int, SavedItem> { [2] = Loose(Support, 2, new(Quality: 4)) }));
        var gem = Loose(Mirage, 19, new(Quality: 23, Corrupted: true, GemSockets: 5, InherentSupports: new Dictionary<int, SavedItem>
        {
            [0] = nested, [4] = Loose(Support, 1, new(Quality: 9, Corrupted: true)),
        })) with { InventoryId = Main };
        var c = new Character { Items = JsonSerializer.Serialize(new[] { gem }) };
        string whole = JsonSerializer.Serialize(Assert.Single(c.Enter().MainInventory).Item);
        Assert.Contains("\"Quality\":4", whole);
        for (int round = 0; round < 2; round++)
        {
            var s = c.Enter();
            s.Handle(Take(Main, Assert.Single(s.MainInventory).Id), 1);
            Assert.NotEmpty(s.Handle(Put(Slots, 3), 1));
            Assert.Equal(whole, JsonSerializer.Serialize(Assert.Single(s.SkillSlots).Item));
            for (int relog = 0; relog < 2; relog++)
            {
                s = c.Enter();
                Assert.Empty(s.MainInventory);
                Assert.Equal(whole, JsonSerializer.Serialize(Assert.Single(s.SkillSlots).Item));
            }
            s.Handle(Take(Slots, s.SkillSlots[0].Id), 1);
            Assert.NotEmpty(s.Handle(Put(Main, 5), 1));
            Assert.Equal(whole, JsonSerializer.Serialize(Assert.Single(c.Enter().MainInventory).Item));
            Assert.Empty(c.Enter().SkillSlots);
        }
    }

    // One session whose data lacks the support of a loose gem as an item, or the meta gem that holds a skill gem.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_gem_in_a_loose_gem_that_the_data_does_not_have_comes_back_in_its_socket(bool meta)
    {
        var (outer, inner) = meta ? (Mirage, Arrow) : (Arrow, Support);
        var c = new Character
        {
            Items = JsonSerializer.Serialize(new SavedItem[]
            {
                new(Main, 0, 0, outer.Hash, 1, GemExperience: outer.ItemExperience(5), Craft: new(InherentSupports: new Dictionary<int, SavedItem>
                    { [1] = new(0, 0, 0, inner.Hash, 1, GemExperience: inner.ItemExperience(2), Craft: new(Quality: 6)) })),
            }),
        };
        string whole = JsonSerializer.Serialize(Assert.Single(c.Enter().MainInventory).Item);
        var s = c.Enter(noType: meta ? null : Support, noGem: meta ? Mirage : null);
        Assert.Null(s.MainInventory.Single().Item.Sockets[1].Gem);
        s.Handle(Take(Main, s.MainInventory.Single().Id), 1);
        Assert.Empty(s.Handle(Put(Slots, 3), 1));           // a slot would lose it
        Assert.Empty(s.SkillSlots);
        Assert.NotEmpty(s.Handle(Put(Main, 5), 1));
        Assert.Equal(whole, JsonSerializer.Serialize(Assert.Single(c.Enter().MainInventory).Item));
    }

    // One session whose data lacks the skill gem of a slot, or the support in it, as an item: out of the slot, back and saved.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_gem_in_a_slot_whose_item_type_is_missing_keeps_its_item(bool support)
    {
        SavedGem InSlot(Poe2Gems.Gem gem, int level, int? socket, SavedCraft craft) =>
            new(gem.Hash, level, 2, socket, new(Slots, 2, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(level), Craft: craft));
        var c = new Character(JsonSerializer.Serialize(new[]
        {
            InSlot(Arrow, 12, null, new(Quality: 13, Corrupted: true, GemSockets: 4)), InSlot(Support, 2, 1, new(Quality: 6, Corrupted: true)),
        }));
        string whole = JsonSerializer.Serialize(c.Enter().SavedGems);
        Assert.Contains("\"Quality\":13,\"Corrupted\":true", whole);
        Assert.Contains("\"Quality\":6,\"Corrupted\":true", whole);

        var s = c.Enter(noType: support ? Support : Arrow);
        Assert.Equal((13, 4, 12, Support.Hash), Of(s, Arrow));
        c.Gems = null;
        s.Handle(Take(Slots, Assert.Single(s.SkillSlots).Id), 1);
        Assert.NotEmpty(s.Handle(Put(Slots, 2), 1));
        Assert.Equal(whole, c.Gems);
        Assert.Equal(whole, JsonSerializer.Serialize(c.Enter().SavedGems));
    }

    [Fact]
    public void The_support_of_a_gem_the_table_does_not_have_is_saved_again()
    {
        const string saved = """[{"TypeHash":77,"Level":12,"Slot":2,"Socket":null,"Item":null},{"TypeHash":77,"Level":20,"Slot":2,"Socket":15,"Item":null},{"TypeHash":1003,"Level":1,"Slot":2,"Socket":1,"Item":null}]""";
        var s = new Character(saved).Enter();
        Assert.Empty(s.SkillSlots);
        Assert.Equal(JsonSerializer.Deserialize<SavedGem[]>(saved)!.OrderBy(g => g.Socket), s.SavedGems.OrderBy(g => g.Socket));
    }

    static SavedGem InSlot(Poe2Gems.Gem gem, int level, int? socket = null, SavedCraft? craft = null, uint? host = null) =>
        new(gem.Hash, level, 2, socket, craft is null ? null : new(Slots, 2, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(level), Craft: craft), host);

    static string Json(object? value) => JsonSerializer.Serialize(value);

    // The table had lost the gem of a slot when another one was put there. The quality is the old gem's alone.
    [Fact]
    public void A_gem_whose_slot_was_taken_gives_the_new_one_nothing_of_its_own()
    {
        SavedGem[] saved = [InSlot(Mirage, 3), InSlot(Arrow, 12, craft: new(Quality: 20))];
        var s = new Character(Json(saved)).Enter();
        Assert.Equal((0, 2, 3, null), Of(s, Mirage));
        Assert.Equal(Json(saved), Json(s.SavedGems));
    }

    // One session without the Arrow, in which a gem of the bag goes into its slot, with a support of the same kind in the same
    // socket or none. Then the Arrow is known again: whole in the bag, or aside as long as that is full.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_gem_whose_slot_was_taken_comes_back_whole_with_its_own_supports(bool supported, bool full)
    {
        var c = new Character(Json(new[] { InSlot(Arrow, 12, craft: new(Quality: 20, GemSockets: 5)), InSlot(Support, 2, 1, new(Quality: 6)), InSlot(Support, 3, 4) }))
        {
            Items = Json(new SavedItem[] { new(Main, 0, 0, Mirage.Hash, 1, GemExperience: Mirage.ItemExperience(3), Craft: supported
                ? new(InherentSupports: new Dictionary<int, SavedItem> { [1] = new(0, 0, 0, Support.Hash, 1, GemExperience: Support.ItemExperience(1)) }) : null) }),
        };
        string arrow = Json(Assert.Single(c.Enter().SkillSlots).Item);
        var s = c.Enter(noGem: Arrow, tree: true);
        s.Handle(Take(Main, Assert.Single(s.MainInventory).Id), 1);
        Assert.NotEmpty(s.Handle(Put(Slots, 2), 1));
        var now = (0, 2, 3, supported ? Support.Hash : (uint?)null);
        Assert.Equal(now, Of(s, Mirage));

        Assert.Equal(now, Of(c.Enter(noGem: Arrow, tree: true), Mirage));   // still unknown
        if (full) c.Items = Json(Enumerable.Range(0, 60).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Mirage.Hash, 1)));
        for (int relog = 0; relog < 2; relog++)
        {
            s = c.Enter(tree: true);
            Assert.Equal(now, Of(s, Mirage));
            Assert.Equal(full ? new string[0] : [arrow], s.MainInventory.Where(e => e.Item.TypeHash == Arrow.Hash).Select(e => Json(e.Item)));
            Assert.Equal((supported ? 2 : 1) + (full ? 3 : 0), s.SavedGems.Count);
        }
        if (!full) return;
        c.Items = "[]";
        s = c.Enter(tree: true);
        Assert.Equal(arrow, Json(Assert.Single(s.MainInventory).Item));
        Assert.Equal(supported ? 2 : 1, s.SavedGems.Count);
    }

    // Its slot is free again before it is known again: it is back in there, not in the bag.
    [Fact]
    public void A_gem_whose_slot_is_free_again_takes_it_with_its_supports()
    {
        var c = new Character(Json(new[] { InSlot(Arrow, 12), InSlot(Support, 2, 1) }))
            { Items = Json(new SavedItem[] { new(Main, 0, 0, Mirage.Hash, 1, GemExperience: Mirage.ItemExperience(3)) }) };
        string arrow = Json(Assert.Single(c.Enter().SkillSlots).Item);
        var s = c.Enter(noGem: Arrow, tree: true);
        s.Handle(Take(Main, Assert.Single(s.MainInventory).Id), 1);
        Assert.NotEmpty(s.Handle(Put(Slots, 2), 1));
        s = c.Enter(noGem: Arrow, tree: true);
        s.Handle(Take(Slots, Assert.Single(s.SkillSlots).Id), 1);
        Assert.NotEmpty(s.Handle(Put(Main, 5), 1));
        s = c.Enter(tree: true);
        Assert.Equal(arrow, Json(Assert.Single(s.SkillSlots).Item));
        Assert.Equal(Mirage.Hash, Assert.Single(s.MainInventory).Item.TypeHash);
        Assert.Equal(2, s.SavedGems.Count);
    }

    // A support whose socket another one took, one whose gem is gone (a refunded node's), and one of a gem still unknown.
    [Fact]
    public void A_kept_support_comes_back_alone_unless_its_gem_is_still_unknown()
    {
        SavedGem unknown = new(77, 1, 5), waits = new(Support.Hash, 4, 5, 0);
        SavedGem[] saved = [InSlot(Arrow, 12), InSlot(Support, 1, 0), InSlot(Support, 2, 0, new(Quality: 6)),
            new(Support.Hash, 3, InstanceGemsPoe2.FirstAscendancySlot, 1, Host: Mirage.Hash), unknown, waits];
        var c = new Character(Json(saved));
        for (int relog = 0; relog < 2; relog++)
        {
            var s = c.Enter(tree: true);
            Assert.Equal([(2, (byte)6), (3, (byte)0)], s.MainInventory.Select(e => (Support.SupportLevel(e.Item.GemExperience), e.Item.Quality)).Order());
            Assert.Equal(Json(new[] { saved[0], saved[1], unknown, waits }), Json(s.SavedGems));
        }
    }

    // With a full bag the window's change is refused and takes nothing. A gem that goes all the same (its node taken away here
    // without that check) still has to leave its supports in the save.
    static void LosesItsAscendancy(InstanceSessionPoe2 s, byte change, ushort node, byte to)
    {
        var log = new List<string>();
        s.PassiveLog = log.Add;
        s.Handle([0x00, 0x41, 0x00, change], 1);
        Assert.Contains(log, l => l.Contains("no room in the inventory for the supports"));
        Assert.Contains((int)node, s.Passives);
        Assert.NotNull(Assert.Single(s.AscendancySkills).Item.Sockets[0].Gem);

        Assert.True(((SortedDictionary<ushort, ushort>)WornStats.Get(s, "_passives")!).Remove(node));
        WornStats.Set(s, "_ascendancyClass", to);
        WornStats.Call(s, "PassivesChanged");
    }

    // Two changes of the ascendancy in one visit with the bag full: both granted gems had the same slot, and a support in the
    // same socket. Each is kept once, and comes back once.
    [Fact]
    public void The_supports_of_two_granted_gems_that_went_are_each_kept_once()
    {
        const byte slot = InstanceGemsPoe2.FirstAscendancySlot;
        var c = new Character(Json(new SavedGem[] { new(Arrow.Hash, 1, slot), new(Support.Hash, 3, slot, 0), InSlot(Mirage, 3) }))
        {
            Items = Json(Enumerable.Range(0, 60).Select(i => i == 0 ? new SavedItem(Main, 0, 0, Support.Hash, 1, GemExperience: Support.ItemExperience(2))
                : new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Mirage.Hash, 1))),
        };
        var s = c.Enter(tree: true, passives: [ArrowNode, Poe2Passives.EncodeAscendancy(1)]);
        Assert.Equal(Support.Hash, Assert.Single(s.AscendancySkills).Item.Sockets[0].Gem!.TypeHash);
        LosesItsAscendancy(s, change: 4, ArrowNode, to: 2);
        Assert.Empty(s.AscendancySkills);
        s.Handle(Convert.FromHexString($"003C00{MirageNode:X4}00000000"), 1);
        var granted = Assert.Single(s.AscendancySkills);
        Assert.Equal(Mirage.Hash, granted.Item.TypeHash);
        Assert.Null(granted.Item.Sockets[0].Gem);

        s.Handle(Take(Main, s.MainInventory.Single(e => e.Item.TypeHash == Support.Hash).Id), 1);
        uint inventory = InstanceGemsPoe2.AscendancySkillsInventoryId;
        Assert.NotEmpty(s.Handle(Convert.FromHexString(GameServer.Core.Protocol.Poe2Build.Is100
            ? $"003900{inventory:X8}{granted.Id:X8}00000000FF0000" : $"003800{inventory:X8}{granted.Id:X8}0000000000FF0000"), 1));
        s.Handle(Take(Slots, Assert.Single(s.SkillSlots).Id), 1);
        Assert.NotEmpty(s.Handle(Put(Main, 0), 1));   // full again
        Assert.Equal(60, s.MainInventory.Count);
        LosesItsAscendancy(s, change: 3, MirageNode, to: 1);
        Assert.Empty(s.AscendancySkills);
        Assert.Equal([2, 3], s.SavedGems.Select(g => g.Level).Order());

        c.Items = "[]";
        for (int relog = 0; relog < 2; relog++)
        {
            s = c.Enter(tree: true);
            Assert.Equal([2, 3], s.MainInventory.Select(e => Support.SupportLevel(e.Item.GemExperience)).Order());
            Assert.Empty(s.SavedGems);
        }
    }
}
