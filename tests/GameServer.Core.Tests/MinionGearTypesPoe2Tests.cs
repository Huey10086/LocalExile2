using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

public class MinionGearTypesPoe2Tests
{
    const string Ring = "allies_in_presence_non_skill_base_all_damage_%_to_gain_as_chaos";
    const string SacredFlame = "allies_in_presence_damage_%_to_gain_as_fire";
    static object First(InstanceSessionPoe2 s) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
    static DamagePoe2 Added(InstanceSessionPoe2 s, object m) => (DamagePoe2)WornStats.Call(s, "PresenceAttackParts", m, 0.7)!;

    [Theory]
    [InlineData("physical", DamageType.Physical)]
    [InlineData("fire", DamageType.Fire)]
    [InlineData("cold", DamageType.Cold)]
    [InlineData("lightning", DamageType.Lightning)]
    public void A_worn_presence_mod_and_a_second_source_keep_their_type(string type, DamageType expected)
    {
        string low = $"allies_in_presence_attack_minimum_added_{type}_damage", high = $"allies_in_presence_attack_maximum_added_{type}_damage";
        GearPresencePoe2Tests.Raised(s =>
        {
            var m = First(s);
            s.BonusPlayerStats[low] = s.BonusPlayerStats[high] = 5;
            Assert.Equal(DamagePoe2.Of(expected, 15), Added(s, m));
            m.GetType().GetField("Casts")!.SetValue(m, true);
            Assert.Equal(default, Added(s, m));
            m.GetType().GetField("Casts")!.SetValue(m, false);
            s.BonusPlayerStats["presence_area_+%"] = -100;
            Assert.Equal(default, Added(s, m));
        }, (low, 10), (high, 10));
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 200)]
    [InlineData(50, 0, 0, 0, 150)]
    [InlineData(50, 0, 100, 0, 300)]
    [InlineData(50, 0, 0, 20, 170)]
    [InlineData(0, 50, 0, 0, 200)]
    public void A_skeletons_elemental_addition_meets_resistance_and_is_not_base_physical(int fire, int chaos, int increase, int physicalGain, int expected)
    {
        if (!Ready) return;
        var s = World(fire, chaos);
        s.BonusPlayerStats["allies_in_presence_attack_minimum_added_fire_damage"] = 100;
        s.BonusPlayerStats["allies_in_presence_attack_maximum_added_fire_damage"] = 100;
        s.BonusPlayerStats["minion_damage_+%"] = increase;
        s.BonusPlayerStats["minion_physical_damage_%_to_gain_as_lightning"] = physicalGain;
        Assert.Equal(expected, Hit(s));
    }

    [Theory]
    [InlineData(0, 0, 150)]
    [InlineData(0, 60, 135)]
    [InlineData(40, 0, 140)]
    [InlineData(40, 60, 125)]
    public void Evergrasping_Ring_and_Sacred_Flame_gain_from_the_same_hit(int fire, int chaos, int expected)
    {
        if (!Ready) return;
        var s = World(fire, chaos);
        s.BonusPlayerStats[Ring] = 25;
        s.BonusPlayerStats[SacredFlame] = 25;
        Assert.Equal(expected, Hit(s));
    }

    static InstanceSessionPoe2 World(int fire, int chaos)
    {
        int[][][] Resistance(int value) => [[[0, value]], [[0, value]], [[0, value]], [[0, value]]];
        var target = Still(236, 200, 1_000_000, level: 1);
        var row = new Poe2MonsterResistances.Row([Resistance(fire), Resistance(0), Resistance(0), Resistance(chaos)]);
        target = target with { Variety = new(target.VarietyId, target.Row, [.. MonsterObjectPoe2.BaseComponents], ArmourRatio: 0) { ResistanceRows = [row] } };
        var s = Fight("SummonSkeletalWarriorsPlayer", 1, [target], CharacterClass.Witch, []);
        (s.BonusSpirit, s.CombatRules, s.MonsterCriticals) = (2000, true, false);
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        Run(s, 0.1, 0.7);
        Assert.Equal(fire, s.MonsterResistance(0, Poe2DamageType.Fire, 0.7));
        Assert.Equal(chaos, s.MonsterResistance(0, Poe2DamageType.Chaos, 0.7));
        return s;
    }

    static int Hit(InstanceSessionPoe2 s)
    {
        int before = s.MonsterLife(0);
        WornStats.Call(s, "MinionDamagesMonster", First(s), 0, 100, 0.7);
        return before - s.MonsterLife(0);
    }
}
