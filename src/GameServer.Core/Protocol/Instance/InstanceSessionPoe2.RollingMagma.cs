using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Rolling Magma ("lob a ball of magma that deals area damage as it hits the ground. The skill Chains, bouncing forward to deal damage
/// multiple times"), as the client's action throws it (build 27643583, vtable 0x1437f0bc0): over magma_orb_base_projectile_range cells
/// (0x141f8d990; magma_orb_minimum_action_distance is the least, 0x141f8d8a0), both with projectile_speed_+% and between
/// magma_orb_target_distance_absolute_minimum and _maximum. Where it comes down it goes on the same way (0x141f8cf80), 2r + 3 cells far,
/// r being magma_orb_impact_distance_% of the leg it just flew (0x141f8ce50, from the cell in which the leg began, 0x141f8cb4a). Where it
/// cannot come down that far, it does at the farthest open cell from r on; with none it has ended. Each leg lasts as long as the ball's clip to its
/// contact, played at the Projectiles row's speed over 400 (0x141f8cb00), whatever its length.
/// <para>Inferred: that it strikes nobody on its way (the text's "as it hits the ground"), and that each impact is an area of its own.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>magma_projectile.ao, "contact" of its clip mortar: seconds at speed 1.</summary>
    public const double MagmaClipContact = 0.96;
    private const string MagmaImpactPercent = "magma_orb_impact_distance_%";
    private const double ProjectileClipSpeed = 400;      // 0x143bf1e94

    /// <summary>How far the next leg goes after one of <paramref name="leg"/> cells: r and 2r + 3.</summary>
    internal static (int Least, int Cells) MagmaBounce(double leg, int percent)
    {
        int r = (int)Math.Round(leg * percent / 100.0);
        return (r, 2 * r + 3);
    }

    // "Impacts on Molten Fissures or Volcanos will activate them as though they were Slammed."
    private static bool SetsOffAsSlam(AttackUse use) => use.Gem.Effect.Is("Slam") || use.Gem.Effect.Stat(null, 0, MagmaImpactPercent) > 0;

    private bool ThrowMagma(AttackUse use, Poe2Gems.Gem gem, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, (int X, int Y) aim, double release, double seconds)
    {
        int Of(string stat) => gem.Effect.Stat(use.Combat, 0, stat);
        int percent = Of(MagmaImpactPercent);
        if (percent <= 0 || hits.Count == 0) return false;
        ScheduleAction(release, now =>
        {
            var from = Walk.Cell(release);
            double range = Math.Clamp(Math.Round(Of("magma_orb_base_projectile_range") * (1 + use.Modifiers.Stat("projectile_speed_+%") / 100.0)),
                Of("magma_orb_target_distance_absolute_minimum"), Of("magma_orb_target_distance_absolute_maximum"));
            double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
            var way = length > 0 ? (X: aim.X / length, Y: aim.Y / length) : (X: 1.0, Y: 0.0);
            (int X, int Y) target = (from.X + (int)Math.Round(way.X * range), from.Y + (int)Math.Round(way.Y * range));
            double leg = MagmaClipContact / (AttackProjectileSpeed(gem.Effect.Id) * Poe2Projectiles.UnitsPerCell / ProjectileClipSpeed);
            int bounces = AttackContinuation(use, hits[0], release)?.ChainsLeft ?? hits[0].Chains;
            var geometry = AttackVolleyGeometry(gem.Effect, seconds, use.Modifiers);
            var fired = Poe2Projectiles.Fire(from, target, geometry.Contact, Poe2Projectiles.Facing(from, target) ?? 0f, geometry.Stats, ReleaseSeed(use.Sequence), ShotOpen());
            int count = AttackProjectileCount(use.SkillId, hits[0].Projectiles, use.Sequence);
            var points = count > 1 && fired is { } volley ? Poe2Projectiles.Fan(volley, count, geometry.Fan).Select(Poe2Projectiles.CellOf) : [target];
            foreach (var point in points) Roll(fired?.SpawnCell ?? from, point, bounces, release + leg);

            void Roll((int X, int Y) start, (int X, int Y) lands, int left, double at)
            {
                var open = ShotOpen();
                while (true)
                {
                    AddAreaHits(use, hits, weapon, at, lands, null, release);
                    double flown = Distance(start, lands);
                    if (left-- <= 0 || flown <= 0) return;
                    var (least, cells) = MagmaBounce(flown, percent);
                    double ux = (lands.X - start.X) / flown, uy = (lands.Y - start.Y) / flown;
                    (int X, int Y)? next = null;
                    for (int far = cells; far >= Math.Max(1, least) && next is null; far--)
                    {
                        (int X, int Y) cell = (lands.X + (int)Math.Truncate(ux * far), lands.Y + (int)Math.Truncate(uy * far));
                        if (open?.Invoke(cell.X, cell.Y) != false) next = cell;
                    }
                    if (next is not { } onward) return;
                    (start, lands, at) = (lands, onward, at + leg);
                }
            }
        }, cancellable: true);
        return true;
    }
}
