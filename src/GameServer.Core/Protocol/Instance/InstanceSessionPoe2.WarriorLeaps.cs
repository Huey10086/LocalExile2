using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Leap Slam (build 27491293, the client's class LeapSlam): "Jump into the air, damaging and Knocking Back enemies with your mace where
/// you land".
/// <list type="bullet">
/// <item>It jumps 60 cells x (100 + base_leap_slam_maximum_distance_+%) / 100, cut to whole cells, and its step distance over the attack speed (0x141d5eee0,
/// 0x141d5ef80).</item>
/// <item>skill_added_attack_time_by_distance_ms x the way to the aimed cell / that distance (0x141d85fa0, no limit) is added to the weapon's time before the
/// attack speed divides it; a level's added time is in the weapon's (<see cref="AttacksPoe2.WithAddedTime"/>), and the whole takes at least skill_minimum_use_time_ms (0x141d858a0).</item>
/// <item>leap_slam_always_knockback_within_range: the client compares a distance with the impact's radius less a common knockback of 4
/// cells (0x141f1c110). Inferred: the enemies within it are the ones always knocked back; that also pushes away whom the player lands on
/// ("Enemies you would land on are pushed out of the way" has no other data).</item>
/// <item>A fully broken armour is consumed by the hit, which still profits from it, for the stun build-up its text gives.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string LeapSlam = "LeapSlamPlayer";

    // Molten Crash leaps by the same three rules: its class (vtable 0x1438fe320) has Leap Slam's functions for the longest distance
    // (+0x278), the step (+0x2b0) and the time (+0x810).
    private static bool LeapsByDistance(string? effect) => effect is LeapSlam or "MoltenCrashPlayer";

    private const int LeapSlamCells = 60;

    // The attack speed of the skill's record.
    private static double LeapSpeed(AttackUse use) => Math.Max(0.01, 1 + AttacksPoe2.SpeedPercent(use.Combat) / 100.0);

    private static double LeapSlamReach(AttackUse use) => LeapSlamCells * (100 + use.Value(0, "base_leap_slam_maximum_distance_+%")) / 100
            + Math.Round(use.Value(0, "melee_conditional_step_distance") / Math.Max(1, LeapSpeed(use)), MidpointRounding.AwayFromZero);

    // What the way adds to a leap's time, in seconds (0x141d85fa0; the attack speed divides it as it does the weapon's time, 0x141d858a0).
    // The record has the stat, so the client's clock has the same.
    private static double WayTime(AttackUse use, double cells, double range) =>
        use.Value(0, "skill_added_attack_time_by_distance_ms") / 1000.0 * cells / range / LeapSpeed(use);

    private static AttackClock LeapSlamClock(AttackUse use, AttackClock clock, (int X, int Y) aim)
    {
        double added = WayTime(use, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), LeapSlamReach(use));
        double least = use.Value(0, "skill_minimum_use_time_ms") / 1000.0;
        return new(Math.Max(least, clock.Seconds + added), hand => Math.Max(least, clock.ByHand(hand) + added));
    }

    private bool LeapPushes(AttackUse use, int set, int i, (double X, double Y) from) => use.Has(set, "leap_slam_always_knockback_within_range")
        && Distance(MonsterCell(i, observationTime), ((int)Math.Round(from.X), (int)Math.Round(from.Y))) <= SetRadius(use, set)
            - Poe2Knockback.BaseCells * (1 + (PassiveStatBag().GetValueOrDefault("knockback_distance_+%") + use.Modifiers.Stat("knockback_distance_+%")) / 100.0);

    // ---- a fully broken armour that a hit consumes ----

    private const string StunOfBrokenArmour = "active_skill_consume_enemy_fully_broken_armour_to_gain_hit_damage_stun_multiplier_+%";

    // What the set builds up more against a fully broken armour, 1 when there is none to consume.
    private double BrokenArmourStun(AttackUse? use, int set, int i, double now) =>
        HitDebuffs && use?.Value(set, StunOfBrokenArmour) is > 0 and var more && MonsterArmourFullyBroken(i, now) ? 1 + more / 100.0 : 1;

    // The armour is whole again; a sundered one stays sundered.
    private List<byte[]> ConsumeBrokenArmour(int i, double now)
    {
        _armourFullyBrokenUntil.Remove(i);
        _armourBroken.Remove(i);
        _armourOverbroken.Remove(i);
        return [.. RemoveBuff(MonsterId(i), FullyBrokenBuff), .. ScavengeShards(now)];
    }
}
