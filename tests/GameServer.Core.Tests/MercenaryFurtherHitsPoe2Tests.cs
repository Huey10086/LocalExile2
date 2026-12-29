using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMercenaryPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Fights for the numbers of the Mercenary's further hits that follow no other hit: their element, reach and ailments. A
/// further set has the main set's conversion too: 60 % of the bolt and 40 % of its own are all of it.</summary>
[Collection(SharedState.Name)]
public class MercenaryFurtherHitsPoe2Tests
{
    static double Glacial(int seed)
    {
        var s = Loaded("GlacialBoltAmmoPlayer", 20, seed, Still(300, 300));
        Use(s, 2, 2.8, x: 30, y: 0, monsters: 1);
        Call(s, "PlaceMonster", 0, s.StandingObjects[0].Cell, 2.8);
        int life = (int)s.MonsterLife(0);
        var crystal = ((System.Collections.IList)Field(s, "_standing")!)[0];
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "BreakCrystal", crystal, false, 2.8)!) { }
        return life - (int)s.MonsterLife(0);
    }

    static double Lodged(int seed)
    {
        var s = Loaded("StormblastBoltsAmmoPlayer", 20, seed, Still(260, 260));
        Use(s, 2, 3, x: 40, y: 0, monsters: 1);
        Call(s, "PlaceMonster", 0, s.LodgedBolts[0].Cell, 3.0);
        int life = (int)s.MonsterLife(0);
        Call(s, "ExplodeLodged", ((System.Collections.IList)Field(s, "_lodged")!)[0], false, 3.01);
        return life - (int)s.MonsterLife(0);
    }

    static List<Loss> Plasma(int level, int seed, int y, List<string>? trace = null)
    {
        // Beside the bolt's way, near the wall at 240 where it explodes.
        var s = Loaded("PlasmaBlastAmmoPlayer", level, seed, Still(236, 200 + y));
        typeof(InstanceSessionPoe2).GetField("_walkable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(s, (Func<int, int, bool>)((x, _) => x < 240));
        if (trace is not null) s.MonsterTrace = trace.Add;
        return Charge(s, 4, 6, 60, 1);
    }

    static double Pulse(int seed)
    {
        var s = Loaded("ShockburstShardsAmmoPlayer", 20, seed, Still(201, 200), Still(201, 210));
        Shock(s, 0, 99);
        return Use(s, 2, 2.8, target: 0, monsters: 2).Where(l => l.Monster == 1).Sum(l => l.Life);
    }

    static double Second(string gem, int seed, double until, int x, int y, int dx, int dy) =>
        Use(Loaded(gem, 20, seed, Still(200 + x, 200), Still(200 + x + dx, 200 + y + dy)), 2, until, target: 0, monsters: 2).First(l => l.Monster == 1).Life;

    static double Mini(int seed) => SmallGrenadeHit(20, seed);

    static double Gas(int seed)
    {
        // It stands in the cloud but outside of the grenades' own bursts.
        var s = InFight(["ToxicGrenadePlayer", "ExplosiveGrenadePlayer"], 20, seed, Still(225, 200), Still(225, 226));
        Use(s, 1, 3.5, x: 25);
        return Use(s, 3.5, 8.5, x: 25, monsters: 2, skill: InstanceGemsPoe2.GemSkillId(1)).Where(l => l.Monster == 1).Max(l => l.Life);
    }

    [Theory]
    [InlineData("the explosion of Explosive Shot", "fire", 0.80)]
    [InlineData("Cluster Grenade's small grenades", "fire", 0.40)]   // their own; the set ignores the grenade's 20 % (IgnoredStats)
    [InlineData("the gas' explosion", "fire", 1.00)]
    [InlineData("Siege Ballista's explosion", "fire", 1.00)]
    [InlineData("the beam of Galvanic Rounds", "lightning", 1.00)]
    [InlineData("the pulse of Shockburst", "lightning", 1.00)]
    [InlineData("a bolt of Stormblast that lies", "lightning", 1.00)]
    [InlineData("the explosion of Plasma Blast", "lightning", 1.00)]
    [InlineData("an Ice Crystal of Glacial Bolt", "cold", 1.00)]
    [InlineData("an Ice Shard on the ground", "cold", 1.00)]
    public void The_further_hits_part_of_the_element_is_the_texts(string what, string element, double part)
    {
        if (!Ready || !HasBolts) return;
        Func<int, double> hit = what switch
        {
            "the explosion of Explosive Shot" => k => Second("ExplosiveShotAmmoPlayer", k, 2.9, 25, 0, 0, 20),
            "Cluster Grenade's small grenades" => Mini,
            "the gas' explosion" => Gas,
            "Siege Ballista's explosion" => k => Watch(Ballista("SiegeBallistaPlayer", 20, k, Still(260, 200)), 2, 5, 1)[1].Life,
            "the beam of Galvanic Rounds" => k => Second("GalvanicRoundsAmmoPlayer", k, 2.4, 25, 0, 0, 8),
            "the pulse of Shockburst" => Pulse,
            "a bolt of Stormblast that lies" => Lodged,
            "the explosion of Plasma Blast" => k => Plasma(20, k, 15)[0].Life,
            "an Ice Crystal of Glacial Bolt" => Glacial,
            _ => k => Shard(20, 3, k),
        };
        Assert.InRange(PartOf(element, hit), part - 0.05, part + 0.05);
    }

    [Fact]
    public void Plasma_Blasts_explosion_reaches_the_texts_three_metres()
    {
        if (!Ready || !HasBolts) return;
        // 32 units are 29.4 cells; the bolt ends within a cell or two of the wall.
        foreach (int level in new[] { 1, 20 })
        {
            Assert.NotEmpty(Plasma(level, 1, 25));
            Assert.Empty(Plasma(level, 1, 36));
        }
    }

    // The shots' own data: 70 % slower, back at 160 % a second after the contact. Its ammunition's has no slowdown.
    [Theory]
    [InlineData("PermafrostBoltsAmmoPlayer")]
    [InlineData("ExplosiveShotAmmoPlayer")]
    public void A_shot_slows_the_walk_by_its_own_record(string ammo)
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded(ammo, 20, 1, Still(230, 200));
        double slowest = 1;
        s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(Skill), s.MonsterId(0), 230, 200), 2);
        for (double t = 2; t < 3; t += 0.01)
        {
            s.Tick(t);
            slowest = Math.Min(slowest, s.Walk.Pace?.At(t) ?? 1);
        }
        Assert.Equal(0.3, slowest, 3);
    }

    // "Pierces all targets, exploding when it hits terrain": the bolt's own hit, then the explosion's.
    [Fact]
    public void Plasma_Blast_explodes_at_the_wall_behind_the_enemy_it_went_through()
    {
        if (!Ready || !HasBolts) return;
        // The wall is four cells behind the enemy, less than the bolt flies between two ticks: the two hits may come with one of them.
        var trace = new List<string>();
        Plasma(20, 1, 0, trace);
        var hits = trace.Where(l => l.StartsWith("lab-hit ", StringComparison.Ordinal)).ToList();
        Assert.True(hits.Count == 2 && hits.Select(l => l.Split(' ')[3]).Distinct().Count() == 2, string.Join("\n", trace));
    }

    [Theory]
    [InlineData(1, 20)]
    [InlineData(20, 26)]
    public void Oil_Grenades_burst_reaches_as_far_as_the_text_says(int level, int units)
    {
        if (!Ready || !HasBolts) return;
        int cells = units;
        var hits = Use(InFight("OilGrenadePlayer", level, 1, Still(220, 200 + cells - 1), Still(220, 200 - cells - 6)), 1, 4, x: 20, monsters: 2);
        Assert.Equal([0], hits.Select(h => h.Monster).Distinct());
    }

    [Theory]
    [InlineData(1, 2.0)]
    [InlineData(20, 2.57)]
    public void Hailstorm_builds_up_the_texts_freeze_and_chills_as_much_stronger(int level, double times)
    {
        if (!Ready || !HasBolts) return;
        (double Built, double Slow, double Share) Fight(int life)
        {
            var s = Loaded("HailstormRoundsAmmoPlayer", level, 1, Still(230, 200, life));
            // Until the first hit alone.
            for (double t = 2; t < 4; t += 0.01)
            {
                if (t == 2) { var c = s.MonsterCell(0, 2); s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(Skill), s.MonsterId(0), c.X, c.Y), 2); s.Handle(Convert.FromHexString("01AC00"), 2); }
                s.Tick(t);
                if ((int)s.MonsterLife(0) >= life) continue;
                object a = Call(s, "SpellAilmentOf", 0)!;
                double Of(string field) => (double)a.GetType().GetField(field)!.GetValue(a)!;
                return (Of("Buildup") / (life - (int)s.MonsterLife(0)), Of("Slow"), (life - (int)s.MonsterLife(0)) / s.MonsterAilmentThreshold(0));
            }
            return default;
        }
        var (built, slow, share) = Fight(100_000);
        Assert.InRange(built, 0.8 * times * 0.95, 0.8 * times * 1.05);              // 80 % of it is cold
        // (0.1 + the cold's share of the threshold) as many times, shown from 30 % on: a hit of about a tenth of the life.
        (_, slow, share) = Fight(level == 1 ? 400 : 2500);
        Assert.True((0.1 + 0.8 * share) * times > 0.3);
        Assert.InRange(slow, (0.1 + 0.8 * share) * times - 0.01, (0.1 + 0.8 * share) * times + 0.01);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Permafrost_Bolts_chill_as_much_stronger_as_the_text_says(int level)
    {
        if (!Ready || !HasBolts) return;
        // One bolt alone; at level 1 three times, at level 20 6.04 times.
        double times = level == 1 ? 3 : 6.04;
        int life = level == 1 ? 1500 : 1_000_000;
        var s = Loaded("PermafrostBoltsAmmoPlayer", level, 1, Still(204, 200, life));
        Use(s, 2, 2.02, target: 0);
        var flying = (System.Collections.IList)Field(s, "_skillProjectiles")!;
        while (flying.Count > 1) flying.RemoveAt(0);
        To(s, 2.03, 2.6);
        double share = (life - s.MonsterLife(0)) / s.MonsterAilmentThreshold(0);
        Assert.True(share > 0);
        object a = Call(s, "SpellAilmentOf", 0)!;
        double slow = (double)a.GetType().GetField("Slow")!.GetValue(a)!, whole = (0.1 + 0.8 * share) * times;
        Assert.InRange(slow, Math.Min(0.5, whole) - 0.01, Math.Min(0.5, whole) + 0.01);
        if (level == 1) Assert.InRange(whole, 0.3, 0.49);                // neither unseen nor at the most
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(0, 0.70, 5.0)]
    [InlineData(1, 1.00, 3.8)]
    public void Galvanic_Rounds_and_their_beam_shock_as_often_as_the_text_says(int monster, double lightning, double times)
    {
        if (!Ready || !HasBolts) return;
        // Without the combat rules the chance is the lightning damage's share of the threshold, times 1 + 400 %, or for the beam 280 %.
        double expected = 0;
        int shocked = 0;
        for (int seed = 1; seed <= 200; seed++)
        {
            var s = Loaded("GalvanicRoundsAmmoPlayer", 20, seed, Still(225, 200, 600), Still(225, 208, 600));
            Use(s, 2, 2.4, target: 0);
            expected += Math.Min(1, (600 - s.MonsterLife(monster)) * lightning / s.MonsterAilmentThreshold(monster) * times);
            object a = Call(s, "SpellAilmentOf", monster)!;
            if ((double)a.GetType().GetField("ShockUntil")!.GetValue(a)! > 2.4) shocked++;
        }
        Assert.InRange(expected, 40, 160);
        Assert.InRange(shocked / expected, 0.8, 1.2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Incendiary_Shot_builds_up_four_times_the_Flammability(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded("IncendiaryShotAmmoPlayer", level, 1, Still(204, 200));
        int life = Use(s, 2, 2.6, x: 4, monsters: 1).Sum(l => l.Life);
        Assert.InRange(s.MonsterFlammability(0, 2.6) * s.MonsterAilmentThreshold(0) / 100 / life, 0.8 * 4 * 0.95, 0.8 * 4 * 1.05);
    }

    [Fact]
    public void Galvanic_Rounds_beam_reaches_and_chains_four_metres()
    {
        if (!Ready || !HasBolts) return;
        // The bolt strikes the first; from there and from each it strikes the beam goes 40 cells and the target's own size.
        int[] Struck(params int[] y) => [.. Use(Loaded("GalvanicRoundsAmmoPlayer", 20, 1, [Still(225, 200), .. y.Select(k => Still(225, 200 + k))]), 2, 2.6, target: 0, monsters: y.Length + 1)
            .Select(l => l.Monster).Distinct().Order()];
        Assert.Equal([0, 1, 2], Struck(38, 76));
        Assert.Equal([0], Struck(48));
        Assert.Equal([0, 1], Struck(38, 86));
    }

    // ---- the walls of Glacial Bolt and the monsters ----

    // A monster behind the walls' middle, put there so long after they rose, that walks at the player: how many crystals stood and still stand
    // a second later, what the first explosion took from it, and how near it came to a crystal that stands.
    static (int Before, int After, int Lost, double Nearest) Walks(int pushiness, int level, double late, int seed = 1)
    {
        var z = Attacker(300, 200);
        z = z with { Variety = z.Variety! with { Pushiness = pushiness, MaxAgroRange = 200 } };
        var s = InFight("GlacialBoltAmmoPlayer", level, seed, z);
        const int w = 460;
        var ground = new byte[w * w];
        Array.Fill(ground, (byte)9);
        s.WalkArea = GameServer.Core.World.Poe2Pathfinder.Area.FromGrid(ground, w, w);
        Use(s, 1, 2);
        double rose = 0;
        Use(s, 2, 2.6, x: 30, each: t => { if (rose == 0 && s.StandingObjects.Count > 0) { rose = t; Call(s, "PlaceMonster", 0, (330, 200), t); } });
        Assert.True(rose > 0);
        // Again, with the monster put beside the crystals at the right time.
        s = InFight("GlacialBoltAmmoPlayer", level, seed, z);
        s.WalkArea = GameServer.Core.World.Poe2Pathfinder.Area.FromGrid(ground, w, w);
        Use(s, 1, 2);
        Call(s, "PlaceMonster", 0, (330, 200), 2.0);
        Use(s, 2, rose + 0.02, x: 30);
        int before = s.StandingObjects.Count;
        To(s, rose + 0.02, rose + late);
        // The walls open like a V towards it: the first cell before their middle that is outside every body (4 and its own 3), so it
        // has not to walk out of one first.
        int middle = s.StandingObjects.Min(o => o.Cell.X);
        int place = Enumerable.Range(middle, 60).First(x => s.StandingObjects.All(o => Math.Pow(o.Cell.X - x, 2) + Math.Pow(o.Cell.Y - 200, 2) > 49));
        Call(s, "PlaceMonster", 0, (place, 200), rose + late);
        double nearest = 99;
        _way = $"crystals {string.Join(' ', s.StandingObjects.Select(o => o.Cell))}, way";
        int life = (int)s.MonsterLife(0), lost = 0;
        for (double t = rose + late; t < rose + late + 1; t += 0.01)
        {
            s.Tick(t);
            var at = s.MonsterCell(0, t);
            if (s.StandingObjects.Count > 0) nearest = Math.Min(nearest, s.StandingObjects.Min(o => Math.Sqrt(Math.Pow(o.Cell.X - at.X, 2) + Math.Pow(o.Cell.Y - at.Y, 2))));
            if (lost == 0) lost = life - (int)s.MonsterLife(0);
            if (!_way.EndsWith($"{at}")) _way += $" {at}";
        }
        return (before, s.StandingObjects.Count, lost, nearest);
    }

    private static string _way = "";      // the crystals and the monster's cells, for the message

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Larger_monsters_break_the_Ice_Crystals_in_their_way_and_smaller_ones_do_not(int level)
    {
        if (!Ready || !HasBolts) return;
        // The crystals' own pushiness is 40, and a mover's must be more than 9 above it.
        var small = Walks(49, level, 0.6);
        Assert.True(small.Before > 2);
        Assert.Equal((small.Before, 0), (small.After, small.Lost));
        Assert.True(small.Nearest >= 4, $"{small.Nearest}: {_way}");                       // it does not walk through one
        var large = Walks(50, level, 0.6);
        Assert.True(large.After < large.Before, $"{large.After} of {large.Before} left, nearest {large.Nearest}: {_way}");
        Assert.True(large.Lost > 0);
        // One that a monster breaks in its first half second deals 80 % less.
        Assert.InRange(Mean(k => Walks(50, level, 0.05, k).Lost) / Mean(k => Walks(50, level, 0.6, k).Lost), 0.18, 0.22);
    }
}
