using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

public class Poe2InventorySavesTests
{
    [Fact]
    public async Task Disconnect_flushes_flasks_after_the_last_frame_and_waits_for_the_write()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new TaskCompletionSource<ControlRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventory = new Poe2InventorySaves(7, (request, _) => { sent.SetResult(request); return write.Task; }, e => throw new Exception(e));
        var exit = Program.FinishPoe2Writes(frame.Task, inventory, null,
            () => inventory.Save([new SavedItem(12, 0, 0, 123, 1, FlaskCharges: 0)]));
        Assert.False(sent.Task.IsCompleted);
        frame.SetResult();
        var request = await sent.Task.WaitAsync(timeout.Token);
        Assert.Equal(0, Assert.Single(request.Items!).FlaskCharges);
        Assert.False(exit.IsCompleted);
        write.SetResult(new() { Ok = true });
        Assert.Null(await exit.WaitAsync(timeout.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Exit_waits_for_the_last_frames_inventory_acknowledgement(bool saved)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new List<string>();
        var inventory = new Poe2InventorySaves(7, (_, _) => write.Task, errors.Add);
        var exit = Program.FinishPoe2Writes(frame.Task, inventory, null);
        Assert.False(exit.IsCompleted);
        // A currency use at the end of the last frame enqueues its final inventory snapshot.
        inventory.Save([new SavedItem(1, 0, 0, 123, 5)]);
        frame.SetResult();
        Assert.False(exit.IsCompleted);
        write.SetResult(new() { Ok = saved, Error = saved ? null : "rejected" });
        Assert.Equal(saved ? null : "inventory save failed", await exit.WaitAsync(timeout.Token));
        Assert.Equal(saved ? 0 : 1, errors.Count);
    }

    [Fact]
    public async Task A_waystone_waits_for_the_older_save_and_its_own_acknowledgement_only()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var replies = Enumerable.Range(0, 3)
            .Select(_ => new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var sent = new TaskCompletionSource<ControlRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(7, Poe2InventorySaves.InSession(42, (request, token) =>
        {
            calls.Add(request);
            if (calls.Count == 2) sent.SetResult(request);
            return replies[calls.Count - 1].Task.WaitAsync(token);
        }), Assert.Fail);
        var kept = new SavedItem(1, 0, 0, 123, 1);
        writes.Save([kept, new(1, 1, 0, 456, 1)], []);
        var older = writes.Drain();
        var remaining = new List<SavedItem> { kept };
        var debit = Task.Run(() => writes.CommitWaystone(remaining));
        while (ReferenceEquals(older, writes.Drain())) await Task.Delay(1, timeout.Token);
        remaining.Clear(); // the queued write owns a snapshot
        Assert.False(sent.Task.IsCompleted);
        replies[0].SetResult(new() { Ok = true });
        var request = await sent.Task.WaitAsync(timeout.Token);
        Assert.Equal(("set_items", 7u, 42ul), (request.Op, request.Ticket, request.Session));
        Assert.Equal(kept, Assert.Single(request.Items!));
        Assert.Null(request.Stash);
        Assert.Null(request.GuildStash);
        Assert.Null(request.Progress);

        writes.SaveProgress(100, 10);
        Assert.False(debit.IsCompleted);
        replies[1].SetResult(new() { Ok = true });
        Assert.True(await debit.WaitAsync(timeout.Token));
        Assert.False(writes.Drain().IsCompleted);
        replies[2].SetResult(new() { Ok = true });
        Assert.True(await writes.Drain());
        Assert.Equal(["set_items", "set_items", "set_progress"], calls.Select(c => c.Op));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_uncertain_save_closes_the_session_without_retrying_a_waystone(bool olderSave)
    {
        using var closed = new CancellationTokenSource();
        var reply = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (_, token) =>
        {
            calls++;
            started.SetResult();
            return reply.Task.WaitAsync(token);
        }, error => { errors.Add(error); closed.Cancel(); });
        // Closing the session may need the save queue while activation is waiting.
        using var registration = closed.Token.Register(() => writes.Drain());
        if (olderSave) writes.Save([], []);
        var debit = Task.Run(() => writes.CommitWaystone([]));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        reply.SetException(new IOException("lost acknowledgement"));
        Assert.False(await debit.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(closed.IsCancellationRequested);
        Assert.Equal(nameof(IOException), Assert.Single(errors));
        writes.Save([]);
        Assert.False(await writes.TransferOnceSaved(() => throw new InvalidOperationException("transferred")));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task An_older_cursor_save_must_finish_before_a_stash_deposit_or_transfer()
    {
        var first = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(23, (request, _) =>
        {
            calls.Add(request);
            return calls.Count == 1 ? first.Task : Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        var item = new SavedItem(1, 0, 0, 123, 4);
        writes.Save([item]);
        var stash = new List<SavedItem> { item with { InventoryId = 0x800 } };
        writes.Save([], stash);
        stash.Clear();
        writes.Save([], [], [item]);
        var drained = writes.Drain();
        Assert.False(drained.IsCompleted);
        Assert.Null(Assert.Single(calls).Stash);
        first.SetResult(new() { Ok = true });
        Assert.True(await drained);
        Assert.Equal(3, calls.Count);
        Assert.Equal(23u, calls[1].Ticket);
        Assert.Empty(calls[1].Items!);
        Assert.Equal(4, Assert.Single(calls[1].Stash!).Stack);
        Assert.Empty(calls[2].Stash!);
        Assert.Equal(item, Assert.Single(calls[2].GuildStash!));
    }

    [Fact]
    public async Task A_failed_stash_write_stops_dependent_inventory_writes()
    {
        int count = 0;
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(1, (_, _) =>
        {
            count++;
            return Task.FromResult(new ControlResponse { Ok = false, Error = "rejected" });
        }, errors.Add);
        writes.Save([], []);
        writes.Save([]);
        Assert.False(await writes.Drain());
        Assert.Equal(1, count);
        Assert.Equal("rejected", Assert.Single(errors));
    }

    // The first write takes an item out of the personal stash, the queued one puts it in the guild stash. Sending the
    // second after a lost first would leave the item in both.
    [Theory]
    [InlineData("cancelled", nameof(TaskCanceledException))]
    [InlineData("faulted", nameof(IOException))]
    [InlineData("rejected", "rejected")]
    public async Task A_failed_first_write_stops_the_queued_guild_deposit_and_the_area_transfer(string failure, string reported)
    {
        var first = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<ControlRequest>();
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (request, _) =>
        {
            calls.Add(request);
            return calls.Count == 1 ? first.Task : Task.FromResult(new ControlResponse { Ok = true });
        }, errors.Add);
        var item = new SavedItem(1, 0, 0, 123, 4);
        writes.Save([item], []);
        writes.Save([], guild: [item]);
        bool transferred = false;
        var transfer = writes.TransferOnceSaved(() => { transferred = true; return Task.CompletedTask; });
        Assert.False(transfer.IsCompleted);
        Assert.Empty(errors);

        if (failure == "cancelled") first.SetCanceled();
        else if (failure == "faulted") first.SetException(new IOException("connection lost"));
        else first.SetResult(new() { Ok = false, Error = "rejected" });

        Assert.False(await transfer);
        Assert.False(transferred);
        Assert.False(await writes.Drain());
        Assert.Null(Assert.Single(calls).GuildStash);
        Assert.Equal(reported, Assert.Single(errors));

        // The queue stays stopped: a change made while the session closes is not written either.
        writes.Save([item]);
        Assert.False(await writes.Drain());
        Assert.Single(calls);
        Assert.Single(errors);
    }

    // Auth stores what arrives last. The first swap's answer is held back while the player swaps again and moves an item.
    [Fact]
    public async Task The_last_weapon_set_is_stored_after_a_delayed_earlier_one_and_before_the_area_transfer()
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var steps = new List<string>();
        int stored = -1;
        var writes = new Poe2InventorySaves(7, async (request, _) =>
        {
            steps.Add(request.Op == "set_weapon_set" ? $"set {request.WeaponSet}" : request.Op);
            Assert.Equal(7u, request.Ticket);
            if (steps.Count == 1) await first.Task;
            if (request.Op == "set_weapon_set") stored = request.WeaponSet;
            return new() { Ok = true };
        }, Assert.Fail);
        writes.SaveWeaponSet(1, Assert.Fail);
        writes.Save([]);
        writes.SaveWeaponSet(0, Assert.Fail);
        var transfer = writes.TransferOnceSaved(() => { steps.Add($"transfer with set {stored}"); return Task.CompletedTask; });
        Assert.Equal(["set 1"], steps);
        Assert.False(transfer.IsCompleted);

        first.SetResult();

        Assert.True(await transfer);
        Assert.Equal(["set 1", "set_items", "set 0", "transfer with set 0"], steps);
    }

    [Theory]
    [InlineData(false, "rejected")]
    [InlineData(true, nameof(IOException))]
    public async Task A_lost_weapon_set_is_reported_and_the_later_writes_go_on(bool throws, string reported)
    {
        var calls = new List<ControlRequest>();
        var lost = new List<string>();
        var writes = new Poe2InventorySaves(7, (request, _) =>
        {
            calls.Add(request);
            if (calls.Count > 1) return Task.FromResult(new ControlResponse { Ok = true });
            return throws ? throw new IOException("connection lost") : Task.FromResult(new ControlResponse { Ok = false, Error = "rejected" });
        }, Assert.Fail);
        writes.SaveWeaponSet(1, lost.Add);
        writes.Save([]);
        writes.SaveWeaponSet(0, lost.Add);

        Assert.True(await writes.Drain());
        Assert.Equal(reported, Assert.Single(lost));
        Assert.Equal(["set_weapon_set", "set_items", "set_weapon_set"], calls.Select(c => c.Op));
        Assert.Equal(0, calls[^1].WeaponSet);
    }

    [Fact]
    public async Task A_weapon_set_is_not_written_after_a_lost_inventory_write()
    {
        var calls = new List<ControlRequest>();
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new ControlResponse { Ok = false, Error = "rejected" });
        }, errors.Add);
        writes.Save([]);
        writes.SaveWeaponSet(1, Assert.Fail);

        Assert.False(await writes.Drain());
        Assert.Equal("set_items", Assert.Single(calls).Op);
        Assert.Equal("rejected", Assert.Single(errors));
    }

