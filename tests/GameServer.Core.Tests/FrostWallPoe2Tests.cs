using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Frost Wall's Ice Crystals (InstanceSessionPoe2.FrostWall.cs).</summary>
public class FrostWallPoe2Tests
{
    const double Cells = InstanceSessionPoe2.CellsPerRadiusUnit;

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight("FrostWallPlayer", level, monsters, CharacterClass.Sorceress, [], "FireballPlayer");
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.9999));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        s.CombatRules = true;
        return s;
    }

    static Poe2Gems.LevelSet Row(int level, int set) => Gem("FrostWallPlayer").At(level)!.Combat!.Sets!.First(x => x.Set == set);

    // "Wall is {0} metres long", "Ice Crystal has {0} maximum Life", "Ice Crystal duration is 8 seconds"; it comes up from the middle
    // outwards and hurts nobody.
    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 9)]
    public void A_wall_of_crystals_comes_up_and_melts(int level, int count)
    {
        if (!Ready) return;
        var s = World(level, Still(230, 205));
        Use(s, 1, 4, 30);
        var wall = s.FrostWallCrystals;
        Assert.Equal(count, wall.Count);
        Assert.All(wall, o => Assert.Equal((230, (double)Row(level, 0).Stats["frost_wall_maximum_life"]), (o.Cell.X, o.Left)));
        double length = Row(level, 0).Stats["wall_maximum_length"];
        Assert.InRange(wall.Max(o => o.Cell.Y) - wall.Min(o => o.Cell.Y), length - 1.01, length + 1.01);
        Assert.Equal((count - 1) / 2 * 0.15, wall.Max(o => o.From) - wall.Min(o => o.From), 6);
        Assert.Equal(0, Lost(s, 0));
        double end = wall[0].Until;
        Assert.Equal(8, end - wall[0].From, 6);
        Run(s, 4, end - 0.1);
        Assert.Equal(count, s.FrostWallCrystals.Count);
        Run(s, end - 0.1, end + 0.1);
        Assert.Empty(s.FrostWallCrystals);
        Assert.Equal(0, Lost(s, 0));                       // melted, not broken
    }

    [Theory]
    [InlineData(1, 40, 0)]
    [InlineData(20, 40, 0)]
    [InlineData(20, 40, 3)]
    public void The_crystals_have_more_life(int level, int more, int perFive)
    {
        if (!Ready) return;
        var s = World(level, Still(230, 205));
        s.BonusPlayerStats["base_cold_damage_resistance_%"] = 103;
        s.BonusPlayerStats["ice_crystal_maximum_life_+%"] = more;
        if (perFive != 0) s.BonusPlayerStats["ice_crystal_maximum_life_+%_per_5%_cold_resistance"] = perFive;
        int fives = s.PlayerResistance(Poe2DamageType.Cold, 1) / 5;
        Assert.True(fives > 0);
        Use(s, 1, 4, 30);
        double life = Row(level, 0).Stats["frost_wall_maximum_life"] * (100 + more + perFive * fives) / 100.0;
        Assert.NotEmpty(s.FrostWallCrystals);
        Assert.All(s.FrostWallCrystals, o => Assert.Equal(life, o.Left, 1.0));
    }

    // "The Crystals explode if sufficiently damaged": Fireballs wear one down by their damage, and it bursts for the wall's cold damage
    // within 2 metres. With a Lightning Infusion a second explosion reaches 2.8 metres.
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void A_broken_crystal_explodes(int level, bool infused)
    {
        if (!Ready) return;
        int near = (int)(20 * Cells) - 1, far = (int)(28 * Cells) - 1, beyond = (int)(28 * Cells) + 8;
        var s = World(level, Still(230 + near, 200, level: 1), Still(230 + far, 200, level: 1), Still(230 + beyond, 200, level: 1));
        if (infused) _ = s.GainInfusion(InfusionPoe2.Lightning, 1, 0.9).Count();
        Use(s, 1, 3, 30);
        var middle = s.FrostWallCrystals.Single(o => o.Cell == (230, 200));
        int cold = Row(level, 0).Damage["cold"].Max, lightning = infused ? Row(level, 1).Damage["lightning"].Max : 0;
        double left = middle.Left, t = 3;
        var fire = Gem("FireballPlayer").At(1)!.Combat!.Sets![0].Damage["fire"];
        Use(s, t, t += 1.5, 30, slot: 1);
        double hit = left - (s.FrostWallCrystals.Where(o => o.Cell == (230, 200)).Select(o => (double?)o.Left).SingleOrDefault() ?? left);
        Assert.InRange(hit, fire.Max, 2 * fire.Max);        // the projectile, and its explosion
        Assert.Equal(0, Lost(s, 0));
        // The rest of its life at once: the crystal's own life left at a point.
        s.LeaveFrostWallLife(230, 200, 1);
        Use(s, t, t += 1.5, 30, slot: 1);
        Assert.DoesNotContain(s.FrostWallCrystals, o => o.Cell == (230, 200));
        Assert.Equal(cold + lightning, Lost(s, 0));
        Assert.Equal(lightning, Lost(s, 1));
        Assert.Equal(0, Lost(s, 2));
        Assert.NotEmpty(s.FrostWallCrystals);               // the others stand
    }

    // An attack's arrow stops at a crystal and wears it down; without the wall it reaches the monster behind, which stands out of the
    // reach of the lightning the arrow gives off where it ends (29 cells).
    [Fact]
    public void An_arrow_stops_at_a_crystal()
    {
        if (!Ready) return;
        (double Monster, double Crystal) Shoot(bool wall)
        {
            var s = Fight("FrostWallPlayer", 20, [Still(266, 200, level: 1)], CharacterClass.Sorceress, [Base(Poe2Items.BowWieldable)], "LightningArrowPlayer");
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            if (wall) Use(s, 1, 3, 30);
            double? Left() => s.FrostWallCrystals.Where(o => o.Cell == (230, 200)).Select(o => (double?)o.Left).SingleOrDefault();
            double before = Left() ?? 0;
            Use(s, 3, 6, 66, slot: 1);
            return (Lost(s, 0), before - (Left() ?? 0));
        }
        var open = Shoot(false);
        Assert.True(open.Monster > 0);
        var behind = Shoot(true);
        Assert.Equal(0, behind.Monster);
        Assert.True(behind.Crystal > 0);
    }

    // "holds back enemies": nobody's way goes through a crystal while it stands.
    [Fact]
    public void It_holds_back_who_walks()
    {
        if (!Ready) return;
        var s = World(1);
        Func<int, int, bool> open = (_, _) => true;
        var ground = (Func<int, int, bool>)typeof(InstanceSessionPoe2).GetMethod("WithIceWalls", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [open])!;
        Assert.True(ground(230, 200));
        Use(s, 1, 4, 30);
        Assert.All(Enumerable.Range(190, 21), y => Assert.False(ground(230, y)));      // no gap
        Assert.True(ground(230, 225));
        Assert.True(ground(222, 200));
        Run(s, 4, 11);
        Assert.True(ground(230, 200));
    }

    // "Ice Crystals will block the movement of smaller monsters, while larger monsters will destroy Ice Crystals in their path": more than
    // 9 above the crystal's pushiness of 40.
    [Theory]
    [InlineData(40, false)]
    [InlineData(49, false)]
    [InlineData(50, true)]
    [InlineData(90, true)]
    public void Large_monsters_push_crystals(int pushiness, bool breaks) => Assert.Equal(breaks, Poe2Bodies.PushesIceCrystals(pushiness));

    [Theory]
    [InlineData(49, false)]
    [InlineData(50, true)]
    public void A_crystal_rising_under_a_stationary_large_body_breaks_once_at_its_own_start(int pushiness, bool breaks)
    {
        if (!Ready) return;
        var monster = Still(230, 207, level: 1);
        var s = World(1, monster with
        {
            Variety = new(monster.VarietyId, monster.Row, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 2)
                { Pushiness = pushiness }
        });
        Use(s, 1, 3, 30);
        var wall = s.FrostWallCrystals;
        Assert.Equal(breaks ? 4 : 5, wall.Count);
        Assert.Equal(!breaks, wall.Any(o => o.Cell == (230, 207)));
        double expected = breaks ? Row(1, 0).Damage["cold"].Max * 0.2 : 0;
        Assert.InRange(Lost(s, 0), expected - 1.01, expected + 1.01);
        double after = Lost(s, 0);
        Run(s, 3, 4);
        Assert.Equal(after, Lost(s, 0));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Sparks_wear_down_an_ice_wall_on_their_path(bool geometry, bool paths)
    {
        if (!Ready) return;
        var s = Fight("FrostWallPlayer", 20, [], CharacterClass.Sorceress, [], "SparkPlayer");
        s.ProjectileGeometry = geometry;
        s.SparkPaths = paths;
        Use(s, 1, 3, 20);
        var before = s.FrostWallCrystals;
        Assert.NotEmpty(before);
        Use(s, 3, 5, 50, slot: 1);
        Assert.Equal(before.Count, s.FrostWallCrystals.Count);
        Assert.True(s.FrostWallCrystals.Sum(o => o.Left) < before.Sum(o => o.Left));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ball_lightning_discharges_at_ice_and_keeps_travelling(bool geometry)
    {
        if (!Ready) return;
        var s = Fight("FrostWallPlayer", 20, [Still(255, 200, level: 1)], CharacterClass.Sorceress, [], "BallLightningPlayer");
        s.ProjectileGeometry = geometry;
        Use(s, 1, 3, 20);
        double before = s.FrostWallCrystals.Single(o => o.Cell == (220, 200)).Left;
        Use(s, 3, 8, 60, slot: 1);
        Assert.Contains(s.FrostWallCrystals, o => o.Left < before);
        Assert.True(Lost(s, 0) > 0);
    }

    // "80% less damage if destroyed within 0.5 seconds by something other than you", and in full by the player's own hit.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_crystal_broken_early_by_a_monster_hurts_less(int level)
    {
        if (!Ready) return;
        double Hurt(double after, bool other)
        {
            var s = World(level, Still(232, 200, level: 1));
            Use(s, 1, 1.9, 30);
            Assert.NotEmpty(s.FrostWallCrystals);
            double from = s.FrostWallCrystals.Single(o => o.Cell == (230, 200)).From;
            Run(s, 1.9, from + after);
            s.BreakFrostWallCrystal(230, 200, other, from + after);
            return Lost(s, 0);
        }
        double full = Hurt(0.2, false);
        Assert.True(full > 0);
        Assert.InRange(Hurt(0.2, true) - full * 0.2, -1.01, 1.01);
        Assert.Equal(full, Hurt(0.7, true));
    }

    // Skills that consume Freeze shatter a crystal at once: Snap's blast does, whatever life it has.
    [Fact]
    public void A_skill_that_consumes_freeze_shatters_crystals()
    {
        if (!Ready) return;
        int Standing(bool frozen)
        {
            var s = Fight("FrostWallPlayer", 20, [Still(236, 200, level: 1)], CharacterClass.Sorceress, [], "SnapPlayer");
            s.CombatRules = true;
            Use(s, 1, 2.2, 30);
            if (frozen) InfusionsPoe2Tests.Afflict(s, 0, "FrozenUntil", 9);
            Use(s, 2.2, 3.4, 36, slot: 1, target: 0);
            return s.FrostWallCrystals.Count(o => o.Cell == (230, 200));
        }
        Assert.Equal(1, Standing(false));
        Assert.Equal(0, Standing(true));
    }

    // The same on the way to the player: a small one goes round the whole wall, a large one straight through it.
    [Theory]
    [InlineData(40, false)]
    [InlineData(60, true)]
    public void A_large_monster_walks_through_the_wall_and_a_small_one_round_it(int pushiness, bool through)
    {
        if (!Ready) return;
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 14, MaxAgroRange: 90, ObjectSize: 3) { Pushiness = pushiness };
        var s = World(20, new Poe2Monster(variety.Id, 1736, 1, new MonsterObjectPoe2(268, 200, Life, MonsterObjectPoe2.BaseComponents), variety, null,
            new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777)));
        const int w = 20 * 23;
        var cells = new byte[w * w];
        Array.Fill(cells, (byte)5);
        s.WalkArea = Poe2Pathfinder.Area.FromGrid(cells, w, w);
        Func<int, int, bool> open = (x, y) => x is >= 0 and < w && y is >= 0 and < w;
        WornStats.Set(s, "_walkable", typeof(InstanceSessionPoe2).GetMethod("WithIceWalls", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [open])!);
        Use(s, 1, 1.9, 30);
        int whole = s.FrostWallCrystals.Count;
        Assert.True(whole > 3);
        double aside = 0;
        for (double t = 1.9; t < 7; t += 1 / 30.0)
        {
            s.Tick(t);
            var at = s.MonsterPosition(0, t);
            if (at.X is > 226 and < 234) aside = Math.Max(aside, Math.Abs(at.Y - 200));
        }
        var end = s.MonsterPosition(0, 7);
        Assert.True(end.X < 226, $"it is at {end}");
        if (through)
        {
            Assert.True(aside < 6, $"{aside} cells aside");
            Assert.InRange(s.FrostWallCrystals.Count, 1, whole - 1);
        }
        else
        {
            Assert.True(aside > 10, $"{aside} cells aside");
            Assert.Equal(whole, s.FrostWallCrystals.Count);
        }
    }

    // "Ice Crystals can be destroyed by pushing them": Ice Nova's knockback, hard close by and none from 20 units on, breaks the ones it
    // reaches; the first level's damage does not break a crystal of the last level.
    [Fact]
    public void A_knockback_breaks_the_crystals_it_moves()
    {
        if (!Ready) return;
        var s = Fight("FrostWallPlayer", 20, [Still(420, 420, level: 1)], CharacterClass.Sorceress, [], "IceNovaPlayer");
        s.CombatRules = true;
        Use(s, 1, 2.2, 5);
        var before = s.FrostWallCrystals.Select(o => o.Cell).ToList();
        Use(s, 2.2, 3.6, 20, slot: 1);
        var after = s.FrostWallCrystals.Select(o => o.Cell).ToList();
        double Far((int X, int Y) c) => Math.Sqrt(Math.Pow(c.X - 200, 2) + Math.Pow(c.Y - 200, 2));
        Assert.DoesNotContain(before.MinBy(Far), after);
        Assert.All(before.Where(c => Far(c) > 20 * Cells + 4), c => Assert.Contains(c, after));
    }
}
