using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A cull by the skill's own Culling Strike or the player's, not a support's (InstanceSessionPoe2.Supports.cs, SupportsOnCull).</summary>
public class OwnCullingPoe2Tests : SkillSurveyKitPoe2
{
    // One use on a monster left with that share of its life; what the player has afterwards of a stat, and whether the monster died.
    private static (int Has, bool Died) Struck(string skill, string? support, double share, string stat, bool shocked = true, bool worn = false, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var s = Equipped(skill, support, [], Still(205, 200, Many, rarity));
        if (worn) { s.BonusPlayerStats["kill_enemy_on_hit_if_under_10%_life"] = 1; WornStats.Call(s, "ForgetCombatStats"); }
        if (shocked) Assert.True(s.Arrange("afflict", 0.5, "shocked", "1").Result.Ok);
        s.LeaveMonsterLife(0, (int)(Many * share));
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1);
        s.Handle(Release, 1.02);
        To(s, 1.03, 3.5);
        Assert.True(s.MonsterLife(0) < (int)(Many * share));
        return (s.PassiveStatBag().GetValueOrDefault(stat), s.MonsterLife(0) <= 0);
    }

    [Theory]
    [InlineData("Killing Palm", false)]     // culls by itself
    [InlineData("Mace Strike", true)]       // by what she wears
    [InlineData("Ice Nova", true)]
    public void Thrill_of_the_Kill_comes_whatever_culls(string skill, bool worn)
    {
        if (!HitSupports) return;
        const string Shock = "shock_chance_+%";
        Assert.Equal((40, true), Struck(skill, "Thrill of the Kill II", 0.08, Shock, worn: worn));
        Assert.Equal((0, true), Struck(skill, "Thrill of the Kill II", 0.08, Shock, shocked: false, worn: worn));
        Assert.Equal((0, false), Struck(skill, "Thrill of the Kill II", 0.5, Shock, worn: worn));
    }

    // Reap's own Culling Strike goes by the rarity's share of life before the hit, as every other.
    [Theory]
    [InlineData(MonsterRarity.Normal, 0.3, true)]
    [InlineData(MonsterRarity.Normal, 0.4, false)]
    [InlineData(MonsterRarity.Unique, 0.045, true)]
    [InlineData(MonsterRarity.Unique, 0.08, false)]
    public void Reap_culls_from_the_share_of_the_rarity(MonsterRarity rarity, double share, bool dies)
    {
        if (!HitSupports) return;
        Assert.Equal(dies, Struck("Reap", null, share, "", shocked: false, rarity: rarity).Died);
    }
}
