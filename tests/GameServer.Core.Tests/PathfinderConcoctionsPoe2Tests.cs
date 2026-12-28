using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Pathfinder's five Concoctions, granted by their nodes and thrown in play: the charges they take of the mana flask and
/// what each does beside its explosion (InstanceSessionPoe2.Concoctions.cs).</summary>
public class PathfinderConcoctionsPoe2Tests
{
    const int Explosive = 38004, Shattering = 18940, Fulminating = 56618, Acidic = 58379, Bleeding = 9710;
    const ushort Brew = 57141;      // Brew Concoction, whose choices they are
    static readonly uint Granted = InstanceGemsPoe2.GemSkillId(InstanceGemsPoe2.FirstAscendancySlot);
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    // Every roll is this one.
    sealed class Rolls(double roll) : SteadyRandom
    {
        public override double NextDouble() => roll;
        public override int Next(int b) => (int)(roll * b);
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
    }

    static Poe2Monster Still(int x, uint life = 100_000_000) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 0, 0, 0, 0, 0, 0) };

    static InstanceSessionPoe2 World(int node, double roll = 0.999, bool flask = true, bool mana = true, params Poe2Monster[] monsters)
    {
        var pick = PresetWorldPoe2.PassiveTree.Ascendancies.First(a => a.Row == PresetWorldPoe2.PassiveTree.Find(Brew)!.Ascendancy);
        var @class = Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character);
        var s = PresetWorldPoe2.WithTree(@class, [Poe2Passives.Encode(Brew, (ushort)node), Poe2Passives.EncodeAscendancy((byte)pick.ClassNo)], 90, [], monsters.Length > 0 ? monsters : [Still(205)],
            flask ? [new SavedItem(12, 1, 0, PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskMana1"].Hash, 1)] : []);
        (s.CombatRules, s.PlayerAilments, s.PlayerClips) = (true, true, PresetWorldPoe2.Clips);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.Arrange("mana", 0.01, mana ? "on" : "off");
        s.CombatRandom = new Rolls(0.5);
        WornStats.Set(s, "_random", new Rolls(roll));
        s.AilmentRandom = new Rolls(0.5);
        Run(s, 0.1, 1);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    // One throw at the first monster, until it has landed; what it did to the first monster at once.
    static int Throw(InstanceSessionPoe2 s, double at, double until)
    {
        int before = s.MonsterLife(0), hit = 0;
        s.Handle(PresetWorldPoe2.UseOn(Granted, s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        for (double t = at + 0.1; t < until; t += 1 / 30.0)
        {
            s.Tick(t);
            if (hit == 0) hit = before - s.MonsterLife(0);
        }
        return hit;
    }

    static int Charges(InstanceSessionPoe2 s) => s.Flasks.Single(f => f.X == 1).Item.Charges;

    [Theory]
    [InlineData(Explosive)]
    [InlineData(Shattering)]
    [InlineData(Fulminating)]
    [InlineData(Acidic)]
    [InlineData(Bleeding)]
    public void A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without(int node)
    {
        if (!Ready) return;
        var s = World(node, mana: false);
        int full = Charges(s);
        Assert.True(Throw(s, 1, 3) > 0);
        Assert.Equal(full - 5, Charges(s));
        for (int k = 1; k < full / 5; k++) Assert.True(Throw(s, 1 + 3 * k, 3 + 3 * k) > 0, $"throw {k}");
        Assert.Equal(full % 5, Charges(s));
        Run(s, 3 * (full / 5), 99);      // what still bleeds ends
        Assert.Equal(0, Throw(s, 100, 102));
        Assert.Equal(0, Throw(World(node, flask: false, mana: false), 1, 3));
    }

    [Fact]
    public void Shattering_Concoction_exposes_what_it_hits_to_every_element()
    {
        if (!Ready) return;
        Poe2DamageType[] elements = [Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning];
        // The radius of 18 units is 16.6 cells: the third monster is out of it.
        var s = World(Shattering, monsters: [Still(205), Still(215), Still(235)]);
        Throw(s, 1, 2.5);
        foreach (var e in elements) Assert.Equal((30, 30, 0), (s.MonsterExposure(0, e, 2.5), s.MonsterExposure(1, e, 2.5), s.MonsterExposure(2, e, 2.5)));
        Assert.Equal(0, s.MonsterExposure(0, Poe2DamageType.Fire, 7));
        var other = World(Fulminating);
        Throw(other, 1, 2.5);
        Assert.Equal(0, other.MonsterExposure(0, Poe2DamageType.Fire, 2.5));
    }

    // The highest roll at which a throw still does it. The roll is the damage's too: what is expected is of the hit at that roll.
    static double Chance(Func<double, bool> does)
    {
        double low = 0, high = 1;
        for (int k = 0; k < 12; k++) { double middle = (low + high) / 2; if (does(middle)) low = middle; else high = middle; }
        return low;
    }

    static double Threshold(InstanceSessionPoe2 s) => s.MonsterAilmentThreshold(0);

    // A life at which `share` of the ailment threshold is what a throw deals.
    static uint LifeFor(int node, double share)
    {
        var s = World(node);
        double ofLife = Threshold(s) / s.MonsterLife(0);
        int hit = Throw(s, 1, 2.5);
        return (uint)(hit / share / ofLife);
    }

    [Fact]
    public void Fulminating_Concoction_has_three_times_the_chance_to_shock_and_half_more_shock()
    {
        if (!Ready) return;
        uint life = LifeFor(Fulminating, 0.5);
        double chance = Chance(roll => { var s = World(Fulminating, roll, monsters: Still(205, life)); Throw(s, 1, 2.5); return s.MonsterShockFactor(0, 2.5) > 1; });
        Assert.Equal(3 * 0.25 * Throw(World(Fulminating, chance), 1, 2.5) / Threshold(World(Fulminating, monsters: Still(205, life))), chance, 0.002);
        var shocked = World(Fulminating, 0, monsters: Still(205, life));
        Throw(shocked, 1, 2.5);
        Assert.Equal(1.3, shocked.MonsterShockFactor(0, 2.5), 6);
    }

    [Fact]
    public void Explosive_Concoction_has_twice_the_chance_to_ignite_and_throws_at_four_ignited_enemies()
    {
        if (!Ready) return;
        uint life = LifeFor(Explosive, 0.5);
        double chance = Chance(roll => { var s = World(Explosive, roll, monsters: Still(205, life)); Throw(s, 1, 2.5); return s.HasBuff(s.MonsterId(0), "ignited", 2.5); });
        Assert.Equal(2 * 0.20 * Throw(World(Explosive, chance), 1, 2.5) / Threshold(World(Explosive, monsters: Still(205, life))), chance, 0.002);

        // The explosion's 20 units are 18.4 cells, a smaller flask's 14 are 12.9: the second monster stands beyond both of the first.
        int[] Lost(params int[] ignited)
        {
            var s = World(Explosive, monsters: [Still(205), Still(230)]);
            Run(s, 1, 1.1);
            foreach (int i in ignited) foreach (var _ in s.ApplyBuff(s.MonsterId(i), "ignited", 5, 1.1)) { }
            int[] before = [s.MonsterLife(0), s.MonsterLife(1)];
            Throw(s, 1.1, 3);
            return [before[0] - s.MonsterLife(0), before[1] - s.MonsterLife(1)];
        }
        var (none, far, both) = (Lost(), Lost(1), Lost(0, 1));
        Assert.True(none[0] > 0);
        Assert.Equal(0, none[1]);
        Assert.Equal(none[0], far[0]);
        // Of the attack damage: 408 % the explosion, 327 % a smaller flask (BaseMultiplier 30800 and 22700 over 100 %).
        Assert.Equal(none[0] * 327.0 / 408, far[1], none[0] * 0.01);
        Assert.Equal(none[0] * (1 + 327.0 / 408), both[0], none[0] * 0.01);
        // At most four, one each.
        var crowd = World(Explosive, monsters: [Still(205), .. Enumerable.Range(0, 5).Select(k => Still(224 + k))]);
        Run(crowd, 1, 1.1);
        for (int i = 1; i < 6; i++) foreach (var _ in crowd.ApplyBuff(crowd.MonsterId(i), "ignited", 5, 1.1)) { }
        int full = crowd.MonsterLife(3);
        Throw(crowd, 1.1, 3);
        Assert.Equal(4 * none[0] * 327.0 / 408, full - crowd.MonsterLife(3), none[0] * 0.02);
    }

    [Fact]
    public void Bleeding_Concoction_always_bleeds_and_aggravates_it()
    {
        if (!Ready) return;
        // One attack after the other: a standing target bleeds at the rate of a moving one.
        double Rate(int node, int own)
        {
            var s = World(node);
            if (own > 0) s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = own;
            int hit = Throw(s, 1, 2.5), before = s.MonsterLife(0);
            Run(s, 2.5, 4.5);
            return (before - s.MonsterLife(0)) / 2.0 / hit;
        }
        double plain = Poe2AilmentConstants.BleedingPercentPerMinute / 6000.0;
        Assert.Equal(2 * plain, Rate(Bleeding, 0), 0.004);
        Assert.Equal(plain, Rate(Acidic, 100), 0.004);      // the same bleeding of another concoction is not aggravated
        Assert.Equal(0, Rate(Acidic, 0), 0.0001);
    }

    [Fact]
    public void Acidic_Concoction_makes_necrotic_poison_and_a_cloud_of_the_poisons_it_finds()
    {
        if (!Ready) return;
        // The poisons are put on at 1 for two seconds.
        (InstanceSessionPoe2 S, double Radius, double At) Thrown(int poisons, double rate = 1000)
        {
            var s = World(Acidic);
            for (int k = 0; k < poisons; k++)
            {
                s.PoisonMonster(0, rate, 2, 1);
                var dots = ((System.Collections.IEnumerable)WornStats.Get(s, "_spellDots")!).Cast<object>().ToList();
                dots[^1].GetType().GetField("Key")!.SetValue(dots[^1], $"poison:{9 - k}");      // beside the next one
            }
            Assert.Equal(poisons > 0, s.HasBuff(s.MonsterId(0), "poison", 1));
            s.Handle(PresetWorldPoe2.UseOn(Granted, s.MonsterId(0), 205, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.1);
            double at = 1.1;
            for (; at < 2.6 && s.GasClouds(at).Count == 0; at += 1 / 60.0) s.Tick(at);
            return (s, s.GasClouds(at).Select(c => c.Radius).FirstOrDefault(), at);
        }
        var none = Thrown(0);
        Assert.Equal(0, none.Radius);
        Assert.True(none.S.MonsterLife(0) < 100_000_000, "it does not hit");
        var (one, two) = (Thrown(1), Thrown(2));
        // 15 units with √1.3 and √1.6 (1.14 and 1.26 as the client cuts them): 17 and 18 units.
        Assert.Equal(17.0 / 18, one.Radius / two.Radius, 0.01);
        Assert.Equal((false, true), (two.S.HasBuff(two.S.MonsterId(0), "poison", two.At), two.S.HasBuff(two.S.MonsterId(0), InstanceSessionPoe2.GasPoisonBuff, two.At)));
        // The poison found keeps its rate and gets its two seconds anew from the hit.
        int LifeAfter(double rate) { var (s, _, at) = Thrown(1, rate); Run(s, at, 9); return s.MonsterLife(0); }
        Assert.Equal(20_000 * (one.At - 1 + 2), LifeAfter(1000) - LifeAfter(21_000), 1_500.0);
    }
}
