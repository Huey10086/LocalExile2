using System.Globalization;

/// <summary>How even the frame loop's beats are, measured in the loop itself: <c>Game_POE2_BEAT_LOG=1</c>, off without it. Every ten
/// seconds one line with the share of beats sent 30 to 37 ms after the one before, and up to five lines for the worst of the others: how
/// late the loop came to the beat, how long its tick and its sending took, what the player's due work took since the beat before and how
/// long the runtime stood still for garbage collection. The lines of a log cannot tell this: what leaves between two beats (a hit at its
/// own time, an answer to the client) looks there like a beat of its own.</summary>
internal sealed class Poe2BeatLog
{
    public static Poe2BeatLog? New() => Environment.GetEnvironmentVariable("Game_POE2_BEAT_LOG") == "1" ? new(() => GC.GetTotalPauseDuration().TotalMilliseconds) : null;

    private readonly record struct Beat(double At, double Gap, double Late, double Tick, double Send, double Due, double Paused);
    private readonly Func<double> _pauses;
    private readonly List<Beat> _beats = [];
    private double? _from, _last;
    private double _due, _paused;

    internal Poe2BeatLog(Func<double> pauses) => (_pauses, _paused) = (pauses, pauses());

    /// <summary>The player's due work ran between two beats, for so many seconds with its sending.</summary>
    public void DueWork(double seconds) => _due += seconds * 1000;

    /// <summary>A beat has been sent; all times are the loop's clock in seconds. The lines to log, when ten seconds are full.</summary>
    public IReadOnlyList<string> Sent(double planned, double started, double ticked, double sent)
    {
        double pauses = _pauses(), paused = pauses - _paused;
        _paused = pauses;
        if (_last is double last) _beats.Add(new(sent, (sent - last) * 1000, (started - planned) * 1000, (ticked - started) * 1000, (sent - ticked) * 1000, _due, paused));
        (_last, _due) = (sent, 0);
        _from ??= sent;
        if (sent - _from < 10 || _beats.Count == 0) return [];
        var odd = _beats.Where(b => b.Gap is < 30 or > 37).ToList();
        double[] ticks = [.. _beats.Select(b => b.Tick).Order()];
        List<string> lines =
        [
            string.Create(CultureInfo.InvariantCulture, $"[gateway] beat: {_beats.Count} beats, {(_beats.Count - odd.Count) * 100.0 / _beats.Count:0.0} % sent 30 to 37 ms after the one before; tick {ticks[ticks.Length / 2]:0.0} ms in the middle, 95 % within {ticks[(ticks.Length - 1) * 95 / 100]:0.0}, worst {ticks[^1]:0.0}"),
            .. odd.OrderByDescending(b => Math.Abs(b.Gap - 33)).Take(5).OrderBy(b => b.At).Select(b => string.Create(CultureInfo.InvariantCulture,
                $"[gateway] beat: {sent - b.At:0.00} s ago one after {b.Gap:0.0} ms: started {b.Late:0.0} late, tick {b.Tick:0.0}, sending {b.Send:0.0}, due work before it {b.Due:0.0}, garbage collection {b.Paused:0.0}")),
        ];
        _beats.Clear();
        _from = sent;
        return lines;
    }
}
