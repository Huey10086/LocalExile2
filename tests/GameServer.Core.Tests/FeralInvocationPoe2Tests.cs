using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Feral Invocation (InstanceSessionPoe2.FeralInvocation.cs).</summary>
public class FeralInvocationPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    const string Feral = "MetaFeralInvocationPlayer";

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Feral)]
    [InlineData(1, 1.0)]
    [InlineData(20, 1.57)]
    public void Feral_Invocation_gathers_one_energy_for_twenty_mana_spent(int level, double generated)
    {
        if (!Ready) return;
        var s = Fight("ArcPlayer", 10, Feral, level, "FuriousSlamPlayer");
        Assert.Equal(60, s.SpiritReserved);
        s.Arrange("mana", 1, "off");
        WornStats.Set(s, "_playerMana", 5000);
        Assert.Equal(0, s.EnergyOf(Slot(1)));
        int cost = s.SkillManaCost(Slot(0));
        for (int k = 0; k < 5; k++) Use(s, Slot(0), 1 + 2.5 * k);
        Assert.True(cost > 10);
        Assert.Equal(5 * cost / 20.0 * generated, s.EnergyOf(Slot(1)), 2);
        for (int k = 5; k < 400 && s.EnergyOf(Slot(1)) < 500; k++) { WornStats.Set(s, "_playerMana", 5000); Use(s, Slot(0), 1 + 2.5 * k); }
        Assert.Equal(500, s.EnergyOf(Slot(1)), 6);
        Use(s, Slot(0), 1100);
        Assert.Equal(500, s.EnergyOf(Slot(1)), 6);                           // no more than that
    }

    // A visage costs an energy each 10 ms of the weapon's attack time over the gem's speed; it attacks once, as the player would.
    [Theory]
    [Trait("Confirms", Feral)]
    [InlineData(1)]
    [InlineData(20)]
    public void Feral_Invocation_makes_a_visage_for_each_share_of_the_energy_and_each_attacks_once(int level)
    {
        if (!Ready) return;
        (List<int> Hits, List<double> At, double Left, double Weapon) Invoked(double energy, string? inside, int x = 215)
        {
            var s = Fight("ArcPlayer", 1, Feral, level, inside, monsters: Still(x, 100_000_000));
            Even(s);
            double weapon = PresetWorldPoe2.Items[Mace].Weapon!.AttackMs;
            if (energy > 0) WornStats.Call(s, "AddEnergy", Slot(1), new Dictionary<string, int> { ["generic_ongoing_trigger_maximum_energy"] = 500 }, energy * 100, 0, 1.0, null);
            s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), x, 200), 1.1);
            s.Handle(Convert.FromHexString("01AC00"), 1.15);
            List<int> hits = [];
            List<double> at = [];
            int was = s.MonsterLife(0);
            for (double t = 1.15; t < 8; t += 1 / 60.0)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < was) { hits.Add(was - s.MonsterLife(0)); at.Add(t); }
                was = s.MonsterLife(0);
            }
            return (hits, at, s.EnergyOf(Slot(1)), weapon);
        }
        // Furious Slam: 30 % less attack speed.
        double one = Invoked(0, "FuriousSlamPlayer").Weapon / 0.7 / 10;
        Assert.InRange(one, 50, 250);
        var none = Invoked(one - 1, "FuriousSlamPlayer");
        Assert.Empty(none.Hits);
        Assert.Equal(one - 1, none.Left, 1);
        var single = Invoked(one + 1, "FuriousSlamPlayer");
        int blow = Assert.Single(single.Hits);
        Assert.Equal(1, single.Left, 1);
        var most = Invoked(500, "FuriousSlamPlayer");
        output.WriteLine($"{one:0.0} energy each; {string.Join(" ", most.Hits)} at {string.Join(" ", most.At.Select(t => t.ToString("0.00")))}");
        Assert.Equal((int)(500 / one), most.Hits.Count);
        Assert.All(most.Hits, h => Assert.InRange(h, blow - 1, blow + 1));
        Assert.All(most.At.Zip(most.At.Skip(1)), p => Assert.InRange(p.Second - p.First, 0.36, 0.44));

        // Furious Slam deals 70 % of the weapon's damage.
        var plain = Fight("ArmourBreakerPlayer", 1, null, 1, monsters: Still(205, 100_000_000));
        Even(plain);
        Assert.InRange(blow / (double)Use(plain, Slot(0), 1), 0.7 / 0.5 - 0.02, 0.7 / 0.5 + 0.02);   // Armour Breaker deals 50 %

        // Only shapeshifting attacks.
        Assert.Empty(Invoked(500, "ArmourBreakerPlayer").Hits);
        Assert.Empty(Invoked(500, null).Hits);
        Assert.NotEmpty(Invoked(500, "RollingMagmaPlayer").Hits);
    }
}
