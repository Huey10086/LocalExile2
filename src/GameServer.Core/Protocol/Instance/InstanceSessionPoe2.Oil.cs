using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Oil Grenade's oil (KeywordPopups Oil, OilGround): what it covers, and what stands in it, is slowed by
/// skill_base_oil_movement_speed_+%_final_to_apply and has Exposure of skill_base_oil_exposure_-_to_total_elemental_resistance.
/// "Ignited enemies, Ignited Ground, or Detonator Skills that touch the Oil cause it to catch fire, Igniting enemies instead of
/// Slowing them, but still inflicting the Exposure"; a covered enemy is ignited by the last two, which "removes the Oil, but the
/// Exposure will remain for the duration of that Ignite". The ignite is that of a hit with the second set's fire damage times
/// skill_main_hand_total_attack_fire_damage_permyriad_to_add_as_unscalable_damage_to_oil_ground_ignite.
/// Inferred: that the cover lasts as long as the ground, that "nearby" is the grenade's area, that burning oil lies for what was left
/// of its time, and the middle of the damage instead of a roll.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string OilGrenade = "OilGrenadePlayer", OilGround = "OilGrenadeOilGroundPlayer", OilBuff = "ground_oil";

    private sealed class OilPatch((int X, int Y) cell, double radius, double from, double until, (double PerSecond, double Most) grows)
    {
        public (int X, int Y) Cell { get; } = cell;
        public double Radius(double now) => radius * (1 + Math.Min(grows.Most, grows.PerSecond * Math.Max(0, now - from)));
        public double Until = until;
        public bool Burns;
    }

    private readonly List<OilPatch> _oil = [];
    private readonly Dictionary<int, (AttackUse Use, int Set, double Until)> _oiled = [];

    /// <summary>The oil on the ground: its cell, its radius (cells) and whether it burns.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Radius, bool Burns)> OilOnGround(double now)
    {
        lock (_lock) return [.. _oil.Where(o => now < o.Until).Select(o => (o.Cell, o.Radius(now), o.Burns))];
    }

    /// <summary>The share of its movement speed a monster covered in oil keeps.</summary>
    public double MonsterOiled(int i, double now) => _oiled.TryGetValue(i, out var on) && now < on.Until
        ? 1 + on.Use.Value(0, "skill_base_oil_movement_speed_+%_final_to_apply") / 100.0 * MonsterSlowShare(i) : 1;

    // Enemies covered in oil "have 200% more Magnitude of Flammability inflicted on them" (KeywordPopups Oil).
    private double OilyFlammability(int i, double now) => _oiled.TryGetValue(i, out var on) && now < on.Until ? 3 : 1;

    // The grenade bursts: its hits come before.
    private IEnumerable<byte[]> SprayOil(AttackUse use, int set, (int X, int Y) centre, double radius, double now)
    {
        double seconds = use.Value(0, use.Id(set) == OilBarrageOil ? "base_skill_effect_duration" : "base_secondary_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers);
        var grows = GroundGrowth(use.Modifiers, 0, 0);
        var patch = new OilPatch(centre, radius, now, now + seconds, grows);
        _oil.Add(patch);
        Schedule(patch.Until, _ => { _oil.Remove(patch); return []; });
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterTargetable(i, now) && InArea(i, centre, radius + AreaSlack, now)) sent.AddRange(CoverInOil(i, use, set, patch.Until, now));
        sent.AddRange(AddGround(new("Oil", use.Value(0, "ground_oil_art_variation"), centre, radius, seconds, Hostile: false, Dot: [], Key: $"oil:{use.SkillId}")
        {
            Grows = grows,
            Stand = (i, t) =>
            {
                if (!patch.Burns && (HasBuff(MonsterId(i), "ignited", t) || OnFire(patch, t))) patch.Burns = true;
                if (patch.Burns) return BurnOil(i, use, set, t);
                const double Often = GroundTickSeconds * 1.5;   // who stands in it stays covered to the next tick, and a moment after leaving
                return _oiled.TryGetValue(i, out var on) && t + Often < on.Until ? [] : CoverInOil(i, use, set, t + Often + GroundLingerSeconds, t);
            },
        }, now));
        return sent;
    }

    // "... or when it impacts an Enemy": one that stands where it comes down at `down`, before its fuse is through.
    private void BurstOnImpact(AttackUse use, (int X, int Y) lands, double down) => Schedule(down, t =>
    {
        if (Enumerable.Range(0, _monsters.Count).Any(i => _monsterLife[i] > 0 && Distance(MonsterCell(i, t), lands) <= MonsterBody(i).TargetingSize + AreaSlack))
            for (int k = 0; k < _skillHits.Count; k++)
                if (_skillHits[k] is { Down: { } at } hit && at == down && hit.Use == use && hit.Centre == lands && hit.At > t) _skillHits[k] = hit with { At = t };
        return [];
    });

    private bool OnFire(OilPatch patch, double now) => _grounds.Any(g => g.Spec is { Hostile: false, Type: "IgnitedGround" }
        && Math.Sqrt(Math.Pow(g.Spec.Centre.X - patch.Cell.X, 2) + Math.Pow(g.Spec.Centre.Y - patch.Cell.Y, 2)) <= g.Radius(now) + patch.Radius(now));

    private IEnumerable<byte[]> CoverInOil(int i, AttackUse use, int set, double until, double now)
    {
        bool covered = _oiled.TryGetValue(i, out var on) && now < on.Until;
        if (covered) until = Math.Max(until, on.Until);
        _oiled[i] = (use, set, until);
        var sent = new List<byte[]>();
        if (!covered || until > on.Until) sent.AddRange(ApplyBuff(MonsterId(i), OilBuff, until - now, now, use.SkillId, values: [use.Value(0, "skill_base_oil_movement_speed_+%_final_to_apply")]));
        sent.AddRange(ExposeMonster(i, until - now, now, use.Value(0, "skill_base_oil_exposure_-_to_total_elemental_resistance"), skillId: use.SkillId));
        return sent;
    }

    private IEnumerable<byte[]> BurnOil(int i, AttackUse use, int set, double now)
    {
        var sent = new List<byte[]>();
        if (_oiled.Remove(i)) sent.AddRange(HideBuff(MonsterId(i), OilBuff, now));
        double fire = use.Typed?.Invoke(set, use.Multiplier(set)) is { } typed ? (typed.Minimum.Fire + typed.Maximum.Fire) / 2 : 0;
        fire *= use.Value(set, "skill_main_hand_total_attack_fire_damage_permyriad_to_add_as_unscalable_damage_to_oil_ground_ignite") / 10_000.0;
        if (fire > 0)
            sent.AddRange(ApplyHitAilments(use.SkillId, s => use.Value(set, s), f => f == "always_ignite" || use.Has(set, f), use.Modifiers, i,
                [(Poe2DamageType.Fire, Math.Max(1, (int)Math.Round(fire)))], now, attack: true));
        double left = _spellDots.Where(d => d.Monster == i && d.Key == "ignite").Select(d => d.Until - now).DefaultIfEmpty(0).Max();
        sent.AddRange(ExposeMonster(i, left, now, use.Value(0, "skill_base_oil_exposure_-_to_total_elemental_resistance"), skillId: use.SkillId));
        return sent;
    }

    // A Detonator skill's area: the oil it touches burns, and the covered enemies in it are ignited.
    private IEnumerable<byte[]> LightOil((int X, int Y) centre, double radius, double now)
    {
        foreach (var patch in _oil.Where(o => now < o.Until && Distance(o.Cell, centre) <= radius + o.Radius(now))) patch.Burns = true;
        foreach (var (i, on) in _oiled.Where(x => now < x.Value.Until && _monsterLife[x.Key] > 0 && Distance(MonsterCell(x.Key, now), centre) <= radius).ToList())
            foreach (var msg in BurnOil(i, on.Use, on.Set, now)) yield return msg;
    }

    // Ignited Ground ignites the covered enemies on it.
    private IEnumerable<byte[]> LightOiled(int i, double now) =>
        _oiled.TryGetValue(i, out var on) && now < on.Until ? BurnOil(i, on.Use, on.Set, now) : [];
}
