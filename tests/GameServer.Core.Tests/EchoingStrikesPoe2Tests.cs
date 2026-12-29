using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Echoing Strikes (InstanceSessionPoe2.EchoingStrikes.cs): the next Strike with a sword and its afterimages.</summary>
public class EchoingStrikesPoe2Tests : SkillSurveyKitPoe2
{
    const uint Swing = Poe2StartingSkills.WeaponAttackId;
    static readonly uint Echoing = InstanceGemsPoe2.GemSkillId(0);

    static InstanceSessionPoe2 World(string gem, int charges, params (int X, int Y)[] at)
    {
        var s = Equipped(gem, null, [], [.. at.Select(c => Still(c.X, c.Y, Many))]);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.9999));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.5);
        return s;
    }

    static void Ready(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseAt(Echoing, 3, 0), at);
        s.Handle(Release, at + 0.02);
    }

    // What a swing at the first monster takes from each.
    static double[] Swung(InstanceSessionPoe2 s, int count, double at)
    {
        double[] had = [.. Enumerable.Range(0, count).Select(i => (double)s.MonsterLife(i))];
        s.Handle(PresetWorldPoe2.UseOn(Swing, s.MonsterId(0), 204, 200), at);
        s.Handle(Release, at + 0.02);
        To(s, at + 0.03, at + 1.8);
        return [.. had.Select((life, i) => life - s.MonsterLife(i))];
    }

    static readonly (int, int)[] Five = [(204, 200), (200, 220), (200, 180), (185, 200), (225, 200)];

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void The_next_strike_is_echoed_once_and_once_more_for_each_charge(int charges)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World("Echoing Strikes:20", charges, Five);
        Ready(s, 1);
        To(s, 1.03, 3);
        Assert.Equal((0, 1 + charges), (s.Charges(ChargeTypePoe2.Frenzy, 3), s.ReadiedStrikeEchoes(3)));
        var lost = Swung(s, 5, 3);
        Assert.True(lost[0] > 0);
        Assert.Equal(1 + charges, lost.Skip(1).Count(l => l > 0));
        Assert.All(lost.Skip(1).Where(l => l > 0), l => Assert.InRange(l / lost[0], 0.49, 0.51));   // "The Echo deals 50% less damage"
        Assert.Equal(0, s.ReadiedStrikeEchoes(5));
        Assert.Equal(1, Swung(s, 5, 5).Count(l => l > 0));                                             // the next one alone
    }

    [Fact]
    public void Without_a_charge_it_does_nothing_and_while_it_cools_down_it_is_not_used_again()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World("Echoing Strikes:20", 0, Five);
        Ready(s, 1);
        To(s, 1.03, 2);
        Assert.Equal(0, s.ReadiedStrikeEchoes(2));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 2);
        Ready(s, 2.1);
        To(s, 2.13, 3.5);
        Assert.Equal(2, s.ReadiedStrikeEchoes(3.5));
        s.GainCharges(ChargeTypePoe2.Frenzy, 3, 3.5);
        Ready(s, 3.6);                                    // 9 s of cooldown at level 20
        To(s, 3.63, 4.5);
        Assert.Equal((3, 2), (s.Charges(ChargeTypePoe2.Frenzy, 4.5), s.ReadiedStrikeEchoes(4.5)));
    }

    // 10 s from the end of its 0.8 s.
    [Theory]
    [InlineData(11.6, 2)]
    [InlineData(12.0, 0)]
    public void It_waits_ten_seconds_for_a_strike(double at, int echoes)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World("Echoing Strikes:20", 1, Five);
        Ready(s, 1);
        To(s, 1.03, at);
        Assert.Equal(echoes, Swung(s, 5, at).Skip(1).Count(l => l > 0));
    }
}
