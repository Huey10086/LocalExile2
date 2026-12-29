using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

// Every save of a session (its items, gold, gems, passives, quest flags ...) goes through here. Each call to Auth has its own
// connection, so one is outstanding at a time: an old snapshot cannot overwrite a newer one, and an area change waits for
// all of them. A null stash means unchanged, [] means emptied.
internal sealed class Poe2InventorySaves(uint ticket, Func<ControlRequest, CancellationToken, Task<ControlResponse>> send,
    Action<string> failed) : ITrialSaveScopePoe2
{
    readonly object _gate = new();
    Task<bool> _tail = Task.FromResult(true);
    IReadOnlyList<SavedGem>? _gems;
    SavedWithItems? _withItems;
    Action? _undo;
    SavedMerchant? _merchant;
    SavedAtlasPoe2? _atlas;

    public void Save(IReadOnlyList<SavedItem> items, IReadOnlyList<SavedItem>? stash = null,
        IReadOnlyList<SavedItem>? guild = null)
    {
        var request = new ControlRequest
        {
            Op = "set_items", Ticket = ticket, Items = [.. items],
            Stash = stash is null ? null : [.. stash], GuildStash = guild is null ? null : [.. guild],
        };
        Queue(request);
    }

    // A vendor trade: the items and the gold paid or got for them in one write.
    public void SaveTrade(IReadOnlyList<SavedItem> items, SavedProgress progress) =>
        Queue(new ControlRequest { Op = "set_items", Ticket = ticket, Items = [.. items], Progress = progress });

    // Experience and gold without an item change wait in the same line: an older balance arriving after a trade would
    // undo its price, and a newer one after a lost trade would keep the price without the item.
    public void SaveProgress(uint experience, uint gold) =>
        Queue(new ControlRequest { Op = "set_progress", Ticket = ticket, Experience = experience, Gold = gold });

    // Activation is synchronous. Wait outside the queue lock for this exact inventory write, never for a later
    // snapshot that could fail after Auth has already accepted the debit.
    public bool CommitWaystone(IReadOnlyList<SavedItem> items) =>
        Queue(new ControlRequest { Op = "set_items", Ticket = ticket, Items = [.. items] }).GetAwaiter().GetResult();

    // The gems after a cut, an upgrade or a support moved: they go out with the item save that follows at once
    // (InstanceSessionPoe2.OnGemsWithItems), in one write, as the uncut gem or the support is in that one.
    public void GemsWithNextItems(IReadOnlyList<SavedGem> gems)
    {
        lock (_gate) _gems = [.. gems];
    }

    // What else an action changed (InstanceSessionPoe2.OnWithItems: a reward's gold and flags, a refund's nodes and gold) goes
    // out with the item save that follows at once, too: here a lost one stops the queue.
    public void WithNextItems(SavedWithItems changed)
    {
        lock (_gate) _withItems = changed;
    }

    // The Merchant's Earnings and sales after a sale or a withdrawal, likewise (InstanceSessionPoe2.OnMerchantWithItems): the
    // item save at once behind it has the stash without the sold item, or the inventory with the currency.
    public void MerchantWithNextItems(SavedMerchant merchant)
    {
        lock (_gate) _merchant = merchant;
    }

    // What to undo when the item save that follows at once fails, or is never sent because an earlier one did (a vendor's line
    // bought: InstanceSessionPoe2.OnNextItemsLost). An answer that was lost counts as a failure, whatever Auth did.
    public void IfNextItemsLost(Action undo)
    {
        lock (_gate) _undo = undo;
    }

    // The Atlas after a waystone was spent on a map or given back: it goes out with the item save that follows at once
    // (InstanceSessionPoe2.OnAtlasWithItems), so that a lost write or a restart keeps both the waystone and the map or neither.
    public void AtlasWithNextItems(SavedAtlasPoe2 atlas)
    {
        lock (_gate) _atlas = atlas;
    }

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

    public void SaveSekhemasCheckpoint(string checkpoint) =>
        Queue(new ControlRequest { Op = "set_trial", Ticket = ticket, SekhemasCheckpoint = checkpoint });

    public void SaveTrialFlags(IReadOnlyCollection<string> flags) =>
        Queue(new ControlRequest { Op = "set_quest_flags", Ticket = ticket, Flags = [.. flags] });

    public void SaveTrialPassives(IReadOnlyCollection<int> nodes) =>
        Queue(new ControlRequest { Op = "set_passives", Ticket = ticket, Values = [.. nodes] });

    Task<bool> Queue(ControlRequest request)
    {
        lock (_gate)
        {
            Action? undo = null;
            if (request.Op == "set_items") (undo, _undo) = (_undo, null);
            if (request.Op == "set_items" && _gems is { } gems) (request, _gems) = (request with { SkillGems = [.. gems] }, null);
            if (request.Op == "set_items" && _withItems is { } more)
                (request, _withItems) = (request with
                {
                    Progress = more.Progress ?? request.Progress, Flags = more.QuestFlags is { } flags ? [.. flags] : null,
                    Values = more.Passives is { } nodes ? [.. nodes] : null,
                }, null);
            if (request.Op == "set_items" && _merchant is { } merchant) (request, _merchant) = (request with { Merchant = merchant }, null);
            if (request.Op == "set_items" && _atlas is { } atlas) (request, _atlas) = (request with { Atlas = atlas }, null);
            if (_trial is not null)
            {
                if (undo is not null || request.SkillGems is not null || request.Atlas is not null ||
                    request.Stash is not null || request.GuildStash is not null || request.Merchant is not null)
                    throw new InvalidOperationException("A trial cannot mutate account, gem, map or vendor data.");
                _trial = request.Op switch
                {
                    "set_items" => _trial with { Items = request.Items, Flags = request.Flags ?? _trial.Flags,
                        Values = request.Values ?? _trial.Values, Progress = request.Progress ?? _trial.Progress },
                    "set_trial" => _trial with { SekhemasCheckpoint = request.SekhemasCheckpoint },
                    "set_quest_flags" => _trial with { Flags = request.Flags },
                    "set_passives" => _trial with { Values = request.Values },
                    "set_progress" => _trial with { Progress = new SavedProgress(request.Experience, request.Gold) },
                    _ => throw new InvalidOperationException("Unexpected trial operation.")
                };
                return _tail;
            }
            return _tail = WriteAfter(_tail, request, undo: undo);
        }
    }

    // A save no item depends on (quest flags or passives alone, the skill bar ...): the answer, or why there is none, goes to
    // `answered`, and the writes behind it go on.
    public void Report(ControlRequest request, Action<ControlResponse> answered)
    {
        lock (_gate) _tail = WriteAfter(_tail, request with { Ticket = ticket }, answered);
    }

    // Auth refuses a snapshot from a session that is no longer the last to have loaded the character or the stash, and one that
    // comes behind a later one of its own. The items and the Atlas have a queue each: one line for both, so that the numbers
    // reach Auth in their order.
    internal static Func<ControlRequest, CancellationToken, Task<ControlResponse>> InSession(ulong session,
        Func<ControlRequest, CancellationToken, Task<ControlResponse>> send)
    {
        ulong order = 0;
        var line = new SemaphoreSlim(1, 1);
        return async (request, token) =>
        {
            await line.WaitAsync(token);
            try { return await send(request with { Session = session, Order = ++order }, token); }
            finally { line.Release(); }
        };
    }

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
    public void SaveWeaponSet(byte set, Action<string> notSaved) =>
        Report(new ControlRequest { Op = "set_weapon_set", WeaponSet = set }, saved =>
        {
            if (!saved.Ok) notSaved(saved.Error ?? "no answer");
        });

    // With `answered`, the answer goes there and a failure does not stop the writes behind it.
    async Task<bool> WriteAfter(Task<bool> previous, ControlRequest request, Action<ControlResponse>? answered = null,
        Action? undo = null)
    {
        // A later inventory-only snapshot may depend on an earlier transfer into or out of the stash.
        // Stop this session on the first uncertain write instead of committing partial state.
        if (!await previous.ConfigureAwait(false))
        {
            undo?.Invoke();
            return false;
        }
        ControlResponse reply;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            reply = await send(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) { reply = new ControlResponse { Ok = false, Error = e.GetType().Name }; }
        answered?.Invoke(reply);
        if (reply.Ok || answered is not null) return true;
        undo?.Invoke();
        failed(reply.Error ?? "no answer");
        return false;
    }
}
