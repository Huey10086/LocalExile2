using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the quality of the Warrior's gems gives, where the skill's own tests leave it open, by the numbers of the texts.</summary>
public class WarriorQualityPoe2Tests
{
    // "Breaks 3 Armour" (4918 at level 20), "20% more Armour broken" with 20 quality: 3.6 and 5901.6, in whole points.
    [Theory]
    [InlineData(1, 0, 3)]
    [InlineData(1, 20, 3)]
    [InlineData(20, 0, 4918)]
    [InlineData(20, 20, 5901)]
    public void Armour_breaker_breaks_more_with_quality(int level, int quality, int broken)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", level, quality, [Still(206, 200, rarity: MonsterRarity.Unique).With(armour: 1_000_000)], rules: true);
        int before = s.MonsterArmour(0, 1);
        Assert.Single(Hits(s, 1, 2.2, 1, target: 0));
        Assert.Equal(broken, before - s.MonsterArmour(0, 2.2));
    }

    // Accuracy falls off from 20 cells on, by 90 % over 100 cells; 20 quality takes 50 of the 90 away. Sunder's last wave at 75 cells:
    // 1 - 0.90 x 0.55 = 0.505 of the accuracy, and 1 - 0.40 x 0.55 = 0.78 with the quality.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sunders_quality_keeps_accuracy_over_distance(int level)
    {
        if (!Ready) return;
        const int Evasion = 5000;
        // The first attack hits from a roll of 100 - chance on.
        int Chance(int x, int quality)
        {
            int low = 0, high = 100;
            while (low < high)
            {
                int roll = (low + high) / 2;
                var s = Fight("SunderPlayer", level, quality, [Still(x, 200).With(armour: 0, evasion: Evasion)], rules: true);
                s.BonusPlayerStats.Remove("global_always_hit");
                s.BonusPlayerStats["accuracy_rating"] = 1000;
                s.ClipMoves = false;        // the distance is the one he starts at, not what the clip leaves of it
                s.CombatRandom = new ItemWorldPoe2.Always((roll + 0.5) / 100);
                if (Hits(s, 1, 5, 1, aim: (10, 0)).Count > 0) high = roll; else low = roll + 1;
            }
            return 100 - low;
        }
        double near = Chance(207, 0) / 100.0;
        Assert.InRange(near, 0.3, 0.95);
        Assert.Equal(near, Chance(207, 20) / 100.0);
        // The chance to hit is 1.25 A / (A + 0.3 E).
        double accuracy = near * 0.3 * Evasion / (1.25 - near);
        double Expected(double share) => 1.25 * accuracy * share / (accuracy * share + 0.3 * Evasion);
        Assert.InRange(Chance(275, 0) / 100.0, Expected(0.505) - 0.02, Expected(0.505) + 0.02);
        Assert.InRange(Chance(275, 20) / 100.0, Expected(0.78) - 0.02, Expected(0.78) + 0.02);
    }
}
