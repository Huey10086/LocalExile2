using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed partial class UniqueWornRulesTests
{
    private const string Zombie = "Metadata/Monsters/Test/Zombie";

    private static Poe2Monster Attacker()
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000,
            MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        return new(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents), variety,
            new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0), new(100, 100, 2000, 7, 21391, 26777));
    }

    private static Poe2HitTypes.Hit Hit(Poe2DamageType type, int percent = 100) =>
        new("Test", new Dictionary<Poe2DamageType, int> { [type] = percent }, new Dictionary<string, int>());

    private static void FirstHit(InstanceSessionPoe2 s, int lifeLost, int shieldLost = 0)
    {
        int life = s.PlayerLife, shield = s.PlayerEnergyShield;
        s.Tick(0);
        s.Tick(1);
        Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        Assert.Equal(lifeLost, life - s.PlayerLife);
        Assert.Equal(shieldLost, shield - s.PlayerEnergyShield);
    }

    [Theory]
    [InlineData(-30, 20, 90)]
    [InlineData(50, 20, 170)]
    [InlineData(-120, 0, 0)]
    public void Global_defence_modifies_all_three_pools_once_and_clears_on_removal(int global, int es, int expected)
    {
        WithRing(s =>
        {
            Assert.Equal(expected, s.Sheet.MaximumEnergyShield);
            Assert.Equal(Math.Max(0, 100 + global), s.PlayerArmour(1), 6);
            Assert.Equal(Math.Max(0, 107 * (1 + global / 100d)), s.PlayerEvasion(1), 6);
            Remove(s);
            Assert.Equal(0, s.Sheet.MaximumEnergyShield);
            Assert.Equal(0, s.PlayerArmour(1.02));
            Assert.Equal(7, s.PlayerEvasion(1.02));
        }, ("base_maximum_energy_shield", 100), ("maximum_energy_shield_+%", es),
            ("global_armour_evasion_energy_shield_+%", global), ("armour_and_evasion_rating_+", 100));
    }

    [Theory]
    [InlineData(Poe2DamageType.Fire, 20)]       // 1500 armour, then 50% resistance
    [InlineData(Poe2DamageType.Cold, 25)]       // 1000 armour, then 50% resistance
    [InlineData(Poe2DamageType.Lightning, 25)]
    [InlineData(Poe2DamageType.Chaos, 80)]      // only the chaos-specific 25% applies
    [InlineData(Poe2DamageType.Physical, 35)]   // 50% armour and 15% additional
    public void Attack_uses_the_matching_armour_share_before_resistances(Poe2DamageType type, int loss)
    {
        WithRing(s => FirstHit(s, loss), Hit(type), 0, ("base_physical_damage_reduction_rating", 1000),
            ("armour_%_applies_to_fire_cold_lightning_damage", 100), ("base_armour_%_applies_to_fire_damage", 50),
            ("base_armour_%_applies_to_chaos_damage", 25), ("base_resist_all_elements_%", 50),
            ("base_additional_physical_damage_reduction_%", 15));
    }

    [Fact]
    public void Split_hit_mitigates_each_portion_and_caps_only_physical_reduction()
    {
        // 50 physical at the 90% cap plus 50 fire against 500 armour and 20% resistance.
        WithRing(s => FirstHit(s, 25), Hit(Poe2DamageType.Fire, 50), 0, ("base_physical_damage_reduction_rating", 500),
            ("base_additional_physical_damage_reduction_%", 60), ("base_armour_%_applies_to_fire_damage", 100),
            ("base_fire_damage_resistance_%", 20));
    }

    [Fact]
    public void Doryani_ignores_lightning_resistance_only_when_taking_damage()
    {
        WithRing(s =>
        {
            Assert.Equal(-50, s.PlayerResistance(Poe2DamageType.Lightning, 0));
            FirstHit(s, 50);
        }, Hit(Poe2DamageType.Lightning), 0, ("base_physical_damage_reduction_rating", 1000),
            ("base_armour_applies_to_lightning_damage", 1), ("base_lightning_damage_resistance_%", -50),
            ("lightning_resistance_does_not_apply_to_lighting_damage", 1));
    }

    [Theory]
    [InlineData(100, 10, 10, 90)]
    [InlineData(30, 10, 70, 30)]
    [InlineData(100, 120, 100, 0)]
    [InlineData(100, 0, 0, 100)]
    public void Bypass_and_shield_overflow_preserve_damage(int shield, int bypass, int lifeLost, int shieldLost)
    {
        WithRing(s => FirstHit(s, lifeLost, shieldLost), Hit(Poe2DamageType.Physical), (uint)shield,
            ("base_maximum_energy_shield", shield), ("base_all_damage_bypass_energy_shield_%", bypass));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Small_ground_ticks_accumulate_bypass_unless_protected_or_rules_are_off(bool combat, int protectedDot)
    {
        WithRing(s =>
        {
            s.CombatRules = combat;
            s.GroundEffectsEnabled = true;
            s.GroundEffectTable = GroundEffectsPoe2Tests.Player().GroundEffectTable;
            s.LayGround(new GroundSpecPoe2("CausticCloud", 1000, (200, 200), 10, 2, Hostile: true, PerSecond: 20), 0);
            int life = s.PlayerLife, shield = s.PlayerEnergyShield;
            for (int i = 1; i <= 25; i++) s.Tick(i * .05);
            int lost = life - s.PlayerLife;
            int total = lost + shield - s.PlayerEnergyShield;
            Assert.InRange(total, 20, 25);
            Assert.Equal(combat && protectedDot == 0 ? total / 10 : 0, lost);
        }, null, 100, ("base_maximum_energy_shield", 100), ("base_all_damage_bypass_energy_shield_%", 10),
            ("unique_body_armour_unfaltering_faith_damage_over_time_does_not_bypass_energy_shield", protectedDot));
    }

    [Fact]
    public void Disabled_rules_preserve_the_original_hit_path()
    {
        WithRing(s =>
        {
            s.CombatRules = false;
            FirstHit(s, 0, 100);
        }, Hit(Poe2DamageType.Fire), 100, ("base_maximum_energy_shield", 100),
           ("base_all_damage_bypass_energy_shield_%", 100), ("base_fire_damage_resistance_%", 75),
           ("base_armour_%_applies_to_fire_damage", 100), ("base_physical_damage_reduction_rating", 1000));
    }

    [Theory]
    [InlineData(0, 67, 0)]
    [InlineData(20, 30, 20)]
    public void Defend_with_more_armour_checks_current_shield_before_the_hit(int shield, int lifeLost, int shieldLost)
    {
        WithRing(s => FirstHit(s, lifeLost, shieldLost), Hit(Poe2DamageType.Physical), (uint)shield,
            ("base_physical_damage_reduction_rating", 500), ("base_maximum_energy_shield", shield),
            ("defend_with_%_armour_while_you_have_energy_shield", 200));
    }
}
