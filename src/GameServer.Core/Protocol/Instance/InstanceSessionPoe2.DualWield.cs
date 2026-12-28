using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Attacks with a weapon in each hand. Most swing one hand a use, the one the client times the swing with
/// (<see cref="Poe2AttackTime.UsesMainHand"/>, 0x141a4ef50), and deal that hand's damage, accuracy and critical hits. A skill whose
/// stat set has display_skill_hits_with_both_weapons_when_dual_wielding strikes with both: "While Dual Wielding, both weapons hit with
/// {0}% less damage" (active_skill_damage_+%_final_while_dual_wielding). That these are two hits, each with its own rolls, is by Path of
/// Building (doubleHitsWhenDualWielding); the client only shows them. Molten Blast (double_number_of_projectiles_from_dual_wielding)
/// "fires twice as many Projectiles distributed between your weapons": they take turns; that the main hand's is the first is inferred.
/// The client has each calculator of the main hand for the off hand too, the same but for the names (67 of 83 run alike with
/// main_hand and off_hand changed about; the others differ by the stats of a shield, of bare hands and of a few uniques:
/// Agents/docs/poe2-offence-calc.md). So the off hand's hit is the main hand's calculation with the names changed about.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BothWeapons = "display_skill_hits_with_both_weapons_when_dual_wielding",
        // Which attacks of a sequence do, one digit each: Shadow Assault 13, Haemorrhage 1, Perforate 23.
        BothWeaponsAt = "display_attack_X_hits_with_both_weapons_while_dual_wielding",
        TwiceTheProjectiles = "double_number_of_projectiles_from_dual_wielding";

    // The use as the hands take it: the off hand's alone, with the off hand's beside it, or as it is.
    private AttackUse InHand(AttackUse use, double now)
    {
        if (!Poe2Build.Is100 || use.Typed is null || !MainHandUsable || !OffHandUsable(use.SkillId) || OffHandWeapon is not { Weapon: not null } off) return use;
        bool both = use.FlagsOf(0).Contains(BothWeapons) || use.Gem.Effect.Id == SandblastEffect || Enumerable.Range(1, Math.Max(0, use.Count - 1)).Any(s => use.OwnFlag(s, BothWeapons));
        if (use.Gem.Effect.Id == BladeOfNight) both = use.Ambushing;   // its further sets are the Ambushing strike's
        bool some = use.Own(0, BothWeaponsAt) is > 0, main = Poe2AttackTime.UsesMainHand(Poe2AttackTime.HandTag.None, true, true, use.Sequence);
        bool shared = HitDebuffs && use.FlagsOf(0).Contains(TwiceTheProjectiles);
        if (!both && !some && !shared && main) return use;
        var hand = Poe2StartingSkills.MainHandStats(ClassRow, off);
        var other = WithPlayerDamage(use with { OffHand = true, Typed = null, Growth = null, Hand = InstanceGemsPoe2.DamageRange(hand) }, now, hand);
        return other.Typed is null ? use : some ? main ? use with { Other = other } : other with { Other = use }
            : both || shared ? use with { Other = other } : other;
    }

    // The hand that throws this projectile of a volley.
    private static AttackUse ThrowerOf(AttackUse use, int projectile) =>
        projectile % 2 == 1 && use.Other is { } other && use.FlagsOf(0).Contains(TwiceTheProjectiles) ? other : use;

    // The use as this attack of its sequence (0 the first).
    private static AttackUse AsAttack(AttackUse use, int part) =>
        use.Other is not null && use.Own(0, BothWeaponsAt) is > 0 and var attacks
            && attacks.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains((char)('1' + part)) ? use with { Both = true } : use;

    // The hit of the other weapon that lands with one of this set: its use and range. `maximum` is what the first hit's caller made of
    // the set's damage (a hit's own percentage, an area's share), and the second is the same part of its own.
    private static (AttackUse Use, int Minimum, int Maximum)? OffHandHit(AttackUse? use, int set, int maximum)
    {
        if (use?.Other is not { } other || !use.Both && !use.Has(set, BothWeapons) && !use.Has(set, DiskBothHands)) return null;
        var (_, whole) = use.Damage(set);
        var (low, high) = other.Damage(set);
        double part = whole > 0 ? maximum / (double)whole : 1;
        return (other, (int)Math.Round(low * part, MidpointRounding.AwayFromZero), (int)Math.Round(high * part, MidpointRounding.AwayFromZero));
    }

    // Whether the hit that is being dealt is the off hand's.
    private bool _offHandStrikes;

    private IEnumerable<byte[]> Strike(bool offHand, IEnumerable<byte[]> hit)
    {
        if (offHand == _offHandStrikes) return hit;
        bool before = _offHandStrikes;
        _offHandStrikes = offHand;
        try { return hit.ToList(); }
        finally { _offHandStrikes = before; }
    }

    // A local stat of the weapon whose hit is being dealt (the main hand's outside of one).
    private int StrikingHandLocal(string id) => WeaponLocal(_offHandStrikes ? Poe2Equipment.OffRow(_weaponSet) : Poe2Equipment.MainRow(_weaponSet), id);

    // A quiver's own local stat (The Thaumic Draw, "Leeches {0}% of Physical Damage as Mana"): of the bow's hits, as a quiver strikes with
    // nothing itself (inferred).
    private int QuiverLocal(string id) => !_offHandStrikes && OffHand?.ClassName == "Quiver" ? WeaponLocal(Poe2Equipment.OffRow(_weaponSet), id) : 0;

    // A stat of one hand under the other's name; any other as it is.
    private static string OtherHand(string id) => id.Contains("main_hand", StringComparison.Ordinal) ? id.Replace("main_hand", "off_hand", StringComparison.Ordinal)
        : id.Replace("off_hand", "main_hand", StringComparison.Ordinal);

    // The calculators' inputs for a hit of the off hand: every stat of one hand under the other's name, and the off hand's weapon as
    // the one that strikes. `record`: its damage by type (Poe2StartingSkills.MainHandStats).
    private Dictionary<string, int> OfOffHand(Dictionary<string, int> bag, IReadOnlyList<(uint Key, int Value)>? record)
    {
        var t = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, v) in bag) t[OtherHand(id)] = v;
        if (OffHandWeapon is not { Weapon: { } weapon } off) return t;
        byte row = Poe2Equipment.OffRow(_weaponSet);
        t["has_main_hand_weapon"] = t["has_main_hand_weapon_stats"] = 1;
        t["main_hand_weapon_type"] = t["main_hand_wieldable_type"] = off.Wieldable ?? 0;
        t["off_hand_wieldable_type"] = MainHandClass;
        t["main_hand_weapon_critical_strike_chance"] = t.GetValueOrDefault(WeaponCriticalOverride) is > 0 and var instead ? instead : weapon.Critical;
        t["main_hand_weapon_accuracy_rating"] = WeaponLocal(row, "local_accuracy_rating");
        t["main_hand_no_critical_strike_multiplier"] = WeaponLocal(row, "local_no_critical_strike_multiplier");
        t["main_hand_local_critical_strike_multiplier_+"] = WeaponLocal(row, "local_critical_strike_multiplier_+");
        t["main_hand_base_weapon_attack_duration_ms"] = weapon.AttackMs;
        if (record is null) return t;
        foreach (var (type, keys) in InstanceGemsPoe2.DamageKeys)
        {
            string name = type.ToString().ToLowerInvariant();
            t[$"main_hand_weapon_minimum_{name}_damage"] = record.FirstOrDefault(s => s.Key == keys.Min).Value;
            t[$"main_hand_weapon_maximum_{name}_damage"] = record.FirstOrDefault(s => s.Key == keys.Max).Value;
        }
        return t;
    }
}
