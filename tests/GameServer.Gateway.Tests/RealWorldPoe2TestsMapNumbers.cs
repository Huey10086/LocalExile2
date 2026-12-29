using GameServer.Core.Protocol;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // The number that tells explored maps apart is the world-map seed, and so decides the exits (Poe2MapChecks). Each one listed gives
    // every area of its acts seed 0's pin, exits and fitting layouts, on the installed 1.0.1 files.
    [LocalWorldTheory, InParts(16), Trait("Speed", "Slow")]
    public void Every_explored_map_number_leaves_the_exits_of_seed_0(int part, int parts)
    {
        using var manifest = OpenStage(out _);
        // All acts' numbers in one list, act after act: a part asks for seed 0's exits of its own acts only. Not any number does as seed 0:
        // the last ones show that the comparison sees a difference.
        const uint Other = 7919;
        List<int>? pinned = null;
        int[] acts = [1, 2, 3, 4, 5, 6, 10];
        Assert.All(acts, act => Assert.NotEmpty(Poe2MapChecks.Pool(act)));
        Assert.All(acts, act => Assert.DoesNotContain(Other, Poe2MapChecks.Pool(act)));
        var all = acts.SelectMany(act => Poe2MapChecks.Pool(act).Select(number => (Act: act, Number: number)))
            .Concat(new[] { 1, 2, 3, 4 }.Select(act => (Act: act, Number: Other)));
        foreach (var mine in InPartsAttribute.Of(all, part, parts).GroupBy(x => x.Act))
        {
            var expected = Exits(mine.Key, 0);
            // The endgame's map places no area, so no number changes anything there.
            Assert.True(mine.Key == 10 ? expected.Count == 0 : expected.Count > 3, $"act {mine.Key}: {expected.Count} areas on the map");
            foreach (var (act, number) in mine)
                if (number == Other) Assert.NotEqual(expected, Exits(act, number)); else Assert.Equal(expected, Exits(act, number));
            output.WriteLine($"act {mine.Key}: {expected.Count} areas, {mine.Count()} numbers looked at");
        }

        // By WorldAreas row, those with a pin (MapPins says it, whatever the number): where its pin is, the connection codes with their neighbours, and the layouts that fit them.
        List<string> Exits(int act, uint seed)
        {
            int variant = AreaInfo.Poe2DefaultVariant;
            var map = Poe2WorldMap.Build(bundles.Terrain, act, seed, variant)!;
            pinned ??= [.. Enumerable.Range(0, 3000).Where(area => map.PinFor(area) >= 0)];
            return [.. pinned.Where(area => map.PinPosition(map.PinFor(area)) is not null).Select(area =>
            {
                var slots = map.AreaSlots(area, variant);
                return $"{area} {map.PinPosition(map.PinFor(area))} [{string.Join(" ", slots)}] "
                    + string.Join(" ", map.Pairs(area, slots, variant, 8).Select(p => $"{p.Topology.Graph}/{p.Orientation}"));
            })];
        }
    }
}
