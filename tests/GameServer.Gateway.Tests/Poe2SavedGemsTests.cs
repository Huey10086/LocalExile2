using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.World;
using GameServer.Storage;

namespace GameServer.Gateway.Tests;

/// <summary>Skill gems saved by BaseItemTypes row become gems saved by item hash (Poe2GemRows055, SqliteAccountStore.NameGems):
/// 1.0 has another gem in most rows of 0.5.5.</summary>
public sealed class Poe2SavedGemsTests : IDisposable
{
    // Item hashes of the gems' Ids, and their rows in the two clients' BaseItemTypes.
    const uint LeapSlam = 0x4718d2ef, Spark = 0x900d0738;
    static Poe2Gems.Gem Gem(uint hash, int row, string kind = Poe2Gems.SkillKind) => new($"Gem{hash:x}", row, "", hash, 0, 0, 1, kind, 1, 0, 0, 0,
        new Poe2Gems.Effect(1, "", 1, null, null), []);
    // Row 498, Spark's in 0.5.5, is another gem's here, as in 1.0; row 4100 is a support in both.
    static readonly uint OldSupport = Poe2GemRows055.Find(4100)!.Value.Hash;
    static readonly Poe2Gems Now = new([Gem(LeapSlam, 490), Gem(77, 498), Gem(Spark, 500), Gem(OldSupport, 4194, Poe2Gems.SupportKind),
        Gem(78, 4100, Poe2Gems.SupportKind), Gem(79, 9000)], []);

    readonly string _folder = Path.Combine(Path.GetTempPath(), $"gems-{Guid.NewGuid():N}");
    readonly SaveDatabase _db;
    readonly SqliteAccountStore _store;
    readonly Guid _account = Guid.NewGuid();

    public Poe2SavedGemsTests()
    {
        _db = new SaveDatabase(Path.Combine(_folder, "saves.db"));
        _store = new SqliteAccountStore(_db);
        _store.AddAccount(new Account(_account, "Old", "", "", default));
    }

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    Character Add(string name, int[] gems)
    {
        var c = new Character(Guid.NewGuid(), _account, name, CharacterClass.Witch, 9, "Standard", "G1_1", default, default, Gems: gems,
            Items: [new(1, 0, 0, 5, 1)], Gold: 9029);
        _store.AddCharacter(c);
        return c;
    }

    // The record as a server from before 1.0 wrote it: its items know no GemExperience.
    void MakeOld(Character c)
    {
        string file = Path.Combine(_folder, "saves.db");
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False");
        db.Open();
        var json = JsonNode.Parse(JsonSerializer.Serialize(c))!.AsObject();
        json.Remove("SkillGems");
        foreach (var item in json["Items"]!.AsArray()) item!.AsObject().Remove("GemExperience");
        using var update = db.CreateCommand();
        update.CommandText = "UPDATE account_characters SET character = $json WHERE id = $id";
        update.Parameters.AddWithValue("$json", json.ToJsonString());
        update.Parameters.AddWithValue("$id", c.Id.ToString());
        Assert.Equal(1, update.ExecuteNonQuery());
    }

    [Fact]
    public void A_record_from_before_1_0_keeps_the_gems_its_rows_named_then()
    {
        int[] rows = [Poe2Gems.Encode(490, 1, 1), Poe2Gems.Encode(498, 2, 3), Poe2Gems.EncodeSupport(4100, 1, 3, 1)];
        var c = Add("Old", rows);
        MakeOld(c);

        Assert.Single(_store.NameGems(() => Now));

        var named = _store.FindCharacter("Old")!;
        Assert.Equal([new(LeapSlam, 1, 1), new(Spark, 2, 3), new SavedGem(OldSupport, 1, 3, 1)], named.SkillGems!);
        Assert.Equal(rows, named.Gems!);
        Assert.Equal(JsonSerializer.Serialize(c), JsonSerializer.Serialize(named with { SkillGems = null }));   // nothing else changed
        Assert.Equal([Poe2Gems.Encode(490, 1, 1), Poe2Gems.Encode(500, 2, 3), Poe2Gems.EncodeSupport(4194, 1, 3, 1)],
            Poe2SavedGems.ToRows(Now, named.SkillGems!, out var unknown));
        Assert.Empty(unknown);
        Assert.Empty(_store.NameGems(() => throw new InvalidOperationException("nothing left to name")));
    }

    [Theory]
    [InlineData(9000, 0, 79u)]              // no gem in 0.5.5: this build's
    [InlineData(498, 9000, 77u)]            // one row rules 0.5.5 out for the whole list
    [InlineData(498, 499, Spark)]           // this table has nothing at 499: 0.5.5's
    [InlineData(490, 0, LeapSlam)]          // the same gem in both
    [InlineData(498, 0, null)]              // a gem in both, but not the same: nothing tells
    public void A_later_record_is_named_only_when_the_rows_themselves_tell_the_build(int row, int second, uint? first)
    {
        int[] rows = second == 0 ? [Poe2Gems.Encode(row, 1, 0)] : [Poe2Gems.Encode(row, 1, 0), Poe2Gems.Encode(second, 1, 1)];
        Add("Later", rows);

        Assert.Single(_store.NameGems(() => Now));

        var c = _store.FindCharacter("Later")!;
        Assert.Equal(first, c.SkillGems?[0].TypeHash);
        Assert.Equal(rows, c.Gems!);
    }

    [Fact]
    public void Without_a_gem_table_only_a_record_from_before_1_0_is_named()
    {
        Add("Later", [Poe2Gems.Encode(498, 1, 0)]);
        MakeOld(Add("Old", [Poe2Gems.Encode(498, 1, 0)]));
        _store.NameGems(() => Poe2Gems.Empty);
        Assert.Null(_store.FindCharacter("Later")!.SkillGems);
        Assert.Equal(Spark, Assert.Single(_store.FindCharacter("Old")!.SkillGems!).TypeHash);
    }

    [Fact]
    public void A_gem_the_table_does_not_have_is_saved_again_with_the_others()
    {
        SavedGem lost = new(12345, 3, 2), lostSupport = new(12346, 1, 2, 0), spark = new(Spark, 2, 0);
        var rows = Poe2SavedGems.ToRows(Now, [lost, spark, lostSupport], out var unknown);
        Assert.Equal([Poe2Gems.Encode(500, 2, 0)], rows);
        Assert.Equal([lost, lostSupport], unknown);
        var session = new GameServer.Core.Protocol.Instance.InstanceSessionPoe2(new(200, 200, 100), gemTable: Now, savedGems: [lost, spark, lostSupport]);
        Assert.Equal([spark, lost, lostSupport], session.SavedGems);
    }
}
