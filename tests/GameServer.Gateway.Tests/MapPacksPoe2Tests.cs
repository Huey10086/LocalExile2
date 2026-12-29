using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>The packs of the endgame maps on the generated levels of the installed 1.0 bundles.</summary>
[Collection("Private campaign")]
public sealed class MapPacksPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // Where the game lists no boss, the rares or all monsters complete the map: every pack member must stand where the player comes.
    [LocalWorldTheory]
    [InParts(3)]
    public void The_packs_of_a_map_without_a_boss_stand_where_the_player_comes(int part, int parts)
    {
        Program.UsePoe2Endgame(bundles.Read);
        try
        {
            var rules = Poe2Endgame.Rules!;
            var packs = Poe2MonsterPacks.Load(LocalStage.Of(Poe2MonsterPacks.EndgamePath));
            var maps = rules.Maps.Select(m => m.Area).Where(a => rules.BossesOf(a).Count == 0 && packs.ContainsKey(a)).ToList();
            Assert.NotEmpty(maps);
            List<string> wrong = [], cutOff = [];
            foreach (var (id, seed) in InPartsAttribute.Of(maps.SelectMany(m => new uint[] { 1, 2, 3 }.Select(n => (Id: m, Seed: n))), part, parts))
                {
                    ServerLevelsPoe2.AreaData layout;
                    try { layout = ServerLevelsPoe2.From(bundles.Generate(id, seed)); }
                    catch (Exception e) { output.WriteLine($"{id} {seed}: not generated ({e.GetType().Name}: {e.Message})"); continue; }
                    ushort hash = Poe2Areas.ById(id)!.Hash;
                    var (exits, objects) = Program.Poe2Layout("local-test", hash, seed, layout);
                    var walkable = layout.Walkable!;
                    var spawn = Program.Poe2Spawn("local-test", 0, hash, exits, objects, walkable, layout.Points);
                    var reached = Reached(layout, [spawn, .. exits.Select(e => e.InAreaTarget).OfType<Cell>()]);
                    int cells = layout.Cells!.Count(c => c >= 1), found = reached.Count(r => r);
                    // How many members of five rolls stand elsewhere: as any area places its packs, and as a waystone's map does.
                    (int All, int Outside) Roll(Poe2Waystones.MapRun? run)
                    {
                        var placed = Enumerable.Range(0, 5).SelectMany(roll =>
                            Program.Poe2AreaPacks(packs[id], layout, spawn, exits, run, new Random(roll))).ToList();
                        return (placed.Count, placed.Count(o => !reached[o.Y * layout.Width + o.X]));
                    }
                    var (before, after) = (Roll(null), Roll(Poe2Waystones.Run(1, [])));
                    string line = $"{id} {seed}: {found} of {cells} cells reached from {spawn}, {before.Outside} of {before.All} members outside, now {after.Outside} of {after.All}";
                    output.WriteLine(line);
                    if (before.Outside > 0) cutOff.Add(line);
                    if (after.Outside > 0 || after.All == 0) wrong.Add(line);
                }
            Assert.True(wrong.Count == 0, string.Join(" | ", wrong));
            if (InPartsAttribute.Together(nameof(The_packs_of_a_map_without_a_boss_stand_where_the_player_comes), part, parts, cutOff.Count) is { } all) Assert.True(all[0] > 0);   // MapVaalVillage's seed 2 on build 27491293; none left: the fixed seeds no longer show the case
        }
        finally
        {
            Poe2Areas.ServeEndgame([]);
            Poe2Endgame.Reset();
            (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        }
    }

    // The cells reached on foot from the walkable cell nearest to each start.
    static bool[] Reached(ServerLevelsPoe2.AreaData layout, IEnumerable<Cell> starts)
    {
        var walk = layout.Walkable!;
        var seen = new bool[layout.Width * layout.Height];
        var queue = new Queue<Cell>();
        void Visit(int x, int y)
        {
            if (!walk(x, y) || seen[y * layout.Width + x]) return;
            seen[y * layout.Width + x] = true;
            queue.Enqueue((x, y));
        }
        foreach (var start in starts)
        {
            var (x, y) = InstanceSessionPoe2.ExitTrigger(start.X, start.Y, walk);
            Visit(x, y);
        }
        while (queue.TryDequeue(out var c)) { Visit(c.X + 1, c.Y); Visit(c.X - 1, c.Y); Visit(c.X, c.Y + 1); Visit(c.X, c.Y - 1); }
        return seen;
    }
}
