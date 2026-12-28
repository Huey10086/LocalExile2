using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Bare hands with Facebreaker and Thunderfist on (and the hand wraps made of them), as the 1.0 client's calculators have it:
/// <para>- What counts with main_hand_weapon_type 0: the flat lightning and cold of melee attacks (0x142676c80, 0x142676100), the
/// flat critical chance of melee attacks, before the increases (0x1427403b0), "1% more Unarmed Damage per 5 Strength" (0x1426c6970,
/// whole counts) and "Gain 1% of Unarmed Damage as extra Fire damage per 5 Intelligence" (0x14265ff70, attacks, whole counts).</para>
/// <para>- Facebreaker's own damage (0x1427cc120, 0x1427cc280): with both hands empty, for every attack whose weapon requirement
/// takes a one hand mace or that has none (Punch), not for NonWeaponAttack skills. Its range plus its share for each broken face
/// stands in for the fists' (0x1428297a0), as fire damage on the wraps. The attack time and base critical chance stay the fists'.</para>
/// <para>- A broken face is a boss's quest flag: QuestStaticRewards gives number_of_broken_faces 1 with each (quests.json
/// "brokenFaces").</para>
/// Inferred: melee_range_+_while_unarmed adds to the hand's maximum attack distance as melee_range_+ does; no code of the client
/// names the stat, its text says so.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string MaceAttacksUnarmed = "unique_facebreaker_can_use_mace_attacks_with_both_hands_empty_using_facebreaker_base_damage";
    // Stats row + 1: the client's weapon check of a skill reads it of the player (0x14229cab0), and greys the mace skills without.
    private static uint MaceAttacksUnarmedKey => Poe2Build.Stat(0x6274);
    private const int OneHandMace = 5;   // WieldableClasses

    // Punch's own row of the gem table (MeleeUnarmedPlayer).
    private Poe2Gems.Gem? PunchGem => _punchGem ??= _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == "MeleeUnarmedPlayer");
    private Poe2Gems.Gem? _punchGem;

    // Whether an attack may be used with both hands empty as with a one hand mace.
    private bool AsMaceUnarmed(Poe2Gems.Gem gem) =>
        MainHand is null && OffHand is null && !gem.Is("NonWeaponAttack") && AttacksPoe2.WeaponAllows(gem, OneHandMace) && WornFlag(MaceAttacksUnarmed);

    // Facebreaker's damage with both hands empty.
    private (bool Fire, int Minimum, int Maximum)? FacebreakerDamage()
    {
        if (MainHand is not null || OffHand is not null || !WornFlag(MaceAttacksUnarmed)) return null;
        int faces = _quests.BrokenFaces(_questFlags);
        int Of(string end) => WeaponLocal(Poe2Equipment.GlovesRow, $"local_unique_facebreaker_{end}_base_damage")
            + faces * WeaponLocal(Poe2Equipment.GlovesRow, $"local_unique_facebreaker_{end}_base_damage_per_broken_face");
        return (WeaponLocal(Poe2Equipment.GlovesRow, "local_unique_facebreaker_damage_is_fire") != 0, Of("minimum"), Of("maximum"));
    }

    private int UnarmedRange => MainHand is null && Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "melee_range_+_while_unarmed") : 0;

    // The bare hand an attack is used with: the gem's, or Punch's (null).
    private InstanceGemsPoe2.Hand UnarmedHand(Poe2Gems.Gem? gem, InstanceGemsPoe2.Hand hand)
    {
        var damage = gem is null || AsMaceUnarmed(gem) ? FacebreakerDamage() : null;
        int range = UnarmedRange;
        if (damage is null && range == 0 || hand.Stats is not { } held) return hand;
        var stats = held.ToDictionary(s => s.Key, s => s.Value);
        if (damage is { } d)
        {
            var typed = d.Fire ? new Poe2ItemProperties.WeaponStats(0, 0, d.Minimum, d.Maximum, 0, 0, 0, 0, 0, 0, Poe2StartingSkills.UnarmedAttackMs, Poe2CombatRules.UnarmedCriticalChance, 0, 0) : null;
            foreach (var keys in InstanceGemsPoe2.DamageKeys.Values) { stats.Remove(keys.Min); stats.Remove(keys.Max); }
            foreach (var (key, value) in Poe2StartingSkills.WeaponStats(d.Minimum, d.Maximum, Poe2StartingSkills.UnarmedAttackMs,
                stats.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumAttackDistance, Poe2StartingSkills.UnarmedAttackDistance), typed)) stats[key] = value;
        }
        if (range != 0) stats[Poe2StartingSkills.MainHandMaximumAttackDistance] = stats.GetValueOrDefault(Poe2StartingSkills.MainHandMaximumAttackDistance) + range;
        return hand with { Stats = [.. stats.Select(s => (s.Key, s.Value))] };
    }

    // The skills' hand is Punch's, Facebreaker's damage and the range in it: the fists' own again, for the gem to take what is its.
    private InstanceGemsPoe2.Hand WithoutUnarmed(InstanceGemsPoe2.Hand hand)
    {
        if (hand.Stats is not { } held || FacebreakerDamage() is null && UnarmedRange == 0) return hand;
        var stats = held.ToDictionary(s => s.Key, s => s.Value);
        foreach (var keys in InstanceGemsPoe2.DamageKeys.Values) { stats.Remove(keys.Min); stats.Remove(keys.Max); }
        foreach (var (key, value) in Poe2StartingSkills.UnarmedStats(ClassRow)) stats[key] = value;
        return hand with { Stats = [.. stats.Select(s => (s.Key, s.Value))] };
    }

    private IReadOnlyList<(uint Key, int Value)> HandStatsOf()
    {
        var stats = Poe2StartingSkills.MainHandStats(ClassRow, MainHand, OffHandWeapon);
        if (MainHand is null) stats = UnarmedHand(null, new(stats, 0)).Stats!;
        return [.. stats, .. WornFlag(MaceAttacksUnarmed) ? new[] { (MaceAttacksUnarmedKey, 1) } : [], .. WornShown()];
    }

    private GrantedSkillPoe2 WithUnarmed(GrantedSkillPoe2 skill) => skill.Id == Poe2StartingSkills.PunchId && MainHand is null
        ? skill with { Stats = UnarmedHand(null, new(skill.Stats, 0)).Stats } : skill;

    // The calculators' inputs that count with bare hands only. After the skill's flags are in.
    private void AddUnarmed(Dictionary<string, int> t)
    {
        if (!Poe2PassiveStats.Enabled || MainHandClass != 0) return;
        void Add(string id, int v) { if (v != 0) t[id] = t.GetValueOrDefault(id) + v; }
        if (t.GetValueOrDefault("attack_is_melee") != 0)
        {
            foreach (string end in (string[])["minimum", "maximum"])
                foreach (string type in (string[])["lightning", "cold"])
                    Add($"attack_{end}_added_{type}_damage", t.GetValueOrDefault($"attack_{end}_added_melee_{type}_damage_while_unarmed"));
            int critical = t.GetValueOrDefault("base_melee_critical_strike_chance_while_unarmed_%");
            Add("unarmed_base_critical_strike_chance", critical);
            if (t.ContainsKey("main_hand_weapon_critical_strike_chance")) Add("main_hand_weapon_critical_strike_chance", critical);
        }
        if (t.GetValueOrDefault("non_skill_unarmed_damage_to_gain_as_fire_1%_per_X_intelligence") is > 0 and var each)
            Add("non_skill_base_all_damage_%_to_gain_as_fire", t.GetValueOrDefault("intelligence") / each);
    }

    // "{0}% more Unarmed Damage per {1} Strength".
    private double UnarmedMore => MainHandClass == 0 && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "unique_facebreaker_unarmed_attack_damage_+1%_final_per_X_strength") is > 0 and var each ? 1 + CurrentSheet().Strength / each / 100.0 : 1;
}
