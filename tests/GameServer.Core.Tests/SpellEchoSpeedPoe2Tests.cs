using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

public class SpellEchoSpeedPoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Ice Nova", "Spell Echo", 1)]
    [InlineData("Ice Nova", "Zarokh's Refrain", 1)]     // "per Spell Echoed Recently": the spell, not its echoes
    [InlineData("Ice Nova", "Spell Cascade", 0)]
    [InlineData("Enfeeble", null, 1)]
    public void Cast_speed_counts_an_echoed_spell_once_and_expires(string spell, string? support, int echoed)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled(spell, support, 1, Still(206, 200, Many)));
        s.BonusPlayerStats["cast_speed_+%_per_spell_echoed_recently_up_to_30%"] = 12;
        s.BonusPlayerStats[InstanceSessionPoe2.FinalEchoCascades] = 1;
        if (support == null) s.BonusPlayerStats[InstanceSessionPoe2.EchoChance] = 100;
        int Speed(double t) => s.CombatStats(t).GetValueOrDefault("base_cast_speed_+%");
        int plain = Speed(0.4);
        s.Handle(PresetWorldPoe2.UseAt(First, 1, 0), 0.5);
        s.Handle(Release, 0.52);
        Assert.Equal(plain, Speed(0.53));
        for (double t = 0.54; t < 4; t += Frame) s.Tick(t);
        Assert.Equal(echoed, s.PlayerState("number_of_spells_echoed_recently", 4));
        Assert.Equal(plain + Math.Min(30, 12 * echoed), Speed(4));
        // Speed is part of the skill records. Its changes are pushed on the session tick.
        for (double t = 4; t <= 9; t += Frame) s.Tick(t);
        Assert.Equal(0, s.PlayerState("number_of_spells_echoed_recently", 9));
        Assert.Equal(plain, Speed(9));
    }
}
