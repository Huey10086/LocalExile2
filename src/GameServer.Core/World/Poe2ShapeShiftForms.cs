namespace GameServer.Core.World;

/// <summary>The animal forms a player's skill turns them into (ShapeShiftForms rows 1, 2 and 4; build 27491293).</summary>
public enum Poe2ShapeShiftForm { Human = 0, Bear = 1, Wolf = 2, Wyvern = 4 }

/// <summary>
/// What the animal forms give (ShapeShiftForms StatsKeys with StatsValues) and which skills need one. A skill's form is its
/// ActiveSkills row's ShapeShiftForm, which agrees with its ActiveSkillTypes (Shapeshift with Bear, Wolf or Wyvern) but for
/// Stormhunt: a wolf's by the row and by its clips (only WereWolfPlayer.act has them), without those types. The client compares it with the form the player has (0x141c1f7a0):
/// a skill with usable_while_shapeshifted changes nothing, any other goes back to human.
/// </summary>
public static class Poe2ShapeShiftForms
{
    /// <summary>"Recently" is the past 4 seconds (the client's keyword texts).</summary>
    public const double RecentlySeconds = 4;

    /// <summary>The form the skill is used in, null when it leaves the form as it is (also the forms that are no animal's:
    /// Demon Form, Tree and Primal Avatar, which the server does not have).</summary>
    public static Poe2ShapeShiftForm? Of(Poe2Gems.Effect effect)
    {
        if (effect.Form is 1 or 2 or 4 && !effect.Is("Triggered")) return (Poe2ShapeShiftForm)effect.Form;
        if (effect.Is("Shapeshift"))
            return effect.Is("Bear") ? Poe2ShapeShiftForm.Bear : effect.Is("Wolf") ? Poe2ShapeShiftForm.Wolf : effect.Is("Wyvern") ? Poe2ShapeShiftForm.Wyvern : null;
        foreach (var set in effect.Sets ?? [])
            foreach (string stat in Ignoring)
                if (set.Flags.Contains(stat) || set.Stats.GetValueOrDefault(stat) != 0) return null;
        return Poe2ShapeShiftForm.Human;
    }

    private static readonly string[] Ignoring = ["usable_while_shapeshifted", "shapeshift_ignore_form_check"];

    /// <summary>The form's stats that the server counts, by the names its rules read. A bear: 10 armour per level, 30 % of
    /// armour also applies to elemental damage. A wyvern: 50 % faster start of energy shield recharge, 50 % stun and ailment
    /// threshold. The client has them from its own table, so they are not in the sheet the server sends.</summary>
    public static IEnumerable<(string Id, int Value)> Stats(Poe2ShapeShiftForm form, int level) => form switch
    {
        Poe2ShapeShiftForm.Bear => [("base_physical_damage_reduction_rating", 10 * level), ("armour_%_applies_to_fire_cold_lightning_damage", 30)],
        Poe2ShapeShiftForm.Wyvern => [("energy_shield_delay_-%", 50), ("stun_threshold_+%", 50), ("ailment_threshold_+%", 50)],
        _ => [],
    };

    /// <summary>wolf_movement_velocity_+%_when_not_sprinting.</summary>
    public const int WolfMovementPercent = 30;

    /// <summary>"{0}% increased bonuses gained from Shapeshifting forms", on talismans.</summary>
    public const string Effect = "shapeshift_form_stats_effect_+%";

    /// <summary>The wolf's walk with that: it stands in the same table as the bear's and the wyvern's stats (inferred, as in <see cref="Apply"/>).</summary>
    public static int WolfMovement(int effect) => WolfMovementPercent * Math.Max(0, 100 + effect) / 100;

    /// <summary>bear_form_gain_endurance_charge_after_x_rage_spent.</summary>
    public const int BearRagePerEnduranceCharge = 15;

    /// <summary>The stats that count only in an animal form and the ones they then are; the damage, critical and accuracy ones
    /// are the offence conditions' (Poe2OffenceConditions100).</summary>
    public static readonly IReadOnlyDictionary<string, string> WhileShapeshifted = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["skill_speed_+%_while_shapeshifted"] = "skill_speed_+%",
        ["non_skill_base_all_damage_%_to_gain_as_cold_while_shapeshifted"] = "non_skill_base_all_damage_%_to_gain_as_cold",
        ["armour_+%_while_shapeshifted"] = "physical_damage_reduction_rating_+%",
        ["x%_of_armour_applies_to_elemental_damage_while_shapeshifted"] = "armour_%_applies_to_fire_cold_lightning_damage",
        ["energy_shield_delay_-%_while_shapeshifted"] = "energy_shield_delay_-%",
        ["energy_shield_recharge_rate_+%_while_shapeshifted"] = "energy_shield_recharge_rate_+%",
        ["life_regeneration_rate_+%_while_shapeshifted"] = "life_regeneration_rate_+%",
        ["mana_regeneration_rate_+%_while_shapeshifted"] = "mana_regeneration_rate_+%",
        ["life_leech_amount_+%_while_shapeshifted"] = "base_life_leech_amount_+%",
        ["stun_threshold_+%_while_shapeshifted"] = "stun_threshold_+%",
        ["hit_damage_stun_multiplier_+%_while_shapeshifted"] = "hit_damage_stun_multiplier_+%",
        ["maximum_fire_damage_resistance_+%_while_shapeshifted"] = "base_maximum_fire_damage_resistance_%",
        ["maximum_cold_damage_resistance_+%_while_shapeshifted"] = "base_maximum_cold_damage_resistance_%",
        ["maximum_lightning_damage_resistance_+%_while_shapeshifted"] = "base_maximum_lightning_damage_resistance_%",
    };

    /// <summary>The same for having turned into an animal in the past 4 seconds.</summary>
    public static readonly IReadOnlyDictionary<string, string> TurnedRecently = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["hit_damage_stun_multiplier_+%_if_youve_shapeshifted_to_animal_recently"] = "hit_damage_stun_multiplier_+%",
        ["elemental_ailment_chance_+%_if_youve_shapeshifted_to_animal_recently"] = "elemental_ailment_chance_+%",
    };

    /// <summary>Adds what the form gives and puts what now counts under its plain name.</summary>
    public static void Apply(Dictionary<string, int> stats, Poe2ShapeShiftForm form, int level, bool recently)
    {
        // "{0}% increased bonuses gained from Shapeshifting forms": read by no calculator of the client; on each value, cut (inferred).
        int bonus = Math.Max(0, 100 + stats.GetValueOrDefault(Effect));
        foreach (var (id, v) in Stats(form, level)) stats[id] = stats.GetValueOrDefault(id) + v * bonus / 100;
        void Move(IReadOnlyDictionary<string, string> names)
        {
            foreach (var (from, to) in names)
                if (stats.Remove(from, out int v)) stats[to] = stats.GetValueOrDefault(to) + v;
        }
        if (form != Poe2ShapeShiftForm.Human) Move(WhileShapeshifted);
        if (recently) Move(TurnedRecently);
    }
}
