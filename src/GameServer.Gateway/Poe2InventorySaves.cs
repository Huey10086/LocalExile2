using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

// Each set_items and set_progress call has its own connection. Keep one outstanding call per session so an old
// cursor snapshot or gold balance cannot overwrite a newer one. A null stash means unchanged, [] means emptied.
internal sealed class Poe2InventorySaves(uint ticket, Func<ControlRequest, CancellationToken, Task<ControlResponse>> send,
    Action<string> failed) : ITrialSaveScopePoe2
{
    readonly object _gate = new();
    Task<bool> _tail = Task.FromResult(true);

    ControlRequest? _trial;

    // No other thread can append between the callbacks for a key hand-in, a class change or a reward.
    // The monitor is reentrant. A nested action shares the outer snapshot and never sends a partial one.
    public T SaveTrial<T>(Func<T> mutation)
    {
        lock (_gate)
        {
            var outer = _trial;
            var start = _trial ??= new ControlRequest { Op = "set_trial", Ticket = ticket };
            try
            {
                var result = mutation();
                if (outer is null)
                {
                    var complete = _trial;
                    _trial = null;
                    if (!ReferenceEquals(start, complete)) _tail = WriteAfter(_tail, complete);
                }
                return result;
            }
            catch
            {
                _trial = outer;
                throw;
            }
        }
    }

    void SaveSnapshot(ControlRequest request)
    {
        lock (_gate)
        {
            if (_trial is null)
            {
                _tail = WriteAfter(_tail, request);
                return;
            }
            _trial = request.Op switch
            {
                "set_items" when request.Stash is null && request.GuildStash is null => _trial with { Items = request.Items },
                "set_quest_flags" => _trial with { Flags = request.Flags },
                "set_passives" => _trial with { Values = request.Values },
                "set_progress" => _trial with { Progress = new SavedProgress(request.Experience, request.Gold) },
                _ => throw new InvalidOperationException("A trial save may only update this character.")
            };
        }
    }

    public void Save(IReadOnlyList<SavedItem> items, IReadOnlyList<SavedItem>? stash = null,
        IReadOnlyList<SavedItem>? guild = null)
    {
        var request = new ControlRequest
        {
            Op = "set_items", Ticket = ticket, Items = [.. items],
            Stash = stash is null ? null : [.. stash], GuildStash = guild is null ? null : [.. guild],
        };
        SaveSnapshot(request);
    }

    // Trial transitions must wait for the same snapshots as the inventory hand-in. Queue copies,
    // so a later flag mutation can never overtake the first selection or the key consumption.
    public void SaveTrialFlags(IReadOnlyCollection<string> flags) =>
        SaveSnapshot(new ControlRequest { Op = "set_quest_flags", Ticket = ticket, Flags = [.. flags] });

    public void SaveTrialPassives(IReadOnlyCollection<int> nodes) =>
        SaveSnapshot(new ControlRequest { Op = "set_passives", Ticket = ticket, Values = [.. nodes] });

    // Explicit bindings persist separately from the gems they borrow. Transfers wait for this write.
    public void SaveAscendantLinks(IReadOnlyList<SavedAscendantLink> links) =>
        Queue(new ControlRequest { Op = "set_ascendant_links", Ticket = ticket, AscendantLinks = [.. links] });

    // A vendor trade: the items and the gold paid or got for them in one write.
    public void SaveTrade(IReadOnlyList<SavedItem> items, SavedProgress progress) =>
        Queue(new ControlRequest { Op = "set_items", Ticket = ticket, Items = [.. items], Progress = progress });

    // Experience and gold without an item change wait in the same line: an older balance arriving after a trade would
    // undo its price, and a newer one after a lost trade would keep the price without the item.
    public void SaveProgress(uint experience, uint gold) =>
        SaveSnapshot(new ControlRequest { Op = "set_progress", Ticket = ticket, Experience = experience, Gold = gold });

    // Activation is synchronous. Wait outside the queue lock for this exact inventory write, never for a later
    // snapshot that could fail after Auth has already accepted the debit.
    public bool CommitWaystone(IReadOnlyList<SavedItem> items) =>
        Queue(new ControlRequest { Op = "set_items", Ticket = ticket, Items = [.. items] }).GetAwaiter().GetResult();

    Task<bool> Queue(ControlRequest request)
    {
        lock (_gate) return _tail = WriteAfter(_tail, request);
    }

    // Auth refuses a snapshot from a session that is no longer the last to have loaded the character or the stash.
    internal static Func<ControlRequest, CancellationToken, Task<ControlResponse>> InSession(ulong session,
        Func<ControlRequest, CancellationToken, Task<ControlResponse>> send) =>
        (request, token) => send(request with { Session = session }, token);

    public Task<bool> Drain()
    {
        lock (_gate) return _tail;
    }

    // The next area's session loads the saved inventory, so the player only moves once every queued write is saved.
    // False: a write failed and the transfer never started.
    public async Task<bool> TransferOnceSaved(Func<Task> transfer)
    {
        if (!await Drain()) return false;
        await transfer();
        return true;
    }

    // The active weapon set waits in the same line: of two quick swaps the later one is stored, and the next area loads it
    // with the equipment saved before it. A lost one is only reported: no item depends on it.
    public void SaveWeaponSet(byte set, Action<string> notSaved)
    {
        var request = new ControlRequest { Op = "set_weapon_set", Ticket = ticket, WeaponSet = set };
        lock (_gate) _tail = WriteAfter(_tail, request, notSaved);
    }

    // With notSaved, a failure goes there and the writes behind it go on.
    async Task<bool> WriteAfter(Task<bool> previous, ControlRequest request, Action<string>? notSaved = null)
    {
        // A later inventory-only snapshot may depend on an earlier transfer into or out of the stash.
        // Stop this session on the first uncertain write instead of committing partial state.
        if (!await previous.ConfigureAwait(false)) return false;
        string error;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var reply = await send(request, timeout.Token).ConfigureAwait(false);
            if (reply.Ok) return true;
            error = reply.Error ?? "no answer";
        }
        catch (Exception e) { error = e.GetType().Name; }
        if (notSaved is not null)
        {
            notSaved(error);
            return true;
        }
        failed(error);
        return false;
    }
}
