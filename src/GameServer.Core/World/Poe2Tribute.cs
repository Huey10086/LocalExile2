using System.Globalization;
using System.Text.RegularExpressions;

namespace GameServer.Core.World;

/// <summary>
/// Tribute, which the passives give that Undying Hate conquers: "{0}% increased Evasion Rating per 10 Tribute" is that many times the
/// whole tens of the player's tribute, "… if you have at least 100 Tribute" the plain stat from 100 on. The stat's name says which
/// plain stat it adds to, how many it counts by and from where on, so one rule serves them all.
/// </summary>
public static partial class Poe2Tribute
{
    // Read under their own names where the plain stat is read, or in the conditions of the client's calculators (Poe2OffenceConditions100).
    private static readonly HashSet<string> ReadElsewhere = new(StringComparer.Ordinal)
    {
        "attack_critical_strike_chance_+%_per_10_tribute", "thorns_damage_+%_per_10_tribute", "accuracy_rating_+%_per_10_tribute",
        "accuracy_rating_+%_per_25_tribute", "minion_attack_and_cast_speed_+%_per_50_tribute", "aura_effect_+%_if_you_have_at_least_100_tribute",
        "parry_skill_effect_duration_+%_per_10_tribute", "light_radius_+%_per_10_tribute", "ignore_armour_movement_penalties_if_you_have_at_least_100_tribute",
        "num_charm_slots_+_if_you_have_at_least_100_tribute", "spirit_+%_if_you_have_at_least_100_tribute",
    };

    // The plain stats that go by another name.
    private static readonly Dictionary<string, string> Plain = new(StringComparer.Ordinal)
    {
        ["curse_duration_+%"] = "base_curse_duration_+%", ["maximum_endurance_charges_+"] = "max_endurance_charges",
        ["maximum_power_charges_+"] = "max_power_charges", ["maximum_frenzy_charges_+"] = "max_frenzy_charges",
    };

    [GeneratedRegex(@"^(.+)_(?:per_(\d+)|if_you_have_at_least_(\d+))_tribute$")]
    private static partial Regex Name();

    /// <summary>What a stat counts by tribute adds to: the plain stat, and the tribute it counts by (Per) or needs (Least); null for another.</summary>
    public static (string Stat, int Per, int Least)? Of(string id)
    {
        if (!id.EndsWith("_tribute", StringComparison.Ordinal) || ReadElsewhere.Contains(id) || Name().Match(id) is not { Success: true } m) return null;
        string stat = m.Groups[1].Value;
        static int Number(Group g) => g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
        return (Plain.GetValueOrDefault(stat, stat), Number(m.Groups[2]), Number(m.Groups[3]));
    }

    /// <summary>Adds to the summed stats what they give by the player's tribute.</summary>
    public static void Apply(Dictionary<string, int> stats)
    {
        int tribute = Poe2Spirit.Tribute(stats);
        if (tribute <= 0) return;
        foreach (var (id, value) in stats.ToList())
            if (value != 0 && Of(id) is var (stat, per, least))
                if ((per > 0 ? tribute / per * value : tribute >= least ? value : 0) is var more and not 0)
                    stats[stat] = stats.GetValueOrDefault(stat) + more;
    }
}
