using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a rare monster's modifiers do to its projectiles and areas, and to the player's hits on it (Agents/docs/poe2-damage-order.md,
/// "What a monster's modifiers do"). The numbers are worked out by hand.</summary>
public class MonsterSkillModifiersPoe2Tests
{
    static Poe2Monster Rare(params (string Stat, int Value)[] mods)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test/Brute", 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7);
        return Poe2MonsterRarity.With(new Poe2Monster(variety.Id, 1736, 1, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents)
            { Skills = [new(0x102, 1, 1), new(0x103, 2, 2, SkillStats: Shot)] }, variety,
            new Poe2Monsters.LevelStats(1, 15, 5, 10, 500, 10, 10, LeechResistance: 2000, RareLeechResistance: 2000), new Poe2Monsters.Attack(100, 100, 1000, 7, 21391, 26777)),
            new(MonsterRarity.Rare, [], [], mods.ToDictionary(x => x.Stat, x => x.Value)));
    }

    static InstanceSessionPoe2 World(params (string Stat, int Value)[] mods) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000), monsters: [Rare(mods)], random: new Random(1)) { CombatRules = true };

    static uint Key(string stat) => Poe2SkillStatKeys.ByName[stat];

    static readonly IReadOnlyList<(uint Key, int Value)> Shot = [(Key("virtual_base_number_of_projectiles"), 1), (Key("skill_fires_projectiles"), 1)];

    static int Of(IReadOnlyList<(uint Key, int Value)>? record, string stat) => record!.FirstOrDefault(s => s.Key == Key(stat)).Value;

    // One projectile and 4 more: 5, on the server and by what the record tells the client. A skill whose count is fixed keeps its one.
    [Fact]
    public void Four_additional_projectiles_make_five()
    {
        var one = new Dictionary<string, int> { ["base_number_of_projectiles"] = 1 };
        Assert.Equal(5, Poe2MonsterVolley.Of(one, ["base_is_projectile"], ["Attack", "Projectile"], 2250, 2, useTarget: false)!.WithMore!(4)!.Count);
        Assert.Equal(1, Poe2MonsterVolley.Of(one, ["base_is_projectile", "number_of_projectiles_cannot_be_modified"], ["Attack", "Projectile"], 2250, 2, useTarget: false)!.WithMore!(4)!.Count);

        var skills = Rare(("number_of_additional_projectiles", 4)).Object.Skills!;
        Assert.Null(skills[0].SkillStats);
        var record = skills[1].SkillStats!;
        Assert.Equal(4, Of(record, "unscaled_number_of_additional_projectiles"));
        Assert.Equal(5, Poe2ProjectileCount.Count(n => Of(record, n), Poe2ProjectileCount.ActionKind.Attack));
        Assert.Equal(record.OrderBy(s => s.Key), record);                  // the client searches it in halves
        Assert.Equal(Shot, Rare().Object.Skills![1].SkillStats);
    }

    // 100 % more area is 1.41 times the radius (the client's whole-number root of 20000 is 141): 30 cells become 42.3. A skill with 50 % less
    // area (70 % of the radius) is back at 100 %.
    [Theory]
    [InlineData(0, 30, 42.3)]
    [InlineData(-50, 21, 30)]
    public void Double_the_area_is_1_41_times_the_radius(int own, double before, double after)
    {
        var data = new GeometryAttackData(1, Shape: 1, Origin: 2, From: 2, To: 3, Ahead: 0, Radius: 30, Width: 0, Arc: 0,
            AreaScales: true, LengthScales: false, SizeScales: false);
        var skill = GeometrySkill.Of("Test", data, new Dictionary<string, int> { ["base_skill_area_of_effect_+%"] = own }, [])!;
        Assert.Equal(before, skill.ReachCells, 6);
        Assert.Equal(after, skill.WithMoreArea(100).ReachCells, 6);
        var record = Rare(("rare_monster_mod_area_of_effect_+%_final", 100)).Object.Skills![1].SkillStats!;
        Assert.Equal((100, 41), (Of(record, "total_skill_area_of_effect_+%_including_final"), Of(record, "total_skill_area_of_effect_radius_+%_including_final")));
    }

    // Up to 60 % increased from 7 metres on, none to 3.5, half of it half way: 100, 130, 160. With 50 % increased damage already in its 150,
    // the 60 join that sum: 150 x 210 / 150 = 210, not 240.
    [Theory]
    [InlineData(3.5, 0, 100, 100)]
    [InlineData(5.25, 0, 100, 130)]
    [InlineData(7, 0, 100, 160)]
    [InlineData(12, 0, 100, 160)]
    [InlineData(7, 50, 150, 210)]
    public void Far_shot_grows_with_the_distance(double metres, int increased, int before, int after)
    {
        var s = World(("projectile_damage_+%_max_as_distance_travelled_increases", 60), ("damage_+%", increased));
        var attack = new Poe2Monsters.Attack(before, before, 1000, 7, 1, 1);
        Assert.Equal(after, ((Poe2Monsters.Attack)WornStats.Call(s, "Flown", 0, attack, metres * InstanceSessionPoe2.AreaCells(10))!).MaximumDamage);
        s.MonsterHitModifiers = false;
        Assert.Equal(before, ((Poe2Monsters.Attack)WornStats.Call(s, "Flown", 0, attack, metres * InstanceSessionPoe2.AreaCells(10))!).MaximumDamage);
    }

    // A critical bonus of 250 %, 80 % reduced on this monster: 50 %. A hit of 100 is 150 and not 350.
    [Fact]
    public void Of_Obstruction_takes_most_of_the_critical_bonus()
    {
        Assert.Equal(50, WornStats.Call(World(("base_self_critical_strike_multiplier_-%", 80)), "CriticalBonusOn", 0, 250));
        Assert.Equal(250, WornStats.Call(World(), "CriticalBonusOn", 0, 250));
    }

    // Its level lets 80 % through, the modifier 40 % of that for life and 60 % for mana: 0.32 and 0.48.
    [Fact]
    public void Of_Congealment_leaves_less_to_leech()
    {
        var s = World(("life_leeched_from_-permyriad", 6000), ("mana_leeched_from_-permyriad", 4000));
        Assert.Equal(0.32, (double)WornStats.Call(s, "LeechedFrom", 0, "life", 1.0)!, 9);
        Assert.Equal(0.48, (double)WornStats.Call(s, "LeechedFrom", 0, "mana", 1.0)!, 9);
        Assert.Equal(0.8, (double)WornStats.Call(World(), "LeechedFrom", 0, "life", 1.0)!, 9);
    }
}
