using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Hammer of the Gods (InstanceSessionPoe2.WarriorSlams.cs) and Ancestral Cry (InstanceSessionPoe2.WarriorKaom.cs). The player
/// stands at (200, 200).</summary>
public class WarriorGloryPoe2Tests
{
    const string Hammer = "HammerOfTheGodsPlayer", Cry = "AncestralCryPlayer", Boneshatter = "BoneshatterPlayer", Quake = "EarthquakePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // ---- Hammer of the Gods ----

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void The_hammer_falls_on_the_place_aimed_at_and_its_quality_widens_it(int level, int quality)
    {
        if (!Ready) return;
        // Enemies a cell apart to the side of the place aimed at.
        var s = Fight(Hammer, level, quality, [.. Enumerable.Range(0, 40).Select(k => Still(240, 200 + k))]);
        s.FillGlory(1);
        var hits = Hits(s, 1, 7, 40, aim: (40, 0));
        Assert.Single(hits.Select(h => Math.Round(h.At, 3)).Distinct());
        Assert.InRange(hits.Max(h => h.Monster) - InstanceSessionPoe2.AreaCells(24 + quality * 0.2), 1, 7);         // the enemy's own size and the slack
        double wider = hits.Max(h => h.Monster) - Far(level);
        Assert.InRange(wider, quality == 0 ? 0 : InstanceSessionPoe2.AreaCells(4) - 1, quality == 0 ? 0 : InstanceSessionPoe2.AreaCells(4) + 1);
        // Dealt by the weapon, times the gem's share.
        var plain = Fight(Quake, 1, 0, [Still(210, 200)]);
        double quake = Hits(plain, 1, 3, 1, aim: (10, 0))[0].Life;
        Near(quake * Share(Hammer, level, 0) / Share(Quake, 1, 0), hits[0].Life);
    }

    static int Far(int level)
    {
        var s = Fight(Hammer, level, 0, [.. Enumerable.Range(0, 40).Select(k => Still(240, 200 + k))]);
        s.FillGlory(1);
        return Hits(s, 1, 7, 40, aim: (40, 0)).Max(h => h.Monster);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_hammer_takes_its_time_to_fall_and_cannot_be_evaded(int level)
    {
        if (!Ready) return;
        var s = Fight(Hammer, level, 0, [Still(240, 200).With(armour: 0, evasion: 1_000_000)], rules: true);
        s.BonusPlayerStats.Remove("global_always_hit");
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.FillGlory(1);
        double at = Assert.Single(Hits(s, 1, 8, 1, aim: (40, 0))).At;
        Assert.InRange(at, 1 + 2.5, 1 + 2.5 + 3);
        var quick = Fight(Hammer, level, 0, [Still(240, 200)]);
        quick.BonusPlayerStats["attack_speed_+%"] = 100;
        quick.FillGlory(1);
        double sooner = Assert.Single(Hits(quick, 1, 8, 1, aim: (40, 0))).At;
        Near((at - 1 - 2.5) / 2, sooner - 1 - 2.5, 0.05);        // the swing alone is quicker
    }

    // ---- Ancestral Cry ----

    static InstanceSessionPoe2 Kaom(int level, int quality, int charges, params Poe2Monster[] monsters)
    {
        var s = Fight(Cry, level, quality, monsters, wear: [Base(5)], others: [(Boneshatter, 1), (Quake, 1)]);
        s.FillGlory(1);
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Endurance, charges, 1);
        Hits(s, 1, 3, monsters.Length, aim: (1, 0));
        return s;
    }

