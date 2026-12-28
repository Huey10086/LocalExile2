using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The monsters' critical hits on the player (Agents/docs/poe2-damage-order.md, "A monster's critical hit"), with the combat
/// rules. An attack has the variety's chance (MonsterVarieties.AttackCrit, 5 % for most), a spell its own (SpellCritChance) or
/// none (<see cref="Poe2HitTypes.CriticalChance"/>). The hit deals Monster.ot's base_critical_hit_damage_bonus more, 30 %.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether monsters score critical hits on the player (env Game_POE2_MONSTER_CRITICALS=0: not).</summary>
    public bool MonsterCriticals { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CRITICALS") != "0";

    /// <summary>Whether the last monster hit that reached the player was a critical one.</summary>
    public bool LastMonsterCritical { get; private set; }

    /// <summary>The chance (1/100 %) of the i-th monster's hit with this attack to be a critical one on the player: the base, with one sum
    /// of its own increases (the rare suffix "of Incision") and the player's "... Critical Hit Chance against you" (that they are one
    /// sum is by Path of Building).</summary>
    public int MonsterCriticalChance(int i, Poe2Monsters.Attack attack, double now)
    {
        lock (_lock)
        {
            int own = HitTypes.CriticalChance(_monsters[i].VarietyId, attack.Projectile is not null, attack.Effect);
            if (own <= 0) return 0;
            var s = CombatStatsLocked(now);
            // "Enemies you Mark" and "Enemies Pinned by you cannot deal Critical Hits".
            if (S(s, "marked_enemies_cannot_deal_critical_strikes") != 0 && DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Mark)
                || S(s, "pinned_enemies_cannot_crit") != 0 && PinOf(i, now) is not null) return 0;
            // The client's enemy_critical_strike_chance_+%_against_self (0x1427c7590) and the one while chilled.
            int increased = ModAndAuraStat(i, "critical_strike_chance_+%") + S(s, "base_enemy_critical_strike_chance_+%_against_self")
                + (HasBuff(PlayerId, "chilled", now) ? S(s, "enemy_hit_critical_strike_chance_+%_against_self_while_chilled") : 0)
                // Stolen Sight, "Enemies Blinded by you have 30% reduced Critical Hit Chance" (no calculator reads it: one sum, inferred).
                + (MonsterBlinded(i, now) && _blinds.GetValueOrDefault(i).Own ? S(s, "enemies_you_blind_have_critical_strike_chance_+%") : 0);
            return Poe2OffenceCalc.CriticalChance(own, 0, increased, 0);
        }
    }

    private double _criticallyHitAt = double.NegativeInfinity;

    // "Hits against you have no Critical Damage Bonus": Gem Studded's while red supports are most numerous (Ascendancies.cs).
    private bool NoCriticalBonusAgainstPlayer(double now) => CombatStatsLocked(now) is var s
        && (S(s, "self_take_no_extra_damage_from_critical_strikes") != 0 || S(s, "no_self_critical_strike_multiplier_if_red_support_count_highest") != 0);

    // "Hits against you have {0}% reduced Critical Damage Bonus" and its like: the client's one sum self_critical_strike_multiplier_+%
    // (0x142707fb0). That it is an increase of the attacker's bonus is by the text: the client works no monster's hit out.
    private int CriticalBonusAgainstPlayer(double now)
    {
        var s = CombatStatsLocked(now);
        return S(s, "enemy_additional_critical_strike_multiplier_against_self") - S(s, "base_self_critical_strike_multiplier_-%")
            - S(s, "self_critical_strike_multiplier_-%_per_endurance_charge") * _charges.Count(ChargeTypePoe2.Endurance, now)
            - (now - _criticallyHitAt < 4 ? S(s, "extra_damage_taken_from_crit_-%_if_taken_critical_strike_recently") : 0)
            + (HasBuff(PlayerId, "ignited", now) ? S(s, "self_critical_strike_multiplier_+%_while_ignited") : 0)
            + (_minions.Any(m => m.IsTotem && m.Life > 0) ? S(s, "extra_damage_taken_from_crit_+%_while_totem_active") : 0);
    }

    // A monster's landed or blocked hit, before its mitigation: the critical hit, rolled and in the damage.
    private int MonsterCritical(int monster, Poe2Monsters.Attack attack, int damage, double now)
    {
        LastMonsterCritical = false;
        if (!CombatRules || !MonsterCriticals || monster < 0 || monster >= _monsters.Count) return damage;
        int chance = Parrying && S(CombatStatsLocked(now), "parry_cannot_be_critically_hit_during_parry") != 0 ? 0 : MonsterCriticalChance(monster, attack, now);
        if (chance <= 0) return damage;
        LastMonsterCritical = CombatRandom.NextDouble() * Poe2OffenceCalc.MaxCriticalChance < chance;
        // "Enemy Critical Hit Chance against you is Unlucky": rolled twice, the worse for the enemy counts.
        if (LastMonsterCritical && S(CombatStatsLocked(now), "critical_chance_vs_self_is_unlucky") != 0)
            LastMonsterCritical = CombatRandom.NextDouble() * Poe2OffenceCalc.MaxCriticalChance < chance;
        int bonus = NoCriticalBonusAgainstPlayer(now) || NoCriticalBonusAgainstYou(monster, now) ? 0
            : Poe2OffenceCalc.CriticalBonus(Poe2CombatRules.MonsterCriticalBonus, 0, CriticalBonusAgainstPlayer(now), 0);
        if (LastMonsterCritical) _criticallyHitAt = now;
        measure?.Emit("monster_critical", now, MonsterId(monster), PlayerId, new { chance_percent = chance / 100.0, bonus, critical = LastMonsterCritical }, attack.SkillId);
        return LastMonsterCritical ? (int)Math.Round(damage * (1 + bonus / 100.0), MidpointRounding.AwayFromZero) : damage;
    }
}
