using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GameServer.Gateway.Tests;

/// <summary>The start's line on whether data/poe2 was made from the client files the Gateway opens (Program.Poe2Stage.cs), on
/// made-up files. The stamp is as scripts/re/poe2/install_data.py writes it.</summary>
public sealed class DataStagePoe2Tests : IDisposable
{
    readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("le2-data-");
    string Data => Path.Combine(_temp.FullName, "data");
    string Bundles => Path.Combine(_temp.FullName, "Bundles2");

    public void Dispose() => _temp.Delete(recursive: true);

    static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    void Put(string path, string text)
    {
        string full = Path.Combine(_temp.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    void Staged()
    {
        Put("Bundles2/_.index.bin", "index");
        Put("data/poe2/gems.json", "[1]");
        Put("data/tables/ExperienceLevels.json", "[2]");
        Put("data/poe2/stage.json", JsonSerializer.Serialize(new { profile = "1.0", steamBuild = "200", index = Hash("index"),
            files = new Dictionary<string, string> { ["poe2/gems.json"] = Hash("[1]"), ["tables/ExperienceLevels.json"] = Hash("[2]") } }));
    }

    string Line() => Program.Poe2StageCheck(Data, Bundles);

    [Fact]
    public void Data_made_from_the_clients_files_is_named_with_its_build()
    {
        Staged();
        Assert.Equal("made from these client files (Steam build 200)", Line());
        Put("data/poe2/uniques.json", "[]");
        Assert.Equal("made from these client files (Steam build 200). Not from that run: poe2/uniques.json", Line());
    }

    [Fact]
    public void Data_from_before_an_update_of_the_client_is_an_error()
    {
        Staged();
        Put("Bundles2/_.index.bin", "another index");
        Assert.StartsWith("ERROR: made from other client files (Steam build 200)", Line());
    }

    [Theory]
    [InlineData("poe2/gems.json", "[3]")]
    [InlineData("tables/ExperienceLevels.json", null)]
    public void A_file_written_again_or_gone_is_named(string file, string? text)
    {
        Staged();
        if (text is null) File.Delete(Path.Combine(Data, file));
        else Put($"data/{file}", text);
        Assert.Equal($"WARNING: made from these client files (Steam build 200), but 1 of 2 files are gone or were written again since: {file}", Line());
    }

    [Fact]
    public void Without_a_stamp_or_the_clients_files_nothing_is_claimed()
    {
        Assert.StartsWith("not known", Line());
        Staged();
        File.Delete(Path.Combine(Bundles, "_.index.bin"));
        Assert.StartsWith("not known", Line());
        Staged();
        foreach (string broken in new[] { "{", "[]", "{}" })
        {
            Put("data/poe2/stage.json", broken);
            Assert.StartsWith("not known", Line());
        }
    }
}
