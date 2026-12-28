using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Coursing Current (InstanceSessionPoe2.SupportTriggers.cs): a shock sends a chaining projectile to the Drenched. The player stands at (200, 200).</summary>
public class GemsKnownCurrentPoe2Tests : SkillSurveyKitPoe2
{
    const string Current = "Coursing Current", Effect_ = "TriggeredDeadlyCurrentAttackPlayer";

    // The one struck, one 40 cells on, one 95 from the first and 55 from the second, one near that is dry.
    static int[] Lost(string? support, int level, params int[] drenched)
    {
        var s = Equipped($"Mace Strike:{level}", support, [], Still(205, 200, Many), Still(245, 200, Many), Still(300, 200, Many), Still(215, 210, Many));
        s.AilmentRandom = new Middle(0);
        s.BonusPlayerStats["attack_minimum_added_lightning_damage"] = s.BonusPlayerStats["attack_maximum_added_lightning_damage"] = 100;
        s.BonusPlayerStats["shock_chance_+%"] = 100_000_000;      // against a monster of this much life
        foreach (int i in drenched) s.DrenchForTest(i, 60, 0, 1);
        UseFirst(s, 0.5, 1.6);
        return Losses(s, 4);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_goes_from_the_shocked_target_to_the_drenched_ones_and_on(int level)
    {
        if (!HitSupports) return;
        int[] plain = Lost(null, level, 1, 2);
        Assert.True(plain[0] > 0);
        Assert.Equal([0, 0, 0], plain[1..]);
        int[] with = Lost(Current, level, 1, 2);
        // Its share of what the weapon deals, all of it lightning: its hand is "nothing" only where no weapon is held (0x1427cae30), and its levels
        // bring no damage. It shocks too, and so sets off the next, until its six uses are gone: from the first enemy to 1 and on to 2, then by turns
        // 2, 1, 2, 1, 2. All but the first blow on each find it shocked (20 % more).
        double one = plain[0] / Share(GemNamed("Mace Strike"), level) * Share(Effect(Effect_), level);
        Assert.Equal(6, Effect(Effect_).At(level)!.Combat!.Uses);
        Assert.InRange(with[1], one * (1 + 2 * 1.2) - 3, one * (1 + 2 * 1.2) + 3);
        Assert.InRange(with[2], one * (1 + 3 * 1.2) - 4, one * (1 + 3 * 1.2) + 4);
        Assert.Equal(0, with[3]);
        // Nobody Drenched, or only one out of its reach: nothing.
        Assert.Equal([0, 0, 0], Lost(Current, level)[1..]);
        Assert.Equal([0, 0, 0], Lost(Current, level, 2)[1..]);
        if (level == 20) SupportProof.Of(Current, "support_%_chance_to_trigger_deadly_current_on_shock_or_electrocute");
    }
}
