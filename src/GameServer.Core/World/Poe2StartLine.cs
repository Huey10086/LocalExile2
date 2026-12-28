namespace GameServer.Core.World;

/// <summary>Whether the 1.0 client asks a clear line before it starts a skill's action (its class's slot +0x298, build 27491293; read). The slot
/// all but 22 of 1359 action classes share (0x141c1d470) asks none when the skill's target types (ActiveSkills, a bit each from the record's +0x1b1 on:
/// 0x14229ae30) hold 8 or its stat skill_no_los_required (0x481f) is set. Four classes ask over the walk map, three always, two never.</summary>
public static class Poe2StartLine
{
    public const string NoLineFlag = "skill_no_los_required";

    // The ActiveSkills rows whose target types hold 8 (data/poe2/client-tables/ActiveSkills.json; StartLinePoe2Tests compares them), without those of the
    // classes that ask always, whatever the skill says (0x140155f00: LeapSlam, WolfLeapAttack, MoltenCrash).
    private static readonly HashSet<string> TargetsWithoutLine = new(StringComparer.Ordinal)
    {
        "monster_projectile_weapon_no_los", "fire_storm_ignore_los", "piety_ice_shot", "summon_specific_monsters_on_target_no_los", "teleport_no_los",
        "empty_action_spell_no_los", "doedre_screech", "empty_action_spell_5_no_los", "empty_action_attack_no_los", "betrayal_siege_cannon", "execute_geal_no_los",
        "mist_raven_dive_bomb", "sniper_gas_shot", "packleader_great_hunt", "bombadier_destructive_link", "djinn_force_recharge", "thunderous_leap", "death_from_above",
        "tangmazu_mad_flight", "djinn_knife_throw", "djinn_explosive_teleport", "djinn_hand_slam", "djinn_living_bomb", "djinn_fire_rune", "djinn_meteor",
        "djinn_mass_fusillade", "djinn_fire_slice", "mtx_wayward_wolf_pet_move", "righteous_descent",
    };

    // The rows of those three classes.
    private static readonly HashSet<string> Always = new(StringComparer.Ordinal)
        { "leap_slam", "leap_slam_cooldown", "leap_slam_behind", "vulture_leap_slam", "playtest_slam", "leap_slam_squire", "molten_crash", "wolf_pounce" };

    public static bool Asks(string active, IReadOnlyCollection<string>? flags) => Always.Contains(active)
        // (0x1410e2b60 asks never: the stance changes and DeathFromAbove.)
        || !TargetsWithoutLine.Contains(active) && !active.StartsWith("change_to_stance", StringComparison.Ordinal) && flags?.Contains(NoLineFlag) != true;

    /// <summary>Whether that line goes over the walk map, as wide as the actor (0x14012fbe0, 0x14167cf20: TableCharge and DriveByCharge).</summary>
    public static bool OverGround(string active) => active is "table_charge" or "drive_by_charge";
}
