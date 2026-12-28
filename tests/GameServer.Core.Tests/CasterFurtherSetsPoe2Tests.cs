using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The further stat sets of the Sorceress' gems (blasts, infused storms) and their own ailment values, exact and at the first
/// and last gem level.</summary>
public class CasterFurtherSetsPoe2Tests
{
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static InstanceSessionPoe2 World(string effect, int level, double roll, double critical, string[] others, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, [], others);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
        s.CombatRandom = new ItemWorldPoe2.Always(critical);
        (s.CombatRules, s.StunBar, s.HitTypes) = (true, true, HitTypes.Value);
        return s;
    }

    static Poe2Gems.LevelSet Set(string effect, int level, int set) => Gem(effect).At(level)!.Combat!.Sets!.First(x => x.Set == set);

    // The client adds a further set's chance to the main set's (0x1421cb71e hands the row's to 0x142b74d50, which adds), so one may be negative.
    [Theory]
    [InlineData("SparkPlayer", 900, 1100)]
    [InlineData("FrostWallPlayer", 1100, 900)]
    [InlineData("FirestormPlayer", 700, 1200, 900)]
    [InlineData("BallLightningPlayer", 900, 700, 700)]
    [InlineData("SnapPlayer", 1300, 1100, 800)]
    [InlineData("FrostboltPlayer", 1200, 1200)]
    public void A_further_sets_critical_chance_adds_to_the_main_ones(string effect, params int[] chances)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.Equal(chances, Poe2Spells.Resolve(Gem(effect).Effect, Gem(effect).At(level)!.Combat)!.Parts.Select(p => p.Critical));
    }

    // "Deals {0} Fire Damage" from an ignited enemy, "… Lightning Damage" from a shocked one: the least, the most, and critical at 8 and 11 %.
    [Theory]
    [InlineData(1, 2, 0.08)]
    [InlineData(20, 2, 0.08)]
    [InlineData(1, 1, 0.11)]
    [InlineData(20, 1, 0.11)]
    public void Snaps_blast_deals_the_damage_of_its_element(int level, int set, double chance)
    {
        if (!Ready) return;
        double Blast(double roll, double critical)
        {
            var s = World("SnapPlayer", level, 0.0001, critical, ["FireballPlayer"], Still(230, 200, level: 1), Still(300, 300, level: 1));
            if (set == 2) Use(s, 1, 2.5, 30, slot: 1, target: 0);      // the lowest roll ignites
            else InfusionsPoe2Tests.Afflict(s, 0, "ShockUntil", 9);
            s.PlaceMonster(1, (238, 200), 2.5);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            Use(s, 2.5, 3.6, 30, target: 0);
            return Lost(s, 1);
        }
        var (min, max) = Set("SnapPlayer", level, set).Damage.Values.Single();
        Assert.Equal(min, Blast(0.0001, 0.9999));
        Assert.Equal(max, Blast(0.9999, 0.9999));
        Assert.Equal(2 * max, Blast(0.9999, chance - 0.0001));
        Assert.Equal(max, Blast(0.9999, chance + 0.0001));
    }

    // Lightning Warp's blast on who stands beside the dying enemy: the least, the most, critical at 11 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_warp_deals_the_damage_of_its_level(int level)
    {
        if (!Ready) return;
        double Blast(double roll, double critical)
        {
            const int life = 100_000;
            var s = World("LightningWarpPlayer", level, roll, critical, [], Still(240, 200, life, level: 1), Still(250, 200, level: 1));
            Use(s, 1, 3, 40, target: 0);
            _ = s.DamageMonsterQuietly(0, life * 3 / 4, 3).Count();
            Run(s, 3, 3.2);
            Assert.False(s.MonsterAlive(0));
            return Lost(s, 1);
        }
        var main = Set("LightningWarpPlayer", level, 0);
        var (min, max) = main.Damage["lightning"];
        Assert.Equal(1100, main.SpellCritical);
        Assert.Equal(min, Blast(0.0001, 0.9999));
        Assert.Equal(max, Blast(0.9999, 0.9999));
        Assert.Equal(2 * max, Blast(0.9999, 0.1099));
        Assert.Equal(max, Blast(0.9999, 0.1101));
    }

    // "{0}% more chance to Shock": 500 %, six times the chance the hit's share of the threshold gives.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ball_lightning_shocks_six_times_as_often(int level)
    {
        if (!Ready) return;
        const double roll = 0.05;
        int between = 0, above = 0;
        for (int monster = 1; monster <= 90; monster += 2)
        {
            var s = World("BallLightningPlayer", level, roll, 0.9999, [], Still(212, 200, level: monster));
            Use(s, 1, 1.01, 12);
            for (double t = 1.01; t < 4 && Lost(s, 0) == 0; t += 1 / 60.0) Run(s, t, t + 0.001);
            Assert.True(Lost(s, 0) > 0);
            double plain = Poe2CombatRules.ShockChance(Lost(s, 0), s.MonsterAilmentThreshold(0)) / 100;
            Assert.Equal(roll < 6 * plain, s.MonsterShockFactor(0, 1.01) > 1);
            if (plain <= roll && roll < 6 * plain) between++;
            if (roll >= 6 * plain) above++;
        }
        Assert.True(between > 0 && above > 0, $"{between} {above}");
    }

    // "{0}% more Magnitude of Chill inflicted" of the bolt: 100 % at level 1, 195 % at 20.
    [Theory]
    [InlineData(1, 100)]
    [InlineData(20, 195)]
    public void Frostbolt_chills_more(int level, int more)
    {
        if (!Ready) return;
        Chills(more, monster =>
        {
            var s = World("FrostboltPlayer", level, 0.9999, 0.9999, [], Still(210, 200, level: monster));
            Use(s, 1, 2, 30);
            return (s, 2);
        });
    }

    // The crystal's explosion: "50% more Magnitude of Chill", "50% more Freeze Buildup".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_broken_crystal_chills_and_freezes_more(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Broken(int monster)
        {
            var s = World("FrostWallPlayer", level, 0.9999, 0.9999, ["FireballPlayer"], Still(230 + 17, 200, level: monster));
            Use(s, 1, 3, 30);
            s.LeaveFrostWallLife(230, 200, 1);
            Use(s, 3, 4, 30, slot: 1);
            Assert.Equal(Set("FrostWallPlayer", level, 0).Damage["cold"].Max, Lost(s, 0));
            return s;
        }
        Chills(50, monster => (Broken(monster), 4));
        // An Ice Nova of level 1 has 100 % more.
        var nova = World("IceNovaPlayer", 1, 0.9999, 0.9999, [], Still(210, 200, level: 60));
        Use(nova, 1, 2, 30);
        var wall = Broken(60);
        double PerDamage(InstanceSessionPoe2 s) => s.MonsterBars(0).Freeze / Lost(s, 0);
        Assert.True(PerDamage(wall) > 0);
        Assert.Equal(1.5 / 2, PerDamage(wall) / PerDamage(nova), 1e-6);
    }

    // The chill of one hit by its share of the threshold, over monsters of every level: some of them show the difference.
    static void Chills(int more, Func<int, (InstanceSessionPoe2 S, double At)> hit)
    {
        int compared = 0;
        for (int monster = 1; monster <= 90; monster += 3)
        {
            var (s, at) = hit(monster);
            double expected = Poe2CombatRules.ChillEffect(Lost(s, 0), s.MonsterAilmentThreshold(0), 1 + more / 100.0),
                plain = Poe2CombatRules.ChillEffect(Lost(s, 0), s.MonsterAilmentThreshold(0));
            if (expected < Poe2AilmentConstants.ChillMinimumEffect + 1 || expected - plain < 1) continue;
            Assert.Equal(expected, s.MonsterChillSlow(0, at) * 100, 6);
            compared++;
        }
        Assert.True(compared > 0, "no monster level shows the difference");
    }
}
