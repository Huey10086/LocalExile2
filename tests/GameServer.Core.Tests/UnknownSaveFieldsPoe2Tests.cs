using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.Saves;
using GameServer.Core.World;
using GameServer.Storage;
using Microsoft.Data.Sqlite;

namespace GameServer.Core.Tests;

/// <summary>What a newer build saved and this one does not know comes through a load and a save, and through the line between Gateway and
/// Auth (SavedPart). The records are made up here, with every field of every part filled.</summary>
public class UnknownSaveFieldsPoe2Tests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"unknown-fields-{Guid.NewGuid():N}");
    readonly SaveDatabase _db;
    readonly AccountService _accounts;
    static readonly Guid AccountId = Guid.Parse("11111111-2222-3333-4444-555555555555"), CharacterId = Guid.Parse("66666666-7777-8888-9999-000000000000");

    public UnknownSaveFieldsPoe2Tests()
    {
        _db = new SaveDatabase(Path.Combine(_folder, "saves.db"));
        _accounts = new AccountService(new SqliteAccountStore(_db));
    }

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // ---- made up records ----

    const string Future = "FromANewerBuild";

    // Every field of the type in the order it is written, each part with an unknown one more when asked. An item in an item (a jewel, a
    // support, a waystone) twice deep.
    static JsonNode? Filled(Type type, bool unknown, int items = 0)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "text";
        if (type == typeof(bool)) return true;
        if (type == typeof(Guid)) return AccountId.ToString();
        if (type == typeof(DateTimeOffset)) return "2026-12-27T08:00:00+00:00";
        if (type.IsEnum || type.IsPrimitive) return 3;
        if (type == typeof(SavedItem) && ++items > 2) return null;
        if (type.IsSubclassOf(typeof(SavedPart)))
        {
            var o = new JsonObject();
            foreach (var p in type.GetProperties().Where(p => p.Name != nameof(SavedPart.Unknown))) o[p.Name] = Filled(p.PropertyType, unknown, items);
            if (unknown) o[Future] = new JsonObject { ["Deep"] = new JsonArray(1, "two", null, new JsonObject { ["Three"] = 3.5 }) };
            return o;
        }
        var inner = type.GetGenericArguments();
        if (inner.Length == 1) return Filled(inner[0], unknown, items) is { } one ? new JsonArray(one, one.DeepClone()) : new JsonArray();
        Assert.True(inner.Length == 2, type.ToString());
        return Filled(inner[1], unknown, items) is { } value ? new JsonObject { ["7"] = value } : new JsonObject();
    }

    static JsonObject FilledCharacter(bool unknown)
    {
        var c = Filled(typeof(Character), unknown)!.AsObject();
        (c["Id"], c["AccountId"], c["Name"], c["HardcoreDeath"]) = (CharacterId.ToString(), AccountId.ToString(), "Kept", unknown ? c["HardcoreDeath"]!.DeepClone() : null);
        return c;
    }

    // As another build left it: the text goes into the row as it is.
    void Put(JsonObject account, JsonObject character)
    {
        var store = new SqliteAccountStore(_db);
        store.AddAccount(new(AccountId, "Keeper", "", "", default));
        store.AddCharacter(new(CharacterId, AccountId, "Kept", CharacterClass.Ranger, 1, "Standard", "G1_1", default, default));
        Sql("UPDATE accounts SET account = $v", account.ToJsonString());
        Sql("UPDATE account_characters SET character = $v", character.ToJsonString());
    }

    string? Sql(string sql, string? value = null)
    {
        using var db = new SqliteConnection($"Data Source={Path.Combine(_folder, "saves.db")};Pooling=False");
        db.Open();
        using var c = db.CreateCommand();
        c.CommandText = sql;
        if (value is not null) c.Parameters.AddWithValue("$v", value);
        return c.ExecuteScalar() as string;
    }

    static JsonObject FilledAccount(bool unknown)
    {
        var a = Filled(typeof(Account), unknown)!.AsObject();
        (a["Id"], a["Name"]) = (AccountId.ToString(), "Keeper");
        return a;
    }

    JsonObject SavedCharacter() => JsonNode.Parse(Sql("SELECT character FROM account_characters")!)!.AsObject();
    JsonObject SavedAccount() => JsonNode.Parse(Sql("SELECT account FROM accounts")!)!.AsObject();

    static int Futures(JsonNode? n) => n switch
    {
        JsonObject o => o.Sum(p => (p.Key == Future ? 1 : 0) + Futures(p.Value)),
        JsonArray a => a.Sum(Futures),
        _ => 0,
    };

    // ---- tests ----

    // A new part of the save is one that keeps what it does not know, or its fields are lost again.
    [Fact]
    public void Every_part_of_the_save_keeps_what_it_does_not_know()
    {
        var parts = SaveFields.Parts(typeof(Account), typeof(Character));
        Assert.True(parts.Count >= 20, $"{parts.Count} parts");
        var classes = parts.SelectMany(t => t.GetProperties()).Where(p => p.Name != nameof(SavedPart.Unknown)).SelectMany(p => Types(p.PropertyType))
            .Where(t => t.Namespace?.StartsWith("GameServer", StringComparison.Ordinal) == true && !t.IsEnum).ToHashSet();
        Assert.All(classes, t => Assert.True(t.IsSubclassOf(typeof(SavedPart)), $"{t.Name} is no SavedPart"));

        static IEnumerable<Type> Types(Type t) => [t, .. t.GetGenericArguments().SelectMany(Types)];
    }

    [Fact]
    public void A_save_with_unknown_fields_at_every_level_comes_through_a_load_and_a_save()
    {
        var (account, character) = (FilledAccount(true), FilledCharacter(true));
        Put(account, character);
        Assert.True(Futures(account) > 50 && Futures(character) > 50, $"{Futures(account)} and {Futures(character)}");

        Assert.True(_accounts.SetWeaponSet("Kept", 1).Ok);
        Assert.True(_accounts.SetShop("Kept", 77, [5]).Ok);

        (character["WeaponSet"], account["Poe2ShopPoints"], account["Poe2Microtransactions"]) = (1, 77, new JsonArray(5));
        Assert.True(JsonNode.DeepEquals(character, SavedCharacter()), SavedCharacter().ToJsonString());
        Assert.True(JsonNode.DeepEquals(account, SavedAccount()), SavedAccount().ToJsonString());
    }

    [Fact]
    public void A_save_without_unknown_fields_is_written_to_the_letter_as_before()
    {
        var (account, character) = (FilledAccount(false), FilledCharacter(false));
        Put(account, character);

        Assert.True(_accounts.SetWeaponSet("Kept", 3 & 1).Ok);
        Assert.True(_accounts.SetShop("Kept", 3, [3]).Ok);

        (character["WeaponSet"], account["Poe2Microtransactions"]) = (1, new JsonArray(3));   // owned once each
        // The store has always written a date's plus sign as it is; JsonNode would escape it.
        var plain = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        Assert.Equal(character.ToJsonString(plain), Sql("SELECT character FROM account_characters"));
        Assert.Equal(account.ToJsonString(plain), Sql("SELECT account FROM accounts"));
        // The text the builds before wrote, by hand.
        const string Craft = """{"Quality":20,"Corrupted":true,"Fractured":0,"Mirrored":false,"Enchants":null,"Sockets":[1,0],"DefenceRoll":0,"Jewels":null,"InherentSupports":null,"Sanctified":false,"DesecratedMinimumLevel":0,"Toggled":false,"GemSockets":0,"QualityType":38530,"GemLevelBonus":0,"TwiceCorrupted":false,"CorruptionResult":0,"Foresight":0,"InherentExperience":null,"Hatching":0,"Siphon":null}""";
        Assert.Equal(Craft, JsonSerializer.Serialize(new SavedCraft(20, true, Sockets: [1, 0], QualityType: 38530)));
        Assert.Equal("""{"Hash":7,"Values":[41],"Flags":0}""", JsonSerializer.Serialize(new SavedMod(7, [41])));
    }

    // An Auth that did not know a field kept it by the name the line gave it, which begins with a small letter.
    [Fact]
    public void A_field_an_older_Auth_kept_without_knowing_it_is_read_by_one_that_does()
    {
        var c = new Character(CharacterId, AccountId, "Kept", CharacterClass.Ranger, 1, "Standard", "G1_1", default, default, Items: [new(1, 0, 0, 9, 1, Craft: new(20))]);
        var text = JsonSerializer.SerializeToNode(c)!.AsObject();
        var craft = text["Items"]![0]!["Craft"]!.AsObject();
        craft.Remove("QualityType");
        craft["qualityType"] = 38530;
        Put(FilledAccount(false), text);

        Assert.Equal(38530, new SqliteAccountStore(_db).FindCharacter("Kept")!.Items![0].Craft!.QualityType);
        Assert.True(_accounts.SetWeaponSet("Kept", 1).Ok);
        Assert.Equal(38530, (int)SavedCharacter()["Items"]![0]!["Craft"]!["QualityType"]!);
        Assert.False(SavedCharacter()["Items"]![0]!["Craft"]!.AsObject().ContainsKey("qualityType"));
    }

    // Both ways between Gateway and Auth, as text: what the Gateway sends, what the save holds, and what the next load gives it.
    [Fact]
    public async Task The_line_between_Gateway_and_Auth_keeps_unknown_fields_both_ways()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var account = _accounts.Register("LineAccount", "pw1234").Value!;
        _accounts.CreateCharacter(account.Id, "LineProbe", CharacterClass.Ranger);
        var directory = new InstanceDirectory(new InstanceRegistry(), _accounts);
        InstanceDirectory.LoginLink? link = null;
        var session = new LoginServerSession(_accounts) { Assign = s => directory.AssignStart(s, link!) };
        link = new InstanceDirectory.LoginLink(peer.GetStream(), session.Keyring.Ciphers(1), session, "test", LoginDialect.Poe2V100);
        session.Handle(new AccountLogin(2, account.Name, new byte[32], AccountService.ClientPasswordDigest("pw1234"), new byte[32], false, false, 0x40, 0));
        uint ticket = Assert.IsType<InstanceInfoPoe2>(Assert.Single(session.Handle(new PlayPoe2(0, [new(0, 0)])))).U32_38;
        var (item, gem, merchant) = (Filled(typeof(SavedItem), true)!, Filled(typeof(SavedGem), true)!, Filled(typeof(SavedMerchant), true)!);
        var request = new JsonObject { ["op"] = "set_items", ["ticket"] = ticket, ["items"] = new JsonArray(item.DeepClone()), ["stash"] = new JsonArray(item.DeepClone()),
            ["skillGems"] = new JsonArray(gem.DeepClone()), ["merchant"] = merchant.DeepClone() };

        Assert.True(directory.Handle(JsonSerializer.Deserialize<ControlRequest>(request.ToJsonString(), InstanceControl.Json)!).Ok);

        var c = SavedCharacter();
        Assert.True(JsonNode.DeepEquals(item, c["Items"]![0]), c["Items"]![0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(gem, c["SkillGems"]![0]));
        Assert.True(JsonNode.DeepEquals(item, SavedAccount()["Poe2Stash"]![0]));
        Assert.True(JsonNode.DeepEquals(merchant, SavedAccount()["Poe2Merchant"]));
        var answer = JsonSerializer.SerializeToNode(directory.Handle(new() { Op = "resolve", Ticket = ticket }), InstanceControl.Json)!;
        Assert.Equal(Futures(item), Futures(answer["items"]));
        Assert.Equal(Futures(item), Futures(answer["stash"]));
        Assert.Equal(Futures(gem), Futures(answer["skillGems"]));
        Assert.Equal(Futures(merchant), Futures(answer["merchant"]));
        Assert.Equal(Futures(item), SaveFields.UnknownIn(JsonSerializer.Deserialize<ControlResponse>(answer.ToJsonString(), InstanceControl.Json)!.Items).Count());
    }

    [Fact]
    public void Two_builds_say_what_the_other_does_not_know()
    {
        Assert.Contains("SavedCraft.QualityType", SaveFields.Known);
        Assert.Contains("ControlRequest.Merchant", SaveFields.Known);
        Assert.Contains("MapRun.Tier", SaveFields.Known);
        Assert.Null(SaveFields.Difference("this Gateway", "Auth", SaveFields.Build, [.. SaveFields.Known]));
        Assert.DoesNotContain("WARNING", SaveFields.Difference("this Gateway", "Auth", "another", [.. SaveFields.Known]));
        Assert.Contains("OLDER BUILD", SaveFields.Difference("this Gateway", "Auth", null, null));
        var line = SaveFields.Difference("this Gateway", "Auth", "another", [.. SaveFields.Known.Where(n => n != "SavedCraft.QualityType"), "SavedCraft.Later"])!;
        Assert.StartsWith("WARNING", line);
        Assert.Contains("Auth does not know SavedCraft.QualityType.", line);
        Assert.Contains("this Gateway does not know SavedCraft.Later.", line);
        // Auth answers without a ticket, and refuses nothing.
        var answer = new InstanceDirectory(new InstanceRegistry()).Handle(new() { Op = "save_fields" });
        Assert.True(answer.Ok);
        Assert.Equal(SaveFields.Known, answer.SaveFields);
    }
}
