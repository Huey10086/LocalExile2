using System.Globalization;

/// <summary>
/// Notices a client that hangs. In the world the client sends something all the time, its latency ticks (C→S 0x21) if nothing else: in the
/// lab's logs never more than 1.5 s apart. After <see cref="Limit"/> seconds without a byte on a living connection there is one line with what
/// it was sent last. It only reports: nothing waits for it and the connection stays.
/// </summary>
internal sealed class Poe2ClientSilence
{
    public const double Limit = 5;

    // What is sent this long after the client's last byte is no longer kept: it would push out what the client hangs on.
    private const double Kept = 1;
    private const int Most = 24;

    private readonly Lock _lock = new();
    private readonly Queue<(double At, string Line)> _sent = [];
    private double? _heard;
    private bool _told;

    /// <summary>Bytes came from the client. The line to log when it was reported silent before.</summary>
    public string? Heard(double now)
    {
        lock (_lock)
        {
            string? line = _told ? string.Create(CultureInfo.InvariantCulture, $"the client sends again after {now - _heard!.Value:0.0} s") : null;
            (_heard, _told) = (now, false);
            return line;
        }
    }

    /// <summary>A message went to the client, as the log describes it.</summary>
    public void Sent(double now, string line)
    {
        lock (_lock)
        {
            if (_heard is double heard && now - heard > Kept) return;
            _sent.Enqueue((now, line));
            if (_sent.Count > Most) _sent.Dequeue();
        }
    }

    /// <summary>The line to log when the client has been silent for the limit, once for each silence.</summary>
    /// <param name="expected">Whether the client has to send now: it is in the world and not on its way to another area.</param>
    public string? Check(double now, bool expected)
    {
        lock (_lock)
        {
            if (!expected || _told || _heard is not double heard || now - heard < Limit) return null;
            _told = true;
            return string.Create(CultureInfo.InvariantCulture, $"CLIENT HANGS? nothing from it for {now - heard:0.0} s, the connection lives. Sent last (seconds from its last byte): ")
                + string.Join(" | ", _sent.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.At - heard:+0.000;-0.000} {s.Line}")));
        }
    }
}
