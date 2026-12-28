using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the Master at Arms' youths trigger (InstanceSessionPoe2.SandDisks.cs), each in play with the node and without it.</summary>
public class YouthSkillsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const int Styles = 30726, Blackguard = 19496, Slumborn = 52303, Maraketh = 37, Many = 100_000_000;

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static InstanceSessionPoe2 World(int level, int[] nodes, params (int X, int Y)[] monsters)
    {
        uint slam = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Leap Slam").Hash;
        int[] tree = [Poe2Passives.EncodeAscendancy(1), .. nodes.Length == 0 ? [] : new[] { Poe2Passives.Encode(Styles, (ushort)nodes[0]) }, .. nodes.Skip(1)];
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, tree, level, [new SavedGem(slam, 20, 0)], [.. monsters.Select(m => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        (s.CombatRules, s.StunBar) = (true, true);
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 5000;   // or the rounding shows
        Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(5)).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    static List<(double At, int Damage)> Watch(InstanceSessionPoe2 s, double from, double to)
    {
        var all = new List<(double, int)>();
        for (double t = from; t < to; t += 0.005)
        {
            int before = s.MonsterLife(0);
            s.Tick(t);
            if (s.MonsterLife(0) != before) all.Add((t, before - s.MonsterLife(0)));
        }
        return all;
    }

    static void HeavyStun(InstanceSessionPoe2 s, double t) => _ = ((IEnumerable<byte[]>)WornStats.Call(s, "StunMonster", 0, 2_000_000_000, 0, t)!).ToList();

    [Fact]
    public void Blackguard_Training_raises_blades_where_a_slam_lands()
    {
        if (!Ready) return;
        List<(int X, int Y)> Blades(InstanceSessionPoe2 s, double at)
        {
            s.Walk.Place(200, 200, at);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 12, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            for (double t = at + 0.02; t < at + 3; t += 0.01) s.Tick(t);
            return [.. s.BuriedBlades];
        }
        Assert.Empty(Blades(World(90, [], (212, 200)), 1));
        var with = World(90, [Blackguard], (212, 200));
        var first = Blades(with, 1);
        Assert.InRange(first.Count, 1, 5);
        Assert.Equal((212, 200), first[0]);
        Assert.InRange(Blades(with, 5).Count, first.Count, 2 * first.Count);
        for (double t = 8; t < 16.1; t += 0.05) with.Tick(t);
        Assert.Empty(with.BuriedBlades);   // each stands 8 seconds
    }

    // "a Blade eruption per 2.5 square metres of Slam area, up to 5 Blades": Leap Slam's 2.5 metres are 19.6 square metres.
    [Theory]
    [InlineData(-70, 2)]
    [InlineData(-50, 3)]
    [InlineData(0, 5)]
    public void Blackguard_Training_raises_a_blade_for_each_two_and_a_half_square_metres(int area, int blades)
    {
        if (!Ready) return;
        var s = World(90, [Blackguard], (212, 200));
        s.BonusPlayerStats["base_skill_area_of_effect_+%"] = area;
        s.Walk.Place(200, 200, 1);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 12, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.01);
        for (double t = 1.02; t < 4; t += 0.01) s.Tick(t);
        Assert.Equal(blades, s.BuriedBlades.Count);
    }

    [Theory]
    [InlineData(1, 0.20)]
    [InlineData(90, 0.58)]
    public void Sand_of_the_Dunes_spins_a_disk_where_an_enemy_is_heavy_stunned(int level, double multiplier)
    {
        if (!Ready) return;
        var without = World(level, [], (212, 200));
        HeavyStun(without, 1);
        without.Tick(1.01);
        Assert.Empty(without.SandDisks(1.01));

        var s = World(level, [Slumborn], (212, 200));
        HeavyStun(s, 1);
        var hits = Watch(s, 1.001, 3.5);
        Assert.Equal(10, hits.Count);   // at once and every 150 ms for 1.4 seconds
        Assert.InRange(hits[^1].At - hits[0].At, 1.34, 1.36);
        Assert.Empty(s.SandDisks(3.5));

        // The weapon's own blow, on the same monster.
        s.Walk.Place(206, 200, 4);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 212, 200), 4);
        s.Handle(Convert.FromHexString("01AC00"), 4.01);
        var blow = Watch(s, 4.02, 7)[0].Damage;
        Assert.Equal(blow * multiplier, hits[0].Damage, blow * 0.02 + 1);
    }

    // Its radius is cut to whole tenths of a metre: 15, 19 (19.8) and 23 (23.7).
    [Fact]
    public void A_sand_disk_grows_to_two_and_a_half_times_its_area()
    {
        if (!Ready) return;
        var s = World(90, [Slumborn], (212, 200));
        HeavyStun(s, 1);
        s.Tick(1);
        double start = s.SandDisks(1)[0].Radius;
        Assert.Equal(19 / 15.0, s.SandDisks(1.7)[0].Radius / start, 0.001);
        Assert.Equal(23 / 15.0, s.SandDisks(2.4)[0].Radius / start, 0.001);
    }

    [Fact]
    public void Maraketh_Artefacts_makes_sand_disks_inflict_wind_blades()
    {
        if (!Ready) return;
        var plain = World(90, [Slumborn], (212, 200));
        var with = World(90, [Slumborn, Maraketh], (212, 200));
        plain.BonusPlayerStats["strength_+%"] = 15;   // the node's other part
        foreach (var s in new[] { plain, with }) HeavyStun(s, 1);
        var (a, b) = (Watch(plain, 1.001, 2.5), Watch(with, 1.001, 2.5));
        Assert.Equal((0, 10), (plain.MonsterWindBlades(0).Count, with.MonsterWindBlades(0).Count));
        Assert.Equal(10, b.Count);
        Assert.Equal(a.Sum(h => h.Damage), b.Sum(h => h.Damage), 20.0);

        // Two seconds after the last of them, one after another, a fifth of each hit.
        Assert.Empty(Watch(plain, 2.5, 6));
        var blades = Watch(with, 2.5, 6);
        Assert.Equal(10, blades.Count);
        Assert.InRange(blades[0].At - b[^1].At, 1.99, 2.02);
        Assert.InRange(blades[1].At - blades[0].At, 0.12, 0.14);
        Assert.Equal(b.Sum(h => h.Damage) * 0.2, blades.Sum(h => h.Damage), b.Sum(h => h.Damage) * 0.01);
        Assert.Empty(with.MonsterWindBlades(0));
    }

    [Fact]
    public void Maraketh_Artefacts_lets_cold_damage_ignite_as_fire_does()
    {
        if (!Ready) return;
        double Ignite(Poe2DamageType type, params int[] nodes)
        {
            var s = World(90, [Slumborn, .. nodes], (212, 200));
            WornStats.Set(s, "_random", new Lucky());
            Func<string, int> none = _ => 0;
            Func<string, bool> no = _ => false;
            ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", InstanceGemsPoe2.GemSkillId(0), none, no,
                WornStats.Call(s, "GemModifiers", InstanceGemsPoe2.GemSkillId(0)), 0, new List<(Poe2DamageType, int)> { (type, 100_000) }, 1.0, true)!).Count();
            return s.MonsterSpellDot(0);
        }
        double fire = Ignite(Poe2DamageType.Fire);
        Assert.True(fire > 0);
        Assert.Equal(0, Ignite(Poe2DamageType.Cold));
        Assert.Equal(fire, Ignite(Poe2DamageType.Cold, Maraketh), 0.001);
        Assert.Equal(fire, Ignite(Poe2DamageType.Fire, Maraketh), 0.001);
    }

    sealed class Lucky() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => 0;
        public override double NextDouble() => 0;
    }

    const int Consideration = 18262;

    static InstanceSessionPoe2 Duelist(string skill, int[] nodes, IEnumerable<(int X, int Y)> at)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == skill);
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, [Poe2Passives.EncodeAscendancy(1), .. nodes], 90, [new SavedGem(gem.Hash, 20, 0)], [.. at.Select(m => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        (s.CombatRules, s.CombatRandom) = (true, new Middle());
        s.BonusPlayerStats["base_spirit"] = 200;
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["global_always_hit"] = 1;
        Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(gem.Weapons is { Count: > 0 } w ? w[0] : 5)).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    [Theory]
    [InlineData("Earthrend")]
    [InlineData("Storm Wave")]
    public void Consideration_makes_fissures_branch_once_more(string skill)
    {
        if (!Ready) return;
        (int Ahead, int[] Aside) Struck(params int[] nodes)
        {
            // Along the way ahead, and in a row to either side of it that the fissure itself does not reach: the client rolls the side
            // a branch leaves to from the action's sequence (0x141c24d50).
            var s = Duelist(skill, nodes, Enumerable.Range(1, 8).Select(k => (200 + 4 * k, 200)).Concat(new[] { 218, 182 }.SelectMany(y => Enumerable.Range(0, 14).Select(k => (206 + 4 * k, y)))));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            for (double t = 1.02; t < 4; t += 0.01) s.Tick(t);
            return (Enumerable.Range(0, 8).Count(i => s.MonsterLife(i) < Many), [.. new[] { 8, 22 }.Select(first => Enumerable.Range(first, 14).Count(i => s.MonsterLife(i) < Many))]);
        }
        var (plain, with) = (Struck(), Struck(Consideration));
        Assert.True(plain.Ahead > 0);
        Assert.Equal([0, 0], plain.Aside);
        Assert.Equal(plain.Ahead, with.Ahead);
        Assert.Single(with.Aside, struck => struck > 0);   // one branch, to one side
    }

    [Fact]
    public void Consideration_gives_block_and_spirit()
    {
        if (!Ready) return;
        var (plain, with) = (Duelist("Earthrend", [], []), Duelist("Earthrend", [Consideration], []));
        Assert.Equal(plain.PlayerBlockChance(0.2) + 15, with.PlayerBlockChance(0.2));
        Assert.Equal(plain.SpiritMaximum * 1.1, with.SpiritMaximum, 1.0);
    }
}
