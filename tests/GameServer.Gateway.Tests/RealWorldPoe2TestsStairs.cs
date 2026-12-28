using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public async Task Manor_stairs_are_taken_by_a_click_and_not_by_walking_on_seed_one()
    {
        using var manifest = OpenStage(out var stage);
        var manor = Poe2Areas.ById("G1_15")!;
        var layout = await Levels(stage).Load(manor.Id, 1);
        var (exits, _) = Program.Poe2Layout("local-test", manor.Hash, 1, layout);
        var stairs = exits.Select((exit, index) => (exit, index))
            .Where(p => p.exit.InAreaTarget.HasValue && p.exit.Lift is null).ToList();
        Assert.NotEmpty(stairs);
        (int X, int Y) Away((int X, int Y) cell)
        {
            var direction = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }
                .First(d => Enumerable.Range(1, 14).All(k =>
                    layout.Walkable!(cell.X + d.Item1 * k, cell.Y + d.Item2 * k)));
            return (cell.X + 14 * direction.Item1, cell.Y + 14 * direction.Item2);
        }
        foreach (var (stair, index) in stairs)
        {
            var target = stair.InAreaTarget!.Value;
            var start = (X: stair.GridX, Y: stair.GridY);
            // Each leads to its telepad point, beside the other end.
            var partner = Assert.Single(stairs, s => Distance((s.exit.GridX, s.exit.GridY), target) <= 30 * 30);
            var back = partner.exit.InAreaTarget!.Value;
            Assert.InRange(Distance(back, start), 1, 30 * 30);
            var approach = Away(start);
            foreach (bool click in new[] { false, true })
            {
                var session = new InstanceSessionPoe2(new(approach.X, approach.Y, 100),
                    area: manor, exits: exits, walkable: layout.Walkable)
                {
                    WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells!, layout.Width, layout.Height)
                };
                session.Handle(Convert.FromHexString("009A000000000000000000"), -InstanceSessionPoe2.ArrivalSeconds);
                double now = 0;
                session.Tick(now);
                // The interaction with the stair, or a press of the move button on it.
                void Move((int X, int Y) cell, int? stairIndex = null)
                {
                    if (stairIndex is int id)
                        session.Handle(Convert.FromHexString($"01A500{(click ? "2000C266" : "20002909")}0400FF08{session.ExitId(id):X8}{cell.X:X8}{cell.Y:X8}"), now);
                    else session.Walk.WalkTo(cell.X, cell.Y, now);
                    for (int tick = 0; tick < 250; tick++) session.Tick(now += 0.02);
                    Assert.Null(session.LeavingTo);
                }

                // Walking over it takes nothing.
                Move(start);
                Assert.Equal(start, session.Walk.Cell(now));
                Move(approach);
                Assert.Empty(session.InAreaTaken);
                Move(start, index);
                Assert.Equal(target, Assert.Single(session.InAreaTaken).To);
                Assert.Equal(target, session.Walk.Cell(now));
                Assert.True(layout.Walkable!(target.X, target.Y));

                // Back by the actual partner without recreating the session or placing the player again.
                var away = Away(target);
                Move(away);
                Assert.Equal(away, session.Walk.Cell(now));
                Assert.Single(session.InAreaTaken);
                Move((partner.exit.GridX, partner.exit.GridY), partner.index);
                Assert.Equal(2, session.InAreaTaken.Count);
                Assert.Equal(back, session.InAreaTaken[1].To);
                Assert.Equal(back, session.Walk.Cell(now));
                Assert.True(layout.Walkable!(back.X, back.Y));
            }
        }
        output.WriteLine($"Manor seed 1: {stairs.Count} directed stairs, one round trip each by the move button and by object interaction.");
    }
}
