using System.Text;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>The PoE2 world-map pre-pass and topology filter (<see cref="Poe2WorldMap"/>), against the client's Act 1
/// traces (Steam build 26744644, seed 1; Agents/docs/re/011-level-generation.md §3). No game data in the repository, so the
/// whole pre-pass is checked with the levelgen harness (`lg.ps1 poe2 worldmap`); these pin its pieces.</summary>
public class Poe2WorldMapTests
{
    /// <summary>0x141fb2bb0's instance picks in the traces of G1_town / G1_2 / G1_4 (identical in all three): LCG seeded
    /// with world seed 0 ^ Murmur2(UTF-8 type, 0) (the trace's 'L' records show these seeds), among the instances.</summary>
    [Theory]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinClearfell", 2138353899u, 2, 1)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinMudBurrow", 727575191u, 5, 1)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinOldForest", 2324245943u, 2, 0)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinGrimTangle", 3327740201u, 3, 0)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinMausoleum", 1698373269u, 4, 3)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinTomb", 964028818u, 4, 3)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinVillage", 3576890963u, 2, 1)]
    [InlineData("Metadata/Terrain/WorldMaps/Act1/Objects/MapPinCourtyard", 2794765970u, 3, 1)]
    public void InstancePicksMatchTheClientTraces(string type, uint traceSeed, int count, int picked)
    {
        uint seed = 0 ^ TileHash.Murmur2(Encoding.UTF8.GetBytes(type), 0);
        Assert.Equal(traceSeed, seed);
        Assert.Equal(picked, Poe2WorldMap.LcgBelow(seed, count));
    }

    /// <summary>The topology picks of the traces: the LCG seeded with the first raw draw of seed 1 (1791095845), G1_2
    /// among 1 pair (index 0) and G1_4 among 4 (index 2, oldforest_S_N orientation 1); the propagation picks with world
    /// seed 0 always take index 0.</summary>
    [Fact]
    public void PairPicksMatchTheClientTraces()
    {
        Assert.Equal(0, Poe2WorldMap.LcgBelow(1791095845u, 1));
        Assert.Equal(2, Poe2WorldMap.LcgBelow(1791095845u, 4));
        foreach (int n in new[] { 8, 24, 2, 8, 1, 8, 32, 6, 1, 5, 8, 8, 96, 24, 48, 4 }) Assert.Equal(0, Poe2WorldMap.LcgBelow(0, n));
        var rng = new LevelRandom(1);
        Assert.Equal(2, rng.LcgIndex(rng.Next(uint.MaxValue), 4));
    }

    /// <summary>0x141fb3520's compass codes: straight lines exactly (y up is N), else 0x1421d54e0's sectors.</summary>
    [Theory]
    [InlineData(0, 5, 2)]
    [InlineData(0, -5, 0)]
    [InlineData(5, 0, 1)]
    [InlineData(-5, 0, 3)]
    [InlineData(0, 0, 8)]
    [InlineData(10, 9, 6)]
    [InlineData(-10, 9, 7)]
    [InlineData(10, -9, 5)]
    [InlineData(-10, -9, 4)]
    [InlineData(10, 1, 1)]
    [InlineData(1, 10, 2)]
    [InlineData(-36, -29, 4)]
    [InlineData(-25, -71, 0)]
    public void CompassCodes(int dx, int dy, int code) => Assert.Equal(code, Poe2WorldMap.Code(dx, dy));

    /// <summary>0x142403400 (1.0): a direction 8 takes the free code nearest to the neighbour's place on the ring N, NE,
    /// E, SE, S, SW, W, NW (the first on a tie), avoiding the codes chosen and then those of other slots; the first town
    /// takes only the straight ones.</summary>
    [Theory]
    [InlineData(3, false, new byte[0], new byte[0], 5)]
    [InlineData(3, false, new byte[0], new byte[] { 5 }, 1)]
    [InlineData(3, false, new byte[] { 5 }, new byte[0], 1)]
    [InlineData(3, true, new byte[0], new byte[0], 1)]
    [InlineData(3, true, new byte[0], new byte[] { 1 }, 0)]
    [InlineData(7, false, new byte[0], new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, 7)]
    [InlineData(7, true, new byte[0], new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, 3)]
    public void FreeCodes(int place, bool town, byte[] taken, byte[] chosen, int code) =>
        Assert.Equal(code, Poe2WorldMap.FreeCode(taken.ToHashSet(), place, town, chosen.ToHashSet()));

    /// <summary>0x141fb51b0's filters on the traces' picks: Clearfell's codes (town S, Mud Burrow N, Grelwood W) fit
    /// felling_S_N_W unturned; the Grelwood's (Clearfell E, Red Vale W, Grim Tangle W, Kalguur NE) fit oldforest_S_N
    /// turned by 1 only once its two 8s count as any (the second pass).</summary>
    [Fact]
    public void FiltersFitTheTracesPicks()
    {
        Assert.True(Poe2WorldMap.Fits([0, 2, 3], [0, 2, 3], 0, 0));
        Assert.False(Poe2WorldMap.Fits([0, 2, 3], [0, 3, 2], 0, 0));
        byte[] grelwood = [1, 3, 3, 6];
        Assert.False(Poe2WorldMap.Fits(grelwood, [0, 2, 8, 8], 1, 0));
        Assert.True(Poe2WorldMap.Fits(grelwood, [0, 2, 8, 8], 1, 1));
        Assert.False(Poe2WorldMap.Fits(grelwood, [0, 2, 8, 8], 0, 1));
        // The third pass takes a code beside the turned one: S (0) fits SW (4) and SE (5).
        Assert.True(Poe2WorldMap.Fits([0], [4], 0, 2));
        Assert.False(Poe2WorldMap.Fits([0], [4], 0, 1));
        Assert.False(Poe2WorldMap.Fits([0], [6], 0, 2));
    }

    /// <summary>The fitting pairs are a sorted set (<c>0x1424066b0</c>): G2_9_1, G2_9_2 and G3_7 list their topologies or
    /// orientations in another order than the table's, and the seed picks by place in the list.</summary>
    [Fact]
    public void Fitting_topologies_are_in_the_order_of_their_rows_and_orientations()
    {
        var any = new TopologyInfo("a.dgr", [7, 3, 3, 0], 1, [8]);
        Assert.Equal([(4, 0), (4, 3), (4, 7), (9, 0), (9, 3), (9, 7)], Poe2WorldMap.Fitting([(9, any), (4, any)], [2]));
    }

    [Fact]
    public void Codes_turn_round_with_the_vector_off_the_diagonals()
    {
        int[] back = [2, 3, 0, 1, 6, 7, 4, 5];
        for (int dx = -40; dx <= 40; dx++)
            for (int dy = -40; dy <= 40; dy++)
            {
                int code = Poe2WorldMap.Code(dx, dy);
                if (dx == 0 && dy == 0) Assert.Equal(8, code);
                else if (dx == 0) Assert.Equal(dy > 0 ? 2 : 0, code);
                else if (dy == 0) Assert.Equal(dx > 0 ? 1 : 3, code);
                else
                {
                    // Eight sectors of 45 degrees round the axes and the diagonals; the client's table has steps of a few degrees there.
                    double off = Math.Abs(Math.Abs(Math.Atan2(Math.Abs(dy), Math.Abs(dx)) * 180 / Math.PI - 45) - 22.5);
                    if (off < 4 || dx * dx + dy * dy < 400) continue;
                    bool diagonal = Math.Abs(Math.Atan2(Math.Abs(dy), Math.Abs(dx)) * 180 / Math.PI - 45) < 22.5;
                    int expected = diagonal ? (dx > 0, dy > 0) switch { (true, true) => 6, (false, true) => 7, (true, false) => 5, _ => 4 }
                        : Math.Abs(dx) > Math.Abs(dy) ? dx > 0 ? 1 : 3 : dy > 0 ? 2 : 0;
                    Assert.Equal((dx, dy, expected), (dx, dy, code));
                    Assert.Equal((dx, dy, back[expected]), (dx, dy, Poe2WorldMap.Code(-dx, -dy)));
                }
            }
    }

    [Fact]
    public void A_taken_direction_is_only_dearer_and_a_chosen_one_is_out()
    {
        byte[] all = [0, 1, 2, 3, 4, 5, 6, 7];
        for (byte free = 0; free < 8; free++)
            for (int place = 0; place < 8; place++)
            {
                byte[] others = [.. all.Where(c => c != free)];
                Assert.Equal(free, Poe2WorldMap.FreeCode(others.ToHashSet(), place, false, new HashSet<byte>()));         // the one not taken
                Assert.Equal(free, Poe2WorldMap.FreeCode(new HashSet<byte> { free }, place, false, others.ToHashSet()));  // chosen counts more than taken
                Assert.Equal(free, Poe2WorldMap.FreeCode(new HashSet<byte> { free }, place, false, others.Reverse().ToHashSet()));
                byte town = Poe2WorldMap.FreeCode(others.ToHashSet(), place, true, new HashSet<byte>());
                Assert.InRange(town, 0, 3);                                                                                // a town has the four axes alone
                if (free < 4) Assert.Equal(free, town);
            }
        var none = all.ToHashSet();
        Assert.Equal(8, Enumerable.Range(0, 8).Select(p => Poe2WorldMap.FreeCode(none, p, false, none)).Distinct().Count());   // exhausted: its own place
        Assert.All(Enumerable.Range(0, 8), p => Assert.InRange(Poe2WorldMap.FreeCode(none, p, true, none), 0, 3));
    }

    [Fact]
    public void A_wildcard_pass_leaves_the_strict_one_as_it_was()
    {
        byte[] want = [0, 0, 2, 3];
        int[] dirs = [1, 8, 3, 8];
        bool[] Pass(int pass) => [.. Enumerable.Range(0, 9).Select(o => Poe2WorldMap.Fits(want, dirs, o, pass))];
        Assert.All(Pass(0), Assert.False);
        var loose = Pass(1);
        int Turned(int code, int o) => Enumerable.Range(0, 8).Single(d => Poe2WorldMap.Fits([(byte)code], [d], o, 0));
        bool[] expected = [.. Enumerable.Range(0, 9).Select(o => o < 8 && want.Zip(dirs).All(p => p.Second == 8 || Turned(p.First, o) == p.Second))];
        Assert.Equal(expected, loose);                                              // the places that are no wildcard fit
        Assert.Contains(true, loose);
        Assert.Contains(false, loose[..8]);
        Assert.All(Pass(0), Assert.False);
        Assert.Equal(loose, Pass(1));
    }
}
