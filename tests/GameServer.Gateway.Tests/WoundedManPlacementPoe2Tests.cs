using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>The Riverbank's wounded man on the generated levels of the installed 1.0 bundles, and his scene on the
/// extracted tables with every class.</summary>
[Collection("Private campaign")]
public sealed class WoundedManPlacementPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    /// <summary>His .ot's client ProximityTrigger radius.</summary>
    const int TriggerRadius = 90;

    static ServerObjectPoe2 Man(ServerLevelsPoe2.AreaData layout)
    {
        var types = Poe2QuestObjects.Merge(Poe2ServerObjects.Load(Stage(Poe2ServerObjects.DefaultPath)), Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath)));
        var notes = new List<string>();
        var made = Poe2ServerObjects.InArea([.. layout.QuestTiles.Where(o => o.Type == Poe2QuestObjects.WoundedMan)], types, notes);
        Assert.Empty(notes);
        return Assert.Single(made);
    }

    static string Stage(string path) => LocalStage.Of(path);

    static double Distance(Cell a, Cell b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // The cells reached on foot from a cell, a square of `closed` around a point shut.
    static bool[] Reached(ServerLevelsPoe2.AreaData layout, Cell from, Cell shut, int closed)
    {
        var walk = layout.Walkable!;
        var seen = new bool[layout.Width * layout.Height];
        var queue = new Queue<Cell>([from]);
        seen[from.Y * layout.Width + from.X] = true;
        while (queue.TryDequeue(out var c))
            foreach (var n in new Cell[] { (c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1) })
                if (walk(n.X, n.Y) && !seen[n.Y * layout.Width + n.X]
                    && Math.Max(Math.Abs(n.X - shut.X), Math.Abs(n.Y - shut.Y)) > closed)
                {
                    seen[n.Y * layout.Width + n.X] = true;
                    queue.Enqueue(n);
                }
        return seen;
    }

    [LocalWorldFact]
    public void He_sits_against_the_rock_between_the_start_and_the_first_barrier()
    {
        for (uint seed = 1; seed <= 50; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", seed));
            var man = Man(layout);
            Cell at = (man.GridX, man.GridY);
            Assert.Equal("Metadata/NPC/Four_Act1/intro_zombie_interact/IntroSettlerPeasant01Bloody.ao", man.Model);
            Assert.DoesNotContain(layout.Objects!, o => o.Type == Poe2QuestObjects.WoundedMan);

            var starts = layout.Points.Where(p => p.Name.StartsWith("default", StringComparison.Ordinal)
                && p.Room.EndsWith("/entrance_intro.arm", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, starts.Count);
            Assert.All(starts, p => Assert.True(Distance((p.X, p.Y), at) > TriggerRadius, $"seed {seed}: {p.Name}"));

            // Open ground before him, the rock behind him.
            var walk = layout.Walkable!;
            var front = Poe2WoundedMan.InteractionCell(man);
            var spot = Poe2WoundedMan.PlayerCell(man);
            Assert.True(walk(front.X, front.Y) && walk(spot.X, spot.Y), $"seed {seed}");
            Assert.True(Distance(front, spot) < 2);
            Assert.False(walk(2 * at.X - front.X, 2 * at.Y - front.Y), $"seed {seed}");

            // Reached from the start with the first barrier shut, which does shut the rest of the area off.
            var barrier = Assert.Single(layout.Objects!, o => o.Type.EndsWith("/TutorialBlocker1", StringComparison.Ordinal));
            var start = starts.Single(p => p.Name == "default1");
            var reached = Reached(layout, (start.X, start.Y), (barrier.X, barrier.Y), 40);
            Assert.True(reached[spot.Y * layout.Width + spot.X], $"seed {seed}");
            var boss = Assert.Single(layout.Points, p => p.Name == "mapboss");
            Assert.False(reached[boss.Y * layout.Width + boss.X], $"seed {seed}");
        }
    }

    // Game_POE2_INTRO_CLEAR (our choice, off by default): nothing before the first barrier or within reach of him, the
    // area's packs elsewhere; without it, some levels have monsters there.
    [LocalWorldFact]
    public void The_intro_switch_keeps_the_packs_away_from_him_and_the_start()
    {
        Assert.False(Poe2IntroClear.Enabled);
        var packs = Poe2MonsterPacks.Load(Stage(Poe2MonsterPacks.DefaultPath))["G1_1"];
        int nearWithout = 0;
        try
        {
            for (uint seed = 1; seed <= 20; seed++)
            {
                var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", seed));
                var walk = layout.Walkable!;
                var man = Man(layout);
                var barrier = Assert.Single(layout.Objects!, o => o.Type == Poe2IntroClear.FirstBarrier);
                var start = layout.Points.Single(p => p.Name == "default1" && p.Room.EndsWith("/entrance_intro.arm", StringComparison.OrdinalIgnoreCase));
                var reached = Reached(layout, (start.X, start.Y), (barrier.X, barrier.Y), Poe2IntroClear.BarrierCells);
                List<Poe2Areas.PlacedObject> Place(bool clear)
                {
                    Poe2IntroClear.Enabled = clear;
                    return Poe2MonsterPacks.Place(packs, walk, layout.Width, layout.Height, layout.Cells!.Count(c => c >= 1),
                        [(start.X, start.Y)], new Random((int)seed), null, null,
                        Poe2IntroClear.KeepOut([.. layout.Objects!, .. layout.QuestTiles], walk, layout.Width, layout.Height));
                }
                bool Near(Poe2Areas.PlacedObject m) => reached[m.Y * layout.Width + m.X]
                    || Distance((m.X, m.Y), (man.GridX, man.GridY)) <= Poe2IntroClear.ManCells;

                nearWithout += Place(false).Count(Near);
                var placed = Place(true);
                Assert.DoesNotContain(placed, Near);
                Assert.True(placed.Count >= Poe2MonsterPacks.MinimumPacks, $"seed {seed}: {placed.Count}");
            }
        }
        finally { Poe2IntroClear.Enabled = false; }
        Assert.True(nearWithout > 0);
    }

    [LocalWorldTheory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    public void Every_class_takes_its_first_weapon_from_him(byte classRow)
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", 1));
        var man = Man(layout);
        var items = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var weapon = Poe2Items.StartingWeapon(items, classRow)!;
        Assert.NotNull(weapon);
        var start = layout.Points.Single(p => p.Name == "default1" && p.Room.EndsWith("/entrance_intro.arm", StringComparison.OrdinalIgnoreCase));
        IReadOnlyList<string> flags = [];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(start.X, start.Y, 100, ClassRow: classRow), weapon: weapon, itemTypes: items,
            serverObjects: [man], walkable: layout.Walkable, quests: Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)),
            area: Poe2Areas.ById("G1_1"), onQuestFlags: f => flags = [.. f]);
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        Assert.Empty(s.Weapon1);

        byte[] Click(uint id, int x, int y) => Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{x:X8}{y:X8}");
        s.Handle(Click(s.ServerObjectId(0), man.GridX, man.GridY), 0);
        s.Tick(60);
        Assert.Equal(s.ServerObjectId(0), s.TalkingTo);
        s.Handle(Convert.FromHexString("00A10000"), 61);
        s.Handle(Convert.FromHexString("00A400"), 61.1);   // the end of his talk
        Assert.Contains("SamuelZombieAttackSeen", s.QuestFlags);
        Assert.DoesNotContain("SamuelDyingWords", s.QuestFlags);
        s.Tick(70);
        var (id, ground) = Assert.Single(s.GroundItems);
        Assert.Equal(weapon.Hash, ground.Item.TypeHash);
        s.Tick(71.3);
        Assert.Contains("SamuelDyingWords", s.QuestFlags);
        s.Handle(Click(id, ground.GridX, ground.GridY), 71.3);
        s.Tick(80);
        Assert.Equal(weapon.Hash, Assert.Single(s.MainInventory, e => e.Item.TypeHash == weapon.Hash).Item.TypeHash);
        Assert.DoesNotContain(Poe2WoundedMan.WeaponOwed, flags);
    }
}
