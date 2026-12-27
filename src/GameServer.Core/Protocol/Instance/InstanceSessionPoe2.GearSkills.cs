namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private int GearCooldownMs => CombatStatsLocked(observationTime).GetValueOrDefault("unique_cooldown_modifier_ms");
}
