using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

public class KaomsBlessingPoe2Tests : SkillSurveyKitPoe2
{
    // A warcry, optionally a cold spell, then two identical Fireballs. The passive alone is
    // toggled in the control, so any effect from Infernal Cry itself is present in both.
    static (double First, double Second) Fireballs(bool notable, bool cold, bool inferno)
    {
        var fire = GemNamed("Fireball");
        List<SavedGem> gems = [new(fire.Hash, 20, 0), new(GemNamed("Infernal Cry").Hash, 1, 1), new(GemNamed("Ice Nova").Hash, 1, 2)];
        if (inferno) gems.Add(new(GemNamed("Ancestral Inferno").Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(fire), gems, [Still(205, 200, Many)], new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        s.Arrange("mana", 0.01, "on");
        if (notable) s.BonusPlayerStats[InstanceSessionPoe2.KaomsBlessing] = 1;
        To(s, 0.02, 1);
        SkillsWestWorldPoe2.Use(s, 1, 3, 5, slot: 1);
        if (cold) SkillsWestWorldPoe2.Use(s, 3, 5, 5, slot: 2);
        else To(s, 3, 5);
        double Hit(double at)
        {
            int before = s.MonsterLife(0);
            SkillsWestWorldPoe2.Use(s, at, at + 2.5, 5, target: 0);
            return before - s.MonsterLife(0);
        }
        return (Hit(5), Hit(8));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Only_the_next_hand_cast_fire_spell_is_boosted_and_sources_do_not_multiply(bool cold, bool inferno)
    {
        if (!HitSupports) return;
        var plain = Fireballs(false, cold, inferno);
        var blessed = Fireballs(true, cold, inferno);
        Assert.True(plain.First > 0 && plain.Second > 0);
        Assert.Equal(inferno ? 1.0 : 1.3, blessed.First / plain.First, 2);
        Assert.Equal(plain.Second, blessed.Second);
    }
}
