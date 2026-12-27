using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed class CampaignRoomLinksTests
{
    static readonly Poe2Areas.Area Dream = new("G6_2", 178, 61, ["G6_1", "G6_1"], Act: 6);
    const string Exit = "Metadata/Terrain/Gallows/Act6/6_2/Objects/BossExitTeleport";

    static ServerLevelsPoe2.AreaData Floor() =>
        new("generated", Enumerable.Repeat((byte)5, 512 * 512).ToArray(), 512, 512, [], new Dictionary<string, int>())
        {
            Teleports = [new(Exit, null, "arena", 300, 300, 0, 2, false, "LeaveDream", null, 400, 400, "exit", null)]
        };

    [Theory]
    [InlineData(null, false)]
    [InlineData("DoryaniNightmareBossKilled", false)]
    [InlineData("AsalasNightmareBossKilled", true)]
    public void A_returning_character_needs_this_dreams_kill_to_use_its_exit(string? flag, bool allowed)
    {
        var floor = Floor();
        var gate = Assert.Single(Program.CampaignRoomLinks(Dream, floor, [], []));
        var s = new InstanceSessionPoe2(new(250, 300, 100), area: Dream, exits: [gate], walkable: floor.Walkable,
            questFlags: flag == null ? [] : [flag]) { WalkArea = Poe2Pathfinder.Area.FromGrid(floor.Cells!, 512, 512) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        s.Tick(0);
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}0000012C0000012C"), 0.05);
        for (int i = 1; i <= 50; i++) s.Tick(i / 10.0);
        Assert.Null(s.LeavingTo);
        if (allowed) Assert.Equal((400, 400), Assert.Single(s.InAreaTaken).To);
        else
        {
            Assert.Empty(s.InAreaTaken);
            Assert.InRange(Math.Abs(s.Walk.Cell(5).X - 300), 0, InstanceSessionPoe2.ExitReach);
        }
    }

    [Fact]
    public void Time_portal_visits_are_saved_only_after_a_valid_crossing()
    {
        var town = new Poe2Areas.Area("G3_town", 333, 40, [], Town: true, Act: 3);
        const string path = "Metadata/Terrain/Gallows/Act3/3_12/Objects/";
        var layout = Floor() with
        {
            Teleports = [],
            Points = [new("telepad", 300, 300, 0, "present"), new("telepad", 400, 400, 0, "past")],
            Objects = [new(path + "TimePortal", null, "present", 302, 301, 0), new(path + "TimePortalPast", null, "past", 402, 401, 0)],
            RouteNodes = new Dictionary<string, IReadOnlyList<string>>
            {
                ["present"] = ["teleport1-G3TownTimePortal", "telepad2"], ["past"] = ["telepad1", "teleport2-G3TownTimePortal"]
            }
        };
        var exits = Program.CampaignRoomLinks(town, layout, [], []);
        Assert.Equal(2, exits.Count);
        foreach (var seen in new[] { false, true })
        {
            int saved = 0;
            var s = new InstanceSessionPoe2(new(250, 300, 100), area: town, exits: exits, walkable: layout.Walkable,
                questFlags: seen ? ["TimePortalSeen"] : [], onQuestFlags: flags => { if (flags.Contains("TimePortalEntered")) saved++; })
                { WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells!, 512, 512) };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            s.Tick(0);
            s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}0000012C0000012C"), 0.05);
            for (int i = 1; i <= 50; i++) s.Tick(i / 10.0);
            Assert.Equal(seen, s.QuestFlags.Contains("TimePortalEntered"));
            Assert.Equal(seen ? 1 : 0, saved);
            if (!seen) continue;
            Assert.Equal((400, 400), Assert.Single(s.InAreaTaken).To);
            s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(1):X8}0000019000000190"), 6);
            for (int i = 61; i <= 80; i++) s.Tick(i / 10.0);
            Assert.Equal((300, 300), s.InAreaTaken.Last().To);
            Assert.Equal(1, saved);
        }
    }

    [Fact]
    public void Dream_travel_rejects_wrong_area_disabled_or_blocked_links_and_duplicates()
    {
        var layout = Floor();
        var t = Assert.Single(layout.Teleports);
        Assert.Empty(Program.CampaignRoomLinks(Dream with { Id = "G6_3" }, layout, [], []));
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { Source = "capture" }, [], []));
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { Teleports = [t with { Disabled = true }] }, [], []));
        Assert.Single(Program.CampaignRoomLinks(Dream, layout with { Teleports = [t, t] }, [], []));
        layout.Cells![t.ToY * layout.Width + t.ToX] = 0;
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout, [], []));
    }

    [Fact]
    public void A_stair_needs_both_room_labels_and_an_unambiguous_pad_on_each_side()
    {
        const string animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate";
        var layout = Floor() with
        {
            Teleports = [],
            Points = [new("telepad", 80, 40, 0, "a"), new("telepad", 160, 260, 0, "b")],
            Objects = [new(animate, null, "a", 72, 40, 0), new(animate, null, "b", 140, 260, 0)],
            RouteNodes = new Dictionary<string, IReadOnlyList<string>>
            {
                ["a"] = ["teleport3", "telepad4"], ["b"] = ["telepad3", "teleport4"]
            }
        };
        var links = Program.CampaignRoomLinks(Dream, layout, [], []);
        Assert.Equal(2, links.Count);
        Assert.Equal((160, 260), links[0].InAreaTarget);
        Assert.Equal((80, 40), links[1].InAreaTarget);
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { Points = [layout.Points[0]] }, [], []));
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { Points = [.. layout.Points, layout.Points[0]] }, [], []));
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { Objects = [layout.Objects![0]] }, [], []));
        Assert.Empty(Program.CampaignRoomLinks(Dream, layout with { RouteNodes = new Dictionary<string, IReadOnlyList<string>>() }, [], []));
    }
}

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldTheory]
    [InlineData("G2_3", 2, 2)]
    [InlineData("G3_12", 1, 4)]
    [InlineData("G3_town", 4, 2)]
    [InlineData("G4_13", 1, 2)]
    [InlineData("G5_1", 1, 0)]
    [InlineData("G6_2", 2, 6)]
    [InlineData("G6_3", 2, 2)]
    [InlineData("G6_4", 2, 3)]
    public async Task Campaign_room_links_reach_every_enabled_exit_after_progression(string id, int gates, int links)
    {
        using var manifest = OpenStage(out string stage);
        var previous = (Areas: Poe2Areas.LaterActs.ToArray(), Poe2Travel.Current, Poe2Travel.Enabled);
        try
        {
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            var levels = Levels(stage);
            var area = Poe2Areas.ById(id)!;
            foreach (var seed in new uint[] { 1, 2 })
            {
                var layout = await levels.Load(id, seed);
                Assert.Equal("generated", layout.Source);
                var (raw, objects) = Program.Poe2Layout("links", area.Hash, seed, layout);
                var exits = Program.CompleteCampaignExits(area, layout, raw, []);
                Assert.Equal(gates, exits.Count(e => e.InAreaTarget is null));
                Assert.Equal(links, exits.Count(e => e.InAreaTarget is not null));
                if (area.Town) Assert.Equal(Enumerable.Range(0, exits.Count), exits.Select(e => e.Index!.Value));
                if (id == "G4_13")
                {
                    var enter = Assert.Single(exits, e => e.VisitFlag == "Act4PlundersPointExpeditionDungeonEntered");
                    Assert.Contains("Act4PlundersPointExpeditionComplete", enter.RequiresAnyFlag);
                }
                if (id == "G5_1")
                    Assert.Equal("G5_town", Poe2Areas.ByHash(Assert.Single(exits).DestinationHash16)?.Id);
                var spawn = Program.Poe2Spawn("links", 0x7fa11a11, area.Hash, exits, objects, layout.Walkable, layout.Points);
                var remaining = exits.ToList();
                var queue = new Queue<(int X, int Y)>();
                queue.Enqueue(spawn);
                var marker = id == "G6_3" ? Program.DreamBossLanding(layout) : null;
                if (id == "G6_3") Assert.NotNull(marker);
                bool bossReached = marker == null;
                while (queue.TryDequeue(out var at) && (remaining.Count != 0 || !bossReached))
                {
                    Assert.True(layout.Walkable!(at.X, at.Y));
                    var routes = new Routes(layout, at, [], []);
                    if (marker is { } boss && routes.CanReach((boss.X, boss.Y), 0)) bossReached = true;
                    foreach (var e in remaining.Where(e => routes.CanReachGate(e, layout.Walkable)).ToArray())
                    {
                        remaining.Remove(e);
                        if (e.InAreaTarget is { } landing && !routes.CanReach(landing, 0)) queue.Enqueue(landing);
                    }
                }
                Assert.True(bossReached, $"{id} seed {seed} boss landing");
                Assert.Empty(remaining);
                output.WriteLine($"ROUTE {id} seed {seed}: {gates} external, {links} internal");
            }
        }
        finally
        {
            Poe2Areas.ServeLaterActs(previous.Areas);
            Poe2Travel.Current = previous.Current;
            Poe2Travel.Enabled = previous.Enabled;
        }
    }
}
