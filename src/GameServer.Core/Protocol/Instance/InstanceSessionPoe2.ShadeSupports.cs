using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The supports of skills that create Shades (build 27491293):
/// <list type="bullet">
/// <item>Volatile Shades: "causing them to Trigger an explosion on death", at the gem's level round the Shade;</item>
/// <item>Resilient Shades: the life is in <see cref="ShadesPoe2.Life"/>, II's "+30 % to all Elemental Resistances" in AllyResistance.</item>
/// </list>
/// Inferred: a Shade whose time is over, or that a further one drives out, dies as one that is killed ("a default duration of 6 seconds
/// (unless killed faster)").
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VolatileShades = "TriggeredVolatileShadesExplosionPlayer";

    private IEnumerable<byte[]> ShadeExplodes(ShadeEnd end, double now)
    {
        if (_playerLife <= 0 || GemModifiers(end.SkillId).Stat("trigger_volatile_shades_explosion_on_shade_death") == 0) return [];
        // After what is under way: the blow that killed it is still being dealt out.
        Schedule(now, t => Ready(end.SkillId, _gemTable.Triggered(VolatileShades), end.Cell, t) is { } blast && Take(blast, t)
            ? [.. ShowTriggered(end.SkillId, blast.Gem, end.Cell), .. TriggeredArea(blast, end.Cell, t)] : []);
        return [];
    }
}
