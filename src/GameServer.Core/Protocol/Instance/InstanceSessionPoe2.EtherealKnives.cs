using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ethereal Knives from Stealth: "does not break Stealth or backflip, and throws spectral knives in a tighter spread. The spectral knives do
/// not Hit targets or deal damage, but inflict powerful Spectral Impales." They are the gem's second set: its share of the weapon's damage,
/// its spread and its speed. An Impale stores of that share what a hit's would.
/// Inferred: a knife comes down where it was aimed at, <see cref="SpectralNearest"/> to <see cref="SpectralFarthest"/> cells away
/// (ethereal_knives.geal's stealth_minimum_ and stealth_maximum_target_distance; projectiles_fire_at_ground_unless_target_is_above), and
/// strikes whom it meets on the way. Not here: projectile_target_location_forward_variance (10), the backflip without Stealth.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EtherealKnives = "EtherealKnivesPlayer";

    public const double SpectralNearest = 30, SpectralFarthest = 70;

    // The set of a volley's projectiles.
    private int VolleySet(AttackUse use) =>
        use.Gem.Effect.Id == EtherealKnives && use.Actor is null && _stealthUntil is not null && use.Count > 1 ? 1 : use.SetOfHit(0);

    private static bool IsSpectralKnife(AttackUse? use, int set) => set == 1 && use?.Gem.Effect.Id == EtherealKnives;

    private IEnumerable<byte[]> SpectralKnife(int i, AttackUse use, int set, double now)
    {
        if (!MonsterAlive(i)) return [];
        var (min, max) = use.Damage(set);
        double rolled = _random.Next(min, Math.Max(min, max) + 1), physical = use.TypedOf(set) is { } typed ? typed.Split(rolled).Physical : rolled;
        var stat = ImpaleStats(use.SkillId, now);
        Provoke(i);
        return ImpaleMonster(i, physical, use.Value(set, "inflict_impale_X_times_on_hit"), use.SkillId, now,
            // The skill's stats have the main set's: this one leaves its own magnitude out.
            stats: id => id == "impales_are_spectral" ? use.Has(set, id) ? 1 : 0
                : id == "active_skill_impale_magnitude_+%_final" ? stat(id) - use.Value(0, id) + use.Value(set, id) : stat(id));
    }
}
