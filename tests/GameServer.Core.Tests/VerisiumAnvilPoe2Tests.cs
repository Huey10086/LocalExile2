using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Verisium Anvil through the client's messages on the real 1.0 tables: unlocked by Farrow, an item laid in, forged for
/// its materials, every refusal without a loss (Agents/docs/poe2-crafting-systems.md).</summary>
[Collection(SharedState.Name)]
public class VerisiumAnvilPoe2Tests : SharedState
{
    const uint Main = 1, Anvil = 17;
    const string Verisium = "Metadata/Items/Currency/CurrencyVerisiumMetal1", Cuirass = "Metadata/Items/Armours/BodyArmours/FourBodyStr1",
        Farrow = "Metadata/NPC/League/Expedition/FarrowTown_Sitting_Kingsmarch", Collected = "ExpeditionAct1DungeonVerisiumCollected";

    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static Poe2CraftingData Data => Loaded.Value;
    static bool Ready => ItemWorldPoe2.Ready && Data.Runeforgings.Count > 0;
    static Poe2Items.ItemType Type(string id) => ItemWorldPoe2.Types[id];

    public VerisiumAnvilPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static byte[] Hex(FormattableString s) => Convert.FromHexString(FormattableString.Invariant(s).Replace(" ", ""));
    static byte[] In(uint item) => Hex($"0109 00 {item:X8} 80");
    static byte[] Back(uint item) => Hex($"0109 00 {item:X8} 00");
    static byte[] Forge => Hex($"017E 00");
    static byte[] Click => Hex($"01A5 00 2000C266 0400 FF 08 00001001 000000D2 000000C8");

    static SavedItem Metal(int count, int x = 6) => new(Main, (byte)x, 0, Type(Verisium).Hash, count);
    static SavedItem Rare(string type, params string[] mods) =>
        ItemWorldPoe2.Item(Type(type), mods.Select(m => ItemWorldPoe2.Mod(m)), quality: 12, sockets: [Type("Metadata/Items/SoulCores/RuneFire").Hash, 0]) with { ItemLevel = 60 };

    static InstanceSessionPoe2 Session(ServerObjectPoe2 beside, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems, params string[] flags) => Session(beside, items, onItems, null, null, flags);

