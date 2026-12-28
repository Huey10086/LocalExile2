using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A further stat set whose share of the weapon's damage is 0 at one level and not at others: 0 is then the whole
/// weapon damage, not a share it leaves to the main set (Poe2Gems.LevelSet.OwnShare).</summary>
public class SkillsEastSharesPoe2Tests
{
    [Theory]
    [InlineData("RapidAssaultPlayer", 1, 1)]
    [InlineData("TempestBellPlayer", 1, 1)]
    [InlineData("PrimalStrikesPlayer", 1, 2)]
    [InlineData("BloodHuntPlayer", 1, 1)]
    [InlineData("WhirlingSlashPlayer", 7, 1)]
    public void A_zero_among_other_shares_is_the_sets_own(string effect, int level, int set)
    {
        if (!Ready) return;
        var zero = Gem(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set);
        Assert.Equal((0, true), (zero.Multiplier, zero.OwnShare));
    }

    [Fact]
    public void A_set_without_a_share_at_any_level_has_none_of_its_own()
    {
        if (Ready) Assert.All(Gem("PrimalStrikesPlayer").Levels, l => Assert.False(l.Combat!.Sets!.First(s => s.Set == 1).OwnShare));
    }

    [Fact]
    public void The_bells_slam_deals_the_whole_weapon_damage_at_the_first_level()
    {
        if (!Ready) return;
        const string Bell = "TempestBellPlayer";
        Assert.Equal(1, Share(Bell, 1, 1));
        double Slam(int level) => Mean(k =>
        {
            var s = InFight(Bell, level, k, Still(210, 200));
            GiveCombo(s, Skill, 10, 1);
            return Use(s, 1, 3, monsters: 1)[0].Life;
        });
        double ratio = Share(Bell, 20, 1) / Share(Bell, 1, 1);
        Assert.InRange(Slam(20) / Slam(1), ratio * 0.92, ratio * 1.08);
    }
}
