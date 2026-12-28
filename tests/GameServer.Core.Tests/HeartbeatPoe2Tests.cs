using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The heartbeat's answer on the 1.0 client, and the table as side_stream.py writes it; the answers themselves are
/// proven in <see cref="LatencyAnswersPoe2Tests"/>.</summary>
public class HeartbeatPoe2Tests
{
    [Fact]
    public void Only_a_heartbeat_is_one_and_its_ids_are_0x21_and_0x22_on_the_1_0_wire()
    {
        Assert.True(Poe2LatencyAnswers.IsTick([0, 0x1c, 0, 0, 0, 0, 0]));
        Assert.False(Poe2LatencyAnswers.IsTick([0, 0x1d, 0]));
        Assert.False(Poe2LatencyAnswers.IsTick([0]));
        Assert.Equal(0x21, Poe2WireIds.Client100.ToWire([0, 0x1c])[1]);
        Assert.Equal(0x22, Poe2WireIds.Client100.ToWire([0, 0x1d])[1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"mask": "00", "swaps": []}""")]
    [InlineData("""{"swaps": []}""")]
    [InlineData("""{"mask": "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f202122232425262728292a2b2c2d2e2f303132333435363738393a3b3c3d3e3f", "swaps": [[0, 21]]}""")]
    public void The_generators_file_is_not_used_when_its_table_is_missing_or_another(string? text)
    {
        string path = Path.Combine(Path.GetTempPath(), $"side-stream-{Guid.NewGuid():N}.json");
        try
        {
            if (text is not null) File.WriteAllText(path, text);
            Assert.Null(Poe2LatencyAnswers.LoadMask(path, "mask"));
        }
        finally { File.Delete(path); }
    }
}
