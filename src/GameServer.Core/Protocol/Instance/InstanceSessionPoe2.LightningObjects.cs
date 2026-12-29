using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Attacks round lightning that lingers:
/// <list type="bullet">
/// <item>Shockchain Arrow: "Hitting such an enemy [Shocked or Electrocuted] will cause your arrow to release a damaging shockwave and
/// Chain towards nearby targets, with those Chaining Hits also releasing a shockwave. After the final Chain, the arrow lodges into the
/// ground as a Lightning Rod. Consumes Shock from enemies it Hits, but not Electrocution". Inferred: that an arrow that finds no more
/// target lodges where it struck last, that the rod bursts with the shockwave's set, and that a chain reaches as far as any
/// (ProjectileContinuationPoe2.BaseChainRangeCells). Not here: that the client's arrow homes in on such enemies.</item>
/// <item>Magnetic Salvo: "missiles at lingering bolts or arrows created by other Lightning Attacks in front of you. The missiles explode
/// if they land close to a lingering bolt or arrow, dealing more damage in a larger area but destroying that bolt or arrow". Inferred:
/// that each goes to one of its own while there are any (the nearest first), the others where a volley at the aim comes down, and that
/// close is the missile's own area.</item>
/// <item>Storm Lance: a spear in the ground "periodically zaps nearby enemies"; detonated "it immediately unleashes a volley of bolts and
/// expires"; with a Frenzy Charge more often and shorter, with a detonation at its end and Shocked Ground. Inferred: that it zaps within
/// the area radius and detonates within the secondary one, that the charged spear's bolts are the second set's, and that a volley has
/// one bolt for an enemy, at most overcharged_spear_detonate_number_of_beams. The client makes the spear in the ground
/// itself (Poe2SkillObjects100.MadeByTheClient).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShockchainBlast = "ShockchainArrowExplosionPlayer", MagneticSalvo = "MagneticSalvoPlayer", StormLanceBolts = "StormLanceBeamPlayer",
        StormLanceVolley = "StormLanceDetonatedBeamPlayer", StormLanceCharged = "StormLanceInfusedPlayer";

    private bool ElectrocutedOrShocked(int i, double now) => now < SpellAilmentOf(i).ShockUntil || now < _electrocutedUntil.GetValueOrDefault(i);

    // ---- Shockchain Arrow ----

    // The arrow aimed at a Shocked enemy goes through the others ("always_pierce_non_shocked_enemies_if_targeting_shocked_enemy").
    private bool ShockchainPierces(SkillProjectile p, int hit, double now) => HitDebuffs && p.Use?.Has(0, "always_pierce_non_shocked_enemies_if_targeting_shocked_enemy") == true
        && p.Target is int aimed && aimed != hit && aimed >= 0 && aimed < _monsters.Count && _monsterLife[aimed] > 0 && ElectrocutedOrShocked(aimed, now) && !ElectrocutedOrShocked(hit, now);

    private IEnumerable<byte[]> Shockchain(AttackUse use, int set, int? struck, double now)
    {
        if (struck is not int first || !ElectrocutedOrShocked(first, now)) return [];
        int chains = use.Value(0, "shockchain_arrow_X_additional_chains_on_first_hitting_shocked_or_electrocuted_enemy") + use.Value(0, "number_of_chains");
        chains = ProjectileContinuationPoe2.BeamChains(use.Modifiers, chains);
        return ShockchainStrikes(use, set, first, chains, [first], now);
    }

    private IEnumerable<byte[]> ShockchainStrikes(AttackUse use, int set, int i, int left, HashSet<int> struck, double now)
    {
        var at = MonsterCell(i, now);
        if (now < SpellAilmentOf(i).ShockUntil)
        {
            SpellAilmentOf(i).ShockUntil = now;
            _consumedUntil[(i, "shocked")] = now + ConsumeImmunitySeconds;
            foreach (var m in RemoveBuff(MonsterId(i), "shocked")) yield return m;
        }
        foreach (var m in AttackArea(use, set, at, SetRadius(use, set), now)) yield return m;
        int next = left <= 0 ? -1 : Enumerable.Range(0, _monsters.Count).Where(k => _monsterLife[k] > 0 && !struck.Contains(k)
            && Distance(MonsterCell(k, now), at) <= ProjectileContinuationPoe2.BaseChainRangeCells + MonsterBody(k).TargetingSize
            && ChainLineClear(at, MonsterCell(k, now))).OrderBy(k => Distance(MonsterCell(k, now), at)).FirstOrDefault(-1);
        if (next < 0)
        {
            Lodge(use, at, now);
            yield break;
        }
        struck.Add(next);
        double flight = Distance(MonsterCell(next, now), at) / (AttackProjectileSpeed(use.Gem.Effect.Id) * ProjectileSpeedFactor(use.SkillId));
        Schedule(now + flight, t =>
        {
            if (_monsterLife[next] <= 0) { Lodge(use, at, t); return []; }
            var (min, max) = use.Damage(0);
            List<byte[]> sent = [.. HitMonster(next, min, max, 0, at, melee: false, t, use, 0)];
            sent.AddRange(ShockchainStrikes(use, set, next, left - 1, struck, t));
            return sent;
        });
    }

    private void Lodge(AttackUse use, (int X, int Y) cell, double now)
    {
        DropRods(_rods.Take(_rods.Count - Math.Max(1, use.Value(0, RodLimit)) + 1).ToList(), now);
        _rods.Add(new(use, cell, now, now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, use.Value(0, RodChains))
            { Id = PlaceSkillObject(SkillObjectPoe2.LightningRod, cell, now, arrow: QuiverArrowRow()) });
    }

    /// <summary>The set a rod bursts with: an arrow's own, or the shockwave's.</summary>
    private static int RodSet(AttackUse use) => use.Count > 1 && use.Id(1) == ShockchainBlast ? 1 : 0;

    // ---- Magnetic Salvo ----

    // The points its missiles come down at (`aim` is relative to the player).
    private IReadOnlyList<(int X, int Y)> SalvoPoints(AttackUse use, IReadOnlyList<(int X, int Y)> fan, (int X, int Y) from, (int X, int Y) aim, double now)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != MagneticSalvo || _rods.Count == 0) return fan;
        var rods = _rods.Where(r => now < r.Until && (r.Cell.X - from.X) * aim.X + (r.Cell.Y - from.Y) * aim.Y > 0 && Distance(r.Cell, from) <= AttackPoe2.RangedAttackRange)
            .OrderBy(r => Distance(r.Cell, from)).Select(r => r.Cell).ToList();
        return [.. fan.Select((point, k) => k < rods.Count ? rods[k] : point)];
    }

    // A missile landed close to a bolt or an arrow: its explosion instead of its hit. Null: it did not.
    private IEnumerable<byte[]>? SalvoExplodes(SkillHit hit, double now)
    {
        if (!HitDebuffs || hit.Use is not { } use || use.Gem.Effect.Id != MagneticSalvo || hit.Set != 0
            || _rods.Where(r => now < r.Until && Distance(r.Cell, hit.Centre) <= hit.Radius).MinBy(r => Distance(r.Cell, hit.Centre)) is not { } rod) return null;
        DropRods([rod], now);
        return AttackArea(use, 1, hit.Centre, SetRadius(use, 1), now);
    }

    // ---- Storm Lance ----

    internal sealed class LodgedSpear(AttackUse use, (int X, int Y) cell, double until, double every)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; } = cell;
        public double Until = until, Next = until;
        public double Every { get; } = every;
    }

    internal readonly List<LodgedSpear> _spears = [];

    /// <summary>The Storm Lances in the ground.</summary>
    public IReadOnlyList<(int X, int Y)> StormLances(double now) { lock (_lock) return [.. _spears.Where(s => now < s.Until).Select(s => s.Cell)]; }

    private void LodgeSpear(AttackUse use, (int X, int Y) cell, double now)
    {
        int set = use.Frenzied ? 1 : 0;
        double seconds = use.Value(set, "base_skill_effect_duration") / 1000.0 * (set == 0 ? use.Modifiers.DurationMultiplier : 1), every = use.Value(set, "overcharged_spear_base_frequency_ms") / 1000.0;
        if (every <= 0) return;
        var own = _spears.Where(s => s.Use.SkillId == use.SkillId).ToList();
        foreach (var old in own.Take(own.Count - Math.Max(1, WithFurtherSets(use, "base_number_of_overcharged_spears_allowed")) + 1)) _spears.Remove(old);
        _spears.Add(new(use, cell, now + seconds, every) { Next = now + every });
    }

    private IEnumerable<byte[]> SpearTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var spear in _spears.ToList())
        {
            for (; spear.Next <= Math.Min(now, spear.Until) + 1e-9; spear.Next += spear.Every) sent.AddRange(Zap(spear, now));
            if (now < spear.Until) continue;
            _spears.Remove(spear);
            if (spear.Use.Frenzied) sent.AddRange(SpearVolley(spear, now));
        }
        return sent;
    }

    private IEnumerable<byte[]> Zap(LodgedSpear spear, double now)
    {
        var use = spear.Use;
        int beam = Enumerable.Range(0, use.Count).FirstOrDefault(k => use.Id(k) == StormLanceBolts), damage = use.Frenzied ? 1 : beam;
        double radius = SetRadius(use, 0) + AreaSlack, chain = AreaCells(use.Value(beam, "arc_chain_distance"));
        var (min, max) = use.Damage(damage);
        var struck = new HashSet<int>();
        var from = spear.Cell;
        for (int left = ProjectileContinuationPoe2.BeamChains(use.Modifiers, use.Value(beam, "number_of_chains")); left >= 0; left--, radius = chain)
        {
            int next = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && !struck.Contains(i) && Distance(MonsterCell(i, now), from) <= radius + MonsterBody(i).TargetingSize
                    && ChainLineClear(from, MonsterCell(i, now))).OrderBy(i => Distance(MonsterCell(i, now), from)).FirstOrDefault(-1);
            if (next < 0) yield break;
            struck.Add(next);
            var source = from;
            from = MonsterCell(next, now);
            foreach (var m in HitMonster(next, min, max, 0, source, melee: false, now, use, damage)) yield return m;
        }
    }

    private IEnumerable<byte[]> SpearVolley(LodgedSpear spear, double now, bool detonated = false)
    {
        var use = detonated ? ByDetonator(spear.Use) : spear.Use;
        int set = Enumerable.Range(0, use.Count).FirstOrDefault(k => use.Id(k) == StormLanceVolley);
        double radius = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) + AreaSlack;
        var (min, max) = use.Damage(set);
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && Distance(MonsterCell(i, now), spear.Cell) <= radius + MonsterBody(i).TargetingSize)
            .OrderBy(i => Distance(MonsterCell(i, now), spear.Cell)).Take(use.Value(0, "overcharged_spear_detonate_number_of_beams")).ToList())
            foreach (var m in HitMonster(i, min, max, 0, spear.Cell, melee: false, now, use, set)) yield return m;
        if (use.Frenzied)
            foreach (var m in AddGround(new("ShockedGround", 0, spear.Cell, AreaCells(use.Value(1, "active_skill_base_tertiary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier),
                use.Value(1, "base_secondary_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers), Hostile: false, Dot: [], Key: $"lance:{use.SkillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0) }, now)) yield return m;
    }

    // A Detonator skill's area.
    private IEnumerable<byte[]> DetonateSpears((int X, int Y) centre, double radius, double now)
    {
        var hit = _spears.Where(s => now < s.Until && Distance(s.Cell, centre) <= radius + ObjectSlack).ToList();
        _spears.RemoveAll(hit.Contains);
        return hit.SelectMany(s => SpearVolley(s, now, detonated: true)).ToList();
    }
}
