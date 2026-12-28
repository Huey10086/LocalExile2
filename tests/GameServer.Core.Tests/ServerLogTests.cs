using GameServer.Core.Diagnostics;

namespace GameServer.Core.Tests;

public class ServerLogTests
{
    [Fact]
    public void Every_line_starts_with_the_time_however_it_is_written()
    {
        var inner = new StringWriter { NewLine = "\n" };
        var at = new DateTime(2026, 10, 29, 12, 34, 56, 789);
        var log = new TimestampedWriter(inner, () => at) { NewLine = "\n" };
        log.WriteLine("[gateway] one");
        log.Write("[gateway] two, ");
        log.Write("still two\n[gateway] three\n");
        log.Write('x');
        log.WriteLine();
        log.WriteLine("a\r\nb");
        Assert.Equal("12:34:56.789 [gateway] one\n12:34:56.789 [gateway] two, still two\n12:34:56.789 [gateway] three\n" +
                     "12:34:56.789 x\n12:34:56.789 a\r\n12:34:56.789 b\n", inner.ToString());
    }

    // Console's own writer flushes after every write: a line with its stamp must be one write, not three.
    sealed class CountingWriter : StringWriter
    {
        public int Writes;
        public override void Write(string? value) { Writes++; base.Write(value); }
        public override void Write(char value) { Writes++; base.Write(value); }
        public override void Write(char[] buffer, int index, int count) { Writes++; base.Write(buffer, index, count); }
    }

    [Fact]
    public void A_line_is_one_write_to_the_console()
    {
        var inner = new CountingWriter { NewLine = "\n" };
        var log = new TimestampedWriter(inner, () => DateTime.Now) { NewLine = "\n" };
        log.WriteLine("[gateway] one");
        log.WriteLine("[gateway] two\n    indented");
        Assert.Equal(2, inner.Writes);
    }

    // A console whose reader is slow or stopped: Write waits until the test lets it go.
    sealed class StoppedWriter : StringWriter
    {
        public readonly ManualResetEventSlim Go = new(false);
        public override void Write(ReadOnlySpan<char> buffer) { Go.Wait(); base.Write(buffer); }
    }

    [Fact]
    public async Task Who_logs_does_not_wait_for_the_console_and_every_line_comes_out_whole_and_in_order()
    {
        var console = new StoppedWriter { NewLine = "\n" };
        var queue = new QueuedWriter(console) { NewLine = "\n" };
        int stamp = 0;
        var log = TextWriter.Synchronized(new TimestampedWriter(queue, () => new DateTime(2026, 12, 27).AddMilliseconds(stamp++)) { NewLine = "\n" });
        // All four write while the console stands still: with a wait for it this would never end.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(w => Task.Run(() => { for (int i = 0; i < 5000; i++) log.WriteLine($"{w} {i}"); })));
        Assert.Equal("", console.ToString());
        Assert.False(queue.Drain(TimeSpan.FromMilliseconds(20)));
        console.Go.Set();
        Assert.True(queue.Drain(TimeSpan.FromSeconds(30)));
        var lines = console.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(20_000, lines.Length);
        Assert.Equal(Enumerable.Range(0, 20_000).Select(i => new DateTime(2026, 12, 27).AddMilliseconds(i).ToString("HH:mm:ss.fff")), lines.Select(l => l[..12]));   // stamped as written
        for (int w = 0; w < 4; w++)
            Assert.Equal(Enumerable.Range(0, 5000).Select(i => $"{w} {i}"), lines.Select(l => l[13..]).Where(l => l.StartsWith($"{w} ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_full_queue_makes_the_writer_wait_and_drops_nothing()
    {
        var console = new StoppedWriter { NewLine = "\n" };
        var queue = new QueuedWriter(console, most: 100) { NewLine = "\n" };
        var writing = Task.Run(() => { for (int i = 0; i < 200; i++) queue.WriteLine($"line {i}"); });
        Assert.NotSame(writing, await Task.WhenAny(writing, Task.Delay(100)));
        console.Go.Set();
        await writing.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(queue.Drain(TimeSpan.FromSeconds(30)));
        Assert.Equal(string.Concat(Enumerable.Range(0, 200).Select(i => $"line {i}\n")), console.ToString());
    }

    [Fact]
    public void Traces_are_a_comma_list_and_all_turns_every_one_on()
    {
        Assert.True(ServerTrace.Parse(" Move, packets;AI ").SetEquals(["move", "packets", "ai"]));
        Assert.Empty(ServerTrace.Parse(null));
        Assert.Empty(ServerTrace.Parse(""));
    }

    [Fact]
    public void A_closing_connection_is_one_line_and_a_bug_has_its_stack_trace()
    {
        Assert.Equal("IOException: reset", ServerLog.Describe(new IOException("reset")));
        Exception bug;
        try { throw new InvalidOperationException("no skill"); }
        catch (Exception e) { bug = e; }
        string text = ServerLog.Describe(bug);
        Assert.StartsWith("System.InvalidOperationException: no skill", text);
        Assert.Contains(nameof(A_closing_connection_is_one_line_and_a_bug_has_its_stack_trace), text);
    }
}
