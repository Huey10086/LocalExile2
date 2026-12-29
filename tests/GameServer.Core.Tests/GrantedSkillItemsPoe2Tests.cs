using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skill a base grants as the nested item of its Mods component (Game_POE2_GRANTED_SKILL_ITEMS): what is sent,
/// the supports in it, the save, and the vendor's price. Chaos Bolt's prices are GoldInherentSkillPricesPerLevel's.</summary>
[Collection(SharedState.Name)]
public class GrantedSkillItemsPoe2Tests : SharedState
{
    const uint Grant = Poe2StartingSkills.WeaponGrantedSkillId;
    const uint Main = 1, WeaponOne = 3;

    // Chaos Bolt with a fixed damage of 100.
    static readonly Poe2Gems.Gem ChaosBolt = new("Metadata/Items/Gems/SkillGemWandChaosBolt", 900, "Chaos Bolt", 1526714176, 392, 600, 3,
        Poe2Gems.SkillKind, 1, 0, 0, 100,
        new Poe2Gems.Effect(177, "WeaponGrantedChaosboltPlayer", 0x87654321, "chaosbolt", "Chaos Bolt", CastMs: 750, Types: ["Spell", "Projectile", "Chaos"],
            Sets: [new Poe2Gems.StatSet("WeaponGrantedChaosboltPlayer", ["base_is_projectile"], new Dictionary<string, int> { ["projectile_maximum_range_override"] = 60 })]),
        [new Poe2Gems.Level(1, 7000, [8000], new Poe2Gems.Combat(0, 0, [], Sets:
            [new Poe2Gems.LevelSet(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)> { ["chaos"] = (100, 100) }, new Dictionary<string, int>())]))])
        { SkillTypes = ["Spell", "Projectile", "Chaos"] };

    static readonly Poe2Supports.Support MoreDamage = new(4104, "Controlled Destruction", "ControlledDestructionPlayer", 1, 1, ["Spell"], [], [], false, false,
        [new(1, 100, new Dictionary<string, int> { ["support_controlled_destruction_spell_damage_+%_final"] = 25 })]);
    static readonly Poe2Gems.Gem Support = new("Metadata/Items/Gems/SupportGem4104", 4104, "Controlled Destruction", 0x50001008, 204, 304, 1,
        Poe2Gems.SupportKind, 1, 100, 0, 0, new Poe2Gems.Effect(604, "ControlledDestructionPlayer", 4104, null, null),
        [new Poe2Gems.Level(1, 23104, [29104], new Poe2Gems.Combat(0, 0, [new(0, 0)], Support: new(MoreDamage: 25)))], GemType: 1);

    static readonly Poe2Gems Gems = Poe2Gems.WithSupports(new([ChaosBolt, Support], []),
        new Poe2Supports([MoreDamage], [new(900, "WeaponGrantedChaosboltPlayer", ["Spell", "Projectile", "Chaos"], [], false)]));

    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand",
        303032520, 1, 3, 1, 35395, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Quality", "Sockets"],
        ItemClass: 8, Stance: 2, Wieldable: 2, StartingClasses: [1], ClassName: "Wand", Tags: ["default", "wand", "onehand"], Gold: 10,
        Grants: new(177, "WeaponGrantedChaosboltPlayer", "Chaos Bolt", 750, [[1, 7000, 8000, 100, 100]]));
    static readonly Poe2Items.ItemType Plain = Wand with { Id = "Test/PlainWand", Row = 2155, Hash = 303032521, Grants = null };
    static readonly Poe2Items.ItemType Amulet = Wand with { Id = "Test/Amulet", Row = 2156, Hash = 303032522, ClassName = "Amulet" };
    static readonly Poe2Items.ItemType BoltItem = new(ChaosBolt.Id, 900, "Chaos Bolt", ChaosBolt.Hash, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality", "Sockets"]);
    static readonly Poe2Items.ItemType SupportItem = new(Support.Id, 4104, Support.Name, Support.Hash, 1, 1, 1, 9451, ["Base", "SkillGem", "Quality"]);
    static readonly Poe2Items.ItemType Gold = new(Poe2Items.GoldCoin, 1943, "Gold", 0xaabbccdd, 1, 1, 1, 1, ["Base", "Stack"], MaxStack: 100000);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Gold, Wand, Plain, Amulet, BoltItem, SupportItem }.ToDictionary(t => t.Id);

    static readonly Poe2ModTable NoMods = new([]);

    static Poe2GrantedSkillItems Granted(bool priced = true) =>
        new(Types, Gems, priced ? new Dictionary<(int, int), int> { [(392, 1)] = 28, [(392, 20)] = 5684 } : null);

    static bool Holds(Item item, Item nested) => item.Wire().AsSpan().IndexOf(nested.Payload()) >= 0;

    [Fact]
    public void A_base_is_sent_with_its_granted_skill_only_with_the_switch_and_identified()
    {
        var wand = Poe2Items.Create(Wand);
        Assert.Null(Poe2GrantedSkillItems.Current);
        var before = wand.Wire();

        Poe2GrantedSkillItems.Current = Granted();
        var skill = Assert.IsType<Item>(Poe2GrantedSkillItems.Current.For(wand));

        Assert.Equal((ChaosBolt.Hash, BoltItem.VisualIdentity, ChaosBolt.ItemExperience(1), 2), (skill.TypeHash, skill.VisualIdentity, skill.GemExperience, skill.Sockets.Count));
        Assert.All(skill.Sockets, s => Assert.Equal(new ItemSocket(Poe2Items.SupportSocketColour), s));
        // The list's count and its one item, nothing else.
        Assert.Equal(before.Length + skill.Payload().Length, wand.Wire().Length);
        Assert.True(Holds(wand, skill));
        Assert.Equal((wand with { InherentSkill = skill }).Wire(), wand.Wire());
        // Unidentified it is sent with the base's own skill too (recorded on the official server, 28 Dec, 1.0.1: 14 of 14 wands, staves and sceptres).
        var hidden = wand with { Rarity = ItemRarity.Rare, Identified = false };
        Assert.True(Holds(hidden, skill));
        Item.ShowUnidentifiedSkills = false;
        Assert.False(Holds(hidden, skill));
        Item.ShowUnidentifiedSkills = true;
        var plain = Poe2Items.Create(Plain);
        Assert.Null(Poe2GrantedSkillItems.Current.For(plain));
        Assert.False(Holds(plain, skill));
        // An amulet grants one of many skills, and no one is chosen.
        Assert.Null(Poe2GrantedSkillItems.Current.For(Poe2Items.Create(Amulet)));

        Poe2GrantedSkillItems.Current = null;
        Assert.Equal(before, wand.Wire());
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 3)]
    [InlineData(14, 3)]
    [InlineData(15, 4)]
    [InlineData(19, 4)]
    [InlineData(20, 5)]
    public void A_granted_skill_has_the_support_sockets_of_its_level(int level, int sockets) =>
        Assert.Equal(sockets, Poe2GrantedSkillItems.SupportSockets(level));

    // ---- The supports ----

    static InstanceSessionPoe2 InWorld(IEnumerable<SavedItem> items)
    {
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(215, 200, 1000u, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 48, ClassRow: 1), monsters: [monster], random: new Random(1),
            itemTypes: Types, items: items, gemTable: Gems);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static readonly SavedItem[] WandAndSupport = [new(WeaponOne, 0, 0, Wand.Hash, 1), new(Main, 0, 0, Support.Hash, 1, GemExperience: 1)];

    static byte[] Click(bool place, uint id, uint socket = 0) => Convert.FromHexString(place
        ? $"00390000000003{id:X8}{socket:X8}007F7F" : $"00380000000003{id:X8}{socket:X8}00007F7F");

    static void Put(InstanceSessionPoe2 s)
    {
        s.Handle(Convert.FromHexString("002A000000000100000001000000"), 0);
        Assert.NotNull(s.Held);
        Assert.NotEmpty(s.Handle(Click(true, s.Weapon1.Single().Id), 0));
        Assert.Null(s.Held);
    }

    static GrantedSkillPoe2 Record(InstanceSessionPoe2 s) => s.PlayerSkills.Single(k => k.Id == Grant);

    // What one Chaos Bolt takes from the monster on its line.
    static int Cast(InstanceSessionPoe2 s, double from)
    {
        int life = s.MonsterLife(0);
        s.Handle(Convert.FromHexString($"01A500{Grant:X8}0400FF000000003200000000"), from);
        s.Handle(InstanceCombatPoe2Tests.Release, from);
        for (double t = 0.033; t <= 3; t += 0.033) s.Tick(from + t);
        return life - s.MonsterLife(0);
    }

    static SavedItem[] Saved(InstanceSessionPoe2 s) => JsonSerializer.Deserialize<SavedItem[]>(JsonSerializer.Serialize(s.SavedItems))!;

    [Fact]
    public void A_support_in_a_wands_skill_works_and_comes_out_again()
    {
        Poe2GrantedSkillItems.Current = Granted();
        var s = InWorld(WandAndSupport);
        var plain = Record(s);
        Assert.Null(plain.Supports);
        Assert.Equal(100, Cast(s, 1));

        Put(s);

        Assert.Equal(Support.Hash, s.Weapon1.Single().Item.InherentSkill!.Sockets[0].Gem!.TypeHash);
        Assert.Equal(23104u, Assert.Single(Record(s).Supports!).EffectsPerLevelRow);
        Assert.Equal((plain.EffectsPerLevelRow, plain.StatSetsPerLevelRow, plain.Source), (Record(s).EffectsPerLevelRow, Record(s).StatSetsPerLevelRow, Record(s).Source));
        Assert.Empty(s.Gems);
        Assert.Equal(125, Cast(s, 5));

        Assert.NotEmpty(s.Handle(Click(false, s.Weapon1.Single().Id), 9));

        Assert.Equal(Support.Hash, s.Held!.Item.TypeHash);
        Assert.Null(Record(s).Supports);
        Assert.Equal(100, Cast(s, 10));
    }

    [Fact]
    public void Without_the_switch_a_wand_takes_no_support()
    {
        var s = InWorld(WandAndSupport);
        s.Handle(Convert.FromHexString("002A000000000100000001000000"), 0);

        Assert.Empty(s.Handle(Click(true, s.Weapon1.Single().Id), 0));

        Assert.Equal(Support.Hash, s.Held!.Item.TypeHash);
        Assert.Null(s.Weapon1.Single().Item.InherentSkill);
    }

    [Fact]
    public void The_supports_are_saved_also_through_a_start_without_the_switch()
    {
        Poe2GrantedSkillItems.Current = Granted();
        var first = InWorld(WandAndSupport);
        Put(first);

        Poe2GrantedSkillItems.Current = null;
        var off = InWorld(Saved(first));
        Assert.Null(off.Weapon1.Single().Item.InherentSkill);
        Assert.Null(Record(off).Supports);

        Poe2GrantedSkillItems.Current = Granted();
        var on = InWorld(Saved(off));
        Assert.Equal(Support.Hash, on.Weapon1.Single().Item.InherentSkill!.Sockets[0].Gem!.TypeHash);
        Assert.Equal(23104u, Assert.Single(Record(on).Supports!).EffectsPerLevelRow);
        Assert.Equal(125, Cast(on, 1));
    }

    [Fact]
    public void A_mirrored_copy_has_no_supports()
    {
        Poe2GrantedSkillItems.Current = Granted();
        var s = InWorld(WandAndSupport);
        Put(s);

        var copy = Poe2Crafting.Mirror(s.Weapon1.Single().Item)!.Item!;

        Assert.True(copy.Mirrored);
        Assert.Null(copy.InherentSkill);
        Assert.Null(Poe2Crafting.Mirror(Poe2Items.Create(Wand) with { KeptSupports = new Dictionary<int, SavedItem>() })!.Item!.KeptSupports);
    }

    // ---- The price ----

    static Item AtLevel(int level) => Poe2Items.Create(Wand) with { InherentSkill = Granted().For(Poe2Items.Create(Wand))! with { GemExperience = ChaosBolt.ItemExperience(level) } };

    static int Sells(Item item, Poe2Uniques? uniques = null)
    {
        if (uniques is not null) Poe2Uniques.Current = uniques;
        return Poe2Shops.SellPrice(item, Wand, NoMods);
    }

    [Fact]
    public void A_vendor_pays_for_the_granted_skill_by_its_level()
    {
        var wand = Poe2Items.Create(Wand);
        Assert.Equal(1, Sells(wand));   // the base's 10 alone: 1.1

        Poe2GrantedSkillItems.Current = Granted();

        Assert.Equal(4, Sells(wand));                                               // (10 + 28) x 0.11
        Assert.Equal(626, Sells(AtLevel(20)));                                      // (10 + 5684) x 0.11
        Assert.Equal(1252, Sells(AtLevel(20) with { Rarity = ItemRarity.Rare }));   // before the rarity's factor
        Assert.Equal(1, Sells(AtLevel(5)));                                         // no row for the level
        Assert.Equal(1, Poe2Shops.SellPrice(Poe2Items.Create(Plain), Plain, NoMods));
        // An unidentified item is sent with its base's skill (recorded: 14 of 14 wands, staves and sceptres), so it is priced with it.
        var hidden = wand with { Rarity = ItemRarity.Rare, Identified = false };
        int priced = Sells(hidden);
        Item.ShowUnidentifiedSkills = false;
        int without = Sells(hidden);
        Item.ShowUnidentifiedSkills = true;
        Assert.True(priced > without);
        Poe2GrantedSkillItems.Current = null;
        Assert.Equal(Sells(hidden), without);
        Poe2GrantedSkillItems.Current = Granted(priced: false);
        Assert.Equal(1, Sells(wand));
    }

    [Fact]
    public void A_unique_adds_its_own_price_once_to_the_base_with_its_skill()
    {
        Poe2GrantedSkillItems.Current = Granted();
        var uniques = new Poe2Uniques([new("Test Wand", 77, Wand.Id, null, "Wand", 1, null, "weapon", null, false, [], Gold: 1000)]);
        var unique = Poe2Items.Create(Wand) with { Rarity = ItemRarity.Unique, NameWords = [77] };

        Assert.Equal(114, Sells(unique, uniques));   // (10 + 28 + 1000) x 0.11
    }

    [Fact]
    public void The_quick_sale_credits_the_skills_price_and_buyback_asks_it_again()
    {
        Poe2GrantedSkillItems.Current = Granted();
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Una", 210, 200,
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"], SharedStates: [1])
        {
            StateDefaults = [("visible", 1)], Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems") },
        };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, itemTypes: Types,
            serverObjects: [una], quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: 100, items: [new(Main, 0, 0, Wand.Hash, 1)],
            mods: NoMods, gemTable: Gems) { SaleWithShop = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Handle(Convert.FromHexString("01A5002000C2660400FF0800001001000000D2000000C8"), 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        s.Tick(1);
        s.Handle(Convert.FromHexString("00A10015"), 2);

        s.Handle(Convert.FromHexString($"00AD00{s.MainInventory.Single().Id:X8}00"), 3);

        Assert.Equal(104u, s.Gold);
        Assert.Equal(4, Assert.Single(s.Buyback).Gold);
        s.Handle(Convert.FromHexString($"00A900{s.ShopItems.Max():X8}{Main:X8}0000000000"), 4);
        Assert.Equal(100u, s.Gold);
        Assert.Equal(Wand.Hash, Assert.Single(s.MainInventory).Item.TypeHash);
    }
}
