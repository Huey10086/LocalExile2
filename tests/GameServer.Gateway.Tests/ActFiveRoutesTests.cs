using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

[Collection(SharedState.Name)]
public class ActFiveRoutesTests : SharedState
{
    static readonly Poe2Areas.Area Cradle = new("G5_13", 1, 59, ["G5_12", "G5_14"], Act: 5);
    const string Anchor = "Metadata/Terrain/Gallows/Act5/5_13/Objects/AreaTransition_";

    static ServerLevelsPoe2.AreaData Layout() =>
        new("generated", Enumerable.Repeat((byte)5, 200 * 40).ToArray(), 200, 40,
            [new(Anchor + "Arena", null, "hall", 35, 20, 0), new(Anchor + "ArenaExit", null, "island", 145, 20, 0)],
            new Dictionary<string, int>())
        {
            Points = [new("telepad", 40, 20, 0, "hall"), new("telepad", 140, 20, 0, "island")],
        };

    [Fact]
    public void Cradle_preserves_the_area_gate_and_pairs_the_two_landings_once()
    {
        var layout = Layout();
        var gate = new AreaTransitionObjectPoe2(180, 20, 2);
        var exits = Program.CradleArenaExits(Cradle, layout, [gate]);
        Assert.Equal(3, exits.Count);
        Assert.Same(gate, exits[0]);
        Assert.Equal((140, 20), exits[1].InAreaTarget);
        Assert.Equal((40, 20), exits[2].InAreaTarget);
        Assert.All(exits.Skip(1), e => Assert.Equal(Cradle.Hash, e.DestinationHash16));
        Assert.Same(exits, Program.CradleArenaExits(Cradle, layout, exits));

        var session = new InstanceSessionPoe2(new(20, 20, 100), walkSpeed: 10, exits: exits,
            area: Cradle, walkable: layout.Walkable);
        session.Handle(Convert.FromHexString("009A000000000000000000"), -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(Convert.FromHexString("00630080B400000000"), 0);
        for (int i = 1; i <= 20; i++) session.Tick(i * .1);
        session.Handle(Convert.FromHexString("0063000000000000"), 2);

        // Walking over it takes nothing, a click takes it once.
        Assert.InRange(session.Walk.Cell(2).X, 36, 60);
        Assert.Empty(session.InAreaTaken);
        session.Handle(Convert.FromHexString($"01A5002000C2660400FF08{session.ExitId(1):X8}{exits[1].GridX:X8}{exits[1].GridY:X8}"), 2.1);
        for (int i = 22; i <= 60; i++) session.Tick(i * .1);
        Assert.Equal((140, 20), Assert.Single(session.InAreaTaken).To);
        Assert.Equal((140, 20), session.Walk.Cell(6));
        session.Handle(Convert.FromHexString("0063000000000000"), 6);
        session.Tick(7);
        Assert.Single(session.InAreaTaken);
        Assert.Null(session.LeavingTo);
    }

    [Fact]
    public void Cradle_rejects_incomplete_ambiguous_blocked_or_overlapping_pairs()
    {
        var layout = Layout();
        var a = layout.Points[0];
        var b = layout.Points[1];
        void Reject(ServerLevelsPoe2.AreaData data) => Assert.Empty(Program.CradleArenaExits(Cradle, data, []));
        Reject(layout with { Source = "capture" });
        Reject(layout with { Objects = [layout.Objects![0]] });
        Reject(layout with { Points = [a] });
        Reject(layout with { Points = [a, b, b] });
        Reject(layout with { Points = [a, b with { Room = "hall" }] });
        Reject(layout with { Points = [a, b with { X = 80 }] });
        Assert.Empty(Program.CradleArenaExits(Cradle with { Id = "G5_14" }, layout, []));
        AreaTransitionObjectPoe2[] collision = [new(45, 20, 3)];
        Assert.Same(collision, Program.CradleArenaExits(Cradle, layout, collision));
        layout.Cells![b.Y * layout.Width + b.X] = 0;
        Reject(layout);
    }
}

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldTheory]
    [InlineData(1u)]
    [InlineData(2u)]
    public async Task Act_five_campaign_reaches_the_arena_and_both_terrace_exits(uint configured)
    {
        using var manifest = OpenStage(out string stage);
        var previous = (Areas: Poe2Areas.LaterActs.ToArray(), Poe2Travel.Current, Poe2Travel.Enabled);
        try
        {
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            var levels = Levels(stage);
            var cradle = Poe2Areas.ById("G5_13")!;
            var layout = await levels.Load(cradle.Id, configured);
            Assert.Equal("generated", layout.Source);
            var walk = layout.Walkable!;
            var (exits, objects) = Program.Poe2Layout("cradle", cradle.Hash, configured, layout);
            var spawn = Program.Poe2Spawn("cradle", 0x714f0000, cradle.Hash, exits, objects, walk, layout.Points);
            var paths = new Routes(layout, spawn, [], []);
            var links = exits.Where(e => e.InAreaTarget != null).ToArray();
            Assert.Equal(2, links.Length);
            var entry = Assert.Single(links, e => paths.CanReachGate(e, walk));
            var landing = entry.InAreaTarget!.Value;
            // Each leads to its telepad point, beside the other.
            var back = Assert.Single(links, e => e != entry);
            Assert.InRange(Distance((back.GridX, back.GridY), landing), 1, 30 * 30);
            Assert.InRange(Distance((entry.GridX, entry.GridY), back.InAreaTarget!.Value), 1, 30 * 30);
            Assert.True(walk(landing.X, landing.Y));
            var arena = new Routes(layout, landing, [], []);
            var next = Assert.Single(exits, e => e.DestinationHash16 == Poe2Areas.ById("G5_14")!.Hash);
            Assert.True(arena.CanReachGate(next, walk));

            var terraces = Poe2Areas.ById("G5_15")!;
            uint seed = Poe2Areas.CampaignSeed(terraces.Hash, configured);
            Assert.Equal(2u, seed);
            var map = await levels.Load(terraces.Id, seed);
            Assert.Equal("generated", map.Source);
            var row = Inspect(terraces, map, seed, 0x714f0001);
            Assert.True(row.Walkable);
            Assert.Equal(2, row.Gates);
            Assert.Equal(row.Gates, row.Reachable);
            var (gates, _) = Program.Poe2Layout("terraces", terraces.Hash, seed, map);
            foreach (string id in new[] { "G5_14", "G5_16" })
                Assert.Contains(gates, e => e.DestinationHash16 == Poe2Areas.ById(id)!.Hash);
        }
        finally
        {
            Poe2Areas.ServeLaterActs(previous.Areas);
            Poe2Travel.Current = previous.Current;
            Poe2Travel.Enabled = previous.Enabled;
        }
    }
}
