using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>The Forgemaster's Bench (three to one), the Well of Souls and the Conquerors league's Reforging Bench through the
/// client's messages on the real 1.0 tables (Agents/docs/poe2-crafting-systems.md): what they make, every refusal, and
/// that nothing is lost or doubled when a step is refused, the bag is full or the player leaves.</summary>
[Collection(SharedState.Name)]
public class ReforgingPoe2Tests : SharedState
{
    const uint Main = 1, In = 92, Out = 90, Well = 34, League = 132;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static bool Ready => ItemWorldPoe2.Ready && CraftingData.ThreeToOne.Count > 0 && ItemWorldPoe2.Mods.ById("ReforgedPrefix1") is not null;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static Poe2CraftingData CraftingData => Loaded.Value;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;
    static Poe2Items.ItemType Type(string id) => ItemWorldPoe2.Types[id];
    static Poe2Items.ItemType TypeOf(ItemRecord item) => ItemWorldPoe2.Types.Values.First(t => t.Hash == item.TypeHash);

    public ReforgingPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static byte[] Hex(FormattableString s) => Convert.FromHexString(FormattableString.Invariant(s).Replace(" ", ""));
    static byte[] Click(uint id) => Hex($"01A5 00 2000C266 0400 FF 08 {id:X8} 000000D2 000000C8");
    static byte[] ToThree(uint item) => Hex($"010A 00 00 01 {item:X8}");
    static byte[] FromThree(uint item, bool output) => Hex($"010A 00 {(output ? 1 : 0):X2} 00 {item:X8}");
    static byte[] Confirm => Hex($"02CD 00");
    static byte[] ToWell(uint item) => Hex($"0113 00 {item:X8} 01");
    static byte[] FromWell(uint item) => Hex($"0113 00 {item:X8} 00");
    static byte[] Reveal => Hex($"0278 00");
    static byte[] Reroll => Hex($"0279 00");
    static byte[] Choose(int option) => Hex($"027B 00 {option:X2}");
    static byte[] ToLeague(uint item) => Hex($"8121 00 {item:X8} 00 00");
    static byte[] FromLeague(uint item) => Hex($"8121 00 {item:X8} 00 01");
    static byte[] LeagueReforge => Hex($"826D 00");
    static byte[] Mark(uint mark, uint target, int index) => Hex($"809D 00 {Main:X8} {mark:X8} {Main:X8} {target:X8} {index:X8}");
    static byte[] PickUp(uint inventory, uint item) => Hex($"002A 00 {inventory:X8} {item:X8} 000000");
    static byte[] Place(uint inventory, int x = 0, int y = 0) => Hex($"002C 00 {inventory:X8} {x:X8} {y:X8} 000000");
    static byte[] Close(byte kind) => Hex($"036E 00 {kind:X2}");

    static SavedItem Stack(string id, int count = 1, int x = 0) => new(Main, (byte)x, 0, Type(id).Hash, count);

    static SavedItem Gear(Poe2Items.ItemType type, int x, int level, ItemRarity rarity, params string[] mods) =>
        ItemWorldPoe2.Item(type, mods.Select(m => ItemWorldPoe2.Mod(m))) with { X = (byte)x, ItemLevel = (byte)level, Rarity = (byte)rarity };

