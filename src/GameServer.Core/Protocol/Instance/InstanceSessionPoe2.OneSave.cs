using GameServer.Core.Accounts;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What one action changed besides the items, saved with them in one write (null: unchanged).</summary>
public sealed record SavedWithItems(SavedProgress? Progress, IReadOnlyCollection<string>? QuestFlags, IReadOnlyCollection<int>? Passives);

/// <summary>One write for what belongs together: a quest reward's item, gold and taken flag, a used or handed over quest item and
/// its flags, a refund's gold, nodes and the supports it gives back. With a write each, one lost between two gave the reward
/// again, or took the quest item for nothing.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Gets what else an action changed, right before the item save it belongs to, as <see cref="OnGemsWithItems"/>.
    /// Without it each part goes to its own callback, a write of its own.</summary>
    public Action<SavedWithItems>? OnWithItems { get; init; }

    // What changed so far in a SaveTogether, null outside of one.
    private (bool Items, bool Progress, bool QuestFlags, bool Passives)? _saveTogether;

    // Until its end the changes are only noted; it then saves them all at once. Not in an iterator: its caller could stop early.
    private SaveScope SaveTogether()
    {
        if (OnWithItems is null || _saveTogether is not null) return default;
        _saveTogether = (false, false, false, false);
        return new(this);
    }

    private readonly struct SaveScope(InstanceSessionPoe2? session) : IDisposable
    {
        public void Dispose() => session?.SaveNoted();
    }

    private void SaveNoted()
    {
        if (_saveTogether is not var (items, progress, flags, passives)) return;
        _saveTogether = null;
        // A flag alone and the like has no item to wait for: its own save, which the others do not depend on.
        if ((progress ? 1 : 0) + (flags ? 1 : 0) + (passives ? 1 : 0) + (items ? 1 : 0) > 1)
        {
            OnWithItems!(new(progress ? new(_experience, _gold) : null, flags ? [.. _questFlags] : null, passives ? SavedPassives() : null));
            ItemsChanged();
        }
        else if (items) ItemsChanged();
        else if (progress) ProgressChanged();
        else if (flags) QuestFlagsChanged();
        else if (passives) SavePassives();
    }

    private void QuestFlagsChanged()
    {
        if (_saveTogether is { } noted) _saveTogether = noted with { QuestFlags = true };
        else _onQuestFlags?.Invoke([.. _questFlags]);
    }

    private void SavePassives()
    {
        if (_saveTogether is { } noted) _saveTogether = noted with { Passives = true };
        else _onPassives?.Invoke(SavedPassives());
    }
}
