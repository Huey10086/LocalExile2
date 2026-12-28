using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Spur the growth of huge vines, which emerge randomly within the target area. The vines crash to the ground then retreat, targeting nearby
/// enemies if possible."</summary>
public class ThrashingVinesPoe2Tests
{
    const string Vines = "ThrashingVinesPlayer";
    const double Cell = 10 / 10.87;     // cells in a unit of radius

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Vines, level, monsters, CharacterClass.Druid, []);
        s.BonusPlayerStats["damage_+%"] = 99_900;                      // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    sealed record Vine(double At, (int X, int Y) From, (int X, int Y) End);

    static List<Vine> Grown(IEnumerable<(double At, byte[] Message)> sent) => [.. sent.Where(m => m.Message is [0x01, 0xfb, ..]).Select(m =>
    {
        int Of(int k) => BinaryPrimitives.ReadInt32LittleEndian(m.Message.AsSpan(m.Message.Length - 16 + 4 * k));
        return new Vine(m.At, (Of(0), Of(1)), (Of(2), Of(3)));
    })];

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // Eight seconds, two vines a cast time of one second: sixteen, within 4 metres of the aim, each 2.5 metres long.
    [Theory]
    [Trait("Confirms", Vines)]
    [InlineData(1)]
    [InlineData(20)]
    public void Two_vines_a_cast_time_grow_for_eight_seconds(int level)
    {
        if (!Ready) return;
        var vines = Grown(Use(World(level), 1, 14, 20));
        Assert.Equal(16, vines.Count);
        Assert.All(vines.Zip(vines.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, 0.45, 0.55));
        Assert.All(vines, v => Assert.InRange(Far(v.From, (220, 200)), 0, 40 * Cell + 1));
        Assert.Contains(vines, v => Far(v.From, (220, 200)) > 25 * Cell);
        Assert.All(vines, v => Assert.InRange(Far(v.From, v.End), 25 * Cell - 1, 25 * Cell + 1));
    }

    // Every vine that lies over an enemy hits it as it slams, 0.96 s after it grew, for the gem's damage.
    [Theory]
    [Trait("Confirms", Vines)]
    [InlineData(1, 5, 8)]
    [InlineData(20, 151, 226)]
    public void A_vine_hits_what_it_falls_on(int level, int least, int most)
    {
        if (!Ready) return;
        var hits = new List<double>();
        for (Seed = 1; Seed <= 8; Seed++)
        {
            var s = World(level, Still(220, 200, 1_000_000_000), Still(290, 200, 1_000_000_000));
            var sent = Use(s, 1, 1.1, 20);
            var struck = new List<double>();
            for (double t = 1.1, life = s.MonsterLife(0); t < 14; t += 1 / 30.0)
            {
                sent.AddRange(s.Tick(t).Select(m => (t, m)));
                if (s.MonsterLife(0) == life) continue;
                hits.Add((life - s.MonsterLife(0)) / 1000);
                struck.Add(t);
                life = s.MonsterLife(0);
            }
            var over = Grown(sent).Where(v => Beside((220, 200), v) <= 10 * Cell).Select(v => v.At + 0.963).ToList();
            Assert.NotEmpty(over);
            Assert.All(over, at => Assert.Contains(struck, t => Math.Abs(t - at) < 0.1));
            Assert.Equal(1_000_000_000, s.MonsterLife(1));
        }
        Seed = 0;
        Assert.All(hits, h => Assert.InRange(h, least * 0.999, most * 1.001));
        Assert.InRange(hits.Average(), (least + most) / 2.0 * 0.95, (least + most) / 2.0 * 1.05);
    }

    static double Beside((int X, int Y) p, Vine v)
    {
        double dx = v.End.X - v.From.X, dy = v.End.Y - v.From.Y;
        double t = Math.Clamp(((p.X - v.From.X) * dx + (p.Y - v.From.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(v.From.X + dx * t - p.X, 2) + Math.Pow(v.From.Y + dy * t - p.Y, 2));
    }

    // A vine that reaches an enemy falls towards it, but only one in half a second does.
    [Fact]
    [Trait("Confirms", Vines)]
    public void Vines_turn_to_an_enemy_once_in_half_a_second()
    {
        if (!Ready) return;
        double Share(int faster)
        {
            int near = 0, towards = 0;
            for (Seed = 1; Seed <= 6; Seed++)
            {
                var s = World(1, Still(220, 200));
                if (faster > 0) s.BonusPlayerStats["base_cast_speed_+%"] = faster;
                foreach (var v in Grown(Use(s, 1, 14, 20)).Where(v => Far(v.From, (220, 200)) is > 8 and < 20))
                {
                    near++;
                    double off = Math.Atan2(200 - v.From.Y, 220 - v.From.X) - Math.Atan2(v.End.Y - v.From.Y, v.End.X - v.From.X);
                    if (Math.Abs(Math.IEEERemainder(off, 2 * Math.PI)) < 0.1) towards++;
                }
            }
            Seed = 0;
            Assert.True(near > 20, $"{near}");
            return (double)towards / near;
        }
        Assert.Equal(1, Share(0));
        Assert.InRange(Share(300), 0.15, 0.5);     // a vine every eighth of a second: one in four, and one or two of the others by chance
    }

    // "More Overgrown vine size", "More Overgrown vine damage": half as much again, in a Thunderstorm's rain.
    [Fact]
    [Trait("Confirms", Vines)]
    public void Vines_in_the_rain_are_overgrown()
    {
        if (!Ready) return;
        double damage = 0, dry = 0;
        for (Seed = 1; Seed <= 12; Seed++)
        {
            foreach (bool rain in new[] { true, false })
            {
                var s = Fight(Vines, 20, [Still(220, 200, 1_000_000_000)], CharacterClass.Druid, [], "ThunderstormPlayer");
                s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
                s.BonusPlayerStats["damage_+%"] = 99_900;
                if (rain) Use(s, 1, 2.5, 20, slot: 1);
                var sent = Use(s, 2.5, 2.6, 20);
                double worst = 0;
                for (double t = 2.6, life = s.MonsterLife(0); t < 9; t += 1 / 30.0)
                {
                    sent.AddRange(s.Tick(t).Select(m => (t, m)));
                    worst = Math.Max(worst, life - s.MonsterLife(0));
                    life = s.MonsterLife(0);
                }
                var vines = Grown(sent);
                double longer = Math.Sqrt(1.5) * 25 * Cell;
                if (rain) Assert.Contains(vines, v => Math.Abs(Far(v.From, v.End) - longer) < 1.5);
                Assert.All(vines.Where(v => Far(v.From, (220, 200)) < 22), v => Assert.InRange(Far(v.From, v.End), (rain ? longer : 25 * Cell) - 1.5, (rain ? longer : 25 * Cell) + 1.5));
                if (rain) damage = Math.Max(damage, worst); else dry = Math.Max(dry, worst);
            }
        }
        Seed = 0;
        Assert.InRange(damage / dry, 1.3, 1.7);
    }

    [Fact]
    [Trait("Confirms", Vines)]
    public void A_second_growth_area_ends_the_first()
    {
        if (!Ready) return;
        var s = World(20);
        Use(s, 1, 3, 20);
        Assert.Equal([(220, 200)], s.VineGrowths);
        var sent = Use(s, 3, 6, -30);
        Assert.Equal([(170, 200)], s.VineGrowths);
        Assert.All(Grown(sent).Where(v => v.At > 4.5), v => Assert.InRange(Far(v.From, (170, 200)), 0, 40 * Cell + 1));
        Run(s, 6, 14);
        Assert.Empty(s.VineGrowths);
    }

    // A flask overgrows the vines that stand in the presence as it is drunk: half as much damage again.
    [Fact]
    public void A_flask_overgrows_the_vines_that_stand()
    {
        if (!Ready) return;
        double Worst(int node, int area)
        {
            double worst = 0;
            for (Seed = 1; Seed <= 12; Seed++)
            {
                LifeFlask = true;
                var s = World(20, Still(210, 200, 1_000_000_000));
                LifeFlask = false;
                s.BonusPlayerStats["overgrow_plants_in_presence_on_flask_use"] = node;
                s.BonusPlayerStats["presence_area_+%"] = area;
                Use(s, 1, 2, 10);
                double drink = 2;
                for (double t = 2, life = s.MonsterLife(0); t < 8; t += 1 / 30.0)
                {
                    if (t >= drink)
                    {
                        var drunk = s.Handle(Convert.FromHexString("008C0000000000"), t);
                        if (drink == 2) Assert.NotEmpty(drunk);
                        drink += 0.8;
                    }
                    _ = s.Tick(t).Count();
                    worst = Math.Max(worst, life - s.MonsterLife(0));
                    life = s.MonsterLife(0);
                }
            }
            Seed = 0;
            return worst;
        }
        double plain = Worst(0, 0);
        Assert.InRange(Worst(1, 0) / plain, 1.3, 1.7);
        Assert.Equal(plain, Worst(1, -100));
    }
}
