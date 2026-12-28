using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The supports of skills that create Shades (InstanceSessionPoe2.ShadeSupports.cs), each with and without it.</summary>
public class ShadeSupportsPoe2Tests(ITestOutputHelper output)
{
    const string Assault = "ShadowAssaultPlayer";

    static uint Support(string name) => PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && g.Name == name)
        .OrderByDescending(g => g.SupportData is { CraftingLevel: > 0 }).First().Hash;

    static InstanceSessionPoe2 With(string? support, int level, params Poe2Monster[] monsters)
    {
        Poe2Gems.Gem gem = Gem(Assault);
        List<SavedGem> gems = [new(gem.Hash, level, 0), .. support is null ? Array.Empty<SavedGem>() : [new SavedGem(Support(support), 1, 0, 0)]];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters, random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, Base(gem.Weapons![0]));
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 0.2);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Volatile_Shades_explode_where_they_die(int level)
    {
        if (!Ready) return;
        // One monster beside the Shade, one 30 cells further than the explosion's 1.6 metres reach.
        (double Near, double Far) Fight(string? support, int percent = 0)
        {
            var s = With(support, level, Still(303, 300), Still(340, 300));
            if (percent > 0) s.BonusPlayerStats["damage_with_shades_+%"] = percent;
            _ = s.CreateShade(Slot(), (300, 300), 1).Count();
            Run(s, 1, 6.9);
            Assert.Equal(0, Lost(s, 0));
            Run(s, 6.9, 7.3);
            Assert.Empty(s.Shades(7.3));
            return (Lost(s, 0), Lost(s, 1));
        }
        Assert.Equal((0.0, 0.0), Fight(null));
        var (near, far) = Fight("Volatile Shades");
        output.WriteLine($"level {level}: {near}");
        Assert.True(near > 0);
        Assert.Equal(0, far);
        // apply_modifiers_to_damage_with_shades; the first level's few points are too coarse to tell the share.
        if (near > 100) Assert.Equal(1.5, Fight("Volatile Shades", 50).Near / near, 0.05);
        else Assert.True(Fight("Volatile Shades", 50).Near > near);
        SupportProof.Of("Volatile Shades", "trigger_volatile_shades_explosion_on_shade_death");
    }

    [Theory]
    [InlineData("Resilient Shades I", 1)]
    [InlineData("Resilient Shades I", 20)]
    [InlineData("Resilient Shades II", 1)]
    [InlineData("Resilient Shades II", 20)]
    public void Resilient_Shades_have_half_as_much_life_again(string support, int level)
    {
        if (!Ready) return;
        int Life(string? with)
        {
            var s = With(with, level, Still(400, 400));
            _ = s.CreateShade(Slot(), (210, 200), 1).Count();
            return Assert.Single(s.Shades(1)).Life;
        }
        int plain = Life(null);
        Assert.Equal((int)Math.Round(plain * 1.5, MidpointRounding.AwayFromZero), Life(support));
        SupportProof.Of(support, "support_shade_maximum_life_+%_final");
    }

    [Fact]
    public void Resilient_Shades_II_resist_the_elements_and_no_minions_modifier_does()
    {
        if (!Ready) return;
        int[] Resistances(string? with, int minions = 0)
        {
            var s = With(with, 1, Still(400, 400));
            s.BonusPlayerStats["minion_elemental_resistance_%"] = minions;
            _ = s.CreateShade(Slot(), (210, 200), 1).Count();
            var shade = Assert.Single(((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>());
            return [.. new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos }
                .Select(t => (int)WornStats.Call(s, "AllyResistance", shade, t, 1.0)!)];
        }
        Assert.Equal([0, 0, 0, 0], Resistances(null, 20));
        Assert.Equal([0, 0, 0, 0], Resistances("Resilient Shades I"));
        Assert.Equal([30, 30, 30, 0], Resistances("Resilient Shades II"));
        SupportProof.Of("Resilient Shades II", "support_shade_all_elemental_resistance_%");
    }
}