    static InstanceSessionPoe2 Session(ServerObjectPoe2 beside, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems, Action<SavedWithItems>? together,
        Action<IReadOnlyCollection<string>>? onFlags, string[] flags)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: ItemWorldPoe2.Types, items: items, onItems: onItems, mods: ItemWorldPoe2.Mods, gemTable: PresetWorldPoe2.Gems,
            serverObjects: [beside], questFlags: flags, onQuestFlags: onFlags, quests: Poe2Quests.Empty, area: Poe2Areas.ById("G4_town"))
        { Benches = true, CraftingData = Data, OnWithItems = together, BenchRandom = new Random(1) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Handle(Click, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1).ToList();
        return session;
    }

    static InstanceSessionPoe2 AtAnvil(IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems = null, params string[] flags) =>
        Session(Poe2ServerObjects.Of(Poe2Benches.Types.First(t => t.Id == Poe2Benches.AnvilPath), 210, 200), items, onItems, flags);

    static uint Id(InstanceSessionPoe2 s, string type) => s.MainInventory.First(e => e.Item.TypeHash == Type(type).Hash).Id;
    static Item? Lying(InstanceSessionPoe2 s) => s.BenchItems.Where(b => b.InventoryId == Anvil).Select(b => b.Entry.Item).FirstOrDefault();
    static int Metals(InstanceSessionPoe2 s) => s.MainInventory.Where(e => e.Item.TypeHash == Type(Verisium).Hash).Sum(e => e.Item.StackSize);
    static List<(ushort, string)> Rolls(Item item, ModSection section) =>
        [.. item.Mods.Where(m => m.Section == section).Select(m => (m.Hash, string.Join(',', m.Values)))];

    [Fact]
    public void The_1_0_wire_ids_reach_their_codes()
    {
        byte[] wire = [.. Hex($"0117 00 00000007 80"), .. Hex($"0117 00 00000007 00"), .. Hex($"0190 00")];
        var messages = InstanceSessionPoe2.Split(wire, out int rest, Poe2WireIds.Client);
        Assert.Equal(wire.Length, rest);
        Assert.Equal(new(InstanceBenchesPoe2.AnvilMoveId, 7, true, false), InstanceBenchesPoe2.ReadMove(messages[0]));
        Assert.Equal(new(InstanceBenchesPoe2.AnvilMoveId, 7, false, false), InstanceBenchesPoe2.ReadMove(messages[1]));
        Assert.Equal(Forge, messages[2]);
    }

    /// <summary>Farrow raises the anvil once, then opens its window herself; the bits are the client's built-in flags' ids − 1.</summary>
    [Fact]
    public void Farrow_unlocks_the_anvil_and_opens_its_window()
    {
        if (!Ready || Poe2ServerObjects.LoadLater(PresetWorldPoe2.Table("server-objects-later.json")).FirstOrDefault(t => t.Id == Farrow) is not { } type) return;
        Assert.Equal(0, AtAnvil([]).BenchUi);
        var her = Poe2ServerObjects.Of(type, 210, 200);
        var session = Session(her, [], null, Collected);
        session.Handle(Hex($"00A1 00 {43:X2}"), 2);
        // Her line is said first, as recorded of ten talks with a TalkDialogue alone (official server, 28 Dec, 1.0.1); Continue raises the anvil.
        session.Handle(Hex($"00A4 00"), 3);
        Assert.Contains(Poe2Benches.AnvilUnlocked, session.QuestFlags);
        Assert.Equal([4418], Poe2Benches.LeagueBits(session.QuestFlags));
        Assert.Equal([4418, 4428], Poe2Benches.LeagueBits([.. session.QuestFlags, Poe2Benches.Act3Runeseeker]));
        var raise = type.Talk!.First(t => t.Index == 43);
        Assert.NotNull(Poe2Benches.HandInOf(raise.Script));
        var talk = Session(her, [], null, Collected, Poe2Benches.AnvilUnlocked);
        var opened = talk.Handle(Hex($"00A1 00 {46:X2}"), 2).Concat(talk.Handle(Hex($"00A4 00"), 3)).ToList();
        Assert.Contains(opened, m => Convert.ToHexString(m).StartsWith("00980050", StringComparison.Ordinal));
        Assert.Equal(InstanceBenchesPoe2.AnvilUi, talk.BenchUi);
        Assert.Equal(InstanceBenchesPoe2.AnvilUi, AtAnvil([], null, Poe2Benches.AnvilUnlocked).BenchUi);
    }

    /// <summary>The runeforged base keeps level, modifiers, quality and sockets, gains its Runic Ward, and costs the recipe's Verisium,
    /// also from two stacks.</summary>
    [Fact]
    public void Forging_changes_the_base_and_keeps_the_rest()
    {
        if (!Ready) return;
        var recipe = Data.Runeforgings.Single(r => r.Base == Cuirass && r.Unique == 0);
        Assert.Equal((0u, 20), (recipe.Unique, recipe.Materials.Single().Count));
        var saves = new List<IReadOnlyList<SavedItem>>();
        var session = AtAnvil([Rare(Cuirass, "IncreasedLife1", "FireResist1"), Metal(15), Metal(15, 7)], saves.Add, Poe2Benches.AnvilUnlocked);
        Assert.Equal(2, session.Handle(In(Id(session, Cuirass)), 2).Count);
        var before = Lying(session)!;
        Assert.NotEmpty(session.Handle(Forge, 3));
        var made = Lying(session)!;
        Assert.Equal(Type(recipe.NewBase).Hash, made.TypeHash);
        Assert.Equal(Rolls(before, ModSection.Explicit), Rolls(made, ModSection.Explicit));
        Assert.Equal(2, Rolls(made, ModSection.Explicit).Count);
        Assert.Equal((before.ItemLevel, before.Quality, before.Rarity, before.Sockets.Count), (made.ItemLevel, made.Quality, made.Rarity, made.Sockets.Count));
        Assert.Equal((12, 2), (made.Quality, made.Sockets.Count));
        Assert.NotNull(made.Sockets[0].Gem);
        Assert.Equal(before.Sockets.Select(s => s.Gem?.TypeHash), made.Sockets.Select(s => s.Gem?.TypeHash));
        Assert.False(Type(Cuirass).Armour?.Ward > 0);
        Assert.True(Type(recipe.NewBase).Armour?.Ward > 0);
        Assert.Equal(10, Metals(session));
        Assert.Contains(Poe2Benches.AnvilUsed, session.QuestFlags);
        // It lies there for the next login, goes back into the bag, and has no second recipe.
        Assert.Contains(saves[^1], i => i.InventoryId == Anvil && i.TypeHash == made.TypeHash);
        session.Handle(Forge, 4);
        Assert.Equal((made.TypeHash, 10), (Lying(session)!.TypeHash, Metals(session)));
        session.Handle(Back(session.BenchItems.Single().Entry.Id), 5);
        Assert.Null(Lying(session));
        Assert.Contains(session.MainInventory, e => e.Item.TypeHash == made.TypeHash);
    }

    [Fact]
    public void The_forged_item_its_metal_and_the_flag_are_one_save()
    {
        if (!Ready) return;
        var (saves, together, alone) = (new List<IReadOnlyList<SavedItem>>(), new List<SavedWithItems>(), 0);
        var session = Session(Poe2ServerObjects.Of(Poe2Benches.Types.First(t => t.Id == Poe2Benches.AnvilPath), 210, 200), [Rare(Cuirass, "IncreasedLife1"), Metal(20)], saves.Add, together.Add,
            _ => alone++, [Poe2Benches.AnvilUnlocked]);
        session.Handle(In(Id(session, Cuirass)), 2);
        (alone, _) = (0, 0);
        saves.Clear();
        together.Clear();
        Assert.NotEmpty(session.Handle(Forge, 3));
        Assert.Contains(Poe2Benches.AnvilUsed, Assert.Single(together).QuestFlags!);
        Assert.Equal(Anvil, Assert.Single(Assert.Single(saves)).InventoryId);        // the metal is spent, all of it
        Assert.Equal(0, alone);
    }

    /// <summary>Kind 3: an implicit of the new base the item does not have comes to the item's own; one it has stays as it rolled.</summary>
    [Fact]
    public void The_implicits_follow_the_recipes_kind()
    {
        if (!Ready) return;
        var context = new Poe2Crafting.Context(ItemWorldPoe2.Mods, new Random(1)) { Data = Data, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) };
        int seen = 0;
        foreach (var recipe in Data.Runeforgings.Where(r => r.NewUnique == 0 && ItemWorldPoe2.Types.ContainsKey(r.Base) && ItemWorldPoe2.Types.ContainsKey(r.NewBase)))
        {
            var item = Poe2Items.Create(Type(recipe.Base));
            var fresh = Poe2Items.Create(Type(recipe.NewBase)).Mods.Where(m => m.Section == ModSection.Implicit).Select(m => m.Hash).ToList();
            var own = Rolls(item, ModSection.Implicit);
            var made = Rolls(Poe2Crafting.Runeforge(item, recipe, context)!, ModSection.Implicit);
            if (recipe.Kind == 0) Assert.Equal(fresh, made.Select(m => m.Item1));
            else
            {
                Assert.Equal(own, made.Take(own.Count));
                Assert.Equal(fresh.Where(h => own.All(o => o.Item1 != h)), made.Skip(own.Count).Select(m => m.Item1));
            }
            seen++;
        }
        Assert.True(seen > 700, seen.ToString());
    }

    [Theory]
    [InlineData("corrupted")]
    [InlineData("mirrored")]
    [InlineData("sanctified")]
    [InlineData("poor")]
    [InlineData("not learned")]
    [InlineData("closed")]
    public void A_refused_forging_costs_nothing(string why)
    {
        if (!Ready) return;
        var item = Rare(Cuirass, "IncreasedLife1") with { Craft = new SavedCraft(Corrupted: why == "corrupted", Mirrored: why == "mirrored", Sanctified: why == "sanctified") };
        string[] flags = [Poe2Benches.AnvilUnlocked];
        var session = AtAnvil([item, Metal(why == "poor" ? 19 : 40)], null, flags);
        session.Handle(In(Id(session, Cuirass)), 2);
        if (why == "closed") session.Handle(Hex($"036E 00 {InstanceBenchesPoe2.AnvilUi:X2}"), 2);
        if (why == "not learned")
        {
            var recipe = Data.Runeforgings.First(r => r.Unique != 0 && r.Flags.Contains(4429));
            Assert.Equal("ItemErrorQuestState", Poe2Crafting.ForgingRefusal(Lying(session)!, recipe, Poe2Benches.LeagueBits(flags)));
            Assert.Null(Poe2Crafting.ForgingRefusal(Lying(session)!, recipe, Poe2Benches.LeagueBits([.. flags, Poe2Benches.Act3Runeseeker])));
            return;
        }
        session.Handle(Forge, 3);
        Assert.Equal((Type(Cuirass).Hash, why == "poor" ? 19 : 40), (Lying(session)!.TypeHash, Metals(session)));
        Assert.DoesNotContain(Poe2Benches.AnvilUsed, session.QuestFlags);
    }

    /// <summary>Items without a single recipe are not taken: a base of none, and one with several results (their odds are not known).</summary>
    [Fact]
    public void An_item_without_one_recipe_is_not_laid_in()
    {
        if (!Ready) return;
        const string several = "Metadata/Items/Armours/BodyArmours/FourBodyStrDexInt2";
        Assert.Equal(4, Data.Runeforgings.Count(r => r.Base == several && r.Unique == 0));
        string ring = ItemWorldPoe2.Plain("Ring").Id;
        foreach (string id in new[] { ring, several })
        {
            var session = AtAnvil([Rare(id)], null, Poe2Benches.AnvilUnlocked);
            Assert.Empty(session.Handle(In(Id(session, id)), 2));
            Assert.Null(Lying(session));
        }
    }
}
