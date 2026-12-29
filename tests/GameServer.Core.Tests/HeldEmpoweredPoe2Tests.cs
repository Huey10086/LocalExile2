using GameServer.Core.Protocol.Instance;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>A held attack's swings each spend what empowers the next attack, as presses do (InstanceSessionPoe2.Buffs.cs, NoteSkillUse).</summary>
public class HeldEmpoweredPoe2Tests : SkillSurveyKitPoe2
{
    // What each of the first five strikes takes after an Infernal Cry on a monster of 10 Power: the cry empowers one attack.
    private static List<int> Strikes(bool cry, bool held, string? support)
    {
        var s = Equipped("Infernal Cry", support, ["Armour Breaker"], Still(204, 200, Many, MonsterRarity.Rare));
        s.Arrange("wear", 0.1, HeldFor(GemNamed("Armour Breaker"))!);
        s.SetPools(ward: 2000);     // Olroth's Conviction costs 500
        if (cry)
        {
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
        }
        To(s, 0.53, 3);
        uint blow = InstanceGemsPoe2.GemSkillId(1);
        var lost = new List<int>();
        int life = s.MonsterLife(0);
        double next = 3;
        if (held) s.Handle(PresetWorldPoe2.UseOn(blow, s.MonsterId(0), 204, 200), 3);
        for (double t = 3; t < 14 && lost.Count < 5; t += 1 / 60.0)
        {
            if (!held && t >= next)
            {
                s.Handle(PresetWorldPoe2.UseOn(blow, s.MonsterId(0), 204, 200), t);
                s.Handle(Release, t + 0.01);
                next += 1.5;
            }
            s.Tick(t);
            if (life - s.MonsterLife(0) is > 0 and var taken) lost.Add(taken);
            life = s.MonsterLife(0);
        }
        return lost;
    }

    [Theory]
    [InlineData(false, null, 1)]
    [InlineData(true, null, 1)]
    [InlineData(false, "Olroth's Conviction", 3)]
    [InlineData(true, "Olroth's Conviction", 3)]
    public void A_warcry_empowers_as_many_strikes_of_a_held_key_as_of_presses(bool held, string? support, int attacks)
    {
        if (!HitSupports) return;
        int plain = Strikes(false, held, support)[0];
        var after = Strikes(true, held, support);
        Assert.Equal(5, after.Count);
        Assert.All(after.Take(attacks), hit => Assert.True(hit > 1.2 * plain, $"{plain}: {string.Join(" ", after)}"));
        Assert.All(after.Skip(attacks), hit => Assert.Equal(plain, hit));
    }
}
