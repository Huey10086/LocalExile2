using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The last few tables of the client's offence stats, by the base stats they were made from. A hit works out hundreds of values from some
/// six hundred base stats, and the next monster of the same hit, or the next hit, mostly has the very same base stats: it takes the same
/// table, with all that is worked out in it. The base stats themselves are compared, each time and each one, so there is nothing that
/// could be out of date.
/// </summary>
internal sealed class SharedOffencePoe2
{
    const int Most = 8;
    readonly List<(Dictionary<string, int> Of, bool Is100, Poe2OffenceStats Table)> _kept = [];

    /// <summary>How many tables were made, and how often a kept one served (tests).</summary>
    internal int Made { get; private set; }
    internal int Served { get; private set; }

    /// <summary>The table of these base stats. Nobody may change them afterwards.</summary>
    internal Poe2OffenceStats Of(Dictionary<string, int> stats)
    {
        bool is100 = Poe2Build.Is100;
        for (int i = 0; i < _kept.Count; i++)
        {
            var kept = _kept[i];
            if (kept.Table.Cyclic || kept.Is100 != is100 || !Same(kept.Of, stats)) continue;
            Served++;
            if (KeptCheck.Now) kept.Table.CheckKept();
            if (i > 0) { _kept.RemoveAt(i); _kept.Insert(0, kept); }
            return kept.Table;
        }
        Made++;
        var made = new Poe2OffenceStats(n => stats.GetValueOrDefault(n), is100);
        if (_kept.Count == Most) _kept.RemoveAt(Most - 1);
        _kept.Insert(0, (stats, is100, made));
        return made;
    }

    static bool Same(Dictionary<string, int> kept, Dictionary<string, int> now)
    {
        if (kept.Count != now.Count) return false;
        foreach (var (id, value) in kept)
            if (!now.TryGetValue(id, out int other) || other != value) return false;
        return true;
    }
}
