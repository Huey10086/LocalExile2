using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The Crowbell's arenas in generated levels of G1_11: every part is there, each gate closes the way it stands in, and his two runs have a way.</summary>
[Collection("Private campaign")]
public sealed class CrowbellArenaPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Each_generated_level_has_the_three_arenas(uint seed)
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_11", seed));
        List<Poe2Areas.PlacedObject> placed = [.. layout.Objects!, .. layout.QuestTiles];
        var arena = Poe2CrowbellArena.Of([.. layout.Objects!.Select(o => (o.Type, o.X, o.Y)), .. layout.Points.Select(o => (o.Name, o.X, o.Y))]);
        Assert.NotNull(arena);
        Assert.Equal((19, 14), (arena.FirstPath.Count, arena.SecondPath.Count));

        var types = Poe2ServerObjects.Load(Path.Combine("data", "poe2", "quest-objects.json"));
        Assert.All(Poe2CrowbellArena.Parts, p => Assert.Contains(p, types.Keys));
        var served = Poe2CrowbellArena.Served(Poe2ServerObjects.InArea(placed, types, []), dead: false);
        Assert.Equal(Poe2CrowbellArena.Parts.Order(), served.Select(o => o.TypePath).Where(Poe2CrowbellArena.Parts.Contains).Order());

        var (closed, sent, doors) = Program.Poe2ClosedByDoors(layout, served, m => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m), on: true);
        Assert.Equal([Poe2CrowbellArena.RootDoor, Poe2CrowbellArena.Gate1, Poe2CrowbellArena.Gate2], doors.Select(d => d.Door).Order(StringComparer.Ordinal).OrderBy(d => d == Poe2CrowbellArena.RootDoor ? 0 : 1));
        Assert.False(Poe2CrowbellArena.OutIsOpen(sent, doors).Single(o => o.TypePath == Poe2CrowbellArena.RootDoor).Shut);
        int size = Poe2Monsters.Load(Path.Combine("data", "poe2", "monster-varieties.json"))[Act1BossScripts.Crowbell].ObjectSize;
        // How far from the cell his way there ends.
        double Short((int X, int Y) from, (int X, int Y) to)
        {
            var end = Poe2Pathfinder.Find(Poe2Pathfinder.Area.FromGrid(closed.Cells!, layout.Width, layout.Height), from, to, size, size, monster: true).End(from);
            return Math.Sqrt(Math.Pow(end.X - to.X, 2) + Math.Pow(end.Y - to.Y, 2));
        }
        // Whether two cells are joined at all, however long the way.
        bool Joined((int X, int Y) from, (int X, int Y) to)
        {
            var cells = closed.Cells!;
            var seen = new bool[cells.Length];
            var next = new Stack<int>([from.Y * layout.Width + from.X]);
            while (next.TryPop(out int i))
            {
                if (i < 0 || i >= cells.Length || seen[i] || cells[i] == 0) continue;
                seen[i] = true;
                foreach (int n in new[] { i - 1, i + 1, i - layout.Width, i + layout.Width }) next.Push(n);
            }
            return seen[to.Y * layout.Width + to.X];
        }
        // His run as the server sends it, from marker to marker: the legs without a way.
        string Blocked((int X, int Y) from, IReadOnlyList<(int X, int Y)> path, (int X, int Y) goal)
        {
            List<string> bad = [];
            var at = from;
            for (var to = path.Count == 0 ? goal : Poe2CrowbellArena.Start(path, from); ; to = Poe2CrowbellArena.Next(path, to, goal))
            {
                if (at != to && Short(at, to) is var left && left > (to == goal ? 3 : 11)) bad.Add($"{at} -> {to}: {left:0} short (cells {closed.Cells![at.Y * layout.Width + at.X]}, {closed.Cells![to.Y * layout.Width + to.X]}, open {layout.Cells![to.Y * layout.Width + to.X]})");
                at = to;
                if (to == goal) return string.Join("; ", bad);
            }
        }
        void Set(string gate, bool shut) { var d = doors.Single(d => d.Door == gate); if (shut) d.Shut(); else d.Open(); }

        var far = arena.FirstPath.MaxBy(m => Math.Abs(m.X - arena.SecondGate.X));
        Assert.False(Joined(arena.AtTheBell, far), "the second gate is no wall");
        Assert.False(Joined(arena.AtTheBell, arena.End), "the first gate is no wall");
        Set(Poe2CrowbellArena.Gate2, false);
        Assert.Equal("", Blocked(far, arena.FirstPath, arena.AtTheGate));
        Assert.Equal("", Blocked(arena.AtTheGate, [], arena.AtTheBell));
        Set(Poe2CrowbellArena.Gate1, false);
        Assert.Equal("", Blocked(arena.AtTheGate, arena.SecondPath, arena.End));
        Set(Poe2CrowbellArena.Gate2, true);
        Assert.True(Joined(arena.AtTheBell, arena.End), "the first gate does not open");
        Assert.False(Joined(arena.AtTheBell, far), "the second gate does not shut again");
    }
}
