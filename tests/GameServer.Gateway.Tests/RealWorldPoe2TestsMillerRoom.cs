using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // In two recordings of the real game nothing stands between the checkpoint before the Miller and him.
    [LocalWorldFact]
    public async Task No_pack_stands_in_the_Millers_room()
    {
        using var manifest = OpenStage(out var stage);
        var packs = Poe2MonsterPacks.Load(Path.Combine(stage, Poe2MonsterPacks.DefaultPath));
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = await Levels(stage).Load("G1_1", seed);
            var boss = Assert.Single(layout.Points, p => p.Name == "mapboss");
            output.WriteLine($"act {seed}: boss {boss.X},{boss.Y} ground {boss.Ground} {boss.Room}; its points {string.Join(" ", layout.Points.Where(p => p.Room == boss.Room).Select(p => $"{p.Name}@{p.X},{p.Y}"))}; checkpoints {string.Join(" ", layout.Points.Where(p => p.Name.Contains("heckpoint")).Select(p => $"{p.Name}@{p.X},{p.Y} {p.Room}"))}");
            int near = 0;
            for (int roll = 0; roll < 20; roll++)
                near += Program.Poe2AreaPacks(packs["G1_1"], layout, (471, 943), [], null, new Random(roll)).Count(m =>
                    m.X >= boss.Ground.X && m.Y >= boss.Ground.Y && m.X < boss.Ground.X + boss.Ground.Width && m.Y < boss.Ground.Y + boss.Ground.Height);
            output.WriteLine($"act {seed}: {near} in his room over 20 rolls");
            Assert.Equal(0, near);
        }
    }
}
