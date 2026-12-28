using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Compares values that are kept from one use to the next with ones made anew: <c>Game_POE2_KEPT_CHECK=16</c> does it with every 16th that
/// is taken, 1 with each; off without it. The game goes on with the kept value. The log then has a line
/// "kept-check: N compared, M different" every ten seconds, and one "kept-check: DIFFERENT" for each new difference, with what asked for
/// it. It costs time, so the server's beat is not to be measured with it on. The Gateway hands in where that goes when it starts
/// (<see cref="Log"/>); without it nothing is compared and nothing counted.
/// </summary>
public static class KeptCheck
{
    /// <summary>What all sessions of this server found, set once by the Gateway; null: the comparison is off.</summary>
    internal static KeptLog? Log { get; private set; }

    /// <summary>For the Gateway's start: the comparison as <c>Game_POE2_KEPT_CHECK</c> says, its lines to <paramref name="write"/>.</summary>
    public static void Start(string? setting, Action<string> write) => Log = KeptLog.Of(setting, write, Environment.TickCount64);
    [ThreadStatic] static int _taken;

    /// <summary>For the tests: every so many on this thread, and what was different.</summary>
    [ThreadStatic] internal static (int Every, List<string> Different)? Here;
    [ThreadStatic] internal static int ComparedHere;

    /// <summary>Whether the kept value now taken is to be compared.</summary>
    internal static bool Now => (Here?.Every ?? Log?.Every) is > 0 and var every && ++_taken % every == 0;

    internal static void Same(string what, object? kept, object? fresh)
    {
        string a = Tell(kept, 0), b = Tell(fresh, 0);
        string? different = null;
        if (a != b)
        {
            int at = 0;
            while (at < a.Length && at < b.Length && a[at] == b[at]) at++;
            string Around(string s) => s[Math.Max(0, at - 60)..Math.Min(s.Length, at + 60)];
            different = $"{what}: kept ..{Around(a)}.. now ..{Around(b)}.. asked by "
                + string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Skip(1).Take(20).Select(f => f.GetMethod()?.Name).Where(m => m is not null && !m.StartsWith("Invoke", StringComparison.Ordinal)));
        }
        if (Here is { } here)
        {
            ComparedHere++;
            if (different is not null) here.Different.Add(different);
            return;
        }
        Log?.Add(different, Environment.TickCount64);
    }

    // A value with all it holds, dictionaries and sets in one order.
    static string Tell(object? of, int depth) => of switch
    {
        null => "-",
        string s => s,
        _ when of.GetType().IsPrimitive || of.GetType().IsEnum => Convert.ToString(of, CultureInfo.InvariantCulture)!,
        IDictionary d => "{" + string.Join(",", d.Keys.Cast<object>().Select(k => $"{Tell(k, depth + 1)}={Tell(d[k], depth + 1)}").Order(StringComparer.Ordinal)) + "}",
        IEnumerable e when of.GetType().Name.StartsWith("HashSet", StringComparison.Ordinal) => "(" + string.Join(",", e.Cast<object?>().Select(v => Tell(v, depth + 1)).Order(StringComparer.Ordinal)) + ")",
        IEnumerable e => "[" + string.Join(",", e.Cast<object?>().Select(v => Tell(v, depth + 1))) + "]",
        ITuple u => "<" + string.Join(",", Enumerable.Range(0, u.Length).Select(i => Tell(u[i], depth + 1))) + ">",
        _ when depth > 5 => of.ToString()!,
        _ => of.GetType().Name + "(" + string.Join(";", of.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).Select(p => $"{p.Name}:{Tell(p.GetValue(of), depth + 1)}")) + ")",
    };
}

/// <summary>The counts of a server's comparisons over all its sessions, and their lines in the log.</summary>
internal sealed class KeptLog(int every, Action<string> write, long now)
{
    private readonly HashSet<string> _seen = [];
    private long _compared, _different, _toldAt = now;

    /// <summary>Every so many kept values are compared.</summary>
    public int Every => every;

    /// <summary>As <c>Game_POE2_KEPT_CHECK</c> says; null without it.</summary>
    public static KeptLog? Of(string? setting, Action<string> write, long now) =>
        int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out int every) && every > 0 ? new(every, write, now) : null;

    /// <summary>One comparison: what was different, or null.</summary>
    public void Add(string? different, long now)
    {
        lock (_seen)
        {
            _compared++;
            if (different is not null)
            {
                _different++;
                if (_seen.Count < 200 && _seen.Add(different)) write("kept-check: DIFFERENT " + different);
            }
            if (now - _toldAt < 10_000) return;
            _toldAt = now;
            write($"kept-check: {_compared} compared, {_different} different");
        }
    }
}
