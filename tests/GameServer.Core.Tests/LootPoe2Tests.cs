using GameServer.Core.Protocol;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 monster drops on the ground (PORTING-POE2.md, wave 25).</summary>
[Collection(SharedState.Name)]
public class LootPoe2Tests : RulesBeforeTheRecording
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);

    static readonly Poe2Items.ItemType GoldCoin = new(Poe2Items.GoldCoin, 1943, "Gold", 3718305531, 1, 1, 1, 51072,
        ["Base", "Usable", "Stack"], 10000);

    // The zombie's kill with gold piles on the table too (wave 29).
    static InstanceSessionPoe2 InWorldWithGold(int seed, List<(uint Experience, uint Gold)> progress)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(seed), gold: 5, onProgress: (e, g) => progress.Add((e, g)),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom, [GoldCoin.Id] = GoldCoin });
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void A_gold_pile_is_a_stack_of_coins_by_the_monsters_level()
    {
        var types = new Dictionary<string, Poe2Items.ItemType> { [GoldCoin.Id] = GoldCoin };
        var tables = new Poe2DropTables(types);
        var sizes = Enumerable.Range(0, 400).SelectMany(seed => Poe2Drops.Roll(tables, new Poe2DropContext(2), new Random(seed)))
            .Select(g => (int)g.StackSize).ToList();

        Assert.InRange(sizes.Count, 12, 42);                     // 6.3 % of the kills, as measured
        Assert.All(sizes, s => Assert.InRange(s, 2, 21));        // 3.25 × 0.75–1.25, × 5 as rare gold
        Assert.True(sizes.Count(s => s <= 4) > sizes.Count * 9 / 10);
        // A level 40 pile is bigger, and item rarity makes it bigger again.
        double Mean(int level, int rarity) => Enumerable.Range(0, 400).Average(seed => (int)Poe2Drops.RollGold(types, level, rarity, new Random(seed))!.StackSize);
        Assert.InRange(Mean(40, 0), 40, 65);
        Assert.InRange(Mean(40, 100) / Mean(40, 0), 1.95, 2.05);
        // Once only: a unique monster's +1500 % make a pile 16 times as big, and no more of them rare gold.
        Assert.InRange(Mean(40, 1500) / Mean(40, 0), 15.9, 16.1);
        Assert.Null(Poe2Drops.RollGold(new Dictionary<string, Poe2Items.ItemType>(), 2, 0, new Random(1)));
    }

    [Fact]
    public void A_gold_pile_near_the_player_goes_to_the_characters_gold_without_a_click()
    {
        var progress = new List<(uint Experience, uint Gold)>();
        InstanceSessionPoe2? session = null; uint id = 0; WorldItemObjectPoe2? pile = null;
        for (int seed = 0; seed < 40 && pile is null; seed++)
        {
            session = InWorldWithGold(seed, progress);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
            session.Tick(1);
            foreach (var (i, g) in session.GroundItems)
                if (g.Item.TypeHash == GoldCoin.Hash) (id, pile) = (i, g);
        }
        Assert.NotNull(pile);   // it falls first, 10 cells away, and is taken by the next tick
        progress.Clear();

        var taken = session!.Tick(2);

        Assert.Equal([InstanceProtocolPoe2.RemoveObject(id), InstancePassivesPoe2.Gold(5u + pile!.Item.StackSize)], taken);
        Assert.Equal(5u + pile.Item.StackSize, session.Gold);
        Assert.DoesNotContain(id, session.GroundItems.Keys);
        Assert.Empty(session.MainInventory);
        Assert.Equal([(session.Experience, session.Gold)], progress);
    }

    static readonly Poe2Items.ItemType Club = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1", 2040, "Wooden Club",
        0x2a2a2a2a, 1, 3, 1, 4001, ["Base", "Mods", "Weapon", "Sockets"], Weapon: new(6, 10, 1450, 11, 500), ClassName: "One Hand Mace");
    static readonly Poe2Items.ItemType Cuirass = new("Metadata/Items/Armours/BodyArmours/FourBodyStr1", 2259, "Rusted Cuirass",
        0x2b2b2b2b, 2, 3, 1, 4002, ["Base", "Mods", "Armour", "Sockets"], Armour: new(32, 0, 0), ClassName: "Body Armour");
    static readonly Poe2Items.ItemType Hammer = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace2", 2041, "Smithing Hammer",
        0x2c2c2c2c, 1, 3, 4, 4003, ["Base", "Mods", "Weapon", "Sockets"], Weapon: new(10, 16, 1450, 11, 500), ClassName: "One Hand Mace");
    static readonly Poe2Items.ItemType Keyblade = new("Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/TwoHandSwordDev", 368, "Keyblade",
        0x2d2d2d2d, 2, 4, 1, 4004, ["Base", "Mods", "Weapon", "Sockets"], Weapon: new(1, 1, 833, 16, 500), ClassName: "Two Hand Sword");
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Gear = new Dictionary<string, Poe2Items.ItemType>
        { [Club.Id] = Club, [Cuirass.Id] = Cuirass, [Hammer.Id] = Hammer, [Keyblade.Id] = Keyblade, [Wisdom.Id] = Wisdom };

    [Fact]
    public void A_piece_of_equipment_is_a_poe2_base_the_monsters_level_reaches()
    {
        var drops = Enumerable.Range(0, 300).Select(seed => Poe2Drops.RollGear(Gear, 2, 0, new Random(seed))).ToList();

        Assert.All(drops, d => Assert.Contains(d!.TypeHash, new[] { Club.Hash, Cuirass.Hash }));   // not the level 4 hammer, not the dev blade
        Assert.All(drops, d => Assert.Equal(2, d!.ItemLevel));
        Assert.InRange(drops.Count(d => d!.TypeHash == Cuirass.Hash), 110, 190);                   // each base as likely
        Assert.Contains(Enumerable.Range(0, 300).Select(seed => Poe2Drops.RollGear(Gear, 5, 0, new Random(seed))), d => d?.TypeHash == Hammer.Hash);
        Assert.False(Poe2Items.IsGearBase(Keyblade));
        Assert.False(Poe2Items.IsGearBase(Wisdom));
        // The weapon classes without a unique in 1.0's UniqueStashTypes and the unsellable bases do not drop.
        Assert.False(Poe2Items.IsGearBase(Club with { Unsellable = true }));
    }

    [Theory]
    [InlineData("Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1", "One Hand Sword", true, true)]
    [InlineData("Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSword1", "Two Hand Sword", true, true)]
    [InlineData("Weapons/OneHandWeapons/Daggers/FourDagger1", "Dagger", true, true)]
    [InlineData("Weapons/OneHandWeapons/Wands/FourWand1", "Wand", false, true)]
    [InlineData("Weapons/TwoHandWeapons/Staves/FourStaff1", "Staff", false, true)]
    [InlineData("Weapons/OneHandWeapons/Sceptres/FourSceptre1", "Sceptre", false, true)]
    [InlineData("Quivers/FourQuiver1", "Quiver", false, true)]
    [InlineData("Weapons/TwoHandWeapons/Talismans/Talisman1", "Talisman", true, true)]
    [InlineData("Weapons/OneHandWeapons/OneHandAxes/FourOneHandAxe1", "One Hand Axe", true, false)]
    [InlineData("Weapons/OneHandWeapons/Claws/FourClaw1", "Claw", true, false)]
    [InlineData("Weapons/OneHandWeapons/Flails/FourFlail1", "Flail", true, false)]
    [InlineData("Weapons/OneHandWeapons/Daggers/EtherealBlade1", "Dagger", true, false)]
    [InlineData("Weapons/OneHandWeapons/Wands/FourWandGamble", "HiddenItem", false, false)]
    [InlineData("Currency/FourWand", "StackableCurrency", false, false)]
    public void Every_released_weapon_class_and_the_quivers_drop(string id, string itemClass, bool weapon, bool drops)
    {
        var type = Club with { Id = "Metadata/Items/" + id, ClassName = itemClass, Weapon = weapon ? Club.Weapon : null };
        Assert.Equal(drops, Poe2Items.IsGearBase(type));
        var one = new Dictionary<string, Poe2Items.ItemType> { [type.Id] = type };
        Assert.Equal(drops, Poe2Drops.RollGear(one, 5, 0, new Random(1)) is not null);
    }

    [Fact]
    public void A_dropped_armour_takes_its_cells_in_the_inventory_when_picked_up()
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
        InstanceSessionPoe2? session = null; uint id = 0; WorldItemObjectPoe2? ground = null;
        for (int seed = 0; seed < 200 && ground is null; seed++)
        {
            session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
                monsters: [zombie], random: new Random(seed), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Cuirass.Id] = Cuirass });
            session.Handle(AreaGenerated, 0);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
            session.Tick(1);
            foreach (var (i, g) in session.GroundItems)
                if (g.Item.TypeHash == Cuirass.Hash) (id, ground) = (i, g);
        }
        Assert.NotNull(ground);

        session!.Handle(Pick(id), 2);
        session.Tick(3);

        var entry = Assert.Single(session.MainInventory);
        Assert.Equal((Cuirass.Hash, (byte)2, (byte)3), (entry.Item.TypeHash, entry.Width, entry.Height));
        Assert.Equal(2, entry.Item.ItemLevel);
    }

    [Fact]
    public void An_item_without_room_stays_and_the_character_says_so()
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
        // Bigger than the whole inventory (12 x 5), so that it never fits.
        var huge = Cuirass with { Width = 2, Height = 6 };
        for (int seed = 0; seed < 200; seed++)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
                monsters: [zombie], random: new Random(seed), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [huge.Id] = huge });
            session.Handle(AreaGenerated, 0);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            session.Tick(1);
            if (session.GroundItems.Where(g => g.Value.Item.TypeHash == huge.Hash).Select(g => (uint?)g.Key).FirstOrDefault() is not { } id) continue;

            for (int click = 0; click < 2; click++)
            {
                session.Handle(Pick(id), 2 + 2 * click);
                var sent = session.Tick(3 + 2 * click);
                Assert.Contains(sent, m => Convert.ToHexString(m) == "012B00");
                Assert.True(session.GroundItems.ContainsKey(id));
                Assert.Empty(session.MainInventory);
            }
            return;
        }
        Assert.Fail("nothing dropped");
    }

    [Theory]
    [InlineData("Amulets/FourAmulet1", false)]
    [InlineData("Amulets/FourAmuletB1a", false)]
    [InlineData("Armours/Boots/FourBootsStr2Cruel", false)]
    [InlineData("Amulets/FourAmuletLake4", true)]
    [InlineData("Amulets/FourAmuletDelirium2", true)]
    [InlineData("Rings/FourRingBreach", true)]
    [InlineData("Rings/FourRingBase", true)]
    [InlineData("Armours/Boots/FourBootsDemigod", true)]
    [InlineData("Armours/BodyArmours/FourBodyStrDex1Verisium", true)]
    [InlineData("Armours/BodyArmours/FourBodyStrDexIntBase", true)]
    [InlineData("Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1Unique", true)]
    public void A_base_with_a_source_of_its_own_is_not_in_the_general_pool(string id, bool special) =>
        Assert.Equal(special, Poe2Items.IsSpecialBase(Club with { Id = "Metadata/Items/" + id }));

    // Without data/poe2 it checks nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Many_drops_of_the_first_areas_are_ordinary_bases_of_their_level(int level)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "GameServer.slnx"))) root = root.Parent;
        if (root is null || !File.Exists(Path.Combine(root.FullName, "data", "poe2", "item-types.json"))) return;
        var types = Poe2Items.Load(Path.Combine(root.FullName, "data", "poe2", "item-types.json"));
        var byHash = types.Values.GroupBy(t => t.Hash).ToDictionary(g => g.Key, g => g.First());
        var random = new Random(level);
        var gear = Enumerable.Range(0, 20_000).Select(_ => byHash[Poe2Drops.RollGear(types, level, 0, random)!.TypeHash]).ToList();
        var flasks = Enumerable.Range(0, 2_000).Select(_ => byHash[Poe2Drops.RollFlask(types, level, 0, random, null, charm: false)!.TypeHash]);
        Assert.All(gear.Concat(flasks), t =>
        {
            Assert.InRange(t.DropLevel, 0, level);
            Assert.DoesNotMatch("Verisium|Demigod|Lake|Delirium|Breach|Unique|Base$|Gamble", t.Id);
            Assert.DoesNotContain("runeforged", t.Tags ?? []);
            Assert.DoesNotContain("not_for_sale", t.Tags ?? []);
        });
        // The ordinary jewellery is still there: two amulets, two rings and two belts of level 1.
        foreach (string id in new[] { "Amulets/FourAmulet1", "Amulets/FourAmulet2", "Rings/FourRing1", "Rings/FourRing2", "Belts/FourBelt1", "Belts/FourBelt2" })
            Assert.Contains(gear, t => t.Id == "Metadata/Items/" + id);
    }

    // One zombie (life 1, level 2) at (210, 200) that does not fight back; Scroll of Wisdom is the only drop.
    static InstanceSessionPoe2 InWorld(int seed)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(seed), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom });
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void A_currency_item_is_its_hash_base_and_stack()
    {
        var item = Poe2Items.Create(Wisdom, 3);

        Assert.Equal("AF0B8850" + "0000" + "2308" + "00" + "00" + "0000" + "00" + "0300", Convert.ToHexString(item.Payload()));
    }

    [Fact]
    public void The_ground_item_has_the_poe2_positioned_and_the_item()
    {
        var blob = new WorldItemObjectPoe2(210, 200, Poe2Items.Create(Wisdom)).Blob();

        Assert.Equal("02" + "00" + "D2000000" + "C8000000" + "00000000" + "0000" + "000000" + "00" + "00000000" + "00" + "00000000"
            + "AF0B8850" + "0000" + "2308" + "00000000" + "00" + "0100" + "01" + "00", Convert.ToHexString(blob));
    }

    [Fact]
    public void A_usable_quest_item_on_the_ground_carries_the_stack_the_client_reads()
    {
        // Beira's head (CroneDrop, HASH32 0x02489F61, visual 60849): its QuestItems row has a Script (skill_book), so the
        // client builds it from AbstractUsableQuestItem (Base, Quest, Usable, Stack; QuestItems pass 0x1426de0e0). As
        // Base, Quest (item-types.json before the fix) the WorldItem blob was 44 bytes, the 62-byte 0x2f7 of the kill:
        // the item reader took the Stack's u16 out of InteractionAction's byte and the task count, and InteractionAction
        // (0x141d8eb30) threw BufferUnderflow at offset 0x2c of 0x2c (live 2026-12-01, client-beira-kill.dmp).
        var crashed = new Item(0x02489F61, ["Base", "Quest"], 60849);
        Assert.Equal(44, new WorldItemObjectPoe2(1142, 1037, crashed).Blob().Length);

        var head = Poe2Items.Create(new Poe2Items.ItemType("Metadata/Items/QuestItems/Gallows/Act1/CroneDrop", 3650,
            "Head of the Winter Wolf", 38313825, 2, 2, 1, 60849, ["Base", "Quest", "Usable", "Stack"], 1));
        Assert.Equal("619F4802" + "0000" + "B1ED" + "00" + "00" + "0000" + "00" + "0100", Convert.ToHexString(head.Payload()));
        var blob = new WorldItemObjectPoe2(1142, 1037, head).Blob();
        Assert.Equal(46, blob.Length);                                       // as every currency drop's (64-byte 0x2f7)
        Assert.Equal("01000100", Convert.ToHexString(blob[^4..])); // the stack, then InteractionAction and the tasks
    }

    [Fact]
    public void A_kill_drops_the_item_where_the_monster_fell_or_nothing()
    {
        // The punch's damage roll comes first; the drop roll follows it on the same generator.
        int dropped = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var session = InWorld(seed);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
            var kill = session.Tick(1);
            if (session.GroundItems.Count == 0) continue;
            dropped++;
            var (id, ground) = session.GroundItems.Single();
            Assert.Equal(session.MonsterId(1), id);
            Assert.Equal((210, 200), (ground.GridX, ground.GridY));
            Assert.Equal(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath),
                ground.Blob(falling: true)), kill[^1]);     // it flies and lands
        }
        Assert.InRange(dropped, 8, 35);     // 10 % of 200
    }

    // A session whose kill dropped the scroll: the first seed that drops.
    static (InstanceSessionPoe2 Session, uint Id, WorldItemObjectPoe2 Ground) Dropped()
    {
        for (int seed = 0; seed < 1000; seed++)     // one kill in ten drops
        {
            var session = InWorld(seed);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
            session.Tick(1);
            if (session.GroundItems.Count == 1) { var (id, ground) = session.GroundItems.Single(); return (session, id, ground); }
        }
        throw new Xunit.Sdk.XunitException("none of 1000 kills dropped one item");
    }

    static byte[] Pick(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    [Fact]
    public void A_click_on_the_item_walks_to_it_then_puts_it_in_the_main_inventory()
    {
        var (session, id, ground) = Dropped();
        var start = session.Walk.Cell(2);

        var echo = session.Handle(Pick(id), 2);
        session.Handle(InstanceCombatPoe2Tests.Release, 2);   // the client lets go at once
        // 3 cells from the item (the punch brought the player there): inside the client's interaction distance, so taken
        // at once without a step (live 2026-11-29 a first click beside an item took nothing).
        var taken = session.Tick(2.01);

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(InstanceSessionPoe2.DefaultPlayerId, start.X, start.Y, 210, 200, 0x2000C266, 0x8400, id, 0x8002),
            echo.Single());
        var entry = session.MainInventory.Single();
        Assert.Equal((0, 0), (entry.X, entry.Y));
        Assert.Equal([InstanceProtocolPoe2.RemoveObject(id),
            InstanceInventoriesPoe2.InventoryChange(1, 1, [], [new InventoryItem(entry.Id, 0, 0, ground.Item)])], taken);
        Assert.Equal("02FA" + id.ToString("X8") + "00000000" + "00" + "0000", Convert.ToHexString(taken[0]));
        Assert.Empty(session.GroundItems);
    }

    // A C→S 0x63 of the patched client: the direction and the client's own cell.
    static byte[] Move(int dx, int dy, int x, int y)
    {
        var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(0x63).U8(0);
        foreach (int v in new[] { dx, dy, x, y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    [Fact]
    public void A_click_on_an_item_farther_than_the_interaction_distance_walks_only_up_to_it()
    {
        // The client's interaction distance of a WorldItem is 20 cells (0x14198e1fb): from 30 cells away it walks 10 (1.0: 6) and
        // takes the item there (live: it stopped 19.4-19.9 cells short), so the estimate ends 20 cells from the item.
        var (session, id, _) = Dropped();
        session.Handle(Move(0, 0, 240, 200), 2);   // the client reports it stands at (240, 200)

        var echo = session.Handle(Pick(id), 2);
        session.Handle(InstanceCombatPoe2Tests.Release, 2);

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(InstanceSessionPoe2.DefaultPlayerId, 240, 200, 210, 200, 0x2000C266, 0x8400, id, 0x8002),
            echo.Single());
        int walked = 6;
        Assert.Empty(session.Tick(2 + walked / 37.0 - 0.05));   // at 37 cells/s: on the way
        var taken = session.Tick(2.3);
        Assert.Equal(InstanceProtocolPoe2.RemoveObject(id), taken[0]);
        Assert.Equal((240 - walked, 200), session.Walk.Cell(2.3));
    }

    [Fact]
    public void A_click_on_an_item_within_the_interaction_distance_takes_it_where_the_player_stands()
    {
        // 15 cells: the client does not walk (live: items taken from up to 17.9 cells, the next report in the same cell),
        // so the next action's from-cell stays the client's (before: the estimate walked to 2 cells from the item).
        var (session, id, _) = Dropped();
        session.Handle(Move(0, 0, 225, 200), 2);

        session.Handle(Pick(id), 2);
        session.Handle(InstanceCombatPoe2Tests.Release, 2);
        var taken = session.Tick(2.01);

        Assert.Equal(InstanceProtocolPoe2.RemoveObject(id), taken[0]);
        Assert.Equal((225, 200), session.Walk.Cell(3));
    }

    [Fact]
    public void An_inventory_change_is_poe1s_with_the_route_byte()
    {
        var item = Poe2Items.Create(Wisdom, 2);

        Assert.Equal("00DE" + "00" + "00" + "00000001" + "00000003" + "00000001" + "00000007" + "00000001"
            + "00000009" + "04" + "01" + "000F" + Convert.ToHexString(item.Payload()) + "00",
            Convert.ToHexString(InstanceInventoriesPoe2.InventoryChange(1, 3, [7], [new InventoryItem(9, 4, 1, item)])));
    }

    [Fact]
    public void Stacks_grow_before_a_new_cell_is_taken()
    {
        var inventory = new Poe2Inventory(1, 2, 1);
        inventory.Add(Poe2Items.Create(Wisdom, 39), 1, 1, 40);

        var change = inventory.Add(Poe2Items.Create(Wisdom, 3), 1, 1, 40);

        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(1, 2, [1],
            [new InventoryItem(2, 0, 0, Poe2Items.Create(Wisdom, 40)), new InventoryItem(3, 1, 0, Poe2Items.Create(Wisdom, 2))]), change);
        Assert.Null(inventory.Add(Poe2Items.Create(Wisdom, 39), 1, 1, 40));    // full: nothing changes
        Assert.Equal(2, inventory.Items.Count);
    }
    // Wave 71: an Act 1 boss (here Beira's variety on a life-1 monster) drops its quest item; picking it up sets the held
    // flag (QuestItems' TriggeredQuestFlag), and a second kill with the item carried drops no second one.
    [Fact]
    public void A_boss_drops_its_quest_item_and_the_pickup_sets_its_held_flag()
    {
        const string headId = "Metadata/Items/QuestItems/Gallows/Act1/CroneDrop";
        var head = new Poe2Items.ItemType(headId, 3650, "Head of the Winter Wolf", 0x7a7a7a7a, 1, 1, 1, 44600, ["Base", "Quest"]);
        var quests = new Poe2Quests(["CroneDropHeld", "CroneDropUsed"], [], new Dictionary<string, string[]>(),
            questItems: new Dictionary<string, Poe2Quests.QuestItem> { [headId] = new("CroneDropHeld", "CroneDropUsed", "") });
        InstanceSessionPoe2 Fight(params string[] flags)
        {
            var beira = new Poe2Monster("Metadata/Monsters/Hags/UrchinHagBoss", 237, 3, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents));
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
                monsters: [beira], random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [headId] = head },
                quests: quests, questFlags: flags);
            session.Handle(AreaGenerated, 0);
            session.Handle(PunchZombie, 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            session.Tick(1);
            return session;
        }

        var session = Fight();
        var (id, ground) = Assert.Single(session.GroundItems);
        Assert.Equal(head.Hash, ground.Item.TypeHash);
        session.Handle(Pick(id), 2);
        session.Tick(3);
        Assert.Equal(head.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        Assert.Contains("CroneDropHeld", session.QuestFlags);

        Assert.Empty(Fight("CroneDropUsed").GroundItems);   // used already: not again
    }

    // A bag of 60 scroll stacks, all full but the first (38 of 40), and 5 scrolls dropped at the player's feet: two fit on
    // the first stack, the other three need a cell.
    static (InstanceSessionPoe2 Session, uint Ground, List<IReadOnlyList<SavedItem>> Saves) FullBagOverFiveScrolls()
    {
        var saves = new List<IReadOnlyList<SavedItem>>();
        var items = Enumerable.Range(0, 60).Select(i => new SavedItem(1, (byte)(i % 12), (byte)(i / 12), Wisdom.Hash, i == 0 ? 38 : 40))
            .Append(new SavedItem(InstanceItemsPoe2.CursorInventoryId, 0, 0, Wisdom.Hash, 5));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom }, items: items, onItems: saves.Add);
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString("002B00"), 1);
        Assert.Null(session.Held);
        Assert.Equal(60, session.MainInventory.Count);
        saves.Clear();
        return (session, Assert.Single(session.GroundItems).Key, saves);
    }

    const int AllScrolls = 38 + 59 * 40 + 5;

    static IReadOnlyList<byte[]> ClickAndWait(InstanceSessionPoe2 session, uint id, double now)
    {
        session.Handle(Pick(id), now);
        session.Handle(InstanceCombatPoe2Tests.Release, now);
        return session.Tick(now + 1);
    }

    // The last cell's full stack goes to the hand: exactly one cell is free.
    static byte[] ClearLastCell(InstanceSessionPoe2 session, double now)
    {
        uint last = session.MainInventory.Single(e => (e.X, e.Y) == (11, 4)).Id;
        return session.Handle(Convert.FromHexString($"002A0000000001{last:X8}000000"), now)[0];
    }

    [Fact]
    public void A_stack_that_only_partly_fits_stays_whole_on_the_ground_until_a_cell_is_free()
    {
        var (session, id, saves) = FullBagOverFiveScrolls();
        var ground = session.GroundItems[id];
        var bag = session.MainInventory;

        // Refused twice: nothing is sent or saved, and the same stacks and the same ground item are there.
        for (int now = 2; now <= 4; now += 2)
        {
            Assert.Equal("012B00", Convert.ToHexString(Assert.Single(ClickAndWait(session, id, now))));   // "I have no more room."
            Assert.Equal(bag, session.MainInventory);
            Assert.Same(ground, Assert.Single(session.GroundItems, g => g.Key == id).Value);
            Assert.Equal(5, (int)ground.Item.StackSize);
        }
        Assert.Empty(saves);

        // 60 changes brought the bag in on entry. The next one is the 61st: the refusals used no revision.
        uint first = bag.Single(e => (e.X, e.Y) == (0, 0)).Id, last = bag.Single(e => (e.X, e.Y) == (11, 4)).Id;
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(1, 61, [last], []), ClearLastCell(session, 6));
        var taken = ClickAndWait(session, id, 7);

        var grown = session.MainInventory.Single(e => (e.X, e.Y) == (0, 0));
        var rest = session.MainInventory.Single(e => (e.X, e.Y) == (11, 4));
        Assert.Equal((40, 3), ((int)grown.Item.StackSize, (int)rest.Item.StackSize));
        Assert.Equal([InstanceProtocolPoe2.RemoveObject(id), InstanceInventoriesPoe2.InventoryChange(1, 62, [first],
            [new InventoryItem(grown.Id, 0, 0, grown.Item), new InventoryItem(rest.Id, 11, 4, rest.Item)])], taken);
        Assert.Empty(session.GroundItems);
        Assert.Equal(AllScrolls, saves[^1].Sum(s => s.Stack));

        // A late second click on the item that is gone gives nothing.
        int saved = saves.Count;
        Assert.DoesNotContain(ClickAndWait(session, id, 9), m => m[1] == InstanceInventoriesPoe2.InventoryChangeId);
        Assert.Equal(saved, saves.Count);
        Assert.Equal(AllScrolls, session.SavedItems.Sum(s => s.Stack));
    }

    [Fact]
    public void A_step_away_cancels_the_pickup_and_leaves_the_stack_for_a_later_click()
    {
        var (session, id, saves) = FullBagOverFiveScrolls();
        var ground = session.GroundItems[id];
        ClearLastCell(session, 2);                              // room for it: only the step stops the pickup
        var bag = session.MainInventory;
        saves.Clear();
        session.Handle(Move(0, 0, 240, 200), 3);                // 40 cells away: a walk of 20 comes first

        session.Handle(Pick(id), 4);
        session.Handle(InstanceCombatPoe2Tests.Release, 4);
        Assert.Empty(session.Tick(4.2));                        // on the way
        session.Handle(Move(1, 0, 233, 200), 4.2);
        Assert.DoesNotContain(session.Tick(6), m => m[1] == InstanceInventoriesPoe2.InventoryChangeId);

        Assert.Same(ground, Assert.Single(session.GroundItems, g => g.Key == id).Value);
        Assert.Equal(bag, session.MainInventory);
        Assert.Empty(saves);

        session.Handle(Move(0, 0, 240, 200), 7);
        Assert.Equal(InstanceProtocolPoe2.RemoveObject(id), ClickAndWait(session, id, 7)[0]);
        Assert.Empty(session.GroundItems);
        Assert.Equal(AllScrolls, Assert.Single(saves).Sum(s => s.Stack));
    }

    // ---- the button of a click held on, and another action during the walk (live 2026-12-25) ----

    const uint Interact = 0x2000C266, Punch = 0x102;

    static bool Starts(byte[] m) => m[0] == 0x01 && m[1] == 0xc8;

    // A press at the ground, relative to the player.
    static byte[] PressAt(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    // The client's re-send while the button stays held: no press flag, options bit 4; onto an object, or at the ground.
    static byte[] HeldOn(uint skill, uint target, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0000FF1B" + target.ToString("X8") + x.ToString("X8") + y.ToString("X8"));

    static byte[] HeldAt(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0000FF13" + x.ToString("X8") + y.ToString("X8"));

    // Two full stacks of scrolls on the ground at (200, 200), where the player stands, and none in the bag.
    static (InstanceSessionPoe2 Session, uint First, uint Second) TwoOnTheGround()
    {
        SavedItem[] items = [new(1, 0, 0, Wisdom.Hash, 40), new(1, 1, 0, Wisdom.Hash, 40)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom }, items: items);
        session.Handle(AreaGenerated, 0);
        foreach (var entry in session.MainInventory)
        {
            session.Handle(Convert.FromHexString($"002A0000000001{entry.Id:X8}000000"), 0.5);
            session.Handle(Convert.FromHexString("002B00"), 0.6);
        }
        uint[] ids = [.. session.GroundItems.Keys.Order()];
        Assert.Equal((2, 0), (ids.Length, session.MainInventory.Count));
        return (session, ids[0], ids[1]);
    }

    [Fact]
    public void One_click_held_past_the_pickup_takes_only_the_item_clicked()
    {
        // Live 14:35:35.041: item 0x10af clicked and taken 3 ms later; at .111, the button still down, the client named the
        // next label (0x10aa, no press flag), and that was taken too.
        var (session, first, second) = TwoOnTheGround();
        session.Handle(Pick(first), 2);
        Assert.Equal(InstanceProtocolPoe2.RemoveObject(first), session.Tick(2.003)[0]);

        Assert.Empty(session.Handle(HeldOn(Interact, second, 200, 200), 2.07));
        session.Handle(InstanceCombatPoe2Tests.Release, 2.1);
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(second), session.Tick(3));
        Assert.Equal(second, Assert.Single(session.GroundItems).Key);

        Assert.Equal(InstanceProtocolPoe2.RemoveObject(second), ClickAndWait(session, second, 4)[0]);   // its own click
        Assert.Empty(session.GroundItems);
    }

    [Fact]
    public void One_click_held_past_the_pickup_casts_nothing()
    {
        // Live 15:17:05.977: item 0x10a5 clicked and taken 16 ms later; at 06.052, the button still down, the client named
        // the button's skill at the ground (no press flag), and that was cast.
        var (session, first, _) = TwoOnTheGround();
        session.Handle(Pick(first), 2);
        Assert.Equal(InstanceProtocolPoe2.RemoveObject(first), session.Tick(2.016)[0]);

        Assert.Empty(session.Handle(HeldAt(Punch, 2, 0), 2.075));
        Assert.DoesNotContain(session.Tick(2.1), Starts);
        Assert.Null(session.HeldSkillId);

        // The next press is a use again, held or not, whether or not the client told of the release.
        Assert.Single(session.Handle(PressAt(Punch, 2, 0), 2.5), Starts);
        Assert.Empty(session.Handle(HeldAt(Punch, 0, 2), 2.6));
        Assert.Equal((0, 2), session.HeldAim);
    }

    [Fact]
    public void A_click_held_during_the_walk_to_an_item_neither_casts_nor_changes_the_item()
    {
        // The label leaves the cursor as the player walks: the client re-sends with what is there now.
        var (session, first, second) = TwoOnTheGround();
        session.Handle(Move(0, 0, 240, 200), 2);
        session.Handle(Pick(first), 3);

        Assert.Empty(session.Handle(HeldAt(Punch, -5, 0), 3.1));
        Assert.Empty(session.Handle(HeldAt(InstanceSessionPoe2.ClickMoveSkill, -5, 0), 3.2));
        Assert.Empty(session.Handle(HeldOn(Interact, second, 200, 200), 3.3));
        var taken = session.Tick(4);

        Assert.Equal(InstanceProtocolPoe2.RemoveObject(first), taken[0]);
        Assert.DoesNotContain(taken, Starts);
        Assert.Equal(second, Assert.Single(session.GroundItems).Key);
    }

    [Fact]
    public void A_held_skill_passing_over_an_item_does_not_take_it()
    {
        var (session, first, _) = TwoOnTheGround();
        session.Handle(PressAt(Punch, 2, 0), 2);

        Assert.Empty(session.Handle(HeldOn(Interact, first, 200, 200), 2.2));
        session.Tick(2.3);

        Assert.Equal(2, session.GroundItems.Count);
        Assert.Equal(Punch, session.HeldSkillId);
    }

    [Fact]
    public void A_skill_used_during_the_walk_to_an_item_replaces_the_pickup()
    {
        // 40 cells away: 20 to walk at 37 cells a second. The client drops the walk for the skill where it has got.
        var (session, first, _) = TwoOnTheGround();
        session.Handle(Move(0, 0, 240, 200), 2);
        session.Handle(Pick(first), 3);
        session.Handle(InstanceCombatPoe2Tests.Release, 3.05);
        Assert.Empty(session.Tick(3.2));

        var start = Assert.Single(session.Handle(PressAt(Punch, 2, 0), 3.2), Starts);
        session.Handle(InstanceCombatPoe2Tests.Release, 3.25);
        session.Tick(5);

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(InstanceSessionPoe2.DefaultPlayerId, 233, 200, 235, 200, Punch, 0x8400, sequence: 0x8002), start);
        Assert.Equal((2, 0), (session.GroundItems.Count, session.MainInventory.Count));
    }

    [Fact]
    public void Another_keys_hold_waits_for_the_pickup_and_then_goes_on()
    {
        var (session, first, _) = TwoOnTheGround();
        session.Handle(Move(0, 0, 240, 200), 2);
        session.Handle(PressAt(Punch, 2, 0), 3);                // a key held: its swing ends at 3.606
        session.Handle(Pick(first), 3.4);                       // the mouse: a walk of 20 cells, until 3.94

        Assert.DoesNotContain(session.Tick(3.7), Starts);
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(first), session.Tick(4));
        Assert.Contains(session.Tick(4.03), Starts);
    }

    [Fact]
    public void A_click_let_go_while_it_waits_for_the_action_in_progress_is_not_held_afterwards()
    {
        var (session, first, _) = TwoOnTheGround();
        session.Handle(PressAt(Punch, 2, 0), 3);
        Assert.Empty(session.Handle(Pick(first), 3.01));        // within 30 ms of the swing's start: it waits
        session.Handle(InstanceCombatPoe2Tests.Release, 3.02);
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(first), session.Tick(3.05));

        Assert.Single(session.Handle(HeldAt(Punch, 2, 0), 3.2), Starts);   // another key, down all along
    }

    // Recorded on the official server, 28 Dec, 1.0.1, seven of seven: "no room" and the item falls again on its cell, as a new object.
    [Fact]
    public void An_item_without_room_falls_again_as_a_new_object()
    {
        InstanceSessionPoe2.FullBagFalls = true;
        var (session, id, saves) = FullBagOverFiveScrolls();
        var ground = session.GroundItems[id];
        var sent = ClickAndWait(session, id, 2);
        Assert.Contains(sent, m => Convert.ToHexString(m) == "012B00");
        Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(id)));
        Assert.DoesNotContain(id, session.GroundItems.Keys);
        var again = Assert.Single(session.GroundItems, g => g.Value.Item.TypeHash == ground.Item.TypeHash && (g.Value.GridX, g.Value.GridY) == (ground.GridX, ground.GridY));
        Assert.Equal(5, (int)again.Value.Item.StackSize);
        Assert.Empty(saves);
        ClearLastCell(session, 6);
        ClickAndWait(session, again.Key, 7);
        Assert.Empty(session.GroundItems);
    }

    [Fact]
    public void A_bag_that_fills_on_the_way_leaves_the_item_for_another_click()
    {
        var items = Enumerable.Range(0, 60).Where(i => i is not (11 or 23 or 35))
            .Select(i => new SavedItem(1, (byte)(i % 12), (byte)(i / 12), Wisdom.Hash, 40))
            .Append(new SavedItem(1, 11, 0, Club.Hash, 1));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            walkSpeed: 10, itemTypes: Gear, items: items);
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString($"002A0000000001{session.MainInventory.Single(e => e.X == 11 && e.Y == 0).Id:X8}000000"), 0);
        session.Handle(Convert.FromHexString("002B00"), 0);                               // the club to the ground
        uint club = Assert.Single(session.GroundItems).Key;
        session.Handle(Convert.FromHexString("00630080B400000000"), 1);
        session.Tick(6);
        session.Handle(Pick(club), 6);
        session.Tick(6.2);
        Assert.Single(session.GroundItems);                                               // still under way
        uint scroll = session.MainInventory.Single(e => (e.X, e.Y) == (0, 0)).Id;
        session.Handle(Convert.FromHexString($"002A0000000001{scroll:X8}000000"), 6.2);
        session.Handle(Convert.FromHexString("002C00000000010000000B00000001000000"), 6.2);   // into the middle of the free column
        Assert.Null(session.Held);
        for (double now = 6.3; now < 16; now += 0.1) session.Tick(now);
        Assert.Equal(club, Assert.Single(session.GroundItems).Key);
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Club.Hash);
        scroll = session.MainInventory.Single(e => (e.X, e.Y) == (11, 1)).Id;
        session.Handle(Convert.FromHexString($"002A0000000001{scroll:X8}000000"), 16);
        session.Handle(Convert.FromHexString("002C00000000010000000000000000000000"), 16);
        for (int again = 0; again < 2; again++)
        {
            session.Handle(Pick(club), 17 + 5 * again);
            session.Handle(InstanceCombatPoe2Tests.Release, 17 + 5 * again);
            session.Tick(21 + 5 * again);
            Assert.Empty(session.GroundItems);
            Assert.Single(session.MainInventory, e => e.Item.TypeHash == Club.Hash);
        }
    }
}
