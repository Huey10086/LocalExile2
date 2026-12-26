using GameServer.Core.Accounts;
using GameServer.Storage;
using System.Text.Json;

namespace GameServer.Core.Tests;

public class LocalAccountsTests
{
    [Fact]
    public void Local_registration_selection_and_credit_survive_reopen_and_preserve_login()
    {
        var folder = Directory.CreateTempSubdirectory();
        string path = Path.Combine(folder.FullName, "test.db");
        try
        {
            using (var db = new SaveDatabase(path))
            {
                var api = new LocalAccounts(db);
                Assert.Null(api.Execute(new("register", "LocalOne", "sample-password")).Error);
                Assert.Equal("NameTaken", api.Execute(new("register", "localone", "another")).Error);
                if (Environment.GetEnvironmentVariable("Game_POE2_ACCOUNT") == null)
                    Assert.Equal("LocalOne", api.Execute(new("select", "LocalOne")).Active);
                Assert.Null(api.Execute(new("credit", "LocalOne", Points: 75)).Error);
                Assert.Equal("InvalidAmount", api.Execute(new("credit", "LocalOne", Points: uint.MaxValue)).Error);
                Assert.Equal("InvalidAmount", api.Execute(new("credit", "LocalOne")).Error);
                Assert.Equal("NotFound", api.Execute(new("credit", "Missing", Points: 5)).Error);
            }
            using var reopened = new SaveDatabase(path);
            var reply = new LocalAccounts(reopened).Execute(new("list"));
            Assert.Equal(75u, Assert.Single(reply.Accounts).Points);
            Assert.DoesNotContain("Password", JsonSerializer.Serialize(reply));
            Assert.True(new AccountService(new SqliteAccountStore(reopened)).Login("LocalOne", "sample-password").Ok);
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(folder.FullName, "account-backups")));
        }
        finally { folder.Delete(true); }
    }
}