    [Fact]
    public async Task A_send_that_throws_before_returning_a_task_is_one_reported_failure()
    {
        int count = 0;
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (_, _) =>
        {
            count++;
            throw new InvalidOperationException("no request sent");
        }, errors.Add);
        writes.Save([], []);
        writes.Save([], guild: []);
        Assert.False(await writes.TransferOnceSaved(() => throw new InvalidOperationException("transferred")));
        Assert.Equal(1, count);
        Assert.Equal(nameof(InvalidOperationException), Assert.Single(errors));
    }

    [Fact]
    public async Task Every_queued_snapshot_is_saved_in_order_before_the_area_transfer()
    {
        var replies = Enumerable.Range(0, 3)
            .Select(_ => new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var started = Enumerable.Range(0, 3)
            .Select(_ => new TaskCompletionSource<ControlRequest>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var steps = new List<string>();
        var writes = new Poe2InventorySaves(7, async (request, _) =>
        {
            int i = steps.Count(s => s.StartsWith("send"));
            steps.Add($"send {i}");
            started[i].SetResult(request);
            var reply = await replies[i].Task;
            steps.Add($"saved {i}");
            return reply;
        }, Assert.Fail);
        var item = new SavedItem(1, 0, 0, 123, 4);
        writes.Save([], [item]);
        writes.Save([item], []);
        writes.Save([], guild: [item]);
        var transfer = writes.TransferOnceSaved(() => { steps.Add("transfer"); return Task.CompletedTask; });

        var sent = new List<ControlRequest>();
        for (int i = 0; i < 3; i++)
        {
            sent.Add(await started[i].Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.False(transfer.IsCompleted);
            replies[i].SetResult(new() { Ok = true });
        }

        Assert.True(await transfer);
        Assert.Equal(["send 0", "saved 0", "send 1", "saved 1", "send 2", "saved 2", "transfer"], steps);
        Assert.Equal(item, Assert.Single(sent[0].Stash!));
        Assert.Equal(item, Assert.Single(sent[1].Items!));
        Assert.Empty(sent[1].Stash!);
        Assert.Empty(sent[2].Items!);
        Assert.Null(sent[2].Stash);
        Assert.Equal(item, Assert.Single(sent[2].GuildStash!));
    }

    [Fact]
    public async Task A_trade_waits_for_the_older_gold_balance_and_a_lost_trade_stops_the_newer_one()
    {
        var replies = Enumerable.Range(0, 2)
            .Select(_ => new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var sent = new TaskCompletionSource<ControlRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<ControlRequest>();
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (request, _) =>
        {
            calls.Add(request);
            if (calls.Count == 2) sent.SetResult(request);
            return replies[calls.Count - 1].Task;
        }, errors.Add);
        var item = new SavedItem(1, 0, 0, 123, 1);
        writes.SaveProgress(150, 100);                  // a kill
        writes.SaveTrade([item], new(150, 60));         // a purchase for 40 gold
        writes.SaveProgress(160, 60);                   // the next kill
        Assert.Equal(("set_progress", 7u, 150u, 100u), (calls.Single().Op, calls[0].Ticket, calls[0].Experience, calls[0].Gold));

        replies[0].SetResult(new() { Ok = true });
        var trade = await sent.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(("set_items", 7u, new SavedProgress(150, 60)), (trade.Op, trade.Ticket, trade.Progress));
        Assert.Equal(item, Assert.Single(trade.Items!));
        Assert.Null(trade.Stash);

        replies[1].SetResult(new() { Ok = false, Error = "rejected" });
        Assert.False(await writes.Drain());
        Assert.Equal(2, calls.Count);                   // 60 gold was never saved without the item
        Assert.Equal("rejected", Assert.Single(errors));
    }

    [Fact]
    public async Task The_area_transfer_waits_for_quest_flags_and_a_lost_save_of_them_does_not_stop_it()
    {
        var first = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var steps = new List<string>();
        var writes = new Poe2InventorySaves(9, (request, _) =>
        {
            Assert.Equal(9u, request.Ticket);
            steps.Add(request.Op);
            return steps.Count == 1 ? first.Task : Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        string? error = null;
        writes.Report(new() { Op = "set_quest_flags", Flags = ["A"] }, saved => error = saved.Error);
        writes.Report(new() { Op = "set_waypoints", Flags = ["B"] }, saved => Assert.True(saved.Ok));
        var transfer = writes.TransferOnceSaved(() => { steps.Add("transfer"); return Task.CompletedTask; });
        Assert.False(transfer.IsCompleted);
        Assert.Equal(["set_quest_flags"], steps);
        first.SetException(new IOException("lost"));
        Assert.True(await transfer);
        Assert.Equal(nameof(IOException), error);
        Assert.Equal(["set_quest_flags", "set_waypoints", "transfer"], steps);
    }

    [Fact]
    public async Task A_gem_change_goes_out_with_the_item_save_it_belongs_to_and_no_other()
    {
        var calls = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(1, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        writes.GemsWithNextItems([new(5, 2, 0)]);
        writes.SaveProgress(1, 2);
        writes.Save([], []);
        writes.Save([]);
        Assert.True(await writes.Drain());
        Assert.Equal(["set_progress", "set_items", "set_items"], calls.Select(c => c.Op));
        Assert.Null(calls[0].SkillGems);
        Assert.Equal([new SavedGem(5, 2, 0)], calls[1].SkillGems!);
        Assert.Null(calls[2].SkillGems);
    }

    // Everything one action changed is in the one request, whichever callback told it.
    [Fact]
    public async Task Gems_flags_passives_gold_the_merchant_and_the_atlas_go_out_in_one_item_save_and_a_refused_one_is_undone()
    {
        var calls = new List<ControlRequest>();
        int undone = 0;
        var writes = new Poe2InventorySaves(1, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new ControlResponse { Error = "refused" });
        }, _ => { });
        SavedMerchant sold = new([new(5, 2)]);
        SavedAtlasPoe2 atlas = new(7, [0]);
        writes.GemsWithNextItems([new(5, 2, 0)]);
        writes.AtlasWithNextItems(atlas);
        writes.WithNextItems(new(new(7, 8), ["Flag"], [9]));
        writes.MerchantWithNextItems(sold);
        writes.IfNextItemsLost(() => undone++);
        writes.Save([new(1, 0, 0, 5, 2)], []);
        Assert.False(await writes.Drain());

        var call = Assert.Single(calls);
        Assert.Equal(("set_items", new SavedProgress(7, 8), sold, atlas), (call.Op, call.Progress, call.Merchant, call.Atlas));
        Assert.Equal([new SavedGem(5, 2, 0)], call.SkillGems!);
        Assert.Equal(["Flag"], call.Flags!);
        Assert.Equal([9], call.Values!);
        Assert.Equal(1, undone);
    }

    [Fact]
    public async Task The_merchants_ledger_goes_out_with_the_item_save_of_its_sale_and_no_other()
    {
        var calls = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(1, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        SavedMerchant sold = new([new(5, 2)]), taken = new([]);
        writes.MerchantWithNextItems(sold);
        writes.SaveProgress(1, 2);
        writes.Save([], []);
        writes.Save([]);
        writes.MerchantWithNextItems(taken);
        writes.Save([new(1, 0, 0, 5, 2)]);
        Assert.True(await writes.Drain());
        Assert.Equal([null, sold, null, taken], calls.Select(c => c.Merchant));
    }

    [Fact]
    public void A_character_that_enters_again_ends_its_earlier_session_only()
    {
        var sessions = new Poe2LiveSessions();
        var ended = new List<int>();
        var first = sessions.Enter("Exile", 1, () => ended.Add(1));
        sessions.Enter("Other", 2, () => ended.Add(2));
        Assert.Empty(ended);
        var again = sessions.Enter("exile", 4, () => ended.Add(4));
        Assert.Equal([1], ended);
        sessions.Leave(first);   // the ended one goes; the later one is still the character's
        sessions.Enter("Exile", 3, () => ended.Add(3));   // loaded before 4, but arrives after it
        Assert.Equal([1, 3], ended);
        sessions.Leave(again);
        sessions.Enter("Exile", 5, () => ended.Add(5));
        Assert.Equal([1, 3], ended);
    }

    [Fact]
    public async Task A_save_that_fails_stops_only_its_own_characters_queue()
    {
        var errors = new List<string>();
        var sent = new List<string>();
        var broken = new Poe2InventorySaves(1, (_, _) => throw new InvalidOperationException("no request sent"), errors.Add);
        var other = new Poe2InventorySaves(2, (request, _) =>
        {
            sent.Add($"{request.Ticket} {request.Op}");
            return Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        broken.Save([], []);
        other.Save([new SavedItem(1, 0, 0, 123, 4)]);
        broken.SaveProgress(1, 2);
        other.SaveProgress(3, 4);
        bool transferred = false;
        Assert.False(await broken.TransferOnceSaved(() => throw new InvalidOperationException("transferred")));
        Assert.True(await other.TransferOnceSaved(() => { transferred = true; return Task.CompletedTask; }));
        Assert.Single(errors);
        Assert.True(transferred);
        Assert.Equal(["2 set_items", "2 set_progress"], sent);
    }

    [Fact]
    public async Task A_queued_save_keeps_the_lists_as_they_were()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(1, async (request, _) =>
        {
            sent.Add(request);
            await hold.Task;
            return new() { Ok = true };
        }, Assert.Fail);
        SavedItem a = new(1, 0, 0, 1, 1), b = new(0x800, 0, 0, 2, 1);
        List<SavedItem> items = [a], stash = [b];
        writes.SaveProgress(1, 1);
        writes.Save(items, stash);
        items.Clear();
        stash.Add(a);
        writes.Save(items, stash);
        hold.SetResult();
        Assert.True(await writes.Drain());
        Assert.Equal(3, sent.Count);
        Assert.Equal([a], sent[1].Items!);
        Assert.Equal([b], sent[1].Stash!);
        Assert.Empty(sent[2].Items!);
        Assert.Equal([b, a], sent[2].Stash!);
    }
}
