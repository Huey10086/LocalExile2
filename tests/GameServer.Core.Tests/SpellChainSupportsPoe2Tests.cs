using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The spells that chain by themselves (Arc, Exsanguinate, Orb of Storms, Galvanic Field) take the chains of their supports.
public class SpellChainSupportsPoe2Tests : SkillSurveyKitPoe2
{
    private static int Own(string skill, int set = 0)
    {
        var gem = GemNamed(skill);
        return gem.Effect.Stat(gem.Levels.Where(l => l.GemLevel <= 20).MaxBy(l => l.GemLevel)!.Combat, set, "number_of_chains");
    }

    // 30 enemies three cells apart, more than any of them reaches.
    private static Poe2Monster[] Crowd() => [.. Enumerable.Range(0, 30).Select(i => Still(212 + i % 6 * 3, 192 + i / 6 * 3, Many))];

    [Theory]
    [InlineData("Arc", null, 0, 1)]
    [InlineData("Arc", "Chain I", 1, 1)]
    [InlineData("Arc", "Chain II", 2, 1)]
    [InlineData("Arc", "Chain III", 2, 1)]
    [InlineData("Arc", "Dominus' Grasp", 0, 2)]
    [InlineData("Exsanguinate", null, 0, 1)]
    [InlineData("Exsanguinate", "Chain I", 1, 1)]
    [InlineData("Exsanguinate", "Dominus' Grasp", 0, 2)]
    public void It_goes_on_as_often_as_its_supports_say(string skill, string? support, int added, int times)
    {
        if (!HitSupports) return;
        var crowd = Crowd();
        var s = Equipped(skill, support, [], crowd);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 212, 192), 1);
        s.Handle(Release, 1.02);
        To(s, 1.03, 2.5);
        Assert.True(Own(skill) > 0);
        Assert.Equal(1 + (Own(skill) + added) * times, Enumerable.Range(0, crowd.Length).Count(i => s.MonsterLife(i) < Many));
    }

    [Theory]
    [InlineData(null, 0, 1)]
    [InlineData("Chain I", 1, 1)]
    [InlineData("Chain II", 2, 1)]
    [InlineData("Dominus' Grasp", 0, 2)]
    public void The_bolts_of_Orb_of_Storms_do_and_its_record_says_so(string? support, int added, int times)
    {
        if (!HitSupports) return;
        var crowd = Crowd();
        var s = Equipped("Orb of Storms", support, [], crowd);
        int due = (Own("Orb of Storms") + added) * times;
        Assert.Equal(due, s.PlayerSkills.First(k => k.Id == First).RecordStats!.Single(r => r.Key == Poe2SkillStatKeys.ByName["unscaled_number_of_chains_for_beams_from_modifiers"]).Value);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 198), 1);
        s.Handle(Release, 1.02);
        int[] before = [.. Enumerable.Repeat(Many, crowd.Length)];
        for (double t = 1.03; t < 6; t += Frame)
        {
            s.Tick(t);
            int[] now = [.. Enumerable.Range(0, crowd.Length).Select(s.MonsterLife)];
            int struck = now.Zip(before).Count(l => l.First < l.Second);
            if (struck > 0) { Assert.Equal(1 + due, struck); return; }      // the first bolt
        }
        Assert.Fail("no bolt");
    }
}
