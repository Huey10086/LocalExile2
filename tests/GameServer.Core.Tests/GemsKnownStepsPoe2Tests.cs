using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Stomping Ground on the runs of Stampede and Shield Charge (InstanceSessionPoe2.AttackForms.cs). The player stands at (200, 200) and runs to the
/// right; the monster stands 15 cells beside the first step, where the run itself does not reach it.</summary>
public class GemsKnownStepsPoe2Tests
{
    const string Ground = "Stomping Ground";

    static bool Off => !Ready || !PresetWorldPoe2.Clips.HasSteps;

    [Fact]
    public void Stampedes_steps_send_a_shockwave()
    {
        if (Off) return;
        List<(double At, int Monster, double Life)> Run(string? support) => Hits(Fight("StampedePlayer", 20, 0, [Still(215, 215)], support: support), 1, 4, 1, aim: (50, 0));
        Assert.Empty(Run(null));
        var wave = Assert.Single(Run(Ground));       // the next step is 25 cells on, the shockwave reaches 18
        Assert.InRange(wave.At, 1.47, 1.51);
    }

    [Fact]
    public void Shield_Charges_steps_send_shockwaves()
    {
        if (Off) return;
        const double Loop = 0.666;
        double pace = SkillsEastWorldPoe2.Data("ShieldChargePlayer", 20, 0, "shield_charge_base_movement_speed"), far = SkillsEastWorldPoe2.Data("ShieldChargePlayer", 20, 0, "shield_charge_extra_distance");
        double[] steps = [.. Enumerable.Range(0, 20).Select(k => (k / 2 * Loop + (k % 2 == 0 ? 0.212 : 0.520)) * pace).Where(c => c <= far)];
        Assert.NotEmpty(steps);
        int x = 200 + (int)Math.Round(steps[0]);
        List<(double At, int Monster, double Life)> Run(string? support) =>
            Hits(Fight("ShieldChargePlayer", 20, 0, [Still(x, 215)], wear: [Base(5), Base(28)], support: support), 1, 6, 1, aim: (60, 0));
        Assert.Empty(Run(null));
        var waves = Run(Ground);
        double Away(double c) => Math.Sqrt(Math.Pow(200 + c - x, 2) + 15 * 15);
        Assert.InRange(waves.Count, steps.Count(c => Away(c) < 17), steps.Count(c => Away(c) < 23));
        // At the pace of the run, whatever the wind-up is.
        if (waves.Count > 1) Assert.Equal((steps[1] - steps[0]) / pace, waves[1].At - waves[0].At, 0.05);
    }
}
