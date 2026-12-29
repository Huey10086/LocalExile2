using GameServer.Core.Accounts;
using GameServer.Core.Saves;
using GameServer.Storage;

namespace GameServer.Core.Tests;

// Accounts and characters in the save database: the same file as the character saves, so deleting a character and
// setting its save aside are one transaction.
public class SqliteAccountStoreTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"accountdb-{Guid.NewGuid():N}");
    string DbPath => Path.Combine(_folder, "saves.db");

    public SqliteAccountStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    static Account NewAccount(string name) => new(Guid.NewGuid(), name, "hash", "salt", DateTimeOffset.UtcNow);
    static Character NewCharacter(Account a, string name, int minutesAgo = 0) => new(Guid.NewGuid(), a.Id, name, CharacterClass.Witch, 1,
        "Standard", "G1_1", DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), DateTimeOffset.UtcNow);

    [Fact]
    public void Accounts_and_characters_are_kept_and_found_by_name_or_id()
    {
        var a = NewAccount("Sepehr");
        var older = NewCharacter(a, "Seppy", minutesAgo: 10);
        var newer = NewCharacter(a, "SepehrWitch");
        using (var db = new SaveDatabase(DbPath))
        {
            var store = new SqliteAccountStore(db);
            store.AddAccount(a);
            store.AddCharacter(newer);
            store.AddCharacter(older);
        }

        using var again = new SaveDatabase(DbPath);
        var reloaded = new SqliteAccountStore(again);
        Assert.Equal(a, reloaded.FindAccount("sepehr"));
        Assert.Equal(a, reloaded.GetAccount(a.Id));
        Assert.Equal(["Seppy", "SepehrWitch"], reloaded.CharactersOf(a.Id).Select(c => c.Name));   // oldest first
        Assert.Equal(newer, reloaded.FindCharacter("SEPEHRWITCH"));
        Assert.Null(reloaded.FindAccount("nobody"));
    }

    [Fact]
    public void A_character_saved_before_the_skill_switches_loads_without_them()
    {
        const string old = """{"Id":"6f1c2f0e-0000-0000-0000-000000000001","AccountId":"6f1c2f0e-0000-0000-0000-000000000002","Name":"Seppy","Class":3,"Level":12,"League":"Standard","AreaId":"G1_1","CreatedUtc":"2026-12-01T00:00:00+00:00","LastPlayedUtc":"2026-12-01T00:00:00+00:00","SkillSlots":[5]}""";

        var c = System.Text.Json.JsonSerializer.Deserialize<Character>(old)!;

        Assert.Equal(("Seppy", 12), (c.Name, c.Level));
        Assert.Equal([5], c.SkillSlots);
        Assert.Null(c.Poe2SkillSwitches);
        Assert.Null(c.Poe2CaravanStop);
        Assert.Equal([0x105], System.Text.Json.JsonSerializer.Deserialize<Character>(
            System.Text.Json.JsonSerializer.Serialize(c with { Poe2SkillSwitches = [0x105] }))!.Poe2SkillSwitches);
    }

    [Fact]
    public void An_account_saved_before_the_merchants_earnings_loads_without_them_and_keeps_them_from_then_on()
    {
        const string old = """{"Id":"6f1c2f0e-0000-0000-0000-000000000002","Name":"Sepehr","PasswordHash":"hash","PasswordSalt":"salt","CreatedUtc":"2026-12-01T00:00:00+00:00","Poe2Stash":[{"InventoryId":2048,"X":1,"Y":2,"TypeHash":3,"Stack":4}]}""";
        var a = System.Text.Json.JsonSerializer.Deserialize<Account>(old)!;
        Assert.Null(a.Poe2Merchant);
        using (var db = new SaveDatabase(DbPath))
        {
            var store = new SqliteAccountStore(db);
            store.AddAccount(a);
            store.AddCharacter(NewCharacter(a, "Seppy"));
            var sold = new SavedItem(0x804, 0, 0, 9, 1, Note: "~b/o 5 divine");
            Assert.True(new AccountService(store).SetItems("Seppy", [], merchant: new([new(7, 5)], [new(1, 7, 5, sold)])).Ok);
            Assert.True(new AccountService(store).SetItems("Seppy", [new(1, 0, 0, 8, 1)]).Ok);   // says nothing about them
        }

        using var again = new SaveDatabase(DbPath);
        var kept = new SqliteAccountStore(again).GetAccount(a.Id)!;
        Assert.Equal(new SavedItem(2048, 1, 2, 3, 4), Assert.Single(kept.Poe2Stash!));
        Assert.Equal([new SavedEarning(7, 5)], kept.Poe2Merchant!.Earnings);
        Assert.Equal("~b/o 5 divine", Assert.Single(kept.Poe2Merchant.Sales!).Item.Note);
    }

    [Fact]
    public void Updates_change_the_record_and_never_add_one()
    {
        using var db = new SaveDatabase(DbPath);
        var store = new SqliteAccountStore(db);
        var a = NewAccount("Sepehr");
        store.AddAccount(a);
        var c = NewCharacter(a, "Seppy");
        store.AddCharacter(c);

        store.UpdateCharacter(c with { Level = 37, LastTown = "G1_town" });
        store.UpdateAccount(a with { PasswordHash = "new" });
        store.UpdateCharacter(NewCharacter(a, "Ghost"));   // not there: nothing happens

        Assert.Equal((37, "G1_town"), (store.GetCharacter(c.Id)!.Level, store.GetCharacter(c.Id)!.LastTown));
        Assert.Equal("new", store.GetAccount(a.Id)!.PasswordHash);
        Assert.Null(store.FindCharacter("Ghost"));
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.AddCharacter(NewCharacter(a, "seppy")));   // names are unique
    }

    [Fact]
    public void The_last_area_is_kept_and_a_record_without_one_loads()
    {
        var a = NewAccount("Sepehr");
        var c = NewCharacter(a, "Seppy") with { Level = 12, LastTown = "G1_town" };
        using (var db = new SaveDatabase(DbPath))
        {
            var store = new SqliteAccountStore(db);
            store.AddAccount(a);
            store.AddCharacter(c);
            Assert.Null(store.FindCharacter("Seppy")!.Poe2LastArea);
            Assert.True(new AccountService(store).SetLastArea("Seppy", new(0x9875, 3117172586)).Ok);
            Assert.False(new AccountService(store).SetLastArea("Nobody", new(0x9875, 1)).Ok);
        }

        using var again = new SaveDatabase(DbPath);
        Assert.Equal(c with { Poe2LastArea = new(0x9875, 3117172586) }, new SqliteAccountStore(again).FindCharacter("Seppy"));

        // A record written before the field was there.
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(c))!.AsObject();
        Assert.True(json.Remove("Poe2LastArea"));
        Assert.Equal(c, System.Text.Json.JsonSerializer.Deserialize<Character>(json.ToJsonString()));
    }

    [Fact]
    public void Deleting_a_character_sets_its_save_aside_in_the_same_transaction()
    {
        using var db = new SaveDatabase(DbPath);
        var store = new SqliteAccountStore(db);
        var a = NewAccount("Sepehr");
        store.AddAccount(a);
        var c = NewCharacter(a, "Seppy");
        store.AddCharacter(c);
        db.Put(SaveDatabase.Table.Characters, "Seppy", "{\"Inventories\":{}}");

        store.DeleteCharacter(c.Id);

        Assert.Null(store.GetCharacter(c.Id));
        Assert.Null(db.Get(SaveDatabase.Table.Characters, "Seppy"));
        Assert.False(db.SetAside("Seppy"));   // already set aside

        // A failure inside the deletion keeps both.
        var d = NewCharacter(a, "Other");
        store.AddCharacter(d);
        db.Put(SaveDatabase.Table.Characters, "Other", "{\"Inventories\":{}}");
        Assert.Throws<IOException>(() => db.Atomically(() =>
        {
            store.DeleteCharacter(d.Id);
            throw new IOException("disk full");
        }));
        Assert.NotNull(store.GetCharacter(d.Id));
        Assert.NotNull(db.Get(SaveDatabase.Table.Characters, "Other"));
    }

    [Fact]
    public void The_json_account_store_is_imported_once_and_kept_renamed()
    {
        string json = Path.Combine(_folder, "accounts.json");
        var a = NewAccount("Sepehr");
        var old = new JsonAccountStore(json);
        old.AddAccount(a);
        old.AddCharacter(NewCharacter(a, "Seppy") with { Level = 12, LastTown = "G1_town" });
        using var db = new SaveDatabase(DbPath);

        Assert.Equal(2, SqliteAccountStore.ImportJson(db, json));

        var store = new SqliteAccountStore(db);
        Assert.Equal((12, "G1_town"), (store.FindCharacter("Seppy")!.Level, store.FindCharacter("Seppy")!.LastTown));
        Assert.True(File.Exists(json + ".imported") && !File.Exists(json));
        new JsonAccountStore(json).AddAccount(NewAccount("Later"));   // a file that turns up later is never read
        Assert.Equal(0, SqliteAccountStore.ImportJson(db, json));
        Assert.Null(store.FindAccount("Later"));
    }

    [Theory]
    [InlineData("{ not json")]
    public void An_unreadable_json_account_store_stops_the_import_and_stays_as_it_is(string content)
    {
        string json = Path.Combine(_folder, "accounts.json");
        File.WriteAllText(json, content);
        using var db = new SaveDatabase(DbPath);

        Assert.Throws<UnreadableSaveException>(() => SqliteAccountStore.ImportJson(db, json));

        Assert.Equal(content, File.ReadAllText(json));
        Assert.Null(db.GetMeta("accounts_imported"));   // tried again at the next start
    }

    [Fact]
    public void No_json_account_store_imports_nothing_and_is_not_looked_for_again()
    {
        using var db = new SaveDatabase(DbPath);
        Assert.Equal(0, SqliteAccountStore.ImportJson(db, Path.Combine(_folder, "accounts.json")));
        Assert.NotNull(db.GetMeta("accounts_imported"));
    }

    // A disposable accounts.json with these records.
    string Json(Account[] accounts, Character[] characters)
    {
        string json = Path.Combine(_folder, "accounts.json");
        File.Delete(json);
        var store = new JsonAccountStore(json);
        foreach (var a in accounts) store.AddAccount(a);
        foreach (var c in characters) store.AddCharacter(c);
        return json;
    }

    [Fact]
    public void An_import_keeps_the_newer_records_it_finds_and_adds_the_missing_ones_once()
    {
        Account known = NewAccount("Known"), added = NewAccount("Added");
        Character old = NewCharacter(known, "Seppy"), more = NewCharacter(added, "More");
        using var db = new SaveDatabase(DbPath);
        var store = new SqliteAccountStore(db);
        store.AddAccount(known with { PasswordHash = "newer" });
        store.AddCharacter(old with { Level = 40 });
        string json = Json([known, added], [old, more]);
        Assert.Equal(2, SqliteAccountStore.ImportJson(db, json));
        Json([known, added], [old, more]);
        Assert.Equal(0, SqliteAccountStore.ImportJson(db, json));
        Assert.Equal(("newer", 40), (store.GetAccount(known.Id)!.PasswordHash, store.GetCharacter(old.Id)!.Level));
        Assert.Equal((old.Id, more.Id), (Assert.Single(store.CharactersOf(known.Id)).Id, Assert.Single(store.CharactersOf(added.Id)).Id));
    }

    [Fact]
    public void An_import_whose_file_cannot_be_renamed_is_still_final()
    {
        var a = NewAccount("Sepehr");
        string json = Json([a], [NewCharacter(a, "Seppy")]);
        File.WriteAllText(json + ".imported", "an older archive");
        using (var db = new SaveDatabase(DbPath)) Assert.Equal(2, SqliteAccountStore.ImportJson(db, json));
        Assert.True(File.Exists(json));
        using var again = new SaveDatabase(DbPath);
        var store = new SqliteAccountStore(again);
        store.UpdateAccount(a with { PasswordHash = "newer" });
        store.DeleteCharacter(store.FindCharacter("Seppy")!.Id);
        Assert.Equal(0, SqliteAccountStore.ImportJson(again, json));
        Assert.Equal("newer", store.GetAccount(a.Id)!.PasswordHash);
        Assert.Null(store.FindCharacter("Seppy"));
        Assert.Equal("an older archive", File.ReadAllText(json + ".imported"));
    }

    [Fact]
    public void A_name_taken_late_in_an_import_leaves_nothing_of_it_and_the_mended_file_is_imported_once()
    {
        Account first = NewAccount("First"), owner = NewAccount("Owner");
        Character fine = NewCharacter(first, "Fine"), taken = NewCharacter(first, "Taken");
        using var db = new SaveDatabase(DbPath);
        var store = new SqliteAccountStore(db);
        store.AddAccount(owner);
        store.AddCharacter(NewCharacter(owner, "taken"));
        string json = Json([first], [fine, taken]);
        Assert.ThrowsAny<Exception>(() => SqliteAccountStore.ImportJson(db, json));
        Assert.Null(store.GetAccount(first.Id));
        Assert.Null(store.GetCharacter(fine.Id));
        Assert.Null(db.GetMeta("accounts_imported"));
        Assert.True(File.Exists(json));
        Json([first], [fine, taken with { Name = "Mended" }]);
        Assert.Equal(3, SqliteAccountStore.ImportJson(db, json));
        Assert.Equal(["Fine", "Mended"], store.CharactersOf(first.Id).Select(c => c.Name).Order());
        Assert.Equal(0, SqliteAccountStore.ImportJson(db, json));
    }

    [Fact]
    public void A_deletion_that_is_undone_leaves_the_character_its_save_and_its_account_after_a_restart()
    {
        var a = NewAccount("Sepehr");
        Character kept = NewCharacter(a, "Kept", 2), gone = NewCharacter(a, "Gone", 1);
        using (var db = new SaveDatabase(DbPath))
        {
            var store = new SqliteAccountStore(db);
            store.AddAccount(a);
            foreach (var c in new[] { kept, gone })
            {
                store.AddCharacter(c);
                db.Put(SaveDatabase.Table.Characters, c.Name, c.Name);
            }
            Assert.Throws<IOException>(() => db.Atomically(() =>
            {
                store.DeleteCharacter(kept.Id);
                throw new IOException("disk full");
            }));
            store.DeleteCharacter(gone.Id);
        }
        using var again = new SaveDatabase(DbPath);
        var reopened = new SqliteAccountStore(again);
        Assert.Equal(kept.Id, Assert.Single(reopened.CharactersOf(a.Id)).Id);
        Assert.Equal("Kept", again.Get(SaveDatabase.Table.Characters, "Kept"));
        Assert.Null(again.Get(SaveDatabase.Table.Characters, "Gone"));
    }

    [Fact]
    public void A_late_update_of_a_deleted_character_does_not_reach_a_new_one_with_its_name()
    {
        var a = NewAccount("Sepehr");
        Character old = NewCharacter(a, "Seppy"), fresh = NewCharacter(a, "Seppy") with { Items = [new(1, 0, 0, 7, 1)] };
        using (var db = new SaveDatabase(DbPath))
        {
            var store = new SqliteAccountStore(db);
            store.AddAccount(a);
            store.AddCharacter(old);
            store.DeleteCharacter(old.Id);
            store.AddCharacter(fresh);
            store.UpdateCharacter(old with { Level = 90, Items = [new(1, 0, 0, 9, 1)] });
        }
        using var again = new SaveDatabase(DbPath);
        var reopened = new SqliteAccountStore(again);
        Assert.Null(reopened.GetCharacter(old.Id));
        foreach (var found in new[] { reopened.FindCharacter("Seppy")!, reopened.GetCharacter(fresh.Id)! })
            Assert.Equal((fresh.Id, 1, 7u), (found.Id, found.Level, Assert.Single(found.Items!).TypeHash));
    }
}
