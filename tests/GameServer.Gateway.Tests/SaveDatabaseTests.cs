using GameServer.Storage;

namespace GameServer.Gateway.Tests;

// The save database itself, each test on a database file of its own.
public class SaveDatabaseTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"savedb-{Guid.NewGuid():N}");
    string DbPath => Path.Combine(_folder, "saves.db");
    const SaveDatabase.Table Characters = SaveDatabase.Table.Characters;

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Committed_saves_are_there_after_reopening()
    {
        using (var db = new SaveDatabase(DbPath))
        {
            db.Put(Characters, "Anna", "{\"a\":1}");
            db.Put(SaveDatabase.Table.Stashes, "Anna", "{\"s\":2}");
            db.Put(Characters, "anna", "{\"a\":3}");   // names are case-insensitive, as the Gateway's caches
        }
        using var again = new SaveDatabase(DbPath);
        Assert.Equal("{\"a\":3}", again.Get(Characters, "ANNA"));
        Assert.Equal("{\"s\":2}", again.Get(SaveDatabase.Table.Stashes, "Anna"));
        Assert.Null(again.Get(Characters, "Bob"));
    }

    [Fact]
    public void A_throw_undoes_every_write_of_the_transaction_and_runs_the_undo_actions()
    {
        using var db = new SaveDatabase(DbPath);
        db.Put(Characters, "Anna", "before");
        var undone = new List<string>();

        Assert.Throws<IOException>(() => db.Atomically(() =>
        {
            db.Put(Characters, "Anna", "after");
            db.OnRollback(() => undone.Add("first"));
            db.Put(SaveDatabase.Table.Stashes, "Anna", "new");
            db.OnRollback(() => undone.Add("second"));
            throw new IOException("disk full");
        }));

        Assert.Equal("before", db.Get(Characters, "Anna"));
        Assert.Null(db.Get(SaveDatabase.Table.Stashes, "Anna"));
        Assert.Equal(["second", "first"], undone);
    }

    [Fact]
    public void A_transaction_inside_another_joins_it()
    {
        using var db = new SaveDatabase(DbPath);

        Assert.Throws<InvalidOperationException>(() => db.Atomically(() =>
        {
            db.Atomically(() => db.Put(Characters, "Anna", "inner"));   // returns, but is not saved on its own
            throw new InvalidOperationException("the outer one fails");
        }));
        Assert.Null(db.Get(Characters, "Anna"));

        db.Atomically(() => db.Atomically(() => db.Put(Characters, "Anna", "both")));
        Assert.Equal("both", db.Get(Characters, "Anna"));
        Assert.Throws<InvalidOperationException>(() => db.OnRollback(() => { }));   // only inside a transaction
    }

    [Fact]
    public void A_deleted_character_is_set_aside_and_a_new_one_of_that_name_starts_over()
    {
        using var db = new SaveDatabase(DbPath);
        db.Put(Characters, "Anna", "{\"old\":true}");

        Assert.True(db.SetAside("anna"));
        Assert.Null(db.Get(Characters, "Anna"));
        Assert.False(db.SetAside("Anna"));   // nothing left to set aside
    }

    [Fact]
    public void The_database_is_in_write_ahead_log_mode()
    {
        using (new SaveDatabase(DbPath)) { }
        // The first 100 bytes are SQLite's header: bytes 18 and 19 are 2 in WAL mode.
        byte[] header = File.ReadAllBytes(DbPath)[..20];
        Assert.Equal((2, 2), (header[18], header[19]));
    }

    [Fact]
    public void A_tab_number_belongs_to_its_account()
    {
        using (var db = new SaveDatabase(DbPath))
        {
            db.PutStashTab("Anna", 1, "a1");
            db.PutStashTab("Anna", 2, "[]");
            db.PutStashTab("Bob", 1, "b1");
            db.PutStashTab("Bob", 2, "b2");
            db.PutStashTab("Anna", 1, "a1 again");
        }
        using var again = new SaveDatabase(DbPath);
        Assert.Equal(["a1 again", "[]", null], new[] { 1, 2, 3 }.Select(t => again.GetStashTab("Anna", t)));
        Assert.Equal(["b1", "b2", null], new[] { 1, 2, 3 }.Select(t => again.GetStashTab("Bob", t)));
    }

    [Fact]
    public void A_throw_undoes_a_stash_and_its_tabs_together()
    {
        using (var db = new SaveDatabase(DbPath))
        {
            db.Put(SaveDatabase.Table.Stashes, "Anna", "{ \"head\" : 1 }");
            db.PutStashTab("Anna", 1, "[ 1,  2 ]");
            Assert.Throws<IOException>(() => db.Atomically(() =>
            {
                db.Put(SaveDatabase.Table.Stashes, "Anna", "{}");
                db.PutStashTab("Anna", 1, "[]");
                db.PutStashTab("Anna", 2, "[3]");
                throw new IOException("disk full");
            }));
        }
        using var again = new SaveDatabase(DbPath);
        Assert.Equal("{ \"head\" : 1 }", again.Get(SaveDatabase.Table.Stashes, "Anna"));
        Assert.Equal("[ 1,  2 ]", again.GetStashTab("Anna", 1));
        Assert.Null(again.GetStashTab("Anna", 2));
    }

    [Fact]
    public void The_outer_rollback_undoes_the_steps_round_and_in_a_nested_transaction_backwards()
    {
        using var db = new SaveDatabase(DbPath);
        var undone = new List<int>();
        var memory = new List<int>();
        void Step(int n)
        {
            memory.Add(n);
            db.Put(Characters, $"C{n}", "saved");
            db.OnRollback(() => { undone.Add(n); memory.Remove(n); });
        }
        void All(bool fail) => db.Atomically(() =>
        {
            Step(1);
            db.Atomically(() => Step(2));
            Step(3);
            if (fail) throw new IOException("disk full");
        });
        IEnumerable<string?> Saved() => [.. new[] { 1, 2, 3 }.Select(n => db.Get(Characters, $"C{n}"))];
        Assert.Throws<IOException>(() => All(true));
        Assert.Equal([3, 2, 1], undone);
        Assert.Empty(memory);
        Assert.Equal([null, null, null], Saved());
        All(false);
        Assert.Throws<IOException>(() => db.Atomically(() => throw new IOException("another")));
        Assert.Equal(3, undone.Count);                       // the actions of the one that went well are gone
        Assert.Equal([1, 2, 3], memory);
        Assert.Equal(["saved", "saved", "saved"], Saved());
    }

    [Fact]
    public void An_undo_that_throws_stops_neither_the_others_nor_the_error()
    {
        using var db = new SaveDatabase(DbPath);
        db.Put(Characters, "Anna", "before");
        var undone = new List<string>();
        var error = Assert.Throws<IOException>(() => db.Atomically(() =>
        {
            db.Put(Characters, "Anna", "after");
            db.OnRollback(() => undone.Add("first"));
            db.OnRollback(() => throw new InvalidOperationException("the undo fails"));
            db.OnRollback(() => undone.Add("third"));
            throw new IOException("disk full");
        }));
        Assert.Equal("disk full", error.Message);
        Assert.Equal(["third", "first"], undone);
        Assert.Equal("before", db.Get(Characters, "Anna"));
        db.Put(Characters, "Anna", "next");
        Assert.Equal("next", db.Get(Characters, "Anna"));
    }

    [Fact]
    public void Another_connection_sees_a_replacement_only_once_it_is_committed()
    {
        using var db = new SaveDatabase(DbPath);
        db.Put(Characters, "Anna", "one");
        using var reader = new SaveDatabase(DbPath);
        string? Seen() => reader.Get(Characters, "Anna");
        db.Atomically(() =>
        {
            db.Put(Characters, "Anna", "two");
            Assert.Equal(("two", "one"), (db.Get(Characters, "Anna"), Seen()));
        });
        Assert.Equal("two", Seen());
        Assert.Throws<IOException>(() => db.Atomically(() =>
        {
            db.Put(Characters, "Anna", "three");
            Assert.Equal("two", Seen());
            throw new IOException("disk full");
        }));
        Assert.Equal("two", Seen());
    }
}
