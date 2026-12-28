using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What Cyclone takes on from the ground it spins over (client class 0x1437ecc20, its check 0x141d25f90, cyclone.geal): every 250 ms each
/// ground effect that its area overlaps by five cells gives it the ground's kind for cyclone_empower_duration_ms, all of them side by side,
/// and none anew while it lasts (0x14167d1c0). Ignited, Chilled and Shocked Ground: a share of all its damage gained as that element, and
/// their debuff on whom it hits. Blood Ground: the blood waves of Blood Stance. The client works the look out by itself.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>cyclone.geal: ground_check_ms and min_ground_overlap (cells).</summary>
    public const double CycloneGroundSeconds = 0.25, CycloneGroundOverlap = 5;

    private readonly Dictionary<DamageType, (Ground Ground, double Until)> _spinGround = [];

    private static double SpinRadius(SkillCastPoe2 cast) =>
        AreaCells(cast.Combat?.Stats?.GetValueOrDefault("active_skill_base_area_of_effect_radius") is > 0 and var r ? r : 25) * cast.AreaMore;

    private static DamageType? ElementOf(string ground) => ground switch
    {
        "IgnitedGround" => DamageType.Fire, "ChilledGround" => DamageType.Cold, "ShockedGround" => DamageType.Lightning, _ => null,
    };

    private IEnumerable<byte[]> SpinOverGround(SkillCastPoe2 cast, SkillCastPoe2? spin, double now)
    {
        if (spin is null || !ReferenceEquals(_spin, spin)) return [];
        var at = Walk.Cell(now);
        double radius = SpinRadius(cast) - CycloneGroundOverlap;
        foreach (var g in _grounds)
        {
            if (now >= g.Ends || Math.Sqrt(Math.Pow(g.Spec.Centre.X - at.X, 2) + Math.Pow(g.Spec.Centre.Y - at.Y, 2)) >= g.Radius(now) + radius) continue;
            if (g.Spec.Type is "Blood" or "LivingBlood") BleedCyclone(cast, now, Math.Atan2(cast.AimCell.Y - cast.From.Y, cast.AimCell.X - cast.From.X));
            else if (ElementOf(g.Spec.Type) is { } element && !(_spinGround.TryGetValue(element, out var had) && now < had.Until))
                _spinGround[element] = (g, now + UseShare(cast, "cyclone_empower_duration_ms") * 100 / 1000);
        }
        Schedule(now + CycloneGroundSeconds, t => SpinOverGround(cast, spin, t));
        return [];
    }

    // The gain is the main set's; the waves and the disks have it too, as nothing takes it from their sets.
    private AttackUse OfGround(AttackUse use, double now) =>
        Gaining(use, [.. _spinGround.Where(g => now < g.Value.Until).Select(g => g.Key)], use.Value(0, "twister_gain_%_elemental_damage_of_corresponding_type") / 100.0);

    // Inferred: the debuff is what the ground does to who stands in it, at each stroke that hits.
    private IEnumerable<byte[]> GroundOfSpin(int i, double now) =>
        MonsterAlive(i) ? _spinGround.Values.Where(g => now < g.Until).SelectMany(g => GroundTouches(g.Ground, i, now)).ToList() : [];
}
