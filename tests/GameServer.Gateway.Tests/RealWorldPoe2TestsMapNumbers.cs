using GameServer.Core.Protocol;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // The number that tells explored maps apart is the world-map seed, and so decides the exits (Poe2MapChecks). Each one listed gives
    // every area of its acts seed 0's pin, exits and fitting layouts, on the installed 1.0.1 files.
    [LocalWorldFact, Trait("Speed", "Slow")]
    public void Every_explored_map_number_leaves_the_exits_of_seed_0()
    {
        using var manifest = OpenStage(out _);
        if (!Poe2Build.Is101) return;       // the numbers are 1.0.1's, and only sent there
        foreach (int act in new[] { 1, 2, 3, 4, 5, 6, 10 })
        {
            var expected = Exits(act, 0);
            // The endgame's map places no area, so no number changes anything there.
            Assert.True(act == 10 ? expected.Count == 0 : expected.Count > 3, $"act {act}: {expected.Count} areas on the map");
            var numbers = Poe2MapChecks.Pool(act);
            foreach (uint number in numbers) Assert.Equal(expected, Exits(act, number));
            output.WriteLine($"act {act}: {expected.Count} areas, {numbers.Count} numbers as seed 0");
        }
        // Not any number does: the comparison sees a difference.
        foreach (int act in new[] { 1, 2, 3, 4 }) Assert.NotEqual(Exits(act, 0), Exits(act, 7919));

        // By WorldAreas row: where its pin is, the connection codes with their neighbours, and the layouts that fit them.
        List<string> Exits(int act, uint seed)
        {
            int variant = AreaInfo.Poe2DefaultVariant;
            var map = Poe2WorldMap.Build(bundles.Terrain, act, seed, variant)!;
            return [.. Enumerable.Range(0, 3000).Where(area => map.PinFor(area) is >= 0 and var pin && map.PinPosition(pin) is not null).Select(area =>
            {
                var slots = map.AreaSlots(area, variant);
                return $"{area} {map.PinPosition(map.PinFor(area))} [{string.Join(" ", slots)}] "
                    + string.Join(" ", map.Pairs(area, slots, variant, 8).Select(p => $"{p.Topology.Graph}/{p.Orientation}"));
            })];
        }
    }
}
