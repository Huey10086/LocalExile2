using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>active_skill_projectile_speed_+%_variation_final: each projectile's own speed, by the client's seeds (InstanceSessionPoe2.AttackEffects.cs).</summary>
public class ProjectileSpeedVariationPoe2Tests : SpiritKitPoe2
{
    [Theory]
    [InlineData("LightningSpearPlayer", 25)]
    [InlineData("EtherealKnivesPlayer", 110)]
    [InlineData("SoulrendPlayer", 25)]
    [InlineData("ExplosiveGrenadePlayer", 0)]
    public void One_projectile_has_the_skills_own_variation(string effect, int variation)
    {
        if (!Ready) return;
        int Own(string stat) => Gem(effect).Effect.Sets![0].Stats.GetValueOrDefault(stat);
        Assert.Equal(variation, InstanceSessionPoe2.SpeedVariationOf(Own, new SkillModifiers(), 1));
        if (effect == "ExplosiveGrenadePlayer") Assert.Equal(15, InstanceSessionPoe2.SpeedVariationOf(Own, new SkillModifiers(), 2));
    }

    // The spear leaves at another speed each time, 12.5 % faster or slower at most, and the one the client rolls for its action.
    [Fact]
    public void A_lightning_spear_flies_at_the_speed_its_action_rolls()
    {
        if (!Ready) return;
        var s = SkillsWestWorldPoe2.Fight("LightningSpearPlayer", 1, [SkillsWestWorldPoe2.Still(230, 200, 10_000_000, level: 1)], CharacterClass.Huntress);
        Run(s, 0.1, 1);
        var field = typeof(InstanceSessionPoe2).GetField("_skillProjectiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var speeds = new List<double>();
        for (int n = 0; n < 12; n++)
        {
            double at = 1 + 3 * n;
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 230, 200), at);
            object? spear = null;
            for (double t = at; spear is null && t < at + 2.5; t += 0.01)
            {
                s.Tick(t);
                spear = ((System.Collections.IEnumerable)field.GetValue(s)!).Cast<object>().FirstOrDefault();
            }
            Assert.NotNull(spear);
            object use = spear.GetType().GetField("Use")!.GetValue(spear)!;
            double speed = (double)spear.GetType().GetField("CellsPerSecond")!.GetValue(spear)!;
            double plain = InstanceSessionPoe2.AttackProjectileSpeed("LightningSpearPlayer");
            var sequence = (ushort)use.GetType().GetProperty("Sequence")!.GetValue(use)!;
            Assert.Equal(InstanceSessionPoe2.SpeedVariation(25, sequence, 2, s.PlayerId), speed / plain, 6);
            speeds.Add(speed / plain);
            Run(s, at, at + 2.9);
        }
        Assert.All(speeds, x => Assert.InRange(x, 0.875, 1.125));
        Assert.True(speeds.Distinct().Count() > 8);
    }
}
