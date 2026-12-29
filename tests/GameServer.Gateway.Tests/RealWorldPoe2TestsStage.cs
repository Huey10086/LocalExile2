using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>Checks LE2_STAGE against the selected installation before any private campaign test plays a session. A stage
/// that does not fit fails them all with the reason.</summary>
public sealed class LocalStage
{
    public LocalStage()
    {
        string? stage = Environment.GetEnvironmentVariable("LE2_STAGE");
        if (string.IsNullOrWhiteSpace(stage)) return;   // the tests are skipped
        string bundles = Environment.GetEnvironmentVariable("Game_POE2_BUNDLES")
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\Bundles2";
        Console.WriteLine($"[stage] {Check(Path.GetFullPath(stage), bundles)}");
    }

    const string Again = "Generate a new stage from the selected installation.";

    /// <summary>A file of LE2_STAGE by its path under it ("data/poe2/…"), the only data the private tests may read. One that is
    /// not there fails the test with the option of install_data.py that makes it.</summary>
    public static string Of(string path) => Of(Path.GetFullPath(Environment.GetEnvironmentVariable("LE2_STAGE")!), path);

    /// <summary>Whether LE2_STAGE has a file, for tests that need one of the generator's options.</summary>
    public static bool Has(string path) => File.Exists(Path.Combine(Path.GetFullPath(Environment.GetEnvironmentVariable("LE2_STAGE")!), path));

    internal static string Of(string stage, string path)
    {
        string full = Path.Combine(stage, path);
        string? option = path.Contains("/client-tables/", StringComparison.Ordinal) ? "--client-tables"
            : path.EndsWith("-later.json", StringComparison.Ordinal) ? "--later-acts"
            : path.EndsWith("-endgame.json", StringComparison.Ordinal) ? "--endgame" : null;
        Assert.True(File.Exists(full), $"The stage {stage} has no {path}: " + (option is not null ? $"it was made without {option}. Generate a new one with it."
            : path == Core.World.Poe2Uniques.DefaultPath ? "scripts/re/poe2/uniques.py writes it, not the generator." : Again));
        return full;
    }

    /// <summary>The build Steam lists for the installation holding <paramref name="bundles"/>, or null when Steam's
    /// manifest is not there or describes another folder (a copy kept beside the installation).</summary>
    static string? InstalledBuild(string bundles)
    {
        var game = Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(bundles)));
        if (game?.Parent?.Parent is not { } library) return null;
        string path = Path.Combine(library.FullName, "appmanifest_2694490.acf");
        if (!File.Exists(path)) return null;
        string text = File.ReadAllText(path);
        var folder = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"");
        var build = Regex.Match(text, "\"buildid\"\\s+\"([0-9]+)\"");
        return build.Success && (!folder.Success || folder.Groups[1].Value.Equals(game.Name, StringComparison.OrdinalIgnoreCase))
            ? build.Groups[1].Value : null;
    }

    /// <summary>Stops on a stage that is unfinished, partial or from another build than the supported one or the installation. Returns what
    /// could be compared. <c>install_data.py --verify</c> applies the same rules.</summary>
    public static string Check(string stage, string bundles)
    {
        string path = Path.Combine(stage, "manifest.json");
        Assert.True(File.Exists(path), $"No manifest.json in {stage}. It is written last, so the run did not finish. {Again}");
        JsonElement manifest = default;
        try
        {
            using var read = JsonDocument.Parse(File.ReadAllText(path));
            manifest = read.RootElement.Clone();
        }
        catch (JsonException e) { Assert.Fail($"Unreadable manifest.json in {stage}: {e.Message} {Again}"); }
        JsonElement? Field(string name, JsonValueKind kind) =>
            manifest.ValueKind == JsonValueKind.Object && manifest.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : null;
        var steps = Field("steps", JsonValueKind.Array);
        var listed = Field("files", JsonValueKind.Array);
        Assert.True(steps is not null && listed is not null, $"The manifest.json in {stage} lists no steps or files. {Again}");
        string? profile = Field("profile", JsonValueKind.String)?.GetString();
        Assert.True(profile == Poe2Build.Profile, $"The stage's profile is {profile ?? "missing"}, expected {Poe2Build.Profile}. {Again}");
        Assert.True(Field("partial", JsonValueKind.False) is not null,
            $"The stage is partial ({steps.Value.GetArrayLength()} steps). Run the generator without --through.");
        var files = listed.Value.EnumerateArray().Select(f => f.ToString()).ToList();
        var missing = files.Where(f => !File.Exists(Path.Combine(stage, "data", f))).ToList();
        Assert.True(files.Count > 0 && missing.Count == 0,
            $"The stage misses {missing.Count} of its {files.Count} files: {string.Join(", ", missing.Take(3))}. {Again}");
        string? staged = Field("steamBuild", JsonValueKind.String)?.GetString();
        string? installed = InstalledBuild(bundles);
        // Made from a copy of the client that does not say it, as on the test servers: the profile above is what it was made for.
        if (staged is null || !Regex.IsMatch(staged, "^[0-9]+$"))
            return $"The stage does not name its Steam build. Installed: {installed ?? "unknown"}. Not compared.";
        Assert.True(staged == Poe2Build.SteamBuild, $"The stage's Steam build is {staged}, only {Poe2Build.SteamBuild} is supported. {Again}");
        if (installed is null)
            return $"The stage is from Steam build {staged}. The installation's build is not available. Not compared.";
        Assert.True(staged == installed, $"The stage is from Steam build {staged}, the installation is build {installed}. {Again}");
        return $"The stage and the installation are both Steam build {installed}.";
    }
}

