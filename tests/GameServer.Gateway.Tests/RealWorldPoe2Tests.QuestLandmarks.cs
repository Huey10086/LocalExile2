using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void SingingCavernsAndLibraryHaveTheirOwnRecoverableQuestChests()
    {
        using var manifest = OpenStage(out string stage);
        bool old = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            var varieties = Poe2Monsters.WithLater(Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath)),
                Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.LaterPath)));
            var levels = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
            var chests = Poe2Chests.Load(Path.Combine(stage, Poe2Chests.DefaultPath));
            var quests = Poe2Quests.Load(Path.Combine(stage, Poe2Quests.DefaultPath));
            foreach (var (area, placement, drop) in new[]
            {
                ("G4_3_2", Poe2QuestObjects.SirenShell, Poe2QuestObjects.SirenPearl),
                ("G5_13", Poe2QuestObjects.CradleLibrary, Poe2QuestObjects.CradleScroll),
            })
            {
                var layout = ServerLevelsPoe2.From(bundles.Generate(area, 1));
                var points = Program.Poe2QuestChestPlaces(layout).ToList();
                var marker = Assert.Single(Poe2QuestObjects.ChestsIn(points), o => o.Type == placement);
                var template = chests.Types[Poe2QuestObjects.ChestTemplate(placement)];
                Assert.True(Poe2Chests.Writable(template));
                ChestObjectPoe2 Make(params string[] flags) => Poe2QuestObjects.ChestOf(template, marker.X, marker.Y, marker.Rotation,
                    flags.ToHashSet(), new Random(1), placement);
                Assert.Equal(drop, Make().QuestDrop);
                Assert.False(Make().Opened);
                Assert.NotEmpty(Make().Blob());
                var quest = quests.QuestItemOf(drop)!;
                Assert.True(Make(quest.Held).Opened);
                Assert.True(Make(quest.Used!).Opened);
                var guards = Program.Poe2SirenGuards(points, 46, [], varieties, levels).ToList();
                if (area == "G5_13") Assert.Empty(guards);
                else
                {
                    Assert.NotEmpty(guards);
                    Assert.All(guards, m => Assert.True(m.SirenAmbusher && m.Dormant && m.Object.Life > 0));
                }
            }
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = old; }
    }
}
