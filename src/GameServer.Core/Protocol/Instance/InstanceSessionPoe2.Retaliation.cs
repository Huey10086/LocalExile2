namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private IEnumerable<byte[]> Thorns(int i, double now)
    {
        if (i < 0 || !MonsterAlive(i) || BossUntargetable(i, now)) yield break;
        var stats = CombatStatsLocked(now);
        if (S(stats, "deal_no_thorns_physical_damage") != 0) yield break;

        // Equipment's base thorns and passive flat thorns use different stat IDs.
        int low = Math.Max(0, S(stats, "thorns_minimum_physical_damage") + S(stats, "thorns_minimum_base_physical_damage"));
        int high = Math.Max(low, S(stats, "thorns_maximum_physical_damage") + S(stats, "thorns_maximum_base_physical_damage"));
        double factor = 1 + S(stats, "thorns_damage_+%") / 100d;
        if (high == 0 || factor <= 0) yield break;
        foreach (var msg in DamageMonster(i, WholeHit(Roll((low, high)) * factor), now)) yield return msg;
    }
}
