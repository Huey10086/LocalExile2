using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the main hand's own (local) mods do on the hits of the attacks made with it, and on no other hit: penetration
/// (<c>local_*_penetration_%</c>), bleeding, maim, blind and daze chances, Culling Strike, Rage and broken armour. Each adds to
/// the player's and the skill's own part of the same kind; that sum is this server's rule (the client works none of them out).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The i-th monster's accuracy rating now.</summary>
    public int MonsterAccuracy(int i, double now) =>
        (int)Math.Round((_monsters[i].LevelStats?.Accuracy ?? 0) * BlindMore(i, now)
            * (MonsterHitModifiers ? Math.Max(0, 1 + ModAndAuraStat(i, "accuracy_rating_+%") / 100.0) : 1)
            * (MonsterMarked(i, now) && Poe2PassiveStats.Enabled ? Math.Max(0, 1 + S(PassiveStatBag(), "marked_enemy_accuracy_rating_+%") / 100.0) : 1));

    // The same against the player where it stands: Stay Light, Use Cover, "Enemies have an Accuracy Rating penalty against you based on
    // Distance". The client gives an attacker without a falloff of its own the players' -90 % then (0x142314f7e to 0x142315049).
    private int AccuracyAgainstPlayer(int i, double now)
    {
        int accuracy = MonsterAccuracy(i, now);
        if (BagStat("enemy_hits_against_you_have_distance_based_accuracy_falloff") == 0) return accuracy;
        var (from, to) = (MonsterCell(i, now), Walk.Cell(now));
        long dx = to.X - from.X, dy = to.Y - from.Y;
        return Poe2OffenceCalc.AccuracyAtDistance(accuracy, -(int)Poe2CombatRules.MaxAccuracyRangePenalty, dx * dx + dy * dy);
    }

    // The weapon's own penetration of a type, for the hits of attacks with it.
    private int WeaponPenetration(Poe2DamageType type) => type switch
    {
        Poe2DamageType.Fire => StrikingHandLocal("local_fire_penetration_%") + StrikingHandLocal("local_elemental_penetration_%"),
        Poe2DamageType.Cold => StrikingHandLocal("local_cold_penetration_%") + StrikingHandLocal("local_elemental_penetration_%"),
        Poe2DamageType.Lightning => StrikingHandLocal("local_lightning_penetration_%") + StrikingHandLocal("local_elemental_penetration_%"),
        _ => 0,
    };

    // After an attack's hit on the i-th monster, which had `before` life: the weapon's Culling Strike.
    private IEnumerable<byte[]> WeaponCull(int i, int before, double now)
    {
        int after = _monsterLife[i], rarity = (int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity);
        if (after <= 0 || before <= 0) return [];
        if (NodeCulls(i, before, attack: true, now)) return Cull(i, now);
        if (!SkillModifiers.InCullRange(rarity, before / (double)Math.Max(1, (int)_monsters[i].Object.Life), CullThreshold(i, now))) return [];
        if (StrikingHandLocal("local_culling_strike") == 0 && !(FrozenForSkills(i, now) && StrikingHandLocal("local_cull_frozen_enemies_on_hit") != 0) && !(rarity == (int)MonsterRarity.Unique && StrikingHandLocal("local_culling_strike_vs_unique_enemy") != 0)) return [];
        return Cull(i, now);
    }

    // The weapon's blind and daze on the monster its hit left alive; a skill that cannot Daze (Vaulting Impact) does not with the weapon's chance either.
    private IEnumerable<byte[]> WeaponDebuffs(uint skillId, bool dazes, int i, double now)
    {
        if (!HitTriggers) yield break;
        if (WeaponChance("local_chance_to_blind_on_hit_%")) foreach (var m in BlindMonster(i, now, skillId).Concat(BlindBack(i, now))) yield return m;
        if (dazes && WeaponChance("local_weapon_daze_chance_%")) foreach (var m in DazeMonster(i, now, skillId)) yield return m;
    }

    private bool WeaponChance(string stat)
    {
        int chance = StrikingHandLocal(stat);
        return chance > 0 && (chance >= 100 || MaimRandom.Next(100) < chance);
    }
}