/// <summary>The stage check on temporary files. Named after <see cref="RealWorldPoe2Tests"/> so its filter runs both.</summary>
public sealed class RealWorldPoe2TestsStage
{
    const string Whole = """{"profile":"1.0.1","steamBuild":"27643583","partial":false,"steps":["passives"],"files":["poe2/a.json"]}""";
    const string Steam = "\"AppState\" { \"installdir\" \"poe2\" \"buildid\" \"27643583\" \"TargetBuildID\" \"300\" }";

    // A stage and a Steam library made of temporary files. No game data.
    static string Checked(string? manifest, string? steam)
    {
        var temp = Directory.CreateTempSubdirectory("le2-stage-");
        try
        {
            string stage = Path.Combine(temp.FullName, "stage"), bundles = Path.Combine(temp.FullName, "steamapps/common/poe2/Bundles2");
            Directory.CreateDirectory(Path.Combine(stage, "data/poe2"));
            Directory.CreateDirectory(bundles);
            File.WriteAllText(Path.Combine(stage, "data/poe2/a.json"), "[1]");
            if (manifest is not null) File.WriteAllText(Path.Combine(stage, "manifest.json"), manifest);
            if (steam is not null) File.WriteAllText(Path.Combine(temp.FullName, "steamapps/appmanifest_2694490.acf"), steam);
            return LocalStage.Check(stage, bundles + Path.DirectorySeparatorChar);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("data/poe2/client-tables/Stats.json", "without --client-tables")]
    [InlineData(Core.World.Poe2ServerObjects.LaterPath, "without --later-acts")]
    [InlineData(Core.World.Poe2Monsters.LaterPath, "without --later-acts")]
    [InlineData(Core.World.Poe2Monsters.EndgamePath, "without --endgame")]
    [InlineData(Core.World.Poe2Uniques.DefaultPath, "uniques.py")]
    [InlineData(Core.World.Poe2Gems.DefaultPath, "Generate a new stage")]
    public void A_file_the_stage_lacks_names_the_option_that_makes_it(string path, string message)
    {
        var stage = Directory.CreateTempSubdirectory("le2-stage-");
        try
        {
            string failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => LocalStage.Of(stage.FullName, path)).Message;
            Assert.Contains(path, failure);
            Assert.Contains(message, failure);

            string full = Path.Combine(stage.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "[1]");
            Assert.Equal(full, LocalStage.Of(stage.FullName, path));
        }
        finally { stage.Delete(recursive: true); }
    }

