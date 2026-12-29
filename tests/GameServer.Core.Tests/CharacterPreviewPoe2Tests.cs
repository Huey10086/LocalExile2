using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The PoE2 character screen's preview blob (PORTING-POE2.md, wave 18).</summary>
public class CharacterPreviewPoe2Tests
{
    // FourWand1 (Withered Wand): ItemVisualIdentity HASH16 0x8a43, ItemClasses row 8 (Wand), ItemStances row 2 (Wand).
    static readonly VisibleItem Wand = new(CharacterPreviewPoe2.Weapon1, 0x8a43, Stance: 2, Type: 9);

    static readonly Poe2Items.ItemType Blade = new("Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSwordUnique3",
        2019, "Primordial Blade", 168880640, 2, 4, 90, 4959, ["Base", "Mods", "Weapon"],
        ItemClass: 15, Stance: 6, ClassName: "Two Hand Sword");
    static readonly Dictionary<uint, Poe2Items.ItemType> Types = new() { [Blade.Hash] = Blade };
    static readonly Poe2Uniques.Unique Echo = new("Echo of Kalandra", 2584912558, Blade.Id, 54589,
        "Sword", 90, null, null, null, false, []);
    static readonly SavedItem Sword = new(3, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [2584912558]);

    [Fact]
    public void Saved_unique_art_is_written_in_both_preview_references_and_only_the_equipped_set()
    {
        var normal = Sword with { InventoryId = 15, Rarity = 0, Name = null };
        var preview = Poe2Equipment.Preview([Sword, normal, Sword with { InventoryId = 1 }], Types, new Poe2Uniques([Echo]));
        Assert.Equal([new VisibleItem(0, 54589, 6, 16), new VisibleItem(2, 4959, 6, 16)], preview);
        var blob = CharacterPreviewPoe2.Blob(preview);
        Assert.Equal(54589, BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(1)));
        Assert.Equal(54589, BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(16)));

        var cosmetics = new Poe2CosmeticLooks([new(1, "Weapon Skin", 0, 1, false)], [new(100, 1234, 0, [1], [])]);
        var dressed = CharacterPreviewPoe2.Blob(Poe2CosmeticLooks.DressPreview(preview, [new(1, 100)], cosmetics));
        Assert.Equal(1234, BinaryPrimitives.ReadUInt16LittleEndian(dressed.AsSpan(1)));
        Assert.Equal(54589, BinaryPrimitives.ReadUInt16LittleEndian(dressed.AsSpan(16)));
    }

    [Fact]
    public void Missing_or_mismatched_unique_data_keeps_the_base_art()
    {
        foreach (var unique in new[] { Echo with { Word = 1 }, Echo with { Base = "other" }, Echo with { VisualIdentity = 0 } })
            Assert.Equal(4959, Assert.Single(Poe2Equipment.Preview([Sword], Types, new Poe2Uniques([unique]))).VisualIdentity);
        Assert.Equal(4959, Assert.Single(Poe2Equipment.Preview([Sword], Types)).VisualIdentity);
        var rare = Sword with { Rarity = (byte)ItemRarity.Rare };
        Assert.Equal(4959, Assert.Single(Poe2Equipment.Preview([rare], Types, new Poe2Uniques([Echo]))).VisualIdentity);
    }

    [Fact]
    public void No_item_is_the_empty_blob()
    {
        Assert.Empty(CharacterPreviewPoe2.Blob([]));
    }

    [Fact]
    public void Every_slot_is_sent_and_an_empty_one_is_its_zero_type()
    {
        byte[] blob = CharacterPreviewPoe2.Blob([Wand with { Slot = CharacterPreviewPoe2.Helm1 }]);

        // 30 empty slots of one byte and the item's 21 bytes: a blob that ends early throws in the client.
        Assert.Equal(CharacterPreviewPoe2.Slots - 1 + 21, blob.Length);
        Assert.All(blob[..CharacterPreviewPoe2.Helm1], b => Assert.Equal(0, b));
        Assert.Equal(9, blob[CharacterPreviewPoe2.Helm1]);
        Assert.All(blob[(CharacterPreviewPoe2.Helm1 + 21)..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void An_item_is_its_type_skin_effect_stance_look_and_three_bytes()
    {
        byte[] blob = CharacterPreviewPoe2.Blob([Wand]);

        Assert.Equal(new byte[]
        {
            9,                              // ItemClasses row + 1
            0x43, 0x8a, 0, 0, 0, 0, 0,      // skin: the item's own look, no MTX, u8
            0, 0, 0, 0, 0, 0, 0,            // effect: none
            2,                              // ItemStances row
            0x43, 0x8a,                     // ItemVisualIdentity HASH16
            0, 0, 0,
        }, blob[..21]);
    }

    [Fact]
    public void A_skin_and_an_effect_replace_the_items_own_references()
    {
        var skinned = Wand with { SkinVisual = 0x1234, SkinHash = 0xaabbccdd, EffectVisual = 0x0102, EffectHash = 7 };

        byte[] blob = CharacterPreviewPoe2.Blob([skinned]);

        Assert.Equal(new byte[] { 0x34, 0x12, 0xdd, 0xcc, 0xbb, 0xaa, 0 }, blob[1..8]);
        Assert.Equal(new byte[] { 0x02, 0x01, 7, 0, 0, 0, 0 }, blob[8..15]);
        Assert.Equal(new byte[] { 0x43, 0x8a }, blob[16..18]);
    }

    [Fact]
    public void An_item_without_a_type_or_a_look_is_an_empty_slot()
    {
        byte[] blob = CharacterPreviewPoe2.Blob([Wand with { Type = 0 }, Wand with { Slot = CharacterPreviewPoe2.Helm1, VisualIdentity = 0 }]);

        Assert.Equal(new byte[CharacterPreviewPoe2.Slots], blob);
    }

    [Fact]
    public void Two_items_in_one_slot_are_refused()
    {
        Assert.Throws<ArgumentException>(() => CharacterPreviewPoe2.Blob([Wand, Wand]));
    }

    [Fact]
    public void A_slot_past_the_last_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CharacterPreviewPoe2.Blob([Wand with { Slot = CharacterPreviewPoe2.Slots }]));
    }

    static readonly Poe2Items.ItemType Robe = new("Metadata/Items/Armours/BodyArmours/Robe", 3000, "Robe", 0x3000, 2, 3, 1, 700,
        ["Base", "Mods", "Armour"], ItemClass: 24, ClassName: "Body Armour");
    static readonly Poe2Uniques.Unique Shroud = new("Shroud", 0x5555, Robe.Id, 701, "Body Armour", 1, null, null, null, false, []);

    [Fact]
    public void A_missing_unique_look_falls_back_in_its_own_slot_only_and_comes_back()
    {
        var types = new Dictionary<uint, Poe2Items.ItemType> { [Blade.Hash] = Blade, [Robe.Hash] = Robe };
        SavedItem[] worn = [Sword, new(2, 0, 0, Robe.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [0x5555])];
        string saved = System.Text.Json.JsonSerializer.Serialize(worn);
        (ushort Weapon, ushort Body) Arts(params Poe2Uniques.Unique[] known)
        {
            var preview = Poe2Equipment.Preview(worn, types, new Poe2Uniques(known));
            var blob = CharacterPreviewPoe2.Blob(preview);
            // The weapon's record is the first: 21 bytes; slots 1 to 5 are empty, one byte each; then the body armour's.
            foreach (int at in new[] { 0, 26 })
                Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(at + 1)), BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(at + 16)));
            return (BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(1)), BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(27)));
        }
        Assert.Equal((54589, 701), Arts(Echo, Shroud));
        Assert.Equal((4959, 701), Arts(Shroud));
        Assert.Equal((54589, 701), Arts(Echo, Shroud));
        Assert.Equal((54589, 700), Arts(Echo));
        Assert.Equal((54589, 701), Arts(Echo, Shroud));
        Assert.Equal(saved, System.Text.Json.JsonSerializer.Serialize(worn));
    }

    [Fact]
    public void A_skin_taken_off_gives_the_base_look_back_and_leaves_the_effect()
    {
        var looks = new Poe2CosmeticLooks([new(1, "Weapon Skin", 0, 1, false), new(2, "Weapon Effect", 0, 2, true)],
            [new(100, 1234, 0, [1], []), new(200, 0, 0x0c03, [2], [])]);
        var preview = Poe2Equipment.Preview([Sword], Types, new Poe2Uniques([Echo]));
        byte[] Dressed(params SavedCosmeticPoe2[] worn) => CharacterPreviewPoe2.Blob(Poe2CosmeticLooks.DressPreview(preview, worn, looks));
        var (plain, both, effect) = (Dressed(), Dressed(new(1, 100), new(2, 200)), Dressed(new SavedCosmeticPoe2(2, 200)));
        Assert.Equal(1234, BinaryPrimitives.ReadUInt16LittleEndian(both.AsSpan(1)));
        Assert.Equal(plain[..8], effect[..8]);                                          // the first reference: an unskinned sword's
        Assert.NotEqual(plain[8..15], effect[8..15]);
        Assert.Equal(both[8..], effect[8..]);
        Assert.Equal((0x0c03, 200u), (BinaryPrimitives.ReadUInt16LittleEndian(effect.AsSpan(8)), BinaryPrimitives.ReadUInt32LittleEndian(effect.AsSpan(10))));
    }

    [Fact]
    public void Switching_active_weapon_sets_keeps_each_sets_unique_art_isolated_in_preview()
    {
        var dawn = new Poe2Uniques.Unique("Dawnbreaker", 0x7777, Blade.Id, 61234, "Sword", 90, null, null, null, false, []);
        var setTwoSword = new SavedItem(15, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [0x7777]);
        var uniques = new Poe2Uniques([Echo, dawn]);
        var sets = new List<byte>();

        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58), walkSpeed: 10,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Blade.Id] = Blade },
            items: [Sword, setTwoSword], onWeaponSet: sets.Add) { SendHandLooks = true };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);

        byte[] PreviewOf(IEnumerable<SavedItem> items) => CharacterPreviewPoe2.Blob(Poe2Equipment.Preview(items, Types, uniques));
        static (ushort Skin, ushort Look) ReadSlot(byte[] blob, int offset) =>
            (BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(offset + 1)), BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(offset + 16)));

        // Standalone baselines for each weapon alone.
        var setOneAlone = PreviewOf([Sword]);
        var setTwoAlone = PreviewOf([setTwoSword]);
        // Slot 0 starts at byte 0 (21 bytes); slot 1 is empty (1 byte); slot 2 starts at byte 22 (21 bytes).
        Assert.Equal((54589, 54589), ReadSlot(setOneAlone, 0));
        Assert.Equal(0, setOneAlone[22]);
        Assert.Equal(0, setTwoAlone[0]);
        Assert.Equal((61234, 61234), ReadSlot(setTwoAlone, 2));

        // Before switching (set 0 active): both sets keep their own visual references with zero cross-contamination.
        var beforeSwap = PreviewOf(session.SavedItems);
        Assert.Equal((54589, 54589), ReadSlot(beforeSwap, 0));
        Assert.Equal(0, beforeSwap[21]);
        Assert.Equal((61234, 61234), ReadSlot(beforeSwap, 22));
        Assert.Equal(setOneAlone[..21], beforeSwap[..21]);
        Assert.Equal(setTwoAlone[2..23], beforeSwap[22..43]);

        // Switch to weapon set II (C->S 0xfe: u16 id, u8 route, u8 set 1) without moving either item.
        var swapToTwo = session.Handle(Convert.FromHexString("00FE0001"), 1);
        Assert.Equal((byte)1, session.WeaponSet);
        Assert.Equal([1], sets);
        Assert.Contains(swapToTwo, m => m.AsSpan().SequenceEqual(InstanceEquipmentPoe2.ActiveWeaponSet(InstanceSessionPoe2.DefaultPlayerId, 1)));

        var afterSwap = PreviewOf(session.SavedItems);
        Assert.Equal(beforeSwap, afterSwap);
        Assert.Equal(setOneAlone[..21], afterSwap[..21]);
        Assert.Equal(setTwoAlone[2..23], afterSwap[22..43]);

        // Switch back to weapon set I (set 0) without moving either item.
        var swapToOne = session.Handle(Convert.FromHexString("00FE0000"), 2);
        Assert.Equal((byte)0, session.WeaponSet);
        Assert.Equal([1, 0], sets);
        Assert.Contains(swapToOne, m => m.AsSpan().SequenceEqual(InstanceEquipmentPoe2.ActiveWeaponSet(InstanceSessionPoe2.DefaultPlayerId, 0)));
        Assert.Equal(beforeSwap, PreviewOf(session.SavedItems));
    }
}
