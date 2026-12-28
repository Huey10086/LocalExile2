namespace GameServer.Core.World;

/// <summary>
/// The player's Spirit pool (the stat <c>spirit</c>), as the 1.0 client's calculators work it out (build 27491293;
/// tests/GameServer.Core.Tests/Data/poe2-spirit-vectors-100.json holds their results, scripts/re/poe2/sheet_vectors.py):
/// <list type="bullet">
/// <item>gear (0x1427f4900) = base_spirit_from_equipment + base_spirit_per_socketed_idol × the socketed idols, nothing
/// with cannot_gain_spirit_from_equipment;</item>
/// <item>the base (0x1427f4a00) = base_spirit + gear + 1 per so much maximum life, evasion rating or energy shield of the
/// body armour (each rounded down) + the stats per empty charm slot, per two levels and at 200 of an attribute; at least 0;</item>
/// <item>the pool (0x1427f4340) = the base × the increases (summed) × Vivisection's, halved by Lord of the Wilds, to
/// nearest;</item>
/// <item>0 with spirit_does_not_exist or Embrace the Night (0x1427f4300).</item>
/// </list>
/// Left out: max_life_%_as_spirit and spirit_+%_per_stackable_unique_jewel, which no item, unique or passive has.
/// </summary>
public static class Poe2Spirit
{
    /// <summary>What the equipment counts for the pool, by the Stats Id the client's calculators read.</summary>
    public const string BodyArmourEvasion = "base_body_armour_evasion_rating", BodyArmourEnergyShield = "base_body_armour_maximum_energy_shield",
        SocketedIdols = "num_socketed_idols", CorruptedItems = "number_of_equipped_corrupted_items",
        EmptyCharmSlots = "virtual_num_empty_charm_slots";

    /// <summary>The pool from the player's summed stats, its level and final life and attributes.</summary>
    public static int Of(IReadOnlyDictionary<string, int> s, int level, int maximumLife, int strength, int dexterity, int intelligence)
    {
        int S(string id) => s.GetValueOrDefault(id);
        if (S("spirit_does_not_exist") != 0 || S(Poe2PassiveStats.EmbraceTheNight) != 0) return 0;
        int Per(int value, string id) => S(id) is not 0 and var x ? value / x : 0;
        int At200(int attribute, string id) => attribute >= 200 ? S(id) : 0;
        int gear = S("cannot_gain_spirit_from_equipment") != 0 ? 0
            : S("base_spirit_from_equipment") + S("base_spirit_per_socketed_idol") * S(SocketedIdols);
        int flat = Math.Max(0, S("base_spirit") + gear
            + Per(maximumLife, "ascendancy_beidats_will_spirit_+_per_X_maximum_life")
            + Per(maximumLife, "unique_prism_guardian_spirit_+_per_X_maximum_life")
            + Per(S(BodyArmourEvasion), "+1_spirit_per_X_evasion_rating_on_body_armour")
            + Per(S(BodyArmourEnergyShield), "+1_spirit_per_X_energy_shield_on_body_armour")
            + At200(strength, "spirit_+_if_at_least_200_strength") + At200(dexterity, "spirit_+_if_at_least_200_dexterity")
            + At200(intelligence, "spirit_+_if_at_least_200_intelligence")
            + S("spirit_+_per_empty_charm_slot") * S(EmptyCharmSlots)
            + S("spirit_+_per_2_levels") * level / 2);
        int tribute = Tribute(s);
        int increased = S("spirit_+%") + (tribute >= 100 ? S("spirit_+%_if_you_have_at_least_100_tribute") : 0)
            + S("spirit_+%_per_equipped_corrupted_item") * S(CorruptedItems);
        return Rounded(flat * Factor(increased) * Factor(S("vivisection_spirit_+%_final"))
            * (S("keystone_lord_of_the_wilds") != 0 ? 0.5f : 1f));
    }

    /// <summary>The player's tribute, base_tribute with its increases (0x142823950).</summary>
    public static int Tribute(IReadOnlyDictionary<string, int> s) => Rounded(s.GetValueOrDefault("base_tribute") * Factor(s.GetValueOrDefault("tribute_+%")));

    static float Factor(int percent) => Math.Max(0, (100 + percent) / 100f);
    static int Rounded(float value) => (int)(value + (value < 0 ? -0.5f : 0.5f));
}
