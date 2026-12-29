using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class CasterGearDotsPoe2Tests : SharedState
{
    // A spell's own damage over time can inherit spell damage. This never extends a hit-only
    // increase to a cloud, nor does it extend the spell's modifiers to an unrelated ailment.
    [Theory]
    [InlineData(Poe2DamageType.Physical, "staff_mod_physical_spell_damage_+%_final", 61)]
    [InlineData(Poe2DamageType.Cold, "wand_mod_cold_spell_damage_+%_final", 51)]
    [InlineData(Poe2DamageType.Fire, "wand_mod_fire_spell_damage_+%_final", 49)]
    [InlineData(Poe2DamageType.Fire, "staff_mod_fire_spell_damage_+%_final", 62)]
    public void More_spell_damage_of_one_type_needs_both_the_type_and_the_inheritance_flag(
        Poe2DamageType type, string stat, int value)
    {
        if (!Protocol.Poe2Build.Is100) return;
        double Factor(Poe2DamageType hit, bool inherits) => InstanceSessionPoe2.SkillDotFactor(
            new(n => n == stat ? value : 0), hit, inherits, projectile: false, area: true);
        Assert.Equal(1 + value / 100.0, Factor(type, true), 8);
        Assert.Equal(1, Factor(type, false), 8);
        Assert.Equal(1, Factor(Poe2DamageType.Chaos, true), 8);
    }

    [Fact]
    public void Physical_spell_increases_add_to_other_increases_before_the_weapon_multiplier()
    {
        if (!Protocol.Poe2Build.Is100) return;
        var stats = new Poe2OffenceStats(n => n switch
        {
            "spell_physical_damage_+%" => 100,
            "spell_damage_+%" => 20,
            "damage_over_time_+%" => 30,
            "staff_mod_physical_spell_damage_+%_final" => 50,
            "attack_damage_+%" => 900,
            _ => 0
        });
        double Factor(Poe2DamageType type, bool spell) => InstanceSessionPoe2.SkillDotFactor(stats, type, spell, false, false);
        Assert.Equal(3.75, Factor(Poe2DamageType.Physical, true), 8);
        Assert.Equal(1.30, Factor(Poe2DamageType.Physical, false), 8);
        Assert.Equal(1.50, Factor(Poe2DamageType.Fire, true), 8);
    }

    // Compare two legal rolls on the same unique. Read the actual spell ground so the mushroom's
    // hit cannot mask an unchanged cloud. Tornado checks a gem in the same weapon set.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ervigs_Cane_scales_its_own_spore_cloud_and_a_socketed_Tornado(bool own)
    {
        if (!ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var u = ItemWorldPoe2.Uniques.ByName("Ervig's Cane")!;
        var type = ItemWorldPoe2.Types[u.Base];
        const string stat = "staff_mod_physical_spell_damage_+%_final";
        var roll = u.Mods.SelectMany(m => m.Stats).Single(v => v.Id == stat);
        Assert.True(roll.Max > roll.Min);
        double Damage(int more)
        {
            var mods = u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(v => v.Id == stat ? more : v.Max)]));
            var item = ItemWorldPoe2.Item(type, mods, unique: true, word: u.Word)
                with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
            var s = ItemWorldPoe2.World([item], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200), (220, 205)),
                gems: own ? [] : [new SavedGem(SkillsWestWorldPoe2.Gem("TornadoPlayer").Hash, 20, 0)], roll: 0.5);
            uint skill = own ? 0x80C00000u : InstanceGemsPoe2.GemSkillId(0);
            s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 215, 200), 1);
            for (double t = 1 + 1.0 / 60; t < 6; t += 1.0 / 60)
            {
                if (t is > 3 and < 3 + 1.0 / 60) s.Handle(SkillsWestWorldPoe2.Release, t);
                s.Tick(t);
                foreach (object g in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_spellGrounds")!)
                {
                    var dot = (IReadOnlyList<(Poe2DamageType Type, double PerSecond)>)g.GetType().GetProperty("Dot")!.GetValue(g)!;
                    return dot.Single(d => d.Type == Poe2DamageType.Physical).PerSecond;
                }
            }
            return 0;
        }
        double low = Damage(roll.Min), high = Damage(roll.Max);
        Assert.True(low > 0);
        Assert.Equal((100.0 + roll.Max) / (100.0 + roll.Min), high / low, 6);
    }
}
