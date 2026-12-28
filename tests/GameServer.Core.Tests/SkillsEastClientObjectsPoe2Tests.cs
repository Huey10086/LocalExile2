using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The bell, the crystal and the whirlwinds as objects of the client: made, struck by a click, broken and removed.</summary>
public class SkillsEastClientObjectsPoe2Tests
{
    const string Locus = "FrozenLocusPlayer", Bell = "TempestBellPlayer", Strike = "KillingPalmPlayer", Whirl = "WhirlingSlashPlayer";
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static List<(double At, byte[] M)> Play(InstanceSessionPoe2 s, byte[]? use, double at, double until)
    {
        var sent = new List<(double, byte[])>();
        if (use is not null) sent.AddRange(s.Handle(use, at).Select(m => (at, m)));
        s.Handle(LetGo, at);
        for (double t = at + 0.01; t < until; t += 0.01) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    static uint Made(List<(double At, byte[] M)> sent, string type) =>
        BinaryPrimitives.ReadUInt32BigEndian(Assert.Single(sent, x => Of(x.M, type)).M.AsSpan(2));

    static bool Of(byte[] m, string type)
    {
        // The same message with an empty body, up to the type's hash.
        if (Id(m) != 0x2f7) return false;
        byte[] same = InstanceProtocolPoe2.CreateObject(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), InstanceEntities.ObjectTypeHash(type), []);
        return m.AsSpan(0, 17).SequenceEqual(same.AsSpan(0, 17));
    }

    static double Gone(List<(double At, byte[] M)> sent, uint id) => Assert.Single(sent, x => Id(x.M) == 0x2fa && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(2)) == id).At;

    [Fact]
    public void A_bell_is_made_rung_by_a_strike_on_it_and_breaks()
    {
        if (!Ready) return;
        var s = InFight([Bell, Strike], 1, 1, Still(240, 200));
        GiveCombo(s, Skill, 4, 1);
        uint bell = Made(Play(s, PresetWorldPoe2.UseAt(Skill, 6, 0), 1, 3), InstanceSessionPoe2.BellObject);
        var stands = Assert.Single(s.StandingObjects);
        byte[] blow = PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), bell, stands.Cell.X, stands.Cell.Y);
        Play(s, blow, 3, 4.5);
        Assert.Equal(9, s.StandingObjects[0].Left);
        object ringing = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
        ringing.GetType().GetField("Left")!.SetValue(ringing, 1.0);   // it stands too short for ten strikes one by one
        var sent = Play(s, blow, 4.5, 6);
        Assert.Empty(s.StandingObjects);
        double broke = Assert.Single(sent, x => Id(x.M) == 0x2f9 && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(2)) == bell).At;
        Assert.InRange(Gone(sent, bell) - broke, 0.14, 0.17);
    }

    [Fact]
    public void A_crystal_is_made_and_goes_when_its_time_is_up()
    {
        if (!Ready) return;
        var s = InFight(Locus, 1, 1);
        var sent = Play(s, PresetWorldPoe2.UseAt(Skill, 6, 0), 1, 3);
        uint crystal = Made(sent, InstanceSessionPoe2.CrystalObject);
        double until = Assert.Single(s.StandingObjects).Until;
        Assert.InRange(Gone(Play(s, null, 3, until + 0.5), crystal), until, until + 0.02);
    }

    [Fact]
    public void A_crystal_stands_as_long_after_a_pause()
    {
        if (!Ready) return;
        double End(double pause)
        {
            var s = InFight(Locus, 1, 1);
            uint crystal = Made(Play(s, PresetWorldPoe2.UseAt(Skill, 6, 0), 1, 3), InstanceSessionPoe2.CrystalObject);
            if (pause > 0) HeldSkillsPoe2TestsLockout.Pause(s, true, 3);
            for (double t = 3; t < 3 + pause; t += 0.01) Assert.DoesNotContain(s.Tick(t), m => Id(m) == 0x2fa);
            if (pause > 0) HeldSkillsPoe2TestsLockout.Pause(s, false, 3 + pause);
            return Gone(Play(s, null, 3 + pause, 3 + pause + 30), crystal);
        }
        Assert.InRange(End(40) - End(0), 39.97, 40.03);
    }

    [Fact]
    public void A_whirlwind_is_made_anew_when_it_grows_and_bursts_when_it_collapses()
    {
        if (!Ready) return;
        // An enemy with a body, at which his clip stops: past nothing he would run on, out of his whirlwind.
        var s = InFight(Whirl, 1, 1, Still(206, 200) with { Variety = ItemWorldPoe2.ZombieBody });
        uint first = Made(Play(s, PresetWorldPoe2.UseAt(Skill, 6, 0), 1, 3), InstanceSessionPoe2.WhirlwindObject);
        var grown = Play(s, PresetWorldPoe2.UseAt(Skill, 6, 0), 3, 5);
        uint second = Made(grown, InstanceSessionPoe2.WhirlwindObject);
        Gone(grown, first);
        Assert.Equal(2, Assert.Single(s.Whirlwinds).Stages);
        s.Walk.Place(260, 200, 5);
        var left = Play(s, null, 5, 7);
        double away = Gone(left, second);
        uint burst = Made(left, InstanceSessionPoe2.ReleasedEffectType);
        Assert.InRange(Gone(left, burst) - away, 0.99, 1.02);
    }
}
