using GameServer.Core.Accounts;
using Microsoft.Data.Sqlite;

namespace GameServer.Storage;

// Local desktop administration only. No listener, password arguments or account JSON in replies.
public sealed class LocalAccounts(SaveDatabase db)
{
    internal const string Selected = "poe2.local-account";
    public sealed record Request(string Op, string Name = "", string Password = "", uint Points = 0);
    public sealed record Row(string Name, uint Points, int Characters);
    public sealed record Reply(string? Error, string Active, List<Row> Accounts);

    public Reply Execute(Request request)
    {
        var store = new SqliteAccountStore(db);
        if (request.Op != "list")
        {
            if (request.Op is not ("register" or "select" or "credit")) throw new ArgumentException("Unknown operation");
            if (request.Op == "credit" && request.Points == 0) return new("InvalidAmount", "", []);
            if (request.Op == "select" && Environment.GetEnvironmentVariable("Game_POE2_ACCOUNT") != null)
                return new("Pinned", "", []);
            var directory = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(
                System.IO.Path.GetFullPath(db.Path))!, "account-backups"));
            var path = System.IO.Path.Combine(directory.FullName, $"saves-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
            db.Read(() =>
            {
                using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
                copy.Open();
                using var source = db.Command("SELECT 1");
                source.Connection!.BackupDatabase(copy);
                return true;
            });
            string? error = db.Atomically<string?>(() =>
            {
                if (request.Op == "register")
                {
                    var result = new AccountService(store).Register(request.Name, request.Password);
                    return result.Ok ? null : result.Error.ToString();
                }
                if (store.FindAccount(request.Name) is not { } account) return "NotFound";
                if (request.Op == "select") db.SetMeta(Selected, account.Name);
                else
                {
                    if (request.Points > uint.MaxValue - account.Poe2ShopPoints) return "InvalidAmount";
                    store.UpdateAccount(account with { Poe2ShopPoints = account.Poe2ShopPoints + request.Points });
                }
                return null;
            });
            if (error != null) return new(error, "", []);
        }
        return db.Read(() =>
        {
            var rows = new List<Row>();
            using var cmd = db.Command("""
                SELECT name, coalesce(json_extract(account,'$.Poe2ShopPoints'),0),
                    (SELECT count(*) FROM account_characters WHERE account_id = accounts.id)
                FROM accounts ORDER BY name
                """);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) rows.Add(new(reader.GetString(0), checked((uint)reader.GetInt64(1)), reader.GetInt32(2)));
            return new Reply(null, Environment.GetEnvironmentVariable("Game_POE2_ACCOUNT") ?? store.LocalAccount, rows);
        });
    }
}
