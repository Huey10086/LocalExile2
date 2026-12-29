using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The damage of an attack gem's hits as the client's calculators make it (<see cref="Poe2OffenceStats"/>), for every stat
/// set of the gem: the weapon's own damage by type and the skill's share of it, the damage the worn items add, the skill's
/// conversion, and the increases of the tree, the items and the quests; then the supports. Before, a gem attack dealt the
/// weapon's damage times the gem's share, whatever the character's tree and gear said, and its elemental part was split as
/// physical. Off with Game_POE2_OFFENCE_CALC=0 (<see cref="OffenceCalc"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>An attack's hit damage range by type.</summary>
    internal sealed record TypedAttackDamage(DamagePoe2 Minimum, DamagePoe2 Maximum)
    {
        public (int Minimum, int Maximum) Whole => ((int)Math.Round(Minimum.Total), (int)Math.Round(Math.Max(Minimum.Total, Maximum.Total)));

        // Where a roll stands at 0 to 1 of the way from the least to the most.
        public DamagePoe2 At(double share) => DamagePoe2.From(t => Minimum[t] + (Maximum[t] - Minimum[t]) * Math.Clamp(share, 0, 1));

        // A roll between the two, by type: each type stands where the whole does in its range.
        public DamagePoe2 Split(double damage)
        {
            double low = Minimum.Total, high = Math.Max(low, Maximum.Total);
            if (high <= 0) return DamagePoe2.Of(DamageType.Physical, damage);
            var rolled = At(high > low ? (damage - low) / (high - low) : 1);
            return rolled.Total <= 0 ? DamagePoe2.Of(DamageType.Physical, damage) : DamagePoe2.From(t => damage * rolled[t] / rolled.Total);
        }
    }

    // The use with its damage from the player's stats at the use (a snapshot: a buff that ends while the arrow flies counts).
    internal AttackUse WithPlayerDamage(AttackUse use, double now, IReadOnlyList<(uint Key, int Value)>? hand = null)
    {
        if (!OffenceCalc || use.Ammo) return use;
        bool empowered = !use.Shown && (use.Divine || _empoweredUse && _empoweredSkill == use.SkillId || _temperedUse == use.SkillId || use.Bursts || use.Mantra is not null || _emergencyShot || use.AnyBoost);
        var staff = StaffLightning(now);
        var (sword, awe) = (SwordPhysical(now), AweLightning(now));
        var soaked = BloodSoakedDamage(use);
        use = WithLunaris(use with { Empowered = empowered || use.Runic, Ambushing = Ambushes(use.SkillId) });
        // The hand without the supports' damage (a gem's own record has it in already): the supports come after the skill's
        // conversion, on the types it makes.
        var ownHand = _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId)?.HandStats;
        IReadOnlyList<(uint Key, int Value)>? record = hand ?? ownHand ?? HandOf(_player.Skills).Stats;
        int Of(uint key) => record!.FirstOrDefault(s => s.Key == key).Value;
        // An ammunition's record has the supports that fit loading in it, the use those that fit the shot: the hand it was made from takes the
        // use's. Any other record that was not made from that hand stands for itself, its supports in it (a trap's: they fit the throw,
        // not what goes off).
        bool supported = use.OffHand || hand is null && ownHand is not null && IsAmmunition(use.SkillId) || record is not null && InstanceGemsPoe2.SupportedStats(record, _flasksConsumed.ContainsKey(use.SkillId) || _bountied.ContainsKey(use.SkillId) ? RecordModifiers(use.SkillId) : use.Modifiers) is { } made
            && InstanceGemsPoe2.DamageKeys.Values.Sum(k => made.FirstOrDefault(s => s.Key == k.Max).Value) == use.Weapon.MaximumDamage;
        if (!supported && hand is null) record = _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId)?.Stats;
        if (record is null) return use;
        var weapon = use.Weapon with
        {
            MinimumDamage = InstanceGemsPoe2.DamageKeys.Values.Sum(k => Of(k.Min)), MaximumDamage = InstanceGemsPoe2.DamageKeys.Values.Sum(k => Of(k.Max)),
        };
        if (weapon.MaximumDamage <= 0 && hand is null) return use;
        var bag = OffenceBag(use.OffHand ? null : weapon, use.OffHand ? null : record, now, draw: !use.Shown);
        if (use.OffHand) bag = OfOffHand(bag, record);
        int held = use.OffHand ? OffHandWeapon?.Wieldable ?? 0 : MainHandClass;
        if (!use.Shown) GainAsRandomElement(bag);
        void Add(string id, int v) => bag[id] = bag.GetValueOrDefault(id) + v;
        Add("damage_+%", ConditionalAttackIncrease(bag, use, now) + use.Modifiers.ConnectedDamage);
        // A warcry's "Empowered Attacks Gain {0}% of damage as extra Fire/Chaos damage" adds up with the player's other gains, before
        // the increases of the type it makes. So does the fire of Forged in Flame.
        Add("non_skill_base_all_damage_%_to_gain_as_fire", use.FireGain);
        Add("non_skill_base_all_damage_%_to_gain_as_chaos", use.ChaosGain);
        // A Charged Shot and Volt; Quench with its Frenzy Charge.
        Add(LightningGain, use.LightningGain);
        Add(ColdGain, use.ColdGain);
        if (use.Runic) (bag["slam_has_runic_boost"], bag["non_skill_base_all_damage_%_to_gain_as_physical"]) = (1, bag.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical") + use.Modifiers.Stat(RunicGain));
        // The form its own action puts the player in, which starts after this: its hits land in that form.
        if (FormFor(use.SkillId) is { } form) bag["is_shapeshifted"] = form == Poe2ShapeShiftForm.Human ? 0 : 1;
        if (use.Ambushing) bag[AmbushingFlag] = 1;
        if (use.Ambushing && _darknessUsed.TryGetValue(use.SkillId, out int darkness)) bag["virtual_attack_hit_damage_+%_final_from_darkness"] = DarknessPoe2.MoreDamage(darkness);
        if (use.Combat is { } cost && Poe2PassiveStats.Costs(PassiveStatBag(), cost, use.Gem.Effect.Types).Life is > 0 and var lifeCost) bag["life_cost"] = lifeCost;
        Add("non_skill_base_all_damage_%_to_gain_as_physical", use.PhysicalGain);
        // By its text: the attacks an Ancestral Boost is on.
        if (use.Boosted) Add("damage_+%", bag.GetValueOrDefault("ancestral_boosted_attack_damage_+%"));
        // virtual_apply_modifiers_to_damage_with_shades (0x14282f240): the server's to say for what a Shade does.
        if (use.WithShades || use.Has(0, "skill_used_by_demon_shade") || use.Has(0, "apply_modifiers_to_damage_with_shades")) bag["virtual_apply_modifiers_to_damage_with_shades"] = 1;
        // Spectral Shades (InstanceSessionPoe2.StealthNodes.cs).
        if ((use.WithShades || use.Has(0, "skill_used_by_demon_shade")) && BagStat("your_shades_are_spectral") != 0) Add("non_skill_base_physical_damage_%_to_convert_to_chaos", 100);
        Add("damage_+%", use.Infused);
        Add("damage_+%", use.EmpoweredDamage);
        if (ForArmed("hazard_damage_+%_per_second_while_armed_up_to_100%") is > 0 and var waited) Add("damage_+%", waited);
        // "Skills deal {0}% increased Damage per Combo consumed, up to 40%" (combined_attack_all_damage_+%, 0x1426c2e00).
        if (use.ComboSpent > 0) Add("attack_damage_+%", Math.Clamp(use.ComboSpent * bag.GetValueOrDefault("combo_finisher_damage_+%_up_to_40%"), 0, 40));
        // "{0}% increased Damage with Shield Skills per 2% Chance to Block Attack Damage": by its text, for each whole 2 %.
        if (use.Gem.Is("ShieldSkill") && bag.GetValueOrDefault("damage_+%_with_shield_skills_per_2%_attack_block") is var perTwo and not 0) Add("damage_+%", perTwo * (int)(PlayerBlockChance(now) / 2));
        if (use.AfterParry != 0) Add("damage_+%", use.AfterParry);
        if (use.AnyBoost) bag["action_is_boosted"] = 1;
        // The increases of totem damage are the calculator's (virtual_totem_damage_+%). The bolts of the ballistas have the flag in their
        // data, a grenade a totem throws has it only here.
        if (use.ByTotem) bag["skill_used_by_totem"] = 1;
        if (use.Frenzied) bag["skill_has_consumed_frenzy_charge"] = 1;
        // By its text, no calculator reads it: Parry's own damage.
        if (use.Has(0, "base_skill_applies_parry")) Add("damage_+%", bag.GetValueOrDefault("parry_damage_+%"));
        var shield = use.Gem.Is("ShieldSkill") ? OffHandDefences() : default;
        var known = new Dictionary<(int, int, int, FlameWallAddedPoe2?, string), TypedAttackDamage?>();
        TypedAttackDamage? Typed(int set, int multiplier) => With(set, multiplier, 0);
        // The hit by type with the increase and the gains its target gives it, where its roll stands (`at`): each type grows as its own
        // range does there; one the hit has none of until then is that share of the whole hit.
        DamagePoe2 Growth(int set, int increase, Dictionary<string, int>? adds, DamagePoe2 of, double at) => Grown(set, increase, adds, of, at, null);
        DamagePoe2 Grown(int set, int increase, Dictionary<string, int>? adds, DamagePoe2 of, double at, FlameWallAddedPoe2? wall)
        {
            // At the set's own multiplier: the ends of the hit's range are whole at that one, and against ends of another one the share is a little off.
            int multiplier = TypesRoundedDown && use.Multiplier(set) is not 0 and var own ? own : 10000;
            var (without, with) = (With(set, multiplier, 0, null, wall)!.At(at), With(set, multiplier, increase, adds, wall)!.At(at));
            return DamagePoe2.From(e => without[e] > 0 ? of[e] * with[e] / without[e]
                : of[e] + (without.Total > 0 ? of.Total * with[e] / without.Total : 0));
        }
        DamagePoe2 Gained(int set, List<(string Stat, int Value)> gains, FlameWallAddedPoe2? wall)
        {
            var adds = gains.GroupBy(g => g.Stat).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
            var (without, with) = (With(set, 10000, 0, null, wall)!, With(set, 10000, 0, adds, wall)!);
            double whole = without.Maximum.Total;
            return DamagePoe2.From(e => whole > 0 ? (with.Maximum[e] - without.Maximum[e]) / whole : 0);
        }
        DamagePoe2 GainedFlat(int set, AddedOnWay added, double at)
        {
            int multiplier = use.Multiplier(set);
            var adds = new Dictionary<string, int>();
            AddOnWay(adds, added);
            var (without, with) = (With(set, multiplier, 0)!.At(at), With(set, multiplier, 0, adds)!.At(at));
            return DamagePoe2.From(e => without.Total > 0 ? (with[e] - without[e]) / without.Total : 0);
        }
        TypedAttackDamage? With(int set, int multiplier, int increase, Dictionary<string, int>? adds = null, FlameWallAddedPoe2? wall = null)
        {
            // What this use's targets add is mostly the same for each of them: worked out once for each kind of target.
            string gains = adds is null ? "" : string.Join(';', adds.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={a.Value}"));
            if (known.TryGetValue((set, multiplier, increase, wall, gains), out var made))
            {
                if (KeptCheck.Now) KeptCheck.Same("a use's damage", made, Make(set, multiplier, increase, adds, wall));
                return made;
            }
            return known[(set, multiplier, increase, wall, gains)] = Make(set, multiplier, increase, adds, wall);
        }
        TypedAttackDamage Make(int set, int multiplier, int increase, Dictionary<string, int>? adds, FlameWallAddedPoe2? wall)
        {
            var t = new Dictionary<string, int>(bag, StringComparer.Ordinal);
            wall?.AddTo(t);
            foreach (var (id, v) in use.StatsOf(set)) t[id] = t.GetValueOrDefault(id) + v;
            foreach (var (id, v) in adds ?? []) t[id] = t.GetValueOrDefault(id) + v;
            if (use.IceTips is { } tips)
            {
                const string ToCold = "non_skill_base_physical_damage_%_to_convert_to_cold";
                t[ToCold] = t.GetValueOrDefault(ToCold) + tips.Converts;
            }
            if (empowered || use.IceTips is not null || t.GetValueOrDefault("all_attacks_count_as_exerted") != 0) t["is_empowered_attack"] = 1;
            // is_holyflame_boosted: in the sum of the conversion that is not the skill's own, so what it makes takes the increases of fire (0x142659f1e).
            if (use.Boost == StrikeBoost.Holyflame) t["non_skill_base_physical_damage_%_to_convert_to_fire"] = t.GetValueOrDefault("non_skill_base_physical_damage_%_to_convert_to_fire") + 100;
            if (use.Boost == StrikeBoost.Lunaris) t["non_skill_base_physical_damage_%_to_convert_to_cold"] = t.GetValueOrDefault("non_skill_base_physical_damage_%_to_convert_to_cold") + 100;
            AddWeaponDamage(t, now, use.OffHand);
            if (WithWeapon(use, set)) AddUniqueWeaponDamage(t, use.OffHand);
            SpellDamageForAttacks(t);
            if (use.Added is { } added) foreach (var (id, v) in added) t[id] = t.GetValueOrDefault(id) + v;
            if (supported) foreach (var (id, v) in use.Modifiers.CalculatorStats) t[id] = t.GetValueOrDefault(id) + v;
            Poe2SkillFlags.Apply(t, use.Gem.Effect.Types, use.FlagsOf(set), held);
            AddUnarmed(t);
            AddSkillGains(t, use.Gem, use.Gem.Effect.Types);
            // An attack without a weapon whose bare hands have the values of "nothing" and that brings none: the hand's damage is not in it
            // (the explosion of the Herald of the Royal Queen). A set whose levels are nothing but a share of the damage (Shocking Rift, Deadly Current,
            // Explosive Growth) is a share of the weapon's: the stat speaks of bare hands alone (0x1427cae30).
            if (use.Gem.Is("NonWeaponAttack") && use.Has(set, "replace_main_hand_unarmed_attack_stats_with_nothing_type")
                && (MainHand?.Attack is null || !use.Gem.Levels.Any(l => l.Combat?.Sets?.Any(s => s.Set == set && s.Multiplier != 0 && s.Weapon is not { Count: > 0 }) == true)))
                foreach (string type in Poe2OffenceCalc.Types) (t[$"main_hand_weapon_minimum_{type}_damage"], t[$"main_hand_weapon_maximum_{type}_damage"]) = (0, 0);
            // The weapon values the skill brings itself, a further set its own (InstanceGemsPoe2.OwnHand).
            if (use.Combat?.Sets?.FirstOrDefault(s => s.Set == set) is { Weapon.Count: > 0 } level)
            {
                // Instead of the item's, every type of it, as OwnHand has it.
                foreach (var type in InstanceGemsPoe2.DamageKeys.Keys.Select(k => k.ToString().ToLowerInvariant()))
                    (t[$"main_hand_weapon_minimum_{type}_damage"], t[$"main_hand_weapon_maximum_{type}_damage"]) = (0, 0);
                foreach (var (type, range) in level.Weapon)
                    (t[$"main_hand_weapon_minimum_{type}_damage"], t[$"main_hand_weapon_maximum_{type}_damage"]) = range;
                if (t.GetValueOrDefault(WeaponCriticalOverride) == 0) t["main_hand_weapon_critical_strike_chance"] = level.Critical;
            }
            if (use.Gem.Is("AppliesParried") && t.GetValueOrDefault("parry_physical_damage_%_to_convert_to_cold") is var cold and not 0)
                t["active_skill_base_physical_damage_%_to_convert_to_cold"] = t.GetValueOrDefault("active_skill_base_physical_damage_%_to_convert_to_cold") + cold;
            AddShieldDamage(t, shield);
            AddWardCost(t, use.Combat?.Ward ?? 0, use.Modifiers);
            AddCrystalGain(t, use.Modifiers);
            if (!use.Shown && _attackWard.GetValueOrDefault(use.SkillId) is > 0 and var ward)
                foreach (string end in new[] { "attack_minimum_added_physical_damage", "attack_maximum_added_physical_damage" }) t[end] = t.GetValueOrDefault(end) + ward;
            t["attack_minimum_added_cold_damage"] = t.GetValueOrDefault("attack_minimum_added_cold_damage") + use.ColdAdded.Minimum;
            t["attack_maximum_added_cold_damage"] = t.GetValueOrDefault("attack_maximum_added_cold_damage") + use.ColdAdded.Maximum;
            // "Added Physical Damage with Melee Attacks", which the client's sum reads itself (0x142673a60, 0x142674a50).
            if (IsMelee(use.Gem))
            {
                t["attack_minimum_added_physical_damage"] = t.GetValueOrDefault("attack_minimum_added_physical_damage") + t.GetValueOrDefault(MeleeAddedMinimum);
                t["attack_maximum_added_physical_damage"] = t.GetValueOrDefault("attack_maximum_added_physical_damage") + t.GetValueOrDefault(MeleeAddedMaximum);
            }
            t["attack_minimum_added_lightning_damage"] = t.GetValueOrDefault("attack_minimum_added_lightning_damage") + staff.Minimum + awe.Minimum;
            t["attack_maximum_added_lightning_damage"] = t.GetValueOrDefault("attack_maximum_added_lightning_damage") + staff.Maximum + awe.Maximum;
            t["attack_minimum_added_physical_damage"] = t.GetValueOrDefault("attack_minimum_added_physical_damage") + sword.Minimum + soaked.Least;
            t["attack_maximum_added_physical_damage"] = t.GetValueOrDefault("attack_maximum_added_physical_damage") + sword.Maximum + soaked.Most;
            if (use.PhysicalAdded > 0)
                foreach (string end in new[] { "attack_minimum_added_physical_damage", "attack_maximum_added_physical_damage" }) t[end] = t.GetValueOrDefault(end) + use.PhysicalAdded;
            // "Benefits granted by Archmage also apply to Attacks" (0x142661a54), as a spell's in PlayerOffenceLocked.
            if (t.GetValueOrDefault("archmage_affects_attacks") != 0 && !use.Gem.Is("Channel") && t.GetValueOrDefault(ArchmageGain) is > 0 and var archmage)
                t["non_skill_base_all_damage_%_to_gain_as_lightning"] = t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_lightning") + archmage;
            // What this use consumed: the calculators count the stats that ask for it.
            if (use.Perfect) t["perfectly_timed"] = 1;
            if (use.Stages is > 0 and var stages)
            {
                const string AsFire = "active_skill_base_all_damage_%_to_gain_as_fire";
                t[AsFire] = t.GetValueOrDefault(AsFire) + stages * t.GetValueOrDefault("detonating_arrow_all_damage_%_to_gain_as_fire_per_stage");
            }
            t["interum_has_consumed_enough_heat"] = use.Heated ? 1 : 0;
            t["lightning_strike_number_of_power_charges_consumed"] = use.PowerCharges;
            t["damage_+%"] = t.GetValueOrDefault("damage_+%") + increase;
            t["active_skill_attack_damage_+permyriad_final_from_gem"] = multiplier;
            var s = _offences.Of(t);
            DamagePoe2 Range(bool high) => DamagePoe2.From(type =>
                s.Damage("main_hand", type.ToString().ToLowerInvariant(), supported ? use.Modifiers.CalculatorMore(type, area: t.GetValueOrDefault("is_area_damage") != 0) : 1) is var (min, max) ? high ? Math.Max(min, max) : min : 0);
            var (low, top) = (Range(false), Range(true));
            if (BannerAttackMore * UnarmedMore * MountainAttackMore(now) is var more && more != 1) (low, top) = (DamagePoe2.From(e => low[e] * more), DamagePoe2.From(e => top[e] * more));
            return new TypedAttackDamage(Dealt(low), Dealt(top));
        }
        var dealt = use with { Typed = Typed, Growth = Growth, Gained = (set, gains) => Gained(set, gains, null), GainedFlat = GainedFlat };
        return dealt with
        {
            Walled = wall => dealt with { Typed = (set, multiplier) => With(set, multiplier, 0, null, wall), Growth = (set, increase, adds, of, at) => Grown(set, increase, adds, of, at, wall), Gained = (set, gains) => Gained(set, gains, wall) },
        };
    }

    // "3 to 5 Added Physical Damage per 15 Armour on Shield": the value times the shield's armour, over 15, in whole numbers
    // (the client's 0x142679764 to 0x142679865); the forms with other steps, defences and damage types the same way.
    internal static readonly (string Type, string Per, int Step, bool Armour, bool Evasion)[] ShieldDamage =
    [
        ("physical", "15_shield_armour", 15, true, false), ("physical", "5_shield_armour", 5, true, false),    // Raise Shield's bash
        ("physical", "5_shield_armour_and_evasion_rating", 5, true, true),      // Parry
        ("physical", "15_shield_armour_and_evasion_rating", 15, true, true),
        ("fire", "15_shield_armour", 15, true, false), ("fire", "15_shield_evasion", 15, false, true),         // Magma Barrier's spray
    ];

    private static void AddShieldDamage(Dictionary<string, int> t, (int Armour, int Evasion) shield)
    {
        // Penetrate, "Attacks using your Weapons have Added Physical Damage equal to {0}% of the Accuracy Rating on the Weapon"
        // (0x142674174: with a weapon, to the nearest).
        if (t.GetValueOrDefault("has_main_hand_weapon") != 0 && t.GetValueOrDefault("real_weapon_attack_added_physical_damage_%_of_weapon_item_accuracy") is not 0 and var share)
            foreach (string end in new[] { "minimum", "maximum" })
                t[$"attack_{end}_added_physical_damage"] = t.GetValueOrDefault($"attack_{end}_added_physical_damage")
                    + (int)MathF.Round(t.GetValueOrDefault("main_hand_weapon_accuracy_rating") * (share / 100f), MidpointRounding.AwayFromZero);
        foreach (string end in new[] { "minimum", "maximum" })
            foreach (var (type, per, step, armour, evasion) in ShieldDamage)
                if (t.GetValueOrDefault($"off_hand_{end}_added_{type}_damage_per_{per}") is not 0 and var each)
                    t[$"attack_{end}_added_{type}_damage"] = t.GetValueOrDefault($"attack_{end}_added_{type}_damage")
                        + each * ((armour ? shield.Armour : 0) + (evasion ? shield.Evasion : 0)) / step;
    }

    // The armour and evasion the item in the off hand gives, with its quality and its own mods.
    private (int Armour, int Evasion) OffHandDefences() =>
        OffHand is { } type && !UnmetRows().Contains(Poe2Equipment.OffRow(_weaponSet)) && Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault() is { } worn
            && Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) is var d ? (d.Armour, d.Evasion) : default;

    // The increases for a weapon's kind that no calculator of the client reads ("increased Damage with Maces"); the others with a
    // condition are the calculators' own (Poe2OffenceConditions100).
    private int ConditionalAttackIncrease(IReadOnlyDictionary<string, int> stats, AttackUse use, double now)
    {
        int increase = 0;
        if (use.Gem.Weapons is [6])
        {
            increase += stats.GetValueOrDefault("bow_damage_+%");
            // "Increases and Reductions to Projectile Speed also apply to Damage with Bows": combined_arrow_speed_+% (0x1427f0e90).
            if (stats.GetValueOrDefault("arrow_speed_additive_modifiers_also_apply_to_bow_damage") != 0) increase += use.Modifiers.ProjectileSpeedIncrease;
        }
        if ((use.OffHand ? WordOf(OffHandWeapon) : WeaponWord) is { } weapon) increase += stats.GetValueOrDefault(weapon + "_damage_+%");
        return increase;
    }

    // The word the stats have for the main hand's type ("increased Damage with Maces ..."): its ItemClasses Id. Bows are apart.
    private string? WeaponWord => WordOf(MainHandBase);

    private static string? WordOf(Poe2Items.ItemType? held) => held?.ClassName switch
    {
        "One Hand Mace" or "Two Hand Mace" => "mace", "One Hand Sword" or "Two Hand Sword" => "sword", "Warstaff" => "quarterstaff",
        "Spear" => "spear", "Dagger" => "dagger", "Flail" => "flail", "One Hand Axe" or "Two Hand Axe" => "axe", "Crossbow" => "crossbow", _ => null,
    };

    private double _lifeFlaskAt = double.NegativeInfinity;

    // How far the projectile whose hit is dealt has flown (cells); null: the hit is no projectile's.
    private double? _hitFlown;

    // Once: a bolt the hit sets off is not the arrow's.
    private double? TakeFlown()
    {
        var flown = _hitFlown;
        _hitFlown = null;
        return flown;
    }

    // The increases of a hit's damage for what its target is and how it stands: the client adds them to the others when the hit lands
    // (has_attacker_conditional_damage_stats and its kinds, 0x1427ad9b0). Low life is the rule's own 35 %, and the 6 metres are from
    // the player to the target (inferred: the flight itself is not in the text). The rest by the table below.
    private int TargetIncrease(int i, Dictionary<string, int> stats, bool attack, bool projectile, double now, bool melee = false)
    {
        uint id = MonsterId(i);
        int elemental = ElementalAilmentsOn(i, now);
        bool bleeding = HasBuff(id, "bleeding", now);
        int increase = elemental * S(stats, "damage_+%_per_enemy_elemental_ailment");
        if (elemental > 0 || bleeding || Poisoned(id, now))
            increase += S(stats, "damage_+%_vs_enemies_affected_by_status_ailments") + S(stats, "hit_damage_+%_vs_enemies_affected_by_ailments");
        if (bleeding && attack) increase += S(stats, "attack_damage_vs_bleeding_enemies_+%");
        if (_monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique) increase += S(stats, "damage_+%_to_rare_and_unique_enemies");
        if (_monsters[i].Object.Rarity is MonsterRarity.Unique) increase += S(stats, "hit_damage_+%_vs_unique_enemies");
        if (S(stats, "damage_vs_enemies_on_low_life_+%") is var low and not 0 && _monsterLife[i] <= SpellMaximumLife(i) * LowLifeFraction) increase += low;
        increase += DamageForPresence(i, stats);
        // "{0}% increased Damage if you've killed a Bleeding Enemy Recently".
        // "Projectiles deal {0}% increased Damage with Hits for each time they have Pierced".
        if (now - _bleedingKillAt < RecentlySeconds) increase += S(stats, "damage_+%_for_4_seconds_when_you_kill_a_bleeding_enemy");
        if (attack) increase += AmmunitionDamage(stats, now);
        // combined_all_damage_+% (0x1426b0100) with block_%.
        if (S(stats, "damage_+%_per_1%_block_chance") is var perBlock and not 0) increase += perBlock * PlayerBlockChance(now);
        foreach (var row in TargetDamage)
            if (S(stats, row.Stat) is var more and not 0 && (row.Of switch { Hits.Attack => attack, Hits.Melee => melee, Hits.Projectile => projectile, _ => true })
                && row.When(this, i, now)) increase += more;
        if (projectile) increase += PiercedIncrease(stats);
        return increase;
    }

    internal enum Hits { Any, Attack, Melee, Projectile }

    /// <summary>Whether a pinned enemy counts as immobilised (<c>Game_POE2_PIN_IMMOBILISES=0</c>: only a frozen, electrocuted, heavy stunned or
    /// paralysed one, as before the server had pins).</summary>
    public static bool PinImmobilises { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PIN_IMMOBILISES") != "0";

    // KeywordPopups Immobilised: "if it cannot move, for example due to being Frozen, Pinned, Heavy Stunned, or Electrocuted".
    private bool MonsterImmobilised(int i, double now) => MonsterParalysed(i, now) || IsMonsterFrozen(i, now) || MonsterElectrocuted(i, now) || MonsterHeavyStunned(i, now)
        || PinImmobilises && PinOf(i, now) is not null;
    private double MetresTo(int i, double now) => Distance(Walk.Look(now), MonsterCell(i, now)) / AreaCells(10);
    /// <summary>The categories the varieties are tagged with (data/poe2/monster-tags.json by default).</summary>
    public Poe2MonsterTags MonsterTags { get; set; } = Poe2MonsterTags.Shared;

    /// <summary>Whether the i-th monster is Undead, a Demon, a Beast ... (<see cref="Poe2MonsterTags"/>): every "against" of a category asks here.</summary>
    internal bool MonsterHasTag(int i, string tag) => MonsterTags.Has(_monsters[i].VarietyId, tag);
    private bool MonsterRareOrUnique(int i) => _monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique;
    private bool MonsterOnLowLife(int i) => _monsterLife[i] <= SpellMaximumLife(i) * LowLifeFraction;

    // KeywordPopups OpeningBlow: "above a certain life threshold (before the damage of the Hit is applied). For Normal Enemies this threshold is
    // at 65% or higher, Magic enemies at 80%, Rare at 90% and Unique at 95%."
    // Increases of the threshold widen what may be missing (GameConstants OpeningStrike…Threshold 35, 20, 10, 5; 0x142717dd0), to the
    // nearest percent, at most all of it.
    private bool OpeningBlow(int i, int? before = null)
    {
        var rarity = _monsters[i].Object.Rarity;
        int missing = rarity switch { MonsterRarity.Unique => 5, MonsterRarity.Rare => 10, MonsterRarity.Magic => 20, _ => 35 };
        int increase = BagStat("base_opening_strike_threshold_+%") + (MonsterRareOrUnique(i) ? BagStat("opening_strike_threshold_+%_against_rare_or_unique") : 0);
        if (increase != 0) missing = Math.Clamp((int)(missing * (100 + increase) / 100.0 + 0.5), 0, 100);
        return (before ?? _monsterLife[i]) >= SpellMaximumLife(i) * ((100 - missing) / 100.0);
    }

    // What the texts name of the target. No calculator of the client reads most of these: that they join the one sum of the
    // increased damage (and of the critical damage bonus) is inferred from their "increased".
    internal static readonly (string Stat, Hits Of, Func<InstanceSessionPoe2, int, double, bool> When)[] TargetDamage =
    [
        ("projectile_damage_+%_vs_enemies_further_than_6m_distance", Hits.Projectile, (s, i, now) => s.MetresTo(i, now) > 6),
        ("projectile_damage_+%_vs_enemies_within_2m_distance", Hits.Projectile, (s, i, now) => s.MetresTo(i, now) <= 2),
        ("melee_damage_+%_at_close_range", Hits.Melee, (s, i, now) => s.MetresTo(i, now) <= 2),
        ("damage_+%_vs_burning_enemies", Hits.Any, (s, i, now) => s.HasBuff(s.MonsterId(i), "ignited", now)),
        ("hit_damage_+%_vs_ignited_enemies", Hits.Any, (s, i, now) => s.HasBuff(s.MonsterId(i), "ignited", now)),
        ("hit_damage_+%_vs_chilled_enemies", Hits.Any, (s, i, now) => s.MonsterChillSlow(i, now) > 0),
        ("damage_vs_shocked_enemies_+%", Hits.Any, (s, i, now) => s.MonsterShockFactor(i, now) > 1),
        ("damage_+%_vs_frozen_enemies", Hits.Any, (s, i, now) => s.FrozenForSkills(i, now)),
        ("damage_+%_vs_hindered_enemies", Hits.Any, (s, i, now) => s.HasBuff(s.MonsterId(i), "hinder", now)),
        ("damage_+%_vs_immobilised_enemies", Hits.Any, (s, i, now) => s.MonsterImmobilised(i, now)),
        ("damage_+%_vs_immobilised_enemies_while_shapeshifted", Hits.Any, (s, i, now) => s.Shapeshifted && s.MonsterImmobilised(i, now)),
        ("melee_damage_+%_vs_immobilised_enemies", Hits.Melee, (s, i, now) => s.MonsterImmobilised(i, now)),
        ("melee_damage_+%_vs_heavy_stunned_enemies", Hits.Melee, (s, i, now) => s.MonsterHeavyStunned(i, now)),
        ("projectile_damage_+%_against_heavy_stunned_enemies", Hits.Projectile, (s, i, now) => s.MonsterHeavyStunned(i, now)),
        ("attack_damage_+%_vs_maimed_enemies", Hits.Attack, (s, i, now) => s.HasBuff(s.MonsterId(i), "maim", now)),
        ("attack_damage_+%_vs_rare_or_unique_enemy", Hits.Attack, (s, i, _) => s.MonsterRareOrUnique(i)),
        ("damage_+%_vs_blinded_enemies", Hits.Any, (s, i, now) => s.MonsterBlinded(i, now)),
        ("hit_damage_+%_vs_blinded_enemies", Hits.Any, (s, i, now) => s.MonsterBlinded(i, now)),
        ("damage_+%_vs_dazed_enemies", Hits.Any, (s, i, now) => s.MonsterDazed(i, now)),
        ("hit_damage_+%_against_pinned_enemies", Hits.Any, (s, i, now) => s.MonsterPinned(i, now)),
        ("projectile_damage_+%_with_spears_while_there_no_enemies_surrounding_you", Hits.Projectile, (s, _, now) => s.MainHandBase?.Wieldable == 17 && s.EnemiesWithin(3, now) == 0),
        ("hit_damage_+%_against_enemies_in_presence", Hits.Any, (s, i, now) => s.MonsterInPresence(i, now)),   // 0x1427ac3c8
        ("opening_strike_damage_+%", Hits.Any, (s, i, _) => s.OpeningBlow(i)),
        ("damage_+%_against_enemies_on_high_alert", Hits.Any, (s, i, now) => s.MonsterOnHighAlert(i, now)),
        ("damage_+%_against_enemies_with_fully_broken_armour", Hits.Any, (s, i, now) => s.MonsterArmourFullyBroken(i, now)),
        ("damage_against_undead_+%", Hits.Any, (s, i, _) => s.MonsterHasTag(i, Poe2MonsterTags.Undead)),
        ("damage_+%_vs_demons", Hits.Any, (s, i, _) => s.MonsterHasTag(i, Poe2MonsterTags.Demon)),
    ];

    internal static readonly (string Stat, Hits Of, Func<InstanceSessionPoe2, int, double, bool> When)[] TargetCritical =
    [
        ("critical_strike_multiplier_+_vs_stunned_enemies", Hits.Any, (s, i, now) => s.MonsterStunned(i, now) || s.MonsterHeavyStunned(i, now)),
        ("opening_strike_critical_damage_bonus_+", Hits.Any, (s, i, _) => s.OpeningBlow(i)),
        ("critical_hit_damage_+%_against_enemies_exited_your_presence_recently", Hits.Any, (s, i, now) => now - s._leftPresenceAt.GetValueOrDefault(i, double.NegativeInfinity) < RecentlySeconds),
        ("critical_strike_multiplier_+_vs_unique_enemies", Hits.Any, (s, i, _) => s._monsters[i].Object.Rarity is MonsterRarity.Unique),
        ("critical_strike_multiplier_+_vs_bleeding_enemies", Hits.Any, (s, i, now) => s.HasBuff(s.MonsterId(i), "bleeding", now)),
        ("critical_strike_damage_+%_against_low_life_monsters", Hits.Any, (s, i, _) => s.MonsterOnLowLife(i)),
        ("critical_damage_bonus_+_against_enemies_on_high_alert", Hits.Any, (s, i, now) => s.MonsterOnHighAlert(i, now)),
        ("critical_strike_damage_+%_against_enemies_with_fully_broken_armour", Hits.Any, (s, i, now) => s.MonsterArmourFullyBroken(i, now)),
        ("critical_hit_damage_bonus_+%_vs_enemies_within_2m_distance", Hits.Projectile, (s, i, now) => s.MetresTo(i, now) <= 2),
        ("critical_hit_damage_bonus_+%_vs_enemies_further_than_6m_distance", Hits.Projectile, (s, i, now) => s.MetresTo(i, now) > 6),
    ];

    // The critical hit chance's increases for the target (0x1427ac2f6, 0x1427ae086), in the one sum of its increases.
    internal static readonly (string Stat, Func<InstanceSessionPoe2, int, double, bool> When)[] TargetCriticalChance =
    [
        ("critical_strike_chance_+%_vs_marked_enemies", (s, i, now) => s.DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Mark)),
        ("critical_strike_chance_+%_vs_enemies_further_than_6m_distance", (s, i, now) => s.MetresTo(i, now) > 6),
    ];

    private int TargetCriticalIncrease(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled || _hitBy is not null) return 0;
        var stats = CombatStatsLocked(now);
        return TargetCriticalChance.Sum(r => S(stats, r.Stat) is var v and not 0 && r.When(this, i, now) ? v : 0);
    }

    // The critical damage bonus' increases for the target, in the sum of base_critical_strike_multiplier_+.
    private int TargetCriticalBonus(int i, bool projectile, double now)
    {
        int more = SnipersMarkBonus(i, now);
        if (!Poe2PassiveStats.Enabled) return more;
        var stats = CombatStatsLocked(now);
        more += ForArmed("hazard_critical_damage_bonus_+_per_second_while_armed_up_to_100%") + ArrowFlownCritical();
        foreach (var row in TargetCritical)
            if (S(stats, row.Stat) is var v and not 0 && (row.Of != Hits.Projectile || projectile) && row.When(this, i, now)) more += v;
        return more;
    }

    // An attack's hit by type with what the state of the monster and the arrow's flight add to it; `at`: where its roll stands.
    private DamagePoe2 GrownHit(AttackUse use, int set, int i, double now, DamagePoe2 types, double at, double unrounded)
    {
        if (use.Growth is not { } growth) return types;
        var stats = CombatStatsLocked(now);
        int increase = TargetIncrease(i, stats, attack: true, projectile: _hitFlown is not null || !IsMelee(use.Gem) && use.Gem.Effect.Is("Projectile"), now, melee: IsMelee(use.Gem)) + OwnVersusFrozen(use.SkillId, i, now);
        double more = 1;
        // "0% more Hit damage in the first 3.5 metres, up to {0}% after 7 metres": a metre is 10 of the area radius units.
        // Point Blank is the reverse: all of it in the first 3.5 metres, none after 7.
        if (TakeFlown() is double flown)
        {
            double share = Math.Clamp((flown / AreaCells(10) - 3.5) / 3.5, 0, 1);
            more = (1 + S(stats, "deadeye_projectile_damage_+%_final_max_as_distance_travelled_increases") / 100.0 * share)
                * (1 + S(stats, "deadeye_projectile_damage_+%_final_max_as_distance_travelled_decreases") / 100.0 * (1 - share));
        }
        // "{0}% more Damage against Heavy Stunned Enemies with Maces".
        if (MainHandBase?.Wieldable is 5 or 10 && MonsterHeavyStunned(i, now)) more *= 1 + S(stats, "passive_tree_mace_damage_+%_final_vs_heavy_stunned_enemies") / 100.0;
        // "Your Sand Disks deal {0}% more Damage against Frozen enemies" (0x1427ac661 names it among what goes by the target).
        if (use.Has(set, DiskSet) && FrozenForSkills(i, now)) more *= 1 + S(stats, "sand_disk_damage_+%_final_against_frozen_enemies") / 100.0;
        var adds = DamageAddedAgainst(i, now);
        if (ArrowRodGain(i, now) is > 0 and var gain) (adds ??= [])[LightningGain] = adds.GetValueOrDefault(LightningGain) + gain;
        var grown = increase == 0 && adds is null ? types : growth(set, increase, adds, types, at);
        return DamagePoe2.From(e => (types[e] + (grown[e] - types[e]) * unrounded) * more);     // what the target adds is a share of the roll before it was made whole
    }

    private int ElementalAilmentsOn(int i, double now) =>
        ElementalAilments.Count(a => HasBuff(MonsterId(i), a, now)) + (MonsterElectrocuted(i, now) ? 1 : 0);

    private static readonly string[] ElementalAilments = ["ignited", "chilled", "frozen", "shocked"];
}
