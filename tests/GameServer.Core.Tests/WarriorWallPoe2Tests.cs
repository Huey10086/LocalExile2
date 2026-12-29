using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shield Wall (InstanceSessionPoe2.WarriorWall.cs). The player stands at (200, 200) and raises it to the right.</summary>
public class WarriorWallPoe2Tests
{
    const string Wall = "ShieldWallPlayer", Quake = "EarthquakePlayer", Cry = "InfernalCryPlayer", Charge = "ShieldChargePlayer";

    // A mace and a tower shield.
    static InstanceSessionPoe2 Raise(int level, int quality, IReadOnlyList<Poe2Monster> monsters, params (string, int)[] others) =>
        Fight(Wall, level, quality, monsters, wear: [Base(5), Base(28)], others: others);

    static List<(double At, int Monster, double Life)> Put(InstanceSessionPoe2 s, int monsters, double from = 1, double until = 3) => Hits(s, from, until, monsters, aim: (20, 0));

    static void Near(double expected, double actual, double part = 0.01) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_raises_eleven_segments_across_the_aim_for_six_seconds_and_strikes_nobody(int level)
    {
        if (!Ready) return;
        var s = Raise(level, 0, [Still(206, 200)]);
        Assert.Empty(Put(s, 1));
        var wall = s.ShieldWallSegments;
        Assert.Equal(Enumerable.Range(-5, 11).Select(k => 200 + 7 * k), wall.Select(o => o.Cell.Y).Order());
        Assert.Equal([205], wall.Select(o => o.Cell.X).Distinct());      // the clip's contact, 49.3 units ahead (0x14203dc10)
        double first = wall.Min(o => o.From);
        Assert.Equal(first + 0.04 * 5, wall.Max(o => o.From), 3);
        Assert.All(wall, o => Assert.Equal(first + 6, o.Until, 3));
        Assert.Empty(Hits(s, 3, first + 6.1, 1));       // its time is up: no explosion
        Assert.Empty(s.ShieldWallSegments);
    }

    // With nothing opened: without them a tester saw no wall at all (2026-12-27).
    [Fact]
    public void The_client_gets_every_segment()
    {
        if (!Ready) return;
        var s = Raise(1, 0, [Still(300, 300)]);
        s.Untried = InstanceSessionPoe2.UntriedFrom("");
        string type = InstanceEntities.ObjectTypeHash(InstanceSessionPoe2.ShieldWallObject).ToString("X8");
        Assert.Equal(11, Use(s, 1, 3, 20).Count(m => m.Message is [0x02, 0xf7, ..] && Convert.ToHexString(m.Message).Contains(type)));
        Assert.Equal(11, s.ShieldWallSegments.Count);
    }

