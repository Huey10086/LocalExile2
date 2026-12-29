using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // The first floor refused every run once its crystals closed the ground they stand in: the room's plan came from the bare level.
    [LocalWorldTheory]
    [InlineData("Sanctum_1")]
    [InlineData("Sanctum_2")]
    [InlineData("Sanctum_3")]
    [InlineData("Sanctum_4")]
    public void Each_place_of_a_trials_rooms_can_be_stood_on_once_what_is_sent_has_closed_its_ground(string area)
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2QuestObjects.Merge(Poe2ServerObjects.Load(Path.Combine(stage, Poe2ServerObjects.DefaultPath)),
            Poe2ServerObjects.Load(Path.Combine(stage, Poe2QuestObjects.DefaultPath)), trials: true);
        Assert.NotEmpty(types);
        int refused = 0;
        var without = new List<string>();
        for (uint seed = 1; seed <= 6; seed++)
        {
            var level = bundles.GenerateExpedition(area, seed);
            ServerLevelsPoe2.AreaData layout;
            // A level whose guardian's room is not whole: the Gateway serves no trial there (LoadPoe2Layout), whatever is sent.
            try
            {
                layout = ServerLevelsPoe2.From(level) with
                {
                    Sekhemas = GameServer.Data.Terrain.Generation.Poe2TrialTerrain.BossFloor(level), TrialRooms = Program.TrialRoomPlan(level, 1)
                };
            }
            catch (InvalidDataException e) { without.Add($"{seed} ({e.Message})"); continue; }
            Assert.Equal(7, layout.TrialRooms.Count);
            var closed = layout.ClosedUnder([.. layout.Hulls.Where(h => types.ContainsKey(h.Type))]);
            var before = closed.Walkable!;
            refused += closed.TrialRooms.Count(r => r.Objectives.Append(r.Entry).Concat(r.Guards).Any(c => !before(c.X, c.Y)));

            var placed = Program.WithTrialRoomsOnOpenGround(closed);
            foreach (var (room, was) in placed.TrialRooms.Zip(closed.TrialRooms))
            {
                var open = placed.Walkable!;
                Assert.All(room.Objectives.Concat(room.Guards).Append(room.Entry).Append(room.Centre), c => Assert.True(open(c.X, c.Y), $"{area} seed {seed} {room.Kind} {c}"));
                Assert.All(room.Objectives, c => Assert.NotEmpty(GridPath.Route(open, room.Entry, c, 0, maxNodes: 2_000_000)));
                Assert.Equal((was.Kind, was.Objectives.Count, was.Guards.Count, was.RouteSeed), (room.Kind, room.Objectives.Count, room.Guards.Count, room.RouteSeed));
                Assert.All(was.Objectives.Zip(room.Objectives), p => Assert.True(p.First == p.Second || !before(p.First.X, p.First.Y)));
            }
            var (into, prize) = (placed.Sekhemas!.Entry, placed.Sekhemas.RewardLanding);
            string by = string.Join(", ", closed.Hulls.Where(h => types.ContainsKey(h.Type) && Math.Abs(h.At.X - prize.X) < 30 && Math.Abs(h.At.Y - prize.Y) < 30).Select(h => $"{h.Type.Split('/')[^1]} ({h.At.X}, {h.At.Y})"));
            Assert.True(placed.Walkable!(into.X, into.Y), $"{area} seed {seed}: the guardian's room is entered at {into}");
            Assert.True(placed.Walkable!(prize.X, prize.Y), $"{area} seed {seed}: the reward is taken at {prize}; near it {by}");
        }
        output.WriteLine($"{area}: {refused} rooms with a place in closed ground before; seeds without a trial: {string.Join(", ", without)}");
        Assert.True(refused > 0);
    }
}
