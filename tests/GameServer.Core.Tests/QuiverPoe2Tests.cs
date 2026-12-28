using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the 1.0 client (build 27491293) needs before it lets a quiver on: the character's stats
/// main_hand_wieldable_type (17233) and off_hand_wieldable_type (17234), per weapon set. Its check 0x14210b480 strikes a
/// set out for a quiver whose main_hand_wieldable_type is not 6 (0x14210bd0e): the quiver is red and no request is sent.</summary>
public class QuiverPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, Weapon1 = 3, Offhand1 = 4, Weapon2 = 15, Offhand2 = 16;
    static readonly uint MainHandKey = GameServer.Core.Protocol.Poe2Build.Stat(17233), OffHandKey = GameServer.Core.Protocol.Poe2Build.Stat(17234);

    /// <summary>What every update of the sheet ends with for a character with nothing in its hands: main_hand_wieldable_type
    /// and off_hand_wieldable_type 0.</summary>
    internal static readonly (uint Key, int Value)[] EmptyHands = [(MainHandKey, 0), (OffHandKey, 0)];

    static readonly Poe2Items.ItemType Club = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1",
        2040, "Wooden Club", 1886603766, 2, 3, 1, 52869, ["Base", "Mods", "Weapon", "Sockets"],
        ItemClass: 12, Weapon: new(6, 10, 690, 13, 500), StartingClasses: [6], Attack: new(400, 400), Wieldable: 5, ClassName: "One Hand Mace");
    static readonly Poe2Items.ItemType Bow = new("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", 2191, "Crude Bow",
        111853806, 2, 4, 1, 46436, ["Base", "Mods", "Weapon", "Sockets"], ItemClass: 13, Stance: 4,
        Weapon: new(6, 9, 833, 120, 500), Wieldable: 6, ClassName: "Bow");
    static readonly Poe2Items.ItemType Quiver = new("Metadata/Items/Quivers/FourQuiver1", 2700, "Broadhead Quiver", 0x51515151,
        2, 3, 1, 13859, ["Base", "Mods", "Sockets"], ItemClass: 20, Stance: 8, Wieldable: 11, ClassName: "Quiver");

    // Rows of ArrowSpearOverrides: FourQuiver1 (13859) has FourQuiver1Arrow (35932), FourQuiver3 (11079) FourQuiver3Arrow (13900); the
    // first row's arrow is DefaultArrowPlayerHeld (15274). DefaultQuiver is 0x328b.
    static readonly Poe2QuiverLooks Looks = Poe2QuiverLooks.Parse("{\"default\": 15274, \"arrows\": {\"13859\": 35932, \"11079\": 13900}}");
    static readonly VisibleItem BowLook = new(0, 46436, 4, 14), DefaultArrow = new(1, 15274, 0xff, 0x79) { ArtOnly = true, Sheath = 0xb },
        DefaultQuiver = new(11, 0x328b, 0xff, 0x7d) { ArtOnly = true, Sheath = 0xc };

    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);

    static SavedItem Saved(uint inventory, Poe2Items.ItemType type, byte x = 0) => new(inventory, x, 0, type.Hash, 1);

    static InstanceSessionPoe2 InWorld(IEnumerable<SavedItem>? items = null, Poe2Items.ItemType? weapon = null)
    {
        weapon ??= Club;
        var sheet = Poe2CharacterStats.For(Warrior, 1);
        var player = new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, ClassRow: Warrior.Index,
            Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(Warrior, weapon)],
            Skills: Poe2StartingSkills.For(Warrior, weapon), Visible: [Poe2Items.Visible(weapon)]);
        var session = new InstanceSessionPoe2(player, itemTypes: new[] { Club, Bow, Quiver }.ToDictionary(t => t.Id), weapon: weapon, items: items,
            quiverLooks: Looks) { SendEquipmentLook = true, SendHandLooks = true };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static List<byte[]> PickUp(InstanceSessionPoe2 s, uint inventory, uint item) => [.. s.Handle(Convert.FromHexString(
        "003900" + inventory.ToString("X8") + item.ToString("X8") + "00000000" + "FF0000"), 0)];

    static List<byte[]> Place(InstanceSessionPoe2 s, uint inventory, uint x = 0) => [.. s.Handle(Convert.FromHexString(
        "003800" + inventory.ToString("X8") + x.ToString("X8") + "00000000" + "00FF0000"), 0)];

    static uint IdOf(InstanceSessionPoe2 s, Poe2Items.ItemType type) => s.MainInventory.Single(e => e.Item.TypeHash == type.Hash).Id;

    // The last value of a stat that a reply sends in one of the player's three lists (0x1d3's u8 at byte 13).
    static int? Sent(IEnumerable<byte[]> reply, byte list, uint key)
    {
        int? value = null;
        foreach (var m in reply.Where(m => m[0] == 0x01 && m[1] == 0xd3 && m[13] == list))
        {
            int at = 14, count = (int)Compact(m, ref at);
            for (int i = 0; i < count; i++)
            {
                uint k = Compact(m, ref at);
                int v = Signed(m, ref at);
                if (k == key) value = v;
            }
        }
        return value;
    }

    static uint Compact(byte[] b, ref int at)
    {
        uint first = b[at++];
        int more = first < 0x80 ? 0 : first < 0xc0 ? 1 : first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
        uint v = more == 4 ? 0 : first & (0x7fu >> more);
        for (int i = 0; i < more; i++) v = v << 8 | b[at++];
        return v;
    }

    static int Signed(byte[] b, ref int at)
    {
        int start = at;
        uint v = Compact(b, ref at);
        int bits = 7 * (at - start);
        return bits >= 32 ? (int)v : (int)(v << (32 - bits)) >> (32 - bits);
    }

    [Fact]
    public void A_bow_put_on_tells_the_client_that_its_set_wields_a_bow()
    {
        var session = InWorld([Saved(Main, Bow), Saved(Main, Quiver, 4)]);
        PickUp(session, Main, IdOf(session, Bow));

        var on = Place(session, Weapon1);

        Assert.Equal(6, Sent(on, 0, MainHandKey));      // the general list: the active set's
        Assert.Equal(6, Sent(on, 0x40, MainHandKey));   // set I
        Assert.Equal(0, Sent(on, 0x41, MainHandKey));   // set II is empty: unarmed
        Assert.Equal(0, Sent(on, 0x40, OffHandKey));

        PickUp(session, Main, IdOf(session, Quiver));
        var both = Place(session, Offhand1);
        Assert.Equal((6, 11), (Sent(both, 0x40, MainHandKey), Sent(both, 0x40, OffHandKey)));

        var off = PickUp(session, Weapon1, session.Worn[Poe2Equipment.Weapon1Row].Single().Id);
        Assert.Equal((0, 11), (Sent(off, 0x40, MainHandKey), Sent(off, 0x40, OffHandKey)));
    }

    [Fact]
    public void Each_weapon_set_has_its_own_hands_and_a_swap_moves_the_general_list()
    {
        var session = InWorld([Saved(Weapon1, Club), Saved(Weapon2, Bow), Saved(Offhand2, Quiver)]);

        var swapped = session.Handle([0x00, 0xfe, 0x00, 0x01], 0).ToList();

        Assert.Equal((5, 0), (Sent(swapped, 0x40, MainHandKey), Sent(swapped, 0x40, OffHandKey)));
        Assert.Equal((6, 11), (Sent(swapped, 0x41, MainHandKey), Sent(swapped, 0x41, OffHandKey)));
        Assert.Equal((6, 11), (Sent(swapped, 0, MainHandKey), Sent(swapped, 0, OffHandKey)));
    }

    [Fact]
    public void The_player_enters_with_the_hands_of_both_sets()
    {
        IReadOnlyList<(uint, int)>[] sets = [[(MainHandKey, 6), (OffHandKey, 11)], [(MainHandKey, 5), (OffHandKey, 0)]];
        var player = new PlayerObjectPoe2(200, 200, 50, Stats: [(3, 6)]);

        var expected = new BlobWriter();
        expected.Stats([(3, 6), (MainHandKey, 6), (OffHandKey, 11)]).U8(0).U8(0).U8(0).U8(0).U8(0).U8(2);
        expected.U8(0x40).Stats([(3, 6), (MainHandKey, 6), (OffHandKey, 11)]).U8(0x41).Stats([(3, 6), (MainHandKey, 5)]);

        Assert.Contains(Convert.ToHexString(expected.ToArray()), Convert.ToHexString((player with { WeaponSetStats = sets }).Blob()));

        // The session gives them to the player it makes, a new character's starting weapon included.
        Assert.Equal([(MainHandKey, 5), (OffHandKey, 0)], InWorld().PlayerObject.WeaponSetStats![0]);
        var worn = InWorld([Saved(Weapon1, Bow), Saved(Offhand1, Quiver)]).PlayerObject.WeaponSetStats!;
        Assert.Equal([(MainHandKey, 6), (OffHandKey, 11)], worn[0]);
        Assert.Equal([(MainHandKey, 0), (OffHandKey, 0)], worn[1]);
    }

    // The records of a 0x2f9 to the Inventories component as (slot, type, art, stance, item, sheath); type 0 ends a record.
    static List<(byte Slot, byte Type, int Art, byte Stance, int Item, byte Sheath)> Records(IEnumerable<byte[]> reply)
    {
        var m = reply.Last(m => m[0] == 0x02 && m[1] == 0xf9 && m[14] == InstanceEquipmentPoe2.InventoriesComponent);
        int at = 15;   // the header, the compact length (one byte here) and the component come first
        var records = new List<(byte, byte, int, byte, int, byte)>();
        for (int n = m[at++]; n > 0; n--)
        {
            byte slot = m[at++], type = m[at++];
            if (type == 0) { records.Add((slot, 0, 0, 0, 0, 0)); continue; }
            records.Add((slot, type, m[at] | m[at + 1] << 8, m[at + 14], m[at + 15] | m[at + 16] << 8, m[at + 17]));
            at += 20;
        }
        return records;
    }

    [Fact]
    public void A_quiver_is_shown_on_the_back_and_its_arrow_in_the_off_hand()
    {
        var player = InWorld([Saved(Weapon1, Bow), Saved(Offhand1, Quiver)]).PlayerObject;

        Assert.Equal([BowLook, new(11, 13859, 8, 21), DefaultArrow with { VisualIdentity = 35932 }], player.Visible);
    }

    [Fact]
    public void A_bow_without_a_quiver_shows_the_default_ones_from_the_first_entry()
    {
        // A new character: the Gateway built the player with the weapon alone.
        Assert.Equal([BowLook, DefaultArrow, DefaultQuiver], InWorld(weapon: Bow with { StartingClasses = [6] }).PlayerObject.Visible);
    }

    [Fact]
    public void The_second_set_has_its_own_quiver_slot()
    {
        var player = InWorld([Saved(Weapon2, Bow), Saved(Offhand2, Quiver)]).PlayerObject;

        Assert.Equal([BowLook with { Slot = 2 }, new(12, 13859, 8, 21), DefaultArrow with { Slot = 3, VisualIdentity = 35932 }], player.Visible);
    }

    [Fact]
    public void Taking_the_quiver_and_the_bow_off_clears_their_slots()
    {
        var session = InWorld([Saved(Weapon1, Bow), Saved(Offhand1, Quiver)]);

        var quiverOff = Records(PickUp(session, Offhand1, session.Worn[Poe2Equipment.Offhand1Row].Single().Id));
        Assert.Equal([(0, 14, 46436, 4, 46436, 0), (1, 0x79, 15274, 0xff, 0, 0xb), (11, 0x7d, 0x328b, 0xff, 0, 0xc)], quiverOff);
        Place(session, Main, 6);

        var bowOff = Records(PickUp(session, Weapon1, session.Worn[Poe2Equipment.Weapon1Row].Single().Id));
        Assert.Equal([(0, 0, 0, 0, 0, 0), (1, 0, 0, 0, 0, 0), (11, 0, 0, 0, 0, 0)], bowOff);
    }

    [Fact]
    public void A_skin_of_the_off_hand_goes_with_the_quiver_and_names_the_arrow()
    {
        // Cosmetics slot 4, Offhand Weapon Skin, dresses visual slot 1.
        var cosmetics = new Poe2CosmeticLooks([new(4, "Offhand Weapon Skin", 1, 1, false)], [new(100, 11079, 0, [1], [])]);
        var items = new[] { Saved(Weapon1, Bow), Saved(Offhand1, Quiver) };
        var preview = Poe2Equipment.Preview(items, new[] { Bow, Quiver }.ToDictionary(t => t.Hash));

        var plain = Poe2CosmeticLooks.DressPreview(preview, null, quivers: Looks);
        var dressed = Poe2CosmeticLooks.DressPreview(preview, [new(4, 100)], cosmetics, Looks);

        Assert.Equal([BowLook, new(11, 13859, 8, 21), DefaultArrow with { VisualIdentity = 35932 }], plain);
        Assert.Equal([BowLook, new(11, 13859, 8, 21) { SkinVisual = 11079, SkinHash = 100 }, DefaultArrow with { VisualIdentity = 13900 }], dressed);
    }

    // Lightning Rod's arrow in the ground is the quiver's own: The Thaumic Draw (look 62538) has row 40, its base type row 26.
    [Theory]
    [InlineData(true, 40)]
    [InlineData(false, 26)]      // a table from before the field
    public void The_row_of_the_arrow_is_that_of_the_look_the_quiver_shows(bool rows, int row)
    {
        var looks = Poe2QuiverLooks.Parse("{\"default\": 15274, \"arrows\": {\"62538\": 39712}" + (rows ? ", \"rows\": {\"62538\": 40, \"13859\": 7}}" : "}"));
        Assert.Equal(rows ? 7 : null, looks.Row(new(11, 62538, 8, 21) { SkinVisual = 13859 }));      // a skin's comes first
        var type = Quiver with { VisualIdentity = 62538, ArrowLook = 26 };
        var sheet = Poe2CharacterStats.For(Warrior, 1);
        var session = new InstanceSessionPoe2(new(200, 200, (uint)sheet.MaximumLife, ClassRow: Warrior.Index, Stats: sheet.Stats), itemTypes: new[] { Bow, type }.ToDictionary(t => t.Id),
            items: [Saved(Weapon1, Bow), Saved(Offhand1, type)], quiverLooks: looks);
        session.Handle(AreaGenerated, 0);

        Assert.Equal(row, WornStats.Call(session, "QuiverArrowRow"));
    }

    [Fact]
    public void Other_hands_keep_their_slots()
    {
        IReadOnlyList<VisibleItem> clubAndShield = [new(0, 52869, 0xff, 13), new(1, 42481, 9, 27)];
        Assert.Same(clubAndShield, Looks.Place(clubAndShield));
        Assert.Equal([BowLook, new(11, 13859, 8, 21)], Poe2QuiverLooks.Empty.Place([BowLook, new(1, 13859, 8, 21)]));   // no table: no arrow
    }
}
