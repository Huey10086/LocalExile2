using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using Sale = GameServer.Core.Protocol.Instance.InstanceAsyncTradePoe2.Sale;

namespace GameServer.Core.World;

/// <summary>
/// What an account's Merchant's tabs earned: the Earnings (S→C 0x2e2) and the Sales History (S→C 0x2e1 with new = 0), the last
/// <see cref="InstanceAsyncTradePoe2.HistoryLength"/> sales, newest last. A session makes it from the account's record and
/// saves it with the items each sale and withdrawal changes (<see cref="Saved"/>), so it never outlives a save that failed.
/// A ledger the Gateway keeps over the area visits instead (<see cref="Poe2VendorStocks.MerchantLedger"/>, no record) takes a
/// sale only when the write that paid for it is confirmed (<see cref="OpenVisit"/>).
/// </summary>
public sealed class Poe2MerchantLedger
{
    // Of the account's record (Record) or told by the sale itself (Shown); a sale of this visit under an own ledger has both.
    private readonly List<(SavedSale? Record, Sale? Shown)> _sales = [];
    private readonly Dictionary<uint, uint> _earnings = [];
    private readonly object _lock = new();

    public Poe2MerchantLedger(SavedMerchant? saved = null)
    {
        _sales = [.. (saved?.Sales ?? []).Select(s => ((SavedSale?)s, (Sale?)null))];
        foreach (var e in saved?.Earnings ?? []) Earn(e.Currency, e.Amount);
    }

    /// <summary>The ledger as the account's record keeps it.</summary>
    public SavedMerchant Saved => new([.. Earnings.Select(e => new SavedEarning(e.Hash, e.Amount))], Records);

    /// <summary>The sales as the account's record keeps them, also those whose item the loaded data does not know.</summary>
    public IReadOnlyList<SavedSale> Records { get { lock (_lock) return [.. _sales.Select(s => s.Record).OfType<SavedSale>()]; } }

    public delegate void RecordBatch(IReadOnlyList<Sale> sales, IReadOnlyList<SavedItem> items, IReadOnlyList<SavedItem> stash);
    private sealed record Pending(IReadOnlyList<Sale> Sales, IReadOnlyList<SavedItem> Items, IReadOnlyList<SavedItem> Stash, Task<bool> Saved);
    private List<Pending> _pending = [];
    private ulong _generation;
    private CancellationToken _closed;

    /// <summary>The sales made while this ledger was open, with the item as it was sold; those of the record are <see cref="Records"/>.</summary>
    public IReadOnlyList<Sale> Sales
    {
        get { lock (_lock) { ConfirmWrites(); return [.. _sales.Select(s => s.Shown).OfType<Sale>()]; } }
    }

    // Gateway serializes inventory writes. Observe the task for the stash removal and payout without
    // blocking the simulation. On a lost reply the next authoritative load settles the outcome.
    public RecordBatch OpenVisit(IReadOnlyList<SavedItem>? loaded, IReadOnlyList<SavedItem>? stash,
        Func<Task<bool>> latestWrite, ulong generation = 0, CancellationToken closed = default)
    {
        var visit = new List<Pending>();
        lock (_lock)
        {
            // Auth increments Session when it resolves a character. Area creation can finish in the
            // opposite order. Compare only overlapping visits since restarting Auth resets its counter.
            // Cancellation starts teardown before the final write drains, so protect that write too.
            if (generation != 0 && generation < _generation &&
                (!_closed.IsCancellationRequested || _pending.Any(p => !p.Saved.IsCompleted)))
                return static (_, _, _) => { };
            _generation = generation;
            _closed = closed;
            ConfirmWrites();
            if (_pending.Count > 0)
            {
                // A later commit implies that all earlier writes in this queue succeeded. SavedItem has
                // nested lists, so compare the persisted shape, including quantities, grid positions and mods.
                string actual = JsonSerializer.Serialize(loaded), tabs = JsonSerializer.Serialize(stash);
                int through = _pending.FindLastIndex(p => JsonSerializer.Serialize(p.Items) == actual
                    && JsonSerializer.Serialize(p.Stash) == tabs);
                for (int i = 0; i <= through; i++)
                    foreach (var sale in _pending[i].Sales) Add(sale);
            }
            _pending = visit;
        }
        return (sales, items, tabs) =>
        {
            Task<bool> saved = latestWrite();
            lock (_lock)
            {
                if (visit != _pending) return; // a newer load already superseded this connection
                visit.Add(new(sales, items, tabs, saved));
                if (saved.IsCompleted) ConfirmWrites();
                // Release acknowledged snapshots even if the seller never reopens the panel.
                else _ = saved.ContinueWith(_ => { lock (_lock) ConfirmWrites(); }, TaskScheduler.Default);
            }
        };
    }

    private void ConfirmWrites()
    {
        while (_pending.Count > 0 && _pending[0].Saved.IsCompletedSuccessfully && _pending[0].Saved.Result)
        {
            foreach (var sale in _pending[0].Sales) Add(sale);
            _pending.RemoveAt(0);
        }
    }

    public void Add(Sale sale)
    {
        lock (_lock) Add(null, sale);
    }

    private void Add(SavedSale? record, Sale shown)
    {
        _sales.Add((record, shown));
        if (_sales.Count > InstanceAsyncTradePoe2.HistoryLength) _sales.RemoveRange(0, _sales.Count - InstanceAsyncTradePoe2.HistoryLength);
    }

    /// <summary>Adds a sale to the account's history under the next number, which goes out as the record's raw u64 (the client
    /// never reads it: wave 110).</summary>
    public Sale Add(uint currency, uint amount, SavedItem item, Item shown)
    {
        lock (_lock)
        {
            ulong number = _sales.LastOrDefault(s => s.Record is not null).Record is { } last ? last.Number + 1 : 1;
            var sale = new Sale(number, currency, amount, shown);
            Add(new SavedSale(number, currency, amount, item), sale);
            return sale;
        }
    }

    /// <summary>The Earnings tab's currency (S→C 0x2e2): HASH32 → amount, in the order first earned.</summary>
    public IReadOnlyList<(uint Hash, uint Amount)> Earnings
    {
        get { lock (_lock) return [.. _earnings.Where(e => e.Value > 0).Select(e => (e.Key, e.Value))]; }
    }

    /// <summary>Adds a sale's price to the Earnings.</summary>
    public void Earn(uint hash, uint amount)
    {
        lock (_lock) _earnings[hash] = (uint)Math.Min(uint.MaxValue, (ulong)_earnings.GetValueOrDefault(hash) + amount);
    }

    /// <summary>Takes up to <paramref name="amount"/> of a currency out of the Earnings; returns what was taken.</summary>
    public uint Take(uint hash, uint amount)
    {
        lock (_lock)
        {
            uint held = _earnings.GetValueOrDefault(hash);
            uint taken = Math.Min(held, amount);
            if (taken > 0) _earnings[hash] = held - taken;
            return taken;
        }
    }
}
