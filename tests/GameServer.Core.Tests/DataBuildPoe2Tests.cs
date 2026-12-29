using GameServer.Core.Protocol;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Data of another client build is refused with one message (<see cref="Poe2DataBuild"/>), on made-up files.</summary>
public sealed class DataBuildPoe2Tests : IDisposable
{
    readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("poe2-build-");

    public void Dispose() => _data.Delete(recursive: true);

    string? Refusal(params (string File, string Text)[] files)
    {
        foreach (var (file, text) in files) File.WriteAllText(Path.Combine(_data.FullName, file), text);
        return Poe2DataBuild.Refusal(_data.FullName);
    }

    [Theory]
    [InlineData("stage.json", "steamBuild", "27491293")]
    [InlineData("animation-clips.json", "build", "27491293")]
    [InlineData("player-clips.json", "build", "26744644")]
    [InlineData("voice-lines.json", "build", "27491293")]
    public void A_file_of_another_build_names_the_folder_and_the_fix(string file, string field, string build)
    {
        string refusal = Refusal(("stage.json", "{\"steamBuild\":\"27643583\"}"), (file, $$"""{"{{field}}":"{{build}}","more":[]}"""))!;
        Assert.Contains(_data.FullName, refusal);
        Assert.Contains($"{file} names Steam build {build}", refusal);
        Assert.Contains($"Only client {Poe2Build.Profile} (Steam build {Poe2Build.SteamBuild})", refusal);
        Assert.Contains("install_data.py", refusal);
    }

    [Fact]
    public void The_supported_builds_data_and_no_data_at_all_are_accepted()
    {
        Assert.Null(Refusal());
        Assert.Null(Poe2DataBuild.Refusal(Path.Combine(_data.FullName, "none")));
        Assert.Null(Refusal(("gems.json", "[]"), ("animation-clips.json", "{\"build\":\"27643583\"}")));
        Assert.Null(Refusal(("gems.json", "[]"), ("stage.json", "{\"profile\":\"1.0.1\",\"steamBuild\":\"unknown\"}")));
        Assert.Null(Refusal(("stage.json", "{\"steamBuild\":\"27643583\"}"), ("animation-clips.json", "{\"build\":\"unknown\"}")));
    }

    [Fact]
    public void A_stamp_for_another_client_is_refused() =>
        Assert.Contains("stage.json names 1.0.", Refusal(("gems.json", "[]"), ("stage.json", "{\"profile\":\"1.0\",\"steamBuild\":\"unknown\"}")));

    [Fact]
    public void Data_that_names_no_build_is_refused()
    {
        Assert.Contains("does not say which client", Refusal(("gems.json", "[]"), ("animation-clips.json", "{\"build\":\"unknown\"}")));
        Assert.Contains("does not say which client", Refusal(("gems.json", "[]")));
        Assert.Contains("does not say which client", Refusal(("animation-clips.json", "{\"animations\":{}}"), ("stage.json", "{")));
    }
}
