using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Gas clouds (Gas Grenade, Gas Arrow and the other skills whose cloud set poisons without a hit) and what Detonator skills set
/// off (KeywordPopups Detonator: "can cause flammable gas, Oil, explosives, and similar effects to explode on contact"):
/// <list type="bullet">
/// <item>a cloud grows by active_skill_ground_effect_radius_+%_final_per_second up to its most, and "Inflicts Necrotic Poison on
/// targets within the cloud as though Hitting them": a poison beside the others, never spread, "only a single Necrotic Poison from
/// gas clouds at a time" (the buff gas_cloud_poison);</item>
/// <item>the area of a Detonator skill that touches the cloud ends it with a hit of its explosion set, all over the cloud as large
/// as it is then (inferred: that set has no radius);</item>
/// <item>Explosive Shot: "The explosion will cause any Grenades in its area of effect to also explode", those that lie there.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The key of the damage over time and the debuff of a gas cloud's poison.</summary>
    public const string GasPoison = "necrotic", GasPoisonBuff = "gas_cloud_poison";

    private const string GrenadeBlast = "ExplosiveShotExplosionPlayer";

    private static readonly HashSet<string> GasBlasts = new(StringComparer.Ordinal)
    {
        "ToxicGrenadeCloudExplosionPlayer", "GasArrowGasExplosionPlayer", "AcidicConcoctionCloudExplosionPlayer",
        "ReleaseToxinsGasExplosionPlayer", "PestilentVolleyGasExplosionPlayer", "PoisonTrapGasExplosionPlayer",
    };

    internal sealed class GasCloud(AttackUse use, int set, (int X, int Y) cell, double radius, double since, double until)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; } = cell;
        public double Until { get; private set; } = until;
        private double _since = since;

        // With Encroaching Ground's growth (GroundGrowth).
        private readonly (double PerSecond, double Most) _grows = GroundGrowth(use.Modifiers, use.Value(set, "active_skill_ground_effect_radius_+%_final_per_second"),
            use.Value(set, "active_skill_ground_effect_radius_+%_final_per_second_max"));

        public double Radius(double now) => radius * (1 + Math.Min(_grows.Most, _grows.PerSecond * (now - _since))) * _blown.Aggregate(1.0, (a, b) =>
            a * (1 + b.Share * (b.Seconds <= 0 ? 1 : Math.Clamp((now - b.From) / b.Seconds, 0, 1))));

        // Concussive Trap's wave: larger by a share, evenly over a time.
        private readonly List<(double Share, double From, double Seconds)> _blown = [];
        public void Expand(double share, double now, double seconds) => _blown.Add((share, now, seconds));
    }

    internal readonly List<GasCloud> _gasClouds = [];

    /// <summary>The gas clouds: their cell and their radius (cells) at <paramref name="now"/>.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Radius)> GasClouds(double now)
    {
        lock (_lock) return [.. _gasClouds.Where(c => now < c.Until).Select(c => (c.Cell, c.Radius(now)))];
    }

    // A cloud from now on: what stands in it is poisoned at once and at each tick.
    private IEnumerable<byte[]> AddGasCloud(AttackUse use, int set, (int X, int Y) centre, double radius, double seconds, double now, CarriedPoison? spread = null)
    {
        var cloud = new GasCloud(use, set, centre, radius, now, now + seconds);
        _gasClouds.Add(cloud);
        AddResidue(use.Modifiers, centre, cloud.Radius, now, cloud.Until, _ => _gasClouds.Contains(cloud));
        for (double after = PoisonCloudTickSeconds; after <= seconds + 1e-6; after += PoisonCloudTickSeconds)
            Schedule(now + after, t => _gasClouds.Contains(cloud) ? PoisonArea(use, set, centre, cloud.Radius(t), null, t, gas: true, spread) : []);
        Schedule(cloud.Until, _ => { _gasClouds.Remove(cloud); return []; });
        RiddleWithVipers(use.SkillId, use.Modifiers, centre, t => _gasClouds.Contains(cloud) && t < cloud.Until ? cloud.Radius(t) + AreaSlack : null, now);
        return PoisonArea(use, set, centre, radius, null, now, gas: true, spread);
    }

    // The area of a Detonator skill.
    private IEnumerable<byte[]> DetonateAround((int X, int Y) centre, double radius, double now)
    {
        // Persistent Ground II: "cannot be destroyed except by expiring" (ground_effects_cannot_trigger, which the client does not read).
        var lit = _gasClouds.Where(c => now < c.Until && c.Use.Modifiers.Stat("ground_effects_cannot_trigger") == 0 && Distance(c.Cell, centre) <= radius + c.Radius(now)).ToList();
        _gasClouds.RemoveAll(lit.Contains);
        foreach (var cloud in lit)
            for (int set = 1; set < cloud.Use.Count; set++)
                if (GasBlasts.Contains(cloud.Use.Id(set)))
                    foreach (var msg in AttackArea(ByDetonator(cloud.Use), set, cloud.Cell, cloud.Radius(now), now)) yield return msg;
        foreach (var msg in DetonateMinionGas(centre, radius, now)) yield return msg;
        foreach (var msg in DetonateLodged(centre, radius, now)) yield return msg;
        foreach (var msg in DetonateSpellGas(centre, radius, now)) yield return msg;
        EndResidues(now);
        foreach (var msg in LightOil(centre, radius, now)) yield return msg;
        foreach (var msg in DetonateSpears(centre, radius, now)) yield return msg;
        foreach (var msg in DetonateExplosives(centre, radius, now)) yield return msg;
        foreach (var msg in DetonateBombs(centre, radius, now)) yield return msg;
        DetonatePlanned(centre, radius, now);
    }

    // Planned Fuse: "causing the grenades to be Detonatable and deal more damage when exploding, but preventing them from exploding in any
    // other way and Limiting the amount of active grenades". They lie without an end, for the data gives none; one more than the
    // limit has the oldest go without a blast (inferred: that would be another way to explode). The small grenades of a
    // Cluster Grenade keep their own fuse (ours).
    private const string OnlyByDetonators = "grenade_only_detonate_from_detonators", GrenadeLimit = "base_grenade_limit";

    private sealed record PlannedGrenade(AttackUse Use, IReadOnlyList<Poe2Gems.Hit> Hits, AttackPoe2 Weapon, (int X, int Y) Cell, double Down, double Released, bool Twice);

    private readonly List<PlannedGrenade> _plannedGrenades = [];

    /// <summary>The cells of the grenades that wait for a Detonator (Planned Fuse), the oldest first.</summary>
    public IReadOnlyList<(int X, int Y)> PlannedGrenades(double now) { lock (_lock) return [.. LyingPlanned(now).Select(g => g.Cell)]; }

    private List<PlannedGrenade> LyingPlanned(double now)
    {
        foreach (var skill in _plannedGrenades.Where(g => g.Released <= now).GroupBy(g => g.Use.SkillId).ToList())
            if (skill.Last().Use.Modifiers.Stat(GrenadeLimit) is > 0 and var most)
                foreach (var old in skill.SkipLast(most)) _plannedGrenades.Remove(old);
        return [.. _plannedGrenades.Where(g => g.Down <= now)];
    }

    private void DetonatePlanned((int X, int Y) centre, double radius, double now)
    {
        if (_plannedGrenades.Count == 0) return;
        foreach (var grenade in LyingPlanned(now).Where(g => Distance(g.Cell, centre) <= radius + AreaSlack))
        {
            _plannedGrenades.Remove(grenade);
            foreach (double bursts in grenade.Twice ? new[] { now, now + SecondBlastSeconds } : [now])
            {
                AddAreaHits(StationaryGrenade(ByDetonator(grenade.Use), grenade.Down, bursts),
                    grenade.Hits, grenade.Weapon, bursts, grenade.Cell, null, grenade.Released);
                ScheduleAction(bursts, t => LeaveScraps(grenade.Cell, t));
            }
        }
    }

    // The grenades that lie within the area go off now; those still in the air fly on.
    private void SetOffGrenades((int X, int Y) centre, double radius, double now)
    {
        for (int k = 0; k < _skillHits.Count; k++)
            if (_skillHits[k] is { Down: { } down } grenade && now >= down && now < grenade.At && Distance(grenade.Centre, centre) <= radius)
                _skillHits[k] = grenade with { At = now };
        foreach (var mini in _minis.Where(m => Distance(m.Cell, centre) <= radius).ToList()) Schedule(now, mini.Burst);
    }

    // Poisoned by any poison, a gas cloud's too: "behaves identically to regular Poison".
    internal bool Poisoned(uint id, double now) => HasBuff(id, "poison", now) || HasBuff(id, GasPoisonBuff, now);

    // Voltaic Grenade: "causing all Lightning Hits against enemies to contribute to Electrocution buildup for a duration".
    private const string ElectrocutedByAll = "receive_electrocution_buildup";

    private IEnumerable<byte[]> OpenToElectrocution(AttackUse use, int set, int i, double now) =>
        set != 0 || use.Id(0) != "ShockGrenadePlayer" ? [] : ApplyBuff(MonsterId(i), ElectrocutedByAll,
            use.Value(0, "base_secondary_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, now, use.SkillId);
}
