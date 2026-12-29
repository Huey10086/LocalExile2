using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void ChaosTrial_layout_and_key_produce_one_live_boss_and_two_dormant_bosses()
    {
        bool before = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true; // same as Game_POE2_BOSSES=1
            CheckChaosLayout();
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = before; }
    }

    private void CheckChaosLayout()
    {
        using var manifest = OpenStage(out var stage);
        var bosses = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
        var varieties = Poe2Monsters.WithLater(Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath)),
            Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.LaterPath)));
        var levels = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var tree = Poe2PassiveTree.Load(Path.Combine(stage, Poe2PassiveTree.DefaultPath));
        var quests = Poe2Quests.Load(Path.Combine(stage, Poe2Quests.DefaultPath));
        var chests = Poe2Chests.Load(Path.Combine(stage, Poe2Chests.DefaultPath));
        Assert.True(types.ContainsKey(Poe2Crafting.VaalOrb));
        foreach (var flag in new[] { Poe2ChaosRooms.Claimable, Poe2ChaosRooms.Taken, Poe2ChaosRooms.OrbTaken,
            "UltimatumEncounterSurvive", "UltimatumEncounterCollect" }) Assert.NotNull(quests.FlagRow(flag));
        Assert.Contains(bosses.InArea(Trial.Wetlands), b => b.Id == Trial.Chimera);
        Assert.Equal(Trial.Consumed, quests.QuestItemOf(Trial.Key)?.Used);
        foreach (uint seed in new uint[] { 1, 2 })
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(Trial.Arena, seed));
            var entry = Assert.Single(layout.Points, p => p.Name == "entrance1");
            var notes = new List<string>();
            var rooms = Assert.IsType<Poe2ChaosRooms>(Program.ChaosExpeditionRooms(layout, chests));
            Assert.NotEmpty(rooms.Chest.Blob());
            Assert.True(rooms.Chest.NoLoot);
            Assert.True(layout.Walkable!(rooms.RewardLanding.X, rooms.RewardLanding.Y));
            for (int wave = 0; wave < 4; wave++)
            {
                var cell = rooms.Landing(wave);
                Assert.True(layout.Walkable!(cell.X, cell.Y));
            }
            var guards = Program.ChaosRoomGuards(rooms, 38, varieties, levels, notes);
            Assert.Equal(15, guards.Count);
            Assert.All(guards, guard =>
            {
                Assert.True(layout.Walkable!(guard.Object.GridX, guard.Object.GridY));
                Assert.NotNull(guard.Attack);
                Assert.NotEmpty(guard.Object.Blob());
            });
            Assert.Null(Program.ChaosExpeditionRooms(layout with { Objects = [] }, chests));
            var roster = Program.ChaosTrialRoster(layout, 38, bosses, varieties, levels, notes);
            Assert.Empty(notes);
            Assert.Equal(3, roster.Count);
            Assert.All(roster, m =>
            {
                Assert.True(m.Dormant);
                Assert.True(layout.Walkable!(m.Object.GridX, m.Object.GridY));
                Assert.True(m.Object.Life > 0);
                var boss = Assert.Single(bosses.InArea(Trial.Arena), b => b.Id == m.VarietyId);
                var skills = Poe2Bosses.SkillsFor(boss, m.Level, m.Attack);
                Assert.NotEmpty(skills);
                Assert.NotEmpty((m.Object with { Skills = skills }).Blob());
            });
            InstanceSessionPoe2 NewSession(bool challenges) => new(new PlayerObjectPoe2(entry.X, entry.Y, Life: 500, Mana: 100, ClassRow: 1),
                area: new Poe2Areas.Area(Trial.Arena, 110, 38, [], Act: 3), monsters: roster,
                quests: quests, itemTypes: types, questFlags: [Trial.Held],
                items: [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, types[Trial.Key].Hash, 1)], trialMode: TrialModePoe2.Encounter)
                { TrialChallengesOn = challenges, LaterActsTravel = true, BossTable = bosses };
            var s = NewSession(false);
            s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
            s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            Assert.Contains(Trial.Running, s.QuestFlags);
            Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
            Assert.Equal(0, s.AscendancyPoints);
            Assert.True(s.MonsterLife(0) > 0);
            Assert.True(s.IsDormant(1) && s.IsDormant(2));
            s = NewSession(true);
            s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
            s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            Assert.True(s.IsDormant(0) && s.IsDormant(1) && s.IsDormant(2));
            static byte[] Chat(string text) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(text).U8(0).ToArray();
            s.Handle(Chat("/chaos 3"), 0.1);
            Assert.True(s.MonsterLife(0) > 0 && s.IsDormant(1) && s.IsDormant(2));
            s.Handle(Chat("/chaos abandon"), 0.2);
            Assert.True(s.IsDormant(0) && s.IsDormant(1) && s.IsDormant(2));
            Assert.DoesNotContain(Trial.Running, s.QuestFlags);
            Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
            Assert.Single(s.MainInventory);
            output.WriteLine($"Chaos trial seed {seed}, start {entry.X},{entry.Y}, bosses {roster[0].Object.GridX},{roster[0].Object.GridY}");
        }
    }
}
