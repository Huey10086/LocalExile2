using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed partial class TameBeastPoe2Tests
{
    static List<byte[]> Auras(InstanceSessionPoe2 s, double now) =>
        (List<byte[]>)SkillsEastWorldPoe2.Call(s, "TamedAurasTick", now)!;

    [Fact]
    public void Captured_auras_reach_the_owner_after_reload_then_leave_without_rewriting_the_sheet_each_tick()
    {
        if (!Ready) return;
        var (s, beast) = Reloaded(Affix("MonsterPhysicalDamageAura1"), Affix("MonsterResistanceAura1"),
            Affix("MonsterEnergyShieldAura1"), Affix("MonsterIncreasedSpeedAura1"));
        var m = (InstanceSessionPoe2.Minion)beast;
        m.Walk.Place((400, 200), 2.1);
        Auras(s, 2.1);
        var plain = s.Sheet;
        int fire = s.PlayerResistance(Poe2DamageType.Fire, 2.1);
        int chaos = s.PlayerResistance(Poe2DamageType.Chaos, 2.1);
        int Stat(string id) => s.PassiveStatBag().GetValueOrDefault(id);
        int damage = Stat("physical_damage_+%"), speed = Stat("attack_and_cast_speed_+%");
        m.Walk.Place((201, 200), 2.2);
        Assert.NotEmpty(Auras(s, 2.2));
        Assert.Equal(damage + 40, Stat("physical_damage_+%"));
        Assert.Equal(speed + 25, Stat("attack_and_cast_speed_+%"));
        Assert.Equal(plain.MovementPercent + 25, s.Sheet.MovementPercent);
        Assert.Equal(fire + 35, s.PlayerResistance(Poe2DamageType.Fire, 2.2));
        Assert.Equal(chaos, s.PlayerResistance(Poe2DamageType.Chaos, 2.2));
        Assert.InRange(s.Sheet.MaximumEnergyShield - plain.MaximumEnergyShield, (int)(0.3 * plain.MaximumLife), (int)Math.Ceiling(0.3 * plain.MaximumLife));
        Assert.Empty(Auras(s, 2.3));
        m.Held = true;
        Assert.NotEmpty(Auras(s, 2.4));
        Assert.Equal(plain.MaximumEnergyShield, s.Sheet.MaximumEnergyShield);
        Assert.Equal(speed, Stat("attack_and_cast_speed_+%"));
        m.Held = false;
        Auras(s, 2.5);
        Assert.Equal(damage + 40, Stat("physical_damage_+%"));
        m.Life = 0;
        Auras(s, 2.6);
        Assert.Equal(fire, s.PlayerResistance(Poe2DamageType.Fire, 2.6));
        Assert.Equal(damage, Stat("physical_damage_+%"));
    }

    static InstanceSessionPoe2.Minion AuraBearer(InstanceSessionPoe2 s, uint id, int x, string mod, string? stat = null)
    {
        var aura = new Poe2MonsterRarity.Mod(mod, 10, "Aura", true, 1, [], stat is null ? [] : [(stat, 40, 40)], [], true);
        var m = new InstanceSessionPoe2.Minion
        {
            Id = id, Life = 100, Companion = true, Persistent = true,
            Monster = SkillsWestWorldPoe2.Still(x, 200), Walk = new MonsterWalk(x, 200, 5),
            Tamed = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [aura] },
        };
        ((List<InstanceSessionPoe2.Minion>)SkillsEastWorldPoe2.Field(s, "_minions")!).Add(m);
        return m;
    }

    [Fact]
    public void The_same_aura_from_two_companions_is_one_bonus_and_leaves_with_the_last_bearer()
    {
        const string stat = "physical_damage_+%";
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58));
        var baseDamage = s.PassiveStatBag().GetValueOrDefault(stat);
        var first = AuraBearer(s, 2001, 201, "MonsterPhysicalDamageAura1", stat);
        AuraBearer(s, 2002, 202, "MonsterPhysicalDamageAura1", stat);
        SkillsEastWorldPoe2.Call(s, "CompanionRecoveryTick", 1d);
        Assert.Equal(baseDamage + 40, s.PassiveStatBag().GetValueOrDefault(stat));
        first.Life = 0;
        Assert.Empty(Auras(s, 2));
        Assert.Equal(baseDamage + 40, s.PassiveStatBag().GetValueOrDefault(stat));
        ((List<InstanceSessionPoe2.Minion>)SkillsEastWorldPoe2.Field(s, "_minions")!).Clear();
        SkillsEastWorldPoe2.Call(s, "CompanionRecoveryTick", 3d);
        Assert.Equal(baseDamage, s.PassiveStatBag().GetValueOrDefault(stat));
    }

    [Fact]
    public void Retained_defence_modifiers_add_to_type_ratios_before_level_scaling()
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58)) { MonsterTypeArmour = true };
        var m = AuraBearer(s, 2001, 201, "MonsterExtraArmour1");
        m.Monster = m.Monster with
        {
            Variety = new("TestBeast", 1, [], ArmourRatio: 15, EvasionRatio: 25, Resistances: [0, 0, 0, 0]),
            LevelStats = new(60, 1000, 0, 0, 0, 0, 100),
        };
        m.Tamed = m.Tamed! with { Stats = new Dictionary<string, int>
        {
            ["monster_additional_strength_ratio_%_for_armour"] = 100,
            ["monster_additional_dexterity_ratio_%_for_evasion"] = 100,
        } };
        double Defence(string name) => (double)WornStats.Call(s, name, m, 1d)!;
        Assert.Equal(Poe2Monsters.Armour(115, 60), Defence("AllyArmour"));
        Assert.Equal(Poe2Monsters.Evasion(125, 60), Defence("AllyEvasion"));
        m.Tamed = null;
        Assert.Equal(Poe2Monsters.Armour(15, 60), Defence("AllyArmour"));
        Assert.Equal(Poe2Monsters.Evasion(25, 60), Defence("AllyEvasion"));
    }

    [Theory]
    [InlineData(0.00, 0, 130)]
    [InlineData(0.00, 80, 106)]
    [InlineData(0.99, 80, 100)]
    public void A_tamed_beast_reduces_only_the_critical_bonus(double roll, int less, int expected)
    {
        var s = MonsterCriticalsPoe2Tests.Session(roll);
        s.MonsterHitModifiers = true;
        var m = AuraBearer(s, 2001, 201, "MonsterModReducedCritMulti1");
        m.Tamed = m.Tamed! with { Stats = new Dictionary<string, int> { ["base_self_critical_strike_multiplier_-%"] = less } };
        var hit = new Poe2Monsters.Attack(100, 100, 1000, 10, 0, 0);
        Assert.Equal(expected, (int?)WornStats.Call(s, "AllyTakes", m, 0, hit, 100, 1d));
    }

    [Fact]
    public void Tamed_hinder_follows_the_bearer_without_extending_or_multiplying_a_timed_hinder()
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58),
            monsters: [SkillsWestWorldPoe2.Still(400, 200), SkillsWestWorldPoe2.Still(205, 200)]);
        var m = AuraBearer(s, 2001, 401, "MonsterHinderAura1");
        Auras(s, 1);
        Assert.Equal(0.7, s.MonsterHindered(0, 1), 6);
        Assert.Equal(1, s.MonsterHindered(1, 1));
        SkillsEastWorldPoe2.Call(s, "HinderFor", 0, 45d, 2d, 0u, 1d);
        Assert.Equal(0.55, s.MonsterHindered(0, 2), 6);
        Assert.Equal(0.7, s.MonsterHindered(0, 3.1), 6);
        m.Walk.Place((201, 200), 4);
        Assert.Equal(1, s.MonsterHindered(0, 4));
        Assert.Equal(0.7, s.MonsterHindered(1, 4), 6);
        m.Life = 0;
        Assert.Equal(1, s.MonsterHindered(1, 4.1));
    }
}
