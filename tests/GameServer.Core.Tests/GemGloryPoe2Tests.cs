using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Glory a gem's own skill needs (InstanceSessionPoe2.GemGlory.cs), with the real game data.</summary>
public class GemGloryPoe2Tests
{
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hammer_of_the_Gods_waits_for_its_glory_and_spends_it(int level)
    {
        if (!Ready) return;
        var s = Fight("HammerOfTheGodsPlayer", level, [Still(215, 200)]);
        Use(s, 1, 4, 15);
        Assert.Equal(0, Lost(s, 0));
        s.FillGlory(4);
        Assert.Equal(20, s.GloryOf("HammerOfTheGodsPlayer"));
        Use(s, 4, 8, 15);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, s.GloryOf("HammerOfTheGodsPlayer"));
        double lost = Lost(s, 0);
        Use(s, 8, 12, 15);
        Assert.Equal(lost, Lost(s, 0));
    }

    // "Glory is not lost if the use is interrupted" (patch 0.2.0e): a roll before the hammer is called. Once it falls, it falls.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_hammer_interrupted_before_its_contact_gives_its_glory_back(int level)
    {
        if (!Ready) return;
        byte[] roll = Convert.FromHexString("01A500000001030400FF000000001000000007");
        (int Glory, double Lost) Rolled(double part)
        {
            var s = Fight("HammerOfTheGodsPlayer", level, [Still(215, 200)]);
            s.FillGlory(1);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);       // the key let go: the use is not repeated
            Assert.Equal(0, s.GloryOf("HammerOfTheGodsPlayer"));
            double at = 1 + s.LastPlayerAction!.Value.Seconds * part;
            for (double t = 1.02; t < at; t += 0.02) s.Tick(t);
            s.Handle(roll, at);
            for (double t = at; t < 9; t += 0.02) s.Tick(t);
            return ((int)s.GloryOf("HammerOfTheGodsPlayer"), Lost(s, 0));
        }
        Assert.Equal((20, 0.0), Rolled(0.1));
        var late = Rolled(0.95);
        Assert.Equal(0, late.Glory);
        Assert.True(late.Lost > 0);
    }

    // "generates 100% (200%) of Monster Power as Glory when you Heavy Stun a target": a normal one's Power is 1.
    [Theory]
    [InlineData("HammerOfTheGodsPlayer", CharacterClass.Warrior, 1)]
    [InlineData("RainOfSteelPlayer", CharacterClass.Duelist, 2)]
    public void A_heavy_stun_gives_the_monsters_power(string effect, CharacterClass @class, double glory)
    {
        if (!Ready) return;
        var s = Fight(effect, 1, [Still(215, 200)], @class);
        WornStats.Call(s, "OnMonsterHeavyStunned", 0, 1.0);
        Assert.Equal(glory, s.GloryOf(effect));
        for (int k = 0; k < 60; k++) WornStats.Call(s, "OnMonsterHeavyStunned", 0, 1.1);
        Assert.Equal(effect == "RainOfSteelPlayer" ? 40 : 20, s.GloryOf(effect));
    }

    [Fact]
    public void The_client_is_told_what_is_needed_and_held()
    {
        if (!Ready) return;
        var s = Fight("HammerOfTheGodsPlayer", 1, [Still(215, 200)]);
        var record = s.PlayerSkills.Single(r => r.Id == Slot());
        Assert.Contains((InstanceGemsPoe2.GloryRequiredStat, 20), record.SkillStats!);
        Assert.Contains((InstanceGemsPoe2.GloryMaximumStat, 20), record.SkillStats!);
        s.FillGlory(1);
        byte[] told = InstanceTasksPoe2.SetGlory(s.PlayerId, Slot(), 2000, false);
        Assert.Contains(Run(s, 1, 1.5), m => m.Message.Length == told.Length && m.Message.AsSpan(0, told.Length - 4).SequenceEqual(told.AsSpan(0, told.Length - 4)));
    }

    // The client asks for the Glory once it has read the action's whole frame, and drops the action when it is spent there or was never told.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_frame_of_an_action_tells_the_glory_it_needs_and_not_what_it_spent(bool begunByTick)
    {
        if (!Ready) return;
        var s = Fight("HammerOfTheGodsPlayer", 1, [Still(215, 200)]);
        for (double t = 0.5; t < 1; t += 0.02) s.Tick(t);                       // told: 0
        int? Told(IEnumerable<byte[]> sent)
        {
            byte[] like = InstanceTasksPoe2.SetGlory(s.PlayerId, Slot(), 0, false);
            return sent.LastOrDefault(m => m.Length == like.Length && m.AsSpan(0, like.Length - 8).SequenceEqual(like.AsSpan(0, like.Length - 8))) is { } told
                ? BitConverter.ToInt32(told, told.Length - 8) : null;
        }
        bool Starts(IEnumerable<byte[]> sent) => sent.Any(m => m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff));
        s.FillGlory(1);
        IReadOnlyList<byte[]> frame;
        double at = 1;
        if (begunByTick)
        {
            Assert.True(Starts(s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 15, 0), at)));
            s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            double free = at + s.LastPlayerAction!.Value.Seconds;                // the use waits behind the swing
            for (at += 0.02; at < free - 0.2; at += 0.02) s.Tick(at);
            Assert.False(Starts(s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), at)));
            do frame = s.Tick(at += 0.02); while (!Starts(frame) && at < 4);
            Assert.NotEqual(0, Told(frame) ?? 2000);
        }
        else
        {
            frame = s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), at);
            Assert.Equal(2000, Told(frame));
        }
        Assert.True(Starts(frame));
        Assert.Equal(0, s.GloryOf("HammerOfTheGodsPlayer"));
        Assert.Equal(0, Told(s.Tick(at + 0.02)));                                // the next one
    }

    [Fact]
    public void A_skill_that_needs_none_is_never_refused()
    {
        if (!Ready) return;
        var s = Fight("EarthrendPlayer", 1, [Still(215, 200)], CharacterClass.Duelist);
        Use(s, 1, 4, 20);
        Assert.True(Lost(s, 0) > 0);
    }
}
