using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

static partial class PlayerStatBenchPoe2
{
    /// <summary>The bench's monster for a world of real items: it stands beside the player and hits once a swing.</summary>
    internal static Poe2Monster HittingFoe(Foe foe) => MadeFoe(foe);

    internal static Poe2HitTypes HitsOf(Foe foe) => new(Thresholds.Value, new Dictionary<string, Poe2HitTypes.VarietyHits>
        { [Brute] = new(new Poe2HitTypes.Hit("bench", new Dictionary<Poe2DamageType, int> { [foe.Type] = 100 }, new Dictionary<string, int>()) { Attack = true }, null) });
}
