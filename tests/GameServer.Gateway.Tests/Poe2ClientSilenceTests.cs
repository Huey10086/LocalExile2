namespace GameServer.Gateway.Tests;

public class Poe2ClientSilenceTests
{
    [Fact]
    public void A_silent_client_is_reported_once_with_what_it_was_sent_last()
    {
        var silence = new Poe2ClientSilence();
        for (int i = 0; i < 40; i++) silence.Sent(9 + i / 100.0, $"old {i}");
        Assert.Null(silence.Heard(10));
        silence.Sent(10.16, "0x1c8 action 0x1219");
        for (double t = 11.1; t < 15; t += 0.033) silence.Sent(t, "later");   // the server goes on
        Assert.Null(silence.Check(14.9, true));
        string line = silence.Check(15, true)!;
        Assert.Contains("5.0 s", line);
        Assert.EndsWith("-0.610 old 39 | +0.160 0x1c8 action 0x1219", line);
        Assert.DoesNotContain("later", line);
        Assert.DoesNotContain("old 5 ", line);
        Assert.Null(silence.Check(16, true));
        Assert.Contains("7.5 s", silence.Heard(17.5));
        Assert.Null(silence.Check(22, true));
        Assert.NotNull(silence.Check(22.5, true));
    }

    [Fact]
    public void A_client_that_loads_or_has_not_begun_is_not()
    {
        var silence = new Poe2ClientSilence();
        Assert.Null(silence.Check(60, true));
        silence.Heard(60);
        Assert.Null(silence.Check(70, false));
        Assert.NotNull(silence.Check(70, true));
    }
}
