using GameServer.Core.Accounts;
using GameServer.Core.Saves;
using GameServer.Storage;

namespace GameServer.Core.Tests;

// data/accounts.json holds every account and character: an unreadable file must stop Auth, never start it empty.
public class JsonAccountStoreTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"accounts-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + ".bak", _path + ".tmp" })
            if (File.Exists(f)) File.Delete(f);
    }

    static Account NewAccount(string name) => new(Guid.NewGuid(), name, "hash", "salt", DateTimeOffset.UtcNow);

    [Theory]
    [InlineData("{ not json")]
    public void An_unreadable_account_store_is_refused_and_left_as_it_is(string content)
    {
        File.WriteAllText(_path, content);

        Assert.Throws<UnreadableSaveException>(() => new JsonAccountStore(_path));
        Assert.Equal(content, File.ReadAllText(_path));
    }

    [Fact]
    public void A_change_while_the_account_store_is_briefly_held_is_saved()
    {
        new JsonAccountStore(_path).AddAccount(NewAccount("first"));
        var store = new JsonAccountStore(_path);

        // A reader that doesn't share delete, like an antivirus scan: replacing the file is refused while it reads.
        using (FileHold.For(_path, FileShare.ReadWrite, 300))
            store.AddAccount(NewAccount("second"));

        var reloaded = new JsonAccountStore(_path);
        Assert.NotNull(reloaded.FindAccount("first"));
        Assert.NotNull(reloaded.FindAccount("second"));
    }

    [Fact]
    public void A_missing_and_an_empty_account_store_start_and_a_blank_or_null_one_is_refused()
    {
        foreach (string? content in new[] { null, "{\"Accounts\":[],\"Characters\":[]}" })
        {
            File.Delete(_path);
            if (content is not null) File.WriteAllText(_path, content);
            new JsonAccountStore(_path).AddAccount(NewAccount("first"));
            Assert.NotNull(new JsonAccountStore(_path).FindAccount("first"));
        }
        foreach (string content in new[] { "", "null" })
        {
            File.WriteAllText(_path, content);
            Assert.Contains("left as it is", Assert.Throws<UnreadableSaveException>(() => new JsonAccountStore(_path)).Message);
            Assert.Equal(content, File.ReadAllText(_path));
        }
    }

    [Fact]
    public void A_change_that_could_not_be_written_does_not_come_back_with_the_next_save()
    {
        // Its folder is gone during the write: that fails on every system, a file held open only on Windows.
        string folder = _path + ".folder", path = Path.Combine(folder, "accounts.json");
        Directory.CreateDirectory(folder);
        try
        {
            var account = NewAccount("first");
            var store = new JsonAccountStore(path);
            store.AddAccount(account);
            Directory.Move(folder, folder + ".away");
            Assert.ThrowsAny<IOException>(() => store.UpdateAccount(account with { PasswordHash = "rejected" }));
            Directory.Move(folder + ".away", folder);
            Assert.Equal("hash", new JsonAccountStore(path).FindAccount("first")!.PasswordHash);
            store.AddAccount(NewAccount("second"));
            Assert.Equal("hash", new JsonAccountStore(path).FindAccount("first")!.PasswordHash);
            Assert.Equal("hash", store.FindAccount("first")!.PasswordHash);
        }
        finally
        {
            foreach (string left in new[] { folder, folder + ".away" }) if (Directory.Exists(left)) Directory.Delete(left, recursive: true);
        }
    }
}
