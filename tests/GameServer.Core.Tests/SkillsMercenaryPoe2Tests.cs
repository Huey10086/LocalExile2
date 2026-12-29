using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Mercenary's crossbow shots in a fight, by their stat sets at the first and the last level (gems.json).</summary>
public class SkillsMercenaryPoe2Tests
{
    // The ammunition loaded and active at second 2.
    internal static InstanceSessionPoe2 Loaded(string ammo, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = InFight(ammo, level, seed, monsters);
        Use(s, 1, 2);
        Assert.True(s.LoadedBolts(Skill) > 0);
        return s;
    }

    static double Total(IEnumerable<Loss> losses, double from, double until) => losses.Where(l => l.At >= from && l.At < until).Sum(l => l.Life);

    internal static void To(InstanceSessionPoe2 s, double from, double until) { for (double t = from; t < until; t += 0.01) s.Tick(t); }

    // ---- Ice Shards ----

    // One shard on open ground at 230, then a zombie put on it `age` seconds after it landed.
    internal static double Shard(int level, double age, int seed)
    {
        var s = Loaded("IceShardsAmmoPlayer", level, seed, Still(260, 200));
        double landed = 0;
        Use(s, 2, 2.6, x: 30, monsters: 1, each: t => { if (landed == 0 && s.GroundShards.Count > 0) landed = t; });
        Assert.Equal((230, 200), Assert.Single(s.GroundShards));
        To(s, 2.6, landed + age);
        int life = (int)s.MonsterLife(0);
        Assert.Equal(Many, life);
        Call(s, "PlaceMonster", 0, (230, 200), landed + age);
        s.Tick(landed + age + 0.01);
        return life - (int)s.MonsterLife(0);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_Shards_arm_after_a_while_and_grow_to_five_times_their_damage(int level)
    {
        if (!Ready || !HasBolts) return;
        const string bolt = "IceShardsPlayer";
        Assert.Equal(0, Shard(level, 1.4, 1));                           // not armed
        double young = Mean(k => Shard(level, 1.51, k)), half = Mean(k => Shard(level, 2.5, k)), old = Mean(k => Shard(level, 3.6, k)), older = Mean(k => Shard(level, 9, k));
        double more = 1 + BoltData(bolt, level, 1, "permafrost_shard_damage_+%_final_after_1_second") / 100.0;
        Assert.Equal(5, more);
        Assert.InRange(half / young, (1 + more) / 2 * 0.9, (1 + more) / 2 * 1.1);
        Assert.InRange(old / young, more * 0.9, more * 1.1);
        Assert.InRange(older / old, 0.93, 1.07);
        Assert.Equal(0, Shard(level, 10.2, 1));                          // gone
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_Shards_explosion_has_its_share_of_the_bolt(int level)
    {
        if (!Ready || !HasBolts) return;
        double hit = Mean(k => { var s = Loaded("IceShardsAmmoPlayer", level, k, Still(215, 200)); return Use(s, 2, 2.6, target: 0, monsters: 1).Sum(l => l.Life); });
        double ratio = BoltShare("IceShardsPlayer", level, 1) / BoltShare("IceShardsPlayer", level, 0);
        // Each of a hit's two types is rounded down: under two points a hit, which is much of a bolt of 1 to 3 at level 1.
        Assert.InRange(Mean(k => Shard(level, 1.51, k)), hit * ratio * 0.88 - 2, (hit + 2) * ratio * 1.12);
    }

    [Fact]
    public void Ice_Shards_keep_the_newest_sixteen()
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded("IceShardsAmmoPlayer", 1, 1, Still(300, 300));
        double t = 2;
        for (int k = 0; k < 16; k++, t += 0.3) Use(s, t, t + 0.29, x: 20 + k, y: -20);
        Assert.Equal(16, s.GroundShards.Count);
        Use(s, t, t + 1.2, x: 60, y: -20);                               // the reload
        Assert.Equal(16, s.GroundShards.Count);
        Use(s, t + 1.2, t + 1.8, x: 60, y: -20);
        Assert.Equal(16, s.GroundShards.Count);
        Assert.Contains((260, 180), s.GroundShards);
        Assert.DoesNotContain((220, 180), s.GroundShards);
    }

    // ---- merging, Shockburst Shards ----

    static double[] Burst(int level, int seed, bool shocked, int x = 206, int? second = null)
    {
        var s = Loaded("ShockburstShardsAmmoPlayer", level, seed, [Still(x, 200), .. second is int y ? new[] { Still(x, y) } : []]);
        if (shocked) Shock(s, 0, 99);
        return [.. Use(s, 2, 2.8, target: 0, monsters: second is null ? 1 : 2).Where(l => l.Monster == (second is null ? 0 : 1)).Select(l => (double)l.Life)];
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shockburst_fragments_merge_into_one_hit_and_pulse_on_a_shocked_enemy(int level)
    {
        if (!Ready || !HasBolts) return;
        // At this range all eight strike the target within one tick; their speeds differ, and further off the slowest needs a second one.
        int shown = 0;
        double plain = Mean(k => { var b = Burst(level, k, false); shown = Math.Max(shown, b.Length); return b.Sum(); });
        Assert.Equal(1, shown);
        double with = Mean(k => Burst(level, k, true).Sum());
        double pulse = BoltShare("ShockburstShardsPlayer", level, 1) / BoltShare("ShockburstShardsPlayer", level, 0);
        Assert.InRange(with / plain, (1 + pulse) * 0.93, (1 + pulse) * 1.07);
    }

    [Fact]
    public void The_pulse_reaches_further_with_each_merged_fragment()
    {
        if (!Ready || !HasBolts) return;
        // 15 units, times the root of 1 + 10 % for each fragment.
        int size = 0;
        double Reach(int fragments)
        {
            double far = 0;
            for (int y = 205; y < 240; y++)
            {
                var s = Loaded("ShockburstShardsAmmoPlayer", 1, 3, Still(201, 200), Still(201, y));   // near enough for all eight
                Shock(s, 0, 99);
                var use = typeof(InstanceSessionPoe2).GetField("_skillProjectiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                Use(s, 2, 2.02, target: 0);
                var flying = (System.Collections.IList)use.GetValue(s)!;
                Assert.Equal(8, flying.Count);
                while (flying.Count > fragments) flying.RemoveAt(0);
                int life = (int)s.MonsterLife(1);
                To(s, 2.03, 2.8);
                if ((int)s.MonsterLife(1) < life) far = y - 200;
            }
            size = Math.Max(size, 1);
            return far;
        }
        double one = Reach(1), eight = Reach(8);
        Assert.InRange(eight - one, 15 * (Math.Sqrt(1.8) - Math.Sqrt(1.1)) - 1.01, 15 * (Math.Sqrt(1.8) - Math.Sqrt(1.1)) + 1.01);
    }

    // ---- Hailstorm Rounds ----

    [Fact]
    public void Hailstorm_deals_its_bolts_to_five_rings_from_the_centre_outward()
    {
        Assert.Equal([2, 4, 10, 8, 8], CrossbowRainPoe2.Rings(32));
        Assert.Equal(50, CrossbowRainPoe2.Rings(50).Sum());
        Assert.Equal(1, CrossbowRainPoe2.Rings(1).Sum());
        var cells = CrossbowRainPoe2.Hail(7, 1, (200, 200), 32, 40, null);
        Assert.Equal(32, cells.Count);
        int at = 0, ring = 0;
        foreach (int count in CrossbowRainPoe2.Rings(32))
        {
            for (int k = 0; k < count; k++, at++)
                Assert.InRange(Math.Sqrt(Math.Pow(cells[at].X - 200, 2) + Math.Pow(cells[at].Y - 200, 2)), 8 * ring - 1, 8 * (ring + 1) + 1);
            ring++;
        }
    }

    [Theory]
    [InlineData(1, 32)]
    [InlineData(20, 50)]
    public void Hailstorm_fires_the_whole_clip_and_hits_an_enemy_at_most_five_times_a_second(int level, int clip)
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded("HailstormRoundsAmmoPlayer", level, 1, Still(230, 200), Still(290, 200));
        Assert.Equal(clip, s.LoadedBolts(Skill));
        var hits = Use(s, 2, 2 + 0.6 + clip * 0.1 + 1, target: 0, monsters: 2);
        Assert.All(hits, h => Assert.Equal(0, h.Monster));               // the other stands outside the rain
        Assert.True(hits.Count >= 2);
        for (int k = 1; k < hits.Count; k++) Assert.True(hits[k].At - hits[k - 1].At > 0.195);
        Assert.InRange(hits[^1].At - hits[0].At, 0.19, clip * 0.1);
        Assert.True(s.LoadedBolts(Skill) < clip);
    }

    [Fact]
    public void Hailstorm_deals_its_share_at_both_levels()
    {
        if (!Ready || !HasBolts) return;
        double One(int level, int seed) => Use(Loaded("HailstormRoundsAmmoPlayer", level, seed, Still(230, 200)), 2, 3.2, target: 0, monsters: 1).First().Life;
        double ratio = BoltShare("HailstormRoundsPlayer", 20, 0) / BoltShare("HailstormRoundsPlayer", 1, 0);
        Assert.InRange(Mean(k => One(20, k)) / Mean(k => One(1, k)), ratio * 0.92, ratio * 1.08);
    }

    // ---- Stormblast Bolts ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Stormblast_lodges_three_bolts_and_a_detonator_sets_them_off(int level)
    {
        if (!Ready || !HasBolts) return;
        double Fight(int seed, bool beam)
        {
            var s = Loaded("StormblastBoltsAmmoPlayer", level, seed, Still(260, 260));
            Use(s, 2, 3, x: 40, y: 0, monsters: 1);
            Assert.Equal(3, s.LodgedBolts.Count);
            var cell = s.LodgedBolts[0].Cell;
            Call(s, "PlaceMonster", 0, cell, 3.0);
            int life = (int)s.MonsterLife(0);
            if (beam) { var bolts = (System.Collections.IList)Field(s, "_lodged")!; Call(s, "ExplodeLodged", bolts[0], false, 3.01); }
            else Call(s, "DetonateAround", cell, 0.0, 3.01);
            Assert.Equal(2, s.LodgedBolts.Count);
            return life - (int)s.MonsterLife(0);
        }
        double impact = Mean(k => Use(Loaded("StormblastBoltsAmmoPlayer", level, k, Still(230, 200)), 2, 3, target: 0, monsters: 1).First().Life);
        double beams = Mean(k => Fight(k, true)), lit = Mean(k => Fight(k, false));
        double share = BoltShare("StormblastBoltsPlayer", level, 1) / BoltShare("StormblastBoltsPlayer", level, 0);
        Assert.InRange(beams / impact, share * 0.88, share * 1.12);
        Assert.InRange(lit / beams, 1.3 * 0.94, 1.3 * 1.06);
    }

    [Fact]
    public void Stormblast_bolts_stay_ten_seconds()
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded("StormblastBoltsAmmoPlayer", 1, 1, Still(300, 300));
        Use(s, 2, 3, x: 40);
        Assert.All(s.LodgedBolts, b => Assert.InRange(b.Until, 12.1, 12.8));
        To(s, 3, 12.05);
        Assert.Equal(3, s.LodgedBolts.Count);
        To(s, 12.05, 12.9);
        Assert.Empty(s.LodgedBolts);
    }

    // ---- Siege Cascade ----

    internal static List<Loss> Cascade(int level, int seed, bool frozen, params Poe2Monster[] monsters)
    {
        var s = Loaded("SiegeCascadeAmmoPlayer", level, seed, monsters);
        if (frozen) Freeze(s, 0, 99);
        return Use(s, 2, 5, target: 0, monsters: monsters.Length);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Siege_Cascade_drops_a_bolt_on_each_enemy_near_and_it_explodes(int level)
    {
        if (!Ready || !HasBolts) return;
        var hits = Cascade(level, 1, false, Still(240, 200), Still(240, 230), Still(240, 180), Still(240, 260));
        foreach (int i in Enumerable.Range(0, 3))
        {
            var own = hits.Where(h => h.Monster == i).ToList();
            Assert.Equal(2, own.Count);
            Assert.InRange(own[1].At - own[0].At, 0.58, 0.62);
        }
        Assert.DoesNotContain(hits, h => h.Monster == 3);                // outside four metres
        var first = hits.GroupBy(h => h.Monster).Select(g => g.Min(h => h.At)).Order().ToList();
        Assert.InRange(first[1] - first[0], 0.139, 0.161);               // 500 ms over three, 150 at most
        double impact = Mean(k => Cascade(level, k, false, Still(240, 200))[0].Life), blast = Mean(k => Cascade(level, k, false, Still(240, 200))[1].Life);
        double share = BoltShare("SiegeCascadePlayer", level, 1) / BoltShare("SiegeCascadePlayer", level, 0);
        Assert.InRange(blast / impact, share * 0.9, share * 1.1);
        double held = Mean(k => Cascade(level, k, true, Still(240, 200))[0].Life);
        Assert.InRange(held / impact, 2 * 0.92, 2 * 1.08);               // 100 % more against immobilised enemies
    }

    // KeywordPopups Immobilised names the pinned with the frozen, the stunned and the electrocuted.
    [Fact]
    public void A_pinned_enemy_is_immobilised_for_Siege_Cascade()
    {
        if (!Ready || !HasBolts) return;
        double Impact(bool pinned) => Mean(k =>
        {
            var s = Loaded("SiegeCascadeAmmoPlayer", 20, k, Still(240, 200));
            if (pinned) Assert.True(s.Arrange("afflict", 2, "pinned", "1").Result.Ok);
            return Use(s, 2, 5, target: 0, monsters: 1)[0].Life;
        });
        Assert.InRange(Impact(true) / Impact(false), 2 * 0.92, 2 * 1.08);
    }

    // ---- Emergency Reload ----

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1, 1.12)]
    [InlineData(20, 1.31)]
    public void Emergency_Reload_fills_every_clip_and_empowers_it(int level, double more)
    {
        if (!Ready || !HasBolts) return;
        InstanceSessionPoe2 Fight(int seed, bool reload)
        {
            var s = InFight(["ArmourPiercingBoltsAmmoPlayer", "EmergencyReloadPlayer"], level, seed, Still(230, 200));
            Use(s, 1, 2);
            Use(s, 2, 3, target: 0);
            Use(s, 3, 4, target: 0);
            if (reload) Use(s, 4, 4.1, skill: InstanceGemsPoe2.GemSkillId(1));
            return s;
        }
        int clip = level == 1 ? 12 : 21;
        var one = Fight(1, true);
        Assert.Equal((clip, clip), (one.LoadedBolts(Skill), one.EmpoweredBolts(Skill, 4.1)));
        int mana = one.PlayerMana;
        Use(one, 4.1, 5, target: 0);
        Assert.Equal((clip - 1, clip - 1), (one.LoadedBolts(Skill), one.EmpoweredBolts(Skill, 5)));
        Use(one, 5, 5.1, skill: InstanceGemsPoe2.GemSkillId(1));
        Assert.Equal(clip - 1, one.LoadedBolts(Skill));                  // its cooldown
        Assert.Equal(0, one.EmpoweredBolts(Skill, 10.1));                // six seconds
        Assert.Equal(clip - 2, Fight(1, false).LoadedBolts(Skill));
        double Hit(int seed, bool reload) => Use(Fight(seed, reload), 4.1, 5, target: 0, monsters: 1).Sum(l => l.Life);
        Assert.InRange(Mean(k => Hit(k, true), 80) / Mean(k => Hit(k, false), 80), more * 0.95, more * 1.05);
    }

