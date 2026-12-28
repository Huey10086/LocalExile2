using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The bench's probes of what minions and totems are and do.</summary>
static partial class PlayerStatBenchPoe2
{
    static readonly Lazy<Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>> MinionProbes = new(() => new()
    {
        ["a minion's fire resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Fire, t)),
        ["a minion's cold resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Cold, t)),
        ["a minion's lightning resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Lightning, t)),
        ["a minion's chaos resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Chaos, t)),
        ["a totem's chaos resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Chaos, t), "ShockwaveTotemPlayer"),
        ["a totem's fire resistance"] = OfMinion((s, m, t) => Ask<int>(s, "AllyResistance", m, Poe2DamageType.Fire, t), "ShockwaveTotemPlayer"),
        ["a blow of 1,000 on a minion"] = (scene, stats) => OfMinion((s, m, t) => Ask<int?>(s, "AllyTakes", m, 1, new Poe2Monsters.Attack(1000, 1000, 1000, 10, 0, 0), 1000, t) ?? double.NaN)(scene with { Foe = new Foe(1) }, stats),
        ["a minion's evasion"] = OfMinion((s, m, t) => Ask<double>(s, "AllyEvasion", m, t)),
        ["a minion's critical bonus"] = OfMinion((s, m, t) => (Crits(s, m, t) - 1) * 100),
        ["a minion's walk"] = OfMinion((s, m, t) => Ask<double>(s, "AllyMoveSpeed", m, t)),
        ["a minion's walk after a critical hit"] = OfMinion((s, m, t) => { Crits(s, m, t); return Ask<double>(s, "AllyMoveSpeed", m, t + 1); }),
        ["a minion's walk five seconds after a critical hit"] = OfMinion((s, m, t) => { Crits(s, m, t); return Ask<double>(s, "AllyMoveSpeed", m, t + 5); }),
        ["a minion's return"] = OfMinion((s, m, t) =>
        {
            int stood = s.MinionIds.Count;
            ((IEnumerable<byte[]>)WornStats.Call(s, "HurtMinion", m, int.MaxValue, t)!).ToList();
            double from = t;
            while (s.MinionIds.Count < stood && t < from + 30) t = Play(s, t, t + 1 / 30.0);
            return t - from;
        }),
        ["a minion's attack speed"] = OfMinion((s, m, t) => Ask<double>(s, "MinionSpeedMore", m, t)),
        ["a minion's cast speed"] = OfMinion((s, m, t) => Ask<double>(s, "MinionSpeedMore", m, t), "SummonSkeletalFrostMagesPlayer"),
    });

    // Its hits until one is critical: that one's factor.
    static double Crits(InstanceSessionPoe2 s, object minion, double t)
    {
        for (int k = 0; k < 2000; k++)
            if (Ask<double>(s, "AllyCritical", minion, 0, t) is var factor and not 1) return factor;
        return double.NaN;
    }

    static T Ask<T>(InstanceSessionPoe2 s, string method, params object?[] args) => (T)WornStats.Call(s, method, args)!;

    // A minion of the gem, once it stands.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> OfMinion(Func<InstanceSessionPoe2, object, double, double> read, string gem = "SummonSkeletalWarriorsPlayer") => (scene, stats) =>
    {
        var (s, t) = Enter(gem.Contains("Totem") ? scene with { Weapon = BaseOf(Mace) } : scene, stats, gem);
        UseGem(s, t);
        t = Play(s, t, t + 2);
        return read(s, WornStats.Call(s, "FindMinion", s.MinionIds[0])!, t);
    };

    /// <summary>A probe by its name, of this file or the general ones.</summary>
    public static Func<Scene, IReadOnlyDictionary<string, int>?, double> ProbeOf(string name) => name.StartsWith("chance: ") ? ChanceThat(ProbeOf(name["chance: ".Length..])) : MinionProbes.Value.GetValueOrDefault(name) ?? MoreProbes.Value.GetValueOrDefault(name) ?? Probes[name];
}
