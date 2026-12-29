using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The NPC barks the server plays: S→C 0x1f2 and the Tree of Souls' Hooded One (Poe2Barks).</summary>
[Collection(nameof(BarksPoe2Tests)), CollectionDefinition(nameof(BarksPoe2Tests), DisableParallelization = true)]
public sealed class BarksPoe2Tests : IDisposable
{
    public BarksPoe2Tests() => Poe2Barks.TreeCries = true;   // off by default: the older lines stay testable
    public void Dispose() => Poe2Barks.TreeCries = false;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000");
    static readonly Poe2Areas.Area Grelwood = Poe2Areas.ById("G1_4")!;
    static readonly string[] NpcComponents = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable"];

    // His NPCs row and his lines (HoodedOneHelpWild1-3): 1.0's tables have them elsewhere, and Balbala's lines at 7704-7706.
    static int Row => 299;
    static int[] Lines => [7624, 7625, 7626];

    static ServerObjectPoe2 HoodedOne(int x, int y) => new(Poe2Barks.HoodedOneInTree.TypePath, x, y, NpcComponents) { NpcRow = Row };

    static InstanceSessionPoe2 Session(IEnumerable<string>? flags, bool barks, params ServerObjectPoe2[] objects) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, serverObjects: objects,
            questFlags: flags, area: Grelwood, random: new Random(1)) { Barks = barks };

    static bool IsBark(byte[] m) => m.Length >= 2 && (m[0] << 8 | m[1]) == InstanceNpcsPoe2.TextAudioId;

    [Fact]
    public void Text_audio_writes_the_object_header_the_speaker_the_line_and_its_options()
    {
        var m = InstanceNpcsPoe2.TextAudio(0x1001, 300, 7704, delayMs: 1500, InstanceNpcsPoe2.TextAudioMode.Queue,
            interrupt: true, bone: 0x11223344);

        Assert.Equal("01F2" + "00001001" + "00000000" + "00" + "0000" + "012C" + "1E18" + "000005DC" + "02" + "01" + "11223344",
            Convert.ToHexString(m));
        Assert.Equal(27, m.Length);
    }

    [Fact]
    public void Text_audio_plays_at_once_by_default_like_the_clients_own_PlayTextAudio()
    {
        var m = InstanceNpcsPoe2.TextAudio(0x1001, 300, 7705);

        // No delay, mode 1 (Play), no interrupt, no bone: the object itself.
        Assert.Equal("00000000" + "01" + "00" + "00000000", Convert.ToHexString(m, m.Length - 10, 10));
    }

    [Fact]
    public void The_hooded_one_calls_out_once_when_the_player_comes_within_his_trigger()
    {
        var session = Session([], barks: true, HoodedOne(260, 200));
        session.Handle(AreaGenerated, 0);

        Assert.DoesNotContain(session.Tick(0), IsBark);   // 60 cells away: outside his radius of 50
        session.Handle(WalkEast, 0);
        var sent = session.Tick(1.5);                     // at 215: 45 cells away

        var bark = Assert.Single(sent, IsBark);
        Assert.Equal(session.ServerObjectId(0), System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bark.AsSpan(2)));
        Assert.Equal(Row, bark[13] << 8 | bark[14]);
        Assert.Contains(bark[15] << 8 | bark[16], Lines);
        Assert.DoesNotContain(session.Tick(2), IsBark);  // still inside: no repeat
    }

    [Fact]
    public void The_hooded_one_is_silent_once_released_or_with_barks_off()
    {
        var released = Session(["TreeOfSoulsMentorReleased"], barks: true, HoodedOne(210, 200));
        released.Handle(AreaGenerated, 0);
        var off = Session([], barks: false, HoodedOne(210, 200));
        off.Handle(AreaGenerated, 0);

        Assert.DoesNotContain(released.Tick(0.1), IsBark);
        Assert.DoesNotContain(off.Tick(0.1), IsBark);
    }

    [Fact]
    public void Only_the_types_with_a_server_bark_have_one()
    {
        Poe2Barks.TreeCries = false;
        Assert.Null(Poe2Barks.Of("metadata/npc/four_act1/hoodedmentoroldforestintree"));   // official, 28 Dec, 1.0.1: 9 approaches, no line
        Poe2Barks.TreeCries = true;
        Assert.Same(Poe2Barks.HoodedOneInTree, Poe2Barks.Of("metadata/npc/four_act1/hoodedmentoroldforestintree"));
        Assert.Null(Poe2Barks.Of("Metadata/NPC/Four_Act1/HoodedMentor"));
        Assert.Null(Poe2Barks.Of("Metadata/NPC/Four_Act1/ExecutionerFemaleNPC"));   // Leitis' shout is her .ot's own
    }

    [Fact]
    public void A_hooded_one_released_before_the_player_is_near_never_calls()
    {
        // Entry at 45 cells, out again, in again: one call each time he is still bound, none once the release flag is there.
        string release = Poe2Barks.HoodedOneInTree.DisableFlag!;
        byte[] west = Convert.FromHexString("006300BF4C00000000");
        List<double> Calls(double freed)
        {
            var calls = new List<double>();
            var session = Session([], barks: true, HoodedOne(255, 200));
            session.Handle(AreaGenerated, 0);
            for (int i = 0; i < 100; i++)
            {
                double now = i / 10.0;
                if (now >= freed && !session.QuestFlags.Contains(release)) _ = session.SetQuestFlags([release]).ToList();
                if (i % 40 == 0) session.Handle(WalkEast, now);
                if (i % 40 == 20) session.Handle(west, now);
                calls.AddRange(session.Tick(now).Where(IsBark).Select(_ => now));
            }
            return calls;
        }
        var bound = Calls(99);
        Assert.Equal(3, bound.Count);                          // each entry calls once
        Assert.Empty(Calls(0));
        Assert.Equal(bound[..1], Calls(bound[0] + 0.5));       // freed while inside: neither then nor at the next entry
        Assert.Equal(bound[..1], Calls(bound[1] - 0.1));
    }
}
