using System.Reflection;

namespace GameServer.Core.Tests;

/// <summary>Many tests return at once when the game data is missing or was written by an older generator, and count as passed. Where data/poe2
/// exists, this one fails instead and names what is missing: every parameterless static bool of the test assembly called Ready, Repeats or Has...
/// has to be true, so a new guard is covered as soon as it is written.</summary>
public class GameDataIsCurrentPoe2Tests
{
    static readonly string[] Files = ["animation-clips.json", "bosses.json", "gems.json", "ground-effects.json", "item-types.json", "monster-skills.json",
        "monster-weapons.json", "passive-tree.json", "passives.json", "player-clips.json"];

    [Fact]
    public void No_test_is_skipped_for_missing_or_old_data()
    {
        if (!Directory.Exists(Path.GetDirectoryName(PresetWorldPoe2.Table("gems.json")))) return;   // data/ is not in the repository
        var missing = Files.Where(f => !File.Exists(PresetWorldPoe2.Table(f))).Select(f => "data/poe2/" + f).ToList();
        if (!Protocol.Poe2Build.Is100) missing.Add("Game_POE2_BUILD=1.0");
        var guards = Guards().ToList();
        Assert.Contains(guards, g => g.DeclaringType == typeof(PresetWorldPoe2));
        foreach (var guard in guards)
        {
            string name = $"{guard.DeclaringType!.Name}.{guard.Name}";
            try { if (guard.GetValue(null) is false) missing.Add(name); }
            catch (TargetInvocationException e) { missing.Add($"{name}: {e.InnerException!.Message}"); }
        }
        Assert.True(missing.Count == 0, "Run the generators again (scripts/re/poe2); tests depend on what is false or missing here:\n" + string.Join("\n", missing));
    }

    static IEnumerable<PropertyInfo> Guards() => typeof(GameDataIsCurrentPoe2Tests).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters)
        .SelectMany(t => t.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(p => p.PropertyType == typeof(bool) && p.GetIndexParameters().Length == 0
            && (p.Name is "Ready" or "Repeats" || p.Name.StartsWith("Has", StringComparison.Ordinal)));
}
