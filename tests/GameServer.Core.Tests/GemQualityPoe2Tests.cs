using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A gem's quality: its stats, and that it survives the save.</summary>
public class GemQualityPoe2Tests
{
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);

    [Fact]
    public void Quality_adds_its_stats_to_the_sets_it_applies_to()
    {
        if (!PresetWorldPoe2.Ready) return;
        var arrow = Gem("Lightning Arrow").WithQuality(20);
        Assert.Equal(40, arrow.Effect.Sets![0].Stats["active_skill_shock_chance_+%_final"]);
        Assert.Equal(20, arrow.Quality);
        // 0.75 a percent, on the Nova's set, rounded down.
        var (plain, tornado) = (Gem("Tornado Shot"), Gem("Tornado Shot").WithQuality(5));
        int More(Poe2Gems.Gem g) => (g.Effect.Sets![1].Stats.GetValueOrDefault("tornado_shot_projectile_damage_+%_final"))
            + (g.At(10)!.Combat!.Sets!.First(s => s.Set == 1).Stats.GetValueOrDefault("tornado_shot_projectile_damage_+%_final"));
        Assert.Equal(3, More(tornado) - More(plain));
        Assert.Same(plain, plain.WithQuality(0));
    }

    // 20 % more area by the second quality: 9 % more radius, the root cut to a whole percent as the client cuts it.
    [Theory]
    [InlineData("Enfeeble")]
    [InlineData("Thunderstorm")]
    [InlineData("Snap")]
    [InlineData("Leap Slam")]
    public void A_skills_own_area_from_quality_widens_it(string name)
    {
        if (!PresetWorldPoe2.Ready) return;
        double Wide(Poe2Gems.Gem gem) => SupportsPoe2.Modifiers(gem, []).RadiusMultiplier;
        Assert.Equal((1, 1, 1.09), (Wide(Gem(name)), Wide(Gem(name).WithQuality(20)), Wide(Gem(name).WithQuality(20, further: true))));
    }

    [Fact]
    public void The_quality_of_the_builds_gems_is_saved_and_comes_back()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(1000, (230, 200));
        string Json(IEnumerable<SavedGem> gems) => System.Text.Json.JsonSerializer.Serialize(gems.OrderBy(g => g.Slot).ThenBy(g => g.Socket));
        Assert.Equal(Json(PresetWorldPoe2.Default.SavedGems), Json(s.SavedGems));
        Assert.Contains(s.SkillSlots, e => e.Item.TypeHash == Gem("Herald of Thunder").Hash && e.Item.Quality == 20);
        Assert.Contains(s.SkillSlots, e => e.Item.TypeHash == Gem("Tornado Shot").Hash && e.Item.Quality == 5);
        // Herald of Thunder: two hits more at 20 %.
        var plain = InstanceGemsPoe2.SavedSupports(PresetWorldPoe2.Gems, PresetWorldPoe2.Default.Gems);
        Assert.DoesNotContain(plain.Values, sockets => sockets.ContainsKey(Poe2Gems.QualitySocket));
    }

    [Fact]
    public void A_reader_without_quality_ignores_its_entry()
    {
        int entry = Poe2Gems.EncodeQuality(20, 3);
        Assert.True(Poe2Gems.IsSupport(entry));
        Assert.Equal((20, 0, 3, Poe2Gems.QualitySocket), Poe2Gems.DecodeSupport(entry));
        Assert.True(Poe2Gems.QualitySocket >= InstanceGemsPoe2.MaximumSupportSockets);
        Assert.Equal(20, Poe2Gems.Qualities([entry])[3]);
    }
}

[Collection(SharedState.Name)]
public class BeamChainSwitchPoe2Tests
{
    [Fact]
    public void With_the_switch_off_lightning_arrows_record_leaves_the_beams_chains_out()
    {
        if (!PresetWorldPoe2.Ready) return;
        InstanceGemsPoe2.BeamChainsInRecord = false;
        try
        {
            Assert.Equal(0, PresetWorldPoe2.InWorld(1000, (230, 200)).RecordStat(PresetWorldPoe2.Skill("Lightning Arrow"), InstanceGemsPoe2.BeamChainsStat));
        }
        finally { InstanceGemsPoe2.BeamChainsInRecord = true; }
    }
}
