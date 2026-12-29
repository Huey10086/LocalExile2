using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's own stats in what its hits do beside the damage, and what it does and takes when hit: the ailments' chance
/// and duration, the stun, the thorns, and the part of a physical hit taken as a random element
/// (<see cref="Poe2HitStats"/> has the client's sums). Off with Game_POE2_HIT_STATS=0.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The default of each session's <see cref="HitStats"/> (env Game_POE2_HIT_STATS=0 turns it off).</summary>
    public static bool HitStatsDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIT_STATS") != "0";

    /// <summary>Whether the player's own ailment, stun, thorns and freeze threshold stats count.</summary>
    public bool HitStats { get; set; } = HitStatsDefault;

    // A stat of a hit: the player's own, the skill's and its supports', as one skill context of the client holds them.
    private Func<string, int> HitStatOf(Func<string, int> skill, SkillModifiers mods, double now, int target = -1)
    {
        if (!HitStats) return _ => 0;
        if (_minionAilments) return id => skill(id) + mods.Stat(id);   // a djinn's hit: none of the player's own increases
        var own = CombatStatsLocked(now);
        return target < 0 ? id => S(own, id) + skill(id) + mods.Stat(id) : id => S(own, id) + skill(id) + mods.Stat(id) + AddedAgainst(target, id, now);
    }

    // The increase of the stun an attack's hit puts on beside the player's own (StunMonster), set for the hit: its weapon's
    // (main_hand_hit_damage_stun_multiplier_+% of the client's 0x1427e1e50, the weapon's own local stat), the arrow's and the gem's.
    private int _hitStunIncrease;
    private bool _hitCritical;

    // "Causes Double Stun Buildup" of the weapon that hits (ours: twice what all increases give).
    private bool _hitStunDoubled;

    // "All Damage from Hits with this Weapon Contributes to Pin Buildup": as base_all_damage_can_pin does for a skill.
    private bool _hitAllPins;

    // "{0}% increased Immobilisation Buildup with Ambushing Skills": one sum with the others, the ballistas' and the hazards' (0x1427f9b80).
    private int AmbushBuildup(uint skillId) => Ambushes(skillId) ? BagStat("ambushing_skill_immobilisation_buildup_+%") : 0;

    // The hit's damage_counts_as_hazard_damage (0x142781fa0), and what the immobilisation's sum (0x1427f9b80) adds for it.
    private const string HazardBuildup = "hazard_hit_damage_immobilisation_multiplier_+%";
    // In debuff_slow_magnitude_+% (0x142817070) for such a hit.
    private const string HazardSlow = "hazard_base_debuff_slow_magnitude_+%";
    private static bool OfHazard(IEnumerable<string> flags, SkillModifiers m) => flags.Contains("is_hazard") || m.SkillTypes.Contains("TriggeredByTrap");

    // What a ballista's skill has, and what the same sum adds for it.
    private const string Ballistified = "base_skill_is_ballistified", BallistaBuildup = "ballista_hit_damage_immobilisation_multiplier_+%";

    // What the immobilisation's sum has for the use alone; its pin takes it from here while the hit lands.
    private int _hitImmobilisation;
    private int UsesImmobilisation(AttackUse? use, int set, double now) => use is null ? 0
        : (OfHazard(use.FlagsOf(set), use.Modifiers) ? S(CombatStatsLocked(now), HazardBuildup) : 0) + (use.ByBallista ? S(CombatStatsLocked(now), BallistaBuildup) : 0);

    // "Modifiers to Stun Buildup apply to Freeze Buildup instead for Parry": the increases and the skill's own more (ours: the client
    // only names the stat, 0x1411eff14).
    private bool StunIsFreeze(IEnumerable<string> flags, double now) => S(CombatStatsLocked(now), "parry_modifiers_to_stun_buildup_instead_apply_to_freeze") != 0 && flags.Contains("base_skill_applies_parry");

    private int StunIncrease(AttackUse? use, int set, bool projectile, double now) => !HitStats ? 0
        : use is not null && StunIsFreeze(use.FlagsOf(set), now) ? -S(CombatStatsLocked(now), "hit_damage_stun_multiplier_+%")   // PlayerStunFactor's
        : StrikingHandLocal("local_hit_damage_stun_multiplier_+%") + (_hitArrow == Arrows.Blunt ? ArrowStun : 0)
            + (WeaponWord is "mace" or "quarterstaff" ? S(CombatStatsLocked(now), WeaponWord + "_hit_damage_stun_multiplier_+%") : 0)
            + UsesImmobilisation(use, set, now)
            + (use is { Ambushing: true, Actor: null } ? AmbushBuildup(use.SkillId) : 0)
            + (projectile ? S(CombatStatsLocked(now), "projectile_hit_damage_stun_multiplier_+%") : 0)
            + (_stunHitMelee ? S(CombatStatsLocked(now), "melee_hit_damage_stun_multiplier_+%") : 0)      // virtual_main_hand_hit_damage_stun_multiplier_+%
            + (use?.ByTotem == true ? TotemStunIncrease(now) : 0)
            + (use?.Has(0, "base_skill_applies_parry") == true ? S(CombatStatsLocked(now), "parry_hit_damage_stun_multiplier_+%") : 0)      // by its text
            + (use is null ? 0 : use.Value(set, "hit_damage_stun_multiplier_+%") + use.Modifiers.Stat("hit_damage_stun_multiplier_+%") + use.Modifiers.Stat("hit_damage_immobilisation_multiplier_+%"));

    // The client's 0x1427e1bd0: hit_damage_stun_multiplier_+% on the stun of the player's own hits (not its minions').
    private double PlayerStunFactor(int i, double now) => !HitStats || _hitBy is not null ? 1
        : Math.Max(0, 1 + (S(CombatStatsLocked(now), "hit_damage_stun_multiplier_+%") + S(CombatStatsLocked(now), "hit_damage_immobilisation_multiplier_+%") + AddedAgainst(i, "hit_damage_immobilisation_multiplier_+%", now) + _hitStunIncrease) / 100.0)
            // combined_hit_damage_stun_multiplier_+%_final_with_crits.
            * (_hitCritical ? 1 + S(CombatStatsLocked(now), "passive_overwhelming_strike_hit_damage_stun_multiplier_+%_final_with_crits") / 100.0 : 1) * (_hitStunDoubled ? 2 : 1) * ImmobilisationMore();

    /// <summary>The player's freeze threshold now.</summary>
    public double PlayerFreezeThreshold(double now) => !HitStats ? Math.Max(1, _maximumLife)
        : Poe2HitStats.FreezeThreshold(CombatStatsLocked(now), _maximumLife, CurrentSheet().Dexterity, _maximumEnergyShield, HasBuff(PlayerId, "chilled", now));

    // "{0}% increased Movement Speed while you have Energy Shield": the client's movement calculator (0x14263dc90) adds it to
    // the other increases unless currently_has_no_energy_shield, and likewise the others of Poe2ConditionalStats. What the sheet
    // holds of them now (CurrentSheet).
    private int _shieldMovementPercent;

    // A condition begun or ended (the shield gone or back ...), or the item that gives the stat changed: the sheet again.
    private IEnumerable<byte[]> ShieldMovementTick(double now)
    {
        int percent = HitStats ? ConditionalMovement(now) : 0;
        if (percent == _shieldMovementPercent) return [];
        _shieldMovementPercent = percent;
        return EquipmentStatsMessages();
    }

    // "{0}% of Physical Damage from Hits taken as Damage of a Random Element": one element a hit, before the mitigation.
    internal static List<(Poe2DamageType Type, int Amount)> TakenAsRandomElement(List<(Poe2DamageType Type, int Amount)> parts, int percent, Random random, Poe2DamageType from = Poe2DamageType.Physical)
    {
        percent = Math.Clamp(percent, 0, 100);
        int physical = parts.Where(p => p.Type == from).Sum(p => p.Amount);
        int moved = (int)Math.Round(physical * percent / 100.0, MidpointRounding.AwayFromZero);
        if (moved <= 0) return parts;
        var element = random.Next(3) switch { 0 => Poe2DamageType.Fire, 1 => Poe2DamageType.Cold, _ => Poe2DamageType.Lightning };
        var taken = parts.Where(p => p.Type != from && p.Type != element).ToList();
        if (physical > moved) taken.Insert(0, (from, physical - moved));
        taken.Add((element, moved + parts.Where(p => p.Type == element).Sum(p => p.Amount)));
        return taken;
    }

    // The hit being given is not lessened by armour.
    private bool _ignoresArmour;

    private int BodyArmourThorns(int permyriad) => UnmetRows().Contains(Poe2Equipment.BodyArmourRow) ? 0 : (int)((long)WornBodyArmour() * permyriad / 10_000);

    // The stats the player's thorns are worked out from; null without any. `draw`: as OffenceBag.
    private Dictionary<string, int>? ThornsBag(double now, bool draw = true)
    {
        if (!HitStats || !OffenceCalc || !MayHaveThorns(now)) return null;
        var bag = OffenceBag(null, null, now, draw);
        // "Gain Physical Thorns damage equal to {0}% of Item Armour on Equipped Body Armour": in hundredths of a percent.
        if (S(bag, "base_body_armour_permyriad_to_gain_as_physical_thorns_damage") is > 0 and var ofArmour && BodyArmourThorns(ofArmour) is > 0 and var gained)
            foreach (string end in new[] { "minimum", "maximum" }) bag[$"thorns_{end}_base_physical_damage"] = S(bag, $"thorns_{end}_base_physical_damage") + gained;
        AddFormThorns(bag);
        AddPlateThorns(bag);
        return Poe2HitStats.HasThorns(bag) ? bag : null;
    }

    // KeywordPopups row 199: "you inherently Retaliate against Melee Attack Hits, dealing your Thorns damage to the enemy that
    // Hit you". After the i-th monster's melee attack, unless it was evaded (a blocked hit is still one). The damage is a
    // hit's, neither an attack's nor a spell's: no accuracy, the monster's defences and the ailments of its types.
    private IEnumerable<byte[]> Retaliate(int i, double now, bool own = false)
    {
        if (!HitStats || !OffenceCalc || !own && LastDefence is DefenceOutcome.Evaded or DefenceOutcome.Rolled || _playerLife <= 0 || !MonsterAlive(i)) yield break;
        foreach (var m in DealThorns(i, now)) yield return m;
        if (!own) foreach (var m in ArmOnRetaliation(now)) yield return m;
    }

    private bool MayHaveThorns(double now) => _plates > 0 || Shapeshifted || Poe2HitStats.HasThorns(CombatStatsLocked(now)) || S(CombatStatsLocked(now), "base_body_armour_permyriad_to_gain_as_physical_thorns_damage") > 0;

    // A hit of the player's Thorns damage on the i-th monster: a retaliation, a blow of its own, a support's (Barbs, Quill Burst) or a
    // Runic Plate's backlash.
    private IEnumerable<byte[]> DealThorns(int i, double now)
    {
        if (!MonsterAlive(i) || ThornsBag(now) is not { } bag) yield break;
        var parts = DamagePoe2.From(t =>
        {
            var (low, high) = Poe2HitStats.Thorns(bag, t.ToString().ToLowerInvariant(), _thornsOffences);
            int roll = _random.Next(low, high + 1);
            // "Thorns Damage is Lucky against targets with Fully Broken Armour".
            return Keystone("thorns_damage_is_lucky_against_enemies_with_fully_broken_armour") && MonsterArmourFullyBroken(i, now) ? Math.Max(roll, _random.Next(low, high + 1)) : roll;
        });
        var spirit = SpiritHitMore(i, now);
        double critical = ThornsCritical(bag);
        parts = DamagePoe2.From(t => parts[t] * spirit[t] * critical);
        foreach (var m in ThornsHit(i, parts, bag, now)) yield return m;
    }

    // A hit of thorns, with its critical hit and the player's own "more" in it already; `bag`: the player's stats, null for a totem's own thorns.
    private IEnumerable<byte[]> ThornsHit(int i, DamagePoe2 parts, Dictionary<string, int>? bag, double now)
    {
        if (parts.Total <= 0) yield break;
        NoteHitSkill(i, 0);
        var dealt = parts;
        int had = _monsterLife[i];
        _ignoresArmour = bag is not null && Poe2PassiveStats.Enabled && Roll(S(bag, "thorns_damage_has_%_chance_to_ignore_armour"));
        if (CombatRules) parts = MitigateAttack(i, 0, new AttackRoll((int)Math.Round(parts.Total), 0, null), parts, now);
        _ignoresArmour = false;
        foreach (var m in WithChaosShare(parts.Chaos, parts.Total, () => WithParts(parts, () => DamageMonster(i, WholeHit(parts.Total), now, mitigated: CombatRules)), parts.Physical, parts.Cold)) yield return m;
        if (MonsterTrace is not null) { TraceParts(i, parts, false); TraceHit(i, "thorns", PlayerCellAt(now), had, now); }
        // "{0}% of Thorns Damage Leeched as Life" (base_life_leech_from_all_thorns_damage_permyriad).
        if (bag is not null && Poe2PassiveStats.Enabled && S(bag, "base_life_leech_from_all_thorns_damage_permyriad") is > 0 and var leech && S(bag, "base_cannot_leech") == 0 && S(bag, "base_cannot_leech_life") == 0)
            foreach (var m in Leech(InstanceCombatPoe2.LifePool, Math.Round((double)Poe2CombatRules.LeechDamage(DealtTo(i, had))) * Poe2CombatRules.LeechFactor(MonsterLeechResistance(i)) * RavenousLeech(i, now) * leech / 10_000.0)) yield return m;
        if (_monsterLife[i] <= 0) yield break;
        var rolled = DamagePoe2.Types.Where(t => dealt[t] >= 0.5).Select(t => (SpellType(t), (int)Math.Round(dealt[t]))).ToList();
        foreach (var m in ApplyHitAilments(0, _ => 0, _ => false, new SkillModifiers(), i, rolled, now, attack: false)) yield return m;
    }
}
