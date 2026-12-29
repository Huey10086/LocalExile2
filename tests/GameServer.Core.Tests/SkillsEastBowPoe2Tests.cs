using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Ranger's arrows at their first and last level against their text and data.</summary>
public class SkillsEastBowPoe2Tests
{
    const string Arrow = "LightningArrowPlayer", Rod = "LightningRodPlayer", Poison = "PoisonBurstArrowPlayer", Ice = "IceShotPlayer", Electro = "ElectrocutingArrowPlayer";

    // So far from (208, 200) at this angle to the flight.
    static Poe2Monster At(double degrees, double far) =>
        Still((int)Math.Round(208 + far * Math.Cos(degrees * Math.PI / 180)), (int)Math.Round(200 + far * Math.Sin(degrees * Math.PI / 180)));

    // The monster struck, and so many more in a ring round it.
    static Poe2Monster[] Ring(int count, double far) => [Still(208, 200), .. Enumerable.Range(0, count).Select(k => At(360.0 * k / count + 15, far))];

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Arrow_sends_its_levels_beams_and_each_chains_twice(int level)
    {
        if (!Ready) return;
        var ring = Ring(16, 7);
        int beams = Data(Arrow, level, 0, "lightning_arrow_maximum_number_of_extra_targets"), chains = Data(Arrow, level, 1, "number_of_chains");
        Assert.Equal((level == 1 ? 2 : 4, 2), (beams, chains));
        var lost = Use(InFight(Arrow, level, 1, ring), 1, 3, target: 0, monsters: ring.Length);
        double struck = lost.First(l => l.Monster == 0).At;
        var others = lost.Where(l => l.Monster != 0).ToList();
        Assert.Equal(beams, others.Count(l => l.At - struck < 0.12));                       // the first reach out together
        Assert.Equal(beams * (1 + chains), others.Select(l => l.Monster).Distinct().Count());   // and go on to two more each
        Assert.Equal(others.Count, others.Select(l => l.Monster).Distinct().Count());       // nobody twice
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Arrows_beams_deal_the_arrows_damage(int level)
    {
        if (!Ready) return;
        double Of(bool beam) => Mean(seed => Use(InFight(Arrow, level, seed, Still(208, 200), At(90, 6)), 1, 3, target: 0, monsters: 2)
            .First(l => l.Monster == (beam ? 1 : 0)).Life);
        Assert.InRange(Of(true) / Of(false), 0.93, 1.07);   // the beams' set has no share of its own
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_Rod_bursts_stays_twenty_seconds_and_bursts_again_100_ms_after_a_beam(int level)
    {
        if (!Ready) return;
        var s = InFight([Rod, Arrow], level, 1, Still(208, 200));
        var first = Use(s, 1, 3, target: 0, monsters: 1);
        Assert.NotEmpty(first);
        var rods = s.LightningRods;
        Assert.NotEmpty(rods);
        Assert.All(rods, r => Assert.Equal(8, r.ChainsLeft));
        Assert.All(rods, r => Assert.InRange(r.Until - first[0].At, 19.9, 20.4));
        double charged = double.NaN;
        var lost = Use(s, 3, 5, target: 0, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1), each: t =>
        {
            if (double.IsNaN(charged) && s.LightningRods.Any(r => r.ChainsLeft == 7)) charged = t;   // the arrow or a beam reached a rod
        });
        Assert.False(double.IsNaN(charged));
        Assert.Contains(lost, l => l.At - charged is > 0.115 and < 0.150);   // four frames of 33 ms
        for (double at = 5; at < 15; at += 1.2) Use(s, at, at + 1.2, target: 0);
        Assert.Equal(Data(Rod, level, 0, "number_of_lightning_rods_allowed"), s.LightningRods.Count);
    }

    [Fact]
    public void A_struck_rod_is_hit_leaves_the_beams_list_and_is_back_on_it_with_its_burst_four_frames_later()
    {
        if (!Ready || !SkillObjectPoe2.Enabled) return;
        Assert.Equal(SkillObjectPoe2.RodName, InstanceGealPoe2.NameHash("lightning_rod"));
        var s = InFight([Rod, Arrow], 1, 1, Still(208, 200));
        Use(s, 1, 3, target: 0, monsters: 1);
        var sent = new List<(double At, byte[] Message)>();
        void Take(double t, IEnumerable<byte[]> messages) => sent.AddRange(messages.Select(m => (t, m)));
        Take(3, s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 208, 200), 3));
        Take(3.01, s.Handle(Convert.FromHexString("01AC00"), 3.01));
        for (double t = 3.01; t < 5; t += 0.005) Take(t, s.Tick(t));

