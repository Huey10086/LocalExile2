using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The generated levels of the Hunting Grounds place the waiting spirit, the server serves it, and its three monsters stand ready (Agents/docs/poe2-tormented-spirits.md).</summary>
[Collection("Private campaign")]
public sealed class TormentedSpiritPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // On a level's real ground: she goes where the spirit was two seconds ago, and he runs behind her round what stands in the way.
    [LocalWorldTheory]
    [InlineData(1u)]
    public void Delwyn_keeps_up_with_her_on_the_real_ground(uint seed)
    {
        var level = bundles.GenerateConquerors("G1_11", seed);
        var layout = ServerLevelsPoe2.From(level);
        var open = layout.Walkable!;
        var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_11")!.Hash, seed, layout);
        var served = Poe2ServerObjects.InArea(objects, Poe2ServerObjects.Load(Path.Combine("data", "poe2", "server-objects.json")), []);
        var kinds = Poe2Monsters.Load(Path.Combine("data", "poe2", "monster-varieties.json"));
        var stats = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        // Something for it to run to: a monster every 40 cells of reachable ground up to 300 cells away, the farthest one rare.
        var place = Program.Poe2SpiritPlace(objects)!.Value;
        double Far((int X, int Y) c) => Math.Sqrt(Math.Pow(c.X - place.X, 2) + Math.Pow(c.Y - place.Y, 2));
        List<(int X, int Y)> spots = [];
        for (int x = place.X - 300; x <= place.X + 300; x += 40)
            for (int y = place.Y - 300; y <= place.Y + 300; y += 40)
                if (Far((x, y)) is > 60 and < 300 && open(x, y) && GridPath.Route(open, place, (x, y), 2, 400_000) is [.., var end] && Math.Abs(end.X - x) + Math.Abs(end.Y - y) <= 4) spots.Add((x, y));
        Assert.True(spots.Count > 10, $"{spots.Count} places");
        spots = [.. spots.OrderBy(Far)];
        string plain = kinds.Keys.First(k => k.EndsWith("BrambleMonkey1", StringComparison.Ordinal));
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;     // Game_POE2_BOSSES=1, as the server is played
            List<Poe2Monster> monsters = [.. spots.Select((c, n) => new Poe2Monster(plain, 1, 10, new MonsterObjectPoe2(c.X, c.Y, 1000, MonsterObjectPoe2.BaseComponents)
                { Rarity = n == spots.Count - 1 ? MonsterRarity.Rare : MonsterRarity.Normal }, kinds[plain] with { MaxAgroRange = 1, MinAgroRange = 1 }, stats, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1))),
                .. Program.Poe2SpiritMonsters("local-test", "G1_11", objects, 10)];
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: place.X, GridY: place.Y, Life: 50_000), monsters: monsters, random: new Random(1), questFlags: [InstanceSessionPoe2.HuntBegins],
                serverObjects: served, walkable: open)
            {
                AnimationClips = Poe2AnimationClips.Load(Path.Combine("data", "poe2", "animation-clips.json")), Buffs = Poe2Buffs.Load(Path.Combine("data", "poe2", "buffs.json")), SpiritPlace = place,
            };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            Queue<(int X, int Y)> trail = [];
            List<double> behind = [];
            int blocked = 0;
            double ran = 0;
            (int X, int Y)? last = null;
            for (double t = 0; t < 45; t += 0.05)
            {
                foreach (var _ in s.Tick(t)) { }
                if (s.SpiritMonster >= 0 && s.SpiritHost is null) trail.Enqueue(s.MonsterCell(s.SpiritMonster, t));
                if (trail.Count > 40) { var to = trail.Dequeue(); s.Walk.SetCell(to.X, to.Y, t); }
                if (s.DelwynAt(t) is not { } he) continue;
                var her = s.Walk.Cell(t);
                if (!open(he.X, he.Y)) blocked++;
                if (last is { } was) ran += Math.Sqrt(Math.Pow(he.X - was.X, 2) + Math.Pow(he.Y - was.Y, 2));
                last = he;
                if (t > 8) behind.Add(Math.Sqrt(Math.Pow(he.X - her.X, 2) + Math.Pow(he.Y - her.Y, 2)));
            }
            behind.Sort();
            Assert.True(behind.Count > 300 && ran > 200 && behind[behind.Count / 2] < 35 && behind[^1] < 125 && blocked <= behind.Count / 50,
                $"{behind.Count} looks, ran {ran:F0}, middle {behind.ElementAtOrDefault(behind.Count / 2):F0}, most {behind.LastOrDefault():F0} cells behind, {blocked} on closed ground");
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
    }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_hunting_grounds_have_it(uint seed)
    {
        Program.UsePoe2LaterActs(bundles.Read);
        var area = Poe2Areas.ById("G1_11")!;
        var (_, objects) = Program.Poe2Layout("local-test", area.Hash, seed, ServerLevelsPoe2.From(bundles.Generate("G1_11", seed)));
        var place = Program.Poe2SpiritPlace(objects);
        Assert.NotNull(place);
        var types = Poe2ServerObjects.Load(Path.Combine("data", "poe2", "server-objects.json"));
        Assert.Contains(Poe2ServerObjects.InArea(objects, types, []), o => o.TypePath == InstanceSessionPoe2.SpiritWaits);
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        IReadOnlyList<Poe2Monster> monsters;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;     // Game_POE2_BOSSES=1, as the server is played
            monsters = Program.Poe2SpiritMonsters("local-test", "G1_11", objects, 10);
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
        Assert.Equal([InstanceSessionPoe2.SpiritFlees, InstanceSessionPoe2.SpiritHelper, InstanceSessionPoe2.SpiritStag], monsters.Select(m => m.VarietyId));
        Assert.All(monsters, m => Assert.True(m.Dormant));
    }
}
