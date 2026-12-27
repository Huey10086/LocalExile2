using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    private const string BeheadOne = "support_executioner_gain_one_rare_monster_mod_on_kill_ms";
    private const string BeheadTwo = "support_executioner_gain_two_rare_monster_mod_on_kill_ms";
    private const string Beastrite = "can_only_damage_low_life_enemies";

    static Poe2MonsterRarity.Rolled RareRoll(MonsterRarity rarity = MonsterRarity.Rare)
    {
        Poe2MonsterRarity.Mod Fire = new("Fire", 111, "Flame", true, 1, [],
            [("base_fire_damage_resistance_%", 10, 30), ("base_maximum_fire_damage_resistance_%", 5, 5)], [], false);
        Poe2MonsterRarity.Mod Cold = new("Cold", 112, "Ice", true, 1, [],
            [("base_cold_damage_resistance_%", 10, 30)], [], false);
        return new(rarity, [new(ModSection.Explicit, 112, [22]), new(ModSection.Explicit, 111, [16, 5])], [],
            new Dictionary<string, int> { ["base_fire_damage_resistance_%"] = 99, ["damage_+%"] = 200 })
            { Affixes = [Fire, Cold] };
    }

    [Theory]
    [InlineData(BeheadOne, 30000, 1)]
    [InlineData(BeheadTwo, 20000, 2)]
    public void Behead_steals_distinct_explicit_rolls_only_on_a_supported_kill_and_expires(string stat, int duration, int count)
    {
        var s = Strike(0, new() { [stat] = duration }, life: 150, rolled: RareRoll());
        Assert.Empty(s.GemModifiers(Id).Unapplied);
        Assert.Equal(100, Swing(s));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Fire, 2));
        Assert.Equal(50, Swing(s, 3));
        int fire = s.PlayerResistance(Poe2DamageType.Fire, 5), cold = s.PlayerResistance(Poe2DamageType.Cold, 5);
        Assert.Equal(count, (fire == 16 ? 1 : 0) + (cold == 22 ? 1 : 0));
        Assert.Equal(fire == 16 ? 5 : 0, s.CombatStats(5).GetValueOrDefault("base_maximum_fire_damage_resistance_%"));
        Assert.Equal(0, s.CombatStats(5).GetValueOrDefault("damage_+%"));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Fire, 5 + duration / 1000d));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Cold, 5 + duration / 1000d));
    }

    [Theory]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Magic)]
    [InlineData(MonsterRarity.Unique)]
    public void Behead_never_steals_from_non_rare_kills(MonsterRarity rarity)
    {
        var s = Strike(0, new() { [BeheadTwo] = 20000 }, life: 50, rolled: RareRoll(rarity));
        Assert.Equal(50, Swing(s));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Fire, 2));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Cold, 2));
    }

    [Fact]
    public void Beastrite_can_finish_a_low_life_target_but_cannot_damage_a_healthy_target()
    {
        var s = Strike(0, new() { [BeheadTwo] = 300000, [Beastrite] = 1 }, life: 150, rolled: RareRoll(), second: new());
        Assert.Equal(0, Swing(s));
        Assert.Equal(100, Swing(s, 3, slot: 1));
        Assert.Equal(50, Swing(s, 6));
        Assert.Equal(16, s.PlayerResistance(Poe2DamageType.Fire, 250));
        Assert.Equal(22, s.PlayerResistance(Poe2DamageType.Cold, 250));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Cold, 310));
    }
}
