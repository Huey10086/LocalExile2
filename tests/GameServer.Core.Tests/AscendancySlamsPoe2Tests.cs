using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Titan's slam nodes and the Warbringer's Anvil's Weight in play, each against the same uses without the node.</summary>
public class AscendancySlamsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const uint Many = 100_000_000;

    // Every roll in the middle of its range, so that two slams deal the same.
    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static readonly string Mace = !Ready ? "" : PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static InstanceSessionPoe2 World(int[] nodes, int armour, params (int X, int Y)[] monsters)
    {
        uint slam = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Leap Slam").Hash;
        var s = PresetWorldPoe2.WithTree(CharacterClass.Warrior, nodes, 90, [new SavedGem(slam, 20, 0)], [.. monsters.Select(m => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) })]);
        s.CombatRules = true;
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        Assert.True(s.Arrange("wear", 0.01, Mace).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    // What each monster loses, and when, after one Leap Slam from (200, 200) to (212, 200).
    static List<(double At, int Damage)>[] Slam(InstanceSessionPoe2 s, double at, int count)
    {
        s.Walk.Place(200, 200, at);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 12, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
        var all = Enumerable.Range(0, count).Select(_ => new List<(double, int)>()).ToArray();
        for (double t = at + 0.02; t < at + 4.9; t += 0.005)
        {
            var before = Enumerable.Range(0, count).Select(s.MonsterLife).ToArray();
            s.Tick(t);
            for (int i = 0; i < count; i++) if (s.MonsterLife(i) != before[i]) all[i].Add((t, before[i] - s.MonsterLife(i)));
        }
        return all;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Earthbreaker_gives_the_slams_the_client_rolls_an_aftershock()
    {
        if (!Ready) return;
        var (plain, s) = (World([], 0, (212, 200)), World([42275], 0, (212, 200)));
        Assert.Contains(s.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).SkillStats!, x => x == (InstanceGemsPoe2.AftershockChanceStat, 35));
        int came = 0;
        for (int n = 1; n <= 12; n++)
        {
            double t = n * 5;
            var one = Assert.Single(Slam(plain, t, 1)[0]);
            var hits = Slam(s, t, 1)[0];
            bool rolled = InstanceSessionPoe2.Aftershocks(35, InstanceSessionPoe2.ActionSequence(n), s.PlayerId) == 1;
            Assert.Equal(rolled ? 2 : 1, hits.Count);
            Assert.All(hits, h => Assert.Equal(one.Damage, h.Damage));
            if (rolled) came++;
        }
        Assert.InRange(came, 2, 10);     // both were seen
    }

    [Fact]
    public void Ancestral_Empowerment_boosts_every_second_slam()
    {
        if (!Ready) return;
        var (plain, s) = (World([], 0, (212, 200)), World([3762], 0, (212, 200)));
        for (int n = 1; n <= 6; n++)
        {
            double one = Slam(plain, n * 5, 1)[0].Single().Damage, with = Slam(s, n * 5, 1)[0].Single().Damage;
            Assert.Equal(n % 2 == 0 ? 1.3 : 1, with / one, 0.01);        // "30% more damage" (KeywordPopups AncestralBoost)
        }
    }

    // "Boosted skills are considered Empowered" (KeywordPopups Boosted): 15 % more of the boosted slam alone, from a node for Empowered
    // Attacks (21982) as from one for Boosted Skills (40321).
    [Theory]
    [InlineData(21982)]
    [InlineData(40321)]
    public void A_boosted_slam_is_an_empowered_one(int node)
    {
        if (!Ready) return;
        var (plain, s) = (World([3762], 0, (212, 200)), World([3762, node], 0, (212, 200)));
        for (int n = 1; n <= 4; n++)
        {
            double one = Slam(plain, n * 5, 1)[0].Single().Damage, with = Slam(s, n * 5, 1)[0].Single().Damage;
            Assert.Equal(n % 2 == 0 ? 1.15 : 1, with / one, 0.01);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Mountain_Splitter_gives_every_third_slam_three_aftershocks_to_each_side()
    {
        if (!Ready) return;
        // Their middles: 30 degrees to a side, 0.8 of the slam's width further each time, 0.85 s apart.
        double radius = InstanceSessionPoe2.AreaCells(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Leap Slam").At(20)!.Combat!.Hits[0].Radius);
        (int X, int Y) At(int step, int side) => (212 + (int)Math.Round(Math.Cos(side * Math.PI / 6) * step * 1.6 * radius), 200 + (int)Math.Round(Math.Sin(side * Math.PI / 6) * step * 1.6 * radius));
        (int, int)[] places = [(212, 200), At(1, 1), At(2, 1), At(3, 1), At(1, -1), At(2, -1), At(3, -1)];
        var (plain, s) = (World([], 0, places), World([59540], 0, places));
        for (int n = 1; n <= 6; n++)
        {
            var one = Slam(plain, n * 5, 7);
            var with = Slam(s, n * 5, 7);
            Assert.All(one.Skip(1), Assert.Empty);
            var hit = with[0][0];
            Assert.Equal(one[0].Single().Damage, hit.Damage);
            if (n % 3 != 0) { Assert.Single(with[0]); Assert.All(with.Skip(1), Assert.Empty); continue; }
            for (int side = 0; side < 2; side++)
                for (int step = 1; step <= 3; step++)
                    Assert.Contains(with[side * 3 + step], h => h.Damage == hit.Damage && Math.Abs(h.At - hit.At - 0.85 * step) < 0.011);
        }
    }

    [Fact]
    public void Anvils_Weight_breaks_armour_by_a_tenth_of_the_damage()
    {
        if (!Ready) return;
        double Broken(int[] nodes, out double dealt)
        {
            var s = World(nodes, 1_000_000, (212, 200));
            double before = s.MonsterArmour(0, 0.1);
            s.BonusPlayerStats["attack_minimum_added_fire_damage"] = s.BonusPlayerStats["attack_maximum_added_fire_damage"] = 50_000;
            WornStats.Call(s, "ForgetCombatStats");
            dealt = Slam(s, 1, 1)[0].First().Damage;
            return before - s.MonsterArmour(0, 5.9);
        }
        Assert.Equal(0, Broken([], out _));
        double broken = Broken([58704], out double hit);
        // Three times on a normal monster (ArmourBreakOf).
        Assert.True(hit > 1000);
        Assert.Equal(3 * (int)(hit / 10), broken, 3.0);
    }
}
