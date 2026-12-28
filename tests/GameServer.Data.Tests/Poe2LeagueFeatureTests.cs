using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>Wave 91's PoE2 level generator parts on made-up input: the league feature count (<c>0x141e311a0</c>) and
/// its draws (the end-to-end run over every area is `lg.ps1 poe2 census`).</summary>
public class Poe2LeagueFeatureTests
{
    static (int Count, List<(char Kind, uint Arg, uint Result)> Draws) Roll(int chance, int repeat, int extra, int baseCount, int most, uint seed = 1)
    {
        var rng = new LevelRandom(seed) { Log = [] };
        int count = Poe2LeagueFeatures.Rolls(chance, repeat, extra, baseCount, most, rng);
        return (count, rng.Log!);
    }

    [Fact]
    public void No_chance_draws_nothing()
    {
        var (count, draws) = Roll(0, 50, 0, 0, 10);
        Assert.Equal(0, count);
        Assert.Empty(draws);
    }

    [Fact]
    public void A_sure_chance_counts_without_a_draw()
    {
        // Interlude 3: Incursion +0x68 = 100, no repeat, most 1.
        var (count, draws) = Roll(100, 0, 0, 0, 1);
        Assert.Equal(1, count);
        Assert.Empty(draws);
    }

    [Fact]
    public void A_chance_above_100_counts_its_hundreds_and_rolls_the_rest()
    {
        var (count, draws) = Roll(250, 0, 0, 0, 10);
        Assert.Single(draws);
        Assert.Equal(('n', 100u), (draws[0].Kind, draws[0].Arg));
        Assert.Equal(draws[0].Result < 50 ? 3 : 2, count);
        // A whole hundred leaves a roll at 0: no draw.
        Assert.Equal((3, 0), (Roll(300, 0, 0, 0, 10).Count, Roll(300, 0, 0, 0, 10).Draws.Count));
    }

    [Fact]
    public void The_repeat_rolls_follow_whatever_the_first_roll_gave_up_to_the_most()
    {
        // Shrines: chance 12, repeat 100 and most 10: one roll, then sure repeats until the most.
        var (count, draws) = Roll(12, 100, 0, 0, 10);
        Assert.Single(draws);
        Assert.Equal(10, count);
        // A repeat roll that fails ends them; every draw is Next(100).
        for (uint seed = 1; seed < 40; seed++)
        {
            var (c, d) = Roll(50, 50, 0, 0, 3, seed);
            Assert.All(d, x => Assert.Equal(100u, x.Arg));
            int expected = d[0].Result < 50 ? 1 : 0, i = 1;
            while (expected < 3 && i < d.Count && d[i].Result < 50) { expected++; i++; }
            Assert.Equal(expected, c);
        }
    }

    /// <summary>1.0's own roll: the supply site stands before every other feature, and its chance of 100 draws nothing. Without the
    /// league (this server) the rolls are the same without it.</summary>
    [Fact]
    public void The_conquerors_leagues_site_comes_first_and_without_a_draw()
    {
        var leagues = new byte[4 + 14 * 254 + 8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(leagues, 14);
        for (int row = 0; row < 14; row++) System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(leagues.AsSpan(4 + row * 254 + 0x8a), 1);
        leagues.AsSpan(4 + 14 * 254).Fill(0xbb);
        byte[]? Read(string path) => path == "Data/Balance/CoreLeagues.datc64" ? leagues : null;
        // Shrines 100, stone circles 50 (one draw), the league 100.
        var map = new AreaInfo("Map", false, [], LeagueChance: at => at switch { 0x24 or 0x74 => 100, 0x64 => 50, _ => 0 });
        (List<string> Features, long Draws) Rolled(AreaInfo area, uint seed)
        {
            var random = new LevelRandom(seed);
            return ([.. Poe2LeagueFeatures.Roll(area, random, Read).Select(f => $"{f.Name} {f.Count}")], random.Draws);
        }
        for (uint seed = 1; seed < 20; seed++)
        {
            var (plain, draws) = Rolled(map, seed);
            Assert.Equal("(shrines) 1", plain[0]);
            var (league, same) = Rolled(map with { Conquerors = "ConquerorsSuppliesNoMonsters" }, seed);
            Assert.Equal(["ConquerorsSuppliesNoMonsters 1", .. plain], league);
            Assert.Equal((1L, 1L), (draws, same));
        }
        // A town has none.
        Assert.Empty(Rolled(map with { IsTown = true, Conquerors = "ConquerorsSuppliesNoMonsters" }, 1).Features);
    }

    [Fact]
    public void The_extra_chance_rolls_last_and_the_base_adds()
    {
        var (count, draws) = Roll(0, 0, 100, 2, 10);
        Assert.Equal(3, count);
        Assert.Empty(draws);
    }

    [Fact]
    public void Whole_hundreds_and_a_full_count_draw_nothing_more()
    {
        for (uint seed = 1; seed < 60; seed++)
        {
            uint first = new LevelRandom(seed) { Log = [] }.Next(100u);
            Assert.Equal([(first < 99 ? 1 : 0, 1), (1, 0), (first < 1 ? 2 : 1, 1), (first < 99 ? 2 : 1, 1), (2, 0)],
                new[] { 99, 100, 101, 199, 200 }.Select(c => (Roll(c, 0, 0, 0, 10, seed).Count, Roll(c, 0, 0, 0, 10, seed).Draws.Count)));
            Assert.Equal((2, 0), (Roll(200, 50, 0, 0, 2, seed).Count, Roll(200, 50, 0, 0, 2, seed).Draws.Count));      // at the most
            Assert.Equal((first < 50 ? 3 : 2, 1), (Roll(200, 50, 0, 0, 3, seed).Count, Roll(200, 50, 0, 0, 3, seed).Draws.Count));
        }
    }

    [Fact]
    public void The_extra_roll_comes_after_the_repeats_and_goes_over_the_most()
    {
        // Everything sure: base 1, the chance 1, repeats up to 3, and the extra one is not held by the 3.
        Assert.Equal((4, 0), (Roll(100, 100, 100, 1, 3).Count, Roll(100, 100, 100, 1, 3).Draws.Count));
        Assert.Equal(3, Roll(100, 100, 0, 1, 3).Count);
        // The base and the chance's own count are not held either; from the most on there is no repeat roll.
        Assert.Equal((7, 0), (Roll(100, 50, 100, 5, 3).Count, Roll(100, 50, 100, 5, 3).Draws.Count));
        int most = 0, below = 0;
        for (uint seed = 1; seed <= 200; seed++)
        {
            var (without, before) = Roll(60, 70, 0, 1, 4, seed);
            var (with, draws) = Roll(60, 70, 50, 1, 4, seed);
            Assert.Equal(before, draws.Take(before.Count));                  // the same draws in the same order, then the extra one
            Assert.Equal(before.Count + 1, draws.Count);
            Assert.Equal(without + (draws[^1].Result < 50 ? 1 : 0), with);
            Assert.InRange(without, 1, 4);
            if (without == 4) most++; else below++;
        }
        Assert.True(most > 0 && below > 0);
    }
}
