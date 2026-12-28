using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>The way down to the Deserted Post on the generated levels of Plunder's Point: shut in play, opened by its
/// quest flag, and its packs on its own ground.</summary>
[Collection("Private campaign")]
public sealed class DesertedPostPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Its_flag_opens_the_way_down_and_it_leads_back_up(uint seed)
    {
        const string Flag = "Act4TreasureDestinationExpeditionEncounterDetonated";
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var area = Poe2Areas.ById("G4_13")!;
            var layout = ServerLevelsPoe2.From(bundles.Generate("G4_13", seed));
            var (exits, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            var walkable = layout.Walkable!;
            var ground = Poe2DesertedPost.Ground("G4_13", objects, walkable, layout.Width, layout.Height)!.Value;
            var down = Assert.Single(exits, e => e.OpenFlag == Flag);
            var up = Assert.Single(exits, e => e.InAreaTarget is not null && ground.Walkable(e.InAreaTarget.Value.X, e.InAreaTarget.Value.Y) == false && e != down);

            var beside = InstanceSessionPoe2.ExitTrigger(down.GridX, down.GridY, walkable);
            Assert.False(ground.Walkable(beside.X, beside.Y));
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: beside.X, GridY: beside.Y, Life: 100, Mana: 30), walkSpeed: 10, exits: exits,
                quests: Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)), area: area, walkable: walkable);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            session.Tick(0);
            double now = 1;
            void Take(AreaTransitionObjectPoe2 e)
            {
                session.Handle(Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{session.ExitId(exits.ToList().IndexOf(e)):X8}{e.GridX:X8}{e.GridY:X8}"), now);
                for (int i = 0; i < 40; i++) session.Tick(now += 0.1);
            }

            Take(down);
            Assert.Empty(session.InAreaTaken);                                   // shut
            var sent = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("SetQuestFlags", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(IEnumerable<string>)])!
                .Invoke(session, [new[] { Flag }])!).ToList();
            Assert.NotEmpty(sent);
            Take(down);
            var (_, below) = Assert.Single(session.InAreaTaken);
            Assert.True(ground.Walkable(below.X, below.Y), $"{below} is not in the Deserted Post");
            Take(up);
            Assert.Equal(2, session.InAreaTaken.Count);
            var above = session.InAreaTaken[1].To;
            Assert.False(ground.Walkable(above.X, above.Y));
            Assert.InRange(Math.Sqrt(Math.Pow(above.X - down.GridX, 2) + Math.Pow(above.Y - down.GridY, 2)), 0, 60);

            var placed = Poe2MonsterPacks.Place(Poe2MonsterPacks.Load(Stage(Poe2MonsterPacks.LaterPath))[Poe2DesertedPost.SubArea], ground.Walkable, layout.Width, layout.Height,
                ground.Cells, [(up.GridX, up.GridY)], new Random(1));
            Assert.NotEmpty(placed);
            Assert.All(placed, p => Assert.True(ground.Walkable(p.X, p.Y)));
            output.WriteLine($"seed {seed}: down {down.GridX}, {down.GridY} to {below}, up to {above}; {ground.Cells} cells, {placed.Count} monsters");
        }
        finally { Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }

    // The last room of a generated level: its point brings Farrow, who walks over open ground to his two places, and the flag is set.
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Farrow_is_summoned_and_ends_the_scene_on_a_generated_level(uint seed)
    {
        bool league = GameServer.Data.Terrain.Generation.Poe2Objects.LeagueObjectsOn;
        Program.UsePoe2LaterActs(bundles.Read);
        GameServer.Data.Terrain.Generation.Poe2Objects.LeagueObjectsOn = true;
        try
        {
            var area = Poe2Areas.ById("G4_13")!;
            var layout = ServerLevelsPoe2.From(bundles.Generate("G4_13", seed));
            var (_, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            var walkable = layout.Walkable!;
            foreach (string type in new[] { Poe2DesertedPost.Summon, Poe2DesertedPost.Verisium, Poe2DesertedPost.Well }) Assert.Single(objects, o => o.Type == type);
            var places = Poe2DesertedPost.FarrowPlaces(objects)!.Value;
            var point = objects.Single(o => o.Type == Poe2DesertedPost.Summon);
            foreach (var (from, to) in new[] { ((point.X, point.Y), places.First), (places.First, places.Second) })
                for (int k = 0; k <= 100; k++)
                    Assert.True(walkable(from.Item1 + (to.Item1 - from.Item1) * k / 100, from.Item2 + (to.Item2 - from.Item2) * k / 100), $"{from} to {to}: no ground at {k} %");

            var types = Poe2QuestObjects.Merge(Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath)).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase), Poe2QuestObjects.Load(LocalStage.Of(Poe2QuestObjects.DefaultPath)), desertedPost: true);
            var made = Poe2ServerObjects.InArea([.. objects.Where(o => Poe2DesertedPost.Types.Contains(o.Type)),
                .. Poe2QuestObjects.SummonedAllies(objects).Where(o => Poe2DesertedPost.Types.Contains(o.Type))], types, [], 53);
            Assert.Equal(4, made.Count);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: point.X, GridY: point.Y, Life: 100, Mana: 30), walkSpeed: 10, serverObjects: made,
                quests: Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)), area: area, walkable: walkable) { FarrowPlaces = places, QuestObjectsOn = true };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            session.Tick(0);
            uint id = (uint)(0x1001 + made.ToList().FindIndex(o => o.TypePath == Poe2DesertedPost.Summon));
            session.Handle(Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{id:X8}{point.X:X8}{point.Y:X8}"), 1);
            double done = 0;
            for (double t = 1; t < 60 && done == 0; t += 0.1)
            {
                session.Tick(t);
                if (session.QuestFlags.Contains(Poe2DesertedPost.VerisiumComplete)) done = t - 1;
            }
            Assert.InRange(done, 1, 40);
            Assert.Contains(Poe2DesertedPost.FarrowSummoned, session.QuestFlags);
            output.WriteLine($"seed {seed}: summoned at {point.X}, {point.Y}, places {places.First} and {places.Second}, flag after {done:0.0} s");
        }
        finally
        {
            GameServer.Data.Terrain.Generation.Poe2Objects.LeagueObjectsOn = league;
            Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        }
    }

    // Plunder's Point's detonator on a generated level: a whole chain from it over the island's ground.
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_explosives_reach_over_the_island(uint seed)
    {
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var area = Poe2Areas.ById("G4_13")!;
            var layout = ServerLevelsPoe2.From(bundles.Generate("G4_13", seed));
            var (_, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            var at = Assert.Single(objects, o => o.Type == Poe2Expedition.Detonator);
            var types = Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath));
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: at.X, GridY: at.Y, Life: 100, Mana: 30), walkSpeed: 10,
                serverObjects: [Poe2ServerObjects.Of(types[Poe2Expedition.Detonator], at.X, at.Y)],
                quests: Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)), area: area, walkable: layout.Walkable)
                { ExplosivesOn = true, ExplosiveObject = Poe2ServerObjects.Of(types[Poe2Expedition.Explosive], 0, 0) };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            // Each next one as far from the detonator as the ground and the client's reach allow, tried every ten degrees.
            (int X, int Y) end = (at.X, at.Y);
            for (int k = 0; k < Poe2Expedition.Explosives; k++)
            {
                var next = Enumerable.Range(0, 36).SelectMany(d => new[] { 170, 120, 70, 30 }.Select(r => (X: end.X + (int)(r * Math.Cos(d * Math.PI / 18)), Y: end.Y + (int)(r * Math.Sin(d * Math.PI / 18)))))
                    .Where(c => Poe2Expedition.CanPlace(session.Explosives, end, c, layout.Walkable)).OrderByDescending(c => Math.Pow(c.X - at.X, 2) + Math.Pow(c.Y - at.Y, 2)).ToList();
                Assert.NotEmpty(next);
                string Le(int v) => Convert.ToHexString(BitConverter.GetBytes(v));
                session.Handle(Convert.FromHexString("0310000001000B0000" + Le(next[0].X) + Le(next[0].Y) + "00"), k + 1);
                Assert.Equal(k + 1, session.Explosives.Count);
                end = next[0];
            }
            output.WriteLine($"seed {seed}: detonator {at.X}, {at.Y}; chain {string.Join(" ", session.Explosives)}");
        }
        finally { Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }

    // What the explosives dig up on a generated level: all of it on the island, each marker's monsters made from the data, and not in the
    // sub-area below.
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_island_has_its_buried_monsters_and_chests(uint seed)
    {
        bool on = Poe2Expedition.Enabled, extras = MonsterObjectPoe2.AllowNoDataExtras;
        Program.UsePoe2LaterActs(bundles.Read);
        // Game_POE2_BOSSES=1, as the server is played: the types of the Unearthed Soldier and the Black Scythe Arbalest have a Preload.
        (Poe2Expedition.Enabled, MonsterObjectPoe2.AllowNoDataExtras) = (true, true);
        try
        {
            var area = Poe2Areas.ById("G4_13")!;
            var layout = ServerLevelsPoe2.From(bundles.Generate("G4_13", seed));
            var (_, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            Assert.Single(objects, o => o.Type == Poe2Expedition.Wall);
            var targets = Program.Poe2BuriedTargets(area.Hash, seed, 1, objects, layout);
            Assert.Equal(targets, Program.Poe2BuriedTargets(area.Hash, seed, 1, objects, layout));
            Assert.Equal(Poe2Expedition.Buried.Sum(b => b.Count), targets.Count);
            var post = Poe2DesertedPost.Ground("G4_13", objects, layout.Walkable!, layout.Width, layout.Height)!.Value;
            Assert.All(targets, t => Assert.False(post.Walkable(t.X, t.Y)));
            var monsters = Program.Poe2BuriedMonsters("local-test", area.Hash, targets, layout, area.Level);
            for (int t = 0; t < targets.Count; t++)
                Assert.Equal(targets[t].Kind != Poe2Expedition.Kind.Chest, monsters.Any(m => m.Buried == t && m.Dormant));
            Assert.Equal(5, Program.Poe2BuriedChests(targets).Count());
            output.WriteLine($"seed {seed}: {string.Join(" ", targets.Select(t => $"{t.Kind} {t.X},{t.Y}"))}; {monsters.Count} monsters");
        }
        finally { (Poe2Expedition.Enabled, MonsterObjectPoe2.AllowNoDataExtras) = (on, extras); Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }
}
