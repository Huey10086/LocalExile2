using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The level of the skill that a weapon base grants (InstanceSessionPoe2.WeaponSkillLevel.cs).</summary>
public class WeaponSkillLevelPoe2Tests
{
    static bool Off => !ItemWorldPoe2.Ready;
    const uint Own = Poe2StartingSkills.WeaponGrantedSkillId;

    static SavedItem Held(string name, int itemLevel, params SavedMod[] mods) =>
        ItemWorldPoe2.Item(ItemWorldPoe2.Base(name), mods) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row), ItemLevel = (byte)itemLevel };

    static InstanceSessionPoe2 World(SavedItem item, int level = 100, bool requirements = false, params SavedItem[] more) =>
        ItemWorldPoe2.World([item, .. more], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0.5, requirements: requirements, level: level);

    static uint Row(string name, int level) => (uint)ItemWorldPoe2.Base(name).Grants!.Levels.First(l => l[0] == level)[1];
    static uint Row(InstanceSessionPoe2 s) => s.PlayerSkills.Single(k => k.Id == Own).EffectsPerLevelRow;

    [Theory]
    [InlineData(1, 1)]
    [InlineData(35, 9)]
    [InlineData(36, 10)]
    [InlineData(63, 14)]
    [InlineData(64, 15)]
    [InlineData(82, 18)]
    [InlineData(84, 19)]
    [InlineData(89, 19)]
    [InlineData(90, 20)]
    [InlineData(100, 20)]
    public void The_item_level_gives_the_skills_level(int itemLevel, int level)
    {
        if (Off) return;
        // A wand's spell on the older path, a spell of the engine, a sceptre's minions.
        foreach (string name in new[] { "Withered Wand", "Ashen Staff", "Rattling Sceptre" })
        {
            var s = World(Held(name, itemLevel));
            Assert.Equal(level, s.WeaponSkillLevel);
            Assert.Equal(Row(name, level), Row(s));
        }
    }

    // The skill's damage grows with it: Chaos Bolt's by the data of its level.
    [Fact]
    public void The_spell_strikes_with_the_damage_of_its_level()
    {
        if (Off) return;
        var levels = ItemWorldPoe2.Base("Withered Wand").Grants!.Levels;
        foreach (int level in new[] { 1, 10, 20 })
        {
            var s = World(Held("Withered Wand", Math.Max(1, Poe2Gems.RegularRequiredLevel[level - 1])));
            var row = levels.First(l => l[0] == level);
            Assert.Equal((row[3], row[4]), (s.WeaponSpell!.MinimumDamage, s.WeaponSpell.MaximumDamage));
        }
    }

    // Saves from before the item level was kept, and items given without one: the base's drop level counts.
    [Theory]
    [InlineData("Withered Wand", 1)]
    [InlineData("Druidic Staff", 4)]
    [InlineData("Ravenous Staff", 15)]
    public void A_save_without_an_item_level_loads_unharmed(string name, int level)
    {
        if (Off) return;
        const string Before = """[{"InventoryId":0,"X":0,"Y":0,"TypeHash":0,"Stack":1}]""";
        var saved = System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(Before)!.Single() with
            { TypeHash = ItemWorldPoe2.Base(name).Hash, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
        Assert.Equal(0, saved.ItemLevel);
        var s = World(saved);
        Assert.Equal(level, s.WeaponSkillLevel);
        Assert.Equal(Row(name, level), Row(s));
        var again = s.SavedItems.Single(i => i.TypeHash == saved.TypeHash);
        Assert.Null(again.Craft);
        Assert.Equal(level, World(again).WeaponSkillLevel);
    }

    // The wearer uses the highest level whose level and attributes he has, and gains more as he grows.
    [Fact]
    public void The_wearers_requirements_limit_it()
    {
        if (Off) return;
        var wand = Held("Withered Wand", 90) with { RequiredLevel = 1 };
        var s = World(Held("Withered Wand", 90, ItemWorldPoe2.With(("additional_intelligence", 1000))) with { RequiredLevel = 1 }, level: 22, requirements: true);
        Assert.Equal(7, s.WeaponSkillLevel);      // asks for level 22
        s.Arrange("experience", 0, "35000");     // level 36 here
        Assert.Equal(10, s.WeaponSkillLevel);
        Assert.Equal(Row("Withered Wand", 10), Row(s));
        s.Arrange("experience", 0, "34000");
        Assert.Equal((9, Row("Withered Wand", 9)), (s.WeaponSkillLevel, Row(s)));

        // Intelligence alone: a level that asks for more than the character has is not used.
        s = World(wand, requirements: true);
        int own = s.Sheet.Intelligence, level = Enumerable.Range(1, 20).Last(l => Poe2Gems.RequiredAttribute(Poe2Gems.RegularRequiredLevel[l - 1], 100) <= own);
        Assert.InRange(level, 1, 19);
        Assert.Equal(level, s.WeaponSkillLevel);
    }

    // "+N to Level of all ... Skills" is added to the level in use, over 20 too.
    [Fact]
    public void Added_levels_come_on_top()
    {
        if (Off) return;
        foreach (var (itemLevel, level) in new[] { (1, 1), (36, 10), (90, 20) })
        {
            var s = World(Held("Withered Wand", itemLevel, ItemWorldPoe2.With(("spell_skill_gem_level_+", 3))));
            Assert.Equal(level + 3, s.WeaponSkillLevel);
            Assert.Equal(Row("Withered Wand", level + 3), Row(s));
        }
    }

    // Another wand of the same base: the skill's record and level go with it.
    [Fact]
    public void Another_item_of_the_base_brings_its_own_level()
    {
        if (Off) return;
        var s = World(Held("Withered Wand", 90), more: Held("Withered Wand", 1) with { InventoryId = 1 });
        Assert.Equal(20, s.WeaponSkillLevel);
        s.Handle(ItemWorldPoe2.PickUp(ItemWorldPoe2.Main, s.MainInventory.Single(e => e.Item.ItemLevel == 1).Id), 1);
        s.Handle(ItemWorldPoe2.Place(ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row)), 1);
        Assert.Equal(1, s.Worn[Poe2Equipment.Weapon1Row].Single().Item.ItemLevel);
        Assert.Equal((1, Row("Withered Wand", 1)), (s.WeaponSkillLevel, Row(s)));
    }

    // Raise Shield, Parry and Spear Throw come by an implicit of the base, at the same level.
    [Theory]
    [InlineData("Leather Buckler", "ParryPlayer", true)]
    [InlineData("Shortsword", "ParrySwordPlayer", true)]
    [InlineData("Hardwood Spear", "SpearThrowPlayer", false)]
    [InlineData("Splintered Tower Shield", "ShieldBlockPlayer", true)]
    public void A_skill_of_an_implicit_has_the_items_level(string name, string effect, bool offHand)
    {
        if (Off) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        foreach (var (itemLevel, level) in new[] { (1, 1), (36, 10), (89, 19), (90, 20) })
        {
            var item = Held(name, itemLevel) with { InventoryId = ItemWorldPoe2.Inventory(offHand ? Poe2Equipment.Offhand1Row : Poe2Equipment.Weapon1Row) };
            SavedItem[] main = effect == "ParrySwordPlayer" ? [Held(name, 1)] : [];
            var s = World(item, 100, false, main);
            Assert.Equal(gem.At(level)!.EffectsPerLevelRow, s.PlayerSkills.Single(k => k.Id == (offHand ? Poe2StartingSkills.BlockingSkillId : Own)).EffectsPerLevelRow);
            // The wearer's level limits it.
            var low = World(item, 22, true, main);
            if (low.PlayerSkills.FirstOrDefault(k => k.Id == (offHand ? Poe2StartingSkills.BlockingSkillId : Own)) is { } worn)
                Assert.Equal(gem.At(Math.Min(level, 7))!.EffectsPerLevelRow, worn.EffectsPerLevelRow);
        }
    }

    // A sword's Parry strikes back for 40% of its damage at level 1 and 116% at 20 (gems.json).
    [Fact]
    public void Parry_strikes_back_harder_at_a_higher_level()
    {
        if (Off) return;
        int Back(int itemLevel)
        {
            var s = ItemWorldPoe2.World([Held("Shortsword", 1), Held("Shortsword", itemLevel, ItemWorldPoe2.With(("local_minimum_added_physical_damage", 1000), ("local_maximum_added_physical_damage", 1000)))
                with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Offhand1Row) }], monsters: ItemWorldPoe2.Dummies(null, (206, 200)));
            s.Tick(0.4);
            SkillsEastWorldPoe2.Raise(s, 206, 200, 0.5);
            WornStats.Call(s, "StrikeBackFromParry", 0, true, 0.6);
            for (double t = 0.61; t < 0.8; t += 1 / 60.0) s.Tick(t);
            return 100_000_000 - s.MonsterLife(0);
        }
        var weapon = ItemWorldPoe2.Base("Shortsword").Weapon!;
        foreach (var (itemLevel, share) in new[] { (1, 0.4), (90, 1.16) })
            Assert.InRange(Back(itemLevel), Math.Floor(share * (1000 + weapon.MinimumDamage)), Math.Ceiling(share * (1000 + weapon.MaximumDamage)));
    }
}