        var ids = s._rods.Select(r => r.Id).Where(id => id != 0).ToList();
        double Of(uint rod, bool listed) => sent.Where(m => m.Message.SequenceEqual(InstanceTasksPoe2.ListRod(rod, listed))).Select(m => m.At).DefaultIfEmpty(double.NaN).First();
        uint struck = ids.First(id => !double.IsNaN(Of(id, false)));
        double off = Of(struck, false), on = Of(struck, true);
        Assert.InRange(on - off, 0.126, 0.139);
        Assert.Contains(sent, m => m.At == off && m.Message.SequenceEqual(StunPoe2.ActorAnimation(struck, 0.1f, 10)));
        byte[] model = System.Text.Encoding.Unicode.GetBytes(InstanceSessionPoe2.RodBurstModel);
        Assert.Contains(sent, m => m.At == on && m.Message.AsSpan().IndexOf(model) >= 0);
        // Charging, it is struck by nothing: one strike, one burst.
        foreach (uint id in ids)
            Assert.InRange(sent.Count(m => m.Message.SequenceEqual(InstanceTasksPoe2.ListRod(id, false))) - sent.Count(m => m.Message.SequenceEqual(InstanceTasksPoe2.ListRod(id, true))), 0, 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Poisonburst_Arrow_strikes_one_and_poisons_all_in_its_levels_radius_for_four_seconds(int level)
    {
        if (!Ready) return;
        double radius = Data(Poison, level, 1, "active_skill_base_area_of_effect_radius");
        // Well inside and well outside.
        var s = InFight(Poison, level, 1, Still(208, 200), At(90, Math.Max(2, radius - 2)), At(270, radius + 8));
        var lost = Use(s, 1, 2, target: 0, monsters: 3);
        double hit = lost.First(l => l.Monster == 0).At;
        Assert.True(s.MonsterSpellDot(0) > 0);
        Assert.True(s.MonsterSpellDot(1) > 0);
        Assert.Equal(0, s.MonsterSpellDot(2));
        Assert.Equal(s.MonsterSpellDot(0), s.MonsterSpellDot(1), s.MonsterSpellDot(0) * 0.5);
        for (double t = 2; t < hit + 3.9; t += 0.05) s.Tick(t);
        Assert.True(s.MonsterSpellDot(1) > 0);
        for (double t = hit + 3.9; t < hit + 4.3; t += 0.05) s.Tick(t);
        Assert.Equal(0, s.MonsterSpellDot(1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_Shot_sprays_seven_shards_twenty_degrees_apart(int level)
    {
        if (!Ready) return;
        var around = new[] { 0.0, 20, 40, 60, 80, 120, 180 };
        var s = InFight(Ice, level, 1, [Still(208, 200), .. around.Select(a => At(a, 12)), .. around.Skip(1).Take(5).Select(a => At(-a, 12))]);
        var hit = Use(s, 1, 3, target: 0, monsters: 12).Select(l => l.Monster).ToHashSet();
        Assert.Subset(hit, new HashSet<int> { 0, 1, 2, 3, 4, 8, 9, 10 });   // the struck one, 0, and 20, 40, 60 to both sides
        Assert.DoesNotContain(6, hit);                                      // 120 and 180 degrees: nothing
        Assert.DoesNotContain(7, hit);
        Assert.DoesNotContain(12, hit);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Ice)]
    public void Ice_Shots_arrow_and_a_shard_have_their_levels_share()
    {
        if (!Ready) return;
        // The one behind is struck by the middle shard alone.
        List<Loss> Shot(int level, int k) => Use(InFight(Ice, level, k, Still(208, 200), At(0, 12)), 1, 3, target: 0, monsters: 2);
        DealsItsShare(Ice, 0, (level, k) => Shot(level, k).First(l => l.Monster == 0).Life);
        // The shards' set has no multiplier of its own at any level (BaseMultiplier 0): the arrow's holds for them.
        Assert.All(new[] { 1, 20 }, level => Assert.Equal(1, Share(Ice, level, 1)));
        foreach (int level in new[] { 1, 20 })
            Assert.InRange(Mean(k => Shot(level, k).Single(l => l.Monster == 1).Life) / Mean(k => Shot(level, k).First(l => l.Monster == 0).Life), 0.92, 1.08);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Electrocuting_Arrow_deals_a_fifth_more_to_a_monster_with_its_rod(int level)
    {
        if (!Ready) return;
        (double First, double Second) Pair(int seed)
        {
            var s = InFight(Electro, level, seed, Still(208, 200));
            double a = Use(s, 1, 2.5, target: 0, monsters: 1).First().Life;
            return (a, Use(s, 2.5, 4, target: 0, monsters: 1).First().Life);
        }
        double gain = Data(Electro, level, 0, "electrocuting_arrow_%_damage_gained_as_extra_lightning_on_debuffed_target") / 100.0;
        Assert.Equal(0.2, gain);
        Assert.InRange(Mean(k => Pair(k).Second, 80) / Mean(k => Pair(k).First, 80), 1 + gain - 0.08, 1 + gain + 0.08);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_electrocuting_rod_makes_lightning_hits_electrocute_and_goes_when_they_do(int level)
    {
        if (!Ready) return;
        (bool Electrocuted, bool Rod) Fight(bool rod)
        {
            // A life of twenty Lightning Arrows of this level: its bar is full after about thirteen (0.87 of a bar after 22 at twice the life).
            int life = 20 * (int)Use(InFight(Arrow, level, 1, Still(208, 200)), 1, 2, target: 0, monsters: 1).Sum(l => l.Life);
            var s = InFight([Electro, Arrow], level, 1, Still(208, 200, life));
            s.StunBar = true;
            if (rod) Use(s, 1, 2.5, target: 0);
            bool struck = false;
            for (double at = 2.5; at < 20 && !struck && (int)s.MonsterLife(0) > 0; at += 0.8)
                Use(s, at, at + 0.8, target: 0, skill: InstanceGemsPoe2.GemSkillId(1), each: t => struck |= s.MonsterElectrocuted(0, t));
            return (struck, s.BuffsOn(s.MonsterId(0)).Contains("electrocuting_arrow_debuff"));
        }
        Assert.Equal((true, false), Fight(rod: true));
        Assert.False(Fight(rod: false).Electrocuted);
    }

    // Radii of the bolt and of the shock around it: 15 and 15 units at level 1, 24 and 30 at level 20.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Stormcaller_Arrows_bolt_strikes_after_a_second_and_a_half_with_its_sets_share(int level)
    {
        if (!Ready) return;
        const string id = "StormcallerArrowPlayer";
        // The second monster is within the bolt but beside the arrow's way.
        List<Loss> Fight(int seed) => Use(InFight(id, level, seed, Still(210, 200), Still(210, 208)), 1, 4, target: 0, monsters: 2);
        var one = Fight(1);
        double arrow = one.First(l => l.Monster == 0).At, bolt = one.First(l => l.Monster == 1).At;
        Assert.InRange(bolt - arrow, 1.48, 1.54);
        double struck = Mean(k => Fight(k).Where(l => l.Monster == 1).Sum(l => (double)l.Life)), hit = Mean(k => Fight(k).First(l => l.Monster == 0).Life);
        double share = Share(id, level, 1) / Share(id, level, 0);
        // Each of a hit's two types is rounded down: under two points a hit. The arrow's 1.4 at level 1 is 1.12 lightning and 0.28 physical: 1.
        Assert.InRange(struck, hit * share * 0.93 - 2, (hit + 2) * share * 1.07);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(20, true)]
    public void A_shock_by_Stormcaller_Arrows_bolt_reaches_all_near_the_impact(int level, bool wider)
    {
        if (!Ready) return;
        const string id = "StormcallerArrowPlayer";
        // The first is easily shocked; the second hardly, so its own hit's chance is almost nothing; the third stands outside
        // the bolt (24) but inside the shock (30) of level 20.
        int life = 4 * (int)Mean(k => Use(InFight(id, level, k, Still(210, 200)), 1, 2, target: 0, monsters: 1).First().Life);
        int both = 0, first = 0, third = 0;
        for (int seed = 0; seed < 20; seed++)
        {
            var s = InFight(id, level, seed, Still(210, 200, 40 * life), Still(210, 207), Still(210, 226));
            Use(s, 1, 3.5, target: 0);
            bool a = s.MonsterShockFactor(0, 3.5) > 1, b = s.MonsterShockFactor(1, 3.5) > 1;
            if (a) first++;
            if (b) both++;
            if (s.MonsterShockFactor(2, 3.5) > 1) third++;
            if (a && b) Assert.Equal(s.MonsterShockFactor(0, 3.5), s.MonsterShockFactor(1, 3.5), 6);
        }
        Assert.True(first > 0, "the bolt shocked nothing");
        Assert.InRange(both, first - 2, first + 2);
        Assert.Equal(wider ? both : 0, third);
    }

    // The bolt beats the second and shocks the first, whose shock then reaches all near.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shock_by_Stormcaller_Arrows_bolt_does_not_reach_a_boss_it_beat(bool beaten)
    {
        if (!Ready) return;
        const string id = "StormcallerArrowPlayer";
        int life = 160 * (int)Mean(k => Use(InFight(id, 20, k, Still(210, 200)), 1, 2, target: 0, monsters: 1).First().Life), first = 0, second = 0;
        for (int seed = 0; seed < 20; seed++)
        {
            var s = BossBeatenPoe2Tests.Boss(InFight(id, 20, seed, Still(210, 200, life), Still(210, 207)), beaten: false);
            if (beaten) SetLife(s, 1, 5);
            Use(s, 1, 3.5, target: 0);
            Assert.Equal(beaten, s.MonsterLife(1) == 1);
            if (s.MonsterShockFactor(0, 3.5) > 1) first++;
            if (s.MonsterShockFactor(1, 3.5) > 1) second++;
        }
        Assert.True(first > 0, "the bolt shocked nothing");
        if (beaten) Assert.Equal(0, second); else Assert.InRange(second, first - 2, first + 2);
    }
}
