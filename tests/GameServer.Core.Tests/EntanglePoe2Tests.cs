using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Conjures a rootbound fissure that crawls forward, damaging enemies in its path. While the fissure persists, vines lash out from it and
/// attach to nearby enemies, damaging and Slowing them."</summary>
public class EntanglePoe2Tests
{
    const string Gem = "EntanglePlayer";
    const double Cell = 10 / 10.87;     // cells in a unit of radius
    const int Much = 1_000_000_000;

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Gem, level, monsters, CharacterClass.Druid, [], "ThunderstormPlayer");
        s.BonusPlayerStats["damage_+%"] = 99_900;                      // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static List<(double At, double Loss)> Struck(InstanceSessionPoe2 s, int i, double from, double until)
    {
        var hits = new List<(double, double)>();
        for (double t = from, life = s.MonsterLife(i); t < until; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(i) != life) hits.Add((t, (life - s.MonsterLife(i)) / 1000));
            life = s.MonsterLife(i);
        }
        return hits;
    }

    // Eight metres, however near the aim is; pieces of 7 to 15 cells; there for eight seconds.
    [Theory]
    [Trait("Confirms", Gem)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_fissure_runs_eight_metres_and_stays_eight_seconds(int level)
    {
        if (!Ready) return;
        var s = World(level);
        Use(s, 1, 2.5, 20);
        var pieces = Assert.Single(s.VineFissures);
        Assert.Equal((200, 200), pieces[0].From);
        Assert.InRange(Far(pieces[0].From, pieces[^1].To), 80 * Cell - 3, 80 * Cell + 1);
        Assert.All(pieces.Zip(pieces.Skip(1)), p => Assert.Equal(p.First.To, p.Second.From));
        Assert.All(pieces.SkipLast(1), p => Assert.InRange(Far(p.From, p.To), 6, 16));
        Run(s, 2.5, 1.9 + 7.9);      // the cast takes 0.9 seconds
        Assert.Single(s.VineFissures);
        Run(s, 1.9 + 7.9, 1.9 + 8.95);
        Assert.Empty(s.VineFissures);
    }

    // It strikes once each enemy it runs under, the far one later: 4 to 6 physical damage at the first level, 111 to 167 at the last. The vines, 1 to 1
    // and 29 to 43, come on top; an enemy 1.4 metres off the line is only held by vines and one beyond 1.5 metres by nothing.
    [Theory]
    [Trait("Confirms", Gem)]
    [InlineData(1, 4, 6, 1, 1)]
    [InlineData(20, 111, 167, 29, 43)]
    public void It_strikes_what_is_in_its_path_and_its_vines_what_is_near(int level, int least, int most, int vineLeast, int vineMost)
    {
        if (!Ready) return;
        List<double> path = [], vines = [];
        for (Seed = 1; Seed <= 6; Seed++)
        {
            var s = World(level, Still(210, 200, Much), Still(265, 200, Much));
            Use(s, 1, 1.1, 20);
            double near = 0, far = 0;
            for (double t = 1.1, a = Much, b = Much; t < 4; t += 1 / 30.0)
            {
                _ = s.Tick(t).Count();
                if (near == 0 && s.MonsterLife(0) <= a - least * 990) near = t;
                if (far == 0 && s.MonsterLife(1) <= b - least * 990) far = t;
                (a, b) = (s.MonsterLife(0), s.MonsterLife(1));
            }
            Assert.InRange(far - near, 0.4, 0.8);

            var side = World(level, Still(230, 212, Much), Still(230, 216, Much));
            Use(side, 1, 1.1, 20);
            vines.AddRange(Struck(side, 0, 1.1, 12).Select(h => h.Loss));
            Assert.Equal(0, Lost(side, 1, Much));

            // Alone: of all blows on an enemy one is the fissure's, with a vine's in the same moment at most.
            var one = World(level, Still(202, 200, Much));
            Use(one, 1, 1.1, 20);
            path.Add(Assert.Single(Struck(one, 0, 1.1, 12), h => h.Loss >= least * 0.99).Loss);
        }
        Seed = 0;
        Assert.True(vines.Count > 100, $"{vines.Count}");
        Assert.All(vines, x => Assert.InRange(x, vineLeast * 0.99, vineMost * 1.01));
        Assert.InRange(vines.Average(), (vineLeast + vineMost) / 2.0 * 0.95, (vineLeast + vineMost) / 2.0 * 1.05);
        Assert.All(path, x => Assert.InRange(x, least * 0.99, (most + vineMost) * 1.01));
    }

    // A vine every 0.1 seconds, three at most on an enemy, each for a second and 15 % off its walk speed.
    [Theory]
    [Trait("Confirms", Gem)]
    [InlineData(1)]
    [InlineData(20)]
    public void Three_vines_hold_an_enemy_and_slow_it(int level)
    {
        if (!Ready) return;
        var s = World(level, Still(210, 208, Much), Still(230, 192, Much), Still(250, 208, Much));
        double before = s.MonsterMoveSpeed(0, 1);
        int most = 0;
        double first = 0, full = 0;
        Use(s, 1, 1.1, 20);
        for (double t = 1.1; t < 9; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            int all = s.VinesOn(0) + s.VinesOn(1) + s.VinesOn(2);
            if (first == 0 && all > 0) first = t;
            if (full == 0 && all == 9) full = t;
            most = Math.Max(most, Enumerable.Range(0, 3).Max(s.VinesOn));
            Assert.Equal(before * (1 - 0.15 * s.VinesOn(0)), s.MonsterMoveSpeed(0, t), 6);
        }
        Assert.Equal(3, most);
        Assert.InRange(full - first, 0.75, 1.1);     // nine vines, one each tenth of a second, before the first lets go
        Run(s, 9, 12);
        Assert.Equal(0, s.VinesOn(0));
        Assert.Equal(before, s.MonsterMoveSpeed(0, 12), 6);
    }

    // The ninth fissure takes the first one's place at the last level, the fifth at the first.
    [Theory]
    [Trait("Confirms", Gem)]
    [InlineData(1, 4)]
    [InlineData(20, 8)]
    public void A_limit_of_fissures(int level, int limit)
    {
        if (!Ready) return;
        var s = World(level);
        s.BonusPlayerStats["base_cast_speed_+%"] = 200;
        s.BonusPlayerStats["skill_effect_duration_+%"] = 400;
        for (int n = 0; n < limit + 2; n++) Use(s, 1 + 0.6 * n, 1.55 + 0.6 * n, n % 2 == 0 ? 20 : -20);
        Assert.Equal(limit, s.VineFissures.Count);
    }

    // Its quality: 1 % each for a further fissure the same way; every roll here is a 50 of 100.
    [Theory]
    [Trait("Confirms", Gem)]
    [InlineData(0, 1)]
    [InlineData(40, 1)]
    [InlineData(60, 2)]
    [InlineData(160, 3)]
    public void Quality_may_open_a_further_fissure(int quality, int fissures)
    {
        if (!Ready) return;
        var s = WarriorWorldPoe2.Fight(Gem, 1, quality, [Still(400, 400)]);
        Use(s, 1, 2.5, 20);
        Assert.Equal(fissures, s.VineFissures.Count);
        Assert.All(s.VineFissures, f => Assert.Equal(s.VineFissures[0][^1].To, f[^1].To));
    }

    // In a Thunderstorm's rain a fissure is overgrown: it ages a quarter slower and up to three more vines hold each enemy.
    [Fact]
    [Trait("Confirms", Gem)]
    public void In_the_rain_it_is_overgrown()
    {
        if (!Ready) return;
        var s = World(20, Still(220, 208, Much, level: 90));
        Use(s, 1, 2.5, 20, slot: 1);
        Use(s, 2.5, 3.5, 20);
        Assert.Contains(s.VineFissures[0], p => p.Overgrown);
        Assert.Contains(s.VineFissures[0], p => !p.Overgrown);      // its far end is out of the rain
        int most = 0;
        double last = 0;
        for (double t = 3.5; t < 18; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            most = Math.Max(most, s.VinesOn(0));
            if (s.VineFissures.Count > 0) last = t;
        }
        Assert.Equal(6, most);
        Assert.InRange(last - 3.4, 8 / 0.75 - 0.5, 8 / 0.75 + 0.9);
    }

    [Fact]
    [Trait("Confirms", Gem)]
    public void Its_message_lists_the_pieces()
    {
        if (!Ready) return;
        var s = World(20);
        var data = Use(s, 1, 2.5, 20).Select(m => m.Message).Single(m => m is [0x01, 0xfb, ..]);
        int n = s.VineFissures[0].Count, size = 3 + 12 + 2 + n * 34 + 2;
        var d = data.AsSpan(data.Length - size);
        float F(ReadOnlySpan<byte> x, int k) => BinaryPrimitives.ReadSingleLittleEndian(x[k..]);
        Assert.Equal(new byte[] { 1, 0, 0 }, d[..3].ToArray());
        Assert.Equal(Math.PI / 2, F(d, 3), 3);
        Assert.Equal(n, d[16]);
        double grown = 0;
        for (int k = 0; k < n; k++)
        {
            var piece = d[(17 + 34 * k)..];
            Assert.Equal((s.VineFissures[0][k].From.X + 0.5) * 250 / 23, F(piece, 0), 1);
            Assert.Equal((s.VineFissures[0][k].To.X + 0.5) * 250 / 23, F(piece, 8), 1);
            Assert.Equal(grown, F(piece, 25), 3);
            Assert.Equal(8, F(piece, 29), 3);
            grown += F(piece, 21);
        }
        Assert.Equal(0.8, grown, 3);
    }

    // "Overgrow allied Plants in your Presence when you use a Flask": the pieces the presence reaches, which then last a third longer.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, -100)]
    [InlineData(0, 0)]
    public void A_flask_overgrows_what_grows_in_the_presence(int node, int area)
    {
        if (!Ready) return;
        LifeFlask = true;
        var s = World(20);
        LifeFlask = false;
        s.BonusPlayerStats["overgrow_plants_in_presence_on_flask_use"] = node;
        s.BonusPlayerStats["presence_area_+%"] = area;
        Use(s, 1, 1.1, 20);
        double begins = 0;
        for (double t = 1.1; t < 5; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (begins == 0 && s.VineFissures.Count > 0) begins = t;
        }
        Assert.InRange(begins, 1.1, 2);
        Assert.DoesNotContain(s.VineFissures[0], p => p.Overgrown);
        double reach = (double)SkillsEastWorldPoe2.Call(s, "PresenceCells")!;
        if (area == 0) Assert.InRange(reach, 20, 60);
        Assert.NotEmpty(s.Handle(Convert.FromHexString("008C0000000000"), 5));
        var pieces = s.VineFissures[0];
        Assert.All(pieces, p => Assert.Equal(node != 0 && Far(p.From, (200, 200)) <= reach, p.Overgrown));
        Assert.Equal(node != 0, pieces[0].Overgrown);
        Assert.False(pieces[^1].Overgrown);
        double last = 5;
        for (double t = 5; t < 18; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (s.VineFissures.Count > 0) last = t;
        }
        // Each piece is there for eight seconds from its own beginning, the last one's within 0.8 seconds of the first's; what is left at
        // the drink passes at 0.75. Without a presence only the piece under the player's feet is reached, the first.
        double first = 5 + (8 - (5 - begins)) / 0.75;
        if (node == 0) Assert.InRange(last, begins + 8, begins + 8.8 + 0.1);
        else if (area == -100) Assert.InRange(last, first - 0.1, first + 0.1);
        else Assert.InRange(last, first + 0.05, first + 0.8 / 0.75);
    }

    // "Plants have a {0}% chance to immediately Overgrow".
    [Theory]
    [InlineData(100)]
    [InlineData(50)]
    [InlineData(0)]
    public void Plants_overgrow_at_once_by_their_chance(int chance)
    {
        if (!Ready) return;
        const int Casts = 200;
        int overgrown = 0;
        for (Seed = 1; Seed <= Casts; Seed++)
        {
            var s = World(20);
            s.BonusPlayerStats["chance_for_plants_to_be_overgrown_%"] = chance;
            Use(s, 1, 2.2, 20);
            var pieces = s.VineFissures[0];
            Assert.All(pieces, p => Assert.Equal(pieces[0].Overgrown, p.Overgrown));
            if (pieces[0].Overgrown) overgrown++;
        }
        Seed = 0;
        Assert.InRange(overgrown, chance == 50 ? 65 : chance * Casts / 100, chance == 50 ? 135 : chance * Casts / 100);
    }
}
