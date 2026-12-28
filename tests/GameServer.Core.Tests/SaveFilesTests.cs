using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Saves;

namespace GameServer.Core.Tests;

public class SaveFilesTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"savefiles-{Guid.NewGuid():N}");

    public SaveFilesTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    string Save => Path.Combine(_folder, "save.json");

    [Fact]
    public void A_write_keeps_the_previous_version_next_to_the_new_one()
    {
        SaveFiles.Write(Save, "one");
        SaveFiles.Write(Save, "two");

        Assert.Equal("two", File.ReadAllText(Save));
        Assert.Equal("one", File.ReadAllText(Save + ".bak"));
    }

    [Fact]
    public void A_held_backup_does_not_stop_the_save()
    {
        SaveFiles.Write(Save, "one");
        SaveFiles.Write(Save, "two");

        // Someone reading the backup (no write sharing): the backup can't be refreshed, but the save must still happen.
        using (FileHold.For(Save + ".bak", FileShare.Read))
            SaveFiles.Write(Save, "three");

        Assert.Equal("three", File.ReadAllText(Save));
    }

    [Fact]
    public void A_write_that_cannot_replace_the_file_leaves_the_old_one_whole()
    {
        SaveFiles.Write(Save, "old");

        // The two-argument Move refuses an existing destination on every platform, even as root.
        Assert.ThrowsAny<IOException>(() => SaveFiles.Write(Save, "new", replace: File.Move));
        // And a file that another program holds for longer than SaveFiles waits: Windows refuses to replace it.
        if (OperatingSystem.IsWindows())
            using (FileHold.For(Save, FileShare.None))
                Assert.ThrowsAny<Exception>(() => SaveFiles.Write(Save, "new"));

        Assert.Equal("old", File.ReadAllText(Save));
        Assert.Equal("old", File.ReadAllText(Save + ".bak"));
        Assert.Empty(Directory.EnumerateFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void An_open_reader_keeps_the_old_contents_during_a_save()
    {
        SaveFiles.Write(Save, "old");
        using (var held = new FileStream(Save, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // Windows refuses replacement without delete sharing. On Unix a rename replaces the
            // directory entry while the existing reader keeps a handle to the original file.
            if (OperatingSystem.IsWindows())
            {
                var error = Record.Exception(() => SaveFiles.Write(Save, "new"));
                Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString() ?? "A held save was replaced");
            }
            else
                SaveFiles.Write(Save, "new");

            using var reader = new StreamReader(held);
            Assert.Equal("old", reader.ReadToEnd());
        }

        Assert.Equal(OperatingSystem.IsWindows() ? "old" : "new", File.ReadAllText(Save));
        Assert.Empty(Directory.EnumerateFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void Only_a_missing_file_loads_as_nothing()
    {
        Assert.Null(SaveFiles.Load<Dictionary<string, int>>(Save, JsonSerializerOptions.Default));

        File.WriteAllText(Save, "null");
        Assert.Throws<UnreadableSaveException>(() => SaveFiles.Load<Dictionary<string, int>>(Save, JsonSerializerOptions.Default));
        File.WriteAllText(Save, "{ not json");
        Assert.Throws<UnreadableSaveException>(() => SaveFiles.Load<Dictionary<string, int>>(Save, JsonSerializerOptions.Default));
    }

    // Two lines of the server added fields to a crafted item's save apart from each other: jewels and inherent supports, and
    // sanctified and the desecrated minimum level. Saves of both load, by name, and one with all of them comes back whole.
    [Theory]
    [InlineData("""{"Quality":20,"Corrupted":true,"DefenceRoll":7,"Jewels":{"1":{"InventoryId":1,"X":0,"Y":0,"TypeHash":5,"Stack":1}},"InherentSupports":{"0":{"InventoryId":1,"X":0,"Y":0,"TypeHash":9,"Stack":1}}}""", true, false)]
    [InlineData("""{"Quality":20,"Corrupted":true,"DefenceRoll":7,"Sanctified":true,"DesecratedMinimumLevel":65}""", false, true)]
    [InlineData("""{"Quality":20,"Corrupted":true,"DefenceRoll":7}""", false, false)]
    public void A_crafted_items_save_of_either_line_loads(string json, bool jewels, bool sanctified)
    {
        foreach (var options in new[] { null, new JsonSerializerOptions(JsonSerializerDefaults.Web) })
        {
            var craft = JsonSerializer.Deserialize<SavedCraft>(json, options)!;
            Assert.Equal(((byte)20, true, (byte)7), (craft.Quality, craft.Corrupted, craft.DefenceRoll));
            Assert.Equal(jewels ? 5u : (uint?)null, craft.Jewels?[1].TypeHash);
            Assert.Equal(jewels ? 9u : (uint?)null, craft.InherentSupports?[0].TypeHash);
            Assert.Equal((sanctified, sanctified ? (byte)65 : (byte)0), (craft.Sanctified, craft.DesecratedMinimumLevel));
            string again = JsonSerializer.Serialize(craft, options);
            Assert.Equal(again, JsonSerializer.Serialize(JsonSerializer.Deserialize<SavedCraft>(again, options), options));
        }
    }
}