    [Theory]
    [InlineData(1, 0, 0, 8)]
    [InlineData(20, 0, 0, 8)]
    [InlineData(1, 0, 2, 16)]          // 50 % more a charge
    [InlineData(20, 0, 2, 16)]
    [InlineData(1, 20, 2, 19.2)]       // 70 % with the quality
    [InlineData(20, 20, 2, 19.2)]
    public void The_form_lasts_longer_for_each_charge_it_consumes(int level, int quality, int charges, double seconds)
    {
        if (!Ready) return;
        var s = Kaom(level, quality, charges, Still(300, 200));
        double from = Kaom(level, 0, 0, Still(300, 200)).KaomUntil(3) - 8;
        Assert.InRange(from, 1, 2);         // the cry's contact
        Assert.Equal(from + seconds, s.KaomUntil(3), 2);
        Assert.Equal(0, s.GloryOf(Cry));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 3));
        Assert.Equal(0, s.KaomUntil(from + seconds + 0.1));
    }

    // "generates 100% of Monster Power as Glory when you Ignite a target" and "Requires 100 Glory": a strike that ignites (a roll of 0).
    [Theory]
    [InlineData(1, MonsterRarity.Normal, 1)]
    [InlineData(20, MonsterRarity.Rare, 5)]
    public void An_ignite_gives_the_monsters_power_and_a_hundred_are_needed(int level, MonsterRarity rarity, int power)
    {
        if (!Ready) return;
        double Glory(int fire)
        {
            var w = Fight(Cry, level, 0, [Still(206, 200, rarity: rarity)], wear: [Base(5)], roll: 0, others: [(Boneshatter, 1)]);
            w.BonusPlayerStats["attack_minimum_added_fire_damage"] = w.BonusPlayerStats["attack_maximum_added_fire_damage"] = fire;
            Assert.Single(Hits(w, 1, 2.5, 1, target: 0, slot: 1), h => h.Life > 1000);
            Assert.Equal(fire > 0, w.HasBuff(w.MonsterId(0), "ignited", 2.5));
            return w.GloryOf(Cry);
        }
        Assert.Equal(0, Glory(0));
        Assert.Equal(power, Glory(10_000));
        var s = Fight(Cry, level, 0, [Still(300, 200)], wear: [Base(5)]);
        Hits(s, 1, 3, 1, aim: (1, 0));
        Assert.Equal(0, s.KaomUntil(3));                    // none: refused
        s.FillGlory(3);
        Assert.Equal(100, s.GloryOf(Cry));
        Hits(s, 3, 5, 1, aim: (1, 0));
        Assert.True(s.KaomUntil(5) > 5);
    }

    // "knocking back enemies in a smaller area": 25 units (23 cells) of the cry's 40, and nobody is hurt.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_knocks_back_the_near_ones_alone(int level)
    {
        if (!Ready) return;
        var s = Kaom(level, 0, 0, Still(212, 200), Still(200, 220), Still(230, 200));
        int push = Poe2Knockback.Offset(InstanceSkillsPoe2.HitAngle(1, 0), 0).X;
        Assert.True(push > 0);
        Assert.Equal((212 + push, 200), s.MonsterCell(0, 3));
        Assert.True(s.MonsterCell(1, 3).Y > 220);
        Assert.Equal((230, 200), s.MonsterCell(2, 3));
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(0, Lost(s, i)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Strikes_are_echoed_twice_and_erupt_and_slams_are_boosted(int level)
    {
        if (!Ready) return;
        double Struck(InstanceSessionPoe2 w, int slot, double t) => Hits(w, t, t + 1.5, 1, target: slot == 1 ? 0 : null, aim: slot == 1 ? null : (6, 0), slot: slot).Sum(h => h.Life);
        var plain = Fight(Cry, level, 0, [Still(206, 200) with { Variety = ItemWorldPoe2.ZombieBody }], wear: [Base(5)], others: [(Boneshatter, 1), (Quake, 1)]);
        var kaom = Kaom(level, 0, 0, Still(206, 200) with { Variety = ItemWorldPoe2.ZombieBody });
        double strike = Struck(plain, 1, 3), slam = Struck(plain, 2, 5);
        var hits = Hits(kaom, 3, 4.5, 1, target: 0, slot: 1);
        // The strike and two echoes of half its damage; three projectiles of the eruption, which may land beside the enemy.
        double eruption = strike / Share(Boneshatter, 1, 0) * EruptionShare(level), over = hits.Sum(h => h.Life) - 2 * strike;
        double landed = over / eruption;
        Assert.InRange(landed, -0.05, 3.05);
        Assert.InRange(Math.Abs(landed - Math.Round(landed)), 0, 0.06);
        Near(slam * 1.3, Struck(kaom, 2, 5));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void In_the_form_physical_damage_is_fire_which_armour_does_not_reduce(int level)
    {
        if (!Ready) return;
        double Slam(bool form, int armour)
        {
            var s = Fight(Cry, level, 0, [Still(206, 200, rarity: MonsterRarity.Unique).With(armour)], wear: [Base(5)], rules: true, others: [(Quake, 1)]);
            s.FillGlory(1);
            if (form) Hits(s, 1, 3, 1, aim: (1, 0));
            return Hits(s, 3, 4.5, 1, aim: (6, 0), slot: 1).First().Life;
        }
        const int Armour = 200_000;
        double bare = Slam(false, 1);
        Assert.True(Slam(false, Armour) < bare * 0.8);
        Near(bare * 1.3, Slam(true, 1));        // the Ancestral Boost
        Near(bare * 1.3, Slam(true, Armour));
    }

    static double EruptionShare(int level) => 1 + PresetWorldPoe2.Gems.Triggered("AncestralCryProjectilePlayer")!.At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Every_step_on_the_way_makes_a_shockwave(int level)
    {
        if (!Ready) return;
        var s = Kaom(level, 0, 0, Still(222, 204));
        int life = s.MonsterLife(0);
        int cells = 0;
        double step = InstanceSessionPoe2.AreaCells(12);
        int struck = 0;
        for (double t = 3; t < 5; t += 0.1)
        {
            s.Walk.Place(200 + cells, 200, t);
            cells += 2;
            s.Tick(t + 0.05);
            if (s.MonsterLife(0) == life) continue;
            life = s.MonsterLife(0);
            struck++;
        }
        // The steps at 11, 22 and 33 cells fall within 11 cells (and the enemy's body) of it.
        Assert.InRange(struck, 2, 3);
        Assert.True(step > 11);
        var still = Kaom(level, 0, 0, Still(222, 204));
        Assert.Empty(Hits(still, 3, 5, 1));
    }
}
