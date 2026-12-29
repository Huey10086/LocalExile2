using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public class TrialSaveOrderTests
{
    static readonly SavedItem Kept = new(1, 0, 0, 123, 1), Key = new(1, 1, 0, 456, 1);
    static readonly int Class = Poe2Passives.EncodeAscendancy(1);
    static readonly string[] Operations =
        ["set_items", "set_items", "set_quest_flags", "set_passives", "set_quest_flags", "set_quest_flags"];

    // The previous inventory save is still in flight when the key is handed in. The class
    // and the earned flag are saved separately. A later altar use adds the points.
    static void QueueClaim(Poe2InventorySaves writes)
    {
        var inventory = new List<SavedItem> { Kept, Key };
        writes.Save(inventory);
        inventory.Remove(Key);
        writes.Save(inventory);
        inventory.Clear();
        var flags = new List<string> { "G2_2SaltGolemBossKilled", "SanctumDeleteQuestKey" };
        writes.SaveTrialFlags(flags);
        var passives = new List<int> { 456, Class };
        writes.SaveTrialPassives(passives);
        passives.Clear();
        flags.Add("HaveAscendancy");
        writes.SaveTrialFlags(flags);
        flags.AddRange(["AscendancyDevice1Used", "AscendancyPoints1"]);
        writes.SaveTrialFlags(flags);
        flags.Clear();
    }

    [Fact]
    public async Task Key_class_and_reward_snapshots_stay_in_order_until_the_last_acknowledgement()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sent = Operations.Select(_ => new TaskCompletionSource<ControlRequest>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var replies = Operations.Select(_ => new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        int next = 0, transfers = 0;
        var writes = new Poe2InventorySaves(7, Poe2InventorySaves.InSession(42, (request, token) =>
        {
            int i = Interlocked.Increment(ref next) - 1;
            sent[i].SetResult(request);
            return replies[i].Task.WaitAsync(token);
        }), Assert.Fail);

        QueueClaim(writes);
        var transfer = writes.TransferOnceSaved(() => { transfers++; return Task.CompletedTask; });
        var calls = new List<ControlRequest>();
        for (int i = 0; i < Operations.Length; i++)
        {
            var request = await sent[i].Task.WaitAsync(timeout.Token);
            calls.Add(request);
            Assert.Equal((Operations[i], 7u, 42ul), (request.Op, request.Ticket, request.Session));
            Assert.Equal(i + 1, Volatile.Read(ref next));
            Assert.False(transfer.IsCompleted);
            Assert.Equal(0, transfers);
            replies[i].SetResult(new() { Ok = true });
        }
        Assert.True(await transfer.WaitAsync(timeout.Token));
        Assert.Equal(1, transfers);
        Assert.Equal([Kept, Key], calls[0].Items!);
        Assert.Equal([Kept], calls[1].Items!);
        Assert.Null(calls[1].Stash);
        Assert.Equal(["G2_2SaltGolemBossKilled", "SanctumDeleteQuestKey"], calls[2].Flags!);
        Assert.Equal([456, Class], calls[3].Values!);
        Assert.Equal([.. calls[2].Flags!, "HaveAscendancy"], calls[4].Flags!);
        Assert.Equal([.. calls[4].Flags!, "AscendancyDevice1Used", "AscendancyPoints1"], calls[5].Flags!);
    }

    [Theory]
    [InlineData(0, "rejected")]
    [InlineData(1, nameof(IOException))]
    [InlineData(2, "rejected")]
    [InlineData(3, nameof(IOException))]
    [InlineData(4, nameof(TaskCanceledException))]
    [InlineData(5, "rejected")]
    public async Task Failed_trial_snapshot_blocks_all_dependent_writes_and_transfer(int failedAt, string error)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<string>();
        var errors = new List<string>();
        var writes = new Poe2InventorySaves(7, (request, _) =>
        {
            sent.Add(request.Op);
            return sent.Count == failedAt + 1 ? pending.Task : Task.FromResult(new ControlResponse { Ok = true });
        }, errors.Add);

        QueueClaim(writes);
        bool moved = false;
        var transfer = writes.TransferOnceSaved(() => { moved = true; return Task.CompletedTask; });
        Assert.False(transfer.IsCompleted);
        Assert.Empty(errors);
        if (error == nameof(IOException)) pending.SetException(new IOException("connection lost"));
        else if (error == nameof(TaskCanceledException)) pending.SetCanceled();
        else pending.SetResult(new() { Ok = false, Error = error });

        Assert.False(await transfer.WaitAsync(timeout.Token));
        Assert.False(moved);
        // A later frame must not revive the queue or overwrite a previous partially saved attempt.
        writes.SaveTrialPassives([]);
        writes.SaveTrialFlags([]);
        writes.Save([]);
        Assert.False(await writes.Drain().WaitAsync(timeout.Token));
        Assert.Equal(Operations.Take(failedAt + 1), sent);
        Assert.Equal(error, Assert.Single(errors));
    }
}
