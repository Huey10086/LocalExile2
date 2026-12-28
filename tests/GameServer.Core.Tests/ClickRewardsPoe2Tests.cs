using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The one-time rewards of a click: the Gallows' hanged man, the Elemental Offering, the Trialmaster's Gift
/// (<see cref="Poe2GemRewards"/>, <see cref="Poe2QuestObjects.Uses"/>).</summary>
public sealed class ClickRewardsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    const string Rings = "Metadata/Items/Rings/", Runes = "Metadata/Items/SoulCores/", Ultimatum = "Metadata/Items/Ultimatum/UltimatumKeyNew", Support = "Metadata/Items/Gems/UncutSupportGem1";
    static readonly Dictionary<string, Poe2Items.ItemType> Types =
        new[] { Rings + "FourRing3", Rings + "FourRing4", Rings + "FourRing5", Runes + "RuneFireLesser", Runes + "RuneColdLesser", Runes + "RuneLightningLesser", Support, Ultimatum }
            .Select((id, i) => new Poe2Items.ItemType(id, i + 1, id.Split('/')[^1], 0x6000u + (uint)i, 1, 1, 1, 1, id == Ultimatum ? ["Base", "UltimatumKey"] : ["Base", "Stack"], 20))
            .ToDictionary(t => t.Id);
    static readonly Poe2Gems Gems = new([], [new Poe2Gems.Uncut(Support, 7, "Uncut Support Gem", Types[Support].Hash, 1, Poe2Gems.SupportKind)]);
    static readonly Poe2Quests Quests = new([Poe2QuestObjects.BodyDropped, Poe2QuestObjects.OfferingMade, "KethSanctumRingPickedUp", Poe2QuestObjects.GiftTaken], []);

    static ServerObjectPoe2 Object(string id, int x) => Poe2ServerObjects.Of(new(id, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine"],
        SharedStates: [[JsonSerializer.SerializeToElement("open"), JsonSerializer.SerializeToElement(0)]]), x, 200);

    static InstanceSessionPoe2 Session(string area, string[] objects, string[]? flags = null, IReadOnlyList<Poe2Monster>? monsters = null, Poe2ArenaTests.Placed[]? tests = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types, gemTable: Gems,
            serverObjects: [.. objects.Select((o, i) => Object(o, 205 + 5 * i))], monsters: monsters ?? [], questFlags: flags ?? [], quests: Quests,
            area: new(area, 0x5a11, 44, []), random: new Random(3)) { LaterActsTravel = true, ArenaTests = tests ?? [] };
        s.Handle(AreaGenerated, 0);
        return s;
    }

    static void Use(InstanceSessionPoe2 s, int i, double now)
    {
        s.Handle(Click(s.ServerObjectId(i)), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        s.Tick(now + 1);
    }
    static string[] Fallen(InstanceSessionPoe2 s) => [.. s.GroundItems.Values.Select(g => Types.Values.Single(t => t.Hash == g.Item.TypeHash).Id).Order()];

    [Theory]
    [InlineData(0, "FourRing3", "RuneFireLesser")]
    [InlineData(1, "FourRing4", "RuneColdLesser")]
    [InlineData(2, "FourRing5", "RuneLightningLesser")]
    public void One_urn_gives_its_ring_and_rune_and_closes_the_others(int urn, string ring, string rune)
    {
        string[] urns = [Poe2QuestObjects.Offering + "Fire", Poe2QuestObjects.Offering + "Cold", Poe2QuestObjects.Offering + "Lightning"];
        var s = Session("G2_4_3", urns);
        Use(s, urn, 1);
        Assert.Equal([Rings + ring, Runes + rune], Fallen(s));
        Assert.Contains(Poe2QuestObjects.OfferingMade, s.QuestFlags);
        for (int i = 0; i < 3; i++) Use(s, i, 5 + 3 * i);
        Assert.Equal(2, s.GroundItems.Count);
        var again = Session("G2_4_3", urns, [Poe2QuestObjects.OfferingMade]);
        Use(again, urn, 1);
        Assert.Empty(again.GroundItems);
    }

    [Fact]
    public void The_gift_is_an_ultimatum_of_the_areas_level_until_it_is_picked_up()
    {
        var s = Session("G3_14", [Poe2QuestObjects.TrialmastersGift]);
        Use(s, 0, 1);
        Use(s, 0, 4);
        var (id, ground) = Assert.Single(s.GroundItems);
        Assert.Equal(44, ground.Item.ItemLevel);
        Assert.DoesNotContain(Poe2QuestObjects.GiftTaken, s.QuestFlags);
        s.Handle(Click(id), 8);
        s.Tick(12);
        Assert.Contains(Poe2QuestObjects.GiftTaken, s.QuestFlags);
    }

    // With a store that takes everything at once, the idol goes with its held flag, and its gold with the used flag: a write lost between
    // two gave the idol, or its gold, twice.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_idol_is_taken_by_a_click_and_a_vendor_buys_it(bool atOnce)
    {
        var together = new List<SavedWithItems>();
        int alone = 0, bags = 0;
        const string id = Poe2QuestObjects.IdolItem + "1";
        var idol = new Poe2Items.ItemType(id, 3769, "Golden Idol", 0x7001, 2, 2, 1, 1, ["Base", "Quest"]) { Gold = 27273 };
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Una", 210, 200, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
            SharedStates: [1]) { StateDefaults = [("visible", 1)], Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems") } };
        var types = new Dictionary<string, Poe2Items.ItemType>(ItemWorldPoe2.Types) { [id] = idol };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: types,
            serverObjects: [Object(Poe2QuestObjects.IdolObject(1), 205), una], questFlags: [], area: new("G3_14", 0x5a11, 44, []), random: new Random(3),
            quests: new Poe2Quests(["GoldIdolHeld1", "GoldIdolUsed1"], [], questItems: new Dictionary<string, Poe2Quests.QuestItem> { [id] = new("GoldIdolHeld1", "GoldIdolUsed1") }),
            onQuestFlags: _ => alone++, onProgress: (_, _) => alone++, onItems: _ => bags++)
        { LaterActsTravel = true, OnWithItems = atOnce ? together.Add : null, OnTrade = atOnce ? (_, _) => alone++ : null };
        s.Handle(AreaGenerated, 0);
        Use(s, 0, 1);
        var taken = Assert.Single(s.MainInventory);
        Assert.Contains("GoldIdolHeld1", s.QuestFlags);
        if (atOnce) Assert.Contains("GoldIdolHeld1", Assert.Single(together).QuestFlags!);
        if (atOnce) Assert.Equal((0, 1), (alone, bags));
        Use(s, 0, 4);
        Assert.Single(s.MainInventory);

        Use(s, 1, 7);
        s.Handle(Convert.FromHexString("00A10015"), 9);
        uint before = s.Gold;
        s.Handle(Convert.FromHexString($"00AD00{taken.Id:X8}00"), 10);
        Assert.Empty(s.MainInventory);
        Assert.Equal(before + 3000, s.Gold);
        Assert.Contains("GoldIdolUsed1", s.QuestFlags);
        Assert.DoesNotContain("GoldIdolHeld1", s.QuestFlags);
        if (!atOnce) return;
        Assert.Equal(before + 3000, together[^1].Progress!.Gold);
        Assert.Contains("GoldIdolUsed1", together[^1].QuestFlags!);
        Assert.Equal((2, 0, 2), (together.Count, alone, bags));
    }

    // Base: ..., u16 flags with bit 0, u8, then the level; UltimatumKey: one byte.
    [Fact]
    public void An_ultimatum_carries_its_level_in_base()
    {
        var item = Poe2Items.Create(Types[Ultimatum], 1) with { ItemLevel = 44 };
        byte[] with = item.Payload(), plain = (item with { ItemLevel = 0 }).Payload();
        Assert.Equal(plain.Length + 1, with.Length);
        Assert.Equal([0x00, 44, 0x00], with[^3..]);
    }

    [Fact]
    public void The_hanged_mans_fall_gives_the_gem_and_wakes_the_pack()
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == "G1_14");
        var level = new Poe2Monsters.LevelStats(20, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(test.Waves[0].Variety, 2000, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 0, ObjectSize: 3,
            MaxAgroRange: 5, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        var foe = new Poe2Monster(v.Id, 2000, 14, new MonsterObjectPoe2(215, 200, 100, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Magic }, v, level,
            Poe2Monsters.AttackOf(v, level)) { Dormant = true, ArenaWave = ((215, 200), 0) };
        var s = Session("G1_14", [Poe2QuestObjects.HangingBody], monsters: [foe], tests: [new(test, 215, 200, null)]);
        s.Tick(1);
        Assert.True(s.IsDormant(0));
        Use(s, 0, 2);
        s.Tick(4);
        Assert.False(s.IsDormant(0));
        Assert.Equal([Support], Fallen(s));
        Assert.Contains(Poe2QuestObjects.BodyDropped, s.QuestFlags);
    }
}
