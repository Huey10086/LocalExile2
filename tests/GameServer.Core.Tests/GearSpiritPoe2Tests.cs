using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Spirit from worn gear (Poe2Spirit.Of, the client's 0x1427f4340): in the pool the server uses and in the stat
/// <c>spirit</c> the client shows. Live 2026-12-25 Alpha's Howl's +60 left the character sheet at 0.</summary>
[Collection(SharedState.Name)]
public class GearSpiritPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1;

    static Poe2Items.ItemType Type(string id, uint hash, int itemClass, string className, Poe2Items.ArmourValues? armour = null) =>
        new("Metadata/Items/" + id, (int)hash, id, hash, 1, 1, 1, 100, ["Base", "LocalStats", "Mods", "Sockets"], ItemClass: itemClass,
            ClassName: className, Armour: armour, Tags: ["default"]);

    // Item classes and base values as item-types.json's.
    static readonly Poe2Items.ItemType PlumedCap = Type("Armours/Helmets/FourHelmetDex11", 0x101, 25, "Helmet", new(0, 200, 0)) with { Name = "Plumed Cap" };
    static readonly Poe2Items.ItemType Vest = Type("Armours/BodyArmours/FourBodyDexInt1", 0x102, 24, "Body Armour", new(0, 0, 40));
    static readonly Poe2Items.ItemType Amulet = Type("Amulets/FourAmulet9", 0x103, 5, "Amulet");
    static readonly Poe2Items.ItemType Sceptre = Type("Weapons/OneHandWeapons/Sceptres/FourSceptre1", 0x104, 32, "Sceptre") with { Stance = 13, Wieldable = 13, Spirit = 100 };
    static readonly Poe2Items.ItemType Majesty = Type("SoulCores/CarvedMajesty", 0x105, 99, "SoulCore") with
        { Socketable = new(60, "Idol", true, [new("Body Armour", [24], [new("base_spirit_per_socketed_idol", 3)])]) };
    static readonly Poe2Items.ItemType Ancients = Type("SoulCores/RuneOfTheAncients22", 0x106, 99, "SoulCore") with
        { Socketable = new(15, "Rune", true, [new("Body Armour", [24], [new("base_spirit", 50), new("spirit_+_per_2_levels", -1)])]) };
    static readonly Poe2Items.ItemType Devotion = Type("SoulCores/SoulCoreSpecial29", 0x107, 99, "SoulCore") with
        { Socketable = new(50, "SoulCore", true, [new("Helmet", [25], [new("spirit_+%_per_equipped_corrupted_item", 4)])]) };
    static readonly Dictionary<string, Poe2Items.ItemType> Types =
        new[] { PlumedCap, Vest, Amulet, Sceptre, Majesty, Ancients, Devotion }.ToDictionary(t => t.Id);

    // IncreasedSpirit8 and 5 (body armour, amulet), LocalIncreasedSpiritPercent3 (sceptre), the unique amulet's increase.
    static readonly Poe2ModTable Mods = new([
        Mod("IncreasedSpirit8", 801, "base_spirit_from_equipment", 57, 61), Mod("IncreasedSpirit5", 802, "base_spirit_from_equipment", 47, 50),
        Mod("LocalIncreasedSpiritPercent3", 803, "local_spirit_+%", 33, 38), Mod("UniqueIncreasedMaximumSpiritPercent1", 36539, "spirit_+%", 10, 15),
        Mod("UniqueNoLocalSpirit1", 52090, "local_cannot_give_spirit", 1, 1), Mod("UniqueRemoveSpirit1", 4355, "spirit_does_not_exist", 1, 1),
    ]);

    static Poe2ModTable.Mod Mod(string id, ushort hash, string stat, int min, int max) =>
        new(id, hash, id, Poe2ModTable.Prefix, 1, 0, [id], [new Poe2ModTable.ModStat(stat, min, max)], [("default", 1)]);

    static readonly Poe2Uniques.Unique AlphasHowl = new("Alpha's Howl", 4285013950, PlumedCap.Id, 48460, "Helmet", 1, null, "armour", null, false,
        [new("UniqueIncreasedSpirit4", 43821, [new("base_spirit_from_equipment", 60, 60)])]);

    static SavedItem Rare(uint inventory, Poe2Items.ItemType type, params (ushort Hash, int Value)[] mods) =>
        new(inventory, 0, 0, type.Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1, Mods: [.. mods.Select(m => new SavedMod(m.Hash, [m.Value]))]);

    static uint Inventory(byte row) => row + 1u;

    static InstanceSessionPoe2 Wearing(params SavedItem[] items) => Wearing(null, items);

    static InstanceSessionPoe2 Wearing(Poe2Gems? gems, params SavedItem[] items)
    {
        int[] socketed = gems is null ? [] : [Poe2Gems.Encode(Herald.Row, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: gems is null ? null : InstanceGemsPoe2.Skills(gems, socketed)), itemTypes: Types, items: items, mods: Mods,
            gemTable: gems, gems: socketed, random: new Random(1)) { BuffMessage = (_, _, _) => null, BuffRemovedMessage = (_, _) => null };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static byte[] PickUp(uint inventory, uint item) =>
        Convert.FromHexString("003900" + inventory.ToString("X8") + item.ToString("X8") + "00000000FF0000");

    static byte[] Place(uint inventory) => Convert.FromHexString("003800" + inventory.ToString("X8") + "0000000000000000" + "00FF0000");

    // The spirit the last update of each stat list (the base one and the weapon sets') tells the client.
    static int[] Shown(InstanceSessionPoe2 session, IEnumerable<byte[]> sent) =>
    [
        .. new byte[] { 0 }.Concat(InstanceCombatPoe2.WeaponSetLists).Select(list => sent
            .Where(m => m[0] == 0x01 && m[1] == 0xd3 && m[13] == list)
            .Select(StatsOf).Last(s => s.ContainsKey(InstanceSessionPoe2.SpiritKey))[InstanceSessionPoe2.SpiritKey]),
    ];

    // A stats update's pairs: the count at 14, then compact keys and signed values (InstanceProtocol.CompactUInt / CompactInt).
    internal static Dictionary<uint, int> StatsOf(byte[] update)
    {
        int at = 14;
        uint Unsigned()
        {
            byte first = update[at++];
            int more = first < 0x80 ? 0 : first < 0xc0 ? 1 : first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
            uint v = more == 4 ? 0u : first & (0x7fu >> more);
            for (int i = 0; i < more; i++) v = v << 8 | update[at++];
            return v;
        }
        int Signed()
        {
            int start = at, bits;
            uint v = Unsigned();
            bits = at - start == 5 ? 32 : 7 * (at - start);
            return (int)(v << (32 - bits)) >> (32 - bits);
        }
        var stats = new Dictionary<uint, int>();
        for (uint n = Unsigned(); n > 0; n--) { uint key = Unsigned(); stats[key] = Signed(); }
        return stats;
    }

    // The pool (read from the stats the player object enters with) and the sheet's.
    static void AssertPool(int expected, InstanceSessionPoe2 session) => Assert.Equal((expected, expected), (session.SpiritMaximum, session.Sheet.Spirit));

    [Fact]
    public void Alphas_Howl_gives_its_60_when_put_on_and_takes_them_when_taken_off()
    {
        var before = Poe2Uniques.Current;
        Poe2Uniques.Current = new([AlphasHowl]);
        try
        {
            var howl = new SavedItem(Main, 0, 0, PlumedCap.Hash, 1, Rarity: (byte)ItemRarity.Unique, RequiredLevel: 1,
                Mods: [new SavedMod(43821, [60])], Name: [4285013950u]);
            AssertPool(60, Wearing(howl with { InventoryId = Inventory(Poe2Equipment.HelmRow) }));

            var session = Wearing(howl);
            Assert.Equal(0, session.SpiritMaximum);
            session.Handle(PickUp(Main, session.MainInventory.Single().Id), 1);
            var on = session.Handle(Place(Inventory(Poe2Equipment.HelmRow)), 1);
            Assert.Equal(60, session.SpiritMaximum);
            Assert.Equal([60, 60, 60], Shown(session, on));

            var off = session.Handle(PickUp(Inventory(Poe2Equipment.HelmRow), session.Worn[Poe2Equipment.HelmRow].Single().Id), 2);
            Assert.Equal(0, session.SpiritMaximum);
            Assert.Equal([0, 0, 0], Shown(session, off));
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void Body_armour_amulet_and_sceptre_add_up_and_the_increases_raise_the_sum()
    {
        var armour = Rare(Inventory(Poe2Equipment.BodyArmourRow), Vest, (801, 61));
        var amulet = Rare(Inventory(Poe2Equipment.AmuletRow), Amulet, (802, 47));
        var sceptre = Rare(Inventory(Poe2Equipment.Weapon1Row), Sceptre);
        AssertPool(61, Wearing(armour));
        AssertPool(47, Wearing(amulet));
        AssertPool(100, Wearing(sceptre));
        AssertPool(208, Wearing(armour, amulet, sceptre));
        // (61 + 100) × 1.13 = 181.93, to nearest.
        AssertPool(182, Wearing(armour, sceptre, Rare(Inventory(Poe2Equipment.AmuletRow), Amulet, (36539, 13))));
    }

    [Fact]
    public void A_sceptres_own_spirit_rounds_to_nearest_and_can_be_none()
    {
        var odd = Sceptre with { Spirit = 95 };
        Item With(ushort hash, int value) => Poe2Items.Create(odd) with { Mods = [new(ModSection.Explicit, hash, [value])] };
        Assert.Equal(131, Poe2ItemProperties.Spirit(With(803, 38), odd, Mods));     // 95 × 1.38 = 131.1
        Assert.Equal(127, Poe2ItemProperties.Spirit(With(803, 34), odd, Mods));     // 127.3
        Assert.Equal(129, Poe2ItemProperties.Spirit(With(803, 36), odd, Mods));     // 129.2
        Assert.Equal(128, Poe2ItemProperties.Spirit(With(803, 35), odd, Mods));     // 128.25
        Assert.Equal(130, Poe2ItemProperties.Spirit(With(803, 37), odd, Mods));     // 130.15
        Assert.Equal(126, Poe2ItemProperties.Spirit(With(803, 33), odd, Mods));     // 126.35
        Assert.Equal(119, Poe2ItemProperties.Spirit(With(803, 25), odd, Mods));     // 118.75
        Assert.Equal(0, Poe2ItemProperties.Spirit(With(52090, 1), odd, Mods));
    }

    [Fact]
    public void No_spirit_takes_every_source()
    {
        AssertPool(0, Wearing(Rare(Inventory(Poe2Equipment.BodyArmourRow), Vest, (4355, 1)), Rare(Inventory(Poe2Equipment.Weapon1Row), Sceptre)));
    }

    [Fact]
    public void Runes_count_too()
    {
        SavedItem Socketed(Poe2Items.ItemType rune) => Rare(Inventory(Poe2Equipment.BodyArmourRow), Vest) with
            { Craft = new SavedCraft(Sockets: [rune.Hash]) };
        AssertPool(3, Wearing(Socketed(Majesty)));      // 3 per socketed idol: itself
        AssertPool(50, Wearing(Socketed(Ancients)));    // 50, less 1 per 2 levels at level 1
    }

    // Atziri's Soul Core of Devotion: the increase counts once for each corrupted item, the one it is in too.
    [Theory]
    [InlineData(false, false, 100)]
    [InlineData(true, false, 104)]
    [InlineData(true, true, 108)]
    public void Corrupted_items_raise_the_spirit(bool helmet, bool vest, int spirit) => AssertPool(spirit, Wearing(
        Rare(Inventory(Poe2Equipment.Weapon1Row), Sceptre),
        Rare(Inventory(Poe2Equipment.HelmRow), PlumedCap) with { Craft = new SavedCraft(Corrupted: helmet, Sockets: [Devotion.Hash]) },
        Rare(Inventory(Poe2Equipment.BodyArmourRow), Vest) with { Craft = new SavedCraft(Corrupted: vest) }));

    static readonly Poe2Gems.Gem Herald = new("Metadata/Items/Gem/Herald", 542, "Herald of Ash", 542, 542, 542, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
        new Poe2Gems.Effect(542, "HeraldOfAshPlayer", 542, "HeraldOfAshPlayer", "Herald of Ash"), [new(1, 1, [1], new Poe2Gems.Combat(0, 0, []) { Spirit = 30 })]);

    [Fact]
    public void A_persistent_gem_goes_off_with_the_helmet_that_paid_for_it()
    {
        var session = Wearing(new Poe2Gems([Herald], []), Rare(Inventory(Poe2Equipment.HelmRow), PlumedCap, (802, 47)));
        for (double t = 0.1; t < 1; t += 0.1) session.Tick(t);
        Assert.Equal((47, 30), (session.SpiritMaximum, session.SpiritReserved));

        session.Handle(PickUp(Inventory(Poe2Equipment.HelmRow), session.Worn[Poe2Equipment.HelmRow].Single().Id), 1);
        session.Tick(1.1);
        Assert.Equal((0, 0), (session.SpiritMaximum, session.SpiritReserved));
        Assert.Empty(session.ActivePersistent);
    }

    static byte[] Reservation(InstanceSessionPoe2 session, byte set, int reserved) => InstanceCombatPoe2.SpiritReservation(session.PlayerId, set, reserved);

    // The client's Spirit bar is the pool (the stat) less what is reserved (0x1d0), for each weapon set: gear and the
    // persistent skills change the two apart.
    [Fact]
    public void A_swap_away_from_the_sceptre_ends_what_it_paid_for_in_both_sets_pools()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var session = Wearing(new Poe2Gems([Herald], []), Rare(Inventory(Poe2Equipment.Weapon1Row), Sceptre));
        for (double t = 0.1; t < 1; t += 0.1) session.Tick(t);
        Assert.Equal((100, 30), (session.SpiritMaximum, session.SpiritReserved));

        var away = session.Handle(Convert.FromHexString("00FE0001"), 1).Concat(session.Tick(1.1)).ToList();
        Assert.Equal((0, 0), (session.SpiritMaximum, session.SpiritReserved));
        Assert.Empty(session.ActivePersistent);
        Assert.Equal([0, 0, 0], Shown(session, away));
        foreach (byte set in new byte[] { 0, 1 }) Assert.Equal(Reservation(session, set, 0), away.Last(m => IsReservation(m, set)));

        var back = session.Handle(Convert.FromHexString("00FE0000"), 2).Concat(session.Tick(2.1)).ToList();
        Assert.Equal(100, session.SpiritMaximum);
        Assert.Equal([100, 100, 100], Shown(session, back));
        foreach (byte set in new byte[] { 0, 1 })
            Assert.Equal(Reservation(session, set, session.SpiritReserved), back.Last(m => IsReservation(m, set)));
    }

    [Fact]
    public void Alphas_Howl_moves_the_pool_and_leaves_what_a_herald_reserves()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var before = Poe2Uniques.Current;
        Poe2Uniques.Current = new([AlphasHowl]);
        try
        {
            var howl = new SavedItem(Main, 0, 0, PlumedCap.Hash, 1, Rarity: (byte)ItemRarity.Unique, RequiredLevel: 1,
                Mods: [new SavedMod(43821, [60])], Name: [4285013950u]);
            var session = Wearing(new Poe2Gems([Herald], []), howl, Rare(Inventory(Poe2Equipment.Weapon1Row), Sceptre));
            for (double t = 0.1; t < 1; t += 0.1) session.Tick(t);
            Assert.Equal((100, 30), (session.SpiritMaximum, session.SpiritReserved));

            session.Handle(PickUp(Main, session.MainInventory.Single().Id), 1);
            var on = session.Handle(Place(Inventory(Poe2Equipment.HelmRow)), 1).Concat(session.Tick(1.1)).ToList();
            Assert.Equal((160, 30), (session.SpiritMaximum, session.SpiritReserved));
            Assert.Equal([160, 160, 160], Shown(session, on));
            foreach (byte set in new byte[] { 0, 1 }) Assert.Equal(Reservation(session, set, 30), on.Last(m => IsReservation(m, set)));

            var off = session.Handle(PickUp(Inventory(Poe2Equipment.HelmRow), session.Worn[Poe2Equipment.HelmRow].Single().Id), 2).Concat(session.Tick(2.1)).ToList();
            Assert.Equal((100, 30), (session.SpiritMaximum, session.SpiritReserved));
            Assert.Equal([100, 100, 100], Shown(session, off));
            foreach (byte set in new byte[] { 0, 1 }) Assert.Equal(Reservation(session, set, 30), off.Last(m => IsReservation(m, set)));
            Assert.Single(session.ActivePersistent);
        }
        finally { Poe2Uniques.Current = before; }
    }

    static bool IsReservation(byte[] m, byte set) => m[0] == 0x01 && m[1] == 0xd0 && m[13] == set;
}
