using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The two doors of the Executioner's arena in generated levels of G1_13_2: the field closes the way in, StageBlocking the way out.</summary>
[Collection("Private campaign")]
public sealed class ExecutionerArenaPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Each_door_closes_the_way_it_stands_in(uint seed)
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_13_2", seed));
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in (string[])["server-objects.json", "quest-objects.json"])
            foreach (var (id, type) in Poe2ServerObjects.Load(Path.Combine("data", "poe2", file))) types[id] = type;
        Assert.Contains(Poe2ArenaDoors.StageBlocking, types.Keys);
        var served = Poe2ArenaDoors.Served(Poe2ServerObjects.InArea(layout.Objects!, types, []), executionerDead: false);
        DoodadHull? HullOf(string m) => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m);
        var (closed, sent, doors) = Program.Poe2ClosedByDoors(layout, served, HullOf, on: true);
        (closed, var fields) = Program.Poe2ArenaFields(closed, sent, HullOf, on: true, own: doors.Count > 0);
        var field = Assert.Single(fields);
        var stage = Assert.Single(doors, d => d.Door == Poe2ArenaDoors.StageBlocking);
        (int X, int Y) At(string type) => layout.Objects!.Where(o => o.Type == type).Select(o => (o.X, o.Y)).Single();
        (int X, int Y) middle = At("Metadata/Monsters/GuillotineExecutioner/Objects/ExecutionerBossFightController"), start = At("Metadata/MiscellaneousObjects/Waypoint"),
            way = At("Metadata/MiscellaneousObjects/AreaTransition_Auto");
        // The cells joined to the middle of his arena, and whether one of them lies within 8 cells of a place.
        bool Joined((int X, int Y) to)
        {
            var cells = closed.Cells!;
            var seen = new bool[cells.Length];
            var next = new Stack<int>([middle.Y * layout.Width + middle.X]);
            while (next.TryPop(out int i))
            {
                if (i < 0 || i >= cells.Length || seen[i] || cells[i] == 0) continue;
                seen[i] = true;
                foreach (int n in new[] { i - 1, i + 1, i - layout.Width, i + layout.Width }) next.Push(n);
            }
            return Enumerable.Range(-8, 17).Any(y => Enumerable.Range(-8, 17).Any(x => seen[(to.Y + y) * layout.Width + to.X + x]));
        }
        // His ground tile is only turned, never mirrored (tiles.tst "I R90 R180 R270"). exit_manor_01 fits it unmirrored, _02 mirrored; the graphs also ask for the
        // other two (seed 2: 02 at R270, seed 3: 01 at FR270), and there the wall stands beside the gap. The client's rules, not a fault of the port.
        bool fits = stage.Cells.Any(c => ReferenceEquals(c.Grid, closed.Cells));
        Assert.Equal(seed == 1, fits);
        Assert.False(sent.Single(o => o.TypePath == InstanceSessionPoe2.BossForceFieldDoor).Shut);
        Assert.True(sent.Single(o => o.TypePath == Poe2ArenaDoors.StageBlocking).Shut);
        Assert.True(Joined(start), "the field is shut before the fight");
        Assert.Equal(fits, !Joined(way));
        field.Set(true, fields);
        stage.Open();
        Assert.False(Joined(start), "the field is no wall");
        Assert.True(Joined(way), "the way out does not open");
    }

    // So in none of them the fight can be walked past.
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_way_on_is_closed_until_the_captive_is_free(uint seed)
    {
        var (exits, _) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_13_2")!.Hash, seed, ServerLevelsPoe2.From(bundles.Generate("G1_13_2", seed)));
        var on = Assert.Single(exits, e => e.DestinationHash16 == Poe2Areas.ById("G1_14")!.Hash);
        Assert.False(on.Open(new HashSet<string> { "ExecutionerSlain" }));
        Assert.True(on.Open(new HashSet<string> { "ExecutionerSlain", "ExecutionerFemaleNPCFreed" }));
    }
}
