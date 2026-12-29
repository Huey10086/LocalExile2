using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The rules of single Sorceress and Witch skills that more than their hit needs: Frost Bomb's pulses, what
/// Contagion passes on, Ice Nova's push and the Frostbolt it starts from.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Frost Bomb ----

    /// <summary>When a Frost Bomb pulses, in seconds after it was placed: at once, then 0.2 s × 1.1^n apart until it bursts (the
    /// client's bomb lays its pulses out so: 0x141cecad0).</summary>
    internal static IEnumerable<double> FrostBombPulses(double fuseSeconds)
    {
        double at = 0, step = 0.2;
        for (; at < fuseSeconds; at += step, step *= 1.1) yield return at;
    }

    /// <summary>Puts the i-th monster on a cell (tests). One that was out of sight and is put into it is there at once, not only with the player's next tile.</summary>
    public void PlaceMonster(int i, (int X, int Y) cell, double now)
    {
        lock (_lock)
        {
            _monsterStates[i].Walk.Place(cell, now);
            if (IsAway(i) && (!ComesAndGoes(i) || SeesMonster(i, Walk.Cell(now), now))) foreach (var _ in ComesBack(i, now)) { }
        }
    }

    private sealed class FrostBomb { public bool Gone; }

    private readonly List<FrostBomb> _frostBombs = [];

    // The bomb at its cell: its pulses, then the burst that leaves the infusion. One more than the limit ends the oldest.
    private void PlaceFrostBomb(SpellCast c, SpellPayload part, (int X, int Y) at, double radius, double fuse, double now)
    {
        var bag = SkillStatBag(c.SkillId);
        int limit = Poe2SkillRecordStats.FrostBombLimit(n => n == "base_maximum_number_of_frost_bombs" ? c.Def.First.Stat(n) : bag.GetValueOrDefault(n), ModifiersOf(c.Cast).LimitAdded);
        while (limit > 0 && _frostBombs.Count >= limit) { _frostBombs[0].Gone = true; _frostBombs.RemoveAt(0); }
        var bomb = new FrostBomb();
        _frostBombs.Add(bomb);
        foreach (var (pulse, after) in FrostBombPulses(fuse).Index())
            Schedule(now + after, t => bomb.Gone ? [] : FrostBombPulse(c, pulse, at, radius, t));
        Schedule(now + fuse, t =>
        {
            if (bomb.Gone) return [];
            _frostBombs.Remove(bomb);
            LeaveInfusion(InfusionPoe2.Cold, at, c.SkillId, t);
            return WithHitConditions(DetonationOnly, 0, () => SpellHitArea(c, part, at, radius, t));
        });
    }

    // "Initially applies {0}% Elemental Exposure and {1}% Exposure per pulse, up to a maximum of {2}%", on the enemies in its
    // radius, none "of level higher than" the skill's (no line in the client's text from 100 on).
    private IEnumerable<byte[]> FrostBombPulse(SpellCast c, int pulse, (int X, int Y) at, double radius, double now)
    {
        var p = c.Def.First;
        int percent = Math.Min(p.Stat("active_skill_all_elemental_exposure_magnitude") + pulse * p.Stat("active_skill_all_elemental_exposure_compounding_magnitude"),
            p.Stat("active_skill_all_elemental_exposure_compounding_magnitude_cap"));
        int highest = p.Stat("frost_bomb_exposure_does_not_apply_to_enemies_of_level_higher_than_X");
        double seconds = p.Stat("base_secondary_skill_effect_duration") / 1000.0;
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || highest is > 0 and < 100 && _monsters[i].Level > highest || !InArea(i, at, radius, now)) continue;
            Provoke(i);
            sent.AddRange(ExposeMonster(i, seconds, now, percent, "exposure_elemental", c.SkillId));
        }
        return sent;
    }

    // ---- Bone Cage ----

    /// <summary>How far apart a Bone Cage's spikes stand on its ring, how often it looks for enemies, and how long a spike takes
    /// at most to come out of the ground (the client's ring of bone: 0x141c6f64d, 0x141c70209, 0x141c6f714).</summary>
    internal const double SpikeSpacing = 5, SpikeCheckSeconds = 0.05, SpikeRiseSeconds = 0.2;

    /// <summary>How many spikes a ring of <paramref name="radius"/> cells has: the whole ones 5 cells apart (0x141c6f653).</summary>
    internal static int SpikeCount(double radius) => (int)(Math.Tau / (SpikeSpacing / radius));

    private sealed class BoneRing
    {
        public bool Gone;
        public double Ends;
        public readonly List<((int X, int Y) At, double Rises)> Spikes = [];
        public readonly HashSet<int> Struck = [];
    }

    private readonly List<BoneRing> _boneRings = [];

    // The ring round the player: spikes that come up one by one and stand for the skill's duration, each up to 2 cells nearer or
    // farther, none behind a wall. One more than the limit ends the oldest ring (0x141c6fd37).
    private IEnumerable<byte[]> PlaceBoneRing(SpellCast c, SpellPayload part, (int X, int Y) centre, double now)
    {
        var first = c.Def.First;
        double radius = first.Radius * CellsPerRadiusUnit * c.Area;
        double reach = first.Stat("active_skill_base_secondary_area_of_effect_radius") * CellsPerRadiusUnit * c.Area;
        double lasts = Math.Max(first.DurationMs, first.Stat("base_skill_effect_duration")) / 1000.0;
        var ring = new BoneRing { Ends = now + SpikeRiseSeconds + lasts };
        int n = SpikeCount(radius);
        for (int k = 0; k < n; k++)
        {
            double a = Math.Tau * k / n, r = radius + _random.Next(-2, 3);
            var at = (X: centre.X + (int)Math.Round(r * Math.Cos(a)), Y: centre.Y + (int)Math.Round(r * Math.Sin(a)));
            if (LineBlockedAt(centre, at) is null) ring.Spikes.Add((at, now + _random.NextDouble() * SpikeRiseSeconds));
        }
        int limit = Math.Max(1, first.Stat("ring_of_bone_maximum_number_of_rings", 1));
        while (_boneRings.Count >= limit) { _boneRings[0].Gone = true; _boneRings.RemoveAt(0); }
        _boneRings.Add(ring);
        return BoneRingStep(c, part, ring, reach, lasts, first.Stat("ring_of_bone_spike_break_chance_%"), now);
    }

    // Each enemy is struck once by a ring, by the nearest standing spike within that spike's reach; the spike breaks with it
    // (0x141c705b0). The enemy's own size does not count.
    private IEnumerable<byte[]> BoneRingStep(SpellCast c, SpellPayload part, BoneRing ring, double reach, double lasts, int breaks, double now)
    {
        if (ring.Gone) return [];
        ring.Spikes.RemoveAll(s => now >= s.Rises + lasts);
        var sent = new List<byte[]>();
        var broken = new HashSet<(int X, int Y)>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || ring.Struck.Contains(i)) continue;
            var at = MonsterCell(i, now);
            var near = ring.Spikes.Where(s => now >= s.Rises && Distance(at, s.At) < reach).OrderBy(s => Distance(at, s.At)).Take(1).ToList();
            if (near.Count == 0) continue;
            ring.Struck.Add(i);
            if (breaks >= 100 || _random.Next(100) < breaks) broken.Add(near[0].At);
            sent.AddRange(SpellHit(c, part, i, near[0].At, now, projectile: false, burst: true));
        }
        ring.Spikes.RemoveAll(s => broken.Contains(s.At));
        if (now >= ring.Ends || ring.Spikes.Count == 0) { ring.Gone = true; _boneRings.Remove(ring); }
        else Schedule(now + SpikeCheckSeconds, t => BoneRingStep(c, part, ring, reach, lasts, breaks, t));
        return sent;
    }

    // ---- Frost Darts ----

    // "Projectiles that Hit a Chilled or Frozen target create chunks of ice that deal additional damage on impacting the ground.
    // Consumes a Cold Infusion if possible to cause each Projectile to lodge into the enemy then explode", each explosion with
    // chunks of its own. Ours: the explosion and the chunks come with the hit (how long a dart is lodged and a chunk flies is not
    // known), and the chunks' distances are even between the skill's least and most.
    private IEnumerable<byte[]> FrostDartHit(SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now)
    {
        bool cold = MonsterChillSlow(i, now) > 0 || FrozenForSkills(i, now);
        var at = MonsterCell(i, now);
        var sent = new List<byte[]>(SpellHit(c, part, i, from, now, projectile: true));
        int chunks = 0;
        var chunk = PartOf(c, "FrostDartsIceMortarPlayer");
        if (cold && chunk is not null) chunks += chunk.Stat("base_number_of_projectiles");
        if (c.With(InfusionPoe2.Cold) && PartOf(c, "FrostDartsExplodePlayer") is { } blast)
        {
            sent.AddRange(SpellHitArea(c, blast, at, SpellRadius(blast.Radius, c), now));
            chunks += blast.Stat("frost_darts_explode_creates_X_mortars");
        }
        if (chunk is null) return sent;
        double least = chunk.Stat("skill_mortar_minimum_projectile_distance"), most = chunk.Stat("skill_mortar_maximum_projectile_distance");
        for (int k = 0; k < chunks; k++)
        {
            double a = _random.NextDouble() * Math.Tau, d = (least + _random.NextDouble() * (most - least)) * CellsPerRadiusUnit;
            sent.AddRange(SpellHitArea(c, chunk, (at.X + (int)Math.Round(d * Math.Cos(a)), at.Y + (int)Math.Round(d * Math.Sin(a))), SpellRadius(chunk.Radius, c), now));
        }
        return sent;
    }

    // BuffDefinitions "Essence Drain": "Debuff inflicts Chaos damage over time." Its picture is essenceDecay.epk.
    private const string EssenceDrainDebuff = "siphon_damage";

    // ---- Contagion ----

    // "Reanimating or detonating a corpse affected by Contagion will cause the Minion or explosion to spread Contagion on hit": the
    // Contagion on each monster's corpse, by the monster. What the hit gives is a first Contagion, not one spread more: the damage per
    // spread counts the deaths it went on from (as main has it). The other debuffs stay behind, the text names Contagion only.
    private readonly Dictionary<int, SpellDot> _contagiousCorpses = [];

    private IEnumerable<byte[]> CorpseContagion(SpellDot? contagion, int i, double now) =>
        contagion?.Spreads is { } c && c.Def.Main is { } part && MonsterAlive(i) ? SpellInfect(c, part, i, now) : [];

    // ---- Ice Nova ----

    /// <summary>The change of a hit's knockback distance in percent by how far its target is from where the blow comes from, as
    /// the client has it (0x141d0b960): between the two stats by the square of the distance (cells) over that of the limit, which
    /// grows with the area; past the limit it goes on falling.</summary>
    internal static int GenericKnockbackPercent(int minimum, int maximum, int limit, double area, int dx, int dy)
    {
        if (minimum == maximum) return minimum;
        int whole = (int)(area * 100 * limit * limit / 100);
        return whole <= 0 ? maximum : (int)(minimum + (maximum - minimum) * ((float)(dx * dx + dy * dy) / whole));
    }

    // The distance percent a spell's hit knocks the i-th monster back by, null when it does not.
    private short? SpellKnockbackOf(SpellCast c, SpellPayload part, int i, (double X, double Y) from) =>
        KnockbackOf(s => SpellStat(part, s), SpellFlag(part, "global_knockback") || SkillStatBag(c.SkillId).GetValueOrDefault("global_knockback") != 0,
            ModifiersOf(c.Cast), i, from, radius: c.Area);

    // ---- Eye of Winter ----

    /// <summary>The speed of the Eye's shards in world units (Projectiles FrozenSphereShard, row 1204), and how near an orb the
    /// Eye passes over it, in cells (ours: no source names it).</summary>
    public const double EyeShardSpeed = 1000, EyeOrbCells = 5;

    // One use of the skill: whom its shards have hit, and the elements the Eye has taken on.
    internal sealed class WinterEye
    {
        public readonly HashSet<int> Hit = [];
        public readonly HashSet<Poe2DamageType> Elements = [];
    }

    /// <summary>The turn of the k-th shard against the Eye's facing, in radians: the client turns each shard -1500 degrees / n on, n the
    /// projectiles per second (0x141f64634; n 0x141cf7aa0), and waits 1 / n seconds between them (0x141f646a5).</summary>
    internal static double EyeShardTurn(int k, int perSecond) => -1500 * Math.PI / 180 / perSecond * k;

    // The Eye flies without hitting and throws a shard every 1 / n seconds. It is 60 cells off at the shard's angle that the client
    // aims each (0x141f64486-0x141f644b0: x + 60 sin, y + 60 cos). The first shard after one interval and the flights' default
    // range are ours.
    private void PlaceWinterEye(SpellCast c, SpellPayload part, (int X, int Y) own, double now)
    {
        var target = (own.X + c.Aim.X, own.Y + c.Aim.Y);
        var release = ProjectileGeometry ? ProjectileRelease(c, part, own, target, now) : null;
        (double X, double Y) from = own, way = c.Aim;
        if (release is { } r)
        {
            var point = Poe2Projectiles.Fan(r, 1, FanStatsOf(c.Def, part))[0];
            var cell = Poe2Projectiles.CellOf(r.Spawn);
            (from, way) = ((cell.X, cell.Y), ((point - r.Spawn).X, (point - r.Spawn).Y));
        }
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        way = length < 1e-6 ? (0, 1) : (way.X / length, way.Y / length);
        double factor = ProjectileSpeedFactor(c.SkillId), speed = SpellProjectileSpeed(c), range = SpellProjectileRange(c.Def, part, speed);
        double facing = Math.Atan2(way.Y, way.X) + Math.PI / 2, shard = EyeShardSpeed / UnitsPerCell * factor;
        int perSecond = SpellProjectileCount(c, part);
        var eye = c with { Eye = new() };
        var open = ShotOpen(ProjectileCollisionRadius(c.Def));
        for (int k = 0; (k + 1.0) / perSecond * speed <= range; k++)
        {
            double after = (k + 1.0) / perSecond, turn = facing + EyeShardTurn(k, perSecond);
            (double X, double Y) at = (from.X + way.X * speed * after, from.Y + way.Y * speed * after);
            if (open?.Invoke((int)Math.Floor(at.X), (int)Math.Floor(at.Y)) == false) break;
            Schedule(now + after, t =>
            {
                TakeOnElements(eye.Eye!, at, t);
                SpellFlyFrom(eye, part, at, (Math.Sin(turn), Math.Cos(turn)), shard, Poe2Spells.DefaultRange, t, SpellContinuation(eye, part));
                return [];
            });
        }
    }

    // "If the Eye passes over an Elemental Ground Surface or Orb, it will take on that surface's effect".
    private void TakeOnElements(WinterEye eye, (double X, double Y) at, double now)
    {
        foreach (var g in _grounds.Where(g => Covers(g, at, now)))
            if (g.Ailment is GroundAilment.Ignite or GroundAilment.Chill or GroundAilment.Shock)
                eye.Elements.Add(g.Ailment == GroundAilment.Ignite ? Poe2DamageType.Fire : g.Ailment == GroundAilment.Chill ? Poe2DamageType.Cold : Poe2DamageType.Lightning);
        foreach (var orb in _spellOrbs.Where(o => (at.X - o.Centre.X) * (at.X - o.Centre.X) + (at.Y - o.Centre.Y) * (at.Y - o.Centre.Y) <= EyeOrbCells * EyeOrbCells))
            eye.Elements.Add(orb.StormCloud ? Poe2DamageType.Lightning : Poe2DamageType.Fire);
    }

    // A shard's hit: more with the use's first against this enemy, and the taken on elements as damage gained.
    private IEnumerable<byte[]> EyeShardHit(SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now)
    {
        if (c.Eye!.Hit.Add(i)) c = c with { More = c.More * (1 + c.Def.First.Stat("eye_of_winter_first_hit_damage_+%_final") / 100.0) };
        if (c.Eye!.Elements.Count > 0)
        {
            var stats = new Dictionary<string, int>(part.Stats);
            foreach (var e in c.Eye.Elements)
            {
                string gain = $"active_skill_base_all_damage_%_to_gain_as_{e.ToString().ToLowerInvariant()}";
                stats[gain] = stats.GetValueOrDefault(gain) + c.Def.First.Stat("eye_of_winter_damage_%_to_gain_as_element_per_ground_effect_type");
            }
            part = part with { Stats = stats };
        }
        return SpellHit(c, part, i, from, now, projectile: true);
    }

    internal sealed class FlyingBolt((double X, double Y) From, (double X, double Y) Way, double Speed, double Start, FlyingBolt? parent)
    {
        public double End { get; set; }
        // Continuations are planned at launch. Consuming a bolt cancels its future branches too,
        // without consuming its siblings or a different missile of the same cast.
        public bool Consumed { get; set; }
        public bool Used => Consumed || parent?.Used == true;
        public bool Active(double now) => Start + Shift <= now && now < End && !Used;
        public double Shift { get; set; }
        public (int X, int Y) At(double t) => ((int)Math.Round(From.X + Way.X * Speed * (t - Start - Shift)), (int)Math.Round(From.Y + Way.Y * Speed * (t - Start - Shift)));
    }

    private readonly List<FlyingBolt> _frostbolts = [];

    private FlyingBolt? TrackBolt(SpellCast c, (double X, double Y) from, (double X, double Y) dir, double speed, double now, double end)
    {
        if (c.Def.EffectId != "FrostboltPlayer") return null;
        // A chain or fork can start in the future while its parent is still in flight.
        _frostbolts.RemoveAll(b => b.Used || observationTime >= b.End);
        var bolt = new FlyingBolt(from, dir, speed, now, c.Bolt) { End = end };
        _frostbolts.Add(bolt);
        return bolt;
    }

    /// <summary>Where the player's Frostbolts are now (tests).</summary>
    internal IReadOnlyList<(int X, int Y)> Frostbolts(double now) { lock (_lock) return [.. _frostbolts.Where(b => b.Active(now)).Select(b => b.At(now))]; }

    // The player's own Frostbolt a spell aimed at `aim` is cast on, as the client's Ice Nova takes it (0x141dfee40): of those in
    // flight with a clear line from the player, the one nearest the aim, when it is nearer to it than the player is.
    private FlyingBolt? FrostboltAt((int X, int Y) aim, double now)
    {
        _frostbolts.RemoveAll(b => now >= b.End);
        var from = Walk.Cell(now);
        var bolt = _frostbolts.Where(b => b.Active(now) && LineBlockedAt(from, b.At(now)) is null)
            .OrderBy(b => Distance(b.At(now), aim)).FirstOrDefault();
        return bolt is not null && Distance(bolt.At(now), aim) <= Distance(from, aim) ? bolt : null;
    }
}
