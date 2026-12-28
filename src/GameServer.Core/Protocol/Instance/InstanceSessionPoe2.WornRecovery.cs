using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Freeze local leech with a weapon use, including the alternating
    // off-hand swing. Global gear and target conditions are read at impact.
    private readonly record struct LocalLeech(int Life, int Mana);

    private LocalLeech WeaponLeech(byte row)
    {
        if (Equipment[row].Items.FirstOrDefault() is not { } worn
            || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) return default;
        int life = 0, mana = 0;
        foreach (var (id, v) in Poe2ItemProperties.Stats(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash))
        {
            if (id == "local_life_leech_from_physical_damage_permyriad") life += v;
            if (id == "local_mana_leech_from_physical_damage_permyriad") mana += v;
        }
        return new(life, mana);
    }

    // Called before culling, secondary explosions and support hit callbacks.
    // Use only actual HP lost and the post-mitigation proportions of the hit.
    private IEnumerable<byte[]> WornHitRecovery(int target, int dealt, DamagePoe2 taken, double now, bool attack,
        LocalLeech local = default)
    {
        if (dealt <= 0 || _playerLife == 0) yield break;
        var stats = CombatStatsLocked(now);
        int Stat(string id) => S(stats, id);
        if (!attack)
        {
            int spell = Stat("base_life_leech_from_all_spell_damage_permyriad");
            if (spell > 0)
                foreach (var m in Leech(InstanceCombatPoe2.LifePool, Poe2CombatRules.LeechDamage(dealt) * (spell / 10000d)))
                    yield return m;
            yield break;
        }
        if (Stat("base_life_gain_per_target") is > 0 and var life)
            foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (Stat("mana_gain_per_target") is > 0 and var mana)
            foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
        int lifeRate = local.Life + Stat("base_life_leech_from_physical_attack_damage_permyriad");
        int manaRate = local.Mana + Stat("base_mana_leech_from_physical_attack_damage_permyriad");
        int ignite = Stat("base_life_leech_from_physical_attack_damage_permyriad_vs_ignited_enemies");
        if (ignite > 0 && _spellDots.Any(d => d.Monster == target && d.Until > now && d.PerSecond > 0 && d.Key == "ignite"))
            lifeRate += ignite;
        if (lifeRate <= 0 && manaRate <= 0) yield break;
        if (taken.Total <= 0) taken = DamagePoe2.Of(DamageType.Physical, dealt);
        int Amount(double eligible) => Poe2CombatRules.LeechDamage((int)Math.Round(dealt * eligible / taken.Total));
        if (lifeRate > 0)
        {
            double eligible = Stat("life_leech_recovers_based_on_your_chaos_damage_instead_of_physical_damage") != 0
                ? taken.Chaos : taken.Physical;
            if (Stat("life_leech_also_recovers_based_on_cold_damage") != 0) eligible += taken.Cold;
            if (Stat("life_leech_also_recovers_based_on_fire_damage") != 0) eligible += taken.Fire;
            if (Stat("life_leech_also_recovers_based_on_lightning_damage") != 0) eligible += taken.Lightning;
            foreach (var m in Leech(InstanceCombatPoe2.LifePool, Amount(eligible) * (lifeRate / 10000d),
                         Stat("base_life_leech_does_not_stop_at_full_life") != 0)) yield return m;
        }
        if (manaRate > 0)
        {
            double eligible = taken.Physical;
            if (Stat("mana_leech_also_recovers_based_on_lightning_damage") != 0) eligible += taken.Lightning;
            foreach (var m in Leech(InstanceCombatPoe2.ManaPool, Amount(eligible) * (manaRate / 10000d))) yield return m;
        }
    }
}
