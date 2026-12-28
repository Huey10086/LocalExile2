using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Spectral Volley, Spectral Staggershot and Spectral Twinshot (build 27491293): "Attacks with Supported Skills create a Spectral
/// Projectile", at most support_spectral_arrows_maximum_spectral_arrows of them (the oldest goes for a new one: 0x1423d3e40);
/// "Spectral Projectiles will fire if no Spectral Projectiles have been created in the last {0} second" (no modifier of the skill's
/// duration counts: 0x142821c90), one after another at support_spectral_arrows_delay_between_projectiles_ms. The damage has the
/// "more" of the spectral or of the other projectiles (0x1426b506e).
/// Inferred: a spectral projectile flies from where the player is then at the monster its attack was aimed at, else at the place it was
/// aimed at; a new one puts off those that are still waiting. The client keeps them in the buff support_spectral_arrows, whose data
/// are not known, so they are not drawn yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed class SpectralArrows
    {
        public readonly List<(AttackUse Use, (int X, int Y) At, int? Target)> Waiting = [];
        public double FiresAt;
    }

    private readonly Dictionary<uint, SpectralArrows> _spectral = [];     // by skill

    /// <summary>How many spectral projectiles wait round the player.</summary>
    public int SpectralProjectiles { get { lock (_lock) return _spectral.Values.Sum(s => s.Waiting.Count); } }

    // The player's attack, with the damage of a projectile that is not spectral; its spectral one is made at the release.
    private AttackUse KeepSpectralArrow(AttackUse use, (int X, int Y) at, int? target, double contact)
    {
        var m = use.Modifiers;
        if (m.Stat("skill_has_spectral_arrows") == 0 || m.Stat("support_spectral_arrows_maximum_spectral_arrows") is not (> 0 and var most)) return use;
        AttackUse With(string stat) => 1 + m.Stat(stat) / 100.0 is var more && more == 1 ? use : Weaker(use, more) with { More = use.More * more };
        var spectral = With("support_spectral_arrows_damage_+%_final_with_spectral_projectiles");
        double lasts = m.Stat("support_spectral_arrows_base_duration_ms") / 1000.0, apart = m.Stat("support_spectral_arrows_delay_between_projectiles_ms") / 1000.0;
        Schedule(contact, t =>
        {
            if (!_spectral.TryGetValue(use.SkillId, out var store)) _spectral[use.SkillId] = store = new();
            store.Waiting.Add((spectral, at, target));
            if (store.Waiting.Count > most) store.Waiting.RemoveAt(0);
            store.FiresAt = t + lasts;
            Schedule(store.FiresAt, now => FireSpectral(store, apart, now));
            return [];
        }, cancellable: true);
        return With("support_spectral_arrows_damage_+%_final_with_non_spectral_projectiles");
    }

    private IEnumerable<byte[]> FireSpectral(SpectralArrows store, double apart, double now)
    {
        if (_playerLife <= 0) store.Waiting.Clear();
        if (store.Waiting.Count == 0 || now < store.FiresAt - 1e-6) return [];
        var (use, at, target) = store.Waiting[0];
        store.Waiting.RemoveAt(0);
        LaunchSpectral(use, target is int i && MonsterAlive(i) ? MonsterCell(i, now) : at, now);
        if (store.Waiting.Count > 0)
        {
            store.FiresAt = now + apart;
            Schedule(store.FiresAt, t => FireSpectral(store, apart, t));
        }
        return [];
    }

    private void LaunchSpectral(AttackUse use, (int X, int Y) at, double now)
    {
        var from = Walk.Cell(now);
        var aim = (X: at.X - from.X, Y: at.Y - from.Y);
        if (aim == (0, 0)) aim = (1, 0);
        var hit = use.Combat?.Hits is [var first, ..] ? first : new Poe2Gems.Hit(0, 0);
        var (min, max) = use.Damage(use.SetOfHit(0), hit.Multiplier);
        var (length, lands) = use.Flight(aim);
        var continuation = AttackContinuation(use, hit, now);
        foreach (var (ux, uy) in AttacksPoe2.Volley(aim, 1))
            _skillProjectiles.Add(new SkillProjectile
            {
                X = from.X, Y = from.Y, Ux = ux, Uy = uy, Release = now, Length = length, Lands = lands, FromPlayer = false,
                Use = use, Set = use.SetOfHit(0), Follows = true, Radius = use.RadiusIsFollowUps ? 0 : AreaCells(hit.Radius), PierceLeft = hit.Pierce, ChainsLeft = hit.Chains,
                Minimum = min, Maximum = max, Stun = hit.Stun, CollisionRadius = Poe2Spells.ProjectileRows.GetValueOrDefault(use.Gem.Effect.Id)?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
                CellsPerSecond = AttackProjectileSpeed(use.Gem.Effect.Id) * SpeedFactor(use.Modifiers), Continuation = continuation, Hits = continuation?.Hits ?? new(),
            });
    }
}
