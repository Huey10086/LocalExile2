using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a further stat set of a skill has (Poe2Gems.Effect.Stat, Flag, StatsOf, FlagsOf): all of the main set but its
/// IgnoredStats, and its own on top.</summary>
public class FurtherStatSetsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100 && PresetWorldPoe2.Gems.Gems.Any(g => g.Effect.Sets?.Any(s => s.Ignores.Count > 0) == true);

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect && g.Kind == Poe2Gems.SkillKind);

    static int Set(Poe2Gems.Gem gem, string id) => gem.Effect.Sets!.ToList().FindIndex(s => s.Id == id);

    [Theory]
    // Its own on top of the main set's.
    [InlineData("LightningArrowPlayer", "LightningArrowArcPlayer", "active_skill_base_physical_damage_%_to_convert_to_lightning", 100)]
    [InlineData("SuperchargedSlamPlayer", "SuperchargedSlamAftershockPlayer", "active_skill_base_area_of_effect_radius", 28)]
    [InlineData("VolcanoPlayer", "VolcanoProjectilePlayer", "active_skill_base_area_of_effect_radius", 6)]
    // Its own alone, for it ignores the main set's.
    [InlineData("BladePlungePlayer", "BladePlungeLightningBeamsPlayer", "active_skill_base_area_of_effect_radius", 35)]
    [InlineData("CrushingFearPlayer", "CrushingFearNovaPlayer", "active_skill_base_physical_damage_%_to_convert_to_chaos", 80)]
    // The main set's.
    [InlineData("SkyfallPlayer", "SkyfallInfusedPlayer", "active_skill_base_area_of_effect_radius", 30)]
    // None, for it ignores the main set's and has none.
    [InlineData("ExplosiveSpearPlayer", "ExplosiveSpearExplodePlayer", "base_skill_detonation_time", 0)]
    public void A_further_set_has_the_main_ones_stats_but_those_it_ignores_and_adds_its_own(string effect, string set, string stat, int value)
    {
        if (!Ready) return;
        var gem = Gem(effect);
        var level = gem.At(1)!.Combat;
        int k = Set(gem, set);
        Assert.Equal(value, gem.Effect.Stat(level, k, stat));
        Assert.Equal(value, gem.Effect.StatsOf(level, k).GetValueOrDefault(stat));
    }

    [Fact]
    public void A_further_set_that_deals_the_damage_does_not_have_the_main_ones_flag_that_it_deals_none()
    {
        if (!Ready) return;
        var gem = Gem("RollingSlamPlayer");
        Assert.True(gem.Effect.Flag(0, "base_deal_no_damage"));
        Assert.False(gem.Effect.Flag(1, "base_deal_no_damage"));
        Assert.DoesNotContain("base_deal_no_damage", gem.Effect.FlagsOf(1));
    }

    [Fact]
    public void Every_reading_of_a_set_is_the_same()
    {
        if (!Ready) return;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Sets?.Count > 1))
            foreach (int at in new[] { 1, 20 })
                for (int k = 0; k < gem.Effect.Sets!.Count; k++)
                {
                    var level = gem.At(at)?.Combat;
                    foreach (var (stat, value) in gem.Effect.StatsOf(level, k)) Assert.Equal(value, gem.Effect.Find(level, k, stat));
                    foreach (string flag in gem.Effect.Sets[0].Flags.Concat(gem.Effect.Sets[k].Flags))
                        Assert.Equal(gem.Effect.Flag(k, flag), gem.Effect.FlagsOf(k).Contains(flag));
                }
    }

    // UseSetAttackMulti of the data says the same as this rule for every set (scripts/re/poe2/stat_sets.py).
    [Fact]
    public void A_share_of_zero_is_the_sets_own_when_it_has_one_at_other_levels()
    {
        if (!Ready) return;
        Assert.True(Gem("RapidAssaultPlayer").At(1)!.Combat!.Sets!.First(s => s.Set == 1) is { Multiplier: 0, OwnShare: true });
    }
}