    // A table's Load() without a path reads the checkout's data/poe2, which the stage check says nothing about.
    [Fact]
    public void The_private_tests_read_the_stage_and_not_the_checkouts_data()
    {
        var own = new Regex(@"\bPoe2\w+\.Load\w*\((\w+\.\w+Path)?\)");
        var files = Directory.GetFiles("tests/GameServer.Gateway.Tests", "*.cs").Where(f => File.ReadAllText(f).Contains("[Collection(\"Private campaign\")]")).ToList();
        Assert.Contains(files, f => f.EndsWith("CampaignChainPoe2Tests.cs", StringComparison.Ordinal));
        Assert.Empty(files.SelectMany(f => File.ReadLines(f).Select((line, n) => (Line: line, At: $"{Path.GetFileName(f)}:{n + 1}")))
            .Where(l => own.IsMatch(l.Line)).Select(l => $"{l.At} {l.Line.Trim()}"));
        // A missing file is an empty table to most loaders: LocalStage.Of alone says so. The first of these leaves the later acts to the
        // stage's options, the second reads whatever the stage has.
        Assert.Equal(["RealWorldPoe2Tests.cs", "ServedModelsPoe2Tests.cs"], files.Where(f => File.ReadAllText(f).Contains("GetEnvironmentVariable(\"LE2_STAGE\")"))
            .Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.Matches(own, "Poe2Items.Load()");
        Assert.Matches(own, "Poe2Monsters.Load(Poe2Monsters.LaterPath)");
        Assert.DoesNotMatch(own, "Poe2Items.Load(LocalStage.Of(Poe2Items.DefaultPath))");
    }

    [Fact]
    public void A_whole_stage_of_the_installed_build_is_accepted() =>
        Assert.Contains("both Steam build 27643583", Checked(Whole, Steam));

    [Theory]
    [InlineData("\"27643583\"", "\"27491293\"", "Steam build is 27491293, only 27643583 is supported")]
    [InlineData("\"1.0.1\"", "\"1.0\"", "profile is 1.0, expected 1.0.1")]
    [InlineData("\"profile\":\"1.0.1\",", "", "profile is missing")]
    [InlineData("false", "true", "partial (1 steps)")]
    [InlineData("\"partial\":false,", "", "partial (1 steps)")]
    [InlineData("a.json\"", "a.json\",\"poe2/gone.json\"", "misses 1 of its 2 files: poe2/gone.json")]
    [InlineData("\"poe2/a.json\"", "", "misses 0 of its 0 files")]
    [InlineData("\"steps\":[\"passives\"],", "", "lists no steps or files")]
    [InlineData(Whole, "[]", "lists no steps or files")]
    [InlineData(Whole, "{", "Unreadable manifest.json")]
    [InlineData(Whole, null, "No manifest.json")]
    public void A_stage_that_does_not_fit_stops_before_the_route(string from, string? to, string message)
    {
        string? manifest = to is null ? null : Whole.Replace(from, to);
        Assert.NotEqual(Whole, manifest);
        Assert.Contains(message, Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Checked(manifest, Steam)).Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("\"installdir\" \"poe2\"")]
    [InlineData("\"installdir\" \"another copy\" \"buildid\" \"100\"")]
    public void An_installation_without_a_known_build_is_reported_and_not_compared(string? steam) =>
        Assert.Contains("installation's build is not available", Checked(Whole, steam));

    [Theory]
    [InlineData("\"unknown\"")]
    [InlineData("null")]
    public void A_stage_without_a_known_build_is_reported_and_not_compared(string build) =>
        Assert.Contains("does not name its Steam build", Checked(Whole.Replace("\"27643583\"", build), Steam));

    [Fact]
    public void An_installation_of_another_build_is_refused() =>
        Assert.Contains("the installation is build 27491293",
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Checked(Whole, Steam.Replace("27643583", "27491293"))).Message);
}
