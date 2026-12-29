using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Oil Barrage's groups of shots and its channel (InstanceSessionPoe2.OilBarrage.cs). The player stands at (200, 200).</summary>
public class OilBarragePoe2Tests
{
    const string Barrage = "OilBarragePlayer";
    const int Much = 2_000_000_000;

    static InstanceSessionPoe2 World(int charges, params Poe2Monster[] monsters)
    {
        var s = Fight(Barrage, 20, monsters, CharacterClass.Druid);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.GroundEffectsEnabled = true;
        Run(s, 0.1, 0.5);
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 0.6);
        return s;
    }

    sealed record Seen(List<(double At, double Life)> Hits, List<double> Starts, List<double> Ends);

    static Seen Play(InstanceSessionPoe2 s, double release, double until, int x = 60, Action<double>? each = null)
    {
        var seen = new Seen([], [], []);
        double life = s.MonsterLife(0);
        void Take(double t, IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m.AsSpan().StartsWith(new byte[] { 0x01, 0xc8 })) seen.Starts.Add(t);
                if (m.AsSpan().StartsWith(new byte[] { 0x01, 0xcc })) seen.Ends.Add(t);
            }
        }
        Take(1, s.Handle(PresetWorldPoe2.UseAt(Slot(), x, 0), 1));
        bool held = true;
        for (int k = 1; 1 + k * 0.01 < until; k++)
        {
            double t = 1 + k * 0.01;
            if (held && t >= release) { Take(t, s.Handle(Release, t)); held = false; }
            each?.Invoke(t);
            Take(t, s.Tick(t));
            if (s.MonsterLife(0) < life) seen.Hits.Add((t, life - s.MonsterLife(0)));
            life = s.MonsterLife(0);
        }
        return seen;
    }

    // The talisman's attack at three times its speed; two shots after the first take 0.05 s each more.
    static double Use => PresetWorldPoe2.Items[Base(26)].Weapon!.AttackMs / 1000.0 / 3;
    const double Longer = 0.1;

    // The start clip lasts 3.5 attack times and its zone is the last 23.4 % of it. Before, one volley left every attack time.
    [Fact]
    public void A_group_leaves_in_the_start_and_lays_oil()
    {
        if (!Ready) return;
        var s = World(0, Still(260, 200, Much));
        int most = 0;
        var seen = Play(s, 2, 9, each: t => most = Math.Max(most, s.OilOnGround(t).Count));
        double zone = Use * 3.5 * (1 - 715.0984 / 933), shots = (zone + Longer) / 2;
        Assert.Equal(3, seen.Hits.Count);
        Assert.InRange(seen.Hits[0].At, 1 + Use * 3.5 - zone + 0.2, 1 + Use * 3.5 - zone + 0.45);      // and the flight of 50 cells at 1500 units a second
        Assert.Equal(shots, seen.Hits[1].At - seen.Hits[0].At, 0.03);
        Assert.Equal(shots, seen.Hits[2].At - seen.Hits[1].At, 0.03);
        Assert.Empty(seen.Ends);
        Assert.Equal(3, most);
        Assert.InRange(seen.Hits[2].At + 6, 8, 9);
        Assert.Empty(s.OilOnGround(seen.Hits[2].At + 6.1));      // six seconds
    }

    [Fact]
    public void Its_oil_slows_exposes_and_burns_with_the_attack()
    {
        if (!Ready) return;
        var s = World(0, Still(260, 200, Much));
        Play(s, 1.5, 3);
        Assert.Equal(0.8, s.MonsterOiled(0, 3), 0.001);
        Assert.Equal(30, s.MonsterExposure(0, Poe2DamageType.Fire, 3));
        s.LayGround(new("IgnitedGround", 0, (260, 200), 3, 1, Hostile: false, Dot: []), 3);
        Run(s, 3.01, 4);
        Assert.Contains(s.OilOnGround(4), o => o.Burns);
        Assert.True(s.MonsterSpellDot(0) > 0);
    }

    // Held, the next one begins an attack time after the start clip.
    [Fact]
    public void Held_without_charges_it_is_used_again()
    {
        if (!Ready) return;
        var seen = Play(World(0, Still(260, 200, Much)), 9, 6);
        Assert.All(seen.Starts.Zip(seen.Starts.Skip(1)), p => Assert.Equal(Use * 4.5 + Longer, p.Second - p.First, 0.011));
        Assert.True(seen.Starts.Count > 3);
    }

    // Three charges: from the first shot on one lasts a second and a half, and no more are gained meanwhile.
    [Fact]
    public void Power_Charges_make_it_a_channel()
    {
        if (!Ready) return;
        var s = World(3, Still(260, 200, Much));
        var types = new List<double>();
        s.AilmentHitSeen = h => types.Add(h.Rolled.Where(r => r.Type == Poe2DamageType.Lightning).Sum(r => r.Amount) / (double)h.Rolled.Sum(r => r.Amount));
        var left = new List<int>();
        int oil = 0;
        double end = 1 + Use * 3.5 + 3 * 1.5;
        var seen = Play(s, end + 0.1, 7.5, each: t =>
        {
            if (Math.Abs(t - 3) < 0.001) s.GainCharges(ChargeTypePoe2.Power, 1, t);
            left.Add(s.Charges(ChargeTypePoe2.Power, t));
            oil += s.OilOnGround(t).Count;
        });
        Assert.Equal([2, 1, 0], left.Distinct());
        Assert.Equal(end, Assert.Single(seen.Ends), 0.02);
        Assert.Single(seen.Starts);
        Assert.InRange(seen.Hits[0].At, 1 + Use * 3.5 + 0.2, 1 + Use * 3.5 + 0.45);
        Assert.Equal(0, oil);
        // Three shots each attack time and the 0.1 s that it is slowed.
        Assert.InRange(types.Count, 3 * 4.5 / (Use + Longer) - 4, 3 * 4.5 / (Use + Longer) + 3);
        Assert.All(types, share => Assert.Equal(0.4, share, 0.02));
    }

    [Fact]
    public void The_empowered_shots_deal_their_own_damage()
    {
        if (!Ready) return;
        double Most(int charges)
        {
            var s = World(charges, Still(225, 200, Much));
            var most = new List<double>();
            Play(s, 1.1, 4, each: t => most.AddRange(((IEnumerable<object>)WornStats.Get(s, "_skillProjectiles")!).Select(p => (double)(int)p.GetType().GetField("Maximum")!.GetValue(p)!)));
            return Assert.Single(most.Distinct());
        }
        Assert.Equal((100 + 212) / (100.0 + 181), Most(1) / Most(0), 0.001);
    }

    // base_projectiles_cannot_chain, of the empowered set alone.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Only_a_plain_shot_chains(int charges, bool chains)
    {
        if (!Ready) return;
        var s = World(charges, Still(225, 200, Much), Still(225, 230, Much));      // the second one is outside the area about the first
        s.BonusPlayerStats["attacks_num_of_additional_chains"] = 1;
        Play(s, 1.1, 4);
        Assert.Equal(chains, s.MonsterLife(1) < Much);
    }

    [Fact]
    public void Let_go_the_channel_ends_with_its_group()
    {
        if (!Ready) return;
        double loops = 1 + Use * 3.5, round = Use + Longer;
        var seen = Play(World(3, Still(260, 200, Much)), loops + 1.3 * round, 5);
        Assert.Equal(loops + 2 * round, Assert.Single(seen.Ends), 0.02);
        seen = Play(World(3, Still(260, 200, Much)), 1.1, 5);      // before the first group: it has that one
        Assert.Equal(loops + round, Assert.Single(seen.Ends), 0.02);
        Assert.InRange(seen.Hits.Count, 2, 3);
    }

    // The use costs its own mana; only the channel costs more, by the minute.
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Only_the_channel_costs_mana_by_the_minute(int charges)
    {
        if (!Ready) return;
        var s = World(charges, Still(260, 200, Much));
        s.Arrange("mana", 0.7, "off");
        s.BonusPlayerStats["no_inherent_mana_regeneration"] = 1;
        int had = s.PlayerMana;
        var seen = Play(s, 1.5, 5);
        double took = had - s.PlayerMana;
        double channel = charges == 0 ? 0 : seen.Ends[0] - 1;
        Assert.Equal(41 + channel * 2430 / 60, took, 1.5);
    }

    // 12.5 times 0.45 cells to either side and no more, and never nearer than 40 cells and 60 units from the head they leave from, which is ahead of her.
    [Fact]
    public void Its_shots_spread_about_an_aim_that_is_not_near()
    {
        if (!Ready) return;
        var cells = new HashSet<(int X, int Y)>();
        var s = World(0, Still(400, 200, Much));
        Play(s, 9, 8, x: 10, each: t => cells.UnionWith(s.OilOnGround(t).Select(o => o.Cell)));
        Assert.True(cells.Count > 4);
        double head = 115.72929 / Poe2Projectiles.UnitsPerCell, least = head + 40 + 60 / Poe2Projectiles.UnitsPerCell;
        Assert.All(cells, c => Assert.Equal(least, Math.Sqrt(Math.Pow(c.X - 200, 2) + Math.Pow(c.Y - 200, 2)), 1.5));
        cells.Clear();
        s = World(0, Still(400, 200, Much));
        Play(s, 9, 8, x: 80, each: t => cells.UnionWith(s.OilOnGround(t).Select(o => o.Cell)));
        Assert.True(cells.Count > 4);
        Assert.All(cells, c => Assert.True(Math.Abs(c.X - 280 - head) <= 7 && Math.Abs(c.Y - 200) <= 7));
    }
}
