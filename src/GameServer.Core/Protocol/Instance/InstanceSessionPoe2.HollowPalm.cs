using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Hollow Palm Technique (keystone_hollow_palm_technique): with both hands empty, attacks a quarterstaff can make are made without one.
/// The client's calculators (1.0, build 27491293): skill_gets_hollow_palm_bonuses 0x1427cbf80 asks for the keystone, empty hands and an
/// attack whose weapon requirement is empty or takes a quarterstaff; the base damage is then the skill level's (0x1427cbd10, the table
/// FlatPhysicalDamageValues), the attack speed 1 % final per 75 evasion of the armour worn (0x1427cbc10) and the critical chance 10
/// permyriad more per 10 energy shield of it (0x1427cbc90), which joins the attacks' additional chance (0x142740b65).
/// </summary>
public static class HollowPalmPoe2
{
    public const string Keystone = "keystone_hollow_palm_technique", Speed = "hollow_palm_technique_skill_attack_speed_+%_final_from_keystone";

    public const int QuarterstaffWieldable = 16;

    public static bool Fits(Poe2Gems.Gem gem) => gem.Effect.Is("Attack") && AttacksPoe2.WeaponAllows(gem, QuarterstaffWieldable);

    /// <summary>The bare hand with the damage of the skill's level, for an attack that fits; else the hand as it is.</summary>
    public static InstanceGemsPoe2.Hand? HandOf(Poe2Gems.Gem gem, int level, InstanceGemsPoe2.Hand? hand)
    {
        if (hand?.Palm is not { Count: > 0 } palm || !Fits(gem)) return hand;
        var (low, high) = palm[Math.Clamp(level, 1, palm.Count) - 1];
        var stats = (hand.Stats ?? []).ToDictionary(s => s.Key, s => s.Value);
        foreach (var keys in InstanceGemsPoe2.DamageKeys.Values) { stats.Remove(keys.Min); stats.Remove(keys.Max); }
        foreach (var (key, value) in Poe2StartingSkills.WeaponStats(low, high,
            stats.GetValueOrDefault(Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs, Poe2StartingSkills.UnarmedAttackMs),
            stats.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumAttackDistance, Poe2StartingSkills.UnarmedAttackDistance))) stats[key] = value;
        return hand with { Stats = [.. stats.Select(s => (s.Key, s.Value))] };
    }
}

public sealed partial class InstanceSessionPoe2
{
    // both_hands_are_empty with the keystone.
    private bool HollowPalm => WornType(Poe2Equipment.MainRow(_weaponSet)) is null && OffHand is null && Keystone(HollowPalmPoe2.Keystone);

    // The defences of the armour worn: helmet, body armour, gloves and boots (0x1427f6770 and 0x1427f65a0; the shield is none here).
    private static readonly byte[] PalmRows = [Poe2Equipment.HelmRow, Poe2Equipment.BodyArmourRow, Poe2Equipment.GlovesRow, Poe2Equipment.BootsRow];

    private int PalmSpeed() => HollowPalm ? PalmRows.Sum(row => StalkingPanther(row, WornDefences(row).Evasion)) / 75 : 0;

    private int PalmCritical() => HollowPalm ? PalmRows.Sum(row => WornDefences(row).EnergyShield) / 10 * 10 : 0;
}
