using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Equipping PoE2 items: moves into and out of the equipment inventories, the model, hands, skills and stats
/// they change, and the saved equipment (PORTING-POE2.md, wave 40; written without a live test).</summary>
public class EquipmentPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, Cursor = 13, BodyArmour = 2, Weapon1 = 3, Offhand1 = 4, Helm = 5;

    static readonly Poe2Items.ItemType WoodenClub = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1",
        2040, "Wooden Club", 1886603766, 2, 3, 1, 52869,
        ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Weapon", "Quality", "Sockets"],
        ItemClass: 12, Weapon: new(6, 10, 690, 13, 500), StartingClasses: [6], Attack: new(400, 400), Wieldable: 5, ClassName: "One Hand Mace");
    static readonly Poe2Items.ItemType Hammer = WoodenClub with
    {
        Id = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace2", Row = 2041, Name = "Smithing Hammer",
        Hash = 316048500, VisualIdentity = 7792, Weapon = new(11, 18, 690, 13, 500), StartingClasses = null,
    };
    static readonly Poe2Items.ItemType Cuirass = new("Metadata/Items/Armours/BodyArmours/FourBodyStr1", 2259, "Rusted Cuirass",
        2537089471, 2, 3, 1, 45422, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Armour", "Sockets"],
        ItemClass: 24, Armour: new(45, 0, 0), ClassName: "Body Armour");
    static readonly Poe2Items.ItemType Circlet = new("Metadata/Items/Armours/Helmets/FourHelmetInt1", 2400, "Twig Circlet",
        0x0a0b0c0d, 2, 2, 1, 1234, ["Base", "Mods", "Armour", "Sockets"], ItemClass: 25, Armour: new(0, 0, 20), ClassName: "Helmet");
    static readonly Poe2Items.ItemType Shield = new("Metadata/Items/Armours/Shields/FourShieldStr1", 2492, "Splintered Tower Shield",
        3183614851, 2, 4, 1, 42481, ["Base", "Mods", "Armour", "Sockets"], ItemClass: 26, Stance: 9, Armour: new(18, 0, 0),
        Wieldable: 12, ClassName: "Shield");
    static readonly Poe2Items.ItemType Bow = new("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", 2191, "Crude Bow",
        111853806, 2, 4, 1, 46436, ["Base", "Mods", "Weapon", "Sockets"], ItemClass: 13, Stance: 4,
        Weapon: new(6, 9, 833, 120, 500), Wieldable: 6, ClassName: "Bow");
    // An item-types.json from before wave 40 had no class for jewellery and quivers: the folder says what they are.
    static readonly Poe2Items.ItemType Quiver = new("Metadata/Items/Quivers/FourQuiver1", 2700, "Broadhead Quiver", 0x51515151,
        2, 3, 1, 777, ["Base", "Mods", "Sockets"]);
    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 2583, "Iron Ring", 3693964635, 1, 1, 1, 36880,
        ["Base", "LocalStats", "Mods", "Sockets"]);

    // 1.0's ArmourTypes: IncreasedMovementSpeed -500 on every body armour of strength.
    static readonly Poe2Items.ItemType Plate = Cuirass with { Id = "Metadata/Items/Armours/BodyArmours/FourBodyStr2", Hash = 2296070016, Armour = new(66, 0, 0, -500) };
    static readonly Poe2Items.ItemType LightPlate = Plate with
    {
        Id = "Metadata/Items/Armours/BodyArmours/FourBodyDex9", Hash = 0x0a0b0c10,
        Implicits = [new("BodyArmourImplicitIgnorePenalty1", 59829, [new("ignore_armour_movement_penalties", 1, 1)])],
    };
    static readonly Poe2Items.ItemType SwiftBoots = Circlet with
    {
        Id = "Metadata/Items/Armours/Boots/FourBootsDex1", Hash = 0x0a0b0c0e, Armour = new(0, 5, 0), ClassName = "Boots",
        Implicits = [new("Swift", 31, [new("base_movement_velocity_+%", 30, 30)])],
    };

    static readonly Poe2Items.ItemType GlassShank = WoodenClub with
    {
        Id = "Metadata/Items/Weapons/OneHandWeapons/Daggers/FourDagger1", Name = "Glass Shank", Hash = 0x0a0b0c11, StartingClasses = [4, 4],
        Wieldable = 1, ClassName = "Dagger",
    };
    static readonly Poe2Items.ItemType HeavyClub = WoodenClub with
        { Id = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace5", Hash = 0x0a0b0c12, StartingClasses = null, Requirements = new(16, 0, 0) };
    // BaseItemTypes row 2527 with its display implicit, and the gem of the skill it names (gems.json, level 1).
    static readonly Poe2Items.ItemType TowerShield = Shield with
        { Hash = 0x0a0b0c13, Id = Shield.Id + "0", ClassName = "TowerShield", Implicits = [new("ShieldImplicitDisplayRaiseShield1", 50721, [])] };
    static readonly Poe2Gems Blocking = new([new("Metadata/Items/Gem/SkillGemShieldBlock", 4032, "Raise Shield", 3564806899, 420, 421, 4, Poe2Gems.SkillKind, 1, 0, 0, 0,
        new(373, "ShieldBlockPlayer", 475738795, "shield_block", "Raise Shield", CastMs: 1000, Types: ["Channel", "ShieldSkill", "UsableWhileMoving", "Attack", "Melee"],
            Sets: [new("ShieldBlockPlayer", [], new Dictionary<string, int> { ["base_minimum_channel_time_ms"] = 250 })]),
        [new(1, 12552, [15958], new(0, 0, [new(-2000, 0)]))], Weapons: [12, 28, 29, 27])], []);

    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Types =
        new[] { WoodenClub, Hammer, Cuirass, Circlet, Shield, Bow, Quiver, Ring, Plate, LightPlate, SwiftBoots, GlassShank, HeavyClub, TowerShield }.ToDictionary(t => t.Id);

    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);

    // A warrior as the Gateway builds one: the club's skills, stats and look, and the club as the starting weapon.
    static InstanceSessionPoe2 InWorld(IEnumerable<SavedItem>? items = null, List<IReadOnlyList<SavedItem>>? saved = null,
        IEnumerable<int>? skillSlots = null)
    {
        var sheet = Poe2CharacterStats.For(Warrior, 1);
        var player = new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, ClassRow: Warrior.Index,
            Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(Warrior, WoodenClub)],
            Skills: Poe2StartingSkills.For(Warrior, WoodenClub), Visible: [Poe2Items.Visible(WoodenClub)]);
        var session = new InstanceSessionPoe2(player, itemTypes: Types, weapon: WoodenClub, items: items,
            onItems: saved is null ? null : saved.Add, skillSlots: skillSlots, gemTable: Blocking) { SendEquipmentLook = true };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    /// <summary>With a helmet on, a gem's skill came without its mana cost until the hands changed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Weapon_grant_presses_are_bound_to_the_original_item_even_for_the_same_base(bool swapSet)
    {
        var wand = new Poe2Items.ItemType("Metadata/Items/Weapons/OneHandWeapons/Wands/First", 10, "First", 1001, 1, 3, 1, 1,
            ["Base", "Mods", "Wieldable"], ItemClass: 8, ClassName: "Wand", Stance: 2, Wieldable: 2,
            Grants: new(1, "FirstBolt", "First Bolt", 750, [[1, 20, 30, 3, 5]]));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: Warrior.Index,
            Skills: Poe2StartingSkills.For(Warrior, wand)), itemTypes: new[] { wand }.ToDictionary(t => t.Id),
            items: [Saved(Weapon1, wand), Saved(Main, wand), Saved(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Weapon2Row), wand)]);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        const uint id = Poe2StartingSkills.WeaponGrantedSkillId;
        var press = Convert.FromHexString($"01A500{id:X8}0400FF000000001400000000");
        session.Handle(press, 0);
        Assert.Equal(id, session.HeldSkillId);
        session.Handle(PickUp(Main, session.MainInventory.Single().Id), 0.1);
        session.Handle(Place(swapSet ? InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Weapon2Row) : Weapon1), 0.2);
        if (swapSet)
        {
            Assert.Equal(id, session.HeldSkillId);
            session.Handle(Convert.FromHexString("00FE0001"), 0.3);
            Assert.Equal(1, session.WeaponSet);
        }
        Assert.Null(session.HeldSkillId);
        Assert.Single(session.PlayerSkills, skill => skill.Id == id);
    }

    [Fact]
    public void A_held_grant_cannot_be_replayed_as_the_next_weapon_using_the_same_actor_id()
    {
        var first = new Poe2Items.ItemType("Metadata/Items/Weapons/OneHandWeapons/Wands/First", 10, "First", 1001, 1, 3, 1, 1,
            ["Base", "Mods", "Wieldable"], ItemClass: 8, ClassName: "Wand", Stance: 2, Wieldable: 2,
            Grants: new(1, "FirstBolt", "First Bolt", 750, [[1, 20, 30, 3, 5]]));
        var second = first with { Id = "Metadata/Items/Weapons/OneHandWeapons/Wands/Second", Hash = 1002, Row = 11,
            Grants = new(2, "SecondBolt", "Second Bolt", 700, [[1, 40, 50, 30, 50]]) };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: Warrior.Index,
            Skills: Poe2StartingSkills.For(Warrior, first)), itemTypes: new[] { first, second }.ToDictionary(t => t.Id),
            items: [Saved(Weapon1, first), Saved(Main, second)]);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        const uint id = Poe2StartingSkills.WeaponGrantedSkillId;
        var press = Convert.FromHexString($"01A500{id:X8}0400FF000000001400000000");
        session.Handle(press, 0);
        Assert.Equal(id, session.HeldSkillId);
        session.Handle(PickUp(Main, session.MainInventory.Single().Id), 0.1);
        session.Handle(Place(Weapon1), 0.2);
        Assert.Null(session.HeldSkillId);
        Assert.Equal(first.Hash, session.Held?.Item.TypeHash);
        Assert.Equal(40u, session.PlayerSkills.Single(skill => skill.Id == id).EffectsPerLevelRow);
        session.Tick(1.5);
        Assert.Null(session.HeldSkillId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_wand_and_sceptre_use_separate_slots_even_for_offset_clicks(byte set)
    {
        var wand = new Poe2Items.ItemType("Metadata/Items/Weapons/OneHandWeapons/Wands/First", 10, "First", 1001, 1, 3, 1, 1,
            ["Base", "Mods", "Wieldable"], ItemClass: 8, ClassName: "Wand", Stance: 2, Wieldable: 2);
        var sceptre = new Poe2Items.ItemType("Metadata/Items/Weapons/OneHandWeapons/Sceptres/First", 11, "Sceptre", 1002, 2, 3, 1, 2,
            ["Base", "Mods", "Wieldable"], ItemClass: 32, ClassName: "Sceptre", Stance: 13, Wieldable: 13, Spirit: 100);
        byte left = Poe2Equipment.MainRow(set), right = Poe2Equipment.OffRow(set);
        uint main = InstanceInventoriesPoe2.InventoryId(left), off = InstanceInventoriesPoe2.InventoryId(right);
        var saved = new List<IReadOnlyList<SavedItem>>();
        InstanceSessionPoe2 Load(IReadOnlyList<SavedItem> items)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: Warrior.Index),
                itemTypes: new[] { wand, sceptre }.ToDictionary(t => t.Id), items: items, onItems: saved.Add);
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        void Pair(InstanceSessionPoe2 s)
        {
            Assert.Equal(wand.Hash, Assert.Single(s.Worn[left]).Item.TypeHash);
            Assert.Equal(sceptre.Hash, Assert.Single(s.Worn[right]).Item.TypeHash);
            Assert.Equal(set == 0 ? 100 : 0, s.SpiritMaximum);
        }

        var session = Load([Saved(main, wand), Saved(Main, sceptre), Saved(Main, sceptre, 3)]);
        session.Handle(PickUp(Main, session.MainInventory.First().Id), 0);
        Assert.NotEmpty(session.Handle(Place(off, 1, 2), 0.1));
        Assert.Null(session.Held);
        Pair(session);
        session.Handle(PickUp(Main, session.MainInventory.Single().Id), 0.2);
        Assert.Empty(session.Handle(Place(main, 1, 2), 0.3));
        Assert.Equal(sceptre.Hash, session.Held?.Item.TypeHash);
        Pair(session);
        session.Handle(Place(Main), 0.4);
        var loaded = Load(saved.Last());
        Pair(loaded);
        Assert.Equal(sceptre.Hash, Assert.Single(loaded.MainInventory).Item.TypeHash);
    }

    /// <summary>With a helmet on, a gem's skill came without its mana cost until the hands changed.</summary>
    [Fact]
    public void A_gems_skill_enters_whole_with_equipment_on()
    {
        var effect = new Poe2Gems.Effect(9, "Slam", 9, "slam", "Slam", Types: ["Attack", "Melee", "Slam"]);
        var gem = new Poe2Gems.Gem("Metadata/Items/Gems/Slam", 9, "Slam", 9, 9, 9, 1, Poe2Gems.SkillKind, 1, 100, 0, 0, effect,
            [new Poe2Gems.Level(1, 1, [1], new Poe2Gems.Combat(0, 0, [new(0, 0)], Mana: 7))], SkillTypes: ["Attack", "Melee", "Slam"]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(9, 1, 0)];
        IReadOnlyList<(uint, int)>? Stats(params SavedItem[] items)
        {
            var starting = Poe2StartingSkills.For(Warrior, WoodenClub);
            var player = new PlayerObjectPoe2(200, 200, 58, ClassRow: Warrior.Index,
                Skills: [.. starting, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(starting))]);
            var session = new InstanceSessionPoe2(player, itemTypes: Types, weapon: WoodenClub, items: items.Length == 0 ? null : items, gems: gems, gemTable: table);
            return session.PlayerSkills.Single(s => s.Id == InstanceGemsPoe2.FirstGemSkillId).Stats;
        }

        var bare = Stats();
        Assert.Contains(bare!, s => s.Item1 == InstanceGemsPoe2.ManaCostStat);
        Assert.Equal(bare, Stats(Saved(Weapon1, WoodenClub), Saved(Helm, Circlet)));
    }

    static byte[] PickUp(uint inventory, uint item) =>
        Convert.FromHexString("003900" + inventory.ToString("X8") + item.ToString("X8") + "00000000" + "FF" + "00" + "00");

    static byte[] Place(uint inventory, uint x = 0, uint y = 0) =>
        Convert.FromHexString("003800" + inventory.ToString("X8") + x.ToString("X8") + y.ToString("X8") + "00" + "FF" + "00" + "00");

    static IEnumerable<string> Ids(IEnumerable<byte[]> messages) => messages.Select(m => Convert.ToHexString(m, 0, 2));

    static SavedItem Saved(uint inventory, Poe2Items.ItemType type, byte x = 0, byte y = 0) => new(inventory, x, y, type.Hash, 1);

    // The Inventories component update (0x2f9 to component 7; its compact length is one byte here).
    static bool IsWorn(byte[] m) => m[0] == 0x02 && m[1] == 0xf9 && m[14] == InstanceEquipmentPoe2.InventoriesComponent;

    static uint IdOf(InstanceSessionPoe2 s, Poe2Items.ItemType type) => s.MainInventory.Single(e => e.Item.TypeHash == type.Hash).Id;

    // The values of a stats update (0x1d3: header 11 bytes, u8, compact count, then compact key and value pairs; all
    // small here).
    static Dictionary<uint, int> StatsOf(byte[] update)
    {
        var stats = new Dictionary<uint, int>();
        int at = 14, count = ReadCompact(update, ref at);
        for (int i = 0; i < count; i++)
        {
            uint key = (uint)ReadCompact(update, ref at);
            stats[key] = ReadSigned(update, ref at);
        }
        return stats;
    }

    static int ReadCompact(byte[] b, ref int at)
    {
        byte first = b[at++];
        if (first < 0x80) return first;
        if (first < 0xc0) return (first & 0x3f) << 8 | b[at++];
        if (first < 0xe0) { int v = (first & 0x1f) << 16 | b[at] << 8 | b[at + 1]; at += 2; return v; }
        throw new NotSupportedException();
    }

    // InstanceProtocol.CompactInt read back: 7 bits, or 0x80 + 14 bits, sign-extended.
    static int ReadSigned(byte[] b, ref int at)
    {
        byte first = b[at++];
        if (first < 0x80) return (first & 0x40) != 0 ? first - 0x80 : first;
        if (first < 0xc0) { int v = (first & 0x3f) << 8 | b[at++]; return (v & 0x2000) != 0 ? v - 0x4000 : v; }
        throw new NotSupportedException();
    }

    [Fact]
    public void Each_kind_of_item_fits_its_own_rows()
    {
        Assert.True(Poe2Equipment.Fits(WoodenClub, Poe2Equipment.Weapon1Row));
        Assert.True(Poe2Equipment.Fits(WoodenClub, Poe2Equipment.Offhand1Row));   // beside another mace
        Assert.False(Poe2Equipment.Fits(Bow, Poe2Equipment.Offhand1Row));
        Assert.True(Poe2Equipment.Fits(Cuirass, Poe2Equipment.BodyArmourRow));
        Assert.False(Poe2Equipment.Fits(Cuirass, Poe2Equipment.HelmRow));
        Assert.True(Poe2Equipment.Fits(Shield, Poe2Equipment.Offhand1Row));
        // The shields' three classes of 1.0 (and what Renly sells of them).
        foreach (string name in new[] { "Shield", "TowerShield", "Targe", "CrestShield", "Buckler" })
        {
            Assert.Equal(Poe2Equipment.Kind.Offhand, Poe2Equipment.KindOf(Shield with { ClassName = name }));
            Assert.Contains(name, Poe2Shops.RenlyArmour);
        }
        foreach (string shield in new[] { "TowerShield", "CrestShield", "Targe" })   // 1.0.1's classes
            Assert.True(Poe2Equipment.Fits(Shield with { ClassName = shield }, Poe2Equipment.Offhand1Row));
        Assert.True(Poe2Equipment.Fits(Ring, Poe2Equipment.Ring1Row));
        Assert.True(Poe2Equipment.Fits(Ring, Poe2Equipment.Ring2Row));
        Assert.Equal(Poe2Equipment.Kind.Quiver, Poe2Equipment.KindOf(Quiver));
        Assert.Equal(Poe2Equipment.Kind.None, Poe2Equipment.KindOf(new Poe2Items.ItemType("Metadata/Items/Currency/CurrencyIdentification",
            2, "Scroll of Wisdom", 1, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40)));
        // A two-handed weapon takes both hands, but a bow takes a quiver.
        Assert.False(Poe2Equipment.Together(Bow, Shield));
        Assert.True(Poe2Equipment.Together(Bow, Quiver));
        Assert.False(Poe2Equipment.Together(WoodenClub, Quiver));
        Assert.True(Poe2Equipment.Together(WoodenClub, Shield));
    }

    [Fact]
    public void The_worn_update_is_the_inventories_creation_bytes_with_the_skills_to_check_again()
    {
        var update = InstanceEquipmentPoe2.Worn(0x1000, [Poe2Equipment.Visible(Cuirass, Poe2Equipment.BodyArmourRow), VisibleItem.Empty(8)],
            [0x102, 0x104]);

        // 0x2f9, header, compact length, component 8; two records (visual slot 6: type Body Armour + 1, the look, no
        // stance; slot 8 empty: the type byte alone — padded, the client read the padding as more records, traced live),
        // then two u32 skill ids, little-endian.
        string body = "08" + "02" + "06" + "19" + "6EB1" + "00000000" + "00" + "0000" + "00000000" + "00" + "FF" + "6EB1" + "000000"
            + "08" + "00" + "02" + "02010000" + "04010000";
        Assert.Equal("02F9" + "00001000" + "00000000" + "00" + "0000" + (body.Length / 2).ToString("X2") + body, Convert.ToHexString(update));
    }

    // The character screen showed nothing worn (live 2026-11-29): the preview is the saved equipment's looks.
    [Fact]
    public void The_character_screen_preview_is_the_saved_equipment()
    {
        var types = new Dictionary<uint, Poe2Items.ItemType> { [Cuirass.Hash] = Cuirass };

        var preview = Poe2Equipment.Preview([new SavedItem(BodyArmour, 0, 0, Cuirass.Hash, 1), new SavedItem(Main, 0, 0, Cuirass.Hash, 1)], types);

        Assert.Equal(Poe2Equipment.Visible(Cuirass, Poe2Equipment.BodyArmourRow), Assert.Single(preview));
    }

    [Fact]
    public void A_body_armour_moved_onto_its_slot_is_worn_and_saved()
    {
        var saved = new List<IReadOnlyList<SavedItem>>();
        var session = InWorld([Saved(Main, Cuirass), Saved(Weapon1, WoodenClub)], saved);
        session.Handle(PickUp(Main, IdOf(session, Cuirass)), 0);

        var reply = session.Handle(Place(BodyArmour, 1, 2), 0).ToList();

        Assert.Null(session.Held);
        var worn = Assert.Single(session.Worn[Poe2Equipment.BodyArmourRow]);
        Assert.Equal((0, 0, Cuirass.Hash), (worn.X, worn.Y, worn.Item.TypeHash));
        // Armour leaves the hands and skills alone (live 2026-11-29: the skill removal stopped the client): the look and
        // the stats only.
        // ... then each pool again (0x1cf life, mana: the maximums take the new stats). The stats go to the base list and
        // the two weapon-set lists (three 0x1d3, the base first).
        Assert.Equal(["00DE", "00DE", "02F9", "01D3", "01D3", "01D3", "01CF", "01CF"], Ids(reply));
        var model = Convert.ToHexString(reply[2]);
        Assert.Contains("06" + "19" + "6EB1", model);   // slot 6, Body Armour + 1, the cuirass's look
        Assert.Equal(45, StatsOf(reply[3])[Poe2CharacterStats.Armour]);
        Assert.Equal(45, session.Sheet.Extra!.Single(s => s.Key == Poe2CharacterStats.Armour).Value);
        Assert.Contains(new SavedItem(BodyArmour, 0, 0, Cuirass.Hash, 1), saved[^1]);
    }

    [Fact]
    public void An_item_is_refused_by_a_slot_it_does_not_belong_in()
    {
        var session = InWorld([Saved(Main, Cuirass), Saved(Main, Shield, 4)]);
        session.Handle(PickUp(Main, IdOf(session, Cuirass)), 0);

        Assert.Empty(session.Handle(Place(Weapon1), 0));
        Assert.Empty(session.Handle(Place(Helm), 0));
        Assert.Equal(Cuirass.Hash, session.Held!.Item.TypeHash);
        Assert.Empty(session.Worn[Poe2Equipment.BodyArmourRow]);
    }

    [Fact]
    public void A_two_handed_weapon_is_refused_while_a_shield_is_held_but_a_bow_takes_a_quiver()
    {
        var session = InWorld([Saved(Offhand1, Shield), Saved(Main, Bow), Saved(Main, Quiver, 4)]);
        session.Handle(PickUp(Main, IdOf(session, Bow)), 0);

        Assert.Empty(session.Handle(Place(Weapon1), 0));

        // With the shield off, the bow goes in the main hand and the quiver joins it (a save with equipment gets no club).
        session.Handle(Place(Main, 8, 0), 0);
        session.Handle(PickUp(Offhand1, session.Worn[Poe2Equipment.Offhand1Row].Single().Id), 0);
        session.Handle(Place(Main, 10, 0), 0);
        session.Handle(PickUp(Main, IdOf(session, Bow)), 0);
        Assert.NotEmpty(session.Handle(Place(Weapon1), 0));
        Assert.Null(session.Held);
        session.Handle(PickUp(Main, IdOf(session, Quiver)), 0);
        Assert.NotEmpty(session.Handle(Place(Offhand1), 0));
        Assert.Equal(Quiver.Hash, session.Worn[Poe2Equipment.Offhand1Row].Single().Item.TypeHash);
    }

    [Fact]
    public void A_new_weapon_swapped_in_gives_its_values_to_the_attacks()
    {
        var session = InWorld([Saved(Main, Hammer), Saved(Weapon1, WoodenClub)]);
        session.Handle(PickUp(Main, IdOf(session, Hammer)), 0);

        var reply = session.Handle(Place(Weapon1), 0).ToList();

        Assert.Equal(WoodenClub.Hash, session.Held!.Item.TypeHash);   // the club, swapped out onto the cursor
        Assert.Equal(Hammer.Hash, session.Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
        // The two attacks' records changed: one update adding them again (an added id that exists replaces that skill).
        var skills = Poe2StartingSkills.For(Warrior, Hammer, gems: Blocking);
        Assert.Contains(reply, m => m.SequenceEqual(InstanceGemsPoe2.ActorSkills(session.PlayerId, [session.WithAccuracy(skills[0]), session.WithAccuracy(skills[2])], [])));
        Assert.Equal(new AttackPoe2(11, 18, 690, 13), AttackPoe2.Of(session.PlayerSkills.Single(s => s.Id == Poe2StartingSkills.WeaponAttackId)));
        Assert.Equal(18, StatsOf(reply.Last(m => Convert.ToHexString(m, 0, 2) == "01D3"))[Poe2StartingSkills.MainHandMaximumPhysicalDamage]);
        // The skill bar keeps the changed skills where they were bound (0x66 merge).
        Assert.Contains(reply, m => Convert.ToHexString(m, 0, 2) == "0066");
    }

    [Fact]
    public void Taking_the_weapon_off_leaves_the_bare_hand_and_its_punch()
    {
        var session = InWorld(skillSlots: [0 << 24 | (int)Poe2StartingSkills.WeaponAttackId, 1 << 24 | (int)Poe2StartingSkills.PunchId]);

        var reply = session.Handle(PickUp(Weapon1, session.Worn[Poe2Equipment.Weapon1Row].Single().Id), 0).ToList();

        Assert.Equal(WoodenClub.Hash, session.Held!.Item.TypeHash);
        Assert.Equal(InstanceSkillsPoe2.WeaponRecords(session.PlayerId, InstanceSkillsPoe2.UnarmedType), reply[2]);
        // One update: Punch's new record (it replaces the old) and the club's own attack removed.
        var punch = session.WithAccuracy(Poe2StartingSkills.For(Warrior)[0]);
        Assert.Contains(reply, m => m.SequenceEqual(InstanceGemsPoe2.ActorSkills(session.PlayerId, [punch], [Poe2StartingSkills.WeaponAttackId])));
        // No empty record for a hand (one hid both hands live): the Inventories update (component 7) lists no record.
        Assert.StartsWith("08" + "00", Convert.ToHexString(reply.Single(IsWorn)).Substring(28));
        var stats = StatsOf(reply.Last(m => Convert.ToHexString(m, 0, 2) == "01D3"));
        Assert.Equal(0, stats[Poe2StartingSkills.MainHandWeaponType]);
        Assert.Equal(Poe2StartingSkills.UnarmedMaximumDamage(Warrior), stats[Poe2StartingSkills.MainHandMaximumPhysicalDamage]);
    }

    [Fact]
    public void Saved_equipment_is_worn_again_and_the_starting_weapon_is_not_given_back()
    {
        var session = InWorld([Saved(BodyArmour, Cuirass), Saved(Weapon1, Hammer), Saved(Helm, Circlet), Saved(Main, WoodenClub)]);

        Assert.Equal(Hammer.Hash, session.Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
        Assert.Equal(Cuirass.Hash, session.Worn[Poe2Equipment.BodyArmourRow].Single().Item.TypeHash);
        Assert.Single(session.MainInventory);   // the club stays where it was saved, and no other is given
        // The player is made for what is worn: the hammer's attack, the armour and the circlet's energy shield.
        Assert.Equal(new AttackPoe2(11, 18, 690, 13), AttackPoe2.Of(session.PlayerSkills.First(s => s.Id == Poe2StartingSkills.PunchId)));
        Assert.Equal(20, session.PlayerEnergyShield);
        var blob = Convert.ToHexString(session.EnterWorld()[1]);
        Assert.Contains("06" + "19" + "6EB1", blob);   // the cuirass on the model
        Assert.Contains("00" + "0D" + "701E", blob);   // the hammer in the main hand
        Assert.Equal(4, Ids(session.EnterWorld()).Count(id => id == "00DE"));   // three worn, one in the inventory
    }

    [Fact]
    public void A_character_with_nothing_saved_gets_the_starting_weapon_but_not_one_that_took_it_off()
    {
        Assert.Equal(WoodenClub.Hash, InWorld().Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
        var unequipped = InWorld([Saved(Main, WoodenClub, 3, 1)]);
        Assert.Empty(unequipped.Worn[Poe2Equipment.Weapon1Row]);
        Assert.Single(unequipped.MainInventory);
    }

    // The client's table of pairs (0x143bd8760): the main hand's class, then the off hand's.
    [Theory]
    [InlineData("Dagger", "Dagger", true)]
    [InlineData("One Hand Sword", "One Hand Sword", true)]
    [InlineData("One Hand Mace", "One Hand Mace", true)]
    [InlineData("Claw", "Claw", true)]
    [InlineData("Dagger", "One Hand Sword", false)]
    [InlineData("One Hand Mace", "One Hand Axe", false)]
    [InlineData("Spear", "Spear", false)]
    [InlineData("Wand", "Wand", false)]
    [InlineData("Wand", "Sceptre", true)]
    [InlineData("Spear", "Buckler", true)]
    [InlineData("Sceptre", "Focus", true)]
    [InlineData("Sceptre", "Sceptre", false)]
    [InlineData("Claw", "Buckler", false)]
    [InlineData("Wand", "Quiver", false)]
    [InlineData("Bow", "Quiver", true)]
    [InlineData("Bow", "Wand", false)]
    [InlineData("Bow", "Wand", true, "keystone_arcane_archery")]
    [InlineData("Staff", "Focus", false)]
    [InlineData("Staff", "Focus", true, "can_equip_staff_with_focus")]
    [InlineData("Two Hand Mace", "TowerShield", false)]
    [InlineData("Two Hand Mace", "TowerShield", true, "keystone_giants_blood")]
    [InlineData("Two Hand Sword", "One Hand Sword", true, "keystone_giants_blood")]
    [InlineData("Warstaff", "TowerShield", false, "keystone_giants_blood")]
    [InlineData("Two Hand Mace", "TowerShield", true, "can_wield_2h_axe_sword_mace_in_one_hand")]
    [InlineData("Two Hand Sword", "One Hand Sword", true, "can_wield_2h_axe_sword_mace_in_one_hand")]
    [InlineData("Two Hand Axe", "TowerShield", true, "can_wield_2h_axe_sword_mace_in_one_hand")]
    [InlineData("Warstaff", "TowerShield", false, "can_wield_2h_axe_sword_mace_in_one_hand")]
    [InlineData("Talisman", "Sceptre", true, "keystone_lord_of_the_wilds")]
    [InlineData("Talisman", "Sceptre", false, "keystone_lord_of_the_wilds", true)]
    public void Two_hands_hold_the_pairs_of_the_clients_table(string main, string off, bool together, string? stat = null, bool uniqueOff = false) =>
        Assert.Equal(together, Poe2Equipment.Together(WoodenClub with { ClassName = main }, WoodenClub with { ClassName = off },
            stat is null ? null : new Dictionary<string, int> { [stat] = 1 }, uniqueOff));

    [Fact]
    public void A_second_mace_goes_in_the_off_hand_and_a_dagger_does_not()
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(Main, Hammer), Saved(Main, GlassShank, 4)]);
        session.Handle(PickUp(Main, IdOf(session, GlassShank)), 0);
        Assert.Empty(session.Handle(Place(Offhand1), 0));
        session.Handle(Place(Main, 4), 0);
        session.Handle(PickUp(Main, IdOf(session, Hammer)), 0);
        Assert.NotEmpty(session.Handle(Place(Offhand1), 0));

        Assert.Equal(WoodenClub.Hash, session.Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
        Assert.Equal(Hammer.Hash, session.Worn[Poe2Equipment.Offhand1Row].Single().Item.TypeHash);
    }

    // Characters.datc64 StartWeapons of row 4 names the Glass Shank twice.
    [Fact]
    public void A_new_shadow_holds_a_dagger_in_each_hand()
    {
        InstanceSessionPoe2 Shadow(params SavedItem[]? items) => new(new PlayerObjectPoe2(200, 200, 50, ClassRow: 4), itemTypes: Types, weapon: GlassShank, items: items);
        var fresh = Shadow(null);   // never saved
        Assert.Equal(GlassShank.Hash, fresh.Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
        Assert.Equal(GlassShank.Hash, fresh.Worn[Poe2Equipment.Offhand1Row].Single().Item.TypeHash);
        Assert.Empty(Shadow(Saved(Weapon1, GlassShank)).Worn[Poe2Equipment.Offhand1Row]);   // a character with a save gets nothing
    }

    [Fact]
    public void An_item_beyond_the_characters_attributes_or_level_is_not_put_on_but_stays_worn()
    {
        Assert.Equal(15, Warrior.Strength);
        var session = InWorld([Saved(Main, HeavyClub), Saved(Main, Hammer, 4) with { RequiredLevel = 2 }]);
        foreach (var type in new[] { HeavyClub, Hammer })
        {
            session.Handle(PickUp(Main, IdOf(session, type)), 0);
            Assert.Empty(session.Handle(Place(Weapon1), 0));
            Assert.NotEmpty(session.Handle(Place(Main, 8), 0));   // still held, not lost
            session.Handle(PickUp(Main, IdOf(session, type)), 0);
            session.Handle(Place(Main, type == HeavyClub ? 0u : 4u), 0);
        }
        Assert.DoesNotContain(session.Worn[Poe2Equipment.Weapon1Row], e => e.Item.TypeHash != WoodenClub.Hash);

        Assert.Equal(HeavyClub.Hash, InWorld([Saved(Weapon1, HeavyClub)]).Worn[Poe2Equipment.Weapon1Row].Single().Item.TypeHash);
    }

    [Fact]
    public void A_tower_shield_gives_Raise_Shield_while_it_is_held()
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(Main, TowerShield)]);
        Assert.DoesNotContain(session.PlayerSkills, s => s.Id == Poe2StartingSkills.BlockingSkillId);
        session.Handle(PickUp(Main, IdOf(session, TowerShield)), 0);
        var worn = session.Handle(Place(Offhand1), 0);

        var skill = session.PlayerSkills.Single(s => s.Id == Poe2StartingSkills.BlockingSkillId);
        Assert.Equal(12552u, skill.EffectsPerLevelRow);
        Assert.Contains(worn, m => Convert.ToHexString(m).Contains(Poe2StartingSkills.BlockingSkillId.ToString("X8")));

        // Held it starts once and ends with the button, not before its shortest time.
        var raised = session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.BlockingSkillId.ToString("X8") + "0400FF00" + "00000005" + "00000000"), 1);
        Assert.Equal(InstanceSkillsPoe2.ActionStarted(session.PlayerId, 200, 200, 205, 200, Poe2StartingSkills.BlockingSkillId, 0x0400, sequence: 0x8001), raised[0]);
        // On client 1.0.1 the shield's way goes with it (InstanceSessionPoe2.RaiseShield.cs).
        Assert.Equal(Protocol.Poe2Build.Is101 ? ["01C8", "01DF"] : ["01C8"], Ids(raised));
        Assert.DoesNotContain("01C8", Ids(session.Tick(1.6)));
        Assert.Contains(session.Handle([0x01, 0xac, 0x00], 2), m => m.SequenceEqual(InstanceSkillsPoe2.FinishChannel(session.PlayerId, 0x8001)));

        var off = session.Handle(PickUp(Offhand1, session.Worn[Poe2Equipment.Offhand1Row].Single().Id), 3);
        Assert.NotEmpty(off);
        Assert.DoesNotContain(session.PlayerSkills, s => s.Id == Poe2StartingSkills.BlockingSkillId);
    }

    // Let go before its shortest time (0.25 s), the client is told at that time to lower it, a freeze or not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shield_let_go_at_once_is_lowered_once_also_when_the_player_is_frozen_meanwhile(bool frozen)
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(Main, TowerShield)]);
        session.Handle(PickUp(Main, IdOf(session, TowerShield)), 0);
        session.Handle(Place(Offhand1), 0);
        session.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.BlockingSkillId.ToString("X8") + "0400FF00" + "00000005" + "00000000"), 1);
        var sent = session.Handle([0x01, 0xac, 0x00], 1.05).ToList();
        if (frozen) WornStats.Call(session, "FreezePlayer", 1.1);
        sent.AddRange(session.Tick(1.2));
        byte[] lowered = InstanceSkillsPoe2.FinishChannel(session.PlayerId, 0x8001);
        Assert.DoesNotContain(sent, m => m.SequenceEqual(lowered));
        for (double t = 1.25; t < 4; t += 0.05) sent.AddRange(session.Tick(t));
        Assert.Single(sent, m => m.SequenceEqual(lowered));
    }

    // The final movement speed goes to the client at each change, and the server's walk estimate goes with it.
    [Fact]
    public void Armour_and_boots_change_the_walk_speed_while_the_session_runs()
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(Main, Plate), Saved(Main, SwiftBoots, 4) with { Implicits = [new(31, [30])] }]);
        const uint Boots = 10;
        int Wear(uint from, uint item, uint to, uint x = 0)
        {
            session.Handle(PickUp(from, item), 0);
            return StatsOf(session.Handle(Place(to, x), 0).Last(m => Convert.ToHexString(m, 0, 2) == "01D3" && m[13] == 0))
                .GetValueOrDefault(Poe2CharacterStats.MovementVelocityPermyriad);
        }
        Assert.Equal(DirectionWalk.DefaultSpeed, session.Walk.Speed, 6);

        Assert.Equal(-500, Wear(Main, IdOf(session, Plate), BodyArmour));
        Assert.Equal(DirectionWalk.DefaultSpeed * 0.95, session.Walk.Speed, 6);
        Assert.Equal(2400, Wear(Main, IdOf(session, SwiftBoots), Boots));
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.24, session.Walk.Speed, 6);

        // Taken off, the old speed is not left with the client: the stat goes out as 0.
        session.Handle(PickUp(Boots, session.Worn[Poe2Equipment.BootsRow].Single().Id), 0);
        session.Handle(Place(Main, 4), 0);
        var off = session.Handle(PickUp(BodyArmour, session.Worn[Poe2Equipment.BodyArmourRow].Single().Id), 0);
        Assert.Equal(0, StatsOf(off.Last(m => Convert.ToHexString(m, 0, 2) == "01D3" && m[13] == 0))[Poe2CharacterStats.MovementVelocityPermyriad]);
        Assert.Equal(DirectionWalk.DefaultSpeed, session.Walk.Speed, 6);
    }

    [Fact]
    public void Worn_speed_counts_from_the_entry_and_an_implicit_lifts_the_armours_slowdown()
    {
        var slow = InWorld([Saved(Weapon1, WoodenClub), Saved(BodyArmour, Plate)]);
        Assert.Equal(-500, slow.Sheet.MovementPermyriad);
        Assert.Equal(DirectionWalk.DefaultSpeed * 0.95, slow.Walk.Speed, 6);

        var free = InWorld([Saved(Weapon1, WoodenClub), Saved(BodyArmour, LightPlate) with { Implicits = [new(59829, [1])] }]);
        Assert.Equal(0, free.Sheet.MovementPermyriad);
        Assert.Equal(DirectionWalk.DefaultSpeed, free.Walk.Speed, 6);
    }

    // The Gateway's development speed is in the player it builds; an equipment change keeps it.
    [Fact]
    public void The_development_walk_speed_stays_through_an_equipment_change()
    {
        var sheet = Poe2CharacterStats.For(Warrior, 1, [("base_movement_velocity_+%", 0xad, 50)]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, ClassRow: Warrior.Index,
            Stats: sheet.Stats), itemTypes: Types, weapon: WoodenClub, items: [Saved(Main, Plate)],
            walkSpeed: DirectionWalk.DefaultSpeed * 1.5, extraMovementPercent: 50);
        session.Handle(AreaGenerated, 0);
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.5, session.Walk.Speed, 6);
        session.Handle(PickUp(Main, IdOf(session, Plate)), 0);
        session.Handle(Place(BodyArmour), 0);
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.43, session.Walk.Speed, 6);   // 1.5 × 0.95, to a whole percent
    }

    // The sprint's 50 % is one of the increases the armour multiplies: +43 %, not 45 %, in the stats and in the estimate.
    [Fact]
    public void Worn_armour_slows_the_sprint_too()
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(BodyArmour, Plate)]);
        session.Handle(Convert.FromHexString("00630080B400000000"), 0);                       // walk east
        session.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 0);   // the dodge roll, held
        // The slower walk makes the roll longer: 1 s / sqrt(0.95), so its sprint starts at 0.513 s.
        Assert.False(session.Tick(0.51).Any() && session.Sprinting);
        var started = session.Tick(0.52).Last(m => Convert.ToHexString(m, 0, 2) == "01D3" && m[13] == 0);

        Assert.True(session.Sprinting);
        Assert.Equal(4300, StatsOf(started)[Poe2CharacterStats.MovementVelocityPermyriad]);
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.43, session.Walk.Speed, 6);

        session.Handle(Convert.FromHexString("01AD000000010300"), 1);
        Assert.Equal(DirectionWalk.DefaultSpeed * 0.95, session.Walk.Speed, 6);
    }

    [Fact]
    public void An_energy_shield_piece_raises_the_maximum_and_the_pool()
    {
        var session = InWorld([Saved(Main, Circlet)]);
        session.Handle(PickUp(Main, IdOf(session, Circlet)), 0);

        var reply = session.Handle(Place(Helm), 0).ToList();

        Assert.Equal(20, session.Sheet.MaximumEnergyShield);
        Assert.Equal(20, session.PlayerEnergyShield);
        Assert.Equal(20, StatsOf(reply.Single(m => Convert.ToHexString(m, 0, 2) == "01D3" && m[13] == 0))[Poe2CharacterStats.MaximumEnergyShield]);
        Assert.Equal(InstanceCombatPoe2.LifeUpdate(session.PlayerId, 20, InstanceCombatPoe2.EnergyShieldPool), reply[^1]);
    }

    // C→S 0x35, the gamepad's equip (live 2026-12-24 on 1.0.1: wire 0x3a).
    static byte[] QuickEquip(uint inventory, uint item, uint target) =>
        Convert.FromHexString("00350000" + inventory.ToString("X8") + item.ToString("X8") + target.ToString("X8"));

    // The archived 0.5.5 writer includes an additional word. Neither form may move an
    // item on that profile while the meaning of its longer request is unknown.
    static bool QuickEquipSupported(InstanceSessionPoe2 session, byte[] request)
    {
        if (Poe2Build.Is100) return true;
        var before = session.SavedItems;
        Assert.Equal(20, InstanceItemsPoe2.QuickEquipLength);
        Assert.Empty(session.Handle(request, 1));
        Assert.Empty(session.Handle([.. request, 0, 0, 0, 0], 1));
        Assert.Equal(before, session.SavedItems);
        return false;
    }

    [Fact]
    public void A_gamepad_wears_an_item_and_takes_it_off_without_the_cursor()
    {
        var session = InWorld([Saved(Main, Cuirass, 3, 1)]);

        var equip = QuickEquip(Main, IdOf(session, Cuirass), BodyArmour);
        if (!QuickEquipSupported(session, equip)) return;
        var reply = session.Handle(equip, 1);
        Assert.Equal(["00DE", "00DE"], Ids(reply).Take(2));
        Assert.Contains(reply, IsWorn);
        Assert.Empty(session.MainInventory);
        var worn = Assert.Single(session.Worn[Poe2Equipment.BodyArmourRow]);

        session.Handle(QuickEquip(BodyArmour, worn.Id, Main), 2);
        Assert.Empty(session.Worn[Poe2Equipment.BodyArmourRow]);
        Assert.Equal(Cuirass.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        Assert.Null(session.Held);
    }

    [Fact]
    public void A_gamepad_equip_swaps_with_the_worn_item_or_changes_nothing()
    {
        var session = InWorld([Saved(Weapon1, WoodenClub), Saved(Main, Hammer, 5, 0), Saved(Main, Circlet, 0, 0)]);
        uint hammer = IdOf(session, Hammer), circlet = IdOf(session, Circlet);

        var equip = QuickEquip(Main, hammer, Weapon1);
        if (!QuickEquipSupported(session, equip)) return;
        session.Handle(equip, 1);
        Assert.Equal(Hammer.Hash, Assert.Single(session.Worn[Poe2Equipment.Weapon1Row]).Item.TypeHash);
        var club = session.MainInventory.Single(e => e.Item.TypeHash == WoodenClub.Hash);
        Assert.Equal((5, 0), (club.X, club.Y));

        // The wrong place, an unknown item and an unknown inventory.
        Assert.Empty(session.Handle(QuickEquip(Main, circlet, BodyArmour), 2));
        Assert.Empty(session.Handle(QuickEquip(Main, 999, Helm), 2));
        Assert.Empty(session.Handle(QuickEquip(Main, circlet, 0x7777), 2));
        Assert.Equal(2, session.MainInventory.Count);
    }

    [Theory]
    [InlineData(Weapon1, Offhand1)]
    [InlineData(15u, 16u)] // the inactive weapon set
    public void Gamepad_swaps_cannot_pair_a_quiver_with_a_mace(uint weapon, uint offhand)
    {
        var writes = new List<IReadOnlyList<SavedItem>>();
        var session = InWorld([Saved(weapon, WoodenClub), Saved(Main, Quiver), Saved(Main, Bow, 2)], writes);
        var before = session.SavedItems;
        Assert.Empty(session.Handle(QuickEquip(Main, IdOf(session, Quiver), offhand), 1));
        Assert.Equal(before, session.SavedItems);
        Assert.Empty(writes);

        var equip = QuickEquip(Main, IdOf(session, Bow), weapon);
        if (!QuickEquipSupported(session, equip)) return;
        Assert.NotEmpty(session.Handle(equip, 2));
        Assert.NotEmpty(session.Handle(QuickEquip(Main, IdOf(session, Quiver), offhand), 3));
        Assert.Equal(2, writes.Count);
        Assert.Empty(session.Handle(QuickEquip(Main, IdOf(session, WoodenClub), weapon), 4));
        Assert.Equal(2, writes.Count);
        Assert.Equal(writes[^1], session.SavedItems);
        Assert.Equal(Bow.Hash, Assert.Single(session.SavedItems, i => i.InventoryId == weapon).TypeHash);
        Assert.Equal(Quiver.Hash, Assert.Single(session.SavedItems, i => i.InventoryId == offhand).TypeHash);
        Assert.Equal(WoodenClub.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
    }

    [Fact]
    public void A_gamepad_equip_is_refused_when_the_worn_item_has_no_room()
    {
        // Rings on every cell but two: one can be worn, but the bow (2 × 4) cannot come back.
        var rings = from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 12) where y > 0 || x > 1 select Saved(Main, Ring, (byte)x, (byte)y);
        var session = InWorld([.. rings, Saved(Weapon1, Bow)]);
        int count = session.MainInventory.Count;
        uint ring = session.MainInventory[0].Id;

        var equip = QuickEquip(Main, ring, 7);
        if (!QuickEquipSupported(session, equip)) return;
        Assert.NotEmpty(session.Handle(equip, 1));    // the ring's place is free
        var bow = Assert.Single(session.Worn[Poe2Equipment.Weapon1Row]);
        Assert.Empty(session.Handle(QuickEquip(Weapon1, bow.Id, Main), 2));   // no 2 × 4 cells
        Assert.Equal(bow, Assert.Single(session.Worn[Poe2Equipment.Weapon1Row]));
        Assert.Equal(count - 1, session.MainInventory.Count);
    }

    [Fact]
    public void Armour_swapped_with_a_crowded_bag_leaves_both_accounted_for()
    {
        var wide = Cuirass with { Id = Cuirass.Id + "W", Hash = 0x0a0b0c20, Armour = new(80, 0, 0) };
        var small = Cuirass with { Height = 2 };                              // two cells by two in the bag
        IEnumerable<SavedItem> Rings() => from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 12) where !(x < 2 && y < 2) select Saved(Main, Ring, (byte)x, (byte)y);
        InstanceSessionPoe2 Enter(IEnumerable<SavedItem> items)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: Warrior.Index), itemTypes: Types.Values.Where(t => t.Id != small.Id).Append(small).Append(wide).ToDictionary(t => t.Id),
                items: items, gemTable: Blocking);
            session.Handle(AreaGenerated, 0);
            return session;
        }
        string Stats(InstanceSessionPoe2 s) => string.Join(' ', s.Sheet.Stats.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        int Count(InstanceSessionPoe2 s, Poe2Items.ItemType type) => s.SavedItems.Count(i => i.TypeHash == type.Hash);
        // The worn piece is a row higher than the hole the new one leaves.
        var session = Enter([.. Rings(), Saved(Main, Cuirass), new SavedItem(BodyArmour, 0, 0, wide.Hash, 1)]);
        string old = Stats(session);
        session.Handle(PickUp(Main, IdOf(session, Cuirass)), 0);
        session.Handle(Place(BodyArmour), 0);
        Assert.Equal((1, 1, 56), (Count(session, Cuirass), Count(session, wide), Count(session, Ring)));
        Assert.Equal(wide.Hash, session.Held!.Item.TypeHash);
        Assert.NotEqual(old, Stats(session));
        session.Handle(Place(Main), 0);
        Assert.Equal(wide.Hash, session.Held!.Item.TypeHash);                 // no place for it
        var again = Enter(session.SavedItems);
        Assert.Equal((1, 1, 56), (Count(again, Cuirass), Count(again, wide), Count(again, Ring)));
        Assert.Equal(Stats(session), Stats(again));
        Assert.Equal(session.SavedItems.Where(i => i.TypeHash == Ring.Hash), again.SavedItems.Where(i => i.TypeHash == Ring.Hash));
    }

    [Fact]
    public void A_swap_to_a_weaker_piece_cuts_the_energy_shield_and_keeps_what_was_missing()
    {
        // 20 at no quality, 24 at twenty. What the hits took stays missing under the new maximum.
        foreach (var (loss, after) in new[] { (2, 18), (14, 6) })
        {
            var session = InWorld([Saved(Helm, Circlet) with { Craft = new SavedCraft(Quality: 20) }, Saved(Main, Circlet, 4)]);
            uint strong = session.Worn[Poe2Equipment.HelmRow].Single().Id, weak = IdOf(session, Circlet);
            Assert.Equal((24, 24), (session.PlayerEnergyShield, session.Sheet.MaximumEnergyShield));
            WornStats.Call(session, "DamagePlayer", new Poe2Monsters.Attack(loss, loss, 2000, 7, 21391, 26777), 0.1, -1, false);
            Assert.Equal(24 - loss, session.PlayerEnergyShield);
            session.Handle(PickUp(Helm, strong), 0.2);
            Assert.Equal((0, 0), (session.PlayerEnergyShield, session.Sheet.MaximumEnergyShield));
            session.Handle(Place(Main, 8), 0.25);
            session.Handle(PickUp(Main, weak), 0.3);
            session.Handle(Place(Helm), 0.35);
            Assert.Equal((after, 20), (session.PlayerEnergyShield, session.Sheet.MaximumEnergyShield));
        }
    }

    [Fact]
    public void Cursor_and_gamepad_refuse_a_quiver_beside_a_mace_in_the_inactive_set_alike()
    {
        const uint weapon = 15, offhand = 16;
        string State(InstanceSessionPoe2 s) => string.Join('|', s.SavedItems.Select(i => $"{i.InventoryId} {i.X} {i.Y} {i.TypeHash}").Order()) + " # " + string.Join(',', s.Sheet.Stats.Order());
        foreach (bool bow in new[] { false, true })
        {
            var results = new List<string>();
            foreach (bool pad in new[] { false, true })
            {
                var writes = new List<IReadOnlyList<SavedItem>>();
                var session = InWorld([Saved(weapon, bow ? Bow : WoodenClub), Saved(Main, Quiver)], writes);
                uint quiver = IdOf(session, Quiver);
                string before = State(session);
                if (pad) session.Handle(QuickEquip(Main, quiver, offhand), 1);
                else
                {
                    session.Handle(PickUp(Main, quiver), 1);
                    session.Handle(Place(offhand), 1.1);
                    if (!bow) session.Handle(Place(Main), 1.2);                  // still on the cursor: back where it was
                }
                Assert.Equal(bow, session.SavedItems.Any(i => i.InventoryId == offhand && i.TypeHash == Quiver.Hash));
                if (!bow) Assert.Equal(before, State(session));
                session.Handle([0, 0xfe, 0, 1], 2);
                results.Add(State(session));
            }
            Assert.Equal(results[0], results[1]);
        }
    }
}
