using System.Text.Json;
using GameServer.Core.Protocol;

namespace GameServer.Core.World;

/// <summary>Which client build a data/poe2 folder was made from. The server and the tests refuse any but the supported one
/// (<see cref="Poe2Build.SteamBuild"/>): its rows, keys and clips would be another client's.</summary>
public static class Poe2DataBuild
{
    // The files that name their build: install_data.py's stamp as "steamBuild", the clip scripts' files as "build" ("unknown" when the
    // script was run on a copy of the client that does not say it: then the others tell, or the profile in the stamp).
    private static readonly (string File, string Field)[] Named =
        [("stage.json", "steamBuild"), ("animation-clips.json", "build"), ("player-clips.json", "build"), ("voice-lines.json", "build")];

    /// <summary>Why the server cannot use the data in <paramref name="folder"/>; null when it is the supported build's, or when
    /// there is no game data at all.</summary>
    public static string? Refusal(string folder)
    {
        string stamp = Path.Combine(folder, "stage.json");
        string? profile = File.Exists(stamp) ? Read(stamp, "profile") : null;
        if (profile is not null && profile != Poe2Build.Profile) return Message(folder, $"is from another client: stage.json names {profile}");
        bool known = profile is not null;
        foreach (var (file, field) in Named)
        {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path) || Read(path, field) is not { Length: > 0 } build || !build.All(char.IsAsciiDigit)) continue;
            if (build != Poe2Build.SteamBuild) return Message(folder, $"is from another client: {file} names Steam build {build}");
            known = true;
        }
        return known || !File.Exists(Path.Combine(folder, "gems.json")) ? null
            : Message(folder, "does not say which client it is from: neither stage.json nor animation-clips.json names its Steam build");
    }

    private static string Message(string folder, string why) =>
        $"The game data in {Path.GetFullPath(folder)} {why}. Only client {Poe2Build.Profile} (Steam build {Poe2Build.SteamBuild}) is supported. " +
        "Generate it again from that client (python scripts/re/poe2/install_data.py --stage artifacts/full) and put the stage's data in its place.";

    private static string? Read(string path, string field)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var data = JsonDocument.Parse(file);
            return data.RootElement.ValueKind == JsonValueKind.Object && data.RootElement.TryGetProperty(field, out var build)
                && build.ValueKind == JsonValueKind.String ? build.GetString() : null;
        }
        catch (JsonException) { return null; }   // the table's own loader says what is wrong with it
    }
}
