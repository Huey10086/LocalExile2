using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Core.Accounts;

namespace GameServer.Core.Tests;

/// <summary>The player's own stats in its hits' ailments and stun, its thorns, its freeze threshold and its shield's
/// movement speed (<see cref="Poe2HitStats"/>, InstanceSessionPoe2.HitStats.cs).</summary>
public class HitStatsPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/IceZombie";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static Func<string, int> Stats(params (string Id, int Value)[] stats) => id => stats.Where(s => s.Id == id).Sum(s => s.Value);

    [Fact]
    public void An_ailments_chance_adds_its_own_the_general_and_the_elemental_increase()
    {
        var s = Stats(("shock_chance_+%", 30), ("ignite_chance_+%", 7), ("ailment_chance_+%", 20), ("projectile_ailment_chance_+%", 5),
            ("elemental_ailment_chance_+%", 3), ("hit_damage_freeze_multiplier_+%", 11), ("bleed_chance_+%", 2));
        Assert.Equal(58, Poe2HitStats.AilmentIncrease(AilmentPoe2.Shock, s, projectile: true));
        Assert.Equal(53, Poe2HitStats.AilmentIncrease(AilmentPoe2.Shock, s, projectile: false));
        Assert.Equal(30, Poe2HitStats.AilmentIncrease(AilmentPoe2.Ignite, s, projectile: false));
        Assert.Equal(14, Poe2HitStats.AilmentIncrease(AilmentPoe2.Freeze, s, projectile: true));
        Assert.Equal(22, Poe2HitStats.AilmentIncrease(AilmentPoe2.Bleed, s, projectile: false));
        Assert.Equal(25, Poe2HitStats.AilmentIncrease(AilmentPoe2.Poison, s, projectile: true));
        Assert.Equal(0, Poe2HitStats.AilmentIncrease(AilmentPoe2.Chill, s, projectile: true));
    }

    [Fact]
    public void The_ailments_last_longer_by_the_stats_they_share()
    {
        var s = Stats(("ignite_shock_chill_duration_+%", 15), ("base_elemental_status_ailment_duration_+%", 10), ("base_all_ailment_duration_+%", 5),
            ("lightning_ailment_duration_+%", 4), ("status_ailments_you_inflict_duration_+%_with_bows", 2), ("damaging_ailment_duration_+%", 9));
        Assert.Equal(36, Poe2HitStats.DurationIncrease(AilmentPoe2.Shock, s, bow: true));
        Assert.Equal(39, Poe2HitStats.DurationIncrease(AilmentPoe2.Ignite, s, bow: false));
        Assert.Equal(30, Poe2HitStats.DurationIncrease(AilmentPoe2.Chill, s, bow: false));
        Assert.Equal(17, Poe2HitStats.DurationIncrease(AilmentPoe2.Freeze, s, bow: true));   // virtual_freeze_duration_+% (0x142785360): not the ignite, shock and chill one
        // Added to the supports' own increase, not multiplied.
        var mods = new SkillModifiers();
        mods.AilmentDurationIncrease[AilmentPoe2.Shock] = 14;
        Assert.Equal(1.5, mods.AilmentDurationOf(AilmentPoe2.Shock, 36), 6);
    }

    [Fact]
    public void The_freeze_threshold_grows_with_its_stats()
    {
        var s = new Dictionary<string, int> { ["freeze_threshold_+%"] = 20, ["ailment_threshold_+%"] = 30, ["add_%_maximum_energy_shield_to_freeze_threshold"] = 50 };
        Assert.Equal((1000 + 100) * 1.5, Poe2HitStats.FreezeThreshold(s, 1000, 0, 200, chilled: false), 6);
        Assert.Equal(1000, Poe2HitStats.FreezeThreshold(new Dictionary<string, int>(), 1000, 50, 200, chilled: true), 6);
    }

    [Fact]
    public void Thorns_are_a_hit_that_no_attack_increase_raises()
    {
        var bag = new Dictionary<string, int>
        {
            ["thorns_minimum_base_physical_damage"] = 24, ["thorns_maximum_base_physical_damage"] = 50,
            ["damage_+%"] = 20, ["physical_damage_+%"] = 50, ["thorns_damage_+%"] = 30, ["attack_damage_+%"] = 100, ["attack_physical_damage_+%"] = 100,
        };
        Assert.True(Poe2HitStats.HasThorns(bag));
        Assert.Equal((48, 100), Poe2HitStats.Thorns(bag, "physical"));
        Assert.Equal((0, 0), Poe2HitStats.Thorns(bag, "fire"));
        bag["non_skill_base_physical_damage_%_to_gain_as_fire"] = 50;
        // Damage gained as fire takes the increases of fire, not of physical: 12 and 25 x 1.5.
        Assert.Equal((18, 38), Poe2HitStats.Thorns(bag, "fire"));
        Assert.False(Poe2HitStats.HasThorns(new Dictionary<string, int> { ["global_maximum_added_fire_damage"] = 5 }));
    }

    [Fact]
    public void A_part_of_the_physical_damage_is_taken_as_one_random_element()
    {
        var random = new Random(3);
        var seen = new HashSet<Poe2DamageType>();
        for (int k = 0; k < 40; k++)
        {
            var parts = InstanceSessionPoe2.TakenAsRandomElement([(Poe2DamageType.Physical, 100), (Poe2DamageType.Fire, 10)], 5, random);
            Assert.Equal(110, parts.Sum(p => p.Amount));
            Assert.Equal(95, parts.Single(p => p.Type == Poe2DamageType.Physical).Amount);
            seen.Add(parts.Last().Type);
        }
        Assert.Equal([Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning], seen.Order());
        Assert.Single(InstanceSessionPoe2.TakenAsRandomElement([(Poe2DamageType.Physical, 100)], 0, random));
    }

    static InstanceSessionPoe2 Fight(bool ranged, uint shield = 0, params (string Id, int Value)[] stats)
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000,
            MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777);
        var zombie = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents), variety, null, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500, EnergyShield: shield,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [zombie], random: new Random(1));
        foreach (var (id, value) in stats) session.BonusPlayerStats[id] = value;
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Fact]
    public void A_melee_hit_is_answered_with_thorns()
    {
        var s = Fight(false, 0, ("thorns_minimum_base_physical_damage", 100), ("thorns_maximum_base_physical_damage", 100));
        for (double t = 0; t < 4; t += 0.05) s.Tick(t);
        Assert.True(s.PlayerLife < 500);
        int hits = (1000 - s.MonsterLife(0)) / 100;
        Assert.True(hits > 0);
        Assert.Equal(1000 - 100 * hits, s.MonsterLife(0));
        var off = Fight(false, 0, ("thorns_minimum_base_physical_damage", 100), ("thorns_maximum_base_physical_damage", 100));
        off.HitStats = false;
        for (double t = 0; t < 4; t += 0.05) off.Tick(t);
        Assert.Equal(1000, off.MonsterLife(0));
    }
}
