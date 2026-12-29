using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The hands' own attacks grow with the character. Recorded on the official server, 28 Dec, 1.0.1: Bow Shot and Punch have the levels
/// 1, 2, 3, 4, 5 from character level 1, 3, 6, 10, 14.</summary>
[Collection(SharedState.Name)]
public sealed class PlainAttackLevelsPoe2Tests
{
    static GrantedSkillPoe2 Record(InstanceSessionPoe2 s, uint id) => ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Skills!.Single(k => k.Id == id);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(5, 2)]
    [InlineData(6, 3)]
    [InlineData(10, 4)]
    [InlineData(13, 4)]
    [InlineData(14, 5)]
    public void Bow_Shot_and_Punch_have_the_level_of_the_character(int character, int expected)
    {
        if (!PresetWorldPoe2.Ready) return;
        var row = Poe2Classes.Of(CharacterClass.Ranger);
        var bow = Poe2Items.StartingWeapon(PresetWorldPoe2.Items, row.Index);
        foreach (var (skills, id, name) in new[] { (Poe2StartingSkills.For(row, bow, gems: PresetWorldPoe2.Gems, characterLevel: character), Poe2StartingSkills.WeaponAttackId, "Bow Shot"),
            (Poe2StartingSkills.For(row, null, gems: PresetWorldPoe2.Gems, characterLevel: character), Poe2StartingSkills.PunchId, "Punch") })
        {
            var gem = PresetWorldPoe2.Gems.Gems.Single(g => g.Name == name);
            var level = gem.Levels.Single(l => l.GemLevel == expected);
            var record = skills.Single(k => k.Id == id);
            Assert.Equal((level.EffectsPerLevelRow, level.StatSetRows[0]), (record.EffectsPerLevelRow, record.StatSetsPerLevelRow));
        }
    }

    // What is asked of the skill by its id (GemOf) is of the level its record and its damage have.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(14, 5)]
    [InlineData(100, 20)]
    public void Mace_Strike_has_one_level_everywhere(int character, int expected)
    {
        if (!ItemWorldPoe2.Ready) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(mace) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }], level: character);
        var (gem, level, _) = ((Poe2Gems.Gem, int, byte))WornStats.Call(s, "GemOf", Poe2StartingSkills.WeaponAttackId)!;
        Assert.Equal(("Melee1HMacePlayer", expected), (gem.Effect.Id, level));
    }

    // The offline build of her state at level 14 showed the bare weapon here, 24 a second.
    [Fact]
    public void Its_record_follows_a_level_up_and_its_tab_shows_what_it_deals()
    {
        if (!PresetWorldPoe2.Ready) return;
        var bow = Poe2Items.StartingWeapon(PresetWorldPoe2.Items, Poe2Classes.Of(CharacterClass.Ranger).Index)!;
        bool totals = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2 s;
        try
        {
            InstanceSessionPoe2.PanelTotalsDefault = true;
            s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], level: 1, items: [new(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Weapon1Row), 0, 0, bow.Hash, 1)]);
        }
        finally { InstanceSessionPoe2.PanelTotalsDefault = totals; }
        s.CombatRules = true;
        s.MonsterLevels = Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"));
        const uint shot = Poe2StartingSkills.WeaponAttackId;
        _ = WornStats.Call(s, "PassiveSkillRecordsChanged") is IEnumerable<byte[]> first ? first.ToList() : [];
        var before = Record(s, shot);
        Assert.NotNull(before.Panel);
        WornStats.Set(s, "_level", 14);
        s.BonusPlayerStats["attack_minimum_added_fire_damage"] = s.BonusPlayerStats["attack_maximum_added_fire_damage"] = 50;
        Assert.NotEmpty(((IEnumerable<byte[]>)WornStats.Call(s, "PassiveSkillRecordsChanged")!).ToList());
        var after = Record(s, shot);
        Assert.Equal(5, PresetWorldPoe2.Gems.Gems.Single(g => g.Name == "Bow Shot").Levels.Single(l => l.EffectsPerLevelRow == after.EffectsPerLevelRow).GemLevel);
        int Most(GrantedSkillPoe2 r) => r.Shown(0)!.Last(x => x.Key == Poe2StartingSkills.MainHandMaximumTotalDamage).Value;
        Assert.True(Most(after) >= Most(before) + 50, $"{Most(before)} {Most(after)}");
    }
}