    static InstanceSessionPoe2 Session(string? bench, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems = null, int seed = 1,
        params string[] flags)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: ItemWorldPoe2.Types, items: items, onItems: onItems, mods: Mods, gemTable: PresetWorldPoe2.Gems,
            serverObjects: bench is null ? [] : Poe2Benches.WithTransitions([Poe2ServerObjects.Of(Poe2Benches.Types.First(t => t.Id == bench), 210, 200)]),
            questFlags: flags, quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"))
        { Benches = true, CraftingData = CraftingData, BenchRandom = new Random(seed) };
        session.Handle(AreaGenerated, 0);
        if (bench is not null) Open(session);
        return session;
    }

    static List<byte[]> Open(InstanceSessionPoe2 session, double at = 0)
    {
        session.Handle(Click(0x1001), at);
        session.Handle(InstanceCombatPoe2Tests.Release, at);
        return [.. session.Tick(at + 1)];
    }

    static InstanceSessionPoe2 Three(params SavedItem[] items) => Session(Poe2Benches.ForgemastersBenchPath, items, flags: Poe2Benches.VaalHammerUsed);
    static InstanceSessionPoe2 LeagueBench(params SavedItem[] items) => Session(Poe2Benches.LeagueBenchPath, items, flags: Poe2Benches.LeagueBenchUnlocked);

    static uint[] Bag(InstanceSessionPoe2 s) => [.. s.MainInventory.OrderBy(e => e.X).ThenBy(e => e.Y).Select(e => e.Id)];
    static Poe2Inventory.Entry? At(InstanceSessionPoe2 s, uint inventory) => s.BenchItems.Where(b => b.InventoryId == inventory).Select(b => b.Entry).FirstOrDefault();
    static string Json(IEnumerable<SavedItem> items) => System.Text.Json.JsonSerializer.Serialize(items);
    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];
    static List<(ushort, string)> Rolls(IEnumerable<ItemMod> mods) => [.. mods.Select(m => (m.Hash, string.Join(',', m.Values)))];

    // All items moved by Ctrl + click, then the button.
    static ItemRecord? Made(InstanceSessionPoe2 s)
    {
        foreach (uint id in Bag(s)) s.Handle(ToThree(id), 2);
        s.Handle(Confirm, 3);
        return At(s, Out)?.Item;
    }

    [Theory]
    [InlineData(Poe2Benches.ForgemastersBenchPath, 0x45, Poe2Benches.VaalHammerUsed)]
    [InlineData(Poe2Benches.WellOfSoulsPath, 0x1d, null)]
    [InlineData(Poe2Benches.LeagueBenchPath, 0x56, Poe2Benches.LeagueBenchUnlocked)]
    public void A_click_opens_the_benchs_own_window_once_it_is_unlocked(string bench, int kind, string? flag)
    {
        if (!Ready) return;
        if (flag is not null) Assert.Equal(0, Session(bench, []).BenchUi);
        var session = Session(bench, [], flags: flag is null ? [] : [flag]);
        Assert.Equal(kind, session.BenchUi);
        Assert.Equal(bench == Poe2Benches.WellOfSoulsPath, session.QuestFlags.Contains(Poe2Benches.WellUsed));
        Assert.Contains(Open(session, 5), m => Convert.ToHexString(m).StartsWith($"009800{kind:X2}", StringComparison.Ordinal));
        session.Handle(Close((byte)kind), 9);
        Assert.Equal(0, session.BenchUi);
    }

    /// <summary>The Well's quest (AbyssTutorial): each area sets its league quest flag, the Well's window the last; the tracker shows
    /// the lowest step that holds, and the client gets the flags' bits.</summary>
    [Fact]
    public void The_Wells_quest_goes_from_the_passage_to_its_end()
    {
        if (!Ready) return;
        var quests = Poe2Quests.Load(PresetWorldPoe2.Table("quests.json"));
        var steps = quests.Definitions["AbyssTutorial"].States;
        int Step(params string[] flags) => steps.Where(s => s.Holds(new HashSet<string>(flags) { "Visited-G2_town" })).MinBy(s => s.Order)?.Row ?? 0;
        Assert.Contains("EnteredLightlessPassage", quests.EnteredFlags("Abyss_Intro"));
        Assert.Contains("EnteredWellOfSouls", quests.EnteredFlags("Abyss_Hub"));
        List<string> had = ["LightlessPassageEntranceSeen"];
        Assert.Equal(892, Step([.. had]));
        had.AddRange(quests.EnteredFlags("Abyss_Intro"));
        Assert.Equal(891, Step([.. had]));
        had.Add("WellOfSoulsEntranceSeen");
        Assert.Equal(890, Step([.. had]));
        had.AddRange(quests.EnteredFlags("Abyss_Hub"));
        Assert.Equal(889, Step([.. had]));
        had.Add(Poe2Benches.WellUsed);
        Assert.Equal(888, Step([.. had]));
        Assert.Equal([4218, 4219, 4220], Poe2Benches.LeagueBits(had));
    }

    [Fact]
    public void The_1_0_wire_ids_of_the_benches_reach_their_codes()
    {
        if (!Ready) return;
        byte[] wire = [.. Hex($"0125 00 00000007 01"), .. Hex($"0118 00 00 01 00000007"), .. Hex($"0121 00 00000007 00 01"),
            .. Hex($"009D 00 00000001 00000002 00000003 00000004 00000005")];
        var messages = InstanceSessionPoe2.Split(wire, out int rest, Poe2WireIds.Client);
        Assert.Equal(wire.Length, rest);
        Assert.Equal([new(InstanceBenchesPoe2.WellMoveId, 7, true, false), new(InstanceBenchesPoe2.ThreeToOneMoveId, 7, true, false), new(InstanceBenchesPoe2.LeagueMoveId, 7, false, false)],
            messages.Take(3).Select(m => InstanceBenchesPoe2.ReadMove(m)!.Value));
        Assert.Equal(new InstanceBenchesPoe2.Forgemark(1, 2, 3, 4, 5), InstanceBenchesPoe2.ReadForgemark(messages[3]));
        foreach (ushort id in new[] { InstanceBenchesPoe2.ThreeToOneConfirmId, InstanceBenchesPoe2.RevealId, InstanceBenchesPoe2.RerollId, InstanceBenchesPoe2.ChooseId,
            InstanceBenchesPoe2.LeagueReforgeId }) Assert.True(InstanceSessionPoe2.CanFrame(id), id.ToString("x"));
    }

    // ---- Three to one -------------------------------------------------------------------------------------------------

    [Fact]
    public void Three_of_a_recipe_become_its_output_and_a_stack_counts_by_its_size()
    {
        if (!Ready) return;
        var (input, output) = CraftingData.ThreeToOne.First(r => r.Value is not null && r.Key.Contains("LesserEssence", StringComparison.Ordinal));
        var saves = new List<IReadOnlyList<SavedItem>>();
        var session = Session(Poe2Benches.ForgemastersBenchPath, [Stack(input, 5)], saves.Add, flags: Poe2Benches.VaalHammerUsed);
        Assert.Equal(output, TypeOf(Made(session)!).Id);
        Assert.Equal(2, At(session, In)!.Item.StackSize);
        Assert.Equal([(In, 2), (Out, 1)], saves[^1].Select(i => (i.InventoryId, i.Stack)));
        // Two are left: not enough.
        Assert.Empty(session.Handle(Confirm, 4));
        Assert.Equal(1, At(session, Out)!.Item.StackSize);
        // Out into the bag, once.
        uint made = At(session, Out)!.Id;
        Assert.Equal(2, session.Handle(FromThree(made, output: true), 5).Count);
        Assert.Empty(session.Handle(FromThree(made, output: true), 5));
        Assert.Equal(output, TypeOf(Assert.Single(session.MainInventory).Item).Id);
    }

    [Fact]
    public void A_recipe_without_an_output_gives_one_of_its_kind()
    {
        if (!Ready) return;
        string input = CraftingData.ThreeToOne.First(r => r.Value is null && r.Key.Contains("GreaterEssence", StringComparison.Ordinal) && ItemWorldPoe2.Types.ContainsKey(r.Key)).Key;
        var got = Enumerable.Range(1, 12).Select(seed =>
            TypeOf(Made(Session(Poe2Benches.ForgemastersBenchPath, [Stack(input, 3)], seed: seed, flags: Poe2Benches.VaalHammerUsed))!).Id).ToList();
        Assert.All(got, id => Assert.Contains("GreaterEssence", id));
        Assert.True(got.Distinct().Count() > 3);
    }

    [Fact]
    public void Three_rings_of_a_base_give_one_of_their_rarity_at_the_lowest_item_level()
    {
        if (!Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        var made = Made(Three(Gear(ring, 0, 80, ItemRarity.Rare, "Strength1", "IncreasedLife1", "FireResist1"), Gear(ring, 1, 41, ItemRarity.Rare, "Strength1"),
            Gear(ring, 2, 70, ItemRarity.Rare, "Dexterity1")))!;
        Assert.Equal((ring.Hash, ItemRarity.Rare, (byte)41, true), (made.TypeHash, made.Rarity, made.ItemLevel, made.Identified));
        Assert.InRange(Explicits(made).Count, 4, 6);
        Assert.All(Explicits(made), m => Assert.True(Mods.ByHash(m.Hash)!.Level <= 41));
        Assert.NotEmpty(made.NameWords);
    }

    [Fact]
    public void Three_different_jewels_give_a_diamond()
    {
        if (!Ready) return;
        const string J = "Metadata/Items/Jewels/";
        SavedItem Of(string id, int x)
        {
            var mod = Mods.Mods.First(m => m.Domain == Poe2ModTable.JewelDomain && m.Source == Poe2ModTable.Regular);
            return ItemWorldPoe2.Item(Type(J + id), [ItemWorldPoe2.Mod(mod.Id)]) with { X = (byte)x, ItemLevel = 60, Rarity = (byte)ItemRarity.Magic };
        }
        SavedItem[] items = [Of("JewelStr", 0), Of("JewelDex", 1), Of("JewelInt", 2)];
        var made = Made(Three(items))!;
        Assert.Equal((J + "JewelDiamond", ItemRarity.Magic), (TypeOf(made).Id, made.Rarity));
        Assert.Null(Made(Three(items[0], items[1])));                                  // two of the three
        Assert.Null(Made(Three(items[0], items[1], items[1] with { X = 2 })));          // one twice
    }

    [Fact]
    public void Three_of_one_unique_give_it_rolled_anew_and_two_names_nothing()
    {
        if (!Ready) return;
        var made2 = ItemWorldPoe2.Uniques.All.Select(u => ItemWorldPoe2.Uniques.Create(u, ItemWorldPoe2.Types, new Random(1), 70))
            .Where(i => i is { NameWords.Count: > 0 } && TypeOf(i).ClassName == "Ring").Take(2).ToList();
        SavedItem Of(int i, int x) => new(Main, (byte)x, 0, made2[i]!.TypeHash, 1, ItemLevel: 70, Rarity: (byte)ItemRarity.Unique, Name: [.. made2[i]!.NameWords],
            Mods: [.. Explicits(made2[i]!).Select(m => new SavedMod(m.Hash, m.Values))]);
        var made = Made(Three(Of(0, 0), Of(0, 1), Of(0, 2)))!;
        Assert.Equal((ItemRarity.Unique, made2[0]!.NameWords[0]), (made.Rarity, made.NameWords[0]));
        Assert.Null(Made(Three(Of(0, 0), Of(0, 1), Of(1, 2))));
    }

    [Fact]
    public void Three_Grand_Spectrums_give_the_kind_of_their_gem_and_three_different_ones_nothing()
    {
        if (!Ready) return;
        var kinds = ItemWorldPoe2.Uniques.All.Where(u => u.Name == "Grand Spectrum").ToList();
        Assert.Equal(3, kinds.Count);
        SavedItem Of(int i, int x) => new(Main, (byte)x, 0, Type(kinds[i].Base).Hash, 1, ItemLevel: 70, Rarity: (byte)ItemRarity.Unique, Name: [kinds[i].Word!.Value],
            Mods: [.. kinds[i].Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Min)]))]);
        for (int i = 0; i < kinds.Count; i++)
        {
            var made = Made(Three(Of(i, 0), Of(i, 1), Of(i, 2)))!;
            Assert.Equal((kinds[i].Base, kinds[i].Mods.Single().Hash), (TypeOf(made).Id, Explicits(made).Single().Hash));
        }
        Assert.Null(Made(Three(Of(0, 0), Of(1, 1), Of(2, 2))));
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("corrupted")]
    [InlineData("mirrored")]
    [InlineData("unidentified")]
    [InlineData("rarity")]
    [InlineData("base")]
    [InlineData("two")]
    public void The_bench_refuses_and_keeps_every_item(string why)
    {
        if (!Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        var other = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Ring" && t.Hash != ring.Hash && Poe2Items.IsGeneralGearBase(t));
        var items = Enumerable.Range(0, 3).Select(x => Gear(ring, x, 60, ItemRarity.Rare, "Strength1", "IncreasedLife1")).ToArray();
        Assert.NotNull(Made(Three(items)));                               // as they are, they go
        items[2] = why switch
        {
            "normal" => items[2] with { Rarity = 0, Mods = [] },
            "corrupted" => items[2] with { Craft = new SavedCraft(Corrupted: true) },
            "mirrored" => items[2] with { Craft = new SavedCraft(Mirrored: true) },
            "unidentified" => items[2] with { Unidentified = true },
            "rarity" => Gear(ring, 2, 60, ItemRarity.Magic, "Strength1"),
            "base" => Gear(other, 2, 60, ItemRarity.Rare, "Strength1", "IncreasedLife1"),
            _ => items[2],
        };
        var session = Three(why == "two" ? items[..2] : items);
        Assert.Null(Made(session));
        Assert.Equal(why == "two" ? 2 : 3, session.BenchItems.Count + session.MainInventory.Count);
    }

    [Fact]
    public void A_full_output_or_a_fourth_item_is_refused()
    {
        if (!Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        var session = Three([.. Enumerable.Range(0, 6).Select(x => Gear(ring, x, 60, ItemRarity.Rare, "Strength1", "IncreasedLife1"))]);
        foreach (uint id in Bag(session)[..3]) session.Handle(ToThree(id), 2);
        session.Handle(Confirm, 3);
        foreach (uint id in Bag(session)) session.Handle(ToThree(id), 4);
        Assert.Empty(session.Handle(Confirm, 5));                      // a ring waits in the output
        Assert.Equal(4, session.BenchItems.Count);
        session = Three([.. Enumerable.Range(0, 4).Select(x => Gear(ring, x, 60, ItemRarity.Rare, "Strength1"))]);
        foreach (uint id in Bag(session)) session.Handle(ToThree(id), 2);
        Assert.Single(session.MainInventory);
    }

    [Fact]
    public void By_hand_an_item_goes_to_its_slot_and_comes_back_and_never_into_the_output()
    {
        if (!Ready) return;
        var session = Three(Gear(ItemWorldPoe2.Plain("Ring"), 0, 60, ItemRarity.Rare, "Strength1"));
        session.Handle(PickUp(Main, Bag(session)[0]), 2);
        Assert.Empty(session.Handle(Place(Out), 2));
        Assert.NotNull(session.Held);
        session.Handle(Place(In, 3, 2), 2);
        Assert.Equal((2, 0), (At(session, In)!.X, At(session, In)!.Y));   // the second slot
        session.Handle(Close(0x45), 3);
        session.Handle(PickUp(In, At(session, In)!.Id), 3);               // taking out needs no window
        Assert.Empty(session.Handle(Place(In), 3));                       // laying in does
        session.Handle(Place(Main, 4, 1), 3);
        Assert.Equal((4, 1), (session.MainInventory[0].X, session.MainInventory[0].Y));
        Assert.Empty(session.BenchItems);
    }

    [Fact]
    public void With_a_full_bag_the_result_waits_in_the_bench_and_is_still_there_after_a_new_login()
    {
        if (!Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        IReadOnlyList<SavedItem> last = [];
        var session = Session(Poe2Benches.ForgemastersBenchPath, [.. Enumerable.Range(0, 60).Select(i =>
            Gear(ring, i % 12, 60, ItemRarity.Rare, "Strength1", "IncreasedLife1") with { Y = (byte)(i / 12) })], i => last = i, flags: Poe2Benches.VaalHammerUsed);
        for (int n = 0; n < 3; n++) session.Handle(ToThree(Bag(session)[0]), 2);
        session.Handle(Confirm, 3);
        Assert.Equal((57, 1), (session.MainInventory.Count, session.BenchItems.Count));
        // The connection drops here: a new session from the last save, its three free cells filled.
        var again = Session(Poe2Benches.ForgemastersBenchPath, [.. last, .. Enumerable.Range(0, 3).Select(_ => Gear(ring, 0, 60, ItemRarity.Rare, "Strength1"))],
            flags: Poe2Benches.VaalHammerUsed);
        Assert.Equal((60, 1), (again.MainInventory.Count, again.BenchItems.Count));
        Assert.Equal(Json(last.Where(i => i.InventoryId == Out)), Json(again.SavedItems.Where(i => i.InventoryId == Out)));
        uint made = At(again, Out)!.Id;
        Assert.Empty(again.Handle(FromThree(made, output: true), 4));     // no room: it stays
        Assert.Equal((60, 1), (again.MainInventory.Count, again.BenchItems.Count));
    }

    [Fact]
    public void Three_normal_waystones_give_the_next_tier()
    {
        if (!Ready) return;
        var (input, output) = CraftingData.ThreeToOne.First(r => r.Value is not null && ItemWorldPoe2.Types.GetValueOrDefault(r.Key)?.ClassName == "Map");
        Assert.Equal(output, TypeOf(Made(Three(Stack(input), Stack(input, x: 1), Stack(input, x: 2)))!).Id);
    }

    // ---- The Well of Souls --------------------------------------------------------------------------------------------

    static SavedMod Veiled(bool prefix, int seed = 5) => new(Mods.ById(prefix ? Poe2Crafting.VeiledPrefix : Poe2Crafting.VeiledSuffix)!.Hash, [0, 0, seed, 0, 0]);

    static SavedItem Desecrated(int x = 0, params SavedMod[] veiled)
    {
        var item = Gear(ItemWorldPoe2.Plain("Ring"), x, 82, ItemRarity.Rare, "Strength1", "IncreasedLife1");
        return item with { Mods = [.. item.Mods!, .. veiled.Length > 0 ? veiled : [Veiled(false)]] };
    }

    [Fact]
    public void The_well_shows_three_options_and_the_chosen_one_takes_the_place()
    {
        if (!Ready) return;
        var saves = new List<IReadOnlyList<SavedItem>>();
        var session = Session(Poe2Benches.WellOfSoulsPath, [Desecrated()], saves.Add);
        Assert.Empty(session.Handle(Reveal, 2));                        // nothing in the well
        session.Handle(ToWell(Bag(session)[0]), 2);
        Assert.Empty(session.MainInventory);
        Assert.Empty(session.Handle(Choose(0), 2));                     // nothing revealed yet

        var sent = session.Handle(Reveal, 3);
        Assert.Equal(["00DE", "027A"], sent.Select(m => Convert.ToHexString(m, 0, 2)));
        Assert.Equal(3, sent[1][3]);
        var options = session.RevealOptions;
        Assert.Equal(3, options.Count);
        Assert.All(options, o => Assert.Equal(Poe2ModTable.Suffix, Mods.KindOf(o)));
        Assert.Contains(options, o => Mods.ByHash(o.Hash)!.Source == Poe2ModTable.Desecrated);   // item level 65 and up
        Assert.Empty(session.Handle(Reroll, 3));                        // without the omen
        Assert.Empty(session.Handle(Choose(3), 3));

        // The same options after a reconnect: the choice cannot be fished for.
        var again = Session(Poe2Benches.WellOfSoulsPath, saves[^1]);
        again.Handle(Reveal, 3);
        Assert.Equal(Rolls(options), Rolls(again.RevealOptions));

        session.Handle(Choose(1), 4);
        var made = At(session, Well)!.Item;
        Assert.Equal(Rolls([options[1]]), Rolls([Explicits(made)[2]]));
        Assert.Equal(ItemMod.DesecratedFlag, Explicits(made)[2].Flags);
        Assert.Empty(session.Handle(Choose(0), 5));                     // once
        Assert.Empty(session.Handle(Reveal, 5));
        session.Handle(FromWell(At(session, Well)!.Id), 6);
        Assert.Equal(3, Explicits(Assert.Single(session.MainInventory).Item).Count);
        Assert.Empty(session.BenchItems);
    }

    [Fact]
    public void Abyssal_echoes_gives_one_reroll_and_is_used_up_once()
    {
        if (!Ready) return;
        var omen = Stack("Metadata/Items/Currency/" + Poe2Crafting.OmenAbyssalEchoes, 2, x: 5);
        var session = Session(Poe2Benches.WellOfSoulsPath, [Desecrated(), omen]);
        WornStats.SwitchOn(session, 1, omen.TypeHash);
        session.Handle(ToWell(Bag(session)[0]), 2);
        session.Handle(Reveal, 3);
        var first = Rolls(session.RevealOptions);
        var left = Assert.Single(session.MainInventory).Item;
        Assert.Equal((1, false), ((int)left.StackSize, left.Active));
        session.Handle(Reveal, 3);                                      // shown again, no second omen
        Assert.Equal(first, Rolls(session.RevealOptions));
        Assert.Equal(1, Assert.Single(session.MainInventory).Item.StackSize);
        session.Handle(Reroll, 4);
        Assert.NotEqual(first, Rolls(session.RevealOptions));
        Assert.Empty(session.Handle(Reroll, 5));

        // The last omen of a stack is gone.
        var last = Session(Poe2Benches.WellOfSoulsPath, [Desecrated(), omen with { Stack = 1 }]);
        WornStats.SwitchOn(last, 1, omen.TypeHash);
        last.Handle(ToWell(Bag(last)[0]), 2);
        last.Handle(Reveal, 3);
        Assert.Empty(last.MainInventory);
        last.Handle(Reroll, 4);
        Assert.Empty(last.Handle(Reroll, 5));
    }

    [Fact]
    public void Several_unrevealed_modifiers_of_a_corrupted_item_are_revealed_one_after_another()
    {
        if (!Ready) return;
        var session = Session(Poe2Benches.WellOfSoulsPath, [Desecrated(0, Veiled(true, 1), Veiled(false, 2)) with { Craft = new SavedCraft(Corrupted: true) }]);
        session.Handle(ToWell(Bag(session)[0]), 2);
        for (int n = 1; n <= 2; n++)
        {
            session.Handle(Reveal, 3);
            session.Handle(Choose(0), 3);
            Assert.Equal(n, Explicits(At(session, Well)!.Item).Count(m => m.Flags == ItemMod.DesecratedFlag));
        }
    }

    [Fact]
    public void The_well_takes_only_one_item_and_only_an_unrevealed_one()
    {
        if (!Ready) return;
        var session = Session(Poe2Benches.WellOfSoulsPath, [Gear(ItemWorldPoe2.Plain("Ring"), 0, 80, ItemRarity.Rare, "Strength1"), Desecrated(1), Desecrated(2)]);
        var ids = Bag(session);
        Assert.Empty(session.Handle(ToWell(ids[0]), 2));
        Assert.NotEmpty(session.Handle(ToWell(ids[1]), 2));
        Assert.Empty(session.Handle(ToWell(ids[2]), 2));
        Assert.Equal((2, 1), (session.MainInventory.Count, session.BenchItems.Count));
        session.Handle(Close(0x1d), 3);
        Assert.Empty(session.Handle(Reveal, 3));
    }

    [Fact]
    public void A_waystone_takes_the_Preserved_Vertebrae_and_an_Abyss_modifier()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Map" && Mods.Candidates(t.Tags!, 80, Poe2ModTable.Prefix, []).Any()).MaxBy(t => t.DropLevel)!;
        string First(string kind) => Mods.Candidates(type.Tags!, 80, kind, []).First().Mod.Id;
        string bone = "Metadata/Items/Currency/AbyssalBenchTicketWaystone";
        var session = Session(Poe2Benches.WellOfSoulsPath, [Gear(type, 0, 80, ItemRarity.Rare, First(Poe2ModTable.Prefix), First(Poe2ModTable.Suffix)), Stack(bone, x: 4)]);
        Assert.NotEmpty(session.Handle(Hex($"008F 00 {Main:X8} {IdOf(session, bone):X8} {Main:X8} {GearId(session):X8}"), 2));
        Assert.Equal(2, session.Handle(ToWell(GearId(session)), 3).Count);
        session.Handle(Reveal, 4);
        Assert.Equal(3, session.RevealOptions.Count);
        int option = session.RevealOptions.ToList().FindIndex(o => Mods.ByHash(o.Hash)!.Id.StartsWith("MapAbyss", StringComparison.Ordinal));
        Assert.True(option >= 0);
        ushort hash = session.RevealOptions[option].Hash;
        Assert.Single(session.Handle(Hex($"027B 00 {option:X2}"), 5));
        Assert.Equal(hash, Explicits(At(session, Well)!.Item)[^1].Hash);
    }

    // ClientStrings VeiledItemCannotBeModifiedError.
    [Fact]
    public void An_item_in_the_well_cannot_be_modified()
    {
        if (!Ready) return;
        var mark = ForgemarkFor("Ring", f => !f.Bloodmark && !f.Upgrades && f.MinimumModLevel == 50);
        var session = Session(Poe2Benches.WellOfSoulsPath, [Desecrated(), Stack(Poe2Crafting.VaalOrb, x: 5), Stack(mark.Id, x: 6)]);
        session.Handle(ToWell(GearId(session)), 2);
        string before = Json(session.SavedItems);
        uint ring = At(session, Well)!.Id;
        Assert.Empty(session.Handle(Hex($"008F 00 {Main:X8} {IdOf(session, Poe2Crafting.VaalOrb):X8} {Well:X8} {ring:X8}"), 3));
        Assert.Empty(session.Handle(Hex($"809D 00 {Main:X8} {IdOf(session, mark.Id):X8} {Well:X8} {ring:X8} {0:X8}"), 3));
        Assert.Equal(before, Json(session.SavedItems));
    }

    // ---- Forgemarks and the league's Reforging Bench ------------------------------------------------------------------

    static Poe2CraftingData.Forgemark ForgemarkFor(string className, Func<Poe2CraftingData.Forgemark, bool> which) =>
        CraftingData.Forgemarks.Values.First(f => f.Classes.Contains(className) && ItemWorldPoe2.Types.ContainsKey(f.Id) && which(f));

    static uint IdOf(InstanceSessionPoe2 s, string id) => s.MainInventory.First(e => TypeOf(e.Item).Id == id).Id;
    static uint GearId(InstanceSessionPoe2 s) => s.MainInventory.First(e => e.Item.Rarity != ItemRarity.Normal).Id;

    [Fact]
    public void A_forgemark_holds_the_modifiers_place_and_the_bench_makes_it_fractured()
    {
        if (!Ready) return;
        var mark = ForgemarkFor("Ring", f => !f.Bloodmark && !f.Upgrades && f.MinimumModLevel == 0);
        var item = Gear(ItemWorldPoe2.Plain("Ring"), 0, 60, ItemRarity.Rare, "IncreasedLife1", "Strength1", "FireResist1");
        var session = LeagueBench(item, Stack(mark.Id, 3, x: 4));
        Assert.Empty(session.Handle(ToLeague(GearId(session)), 2));       // no Forgemark on it yet
        Assert.Equal(2, session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 1), 2).Count);
        var marked = session.MainInventory.First(e => e.Id == GearId(session)).Item;
        Assert.Equal("ReforgedSuffix1", Mods.ByHash(Explicits(marked)[1].Hash)!.Id);
        Assert.Equal(mark.Hash, Explicits(marked)[1].Values[0]);
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 1), 2));   // already one
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 7), 2));   // no such modifier
        Assert.Equal(2, session.MainInventory.First(e => TypeOf(e.Item).Id == mark.Id).Item.StackSize);
        session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 2), 2);

        session.Handle(ToLeague(GearId(session)), 3);
        Assert.Single(session.Handle(LeagueReforge, 3));
        var made = At(session, League)!.Item;
        Assert.Equal((2, 3), ((int)made.FracturedCount, Explicits(made).Count));
        Assert.Equal(Mods.ById("IncreasedLife1")!.Hash, Explicits(made)[2].Hash);
        Assert.All(Explicits(made).Take(2), m => Assert.Equal(Poe2ModTable.Suffix, Mods.KindOf(m)));
        Assert.Equal(3, Explicits(made).Select(m => Mods.ByHash(m.Hash)!.Families[0]).Distinct().Count());
        Assert.Empty(session.Handle(LeagueReforge, 4));                   // no mark left
        // Saved as it is, and no Forgemark goes on it again.
        var again = LeagueBench([.. session.SavedItems]);
        Assert.Equal(2, At(again, League)!.Item.FracturedCount);
        again.Handle(FromLeague(At(again, League)!.Id), 5);
        Assert.Empty(again.Handle(Mark(IdOf(again, mark.Id), GearId(again), 2), 5));
    }

    [Fact]
    public void An_upgrading_forgemark_gives_the_next_tier_whatever_the_item_level()
    {
        if (!Ready) return;
        var mark = ForgemarkFor("Ring", f => f.Upgrades);
        var ring = ItemWorldPoe2.Plain("Ring");
        var session = LeagueBench(Gear(ring, 0, Math.Max(1, mark.MinimumModLevel), ItemRarity.Magic, "Strength1"), Stack(mark.Id, x: 4));
        session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 0), 2);
        session.Handle(ToLeague(GearId(session)), 3);
        session.Handle(LeagueReforge, 3);
        Assert.Equal("Strength2", Mods.ByHash(Assert.Single(Explicits(At(session, League)!.Item)).Hash)!.Id);
        // At the top tier it is refused and kept.
        string top = Mods.Ladder(Mods.ById("Strength1")!, Poe2ModTable.TagsOf(ring))[0].Id;
        session = LeagueBench(Gear(ring, 0, 35, ItemRarity.Magic, top), Stack(mark.Id, x: 4));
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 0), 2));
        Assert.Equal(2, session.MainInventory.Count);
    }

    [Fact]
    public void A_bloodmark_goes_on_one_suffix_and_becomes_a_bloodforged_modifier()
    {
        if (!Ready) return;
        var tags = Poe2ModTable.TagsOf(ItemWorldPoe2.Plain("Ring"));
        var mark = ForgemarkFor("Ring", f => f.Bloodmark && f.SuffixOnly && Mods.Mods.Any(m => m.Source == Poe2Crafting.BloodforgedPool && m.HasModTag(f.Tag!) && Poe2ModTable.Weight(m, tags) > 0));
        var session = LeagueBench(Gear(ItemWorldPoe2.Plain("Ring"), 0, 82, ItemRarity.Rare, "IncreasedLife1", "Strength1", "FireResist1"), Stack(mark.Id, 2, x: 4));
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 0), 2));   // a prefix
        session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 1), 2);
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 2), 2));   // a second one
        session.Handle(ToLeague(GearId(session)), 3);
        session.Handle(LeagueReforge, 3);
        var made = At(session, League)!.Item;
        Assert.Equal(1, made.FracturedCount);
        Assert.Equal(Poe2Crafting.BloodforgedPool, Mods.ByHash(Explicits(made)[0].Hash)!.Source);
    }

    // Every Bloodmark on every class it names: Komaki's names some (claw, axes, flail, sceptre) without a modifier for them.
    [Fact]
    public void A_bloodmark_is_refused_and_kept_where_no_reforging_could_make_anything_of_it()
    {
        if (!Ready) return;
        int refused = 0, made = 0;
        foreach (var mark in CraftingData.Forgemarks.Values.Where(f => f.Bloodmark))
            foreach (var type in mark.Classes.Select(c => ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.ClassName == c && Poe2Items.IsGeneralGearBase(t) && ItemRecord.CanSerialize(t.Components))).OfType<Poe2Items.ItemType>())
            {
                var session = LeagueBench(Gear(type, 0, 82, ItemRarity.Magic, "Strength1"), Stack(mark.Id, x: 6));
                bool any = Mods.Mods.Any(m => m.Source == Poe2Crafting.BloodforgedPool && m.HasModTag(mark.Tag!) && m.Kind == Poe2ModTable.Suffix && m.Level <= 82
                    && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(type)) > 0);
                string before = Json(session.SavedItems);
                bool taken = session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 0), 2).Any();
                Assert.Equal((mark.Id, type.ClassName, any), (mark.Id, type.ClassName, taken));
                if (!taken) { refused++; Assert.Equal(before, Json(session.SavedItems)); continue; }
                session.Handle(ToLeague(GearId(session)), 3);
                session.Handle(LeagueReforge, 3);
                Assert.Equal(1, At(session, League)!.Item.FracturedCount);
                made++;
            }
        Assert.True(made > 0);
        Assert.False(refused > 0);      // 1.0.1 has a modifier of each bloodline for every class it names
    }

    [Theory]
    [InlineData("level")]
    [InlineData("class")]
    [InlineData("corrupted")]
    [InlineData("mirrored")]
    [InlineData("unidentified")]
    [InlineData("fractured")]
    [InlineData("minimum")]
    public void A_forgemark_is_refused_and_kept(string why)
    {
        if (!Ready) return;
        var mark = ForgemarkFor("Ring", f => !f.Bloodmark && !f.Upgrades && (why == "minimum" ? f.MinimumModLevel > 0 : f.MinimumModLevel == 0));
        var item = Gear(ItemWorldPoe2.Plain(why == "class" ? "Boots" : "Ring"), 0, why == "level" ? 65 : why == "minimum" ? mark.MinimumModLevel - 1 : 60,
            ItemRarity.Rare, "IncreasedLife1", "Strength1");
        item = why switch
        {
            "corrupted" => item with { Craft = new SavedCraft(Corrupted: true) },
            "mirrored" => item with { Craft = new SavedCraft(Mirrored: true) },
            "fractured" => item with { Craft = new SavedCraft(Fractured: 1) },
            "unidentified" => item with { Unidentified = true },
            _ => item,
        };
        var session = LeagueBench(item, Stack(mark.Id, x: 6));
        string before = Json(session.SavedItems);
        Assert.Empty(session.Handle(Mark(IdOf(session, mark.Id), GearId(session), 1), 2));
        Assert.Equal(before, Json(session.SavedItems));
    }

    [Theory]
    [InlineData(2, 3, 4, 9)]
    [InlineData(3, 4, 5, 10)]
    public void Three_tablets_add_up_their_uses_to_ten_at_most(int first, int second, int third, int uses)
    {
        if (!Ready) return;
        var type = Type("Metadata/Items/TowerAugment/BreachAugment");
        SavedItem Tablet(int x, int left) => Gear(type, x, 70, ItemRarity.Magic, "TowerPackSizeIncrease1") with { Implicits = [new(type.Implicits![0].Hash, [left])] };
        var made = Made(Three(Tablet(0, first), Tablet(2, second), Tablet(4, third)))!;
        Assert.Equal(type.Hash, made.TypeHash);
        Assert.Equal(uses, Assert.Single(made.Mods, x => x.Section == ModSection.Implicit).Values[0]);
        Assert.InRange(Explicits(made).Count, 1, 2);
    }

    // ---- The people who hand the benches out, and Gem Reshaping ------------------------------------------------------

    static byte[] Option(int index) => Hex($"00A1 00 {index:X2}");

    // A person of the game's own table beside the player, spoken to.
    static InstanceSessionPoe2? Speaking(string person, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems, uint gold, params string[] flags) =>
        Speaking(person, items, onItems, gold, null, flags);

    static InstanceSessionPoe2? Speaking(string person, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems, uint gold, Action<uint, uint>? onProgress, string[] flags, Action<SavedWithItems>? together = null)
    {
        if (Poe2ServerObjects.LoadLater(PresetWorldPoe2.Table("server-objects-later.json")).FirstOrDefault(t => t.Id == person) is not { } type) return null;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: ItemWorldPoe2.Types, items: items, onItems: onItems, mods: Mods, gemTable: PresetWorldPoe2.Gems,
            serverObjects: [Poe2ServerObjects.Of(type, 210, 200)], questFlags: flags, quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: gold, onProgress: onProgress)
        { Benches = true, CraftingData = CraftingData, OnWithItems = together };
        session.Handle(AreaGenerated, 0);
        Open(session);
        return session;
    }

    [Theory]
    [InlineData("Metadata/NPC/Four_Act1/Renly", 24, "Met-Renly", "CraftingBenchToolsHeld", Poe2QuestObjects.BenchTools, Poe2Benches.ToolsUsed)]
    [InlineData("Metadata/NPC/Four_Act3/OswaldZigguratEncampment", 11, "OswaldG3IntroSeen", "TreasureVaultHamerHeld", "Metadata/Items/QuestItems/Gallows/Act3/VaalForgermasterHammer", Poe2Benches.VaalHammerUsed)]
    [InlineData("Metadata/NPC/League/Conquerors/VarekTown", 7, "ConquerorsVarekRescued", "ConquerorsReforgingHammerHeld", "Metadata/Items/QuestItems/Gallows/Conquerors/ReforgingHammer", Poe2Benches.LeagueBenchUnlocked)]
    public void The_quest_item_handed_in_unlocks_its_bench(string person, int option, string there, string held, string item, string unlocks)
    {
        if (!Ready) return;
        if (Speaking(person, [], null, 0, there) is not { } without) return;
        without.Handle(Option(option), 2);
        Assert.NotEqual(0u, without.TalkingTo);
        Assert.DoesNotContain(unlocks, without.QuestFlags);

        var saves = new List<IReadOnlyList<SavedItem>>();
        var session = Speaking(person, [Stack(item)], saves.Add, 0, there, held)!;
        session.Handle(Option(option), 2);
        Assert.Contains(unlocks, session.QuestFlags);
        Assert.Empty(session.MainInventory);
        Assert.Empty(saves[^1]);
    }

    const string Mentor = "Metadata/NPC/Four_Act1/HoodedMentor";
    const uint Reshaping = 134;
    static byte[] ToReshape(uint item) => Hex($"8122 00 {item:X8} 00 00");
    static byte[] FromReshape(uint item) => Hex($"8122 00 {item:X8} 00 01");
    static byte[] Reshape => Hex($"826E 00");
    static Poe2Gems.Gem GemOf(string name) => PresetWorldPoe2.Gems.FindHash(ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Components.Contains("SkillGem")).Hash)!;

    static SavedItem LooseGem(Poe2Gems.Gem gem, int level, SavedCraft? craft = null) => new(Main, 0, 0, gem.Hash, 1,
        Craft: craft, GemExperience: gem.ItemExperience(level));

    static InstanceSessionPoe2? Reshaper(uint gold, Action<IReadOnlyList<SavedItem>>? onItems, params SavedItem[] items) => Reshaper(gold, onItems, null, items);

    static InstanceSessionPoe2? Reshaper(uint gold, Action<IReadOnlyList<SavedItem>>? onItems, Action<uint, uint>? onProgress, SavedItem[] items)
    {
        if (Speaking(Mentor, items, onItems, gold, onProgress, ["UnaFindTheSeedSeen"]) is not { } session) return null;
        Assert.Contains(session.Handle(Option(12), 2), m => Convert.ToHexString(m).StartsWith("00980057", StringComparison.Ordinal));
        Assert.Equal(InstanceBenchesPoe2.GemReshapingUi, session.BenchUi);
        return session;
    }

    [Theory]
    [InlineData("Fireball", 13, 1310)]
    [InlineData("Fireball", 1, 11)]
    public void A_gem_becomes_the_uncut_gem_of_its_level_for_its_gold(string name, int level, int cost)
    {
        if (!Ready || CraftingData.UncutGold.Count == 0) return;
        var saves = new List<IReadOnlyList<SavedItem>>();
        uint? savedGold = null;
        if (Reshaper((uint)cost, saves.Add, (_, gold) => savedGold = gold, [LooseGem(GemOf(name), level, new SavedCraft(Quality: 12, GemSockets: 4))]) is not { } session) return;
        uint gem = Assert.Single(Bag(session));
        Assert.Equal(2, session.Handle(ToReshape(gem), 3).Count);
        Assert.Empty(session.MainInventory);
        Assert.Equal((Reshaping, 12), (saves[^1].Single().InventoryId, saves[^1].Single().Craft!.Quality));     // lies there after a new login
        Assert.Equal(2, session.Handle(Reshape, 4).Count);
        var made = At(session, Reshaping)!;
        Assert.Equal((made.Item.TypeHash, 0u), (saves[^1].Single().TypeHash, savedGold!.Value));     // both saved at once
        Assert.Equal(level, PresetWorldPoe2.Gems.UncutByHash(made.Item.TypeHash)!.Tier);
        Assert.Equal((0u, 0, 1), (session.Gold, made.Item.Quality, made.Item.StackSize));
        Assert.EndsWith($"/SkillGemUncut{level}", TypeOf(made.Item).Id);
        Assert.Empty(session.Handle(Reshape, 5));                                // an uncut gem is no gem to reshape
        Assert.Equal(2, session.Handle(FromReshape(made.Id), 6).Count);
        Assert.Equal(made.Item.TypeHash, Assert.Single(saves[^1]).TypeHash);
        Assert.Equal(Main, saves[^1][0].InventoryId);
    }

    [Fact]
    public void The_uncut_gem_and_its_gold_are_one_save()
    {
        if (!Ready || CraftingData.UncutGold.Count == 0) return;
        var (saves, together, alone) = (new List<IReadOnlyList<SavedItem>>(), new List<SavedWithItems>(), new List<uint>());
        if (Speaking(Mentor, [LooseGem(GemOf("Fireball"), 13)], saves.Add, 1310, (_, gold) => alone.Add(gold), ["UnaFindTheSeedSeen"], together.Add) is not { } session) return;
        session.Handle(Option(12), 2);
        session.Handle(ToReshape(Bag(session)[0]), 3);
        saves.Clear();
        together.Clear();
        Assert.Equal(2, session.Handle(Reshape, 4).Count);
        Assert.Equal(0u, Assert.Single(together).Progress!.Gold);
        Assert.Equal(At(session, Reshaping)!.Item.TypeHash, Assert.Single(Assert.Single(saves)).TypeHash);
        Assert.Empty(alone);
    }

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void A_support_gem_becomes_the_uncut_support_gem_of_its_tier_and_a_spirit_gem_one_of_at_least_4(int part, int parts)
    {
        if (!Ready || CraftingData.UncutGold.Count == 0) return;
        foreach (var gem in InPartsAttribute.Of(PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SkillKind && ItemWorldPoe2.Types.Values.Any(t => t.Hash == g.Hash)), part, parts))
        {
            int lowest = gem.CraftingLevel >= 0 ? gem.CraftingLevel : gem.SupportData?.CraftingLevel ?? 0;
            if (Reshaper(1_000_000, null, LooseGem(gem, 1)) is not { } session) return;
            bool laid = session.Handle(ToReshape(Bag(session)[0]), 3).Count == 2;
            Assert.Equal(lowest > 0, laid);                                      // a lineage support is never cut
            if (!laid) continue;
            session.Handle(Reshape, 4);
            var uncut = PresetWorldPoe2.Gems.UncutByHash(At(session, Reshaping)!.Item.TypeHash)!;
            Assert.Equal((gem.Kind, gem.Kind == Poe2Gems.SupportKind ? lowest : 4), (uncut.Kind, uncut.Tier));
            Assert.Equal(1_000_000u - (uint)CraftingData.UncutGold[uncut.Id], session.Gold);
        }
    }

    [Fact]
    public void Gem_reshaping_refuses_and_keeps_everything()
    {
        if (!Ready || CraftingData.UncutGold.Count == 0) return;
        var gem = GemOf("Fireball");
        if (Reshaper(1309, null, LooseGem(gem, 13)) is not { } poor) return;
        poor.Handle(ToReshape(Bag(poor)[0]), 3);
        string before = Json(poor.SavedItems);
        poor.Handle(Reshape, 4);
        Assert.Equal((before, 1309u), (Json(poor.SavedItems), poor.Gold));

        foreach (var item in new[] { LooseGem(gem, 13, new SavedCraft(Corrupted: true)), LooseGem(gem, 13, new SavedCraft(Mirrored: true)), Stack(Poe2Crafting.VaalOrb),
            LooseGem(gem, 13, new SavedCraft(GemSockets: 2, InherentSupports: new Dictionary<int, SavedItem> { [0] = LooseGem(PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind), 1) })) })
        {
            var session = Reshaper(100_000, null, item)!;
            Assert.Empty(session.Handle(ToReshape(Bag(session)[0]), 3));
            session.Handle(Reshape, 4);
            Assert.Equal(100_000u, session.Gold);
            Assert.Empty(session.BenchItems);
            Assert.Single(session.MainInventory);
        }

        // The window closed: neither moved nor reshaped.
        var closed = Reshaper(100_000, null, LooseGem(gem, 13))!;
        closed.Handle(Close(InstanceBenchesPoe2.GemReshapingUi), 3);
        Assert.Empty(closed.Handle(ToReshape(Bag(closed)[0]), 4));
        Assert.Empty(closed.Handle(Reshape, 5));
        Assert.Single(closed.MainInventory);
        // Closed with the gem inside: it stays as it is.
        var left = Reshaper(100_000, null, LooseGem(gem, 13))!;
        left.Handle(ToReshape(Bag(left)[0]), 3);
        left.Handle(Close(InstanceBenchesPoe2.GemReshapingUi), 4);
        before = Json(left.SavedItems);
        left.Handle(Reshape, 5);
        Assert.Equal((before, 100_000u), (Json(left.SavedItems), left.Gold));
    }

    // ---- Instilling ---------------------------------------------------------------------------------------------------

    const string Madox = "ElderMadoxHub";
    const uint EmotionCells = 37, InstilledCell = 38;
    static byte[] ToInstil(uint item, bool slot) => Hex($"0114 00 {item:X8} 01 {(slot ? 1 : 0):X2} 00 00000000");
    static byte[] FromInstil(uint item, bool slot) => Hex($"0114 00 {item:X8} 00 {(slot ? 1 : 0):X2} 00 00000000");
    static byte[] Instil => Hex($"029F 00 00000000");

    // The emotions of a recipe for the passive skill, as Ids.
    static string[] EmotionsFor(ushort passive)
    {
        var table = CraftingData.Instilling!;
        var (a, b, c) = table.Recipes.First(r => r.Value == passive).Key;
        return [table.Emotions[a], table.Emotions[b], table.Emotions[c]];
    }

    static InstanceSessionPoe2? Instiller(Action<IReadOnlyList<SavedItem>>? onItems, params SavedItem[] items)
    {
        string? id = Poe2ServerObjects.LoadLater(PresetWorldPoe2.Table("server-objects-later.json")).FirstOrDefault(t => t.Id.EndsWith("/" + Madox, StringComparison.Ordinal))?.Id;
        if (id is null || Speaking(id, items, onItems, 0) is not { } session) return null;
        Assert.Contains(session.Handle(Option(10), 2), m => Convert.ToHexString(m).StartsWith("00980022", StringComparison.Ordinal));
        Assert.Equal(InstanceBenchesPoe2.InstillingUi, session.BenchUi);
        return session;
    }

    static void Lay(InstanceSessionPoe2 session, string[] emotions)
    {
        foreach (string e in emotions)
            Assert.Equal(2, session.Handle(ToInstil(IdOf(session, e), slot: false), 3).Count);
    }

    static ItemMod[] Enchants(InstanceSessionPoe2 s) => [.. At(s, InstilledCell)!.Item.Mods.Where(m => m.Section == ModSection.Enchant)];

    [Fact]
    public void Three_emotions_in_their_order_give_an_amulet_a_passive_skill()
    {
        if (!Ready || CraftingData.Instilling is not { } table) return;
        // A recipe that gives something else in another order.
        var (key, passive) = table.Recipes.First(r => r.Key.Item1 != r.Key.Item3 && table.Recipes.TryGetValue((r.Key.Item3, r.Key.Item2, r.Key.Item1), out ushort o) && o != r.Value);
        ushort other = table.Recipes[(key.Item3, key.Item2, key.Item1)];
        string[] forward = [table.Emotions[key.Item1], table.Emotions[key.Item2], table.Emotions[key.Item3]];
        var saves = new List<IReadOnlyList<SavedItem>>();
        var amulet = Gear(ItemWorldPoe2.Plain("Amulet"), 0, 80, ItemRarity.Rare, "Strength1");
        if (Instiller(saves.Add, [amulet, .. forward.Distinct().Select((e, i) => Stack(e, 10, x: i + 2))]) is not { } session) return;
        Assert.Equal(2, session.Handle(ToInstil(GearId(session), slot: true), 3).Count);
        Assert.Empty(session.Handle(Instil, 4));                               // no emotions yet
        Lay(session, forward[..2]);
        Assert.Equal(2, saves[^1].Count(i => i.InventoryId == EmotionCells));     // where they lie is saved
        Assert.Empty(session.Handle(Instil, 4));                               // two
        Lay(session, forward[2..]);
        Assert.Empty(session.Handle(ToInstil(IdOf(session, forward[0]), slot: false), 4));   // no fourth cell
        Assert.Equal(4, session.Handle(Instil, 5).Count);
        var made = Assert.Single(Enchants(session));
        Assert.Equal((table.Mods[0], (int)passive), (made.Hash, made.Values[0]));
        Assert.Null(At(session, EmotionCells));
        Assert.Equal(27 - (forward.Distinct().Count() == 2 ? 10 : 0), session.MainInventory.Sum(e => e.Item.StackSize));
        // After a new login the skill is still on it.
        Assert.Equal(passive, Assert.Single(Session(null, session.SavedItems).BenchItems.Single(b => b.InventoryId == InstilledCell).Entry.Item.Mods,
            m => m.Section == ModSection.Enchant).Values[0]);
        Assert.Contains(saves[^1], i => i.InventoryId == InstilledCell && i.Craft!.Enchants!.Single().Values[0] == passive);

        Lay(session, [.. forward.Reverse()]);                                   // another takes its place
        Assert.Equal(4, session.Handle(Instil, 6).Count);
        Assert.Equal(other, Assert.Single(Enchants(session)).Values[0]);
        Assert.Equal(2, session.Handle(FromInstil(At(session, InstilledCell)!.Id, slot: true), 7).Count);
        Assert.Single(Explicits(session.MainInventory.First(e => e.Item.Rarity == ItemRarity.Rare).Item));
        Assert.Empty(session.BenchItems);
    }

    [Fact]
    public void Instilling_refuses_what_the_client_refuses_and_keeps_everything()
    {
        if (!Ready || CraftingData.Instilling is not { } table) return;
        var amulet = Gear(ItemWorldPoe2.Plain("Amulet"), 0, 80, ItemRarity.Rare, "Strength1");
        foreach (var item in new[] { amulet with { Craft = new SavedCraft(Corrupted: true) }, amulet with { Craft = new SavedCraft(Mirrored: true) },
            Gear(ItemWorldPoe2.Plain("Ring"), 0, 80, ItemRarity.Rare, "Strength1") })
        {
            if (Instiller(null, item, Stack(Poe2Crafting.VaalOrb, x: 4)) is not { } session) return;
            string before = Json(session.SavedItems);
            Assert.Empty(session.Handle(ToInstil(GearId(session), slot: true), 3));
            Assert.Empty(session.Handle(ToInstil(IdOf(session, Poe2Crafting.VaalOrb), slot: false), 3));   // no emotion
            Assert.Empty(session.Handle(Instil, 4));
            Assert.Equal(before, Json(session.SavedItems));
        }
        // Closed, the window takes nothing.
        string[] emotions = EmotionsFor(table.Recipes.Values.First());
        var closed = Instiller(null, [amulet, .. emotions.Distinct().Select((e, i) => Stack(e, 3, x: i + 2))])!;
        closed.Handle(ToInstil(GearId(closed), slot: true), 3);
        Lay(closed, emotions);
        closed.Handle(Close(InstanceBenchesPoe2.InstillingUi), 4);
        Assert.Empty(closed.Handle(Instil, 5));
        Assert.Equal((1, 3), (closed.BenchItems.Count(b => b.InventoryId == InstilledCell), closed.BenchItems.Count(b => b.InventoryId == EmotionCells)));
        Assert.Equal(4, closed.SavedItems.Count(i => i.InventoryId is EmotionCells or InstilledCell));
    }

    // A helmet cannot be instilled until a Raven-Touched Shard is in its socket (SoulCoreStats: local_item_can_be_instilled).
    [Fact]
    public void A_helmet_with_a_Raven_Touched_Shard_is_instilled_like_an_amulet()
    {
        if (!Ready || CraftingData.Instilling is not { } table) return;
        const string shard = "Metadata/Items/SoulCores/AugmentAnoint";
        ushort passive = table.Recipes.Values.First();
        string[] emotions = EmotionsFor(passive);
        foreach (uint socketed in new[] { 0u, ItemWorldPoe2.Types[shard].Hash })
        {
            var helmet = Gear(ItemWorldPoe2.Plain("Helmet"), 0, 80, ItemRarity.Rare, "Strength1") with { Craft = new SavedCraft(Sockets: [socketed]) };
            if (Instiller(null, [helmet, .. emotions.Distinct().Select((e, i) => Stack(e, 3, x: i + 3))]) is not { } session) return;
            Assert.Equal(socketed == 0 ? 0 : 2, session.Handle(ToInstil(GearId(session), slot: true), 3).Count);
            if (socketed == 0) continue;
            Lay(session, emotions);
            Assert.NotEmpty(session.Handle(Instil, 4));
            Assert.Equal(passive, Assert.Single(Enchants(session)).Values[0]);
            Assert.Equal(socketed, At(session, InstilledCell)!.Item.Sockets[0].Gem!.TypeHash);
        }
    }

    // "Only Runes / Only Soul Cores can be Socketed in this item", "You can only Socket Ruby Jewels in this item".
    [Theory]
    [InlineData("Runeseeker's Call", true, false)]
    [InlineData("Atziri's Splendour", false, true)]
    public void A_unique_takes_only_the_augments_it_names(string name, bool runes, bool cores)
    {
        if (!Ready || ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(1), 80) is not { } unique) return;
        var type = TypeOf(unique);
        if (name == "Runeseeker's Call") Assert.Equal(5, unique.Sockets.Count);
        var item = unique with { Sockets = Poe2Items.AugmentSockets(1) };
        int Taken(string kind) => CraftingData.SoulCores.Count(c => c.Type == kind && ItemWorldPoe2.Types.ContainsKey(c.Id) && Poe2Crafting.Apply(c.Id, item, type,
            new(Mods, new Random(1)) { Data = CraftingData, Uniques = ItemWorldPoe2.Uniques, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) }) is not null);
        Assert.Equal((runes, cores), (Taken("Rune") > 0, Taken("SoulCore") > 0));
    }

    // A belt's own class gives it no augment socket and the Artificer's Orb none either; as a body armour it takes a Body Rune's life.
    [Fact]
    public void Darkness_Enthroned_has_two_sockets_that_work_as_a_body_armours()
    {
        if (!Ready || ItemWorldPoe2.Uniques.Create("Darkness Enthroned", ItemWorldPoe2.Types, new Random(1), 80) is not { } belt) return;
        const string rune = "Metadata/Items/SoulCores/RuneLife";
        Assert.Equal(2, belt.Sockets.Count);
        Poe2Crafting.Context At(int socket) => new(Mods, new Random(1)) { Data = CraftingData, Uniques = ItemWorldPoe2.Uniques,
            TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id), ClickedSocket = socket };
        var held = Poe2Crafting.Apply(rune, Poe2Crafting.Apply(rune, belt, TypeOf(belt), At(0))!.Item, TypeOf(belt), At(1))!.Item;
        int more = belt.Mods.SelectMany(m => m.Values).Max();
        int life = Poe2ItemProperties.Stats(held, TypeOf(belt), Mods, ItemWorldPoe2.Uniques, ItemWorldPoe2.Types.Values.GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First()))
            .Where(s => s.Id == "base_maximum_life").Sum(s => s.Value);
        Assert.Equal(2 * (60 + 60 * more / 100), life);
    }

    [Theory]
    [InlineData("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace14", 3, 3)]       // "Has 3 Sockets"
    [InlineData("Metadata/Items/Armours/Helmets/FourHelmetStrInt6VerisiumUnique1", 3, 3)]
    [InlineData("Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword10", 0, 2)]     // "+1 to maximum Sockets"
    [InlineData("Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1", 0, 1)]
    public void A_bases_implicit_gives_sockets_or_room_for_one_more(string id, int own, int most)
    {
        if (!Ready || !ItemWorldPoe2.Types.TryGetValue(id, out var type)) return;
        var item = Poe2Items.Create(type) with { ItemLevel = 80 };
        Assert.Equal(own, item.Sockets.Count);
        for (int i = 0; i < 4; i++)
            item = Poe2Crafting.Apply(Poe2Crafting.ArtificersOrb, item, type, new(Mods, new Random(1)) { Data = CraftingData, Uniques = ItemWorldPoe2.Uniques })?.Item ?? item;
        Assert.Equal(most, item.Sockets.Count);
    }

    [Theory]
    [InlineData("Safrin's Resolve", "Ruby")]
    [InlineData("Zaida's Longevity", "Emerald")]
    [InlineData("Eshtera's Path", "Sapphire")]
    public void A_ring_takes_only_the_jewel_it_names(string name, string jewel)
    {
        if (!Ready || ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(1), 80) is not { } ring) return;
        Assert.Equal(Poe2Items.JewelSocketColour, Assert.Single(ring.Sockets).Colour);
        var taken = ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsJewel(t) && Poe2Crafting.JewelAllowed(t.Hash, ring, TypeOf(ring), Mods, ItemWorldPoe2.Uniques));
        Assert.Equal(jewel, Assert.Single(taken).Name);
    }

    [Fact]
    public void An_Essence_of_Delirium_puts_a_passive_skill_on_a_body_armour()
    {
        if (!Ready || CraftingData.Instilling is not { } table) return;
        var type = ItemWorldPoe2.Plain("Body Armour");
        var item = Poe2Items.Create(type) with { Rarity = ItemRarity.Rare, ItemLevel = 80 };
        item = item with { Mods = [.. item.Mods, new ItemMod(ModSection.Explicit, Mods.ById("Strength1")!.Hash, [5])] };
        var seen = Enumerable.Range(1, 20).Select(seed => Poe2Crafting.Apply("Metadata/Items/Currency/CurrencyCorruptedEssenceDelirium", item, type,
            new(Mods, new Random(seed)) { Data = CraftingData })!.Item.Mods.Single(m => m.Hash == table.EssenceMod).Values[0]).ToList();
        Assert.All(seen, v => Assert.Contains((ushort)v, table.Recipes.Values));
        Assert.True(seen.Distinct().Count() > 10);
    }

    // Worn, the amulet gives what the passive skill gives, and no more when the tree has it too.
    [Fact]
    public void A_worn_amulet_allocates_its_passive_skill()
    {
        if (!Ready || CraftingData.Instilling is not { } table) return;
        var passives = Poe2Passives.Load(PresetWorldPoe2.Table("passives.json"));
        var node = table.Recipes.Values.Select(passives.Find).First(n => n is not null && n.Stats.Any(s => s is { Id: "base_strength", Value: > 0 }))!;
        int strength = node.Stats.Where(s => s.Id == "base_strength").Sum(s => s.Value);
        // One the character can wear: what it does not meet gives nothing.
        var armour = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Requirements is null && Item.CanSerialize(t.Components));
        int Strength(int? value, ushort? tree = null, int times = 1, int place = 0, bool essence = false)
        {
            var amulet = Gear(ItemWorldPoe2.Plain("Amulet"), 0, 80, ItemRarity.Normal) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow), Implicits = null };
            if (value is int v) amulet = amulet with { Craft = new SavedCraft(Enchants: [.. Enumerable.Repeat(new SavedMod(table.Mods[place], [v]), times)]) };
            if (essence) amulet = Gear(armour, 0, 80, ItemRarity.Rare) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow), Implicits = null, Mods = [new SavedMod(table.EssenceMod, [value ?? 0])] };
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), levelStarts: [0, 1, 2],
                itemTypes: ItemWorldPoe2.Types, items: [amulet], mods: Mods, gemTable: PresetWorldPoe2.Gems, passiveNodes: passives, passives: tree is { } t ? [t] : [])
                { CraftingData = CraftingData };
            return s.Sheet.Strength;
        }
        Assert.Equal(Strength(null) + strength, Strength(node.GraphId));
        Assert.Equal(Strength(null) + strength, Strength(node.GraphId, node.GraphId));
        Assert.Equal(Strength(null) + strength, Strength(node.GraphId, times: 2));     // twice on one item counts once
        // Each of the places an amulet with room for more has, and the body armour's of an Essence of Delirium.
        Assert.Equal(4, table.Mods.Count);
        for (int place = 1; place < 4; place++) Assert.Equal(Strength(null) + strength, Strength(node.GraphId, place: place));
        Assert.Equal(Strength(null, essence: true) + strength, Strength(node.GraphId, essence: true));
    }
}
