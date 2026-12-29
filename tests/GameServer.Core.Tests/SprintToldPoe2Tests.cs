using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>What the client is told of a sprint, and when (InstanceSessionPoe2.WasdSprint.cs, SprintToldWhole), against 64 sprints recorded on the
/// official server, 28 Dec, 1.0.1. The player rolls east with WASD and the key held; the roll begins at 0 and lasts a second.</summary>
[Collection(SharedState.Name)]
public class SprintToldPoe2Tests
{
    const uint Least = 2768, Speed = 2741, Falls = 2868;       // minimum_sprint_period, post_dodge_roll_sprint, sprint_heavy_stunnable

    static List<(double At, byte[] Message)> Sprint(bool told, double until, double? stopAt = null)
    {
        bool was = InstanceSessionPoe2.SprintToldWhole;
        InstanceSessionPoe2.SprintToldWhole = told;
        try
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))));
            s.Buffs = PresetWorldPoe2.BuffRows;
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            s.Handle([0, 0x62, 0, 1], 0);
            s.Tick(0);
            var move = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
            foreach (int value in new[] { 180, 0, 0, 0 }) InstanceProtocol.CompactInt(move, value);
            s.Handle(move.U8(0).ToArray(), 0);
            s.Handle(Convert.FromHexString("02E60001"), 0);
            s.Handle(Convert.FromHexString("01A500000001030400FF000000001000000000"), 0);
            var sent = new List<(double, byte[])>();
            for (int i = 1; i <= (int)Math.Round(until * 100); i++)
            {
                double t = i / 100.0;
                if (stopAt is { } stop && Math.Abs(t - stop) < 0.001) sent.AddRange(s.Handle(Convert.FromHexString("02E60000"), t).Select(m => (t, m)));
                sent.AddRange(s.Tick(t).Select(m => (t, m)));
            }
            return sent;
        }
        finally { InstanceSessionPoe2.SprintToldWhole = was; }
    }

    static bool Is(byte[] m, ushort id) => BinaryPrimitives.ReadUInt16BigEndian(m) == id;

    static double[] Told(List<(double At, byte[] Message)> sent, uint key, int value) =>
        [.. sent.Where(m => Is(m.Message, 0x1d3) && Contains(m.Message, key, value)).Select(m => m.At).Distinct()];

    // The key and its value as the message writes them, one after the other.
    static bool Contains(byte[] m, uint key, int value)
    {
        var w = new LoginWriter();
        InstanceProtocol.CompactUInt(w, key);
        InstanceProtocol.CompactInt(w, value);
        return m.AsSpan().IndexOf(w.ToArray()) > 0;
    }

    // Buff messages of a row: when, which instance, and the seconds it has to run (null: none told).
    static List<(double At, ushort Instance, float? Seconds)> Added(List<(double At, byte[] Message)> sent, uint row) =>
        [.. sent.Where(m => Is(m.Message, InstanceBuffsPoe2.AddBuffId) && BinaryPrimitives.ReadUInt16BigEndian(m.Message.AsSpan(15)) == row)
            .Select(m => (m.At, BinaryPrimitives.ReadUInt16BigEndian(m.Message.AsSpan(13)),
                m.Message.Length > 31 ? BinaryPrimitives.ReadSingleBigEndian(m.Message.AsSpan(27)) : (float?)null))];

    [Fact]
    public void The_start_brings_all_flags_and_the_three_buffs_in_one_frame()
    {
        var sent = Sprint(true, 1.5);
        double start = Told(sent, InstanceSessionPoe2.IsSprintingStat, 1)[0];
        foreach (uint key in new[] { StunPoe2.MustSprintKey, StunPoe2.AllHitsStunYouKey }.Concat(InstanceSessionPoe2.SprintFlags)) Assert.Equal(start, Told(sent, key, 1)[0]);
        foreach (uint row in new[] { Least, Speed, Falls }) Assert.Equal((start, (float?)null), Added(sent, row).Select(b => (b.At, b.Seconds)).First());

        // The recorded fault of ours: the flag alone, in the middle of the sprint.
        var before = Sprint(false, 1.5);
        Assert.Empty(Told(before, StunPoe2.MustSprintKey, 1));
        Assert.True(Told(before, StunPoe2.AllHitsStunYouKey, 1)[0] > Told(before, InstanceSessionPoe2.IsSprintingStat, 1)[0] + 0.5);
    }

    [Fact]
    public void The_rolls_end_brings_the_speed_and_two_buffs_again_and_the_least_time_ends_5_frames_later()
    {
        var sent = Sprint(true, 2.5);
        double fast = Told(sent, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)[0];
        Assert.InRange(fast, 1.0, 1.02);
        Assert.Equal(fast, Told(sent, InstanceSessionPoe2.EffectiveSprintSpeedStat, 50)[0]);
        var least = Added(sent, Least);
        Assert.Equal([null, 0.1f], least.Select(b => b.Seconds));
        Assert.Equal(least[0].Instance, least[1].Instance);
        Assert.Equal(fast, least[1].At);
        Assert.Equal(2, Added(sent, Speed).Count);
        Assert.Single(Added(sent, Falls));

        // Recorded: 0.165 s after the speed (0.658 against 0.493 s), the buff and the flag in one frame.
        double over = Told(sent, StunPoe2.MustSprintKey, 0)[^1];
        Assert.InRange(over - fast, 0.15, 0.18);
        Assert.Contains(sent, m => m.At == over && m.Message.SequenceEqual(InstanceBuffsPoe2.RemoveBuff(InstanceSessionPoe2.DefaultPlayerId, least[0].Instance)));
        Assert.Empty(Told(sent, StunPoe2.AllHitsStunYouKey, 0));        // the sprint goes on
    }

    [Fact]
    public void The_end_takes_every_flag_and_buff_back()
    {
        var sent = Sprint(true, 3, stopAt: 2);
        double end = Told(sent, InstanceSessionPoe2.IsSprintingStat, 0)[^1];
        Assert.InRange(end, 2, 2.02);
        foreach (uint key in InstanceSessionPoe2.SprintFlags) Assert.Equal(end, Told(sent, key, 0)[^1]);
        Assert.Equal(end, Told(sent, StunPoe2.AllHitsStunYouKey, 0)[0]);        // recorded: in the sprint's last frame, 46 of 46 without a bump
        foreach (uint row in new[] { Least, Speed, Falls })
            Assert.Contains(sent, m => m.Message.SequenceEqual(InstanceBuffsPoe2.RemoveBuff(InstanceSessionPoe2.DefaultPlayerId, Added(sent, row)[0].Instance)));
    }
}
