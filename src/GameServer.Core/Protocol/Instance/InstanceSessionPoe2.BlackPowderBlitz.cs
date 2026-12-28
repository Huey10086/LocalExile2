using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Black Powder Blitz of Shankgonne: "Replaces your dodge roll with an explosive-assisted leap, firing off a round from your prosthetic cannon
/// leg that Blinds and Ignites enemies in the area you escape from. The explosion will cause any Grenades in its area of effect to also
/// explode." Its buff has the flag dodge_roll_is_replaced_by_black_powder_blitz (0x5854), with which the client's dodge key (0x1401ae5a0)
/// uses the skill of the effect BlackPowderBlitzPlayer in place of the roll, as Blink's; the server sends it with the player's stats (InstanceSessionPoe2.Blink.cs).
/// <para>Its action moves the player with the roll's own controller (start 0x141cbdf80 → 0x141ed4ee0, 0x141ed5850): the way is
/// black_powder_blitz_travel_distance × √(1 + movement_velocity_+permyriad / 10000), cut to an int, and the clip's time is divided by the
/// same root (0x141cbe6b0). The clip CannonDodgeRoll is 1000 ms with its contact at 0.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string BlitzEffect = "BlackPowderBlitzReservationPlayer";
    private const string BlitzDistance = "black_powder_blitz_travel_distance";

    // The Stats rows + 1 of what its action reads.
    private static readonly (uint Key, string Id)[] BlitzRecordStats = [(Poe2Build.Stat(0x5c54), BlitzDistance), (Poe2Build.Stat(0x5010), "dodge_roll_additional_pathfinder_pushiness_modifier")];

    // The root motion of the clip dodge_*_01 of Uniques/Shankgonne/OneRig.amd, the same for every weapon but wands (0.002 of 500 more):
    // the units gone at each sixtieth.
    private static readonly double[] BlitzMotion =
    [
        0, 20.7805, 40.9974, 60.6579, 79.7695, 98.3394, 116.375, 133.883, 150.872, 167.349,
        183.32, 198.794, 213.778, 228.278, 242.303, 255.859, 268.955, 281.596, 293.792, 305.548,
        316.872, 327.772, 338.256, 348.329, 358, 367.276, 376.164, 384.672, 392.806, 400.575,
        407.986, 415.045, 421.761, 428.141, 434.191, 439.919, 445.333, 450.44, 455.247, 459.762,
        463.992, 467.944, 471.625, 475.043, 478.206, 481.12, 483.793, 486.232, 488.444, 490.438,
        492.22, 493.797, 495.177, 496.367, 497.375, 498.208, 498.872, 499.377, 499.728, 499.933,
        500,
    ];

    private static IEnumerable<(uint Key, int Value)> BlitzStats(HandSkill hand)
    {
        var stats = SkillCooldownPoe2.SkillStats(hand.Effect, hand.Level);
        return [(UsesAnimationLengthStat, 1), .. BlitzRecordStats.Where(s => stats.ContainsKey(s.Id)).Select(s => (s.Key, stats[s.Id])), (VirtualUsesAnimationLengthStat, 1)];
    }

    private double BlitzSpeed() => Math.Sqrt(Math.Max(0, 1 + MovementPermyriad / 10000.0));

    private double BlitzSeconds() => DodgeRollSeconds / Math.Max(0.01, BlitzSpeed());

    // At the contact: the explosion where the player stands, then the leap.
    private IEnumerable<byte[]> BlitzAway(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem || _playerLife <= 0) return [];
        var from = Walk.Cell(now);
        var sent = new List<byte[]>();
        if (DamageOfCast(cast with { Start = now, Seconds = 0 }) is { } blast)
        {
            var part = blast.Def.First;
            double radius = SpellRadius(part.Radius, blast);
            var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, radius, now)).ToList();
            sent.AddRange(SpellHitArea(blast, part, from, radius, now));
            foreach (int i in near)
                if (MonsterAlive(i) && Roll(part.Stat("global_chance_to_blind_on_hit_%"))) sent.AddRange(BlindMonster(i, now, cast.SkillId));
            SetOffGrenades(from, radius, now);
            DetonatePlanned(from, radius, now);
        }
        // The direction, as the roll's.
        var walk = Walk.Direction;
        (double X, double Y) way = Walk.Walking ? walk : cast.Aim != (0, 0) ? RollAim(cast.Aim.X, cast.Aim.Y) : _actionFacing;
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        if (length <= 0) return sent;
        way = (way.X / length, way.Y / length);
        _actionFacing = ((int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100));
        int distance = (int)(float)(SkillCooldownPoe2.SkillStats(gem, cast.Level).GetValueOrDefault(BlitzDistance) * BlitzSpeed());
        _roll = Tracked(new DodgeRollMove(now, now, now + BlitzSeconds(), Math.Max(distance, DodgeRollMinimumDistance), way, []) { Motion = BlitzMotion, Origin = from }, Centre(from), now);
        Walk.SetCell(from.X, from.Y, now);
        Walk.PauseUntil(_roll.End);
        return sent;
    }
}
