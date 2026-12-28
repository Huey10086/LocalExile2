using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shadow Extraction: how often it hits, and the Shade it makes of an enemy's darkness.</summary>
public class ShadowExtractionPoe2Tests
{
    static (InstanceSessionPoe2 S, int Hits) Spin(int level, bool two, bool engulf, MonsterRarity rarity = MonsterRarity.Normal, bool carried = false)
    {
        string dagger = Base(1);
        var s = Fight("ShadowExtractionPlayer", level, [carried ? Solid(206, 200, rarity) : Still(206, 200, rarity: rarity)], wear: two ? [dagger, dagger] : [dagger]);
        s.AllGlides = carried;      // its clip runs him 29 cells forward, past a point without a body
        Run(s, 0.1, 0.5);
        if (engulf) _ = s.Engulf(Slot(), 0, 0.5).Count();
        _ = s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 0.5).Count();
        _ = s.Handle(Release, 0.55).Count();
        int hits = 0, life = s.MonsterLife(0);
        for (double t = 0.55; t < 2.5; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(0) < life) hits++;
            life = s.MonsterLife(0);
        }
        return (s, hits);
    }

    // The clip's contacts: 218 and 544 ms with one dagger, 218, 429 and 544 with two.
    [Theory]
    [Trait("Confirms", "ShadowExtractionPlayer")]
    [InlineData(1, false, 2)]
    [InlineData(20, false, 2)]
    [InlineData(1, true, 3)]
    [InlineData(20, true, 3)]
    public void It_hits_at_each_contact_of_its_clip(int level, bool two, int hits)
    {
        if (!Ready) return;
        var (s, found) = Spin(level, two, engulf: false);
        Assert.Equal(hits, found);
        Assert.Empty(s.Shades(2.5));
    }

    // Its clip carries him forward; the enemy's body, 4 cells, stops him in front of it.
    [Fact]
    public void Carried_by_its_clip_he_ends_in_front_of_the_enemy_and_hits_it_as_often()
    {
        if (!Ready || !SkillsEastWorldPoe2.Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        var (s, found) = Spin(1, false, engulf: false, carried: true);
        Assert.Equal(2, found);
        Assert.InRange(s.Walk.Cell(2.5).X, 201, 202);
    }

    [Theory]
    [Trait("Confirms", "ShadowExtractionPlayer")]
    [InlineData(1, 20)]
    [InlineData(20, 1533)]
    public void Darkness_on_the_enemy_becomes_a_Shade_that_backstabs_it(int level, int life)
    {
        if (!Ready) return;
        double plain = Lost(Spin(level, false, engulf: false).S, 0);
        var (s, _) = Spin(level, false, engulf: true);
        var shade = Assert.Single(s.Shades(2.5));
        Assert.Equal(life, shade.Life);
        Assert.False(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 2.5));
        Assert.True(Lost(s, 0) > plain * 1.2, $"{plain} {Lost(s, 0)}");
        // It dashed from behind to the enemy's side.
        Assert.InRange(shade.Cell.X, 207, 225);
        Assert.Single(s.Remnants);
    }

    [Theory]
    [InlineData(MonsterRarity.Rare, 2, false)]
    [InlineData(MonsterRarity.Unique, 2, true)]
    public void A_stronger_enemys_darkness_can_be_consumed_more_often(MonsterRarity rarity, int shades, bool left)
    {
        if (!Ready) return;
        var (s, _) = Spin(20, false, engulf: true, rarity);
        Assert.Equal(shades, s.Shades(2.5).Count);
        Assert.Equal(left, s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 2.5));
    }

    // BaseDarknessFromRemnants 3.
    [Fact]
    public void Its_remnant_gives_three_Darkness()
    {
        if (!Ready) return;
        var (s, _) = Spin(1, false, engulf: true);
        Assert.Equal(0, s.CurrentDarkness);
        s.Arrange("tp", 2.5, "206", "200");
        Run(s, 2.5, 3.5);
        Assert.Equal(3, s.CurrentDarkness);
        Assert.Empty(s.Remnants);
    }

    // Shares of the weapon's damage: a hit 60 % and 187 %, the explosion of the darkness 25 % and 102 %, the backstab 90 % and 281 %.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ShadowExtractionPlayer")]
    [InlineData(1, 0.60, 0.25, 0.90, 1.20)]
    [InlineData(20, 1.87, 1.02, 2.81, 3.74)]
    public void The_hits_the_explosion_and_the_backstab_deal_their_shares(int level, double hit, double explosion, double on100, double on101)
    {
        if (!Ready) return;
        const int Runs = 60;
        double plain = 0, consumed = 0;
        try
        {
            for (Seed = 0; Seed < Runs; Seed++)
            {
                plain += Lost(Spin(level, false, engulf: false).S, 0) / Runs;
                consumed += Lost(Spin(level, false, engulf: true).S, 0) / Runs;
            }
        }
        finally { Seed = 0; }
        double weapon = WeaponMean(Base(1));
        Assert.InRange(plain / weapon, 2 * hit * 0.9, 2 * hit * 1.1);
        double more = explosion + ClientNumbers.By(on100, on101);
        Assert.InRange((consumed - plain) / weapon, more * 0.85, more * 1.15);
    }
}
