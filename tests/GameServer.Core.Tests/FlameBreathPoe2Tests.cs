using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Flame Breath as a jet that burns while it is held (InstanceSessionPoe2.FlameBreath.cs). The player stands at (200, 200).</summary>
public class FlameBreathPoe2Tests
{
    const string Breath = "WyvernFlameBreathPlayer";
    const int Much = 2_000_000_000;

    static InstanceSessionPoe2 World(int rage, params Poe2Monster[] monsters)
    {
        var s = Fight(Breath, 20, monsters, CharacterClass.Druid);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusPlayerStats["never_ignite"] = 1;
        Run(s, 0.1, 0.5);
        WornStats.Set(s, "_rage", rage);
        return s;
    }

    sealed record Seen(List<(double At, int Monster, double Life)> Hits, List<double> Ends, Dictionary<double, int> Rage);

    static Seen Play(InstanceSessionPoe2 s, int monsters, double release, double until = 14, Action<double>? each = null)
    {
        var seen = new Seen([], [], []);
        double[] life = [.. Enumerable.Range(0, monsters).Select(i => (double)s.MonsterLife(i))];
        void Take(double t, IEnumerable<byte[]> sent)
        {
            foreach (var m in sent) if (m.AsSpan().StartsWith(new byte[] { 0x01, 0xcc })) seen.Ends.Add(Math.Round(t, 2));
        }
        Take(1, s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1));
        bool held = true;
        for (int k = 1; 1 + k * 0.01 < until; k++)
        {
            double t = 1 + k * 0.01;
            if (held && t >= release) { Take(t, s.Handle(Release, t)); held = false; }
            each?.Invoke(t);
            Take(t, s.Tick(t));
            seen.Rage[Math.Round(t, 2)] = (int)WornStats.Get(s, "_rage")!;
            for (int i = 0; i < monsters; i++)
            {
                if (s.MonsterLife(i) < life[i]) seen.Hits.Add((t, i, life[i] - s.MonsterLife(i)));
                life[i] = s.MonsterLife(i);
            }
        }
        return seen;
    }

    // The talisman's attack at eight times its speed.
    static double Use => PresetWorldPoe2.Items[Base(26)].Weapon!.AttackMs / 1000.0 / 8;

    // The jet comes on 745 ms into the attack's clip, which follows a start of four attack times, and burns once each attack time.
    const double On = 1 + 0.745;

    static double[] Times(Seen seen, int monster) => [.. seen.Hits.Where(h => h.Monster == monster).Select(h => h.At)];

    // 70 less 38 cells of jet, 28 degrees wide, and a circle of 20 at its end: before, a held breath burned at its start and once more after six seconds.
    [Fact]
    public void A_held_breath_burns_each_attack_time_along_its_jet()
    {
        if (!Ready) return;
        var seen = Play(World(30, Still(215, 200, Much), Still(248, 200, Much), Still(225, 205, Much), Still(212, 215, Much), Still(260, 200, Much), Still(185, 200, Much)), 6, 3.9);
        var times = Times(seen, 0);
        Assert.Equal(On + 5 * Use, times[0], 0.02);
        Assert.All(times.Zip(times.Skip(1)), t => Assert.Equal(Use, t.Second - t.First, 0.011));
        Assert.Equal(times, Times(seen, 1));                                      // in the circle at its end
        Assert.Equal(times, Times(seen, 2));                                      // at its edge
        for (int i = 3; i < 6; i++) Assert.Empty(Times(seen, i));                 // beside it, beyond it, behind her
    }

    [Theory]
    [InlineData(1.05)]
    [InlineData(4.6)]
    public void Let_go_it_ends_after_its_shortest_time(double release)
    {
        if (!Ready) return;
        var s = World(30, Still(215, 200, Much));
        double least = Math.Max(release, 1 + (double)WornStats.Call(s, "LeastChannel", Slot())!);
        Assert.True(least >= 4);
        var seen = Play(s, 1, release);
        Assert.Equal(least, Assert.Single(seen.Ends), 0.02);
        Assert.InRange(Times(seen, 0)[^1], least - Use - 0.011, least + 0.011);
    }

    // Free for four seconds, then 360 a minute, "50 % less" with a Power Charge, and half of the damage more as Lightning.
    [Fact]
    public void Rage_prolongs_it_and_a_Power_Charge_empowers_it()
    {
        if (!Ready) return;
        (double End, double Mean, int Charges) Breathe(bool charge)
        {
            var s = World(24, Still(215, 200, Much));
            s.BonusPlayerStats["no_inherent_rage_loss"] = 1;
            if (charge) s.GainCharges(ChargeTypePoe2.Power, 1, 0.6);
            var seen = Play(s, 1, 99, 20);
            return (seen.Ends[0], seen.Hits.Average(h => h.Life), s.Charges(ChargeTypePoe2.Power, 1.1));
        }
        var (plain, empowered) = (Breathe(false), Breathe(true));
        Assert.Equal(1 + 4 + 24 / 6.0, plain.End, 0.25);
        Assert.Equal(1 + 4 + 24 / 3.0, empowered.End, 0.4);
        Assert.Equal(1.5, empowered.Mean / plain.Mean, 0.1);
        Assert.Equal(0, empowered.Charges);
    }

    // Aimed another way between two burns, the jet burns all that it went over: a quarter turn has the one in between, once.
    [Fact]
    public void A_turn_burns_what_the_jet_goes_over()
    {
        if (!Ready) return;
        bool turned = false;
        var s = World(30, Still(220, 200, Much), Still(216, 216, Much), Still(200, 220, Much));
        double turns = On + 8.5 * Use;
        var seen = Play(s, 3, 3.9, each: t =>
        {
            if (turned || t < turns) return;
            var answers = s.Handle(Convert.FromHexString("01A800" + 0.ToString("X8") + 40.ToString("X8") + Slot().ToString("X8")), t);
            Assert.Single(answers, m => m.AsSpan().StartsWith(new byte[] { 0x01, 0xcb }));      // without it the client's jet stays where it was
            turned = true;
        });
        Assert.InRange(Times(seen, 0)[^1], turns, turns + Use + 0.02);            // it begins where the jet was
        Assert.Equal(Times(seen, 0)[^1], Assert.Single(Times(seen, 1)), 0.001);
        Assert.Equal(Times(seen, 1)[0], Times(seen, 2)[0], 0.001);
        Assert.True(Times(seen, 2).Length > 5);
    }

    // "Ignites from a single use of this Skill Compound": each burn's ignite takes the last one's place, stronger by the number of them.
    [Fact]
    public void Its_ignites_compound_within_one_use()
    {
        if (!Ready) return;
        var s = World(30, Still(215, 200, 600_000));
        s.BonusPlayerStats.Remove("never_ignite");
        s.CombatRandom = new Middle();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
        // What each new ignite deals a second, of the fire damage of the burn that left it.
        var shares = new List<double>();
        s.AilmentHitSeen = h => { if (h.Ignited) shares.Add(s.MonsterSpellDot(0) / h.Fire); };
        Run(s, 1.01, 3.9);
        Assert.True(shares.Count >= 5);
        for (int n = 1; n < shares.Count; n++) Assert.Equal(n + 1, shares[n] / shares[0], 0.01 * (n + 1));
    }

    sealed class Middle : SteadyRandom
    {
        public Middle() : base(1) { }
        public override double NextDouble() => 0.5;
        public override int Next(int low, int high) => low + (high - low) / 2;
    }
}
