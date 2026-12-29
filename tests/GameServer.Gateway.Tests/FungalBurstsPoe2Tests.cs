using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The recorded levels place the medallions, the captured souls' places, the fungal mushrooms and the swamp's pits, and the server serves what the recording had (Agents/docs/poe2-act1-bosses.md).</summary>
[Collection("Private campaign")]
public sealed class FungalBurstsPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    IReadOnlyList<Poe2Areas.PlacedObject> Objects(string area, uint seed)
    {
        var level = bundles.GenerateConquerors(area, seed);
        var layout = ServerLevelsPoe2.From(level);
        var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(area)!.Hash, seed, layout);
        return [.. objects, .. layout.QuestTiles.Where(t => !objects.Any(o => o.Type == t.Type))];     // (a tile places the medallions)
    }

    static List<ServerObjectPoe2> Served(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        [.. Poe2ServerObjects.InArea(objects, Poe2ServerObjects.Load(Path.Combine("data", "poe2", "server-objects.json")), [])];

    static (int, int)[] Places(IReadOnlyList<Poe2Areas.PlacedObject> objects, string type) => [.. objects.Where(o => o.Type == type).Select(o => (o.X, o.Y)).Order()];

    [LocalWorldFact]
    public void The_swamp_has_its_pits_and_mushrooms()
    {
        var objects = Objects("G1_6", 1u);
        var served = Served(objects);
        Assert.InRange(served.Count(o => o.TypePath == InstanceSessionPoe2.FungalPit), 5, 30);
        Assert.True(served.Count(o => o.TypePath == InstanceSessionPoe2.FungalSpawner) > 10);
        Assert.NotNull(Program.Poe2FungalBurst(objects, 6));
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;     // Game_POE2_BOSSES=1, as the server is played
            var daemons = Program.Poe2FungalDaemons("local-test", "G1_6", objects, 6);
            Assert.NotEmpty(daemons);
            Assert.All(daemons, d => Assert.True(d.Dormant));
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
    }

    [LocalWorldFact]
    public void The_crypts_have_their_medallions_and_the_souls_places()
    {
        var his = Objects("G1_8", 1u);
        Assert.Single(Places(his, Act1BossScripts.DravensMedallion));
        Assert.Single(Served(his), o => o.TypePath == Act1BossScripts.DravensMedallion);
        Assert.InRange(his.Count(o => o.Type == InstanceSessionPoe2.SoulPlace), 5, 30);
        var hers = Objects("G1_9", 1u);
        Assert.Single(Places(hers, Act1BossScripts.AsiniasMedallion));
        Assert.Single(Served(hers), o => o.TypePath == Act1BossScripts.AsiniasMedallion);
        Assert.InRange(hers.Count(o => o.Type == InstanceSessionPoe2.SoulPlace), 5, 30);
    }
}
