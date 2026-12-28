using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// Unmeasured changes to the modifiers' spawn weights (data/poe2/mod-experiments.json, from scripts/re/poe2/mods.py), for trying
/// out only. Each needs its own switch, and what it changes stays marked as a guess (<see cref="Poe2ModTable.Mod.Guessed"/>):
/// <list type="bullet">
/// <item><c>Game_POE2_EXPERIMENTAL_WEIGHTS=1</c>: 102 other numbers for guessed weights, 44 of a community sheet of the influence
/// modifiers without its sample, 58 of Craft of Exile by way of another project and for a newer client.</item>
/// <item><c>Game_POE2_EXPERIMENTAL_SCEPTRES=1</c>: PuppetMasterChance1 and 2 can come on sceptres. poe2db lists them there; the
/// client's rows name the tag "scepter", which no item has.</item>
/// </list>
/// A row that is no longer a guess of the number it was made for stops the load: a measured weight must never be covered.
/// </summary>
public static class Poe2ModExperiments
{
    public const string FileName = "mod-experiments.json";

    public sealed record Weight(string Id, string Tag, int Before, int Value, string Source);
    public sealed record Tag(string Id, string From, string To, string Source);

    public static bool WeightsOn => Environment.GetEnvironmentVariable("Game_POE2_EXPERIMENTAL_WEIGHTS") == "1";
    /// <summary><c>Game_POE2_EXPERIMENTAL_REVEALS=1</c>: bones used from now on give modifiers whose options come by the bone's own
    /// numbers (<see cref="Poe2Crafting.OwnOddsOptions"/>).</summary>
    public static bool RevealsOn => Environment.GetEnvironmentVariable("Game_POE2_EXPERIMENTAL_REVEALS") == "1";
    public static bool SceptresOn => Environment.GetEnvironmentVariable("Game_POE2_EXPERIMENTAL_SCEPTRES") == "1";

    public static (IReadOnlyList<Weight> Weights, IReadOnlyList<Tag> Tags) Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;
        return ([.. doc.RootElement.GetProperty("weights").EnumerateArray().Select(e =>
                    new Weight(Text(e, "id"), Text(e, "tag"), e.GetProperty("before").GetInt32(), e.GetProperty("weight").GetInt32(), Text(e, "source")))],
                [.. doc.RootElement.GetProperty("tags").EnumerateArray().Select(e => new Tag(Text(e, "id"), Text(e, "tag"), Text(e, "becomes"), Text(e, "source")))]);
    }

    /// <summary>The mods with these changes, in their order; the rest of each row, the tags' order and the marks stay.</summary>
    public static IReadOnlyList<Poe2ModTable.Mod> Apply(IReadOnlyList<Poe2ModTable.Mod> mods, IReadOnlyList<Weight> weights, IReadOnlyList<Tag> tags)
    {
        var changed = mods.ToList();
        void Change(string id, string tag, int? before, Func<int, (string, int)> now, string mark)
        {
            int at = changed.FindIndex(m => m.Id == id);
            var mod = at < 0 ? null : changed[at];
            int slot = mod is null ? -1 : mod.SpawnWeights.ToList().FindIndex(w => w.Tag == tag);
            if (slot < 0 || mod!.Guessed?.Contains(tag) != true || before is { } b && mod.SpawnWeights[slot].Weight != b)
                throw new InvalidDataException($"{FileName}: {id} / {tag} is not the guess this experiment was made for");
            changed[at] = mod with
            {
                SpawnWeights = [.. mod.SpawnWeights.Select((w, i) => i == slot ? now(w.Weight) : w)],
                Guessed = [.. mod.Guessed.Select(g => g == tag ? mark : g)],
            };
        }
        foreach (var w in weights) Change(w.Id, w.Tag, w.Before, _ => (w.Tag, w.Value), w.Tag);
        foreach (var t in tags) Change(t.Id, t.From, null, weight => (t.To, weight), t.To);
        return changed;
    }

    /// <summary>The mods read from <paramref name="directory"/>, with the experiments that are switched on.</summary>
    internal static IReadOnlyList<Poe2ModTable.Mod> Switched(IReadOnlyList<Poe2ModTable.Mod> mods, string directory)
    {
        if (!WeightsOn && !SceptresOn) return mods;
        var (weights, tags) = Load(Path.Combine(directory, FileName));
        Console.WriteLine($"[mods] EXPERIMENTAL, not measured: {(WeightsOn ? weights.Count : 0)} weights, {(SceptresOn ? tags.Count : 0)} tags");
        return Apply(mods, WeightsOn ? weights : [], SceptresOn ? tags : []);
    }
}
