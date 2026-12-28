using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The bow's channels that shoot when they are let go: nothing flies while they are held, one arrow after it, and the client is told to end
/// the channel. In blow16e (2026-12-27) the targets of two of them were dead 1.1 s before the client's arrow was there.</summary>
public class BowChannelsPoe2Tests
{
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static bool HasClips => Has(PresetWorldPoe2.Clips.HasStages, "player-clips.json has no stages: run scripts/re/poe2/player_clips.py");

    [Theory]
    [InlineData("SnipePlayer")]
    [InlineData("DetonatingArrowPlayer")]
    [InlineData("PerfectSquallPlayer")]
    public void Nothing_flies_before_it_is_let_go_and_one_arrow_after(string skill)
    {
        if (!Ready || !HasClips) return;
        var s = InFight(skill, 1, 1, Still(220, 200));
        var (shots, ended) = (new List<double>(), new List<double>());
        double now = 1;
        s.MonsterTrace = l => { if (l.StartsWith("lab-shot ", StringComparison.Ordinal)) shots.Add(now); };
        void Note(IEnumerable<byte[]> sent) { foreach (var m in sent) if (m.Length > 2 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.FinishChannelId) ended.Add(now); }
        int full = (int)s.MonsterLife(0);
        Note(s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 220, 200), now));
        for (now = 1.01; now < 2.2; now += 0.01) Note(s.Tick(now));
        Assert.Empty(shots);
        Assert.Empty(ended);
        Assert.Equal(full, (int)s.MonsterLife(0));
        Note(s.Handle(LetGo, now));
        for (; now < 3.5; now += 0.01) Note(s.Tick(now));
        Assert.InRange(Assert.Single(shots), 2.19, 2.3);
        Assert.Single(ended);
        Assert.True((int)s.MonsterLife(0) < full);
    }

    [Fact]
    public void The_staged_arrows_record_says_how_many_stages_it_gains()
    {
        if (!Ready) return;
        var stats = InstanceGemsPoe2.Skill(Gem("DetonatingArrowPlayer"), 1, 0)!.SkillStats!;
        Assert.Contains((Protocol.Poe2Build.Stat(0x5682), 4), stats);
    }

    // The client lets go of no arrow without a stage: let go at once, it flies when the first is gained.
    [Fact]
    public void The_staged_arrow_waits_for_its_first_stage()
    {
        if (!Ready || !HasClips) return;
        var s = InFight("DetonatingArrowPlayer", 1, 1, Still(220, 200));
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 220, 200), 1);
        Assert.True(s.ChannelLeast >= s.ChannelStages[0], $"{s.ChannelLeast} before {s.ChannelStages[0]}");
    }
}
