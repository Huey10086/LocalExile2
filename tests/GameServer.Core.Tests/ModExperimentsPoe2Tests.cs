using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The unmeasured weights and the other reading of the reveal: apart from what the server does by itself.</summary>
public class ModExperimentsPoe2Tests
{
    static Poe2ModTable.Mod Mod(string id, ushort hash, string family, params (string Tag, int Weight, bool Guess)[] weights) =>
        new(id, hash, id, Poe2ModTable.Prefix, 1, hash, [family], [], [.. weights.Select(w => (w.Tag, w.Weight))],
            Guessed: [.. weights.Where(w => w.Guess).Select(w => w.Tag)]);

    static readonly Poe2ModTable.Mod First = Mod("First", 1, "A", ("ranged", 0, false), ("bow", 1000, true), ("spear", 750, false), ("default", 0, false));
    static readonly Poe2ModTable.Mod Second = Mod("Second", 2, "B", ("scepter", 1000, true), ("default", 0, false));

    [Fact]
    public void An_experiment_changes_its_own_guess_and_leaves_it_marked()
    {
        var made = Poe2ModExperiments.Apply([First, Second], [new("First", "bow", 1000, 500, "s")], [new("Second", "scepter", "sceptre", "s")]);
        Assert.Equal([("ranged", 0), ("bow", 500), ("spear", 750), ("default", 0)], made[0].SpawnWeights);
        Assert.Equal(["bow"], made[0].Guessed!);
        Assert.Equal([("sceptre", 1000), ("default", 0)], made[1].SpawnWeights);
        Assert.Equal(["sceptre"], made[1].Guessed!);
        Assert.Equal(1000, First.SpawnWeights[1].Weight);
    }

    [Fact]
    public void A_known_or_changed_weight_is_never_covered()
    {
        foreach (var wrong in new Poe2ModExperiments.Weight[] { new("First", "spear", 750, 500, "s"), new("First", "bow", 900, 500, "s"), new("First", "axe", 1, 2, "s"), new("Third", "bow", 1000, 500, "s") })
            Assert.Throws<InvalidDataException>(() => Poe2ModExperiments.Apply([First, Second], [wrong], []));
        Assert.Throws<InvalidDataException>(() => Poe2ModExperiments.Apply([First, Second], [], [new("First", "spear", "sceptre", "s")]));
    }

    static string? FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
        return null;
    }

    [Fact]
    public void With_the_real_data_they_are_off_and_each_fits()
    {
        if (FindUp("data/poe2/" + Poe2ModExperiments.FileName) is not { } path) return;   // needs the extracted game data
        Assert.False(Poe2ModExperiments.WeightsOn || Poe2ModExperiments.SceptresOn);
        var table = Poe2ModTable.Load(Path.Combine(Path.GetDirectoryName(path)!, "mods.json"));
        var (weights, tags) = Poe2ModExperiments.Load(path);
        Assert.Equal((102, 44, 58, Protocol.Poe2Build.Is101 ? 0 : 2), (weights.Count, weights.Count(w => w.Source == "influence sheet"), weights.Count(w => w.Source == "craft-of-exile"), tags.Count));
        var made = Poe2ModExperiments.Apply(table.Mods, weights, tags);
        static int Guesses(IEnumerable<Poe2ModTable.Mod> mods) => mods.Sum(m => m.Guessed?.Count ?? 0);
        Assert.Equal(Guesses(table.Mods), Guesses(made));
        Assert.Equal(Protocol.Poe2Build.Is101 ? 102 : 104, made.Zip(table.Mods).Sum(p => p.First.SpawnWeights.Zip(p.Second.SpawnWeights).Count(w => w.First != w.Second)));
        // 1.0.1's own table spells the sceptre's tag right, so nothing is left to mend.
        string[] sceptre = ["default", "sceptre", "onehand"];
        Assert.Equal((Protocol.Poe2Build.Is101 ? 1000 : 0, 1000), (Poe2ModTable.Weight(table.ById("PuppetMasterChance1")!, sceptre), Poe2ModTable.Weight(made.Single(m => m.Id == "PuppetMasterChance1"), sceptre)));
    }

    // ---- The reveal ---------------------------------------------------------------------------------------------------

    static List<(Poe2ModTable.Mod Mod, int Weight)> Pool(string name, int count, ushort from, int weight) =>
        [.. Enumerable.Range(0, count).Select(i => (Mod(name + i, (ushort)(from + i), name + i), weight))];

    [Fact]
    public void One_exclusive_option_is_certain_and_each_other_has_its_chance()
    {
        var ordinary = Pool("Usual", 12, 100, 1000);
        var exclusive = Pool("Special", 8, 200, 1);
        var random = new Random(5);
        var counts = new int[4];
        const int n = 40000;
        for (int i = 0; i < n; i++)
        {
            var options = Poe2Crafting.OwnOddsOptions(ordinary, exclusive, 1, 0.08, random);
            Assert.Equal(3, options.SelectMany(o => o.Families).Distinct().Count());
            counts[options.Count(o => o.Id.StartsWith("Special", StringComparison.Ordinal))]++;
        }
        Assert.Equal(0, counts[0]);
        Assert.InRange(counts[1] / (double)n, 0.8464 - 0.01, 0.8464 + 0.01);
        Assert.InRange(counts[2] / (double)n, 0.1472 - 0.01, 0.1472 + 0.01);
        Assert.InRange(counts[3] / (double)n, 0.0064 - 0.003, 0.0064 + 0.003);
    }

    [Fact]
    public void Empty_pools_zero_weights_and_shared_families_end_it_early()
    {
        var random = new Random(1);
        Assert.Empty(Poe2Crafting.OwnOddsOptions([], [], 1, 0.08, random));
        Assert.Empty(Poe2Crafting.OwnOddsOptions([], Pool("Special", 5, 200, 1), 0, 0, random));   // the Gnawed bones: none
        Assert.Equal(2, Poe2Crafting.OwnOddsOptions(Pool("Usual", 2, 100, 5), Pool("Zero", 3, 300, 0), 1, 1, random).Count);
        Assert.Equal(3, Poe2Crafting.OwnOddsOptions(Pool("Usual", 5, 100, 5), Pool("Special", 1, 200, 1), 3, 1, random).Count);
        Assert.Single(Poe2Crafting.OwnOddsOptions([(Mod("X", 1, "F"), 5), (Mod("Y", 2, "F"), 5)], [(Mod("Z", 3, "F"), 1)], 1, 0.08, random));
        Assert.Throws<ArgumentOutOfRangeException>(() => Poe2Crafting.OwnOddsOptions([], [], 1, double.NaN, random));
    }
}
