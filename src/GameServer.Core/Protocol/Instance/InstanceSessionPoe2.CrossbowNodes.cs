using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The passives on a crossbow's ammunition, by their texts: no calculator of the client reads these stats.
/// <para>Inferred: a type of ammunition is an ammunition skill, and the bolt that hits is of a type already fired; its damage joins the one
/// sum of the increased damage; a load is recent from the time it is done.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const int Crossbow = 18;   // the wieldable type
    private const double AmmunitionSeconds = 10;

    // "{0}% increased Damage with Crossbows for each type of Ammunition fired in the past 10 seconds".
    private int AmmunitionDamage(Dictionary<string, int> stats, double now) => S(stats, "crossbow_damage_+%_per_ammo_type_fired_in_past_10_seconds") is var each && each == 0 || MainHandBase?.Wieldable != Crossbow ? 0
        : each * _ammunitionFiredAt.Values.Count(at => at <= now && now - at < AmmunitionSeconds);
}