    // The client starts no action for a skill with skill_is_instant (1.0.1: 0x142547184): the shot in progress goes on, and its hit lands.
    [Theory]
    [InlineData(0.01)]
    [InlineData(0.05)]
    [InlineData(0.1)]
    public void Emergency_Reload_goes_off_during_a_shot_and_does_not_cut_it(double after)
    {
        if (!Ready || !HasBolts) return;
        (double End, int Lost) Shot(bool reload, int seed)
        {
            var s = InFight(["ArmourPiercingBoltsAmmoPlayer", "EmergencyReloadPlayer"], 20, seed, Still(230, 200));
            Use(s, 1, 2);
            Use(s, 2, 3, target: 0);
            Use(s, 3, 4, target: 0);
            int life = (int)s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(Skill), s.MonsterId(0), 230, 200), 4);
            var before = s.LastPlayerAction;
            for (double t = 4.005; t < 4 + after; t += 0.005) s.Tick(t);
            if (reload)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 0, 0), 4 + after);
                Assert.True(s.EmpoweredBolts(Skill, 4 + after) >= 20, $"{s.EmpoweredBolts(Skill, 4 + after)} empowered");
                Assert.Null(s.QueuedSkillId);
                Assert.Equal(before, s.LastPlayerAction);
            }
            s.Handle(Convert.FromHexString("01AC00"), 4 + after);
            for (double t = 4 + after; t < 5; t += 0.005) s.Tick(t);
            return (before!.Value.Start + before.Value.Seconds, life - (int)s.MonsterLife(0));
        }
        var plain = Enumerable.Range(1, 8).Select(seed => Shot(false, seed)).ToList();
        var with = Enumerable.Range(1, 8).Select(seed => Shot(true, seed)).ToList();
        Assert.Equal(plain.Select(p => p.End), with.Select(w => w.End));
        Assert.True(plain.Count(p => p.Lost > 0) >= 4, string.Join(" ", plain));      // one or the other misses
        Assert.True(with.Count(w => w.Lost > 0) >= 4, "the shot was cut: " + string.Join(" ", with));
    }

    // ---- Glacial Bolt ----

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Bolt_raises_two_walls_whose_crystals_burst_when_they_are_destroyed(int level)
    {
        if (!Ready || !HasBolts) return;
        double Fight(int seed, bool shatter, int y = 0)
        {
            var s = Loaded("GlacialBoltAmmoPlayer", level, seed, Still(300, 300));
            Use(s, 2, 2.8, x: 30, y: 0, monsters: 1);
            var walls = s.StandingObjects;
            Assert.True(walls.Count > 2);
            Assert.All(walls, w => Assert.Equal(BoltData("GlacialBoltPlayer", level, 1, "frost_wall_maximum_life"), (int)w.Left));
            Assert.All(walls, w => Assert.InRange(w.Until, 10, 10.8));
            Call(s, "PlaceMonster", 0, (walls[0].Cell.X, walls[0].Cell.Y + y), 2.8);
            int life = (int)s.MonsterLife(0);
            var crystal = ((System.Collections.IList)Field(s, "_standing")!)[0];
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "BreakCrystal", crystal, shatter, 2.8)!) { }
            Assert.Equal(walls.Count - 1, s.StandingObjects.Count);      // its explosion breaks no other
            return life - (int)s.MonsterLife(0);
        }
        double hit = Mean(k => Use(Loaded("GlacialBoltAmmoPlayer", level, k, Still(215, 200)), 2, 2.6, target: 0, monsters: 1).First().Life);
        double share = BoltShare("GlacialBoltPlayer", level, 1) / BoltShare("GlacialBoltPlayer", level, 0);
        Assert.InRange(Mean(k => Fight(k, false)) / hit, share * 0.88, share * 1.12);
        Assert.InRange(Mean(k => Fight(k, true)) / hit, share * 0.88, share * 1.12);     // 0 % more damage
        // 18 units, half as much area again for one that is shattered.
        Assert.Equal(0, Fight(1, false, 21));
        Assert.True(Fight(1, true, 21) > 0);
    }

    // ---- the ballistas ----

    internal static InstanceSessionPoe2 Ballista(string gem, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = InFight(gem, level, seed, monsters);
        Use(s, 1, 2, x: 15);
        Assert.Single(s.MinionIds);
        Assert.Equal("Metadata/Monsters/Totems/UpwardBallista", s.MinionVariety(s.MinionIds[0]));
        return s;
    }

    internal static List<Loss> Watch(InstanceSessionPoe2 s, double from, double until, int monsters)
    {
        var lost = new List<Loss>();
        var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        for (double t = from; t < until; t += 0.005)
        {
            s.Tick(t);
            for (int i = 0; i < monsters; i++)
                if ((int)s.MonsterLife(i) is var life && life < lives[i]) { lost.Add(new(t, i, lives[i] - life)); lives[i] = life; }
        }
        return lost;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Artillery_Ballista_strikes_four_times_and_maims(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = Ballista("ArtilleryBallistaPlayer", level, 1, Still(260, 200), Still(262, 210), Still(260, 240), Still(226, 200));
        Assert.Empty(s.StandingObjects);
        var hits = Watch(s, 2, 13, 4);
        var first = hits.Where(h => h.Monster == 0).ToList();
        Assert.True(first.Count >= 8);
        // 0.13 s over the four, at the speed its strikes fall with: a quarter, as it attacks, which stretches a time 2.4-fold at most.
        Assert.InRange(first[3].At - first[0].At, 2.4 * 3 * 0.13 / 4 - 0.012, 2.4 * 3 * 0.13 / 4 + 0.012);
        Assert.True(first[4].At - first[3].At > 1);                      // the next salvo: a quarter of the crossbow's speed
        Assert.Equal(first.Count, hits.Count(h => h.Monster == 1));      // everything within 25 units
        Assert.DoesNotContain(hits, h => h.Monster == 2);
        Assert.DoesNotContain(hits, h => h.Monster == 3);                // nearer than 16 units: it shoots at none there
        Assert.True((bool)Call(s, "Maimed", 0, first[^1].At + 0.05)!);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Siege_Ballista_drops_three_bolts_that_explode_later(int level)
    {
        if (!Ready || !HasBolts) return;
        // The first bolt comes down on the enemy; the salvo's others up to 45 units from it.
        var one = Watch(Ballista("SiegeBallistaPlayer", level, 1, Still(260, 200)), 2, 5, 1);
        Assert.InRange(one[1].At - one[0].At, 0.14, 0.62);
        double share = BoltShare("SiegeBallistaProjectilePlayer", level, 1) / BoltShare("SiegeBallistaProjectilePlayer", level, 0);
        var ratios = Enumerable.Range(1, 60).Select(k => Watch(Ballista("SiegeBallistaPlayer", level, k, Still(260, 200)), 2, 5, 1)).Where(l => l.Count > 1 && l[1].At - l[0].At > 0.58).ToList();
        Assert.True(ratios.Count > 20);
        Assert.InRange(ratios.Average(l => l[1].Life) / ratios.Average(l => l[0].Life), share * 0.88, share * 1.12);
        var cells = CrossbowRainPoe2.Scatter(3, 77, (260, 200), 3, 41);
        Assert.Equal((260, 200), cells[0]);
        Assert.All(cells.Skip(1), c => Assert.InRange(Math.Sqrt(Math.Pow(c.X - 260, 2) + Math.Pow(c.Y - 200, 2)), 4, 42));
    }

    [Fact]
    public void The_ballistas_share_one_limit_and_last_twelve_seconds()
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["ArtilleryBallistaPlayer", "SiegeBallistaPlayer"], 1, 1, Still(390, 390));
        Use(s, 1, 2, x: 15);
        uint first = s.MinionIds.Single();
        Use(s, 2, 3, x: -15, skill: InstanceGemsPoe2.GemSkillId(1));
        Assert.NotEqual(first, s.MinionIds.Single());
        To(s, 3, 14.2);
        Assert.Single(s.MinionIds);
        To(s, 14.2, 15.2);
        Assert.Empty(s.MinionIds);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("ArtilleryBallistaPlayer", 1)]
    [InlineData("ArtilleryBallistaPlayer", 20)]
    [InlineData("SiegeBallistaPlayer", 1)]
    [InlineData("SiegeBallistaPlayer", 20)]
    [InlineData("MetaMortarCannonPlayer", 1)]
    [InlineData("MetaMortarCannonPlayer", 20)]
    public void Increased_totem_damage_counts_once_for_what_a_totem_fires(string gem, int level)
    {
        if (!Ready || !HasBolts) return;
        double First(int seed, int totems)
        {
            var s = gem == "MetaMortarCannonPlayer" ? Supported([gem], "ExplosiveGrenadePlayer", level, seed, Still(240, 200)) : InFight(gem, level, seed, Still(260, 200));
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.BonusPlayerStats["damage_+%"] = 900;
            s.BonusPlayerStats["totem_damage_+%"] = totems;
            Use(s, 1, 2, x: 15);
            return Watch(s, 2, 8, 1)[0].Life;
        }
        // 900 % and 1000 % are one sum: (1 + 19) / (1 + 9).
        double ratio = Enumerable.Range(1, 8).Sum(k => First(k, 1000)) / Enumerable.Range(1, 8).Sum(k => First(k, 0));
        Assert.InRange(ratio, 1.97, 2.03);
    }

    // ---- Plasma Blast ----

    // Holds the shot from second 2 for so long, at the cell x to the right.
    internal static List<Loss> Charge(InstanceSessionPoe2 s, double held, double until, int x, int monsters)
    {
        var lost = new List<Loss>();
        var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), x, 0), 2);
        bool let = false;
        for (double t = 2; t < until; t += 0.01)
        {
            if (!let && t >= 2 + held) { let = true; s.Handle(Convert.FromHexString("01AC00"), t); }
            s.Tick(t);
            for (int i = 0; i < monsters; i++)
                if ((int)s.MonsterLife(i) is var life && life < lives[i]) { lost.Add(new(t, i, lives[i] - life)); lives[i] = life; }
        }
        return lost;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Plasma_Blast_fires_only_when_fully_charged_and_pierces_everything(int level)
    {
        if (!Ready || !HasBolts) return;
        Poe2Monster[] row = [Still(215, 200), Still(225, 200), Still(235, 200)];
        var early = Loaded("PlasmaBlastAmmoPlayer", level, 1, row);
        int bolts = early.LoadedBolts(Skill);
        Assert.Empty(Charge(early, 1.2, 5, 30, 3));
        Assert.Equal(bolts, early.LoadedBolts(Skill));                    // no bolt spent
        var s = Loaded("PlasmaBlastAmmoPlayer", level, 1, row);
        var hits = Charge(s, 4, 5, 30, 3);
        Assert.Equal([0, 1, 2], hits.Select(h => h.Monster));
        Assert.True(hits[0].At > 4);                                     // the attack's time and two seconds
        double One(int l, int seed) => Charge(Loaded("PlasmaBlastAmmoPlayer", l, seed, Still(215, 200)), 4, 5, 30, 1)[0].Life;
        double ratio = BoltShare("PlasmaBlastPlayer", level, 0) / BoltShare("PlasmaBlastPlayer", 1, 0);
        Assert.InRange(Mean(k => One(level, k)) / Mean(k => One(1, k + 100)), ratio * 0.92, ratio * 1.08);
    }

    // ---- Mortar Cannon ----

    static InstanceSessionPoe2 Mortar(int level, int seed, string? grenade = "ExplosiveGrenadePlayer")
    {
        var s = Supported(["MetaMortarCannonPlayer"], grenade, level, seed, Still(240, 200));
        Use(s, 1, 2, x: 15);
        return s;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MetaMortarCannonPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Mortar_Cannon_throws_the_socketed_grenade_for_half_its_damage_three_times_as_often(int level)
    {
        if (!Ready || !HasBolts) return;
        Assert.Empty(Mortar(level, 1, null).MinionIds);                  // nothing to fire
        var s = Mortar(level, 1);
        Assert.Equal("Metadata/Monsters/Totems/GrenadeTotem", s.MinionVariety(s.MinionIds.Single()));
        var hits = Watch(s, 2, 13, 1);
        var grenade = Gem("ExplosiveGrenadePlayer").At(1)!.Combat!;
        double again = grenade.CooldownMs / 1000.0 / 3;
        Assert.True(hits.Count >= grenade.Uses + 2);
        Assert.InRange(hits[^1].At - hits[^2].At, again - 0.1, again + 0.1);
        double own = Mean(k => Use(InFight("ExplosiveGrenadePlayer", 1, k, Still(240, 200)), 1, 6, target: 0, monsters: 1).Sum(l => l.Life));
        double cannon = Mean(k => Watch(Mortar(level, k), 2, 13, 1).Average(l => l.Life));
        Assert.InRange(cannon / own, 0.46, 0.54);
    }

    [Theory]
    [Trait("Confirms", "MetaMortarCannonPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Mortar_Cannon_takes_its_grenades_cooldown_and_half_their_mana(int level)
    {
        if (!Ready || !HasBolts) return;
        var cannon = Gem("MetaMortarCannonPlayer");
        var grenade = Gem("ExplosiveGrenadePlayer");
        var (alone, inside) = (cannon.At(level)!.Combat!, grenade.At(level)!.Combat!);
        var with = BallistasPoe2.WithSockets(cannon, alone, [(grenade, level)])!;
        Assert.Equal(alone.CooldownMs + inside.CooldownMs, with.CooldownMs);
        Assert.Equal(alone.Mana + inside.Mana / 2, with.Mana);
    }

    // ---- Mirage Deadeye with ammunition ----

    [Theory]
    [InlineData("RapidShotAmmoPlayer")]
    [InlineData("HailstormRoundsAmmoPlayer")]
    [InlineData("PlasmaBlastAmmoPlayer")]
    public void A_crossbow_shot_calls_the_mirage_and_it_fires_the_socketed_ammunition(string socketed)
    {
        if (!Ready || !HasBolts) return;
        InstanceSessionPoe2 World(string? inside)
        {
            var mirage = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "MetaMirageDeadeyePlayer");     // a spirit gem
            List<SavedGem> gems = [new(Gem("ArmourPiercingBoltsAmmoPlayer").Hash, 1, 0), new(mirage.Hash, 20, 1)];
            if (inside is not null) gems.Add(new(Gem(inside).Hash, 1, 1, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Mercenary, gems, [Still(225, 200)], new Random(1));
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Arrange("wear", 0.01, Best(18));
            s.Arrange("mana", 0.01, "on");
            Use(s, 0.5, 1.5, x: 10);                                     // the switch
            Assert.Null(s.Mirage);
            Use(s, 1.5, 1.6, x: 10, y: 60);                              // a bolt past the monster
            return s;
        }
        Assert.Null(World(null).Mirage);
        Assert.Null(World("FragmentationRoundsAmmoPlayer").Mirage);     // not MirageArcherCanUse
        var with = World(socketed);
        Assert.NotNull(with.Mirage);
        with.Handle(Convert.FromHexString("01AC00"), 1.6);
        Assert.NotEmpty(Watch(with, 1.7, 6.6, 1));
        Assert.True(with.Mirage is null or { Shots: > 0 });
    }

    // ---- Oil ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void An_oil_covered_enemy_takes_three_times_the_flammability(int level)
    {
        if (!Ready || !HasBolts) return;
        double Gained(bool covered)
        {
            var s = InFight(["OilGrenadePlayer", "RapidShotAmmoPlayer"], level, 3, Still(212, 200));
            uint rapid = InstanceGemsPoe2.GemSkillId(1);
            void Wipe(double t)
            {
                if (covered) return;
                ((System.Collections.IDictionary)Field(s, "_oiled")!).Clear();
                ((System.Collections.IList)Field(s, "_oil")!).Clear();
            }
            Use(s, 1, 2, x: 12, skill: rapid);
            Use(s, 2, 6, target: 0, monsters: 1);
            Assert.True(s.MonsterOiled(0, 6) < 1);
            Wipe(6);
            double before = s.MonsterFlammability(0, 6);
            var hits = Use(s, 6, 6.12, target: 0, monsters: 1, each: Wipe, skill: rapid);
            Assert.NotEmpty(hits);
            return (s.MonsterFlammability(0, 6.12) - before) / hits.Sum(h => h.Life);
        }
        Assert.InRange(Gained(true) / Gained(false), 2.9, 3.1);
    }

    // ---- What the client is sent ----

    [Fact]
    public void Every_shots_record_has_what_the_clients_action_reads()
    {
        if (!Ready || !HasBolts) return;
        uint Crossbow = 0x4522u, Modular = 0x4524u, Deviation = 0x4577u, Radius = 0x42b7u, Fall = 0x454eu, Cone = 0x45d0u, Pace = 0x460fu;
        InstanceSessionPoe2 With(string ammo) => Loaded(ammo, 1, 1, Still(300, 300));
        uint shot = Skill | 0x1000;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Is("CrossbowAmmoSkill") && g.Effect.Is("ReservesManually") && !g.Name.Contains("Graven")))
        {
            var s = With(gem.Effect.Id);
            Assert.True(s.RecordStat(shot, Crossbow) == 1 && s.RecordStat(shot, Modular) == 1, gem.Name);   // without them no bolt is drawn
            Assert.True(s.RecordStat(shot, Pace) < 0, gem.Name);
        }
        Assert.True(With("FragmentationRoundsAmmoPlayer").RecordStat(shot, Deviation) > 0);
        Assert.True(With("PermafrostBoltsAmmoPlayer").RecordStat(shot, Cone) > 0);
        foreach (string sky in new[] { "HailstormRoundsAmmoPlayer", "StormblastBoltsAmmoPlayer", "SiegeCascadeAmmoPlayer" })
            Assert.True(With(sky).RecordStat(shot, Radius) > 0 && With(sky).RecordStat(shot, Fall) > 0, sky);
    }

    // ---- Quality ----

    // The fight with the first gem at a quality.
    internal static InstanceSessionPoe2 Fine(string gem, int quality, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = Qualified([gem], null, quality, level, seed, monsters);
        Assert.Equal(quality, ((SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)Field(s, "_gems")!)[0].Gem.Quality);
        return s;
    }

    internal static InstanceSessionPoe2 FineLoaded(string gem, int quality, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = Fine(gem, quality, level, seed, monsters);
        Use(s, 1, 2);
        return s;
    }

    [Theory]
    [InlineData("GalvanicRoundsAmmoPlayer", 4)]
    [InlineData("HailstormRoundsAmmoPlayer", 5)]
    [InlineData("GlacialBoltAmmoPlayer", 2)]
    public void Quality_loads_more_bolts(string ammo, int more)
    {
        if (!Ready || !HasBolts) return;
        int Clip(int quality) => FineLoaded(ammo, quality, 1, 1, Still(300, 300)).LoadedBolts(Skill);
        Assert.Equal(Clip(0) + more, Clip(20));
    }

    // Shard Scavenger "Reloads your Crossbow": to the clip with the quality's bolts, not the plain number.
    [Theory]
    [InlineData("GalvanicRoundsAmmoPlayer", 4)]
    [InlineData("HailstormRoundsAmmoPlayer", 5)]
    [InlineData("GlacialBoltAmmoPlayer", 2)]
    public void Shard_Scavenger_reloads_the_qualitys_bolts_too(string ammo, int more)
    {
        if (!Ready || !HasBolts) return;
        (int Full, int Fired, int Back) Reloads(int quality)
        {
            var s = Qualified([ammo, "ShardScavengerPlayer"], null, quality, 1, 1, Still(300, 300));
            Use(s, 1, 3);
            int full = s.LoadedBolts(Skill);
            Use(s, 3, 6);
            int fired = s.LoadedBolts(Skill);
            s.FreezeMonster(0, 8);
            Call(s, "ConsumeFreeze", 0, 6.0);
            return (full, fired, s.LoadedBolts(Skill));
        }
        var (plain, fine) = (Reloads(0), Reloads(20));
        Assert.Equal(plain.Full + more, fine.Full);
        foreach (var r in new[] { plain, fine })
        {
            Assert.True(r.Fired < r.Full);
            Assert.Equal(r.Full, r.Back);
        }
    }

    [Fact]
    public void Quality_makes_High_Velocity_Rounds_stronger_after_the_first_enemy()
    {
        if (!Ready || !HasBolts) return;
        // The same rolls: the first hit is the same, the second a fifth more.
        List<Loss> Hits(int quality) => Use(FineLoaded("HighVelocityRoundsAmmoPlayer", quality, 1, 4, Still(215, 200), Still(225, 200)), 2, 3, x: 30, monsters: 2);
        var (plain, fine) = (Hits(0), Hits(20));
        Assert.Equal([0, 1], plain.Select(h => h.Monster));
        Assert.Equal(plain[0].Life, fine[0].Life);
        Assert.InRange((double)fine[1].Life / plain[1].Life, 1.17, 1.23);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Incendiary_ignites_burn_three_times_as_fast_and_longer_for_each_fragment()
    {
        if (!Ready || !HasBolts) return;
        double? Ignited(int quality, int seed, int life)
        {
            var s = FineLoaded("IncendiaryShotAmmoPlayer", quality, 1, seed, Still(208, 200, life));
            double from = 0;
            for (double t = 2; t < 14; t += 0.01)
            {
                if (t == 2) { s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), 8, 0), t); s.Handle(Convert.FromHexString("01AC00"), t); }
                s.Tick(t);
                if (s.MonsterLife(0) <= 0) return null;
                bool on = (bool)Call(s, "HasBuff", s.MonsterId(0), "ignited", t)!;
                if (on && from == 0) from = t;
                if (!on && from > 0) return t - from;
            }
            return null;
        }
        int hit = Use(FineLoaded("IncendiaryShotAmmoPlayer", 0, 1, 1, Still(208, 200)), 2, 3, x: 8, monsters: 1).Max(l => l.Life), found = 0;
        for (int seed = 1; seed < 80 && found < 3; seed++)
        {
            if (Ignited(0, seed, hit * 4) is not double plain || Ignited(20, seed, hit * 4) is not double fine) continue;
            found++;
            double fragments = (plain * 3 / 5 - 1) / 0.3;
            Assert.True(Math.Abs(fragments - Math.Round(fragments)) < 0.1 && Math.Round(fragments) is >= 1 and <= 10, $"{plain} s");
            Assert.InRange(fine / plain, (1 + 0.15 * fragments) * 0.98, (1 + 0.15 * fragments) * 1.02);
        }
        Assert.True(found > 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Plasma_Blast_explodes_at_a_wall_alone(int level)
    {
        if (!Ready || !HasBolts) return;
        List<Loss> Shoot(bool wall)
        {
            // Beside the bolt's way: only an explosion reaches it.
            var s = Loaded("PlasmaBlastAmmoPlayer", level, 1, Still(236, 215));
            if (wall) typeof(InstanceSessionPoe2).GetField("_walkable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(s, (Func<int, int, bool>)((x, _) => x < 240));
            return Charge(s, 4, 6, 60, 1);
        }
        Assert.Empty(Shoot(false));
        Assert.Single(Shoot(true));
    }

    // ---- The shares of the plain shots ----

    [Theory]
    [InlineData("ArmourPiercingBolts")]
    [InlineData("HighVelocityRounds")]
    [InlineData("RapidShot")]
    [InlineData("PermafrostBolts")]
    [InlineData("IncendiaryShot")]
    [InlineData("FragmentationRounds")]
    public void A_shot_deals_its_levels_share(string shot)
    {
        if (!Ready || !HasBolts) return;
        // Right in front, so that every fragment strikes; with the same seeds, so the same number does.
        double One(int level, int seed) => Use(Loaded(shot + "AmmoPlayer", level, seed, Still(204, 200)), 2, 2.9, x: 4, monsters: 1) is [var first, ..] ? first.Life : 0;
        double share = BoltShare(shot + "Player", 20, 0) / BoltShare(shot + "Player", 1, 0);
        Assert.InRange(Mean(k => One(20, k)) / Mean(k => One(1, k)), share * 0.93, share * 1.07);
    }

    // ---- Explosive Shot's secondary explosions ----

    [Theory]
    [InlineData(1, 24)]
    [InlineData(20, 30)]
    public void Explosive_Shot_explodes_again_at_each_ignited_enemy_for_half_the_ignite(int level, int units)
    {
        if (!Ready || !HasBolts) return;
        // The explosion reaches the first two alone; the third stands near the second, the fourth near none.
        int near = (int)InstanceSessionPoe2.AreaCells(units) - 2;
        int Taken(int monster, params (int Monster, double PerSecond)[] burning)
        {
            var s = Loaded("ExplosiveShotAmmoPlayer", level, 1, Still(225, 200), Still(225, 200 + near), Still(225, 200 + 2 * near), Still(225, 200 - 3 * near));
            var dots = (System.Collections.IList)Field(s, "_spellDots")!;
            var hits = new List<Loss>();
            foreach (var (m, rate) in burning)
            {
                var dot = Activator.CreateInstance(dots.GetType().GetGenericArguments()[0])!;
                void Set(string f, object v) => dot.GetType().GetField(f)!.SetValue(dot, v);
                Set("Monster", m); Set("Key", "ignite"); Set("PerSecond", rate); Set("Until", 60.0); Set("Due", 60.0);
                dots.Add(dot);
            }
            // The third burns not itself: every loss of it is a hit.
            return Use(s, 2, 2.6, target: 0, monsters: 4).Where(l => l.Monster == monster).Sum(l => l.Life);
        }
        Assert.Equal(0, Taken(2));
        Assert.Equal(500, Taken(2, (1, 1000)));
        Assert.Equal(1000, Taken(2, (1, 2000)));
        Assert.Equal(0, Taken(3, (1, 1000)));
        // One of them for each target: the second takes the stronger of its own and the first's.
        int alone = Taken(1, (1, 1000));
        Assert.InRange(Taken(1, (0, 1000), (1, 1000)), alone * 0.98, alone * 1.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Explosive_Shot_sets_off_the_small_grenades_of_Cluster_Grenade_too(int level)
    {
        if (!Ready || !HasBolts) return;
        // The first enemy is put where a small one lies, and the shot strikes it there, half a second after the grenade's burst.
        int ring = (int)InstanceSessionPoe2.AreaCells(24);
        List<Loss> Fight(bool shoot)
        {
            var s = InFight(["ClusterGrenadePlayer", "ExplosiveShotAmmoPlayer"], level, 1, Still(230, 200 + ring), Still(390, 390));
            uint shot = InstanceGemsPoe2.GemSkillId(1);
            Use(s, 1, 2, skill: shot);
            double burst = Use(s, 2, 5, x: 30, monsters: 1).First().At;
            Assert.InRange(burst, 4, 4.9);
            Call(s, "PlaceMonster", 0, s.SmallGrenades[0], 5.0);
            return shoot ? Use(s, 5, 6, target: 0, monsters: 1, skill: shot) : Use(s, 5, 6, x: -30, monsters: 1, skill: shot);
        }
        Assert.Empty(Fight(false));
        double alone = Use(Loaded("ExplosiveShotAmmoPlayer", level, 1, Still(230, 200 + ring)), 2, 3, target: 0, monsters: 1).Sum(l => l.Life);
        Assert.True(Fight(true).Sum(l => l.Life) > alone * 1.2, "the small ones' damage comes on top");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Incendiary_Shot_consumes_five_Heat_for_an_ignite_twice_as_strong(int level)
    {
        if (!Ready || !HasBolts) return;
        // Weak enough to be ignited, strong enough to live.
        int life = 4 * Use(Loaded("IncendiaryShotAmmoPlayer", level, 1, Still(208, 200)), 2, 3, x: 8, monsters: 1).Max(l => l.Life);
        (double Rate, int Heat) Ignite(int seed, int heat)
        {
            var s = Loaded("IncendiaryShotAmmoPlayer", level, seed, Still(208, 200, life));
            void Set(string f, object v) => typeof(InstanceSessionPoe2).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, v);
            Set("_heat", heat); Set("_heatMost", 30); Set("_heatAt", 2.0);
            double rate = 0;
            Use(s, 2, 2.6, x: 8, monsters: 1, each: _ => rate = Math.Max(rate, s.MonsterDots(0).Where(d => d.Key == "ignite").Select(d => d.PerSecond).DefaultIfEmpty(0).Max()));
            return (rate, s.Heat(2.6));
        }
        int found = 0;
        for (int seed = 1; seed <= 200 && found < 3; seed++)
        {
            var (hot, cold) = (Ignite(seed, 9), Ignite(seed, 4));
            Assert.Equal((4, 4), (hot.Heat, cold.Heat));                  // four are not enough and stay
            if (hot.Rate <= 0 || cold.Rate <= 0) continue;
            found++;
            Assert.InRange(hot.Rate / cold.Rate, 1.96, 2.04);
        }
        Assert.True(found > 0);
    }

    // ---- The other qualities, at 20 % ----

    [Theory]
    [InlineData("FragmentationRoundsAmmoPlayer", 10)]
    [InlineData("PermafrostBoltsAmmoPlayer", 10)]
    [InlineData("ShockburstShardsAmmoPlayer", 8)]
    public void Quality_adds_two_fragments(string ammo, int fragments)
    {
        if (!Ready || !HasBolts) return;
        int Flying(int quality)
        {
            var s = FineLoaded(ammo, quality, 1, 1, Still(390, 390));
            Use(s, 2, 2.02);
            return ((System.Collections.IList)Field(s, "_skillProjectiles")!).Count;
        }
        Assert.Equal((fragments, fragments + 2), (Flying(0), Flying(20)));
    }

    [Fact]
    public void Quality_adds_fifteen_Heat()
    {
        if (!Ready || !HasBolts) return;
        int Most(int quality)
        {
            var s = FineLoaded("RapidShotAmmoPlayer", quality, 1, 1, Still(390, 390));
            for (int k = 0; k < 50; k++) Use(s, 2 + k * 0.3, 2.29 + k * 0.3);
            return s.Heat(2 + 50 * 0.3);
        }
        Assert.Equal((26, 41), (Most(0), Most(20)));
    }

    [Fact]
    public void Quality_reloads_Explosive_Shot_faster()
    {
        if (!Ready || !HasBolts) return;
        double Reload(int quality) => (double)Call(FineLoaded("ExplosiveShotAmmoPlayer", quality, 1, 1, Still(390, 390)), "AmmoReloadSeconds", Skill)!;
        // One stat: the gem's own 30 % less reload speed and the quality's 20 % more make 10 % less.
        Assert.InRange(Reload(0) / Reload(20), 90 / 70.0 - 0.01, 90 / 70.0 + 0.01);
    }

    [Fact]
    public void Quality_makes_Armour_Piercing_Rounds_break_a_fifth_more_armour()
    {
        if (!Ready || !HasBolts) return;
        int Broken(int quality)
        {
            var z = Attacker(230, 200);
            var s = FineLoaded("ArmourPiercingBoltsAmmoPlayer", quality, 20, 1,
                z with { LevelStats = z.LevelStats! with { Armour = 100_000 }, Variety = z.Variety! with { ArmourRatio = null } });   // the level's armour, not the type's
            Use(s, 2, 2.9, target: 0);
            return 100_000 - s.MonsterArmour(0, 2.9);
        }
        Assert.Equal((3 * 845, 3 * 1014), (Broken(0), Broken(20)));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Quality_makes_Siege_Cascade_deal_forty_percent_more_of_its_bonus_against_immobilised_enemies()
    {
        if (!Ready || !HasBolts) return;
        double Ratio(int quality)
        {
            double One(int seed, bool frozen)
            {
                var s = FineLoaded("SiegeCascadeAmmoPlayer", quality, 1, seed, Still(240, 200));
                if (frozen) Freeze(s, 0, 99);
                return Use(s, 2, 5, target: 0, monsters: 1)[0].Life;
            }
            return Mean(k => One(k, true)) / Mean(k => One(k, false));
        }
        Assert.InRange(Ratio(0), 1.95, 2.05);
        Assert.InRange(Ratio(20), 2.34, 2.46);
    }

    // Its further quality (Advanced Thaumaturgy): active_skill_freeze_duration_+%_final, 2 for each percent.
    [Fact]
    public void The_further_quality_of_Hailstorm_Rounds_lengthens_its_freezes_by_forty_percent()
    {
        if (!Ready || !HasBolts) return;
        double Frozen(int quality)
        {
            var s = Fine("HailstormRoundsAmmoPlayer", quality, 20, 1, Still(240, 200));
            s.BonusPlayerStats["ascendancy_gemling_enable_thaumaturgy_quality_stats"] = 1;
            WornStats.Set(s, "_gemLevelStats", null!);
            WornStats.Call(s, "SetGemQuality", (byte)0);
            return (double)WornStats.Call(s, "FreezeLasts", Skill, null!, 2.0)!;
        }
        double plain = Frozen(0);
        double longer = Frozen(20);
        Assert.True(plain is > 3.9 and < 4.1 && Math.Abs(longer - plain * 1.4) < 0.03, $"{plain:0.###} s, with the quality {longer:0.###} s");
    }

    [Fact]
    public void Quality_lengthens_Plasma_Blasts_shock_by_thirty_percent()
    {
        if (!Ready || !HasBolts) return;
        double Shocked(int quality, int seed)
        {
            var s = FineLoaded("PlasmaBlastAmmoPlayer", quality, 1, seed, Still(215, 200, 1000));
            Charge(s, 4, 4.8, 30, 1);
            object a = Call(s, "SpellAilmentOf", 0)!;
            return (double)a.GetType().GetField("ShockFor")!.GetValue(a)!;
        }
        int seed = Enumerable.Range(1, 60).First(k => Shocked(0, k) > 0 && Shocked(20, k) > 0);
        Assert.InRange(Shocked(20, seed) / Shocked(0, seed), 1.29, 1.31);
    }

    [Fact]
    public void Quality_makes_the_ice_shards_chill_as_though_they_dealt_a_hundred_percent_more_damage()
    {
        if (!Ready || !HasBolts) return;
        // The explosion is all cold: three fifths of the bolt and two of its own. At level 20 it chills as though dealing 390 % more, with the
        // quality 490 %. Without the combat rules a chill slows by a tenth and the cold damage's share of the threshold; there is none under
        // 30 % and none over 50 %, so the roll must be one that both show.
        int hit = (int)Mean(k => Shard(20, 3, k), 10);
        (double Slow, double Share) Chill(int quality, int seed)
        {
            var s = FineLoaded("IceShardsAmmoPlayer", quality, 20, seed, Still(260, 200, hit * 11));
            Use(s, 2, 5, x: 30);
            int life = (int)s.MonsterLife(0);
            Call(s, "PlaceMonster", 0, (230, 200), 5.0);
            s.Tick(5.01);
            object a = Call(s, "SpellAilmentOf", 0)!;
            return ((double)a.GetType().GetField("Slow")!.GetValue(a)!, (life - s.MonsterLife(0)) / s.MonsterAilmentThreshold(0));
        }
        int one = Enumerable.Range(1, 80).First(k => Chill(0, k).Share is > 0.042 and < 0.066);
        var (plain, fine) = (Chill(0, one), Chill(20, one));
        Assert.Equal(plain.Share, fine.Share);
        Assert.Equal(0.1 + 4.9 * plain.Share, plain.Slow, 0.005);
        Assert.Equal(0.1 + 5.9 * fine.Share, fine.Slow, 0.005);
    }

    [Fact]
    public void Quality_makes_Emergency_Reload_ready_a_tenth_faster()
    {
        if (!Ready || !HasBolts) return;
        double Back(int quality)
        {
            var s = Fine("EmergencyReloadPlayer", quality, 1, 1, Still(390, 390));
            Use(s, 2, 2.1);
            Assert.Equal(0, s.SkillUsesLeft(Skill, 2.1));
            return s.CooldownEnds(Skill)!.Value - 2;
        }
        Assert.InRange(Back(0), 44.9, 45.2);
        Assert.InRange(Back(0) / Back(20), 1.09, 1.11);
    }

    [Fact]
    public void Quality_makes_Artillery_Ballista_pin_two_ninths_better()
    {
        if (!Ready || !HasBolts) return;
        // 600 % and 200 % more, summed: nine times against seven.
        double Pin(int quality)
        {
            var s = Fine("ArtilleryBallistaPlayer", quality, 1, 1, Still(260, 200));
            Use(s, 1, 2, x: 15);
            for (double t = 2; t < 8 && s.MonsterPinShare(0) == 0; t += 0.005) s.Tick(t);
            return s.MonsterPinShare(0);
        }
        Assert.True(Pin(0) > 0);
        Assert.InRange(Pin(20) / Pin(0), 9 / 7.0 - 0.02, 9 / 7.0 + 0.02);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("SiegeBallistaPlayer", null, 9)]
    [InlineData("MetaMortarCannonPlayer", "ExplosiveGrenadePlayer", 20)]
    public void Quality_gives_a_ballistas_explosion_a_fifth_more_area(string gem, string? inside, int units)
    {
        if (!Ready || !HasBolts) return;
        int Reach(int quality)
        {
            int far = 0;
            for (int y = (int)(units * 0.6); y < units * 1.4; y++)
            {
                var s = Qualified([gem], inside, quality, 1, 1, Still(240, 200), Still(240, 200 + y));
                Use(s, 1, 2, x: 15);
                // The first bolt or grenade alone, on the first enemy.
                var hits = Watch(s, 2, 9, 2);
                double burst = hits.Where(h => h.Monster == 0).Skip(inside is null ? 1 : 0).First().At;
                if (hits.Any(h => h.Monster == 1 && Math.Abs(h.At - burst) < 0.011)) far = y;
            }
            return far;
        }
        double wider = InstanceSessionPoe2.AreaCells(units) * (Math.Sqrt(1.2) - 1);
        Assert.InRange(Reach(20) - Reach(0), wider - 1.01, wider + 1.01);
    }

    [Fact]
    public void Riven_Armour_adds_its_damage_to_a_later_hit()
    {
        if (!Ready || !HasBolts) return;
        // The same fight with the same rolls, the Riven Armour taken away in one of them.
        (int Hit, double Riven) Later(bool riven)
        {
            var s = InFight(["HighVelocityRoundsAmmoPlayer", "ArmourPiercingBoltsAmmoPlayer"], 20, 1, Still(225, 200));
            uint other = InstanceGemsPoe2.GemSkillId(1);
            Use(s, 1, 2);
            FullyBreakArmour(s, 0, 100);
            Use(s, 2, 3, target: 0);
            double stored = s.MonsterRiven(0, 3);
            Assert.True(stored > 1);
            if (!riven) ((System.Collections.IDictionary)Field(s, "_riven")!).Clear();
            Use(s, 3, 4, skill: other, x: -20);
            return (Use(s, 4, 4.9, target: 0, monsters: 1, skill: other).Single().Life, stored);
        }
        var (with, amount) = Later(true);
        Assert.Equal(amount, with - Later(false).Hit, 1.01);
    }

    [Fact]
    public void Quality_makes_Stormblast_Bolts_penetrate_twenty_percent_lightning_resistance()
    {
        if (!Ready || !HasBolts) return;
        int Hit(int quality)
        {
            var z = Still(230, 200) with
            {
                LevelStats = new(60, Many, 10, 10, Accuracy: 0, Evasion: 0, Armour: 0),
                Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_lightning_damage_resistance_%"] = 60 }),
            };
            var s = FineLoaded("StormblastBoltsAmmoPlayer", quality, 20, 1, z);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.CombatRules = true;
            return Use(s, 2, 3, target: 0, monsters: 1)[0].Life;
        }
        // Three fifths of the impact are lightning, of which 40 % get through, or 60 %.
        Assert.InRange((double)Hit(20) / Hit(0), 0.76 / 0.64 - 0.015, 0.76 / 0.64 + 0.015);
    }
}
