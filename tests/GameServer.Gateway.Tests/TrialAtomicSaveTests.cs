using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;
using Microsoft.Data.Sqlite;

namespace GameServer.Gateway.Tests;

[Collection(SharedState.Name)]
public class TrialAtomicSaveTests : SharedState
{
    const string Key = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    const string Held = "SanctumIntroNewHaveQuestTexts", Consumed = "SanctumDeleteQuestKey";
    const string Running = "QuestSanctumInProgress", Cleared = "G2_2SaltGolemBossKilled";
    const string Have = "HaveAscendancy", Used = "AscendancyDevice1Used", Points = "AscendancyPoints1";
    const uint Hash = 0x6789;
    static readonly SavedItem Barya = new(InstanceInventoriesPoe2.InventoryId(0), 0, 0, Hash, 1);
    static readonly int Chosen = Poe2Passives.EncodeAscendancy(1);

    static InstanceSessionPoe2 Enter(Poe2InventorySaves queue, bool upstreamSave = false)
    {
        var quests = new Poe2Quests([Running, Cleared, "Sanctum-KillFloorBossCompleted", Held, Consumed, Have, Used, Points], [],
            questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Key] = new(Held, Consumed, "grant_quest_flag_trigger_npc_audio") });
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>(),
            new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "Witch1", "Infernalist", 1, 1)],
            new Dictionary<string, int> { [Points] = 2 });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58, Mana: 45, ClassRow: 1),
            area: new Poe2Areas.Area("Sanctum_1", 12, 22, [], Act: 2), quests: quests,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Key] = new(Key, 1, "Barya", Hash, 1, 1, 1, 1, ["Base", "Quest"]) },
            items: [Barya], onItems: items => queue.Save(items), questFlags: [Running, Held],
            trialMode: TrialModePoe2.Campaign, onQuestFlags: queue.SaveTrialFlags, onPassives: queue.SaveTrialPassives, onProgress: queue.SaveProgress)
            { TrialSaves = queue, OnWithItems = upstreamSave ? queue.WithNextItems : null };
        s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        return s;
    }

    static void Choose(InstanceSessionPoe2 session) => session.Handle(new LoginWriter()
        .U16(InstancePassivesPoe2.FirstAscendancyChoiceId).U8(0).U8(12).ToArray(), 1);

    // Drive the session's actual callbacks through the Gateway and Auth, with a fresh SQLite database.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clear_choice_and_claim_each_send_one_character_snapshot_and_reenter_with_all_fields(bool upstreamSave)
    {
        using var directory = new Poe2InventorySavesTestsOverlap();
        uint ticket = await directory.Login("Shared", 0);
        var loaded = directory.Ask(new() { Ticket = ticket, Op = "resolve" });
        Assert.True(loaded.Ok);
        var calls = new List<ControlRequest>();
        var writes = new Poe2InventorySaves(ticket, Poe2InventorySaves.InSession(loaded.Session, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(directory.Ask(request));
        }), Assert.Fail);
        writes.Save([Barya]);
        writes.SaveTrialFlags([Running, Held]);
        Assert.True(await writes.Drain());
        calls.Clear();
        var session = Enter(writes, upstreamSave);
        const AscendancyTrialPoe2 trial = AscendancyTrialPoe2.Sekhemas;
        Assert.NotEmpty(session.CompleteAscendancyTrial(trial));
        Assert.Equal(TrialAltarStatusPoe2.ChooseClass, session.UseTrialAltar(trial).Status);
        Choose(session);
        Assert.Equal(TrialAltarStatusPoe2.Awarded, session.UseTrialAltar(trial).Status);
        Assert.Equal(TrialAltarStatusPoe2.AlreadyClaimed, session.UseTrialAltar(trial).Status);
        ControlResponse? entered = null;
        Assert.True(await writes.TransferOnceSaved(() =>
        {
            entered = directory.Ask(new() { Ticket = ticket, Op = "resolve" });
            return Task.CompletedTask;
        }));
        Assert.Equal(3, calls.Count);
        Assert.All(calls, c => Assert.Equal(("set_trial", ticket, loaded.Session), (c.Op, c.Ticket, c.Session)));
        Assert.Empty(calls[0].Items!);
        Assert.Contains(Cleared, calls[0].Flags!);
        Assert.Contains(Consumed, calls[0].Flags!);
        Assert.DoesNotContain(Held, calls[0].Flags!);
        Assert.DoesNotContain(Running, calls[0].Flags!);
        Assert.Null(calls[0].Values);
        Assert.Equal([Chosen], calls[1].Values!);
        Assert.Contains(Have, calls[1].Flags!);
        Assert.DoesNotContain(Points, calls[1].Flags!);
        // The upstream bulk save attaches the complete (now empty) inventory to this combined change.
        if (upstreamSave) Assert.Empty(calls[1].Items!);
        else Assert.Null(calls[1].Items);
        Assert.Contains(Used, calls[2].Flags!);
        Assert.Contains(Points, calls[2].Flags!);
        Assert.Null(calls[2].Values);
        Assert.True(entered!.Ok);
        Assert.Equal([Chosen], entered.Passives!);
        Assert.Equal(calls[2].Flags!.Order(), entered.QuestFlags!.Order());
        Assert.Empty(entered.Items!);
        Assert.False(directory.Ask(calls[0]).Ok); // A delayed snapshot from the old load is stale.
        Assert.False(directory.Ask(calls[1] with { Op = "set_passives" }).Ok);
        Assert.False(directory.Ask(calls[2] with { Op = "set_quest_flags" }).Ok);
        Assert.False(directory.Ask(calls[0] with { Op = "set_progress", Experience = 1, Gold = 2 }).Ok);
        Assert.False(directory.Ask(calls[0] with { Session = 0 }).Ok);
        Assert.False(directory.Ask(calls[0] with { Session = entered.Session, Stash = [] }).Ok);
    }

    [Fact]
    public async Task Nested_callbacks_share_one_immutable_write_and_failed_ack_prevents_transfer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var delayed = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<ControlRequest>();
        var errors = new List<string>();
        var queue = new Poe2InventorySaves(1, (req, _) => { calls.Add(req); return delayed.Task; }, errors.Add);
        var nodes = new List<int> { Chosen };
        Assert.Equal(42, queue.SaveTrial(() =>
        {
            queue.SaveTrialPassives(nodes);
            nodes.Clear();
            queue.SaveTrial(() => { queue.SaveProgress(50, 7); return true; });
            Assert.Empty(calls);
            return 42;
        }));
        var saved = Assert.Single(calls);
        Assert.Equal("set_trial", saved.Op);
        Assert.Equal([Chosen], saved.Values!);
        Assert.Equal(new SavedProgress(50, 7), saved.Progress);
        queue.SaveTrial(() => { queue.SaveTrialFlags([Have]); return true; });
        var transfer = queue.TransferOnceSaved(() => throw new InvalidOperationException("moved"));
        Assert.False(transfer.IsCompleted);
        delayed.SetResult(new() { Ok = false, Error = "write failed" });
        Assert.False(await transfer.WaitAsync(timeout.Token));
        Assert.Single(calls);
        Assert.Equal("write failed", Assert.Single(errors));
    }

    [Fact]
    public async Task An_exception_before_completion_discards_the_whole_scope_without_swallowing_the_next_save()
    {
        var calls = new List<ControlRequest>();
        var queue = new Poe2InventorySaves(1, (req, _) =>
        {
            calls.Add(req);
            return Task.FromResult(new ControlResponse { Ok = true });
        }, Assert.Fail);
        Assert.Throws<IOException>(() => queue.SaveTrial<int>(() =>
        {
            queue.Save([]);
            queue.SaveTrialFlags([Cleared]);
            throw new IOException("aborted");
        }));
        Assert.Empty(calls);
        queue.Save([Barya]);
        Assert.True(await queue.Drain());
        Assert.Equal("set_items", Assert.Single(calls).Op);
        Assert.Null(calls[0].Flags);
    }

    [Fact]
    public void A_trial_update_preserves_unknown_character_fields_on_reload()
    {
        string folder = Directory.CreateTempSubdirectory("trial-fields-").FullName;
        try
        {
            string path = Path.Combine(folder, "accounts.json");
            var store = new JsonAccountStore(path);
            var accounts = Seed(store);
            var extra = System.Text.Json.JsonSerializer.SerializeToElement(new { Slot = 2 });
            store.UpdateCharacter(store.FindCharacter("Example")! with { Unknown = new() { ["Extra"] = extra } });
            Assert.True(accounts.SetTrial("Example", [], [Have, Cleared, Points, Used], [Chosen], new(31, 50)).Ok);
            var loaded = new JsonAccountStore(path).FindCharacter("Example")!;
            Assert.Equal(2, loaded.Unknown!["Extra"].GetProperty("Slot").GetInt32());
            Assert.Contains(Points, loaded.QuestFlags!);
            Assert.Empty(loaded.Items!);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Checkpoints_share_the_flag_write_and_obey_the_same_session_fence()
    {
        using var directory = new Poe2InventorySavesTestsOverlap();
        uint ticket = await directory.Login("Shared", 0);
        ControlResponse EnterAgain() => directory.Ask(new() { Ticket = ticket, Op = "resolve" });
        var first = EnterAgain();
        Assert.Null(first.SekhemasCheckpoint);
        var calls = new List<ControlRequest>();
        var queue = new Poe2InventorySaves(ticket, Poe2InventorySaves.InSession(first.Session, (request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(directory.Ask(request));
        }), Assert.Fail);
        queue.SaveTrial(() =>
        {
            queue.SaveTrialFlags([Running, Held]);
            queue.SaveSekhemasCheckpoint("first");
            queue.SaveSekhemasCheckpoint("second");
            return true;
        });
        Assert.True(await queue.Drain());
        var write = Assert.Single(calls);
        Assert.Equal("set_trial", write.Op);
        Assert.Equal("second", write.SekhemasCheckpoint);
        Assert.Contains(Held, write.Flags!);
        var next = EnterAgain();
        Assert.Equal("second", next.SekhemasCheckpoint);
        Assert.False(directory.Ask(write with { SekhemasCheckpoint = "" }).Ok);
        Assert.False(directory.Ask(write with { Session = next.Session, SekhemasCheckpoint = new string('x', 65537) }).Ok);
        Assert.True(directory.Ask(write with { Session = next.Session, Flags = null, SekhemasCheckpoint = "" }).Ok);
        var cleared = EnterAgain();
        Assert.Null(cleared.SekhemasCheckpoint);
        Assert.Contains(Running, cleared.QuestFlags!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trial_checkpoints_survive_reopening_and_legacy_partial_updates(bool sqlite)
    {
        string folder = Directory.CreateTempSubdirectory("trial-checkpoint-").FullName;
        try
        {
            string path = Path.Combine(folder, sqlite ? "trial.db" : "accounts.json");
            void Reopen(Action<IAccountStore> check)
            {
                if (!sqlite) { check(new JsonAccountStore(path)); return; }
                using var db = new SaveDatabase(path);
                check(new SqliteAccountStore(db));
            }
            Reopen(store =>
            {
                var accounts = Seed(store);
                Assert.Null(store.FindCharacter("Example")!.Poe2SekhemasCheckpoint);
                Assert.True(accounts.SetTrial("Example", null, null, null, null, "snapshot").Ok);
                Assert.True(accounts.SetTrial("Example", null, [Running, Held], null, null).Ok);
            });
            Reopen(store =>
            {
                BeforeClaim(store);
                Assert.Equal("snapshot", store.FindCharacter("Example")!.Poe2SekhemasCheckpoint);
                Assert.True(new AccountService(store).SetTrial("Example", null, null, null, null, "").Ok);
            });
            Reopen(store =>
            {
                BeforeClaim(store);
                Assert.Null(store.FindCharacter("Example")!.Poe2SekhemasCheckpoint);
            });
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    static AccountService Seed(IAccountStore store)
    {
        var accounts = new AccountService(store);
        var account = accounts.Register("Trials", "pw1234").Value!;
        Assert.True(accounts.CreateCharacter(account.Id, "Example", CharacterClass.Witch).Ok);
        Assert.True(accounts.SetTrial("Example", [Barya], [Running, Held], [400], new(30, 100)).Ok);
        return accounts;
    }

    static void BeforeClaim(IAccountStore store)
    {
        var c = store.FindCharacter("Example")!;
        Assert.Equal([Barya], c.Items!);
        Assert.Equal(new[] { Running, Held }.Order(), c.QuestFlags!);
        Assert.Equal([400], c.Passives!);
        Assert.Equal((30u, 100u), (c.Experience, c.Gold));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sqlite_failure_after_the_update_leaves_every_trial_field_unchanged_on_disk(bool throughSession)
    {
        string folder = Directory.CreateTempSubdirectory("trial-sql-").FullName;
        try
        {
            string path = Path.Combine(folder, "trial.db");
            using (var db = new SaveDatabase(path))
            {
                var store = new SqliteAccountStore(db);
                var accounts = Seed(store);
                using var injector = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
                injector.Open();
                using var command = injector.CreateCommand();
                command.CommandText = """
                    CREATE TRIGGER reject_trial AFTER UPDATE ON account_characters
                    BEGIN SELECT RAISE(ABORT, 'simulated trial save failure'); END;
                    """;
                command.ExecuteNonQuery();
                if (throughSession)
                {
                    var errors = new List<string>();
                    var calls = new List<ControlRequest>();
                    var queue = new Poe2InventorySaves(7, (request, _) =>
                    {
                        calls.Add(request);
                        var result = accounts.SetTrial("Example", request.Items, request.Flags, request.Values, request.Progress);
                        return Task.FromResult(new ControlResponse { Ok = result.Ok });
                    }, errors.Add);
                    var session = Enter(queue);
                    session.CompleteAscendancyTrial(AscendancyTrialPoe2.Sekhemas);
                    Assert.False(await queue.TransferOnceSaved(() => throw new InvalidOperationException("moved")));
                    Assert.Equal(nameof(SqliteException), Assert.Single(errors));
                    Assert.Equal("set_trial", Assert.Single(calls).Op);
                    Assert.Empty(calls[0].Items!);
                    Assert.Contains(Cleared, calls[0].Flags!);
                }
                else
                {
                    var ex = Assert.Throws<SqliteException>(() => accounts.SetTrial("Example", [],
                        [Have, Cleared, Points, Used], [Chosen], new(31, 50)));
                    Assert.Contains("simulated trial save failure", ex.Message);
                }
                BeforeClaim(store);
            }
            using var reopened = new SaveDatabase(path);
            BeforeClaim(new SqliteAccountStore(reopened));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void A_failed_json_replace_leaves_the_cached_character_and_previous_file_unchanged()
    {
        string folder = Directory.CreateTempSubdirectory("trial-json-").FullName;
        try
        {
            string path = Path.Combine(folder, "accounts.json");
            var store = new JsonAccountStore(path);
            var accounts = Seed(store);
            File.Move(path, path + ".original");
            Directory.CreateDirectory(path); // A directory cannot be replaced by the new save file.
            var error = Record.Exception(() => accounts.SetTrial("Example", [], [Have, Cleared, Points, Used], [Chosen], new(31, 50)));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
            BeforeClaim(store);
            Directory.Delete(path);
            File.Move(path + ".original", path);
            BeforeClaim(new JsonAccountStore(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
