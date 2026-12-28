using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The items left on the ground of each live PoE2 area instance, for the next entry: a town portal's way back, a login or an
/// exit back finds them where they lay, as long as Auth keeps the instance (<see cref="AreaInstanceState.Lifetime"/>). That
/// the official servers keep them as long as the instance is general knowledge of the game, not read from the client.
/// An item is always in one place, here or in one session, and not here while the account still has it. Thread-safe.
/// </summary>
public sealed class Poe2InstanceItems(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, Entry> _instances = new(StringComparer.Ordinal);

    private sealed class Entry
    {
        public readonly List<WorldItemObjectPoe2> Left = [];
        public readonly List<Visit> Visits = [];
        public TimeSpan Lifetime;
        public DateTimeOffset EmptySince;
    }

    /// <summary>One entry into an instance; <paramref name="Take"/> takes what lies there out of its session
    /// (<see cref="InstanceSessionPoe2.TakeGroundItems"/>), <paramref name="Saved"/> waits for the saves it has queued and
    /// says whether all of them were made.</summary>
    public sealed record Visit(string Key, Func<IReadOnlyList<WorldItemObjectPoe2>> Take, Func<Task<bool>> Saved);

    /// <summary>The instances kept: with someone in them, or with items within their lifetime.</summary>
    public int Count { get { lock (_instances) { Prune(); return _instances.Count; } } }

    /// <summary>Enters the instance, which Auth keeps for <paramref name="lifetime"/> once empty: the items that lie there. A
    /// session of before that has not ended yet (a quick login again) gives up its own now; they are left out if its inventory
    /// was not saved, as in <see cref="Leave"/>.</summary>
    public async Task<IReadOnlyList<WorldItemObjectPoe2>> Enter(Visit visit, TimeSpan lifetime)
    {
        List<WorldItemObjectPoe2> items;
        List<(IReadOnlyList<WorldItemObjectPoe2> Items, Func<Task<bool>> Saved)> open;
        lock (_instances)
        {
            Prune(entered: visit.Key);
            if (!_instances.TryGetValue(visit.Key, out var entry)) _instances[visit.Key] = entry = new Entry();
            items = [.. entry.Left];
            open = [.. entry.Visits.Select(v => (v.Take(), v.Saved))];
            entry.Left.Clear();
            entry.Visits.Add(visit);
            entry.Lifetime = lifetime;
        }
        // Asked once they are taken: the save of every drop among them is queued by then.
        foreach (var (theirs, saved) in open)
            if (theirs.Count > 0 && await saved()) items.AddRange(theirs);
        return items;
    }

    /// <summary>Leaves the instance: what still lies there waits for the next entry. Not with <paramref name="keep"/> false, when
    /// the visit's inventory was not saved: the account still has what was dropped, so it must not lie there too.</summary>
    public void Leave(Visit visit, bool keep = true)
    {
        lock (_instances)
        {
            if (!_instances.TryGetValue(visit.Key, out var entry) || !entry.Visits.Remove(visit)) return;
            if (keep) entry.Left.AddRange(visit.Take());
            if (entry.Visits.Count > 0) return;
            entry.EmptySince = _clock.GetUtcNow();
            if (entry.Left.Count == 0) _instances.Remove(visit.Key);
        }
    }

    private void Prune(string? entered = null)
    {
        var now = _clock.GetUtcNow();
        foreach (var key in _instances.Where(e => e.Key != entered && e.Value.Visits.Count == 0 && now - e.Value.EmptySince >= e.Value.Lifetime).Select(e => e.Key).ToList())
            _instances.Remove(key);
    }
}
