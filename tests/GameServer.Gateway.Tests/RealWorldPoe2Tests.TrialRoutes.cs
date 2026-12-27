using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [Fact]
    public void Chaos_trial_fills_only_missing_walkable_links_on_generated_levels()
    {
        var prior = Poe2Areas.LaterActs.ToArray();
        var wetlands = new Poe2Areas.Area(Poe2ChaosTrial.Wetlands, 0x9501, 38, [Poe2ChaosTrial.Airlock, "G1_town"], Act: 3);
        var lobby = new Poe2Areas.Area(Poe2ChaosTrial.Airlock, 0x9502, 38, [wetlands.Id, Poe2ChaosTrial.Arena, Poe2ChaosTrial.Arena], Act: 3);
        var arena = new Poe2Areas.Area(Poe2ChaosTrial.Arena, 0x9503, 38, [lobby.Id], Act: 3);
        try
        {
            Poe2Areas.ServeLaterActs([wetlands, lobby, arena]);
            var cells = Enumerable.Repeat((byte)1, 64).ToArray();
            var layout = new ServerLevelsPoe2.AreaData("generated", cells, 64, 1, [], new Dictionary<string, int>())
            {
                Points = [new("entrance1", 8, 0, 0, "start"), new("entrance3", 48, 0, 0, "end"),
                    new("entrance2", 26, 0, 0, "end")]
            };
            var approach = layout with
            {
                Points = [new("entrance", 8, 0, 0, "start"), new("entrance2", 48, 0, 0, "end")],
                RoomDestinations = new Dictionary<string, string> { ["start"] = lobby.Id }
            };
            Assert.Equal(lobby.Hash, Assert.Single(Program.TrialExits(wetlands, approach, [])).DestinationHash16);
            var gates = Program.TrialExits(lobby, layout, []);
            Assert.Equal(wetlands.Hash, Assert.Single(gates, g => g.GridX == 8).DestinationHash16);
            Assert.Equal(arena.Hash, Assert.Single(gates, g => g.GridX == 48).DestinationHash16);
            Assert.Equal(gates, Program.TrialExits(lobby, layout, gates));
            Assert.Empty(Program.TrialExits(lobby, layout with { Source = "capture" }, []));
            cells[48] = 0;
            Assert.Equal(arena.Hash, Assert.Single(Program.TrialExits(lobby, layout, []), g => g.GridX == 26).DestinationHash16);
            cells[26] = 0;
            Assert.Equal(wetlands.Hash, Assert.Single(Program.TrialExits(lobby, layout, [])).DestinationHash16);
        }
        finally { Poe2Areas.ServeLaterActs(prior); }
    }

    [LocalWorldFact]
    public void First_trial_relic_and_both_lobby_doors_require_the_carried_quest_key()
    {
        using var manifest = OpenStage(out string stage);
        var areas = Poe2Campaign.Load(bundles.Read).Areas;
        var prior = Poe2Areas.LaterActs.ToArray();
        bool before = MonsterObjectPoe2.AllowNoDataExtras;
        Program.IncludeTrialAreas(areas, bundles.Read);
        try
        {
            Poe2Areas.ServeLaterActs(areas);
            var home = Poe2Areas.ById("G2_13")!;
            var foyer = Poe2Areas.ById("Sanctum_1_Foyer_1")!;
            var floor = Poe2Areas.ById("Sanctum_1")!;
            var items = Poe2Items.Load(Path.Combine(stage, Poe2Items.DefaultPath));
            var quests = Poe2Quests.Load(Path.Combine(stage, Poe2Quests.DefaultPath));
            var tree = Poe2PassiveTree.Load(Path.Combine(stage, Poe2PassiveTree.DefaultPath));
            var types = Poe2QuestObjects.Load(Path.Combine(stage, Poe2QuestObjects.DefaultPath));
            var key = items["Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest"];
            string held = quests.QuestItemOf(key.Id)!.Held;
            var layout = ServerLevelsPoe2.From(bundles.Generate(home.Id, 1));
            var devices = Poe2ServerObjects.InArea([.. layout.Objects!, .. layout.QuestTiles], types, []);
            var chamber = ServerLevelsPoe2.From(bundles.Generate(foyer.Id, 1));
            var exits = Program.TrialExits(foyer, chamber, []);
            var door = Assert.Single(exits, e => e.DestinationHash16 == floor.Hash);
            Assert.Contains(exits, e => e.DestinationHash16 == home.Hash);

            var airlock = Poe2Areas.ById(Poe2ChaosTrial.Airlock)!;
            var temple = Poe2Areas.ById(Poe2ChaosTrial.Arena)!;
            var lobby = ServerLevelsPoe2.From(bundles.Generate(airlock.Id, 1));
            var gates = Program.TrialExits(airlock, lobby, []);
            var gate = Assert.Single(gates, e => e.DestinationHash16 == temple.Hash);
            var startPoint = lobby.Points.First(p => p.Name == "default");
            var arrival = Poe2Areas.Arrival(Poe2Areas.ById(Poe2ChaosTrial.Wetlands)!.Hash, gates, lobby.Objects!, lobby.Walkable);
            Assert.NotNull(arrival);
            foreach (var origin in new[] { (startPoint.X, startPoint.Y), arrival.Value })
            foreach (bool carrying in new[] { false, true })
            {
                var token = items[Poe2ChaosTrial.Key];
                var s = new Session(new PlayerObjectPoe2(origin.X, origin.Y, Life: 300, Mana: 90, ClassRow: 1),
                    area: airlock, exits: gates, walkSpeed: 30, walkable: lobby.Walkable,
                    itemTypes: items, items: carrying ? [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, token.Hash, 1)] : [],
                    quests: quests, questFlags: [Poe2ChaosTrial.Held])
                {
                    TrialRoutesOn = true, LaterActsTravel = true,
                    WalkArea = Poe2Pathfinder.Area.FromGrid(lobby.Cells!, lobby.Width, lobby.Height)
                };
                s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
                s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                Interact(s, s.ExitId(gates.ToList().IndexOf(gate)));
                if (carrying) Assert.True(temple.Hash == s.LeavingTo, $"Could not enter from {origin} via {gate.GridX},{gate.GridY}");
                else Assert.Null(s.LeavingTo);
            }

            foreach (bool carrying in new[] { false, true })
            foreach (bool introduced in new[] { false, true })
            {
                HashSet<string> flags = [held, "SanctumKeyHeldBefore"];
                if (introduced) flags.Add("A2AscendancyQuestBegun");
                var suffix = introduced ? "/SanctumRelicDevice" : "/SanctumRelicDeviceDummy";
                var shrine = Session.PrepareRelicDevice(Assert.Single(devices, x => x.TypePath.EndsWith(suffix)), flags).ForFlags(flags);
                Assert.Equal(1, shrine.State(introduced ? "enabletargetable" : "interactable"));
                var saved = carrying ? new SavedItem[] { new(InstanceInventoriesPoe2.InventoryId(0), 0, 0, key.Hash, 1) } : [];
                var s = Enter(home, shrine.GridX, shrine.GridY, [shrine], []);
                Interact(s, s.ServerObjectId(0));
                if (!carrying)
                {
                    Assert.Null(s.LeavingTo);
                    Assert.DoesNotContain("QuestSanctumInProgress", flags);
                    continue;
                }
                Assert.Equal(foyer.Hash, s.LeavingTo);
                Assert.Contains("QuestSanctumInProgress", flags);
                var start = chamber.Points.First(p => p.Name == "default");
                var middle = Enter(foyer, start.X, start.Y, [], [.. exits], chamber);
                Interact(middle, middle.ExitId(exits.ToList().IndexOf(door)));
                Assert.Equal(floor.Hash, middle.LeavingTo);
                Assert.Contains("SanctumFirstAreaEntered", flags);
                Assert.Contains("QuestSanctumInProgress", flags);
                Assert.Single(middle.MainInventory);
                Assert.DoesNotContain("AscendancyPoints1", flags);

                Session Enter(Poe2Areas.Area area, int x, int y, ServerObjectPoe2[] objects, AreaTransitionObjectPoe2[] transitions,
                    ServerLevelsPoe2.AreaData? grid = null)
                {
                    var session = new Session(new PlayerObjectPoe2(x, y, Life: 300, Mana: 90, ClassRow: 1),
                        walkSpeed: 30, walkable: grid?.Walkable, area: area, serverObjects: objects, exits: transitions, itemTypes: items, items: saved, quests: quests,
                        questFlags: flags, onQuestFlags: next => flags = [.. next]) {
                        TrialRoutesOn = true, LaterActsTravel = true,
                        WalkArea = grid is null ? null : Poe2Pathfinder.Area.FromGrid(grid.Cells!, grid.Width, grid.Height)
                    };
                    session.SetUpPassiveRules(tree, rules: true, ascendancy: true);
                    session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                    return session;
                }
            }
            var arena = Poe2TrialTerrain.Generate(new TerrainCache(bundles.Read), bundles.Read, floor.Id, 1);
            var route = Poe2TrialTerrain.FirstFloor(arena);
            var floorExits = Program.TrialExits(floor, ServerLevelsPoe2.From(arena) with { Sekhemas = route }, []);
            Assert.Equal(home.Hash, Assert.Single(floorExits).DestinationHash16);
            var monsters = Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.LaterPath));
            var levels = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
            MonsterObjectPoe2.AllowNoDataExtras = true; // the Gateway requires Game_POE2_BOSSES=1 for trials
            var boss = Assert.Single(Poe2Monsters.InArea(Program.SekhemasBossPlacement(route), monsters, floor.Level, levels, []));
            Assert.Equal(Session.SekhemasBossSlot, boss.Placement);
            Assert.Equal(Session.SekhemasBoss, boss.VarietyId);
            Assert.True(boss.Object.Life > 0);
        }
        finally
        {
            MonsterObjectPoe2.AllowNoDataExtras = before;
            Poe2Areas.ServeLaterActs(prior);
        }

        static void Interact(Session s, uint id)
        {
            s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}000000D2000000C8"), 0.05);
            s.Handle(Convert.FromHexString("01AC00"), 0.1);
            for (double t = 0.15; t < 16 && s.LeavingTo is null; t += 0.033) s.Tick(t);
        }
    }
}
