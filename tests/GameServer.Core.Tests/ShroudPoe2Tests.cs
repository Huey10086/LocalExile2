using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shroud (InstanceSessionPoe2.Shroud.cs): the dash, the Shade, the hit, the Blind, Stealth and the cooldown.</summary>
public class ShroudPoe2Tests
{
    const string Effect = "ShroudPlayer";

    // Used at 0.2 s towards (dx, 0), played until the dash is over.
    static InstanceSessionPoe2 Dashed(int level, int dx, params Poe2Monster[] monsters)
    {
        var s = Fight(Effect, level, monsters.Length > 0 ? monsters : [Still(400, 400)]);
        Run(s, 0.1, 0.2);
        Use(s, 0.2, 2, dx);
        return s;
    }

    static double KillAt(InstanceSessionPoe2 s, int i, double t)
    {
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", i, 1_000_000_000, t, 0, true, true, false, false)!).Count();
        return t;
    }

    [Theory]
    [InlineData(20, 220)]
    [InlineData(45, 245)]
    [InlineData(100, 245)]
    public void It_dashes_to_the_aimed_cell_but_45_at_most(int aimed, int ends)
    {
        if (!Ready) return;
        Assert.Equal((ends, 200), Dashed(1, aimed).Walk.Cell(2));
    }

    [Fact]
    public void The_goal_is_the_aim_cut_to_the_distance()
    {
        Assert.Equal((13, 14), InstanceSessionPoe2.ShroudGoal((10, 10), (13, 14), 45));
        Assert.Equal((10 + 27, 10 + 36), InstanceSessionPoe2.ShroudGoal((10, 10), (10 + 60, 10 + 80), 45));
    }

    [Theory]
    [InlineData(1, 25)]
    [InlineData(20, 1747)]
    public void It_hides_and_leaves_a_Shade_of_the_gem_levels_life_where_he_was(int level, int life)
    {
        if (!Ready) return;
        var s = Dashed(level, 40);
        Assert.True(s.InStealth);
        var shade = Assert.Single(s.Shades(2));
        Assert.Equal(((200, 200), life), (shade.Cell, shade.Life));
    }

    [Theory]
    [InlineData(1, -7000)]
    [InlineData(20, -600)]
    public void The_enemies_near_the_Shade_take_its_share_of_the_weapon_and_are_blinded(int level, int multiplier)
    {
        if (!Ready) return;
        // 2.5 m: 25 units about the Shade. The second stands past it, the third is where the dash ends.
        double lost = 0;
        const int uses = 60;
        for (Seed = 0; Seed < uses; Seed++)
        {
            var s = Dashed(level, -40, Still(210, 200), Still(240, 200), Still(160, 200));
            lost += Lost(s, 0) / uses;
            Assert.Equal((0, 0), (Lost(s, 1), Lost(s, 2)));
            Assert.Equal((true, false, false), (Blind(s, 0), Blind(s, 1), Blind(s, 2)));
            Assert.True(s.InStealth);
        }
        Seed = 0;
        double weapon = WeaponMean(Base(Gem(Effect).Weapons![0]));
        Assert.Equal(1, lost / (weapon * (1 + multiplier / 10_000.0)), 0.15);
    }

    static bool Blind(InstanceSessionPoe2 s, int i) => (bool)WornStats.Call(s, "MonsterBlinded", i, 2.0)!;

    [Fact]
    public void A_unique_monster_is_blinded_within_8_metres_and_not_hit_there()
    {
        if (!Ready) return;
        var s = Dashed(1, -40, Still(260, 200, rarity: MonsterRarity.Unique), Still(300, 200, rarity: MonsterRarity.Unique), Still(260, 201, rarity: MonsterRarity.Rare));
        Assert.Equal((true, false, false), (Blind(s, 0), Blind(s, 1), Blind(s, 2)));
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void A_kill_out_of_Stealth_gives_the_empty_cooldown_back()
    {
        if (!Ready) return;
        // The cooldown waits while he is hidden, and a kill then gives nothing.
        var s = Dashed(1, 40, Still(400, 400), Still(410, 400), Still(420, 400));
        SceneSetup.SeesAll(s, 2);       // the kills are far away, so that nothing breaks his Stealth
        Assert.Equal(0, s.SkillUsesLeft(Slot(), 2));
        WornStats.Call(s, "OnMonsterKilled", 0, 0, 2.0);
        Assert.True(s.InStealth);
        Assert.Equal(0, s.SkillUsesLeft(Slot(), 2));
        s.BreakStealth(2.1).Count();
        Run(s, 2.1, 2.2);
        Assert.Equal(0, s.SkillUsesLeft(Slot(), 2.2));
        KillAt(s, 1, 2.2);
        Assert.Equal(1, s.SkillUsesLeft(Slot(), 2.2));
    }

    [Fact]
    public void Nine_seconds_out_of_Stealth_give_it_back_too()
    {
        if (!Ready) return;
        var s = Dashed(1, 40);
        Run(s, 2, 20);
        Assert.Equal(0, s.SkillUsesLeft(Slot(), 20));     // hidden all the time
        s.BreakStealth(20).Count();
        double t = 20;
        while (s.SkillUsesLeft(Slot(), t) == 0 && t < 40) Run(s, t, t += 0.1);
        Assert.InRange(t - 20, 8.5, 9.2);
    }

    [Fact]
    public void The_kill_of_its_own_hit_does_not_give_it_back()
    {
        if (!Ready) return;
        var s = Dashed(20, -40, Still(205, 200, life: 1), Still(400, 400));
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(0, s.SkillUsesLeft(Slot(), 2));
        Assert.True(s.InStealth);
    }
}