    // The real client on 2026-12-27: from (0, 0) along the wall to (24, -27), round its end by (34, -25) and back to (34, 8), still on his way 2.3 s
    // after the use. The server went straight through.
    [Fact]
    public void He_goes_round_his_own_wall()
    {
        if (!Ready) return;
        var s = Raise(1, 0, [Still(400, 400)], ("RollingSlamPlayer", 1));
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        Hits(s, 1, 2.4, 1, aim: (39, 39));
        var wall = s.ShieldWallSegments.Select(o => o.Cell).ToList();
        Assert.Equal(11, wall.Count);
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 39, 39), 2.4);
        s.Handle(Release, 2.47);
        var way = new List<(double At, int X, int Y)>();
        for (double t = 2.48; t < 4.6; t += 0.02) { s.Tick(t); var c = s.PlayerCellAt(t); way.Add((t - 2.4, c.X - 200, c.Y - 200)); }
        string told = string.Join(' ', way.Where((_, k) => k % 5 == 0).Select(w => $"{w.At:0.0}:{w.X},{w.Y}"));
        Assert.True(way.Max(w => Math.Abs(w.X - w.Y)) is > 45 and < 65, told);       // round an end: 51 and 59 in the client
        Assert.Equal(11, s.ShieldWallSegments.Count);                                 // no slam yet
        // Once out of the middle segment he touches none.
        var free = way.SkipWhile(w => wall.Any(o => Apart(o, w) < 6)).ToList();
        Assert.True(free.Count > 80, told);
        Assert.True(free.All(w => wall.All(o => Apart(o, w) > 5)), told);
        static double Apart((int X, int Y) o, (double At, int X, int Y) w) => Math.Sqrt(Math.Pow(o.X - 200 - w.X, 2) + Math.Pow(o.Y - 200 - w.Y, 2));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Two_walls_stand_and_the_oldest_goes_for_a_third(int level)
    {
        if (!Ready) return;
        var s = Raise(level, 0, [Still(300, 300)]);
        foreach (int k in (int[])[0, 1, 2]) Put(s, 1, 1 + 1.5 * k, 2.5 + 1.5 * k);
        Assert.Equal([2, 3], s.ShieldWallSegments.Select(o => o.Wall).Distinct().Order());
    }

    // The segments explode away from the player: 40 units ahead over 160 degrees, 14 all round.
    [Theory]
    [InlineData(1, Quake)]
    [InlineData(20, Quake)]
    [InlineData(1, Cry)]
    [InlineData(20, Cry)]
    [InlineData(1, Charge)]
    [InlineData(20, Charge)]
    public void A_slam_a_warcry_and_shield_charge_shatter_it(int level, string by)
    {
        if (!Ready) return;
        var s = Raise(level, 0, [Still(300, 300)], (by, 1));
        Put(s, 1);
        Assert.Equal(11, s.ShieldWallSegments.Count);
        var log = new List<string>();
        s.MonsterTrace = log.Add;
        Hits(s, 3, 5, 1, aim: (20, 0), slot: 1);
        Assert.True(s.ShieldWallSegments.Count < 11, $"{s.ShieldWallSegments.Count} left");
        // The lab's log names every shattered segment, when, and by what.
        var told = log.Where(l => l.StartsWith("lab-wall ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
        Assert.Equal(11 - s.ShieldWallSegments.Count, told.Count);
        Assert.All(told, l =>
        {
            Assert.Equal(by == Quake ? "slam" : by == Cry ? "cry" : "charge", l[7]);
            Assert.InRange(double.Parse(l[3], System.Globalization.CultureInfo.InvariantCulture), 3, 5);
            Assert.Equal(by == Cry, l[8] == "0");
            Assert.NotEqual("0", l[10]);
        });
    }

    // Fortifying Cry (patch 0.5.0): raising the wall spends nothing, shattering it one, for a Shield Wave around each segment; the waves of
    // one wall hit an enemy once.
    [Theory]
    [InlineData(1, 3, 5)]
    [InlineData(20, 85, 128)]
    public void A_wall_shattered_after_Fortifying_Cry_spends_one_and_waves_once(int level, int low, int high)
    {
        if (!Ready) return;
        const string Fortifying = "FortifyingCryPlayer";
        // A unique has 20 Power: four Shield Waves. The slam shatters; the enemy is beside the middle segments.
        (double Lost, int Raised, int Left) Shattered(bool cry)
        {
            var s = Fight(Wall, level, 0, [Still(206, 200, rarity: MonsterRarity.Unique)], wear: [Base(5), Base(28)], added: 0, others: [(Fortifying, level), (Quake, 1)]);
            if (cry) Hits(s, 1, 3, 1, aim: (1, 0), slot: 1);
            Assert.Equal(cry ? 4 : 0, s.EmpoweredAttacks);
            Put(s, 1, 3, 5);
            int raised = s.EmpoweredAttacks;
            Assert.Equal(11, s.ShieldWallSegments.Count);
            double lost = Hits(s, 5, 7, 1, aim: (20, 0), slot: 2).Sum(h => h.Life);
            Assert.True(s.ShieldWallSegments.Count < 10, $"{s.ShieldWallSegments.Count} left");      // more than one was in the slam
            return (lost, raised, s.EmpoweredAttacks);
        }
        var (plain, cried) = (Shattered(false), Shattered(true));
        Assert.Equal((4, 3), (cried.Raised, cried.Left));
        var wave = PresetWorldPoe2.Gems.Triggered("FortifyingCryShockwavePlayer")!.At(level)!.Combat!.Sets![0];
        var world = Raise(level, 0, [Still(206, 200)]);
        var (armour, _) = ((int, int))WornStats.Call(world, "OffHandDefences")!;
        double one = (low + 5 * armour / 15 + high + 7 * armour / 15) / 2.0 * (1 + wave.Multiplier / 10_000.0);
        Assert.InRange(cried.Lost - plain.Lost, one * 0.8 - 2, one * 1.2 + 2);       // one wave, not one a segment
    }

    // The explosions are hits of the player's attack: they leech.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_shattered_wall_leeches_mana(int level)
    {
        if (!Ready) return;
        // With the combat rules, for without them it is no leech but mana at once; the pool stays open, for a full one ends the leech.
        var s = Fight(Wall, level, 0, [Still(206, 200)], wear: [Base(5), Base(28)], rules: true, made: new Dictionary<string, int> { ["base_maximum_mana"] = 100_000 }, others: (Cry, 1));
        s.BonusPlayerStats["base_mana_leech_from_physical_attack_damage_permyriad"] = 1000;
        s.SetPools(mana: 1000);
        Put(s, 1);
        Assert.Equal(0, s.LeechLeft.Mana);
        double mana = 0;
        Hits(s, 3, 3.1, 1, aim: (1, 0), slot: 1);
        for (double t = 3.1; t < 5; t += 0.1)
        {
            Hits(s, t, t + 0.1, 1);
            mana = Math.Max(mana, s.LeechLeft.Mana);
        }
        Assert.True(mana > 0);
    }

    // "100% more Damage if destroyed by your Skills", 140 % at 20 % quality.
    [Theory]
    [InlineData(1, 0, 0.65, 2.0)]
    [InlineData(20, 0, 2.35, 2.0)]
    [InlineData(1, 20, 0.65, 2.4)]
    [InlineData(20, 20, 2.35, 2.4)]
    public void Each_segment_deals_the_text_s_damage_doubled_by_the_player_s_skill(int level, int quality, double share, double more)
    {
        if (!Ready) return;
        // Beside the middle segment alone; the cry deals none.
        var s = Raise(level, quality, [Still(206, 200)], (Cry, 1));
        Put(s, 1);
        var ends = s.ShieldWallSegments;
        var hits = Hits(s, 3, 5, 1, aim: (1, 0), slot: 1);
        int within = ends.Count(o => Reaches(o.Cell, (206, 200), ((Poe2ClientReach.Body)WornStats.Call(s, "MonsterBody", 0)!).TargetingSize));
        Assert.True(within > 0);
        // 10 000 flat physical damage at the gem's share, and what the shield gives, which is little beside it.
        Near(within * share * more * 10_000, hits.Sum(h => h.Life), 0.05);
    }

    static bool Reaches((int X, int Y) segment, (int X, int Y) enemy, double body)
    {
        double dx = enemy.X - segment.X, dy = enemy.Y - segment.Y, far = Math.Sqrt(dx * dx + dy * dy);
        return dx >= far * Math.Cos(80 * Math.PI / 180) && far <= InstanceSessionPoe2.AreaCells(40) + InstanceSessionPoe2.AreaSlack + body
            || far <= InstanceSessionPoe2.AreaCells(14) + InstanceSessionPoe2.AreaSlack + body;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_explodes_away_from_the_player(int level)
    {
        if (!Ready) return;
        var s = Raise(level, 0, [Still(235, 200), Still(170, 200), Still(250, 200)], (Cry, 1));
        Put(s, 3);
        Assert.Equal([0], Hits(s, 3, 5, 3, aim: (1, 0), slot: 1).Select(h => h.Monster).Distinct());
    }

    // ---- What enemies do to it ----

    // A monster 20 cells behind the wall that wants the player, on open ground. Once the wall stands he goes 25 cells back from it
    // (StepBack), so that no blow reaches him past it.
    static void StepBack(InstanceSessionPoe2 s, double at) => s.Walk.Place(180, 200, at);

    static InstanceSessionPoe2 Attacked(int level, int pushiness, int damage, int x = 225, int speed = 14)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 1000, MaximumAttackDistance: 7, MovementSpeed: speed, MaxAgroRange: 200, ObjectSize: 3) { Pushiness = pushiness };
        var s = Raise(level, 0, [new(variety.Id, 1736, 1, new MonsterObjectPoe2(x, 200, 100_000_000, MonsterObjectPoe2.BaseComponents), variety, null,
            new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777))]);
        const int w = 20 * 23;
        var cells = new byte[w * w];
        Array.Fill(cells, (byte)5);
        s.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, w, w);
        Func<int, int, bool> open = (x, y) => x is >= 0 and < w && y is >= 0 and < w;
        WornStats.Set(s, "_walkable", typeof(InstanceSessionPoe2).GetMethod("WithIceWalls", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [open])!);
        return s;
    }

    // ShieldBarricade.ot: blocking, and it dies when something larger pushes it.
    [Theory]
    [InlineData(40, false)]
    [InlineData(60, true)]
    public void It_holds_a_small_monster_and_a_large_one_breaks_through(int pushiness, bool through)
    {
        if (!Ready) return;
        var s = Attacked(20, pushiness, 1);
        Put(s, 1, 1, 2.5);
        var wall = s.ShieldWallSegments;
        Assert.Equal(11, wall.Count);
        StepBack(s, 2.5);
        int line = wall[0].Cell.X;
        double nearest = double.MaxValue;
        for (double t = 2.5; t < wall.Min(o => o.Until) - 0.1; t += 1 / 30.0) { s.Tick(t); nearest = Math.Min(nearest, s.MonsterPosition(0, t).X); }
        Assert.Equal(through, nearest < line);
        Assert.Equal(through, s.ShieldWallSegments.Count < 11);
    }

    // The wall comes up under one that walks so slowly that it is on one cell for longer than a tenth of a second: it walks all the same.
    [Fact]
    public void A_large_monster_that_walks_slowly_breaks_a_segment_as_it_comes_up()
    {
        if (!Ready) return;
        int met = 0;
        foreach (int x in Enumerable.Range(204, 10))
        {
            var s = Attacked(20, 60, 1, x, speed: 1);
            var walk = WalkOf(s);
            Func<double, IEnumerable<(double, double)>> inIt = t => s.ShieldWallSegments.Where(o => t >= o.From && walk.Walking
                && Poe2Bodies.Blocks(walk.KnownCell(t), 3, new(o.Cell.X, o.Cell.Y, (int)InstanceSessionPoe2.ShieldWallSize))).Select(o => (o.From, t));
            Use(s, 1, 1.9, 20);
            StepBack(s, 1.9);
            int whole = s.ShieldWallSegments.Count;
            for (double t = 1.9; t < 6; t += 1 / 30.0)
            {
                bool walked = walk.Walking;     // it may set out in this tick
                s.Tick(t);
                if (walked) Assert.Empty(inIt(t));
            }
            if (s.ShieldWallSegments.Count < whole) met++;
        }
        Assert.True(met > 0);
    }

    static MonsterWalk WalkOf(InstanceSessionPoe2 s) =>
        (MonsterWalk)((System.Collections.IList)WornStats.Get(s, "_monsterStates")!)[0]!.GetType().GetField("Walk")!.GetValue(((System.Collections.IList)WornStats.Get(s, "_monsterStates")!)[0])!;

    // "Wall segments have {0} maximum Life", "Enemies can attack your wall segments": four blows of a little more than a quarter each.
    [Theory]
    [InlineData(1, 36)]
    [InlineData(20, 12_714)]
    public void An_enemy_strikes_a_segment_until_its_life_is_gone(int level, int life)
    {
        if (!Ready) return;
        int blow = life / 4 + 1;
        var s = Attacked(level, 40, blow);
        Put(s, 1, 1, 1.9);
        Assert.Equal(Enumerable.Repeat((double)life, 11), s.ShieldWallLife);
        StepBack(s, 1.9);
        var seen = new List<double>();
        for (double t = 1.9; t < 7.5 && s.ShieldWallSegments.Any(o => o.Cell.Y == 200); t += 1 / 60.0)
        {
            double left = s.ShieldWallSegments.Zip(s.ShieldWallLife).First(p => p.First.Cell.Y == 200).Second;
            if (seen.Count == 0 || seen[^1] != left) seen.Add(left);
            s.Tick(t);
        }
        Assert.Equal([life, life - blow, life - 2 * blow, life - 3 * blow], seen);
        Assert.True(s.MonsterLife(0) < 100_000_000);       // and it explodes
    }

    // What a monster loses when an enemy breaks the segment at a cell.
    static int Lost(InstanceSessionPoe2 s, int monster, (int X, int Y) cell, double at)
    {
        var segment = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_shieldWall", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!)
            .Cast<object>().First(o => ((int X, int Y))o.GetType().GetProperty("Cell")!.GetValue(o)! == cell);
        int before = s.MonsterLife(monster);
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "EnemyStrikesWall", segment, 1e9, at)!).Count();
        return before - s.MonsterLife(monster);
    }

    // "80% less Damage if destroyed by something other than you in the first 0.5 seconds"; after that the plain damage.
    [Theory]
    [InlineData(1, 0.65)]
    [InlineData(20, 2.35)]
    public void One_that_an_enemy_breaks_early_deals_a_fifth(int level, double share)
    {
        if (!Ready) return;
        double Broken(double after)
        {
            var s = Raise(level, 0, [Still(206, 200)]);
            Put(s, 1, 1, 1.02);
            for (double t = 1.02; t < 3 && s.ShieldWallSegments.Count == 0; t += 1 / 60.0) s.Tick(t);
            var middle = s.ShieldWallSegments.First(o => o.Cell.Y == 200);
            s.Tick(middle.From + after);
            return Lost(s, 0, middle.Cell, middle.From + after);
        }
        Near(share * 10_000, Broken(0.6), 0.05);
        Near(0.2, Broken(0.4) / Broken(0.6));
    }

    // Fortress: the wall's length, doubled, is a circle round its middle, and what it deals falls by the support's own line.
    [Theory]
    [InlineData(1, "Fortress I", 0.6)]
    [InlineData(20, "Fortress II", 0.7)]
    public void Fortress_lays_it_in_a_circle(int level, string support, double hits)
    {
        if (!Ready) return;
        Poe2Monster[] both = [Still(206, 200), Still(235, 200)];
        var s = Fight(Wall, level, 0, both, wear: [Base(5), Base(28)], support: support);
        Put(s, 2);
        var plain = Raise(level, 0, both);
        Put(plain, 2);
        var middle = plain.ShieldWallSegments.First(o => o.Cell.Y == 200).Cell;
        var wall = s.ShieldWallSegments;
        Assert.Equal(20, wall.Select(o => o.Cell).Distinct().Count());
        Assert.All(wall, o => Assert.Equal(140 / (2 * Math.PI), Math.Sqrt(Math.Pow(o.Cell.X - middle.X, 2) + Math.Pow(o.Cell.Y - middle.Y, 2)), 1.0));
        // One segment each, a monster close before it.
        Assert.Equal(hits, Lost(s, 1, wall.MaxBy(o => o.Cell.X).Cell, 3) / (double)Lost(plain, 0, middle, 3), 0.02);
    }
}
