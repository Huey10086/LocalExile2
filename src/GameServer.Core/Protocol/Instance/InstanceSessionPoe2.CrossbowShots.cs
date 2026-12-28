using GameServer.Core.World;
namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The shards of Ice Shards and the merging bolts (client build 27491293).
/// <para>Ice Shards: each bolt leaves a shard where it strikes the ground, permafrost_shard_limit at most. It arms after
/// permafrost_shard_arming_time_ms; from then on it explodes when an enemy is within
/// permafrost_shard_detection_base_area_of_effect_radius, with up to permafrost_shard_damage_+%_final_after_1_second more damage,
/// which grows evenly over permafrost_shard_bonus_damage_delay_ms from the arming (0x14166f980). The client makes and draws the shards
/// itself (permafrost_mine.ot no_serialise). hazard_damage_+%_final_for_first_500_ms_when_not_killed_by_self has no use here: nothing on
/// this server sets off a hazard that is not armed.</para>
/// <para>KeywordPopups Merging: "bolts have fragments that can hit the same target at the same time to combine their damage into a
/// single Hit". Here: those of one shot that strike a target in the same tick. Shockburst Shards: such a hit on an enemy that is Shocked
/// or Electrocuted sends out a pulse, with shockburst_shards_pulse_area_of_effect_+%_final_per_source_hit_count more area for each
/// fragment and as many times its damage as fragments struck (0x141c4ebf0: 100 × n − 100 % more).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShockburstPulse = "ShockburstShardsExplosionPlayer";

    private sealed class GroundShard(AttackUse use, int set, (int X, int Y) cell, double since, double until)
    {
        public AttackUse Use => use;
        public int Set => set;
        public (int X, int Y) Cell => cell;
        public double Since = since, Until = until;
    }

    private readonly List<GroundShard> _groundShards = [];

    /// <summary>The ice shards on the ground.</summary>
    public IReadOnlyList<(int X, int Y)> GroundShards { get { lock (_lock) return [.. _groundShards.Select(s => s.Cell)]; } }

    private void LeaveShard(AttackUse use, int set, (int X, int Y) cell, double now)
    {
        int most = Math.Max(1, use.Value(set, "permafrost_shard_limit"));
        while (_groundShards.Count >= most) _groundShards.RemoveAt(0);
        _groundShards.Add(new(use, set, cell, now, now + use.Value(set, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier));
    }

    private IEnumerable<byte[]> ShardTick(double now)
    {
        if (_groundShards.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var shard in _groundShards.ToList())
        {
            if (now >= shard.Until) { _groundShards.Remove(shard); continue; }
            double armed = now - shard.Since - shard.Use.Value(shard.Set, "permafrost_shard_arming_time_ms") / 1000.0;
            double near = AreaCells(shard.Use.Value(shard.Set, "permafrost_shard_detection_base_area_of_effect_radius"));
            if (armed < 0 || !Enumerable.Range(0, _monsters.Count).Any(i => MonsterAliveInWorld(i) && InArea(i, shard.Cell, near, now))) continue;
            _groundShards.Remove(shard);
            double grown = Math.Clamp(armed / Math.Max(0.001, shard.Use.Value(shard.Set, "permafrost_shard_bonus_damage_delay_ms") / 1000.0), 0, 1),
                more = 1 + grown * shard.Use.Value(shard.Set, "permafrost_shard_damage_+%_final_after_1_second") / 100.0;
            var use = Weaker(shard.Use, more) with { More = shard.Use.More * more };
            sent.AddRange(AttackArea(use, shard.Set, shard.Cell, SetRadius(use, shard.Set), now));
        }
        return sent;
    }

    // ---- merging fragments ----

    private sealed class MergedHit(AttackUse use, int set, int monster, (int X, int Y) from, double flown)
    {
        public AttackUse Use => use;
        public int Set => set;
        public int Monster => monster;
        public (int X, int Y) From => from;
        public double Flown => flown;
        public int Minimum, Maximum, Stun, Fragments;
    }

    private readonly List<MergedHit> _merged = [];

    private void Merge(SkillProjectile p, int monster, (int X, int Y) from, double flown)
    {
        var hit = _merged.FirstOrDefault(m => m.Monster == monster && m.Set == p.Set && ReferenceEquals(m.Use, p.Use));
        if (hit is null) _merged.Add(hit = new(p.Use!, p.Set, monster, from, flown));
        (hit.Minimum, hit.Maximum, hit.Stun, hit.Fragments) = (hit.Minimum + p.Minimum, hit.Maximum + p.Maximum, hit.Stun + p.Stun, hit.Fragments + 1);
    }

    private IEnumerable<byte[]> MergedHits(double now)
    {
        if (_merged.Count == 0) return [];
        var sent = new List<byte[]>();
        var hits = _merged.ToList();
        _merged.Clear();
        foreach (var hit in hits)
        {
            bool charged = now < SpellAilmentOf(hit.Monster).ShockUntil || MonsterElectrocuted(hit.Monster, now);
            var cell = MonsterCell(hit.Monster, now);
            _hitFlown = hit.Flown;
            int before = sent.Count;
            sent.AddRange(HitMonster(hit.Monster, hit.Minimum, hit.Maximum, hit.Stun, hit.From, melee: false, now, hit.Use with { Fragments = hit.Fragments }, hit.Set));
            _hitFlown = null;
            if (!charged || sent.Count == before || hit.Use.Id(1) != ShockburstPulse) continue;
            var use = Weaker(hit.Use, hit.Fragments) with { More = hit.Use.More * hit.Fragments };
            double wider = Math.Sqrt(1 + hit.Fragments * use.Value(1, "shockburst_shards_pulse_area_of_effect_+%_final_per_source_hit_count") / 100.0);
            sent.AddRange(AttackArea(use, 1, cell, SetRadius(use, 1) * wider, now));
        }
        return sent;
    }

    // ---- Glacial Bolt ----

    /// <summary>The object of a crystal of the walls (CrossbowPermafrostWall.ot: FrostWallBase, 85 % of its size).</summary>
    public const string GlacialWallObject = "Metadata/MiscellaneousObjects/FrostWall/CrossbowPermafrostWall";

    /// <summary>From one crystal of a wall to the next, in cells: their object's size, twice, at 85 %.</summary>
    public const double GlacialWallStep = 2 * CrystalSize * 0.85;

    /// <summary>Where the crystals of the two walls stand. Inferred: the client gets them as objects and has only the walls' length
    /// (wall_maximum_length), so that both begin where the bolt ends and go on to the left and the right of its flight, 45 degrees
    /// off it, is ours.</summary>
    public static List<(int X, int Y)> GlacialWalls((int X, int Y) end, (double X, double Y) way, double length)
    {
        double facing = way == (0, 0) ? 0 : Math.Atan2(way.Y, way.X);
        List<(int X, int Y)> cells = [end];
        foreach (int side in (int[])[-1, 1])
            for (double d = GlacialWallStep; d <= length; d += GlacialWallStep)
                cells.Add((end.X + (int)Math.Round(d * Math.Cos(facing + side * Math.PI / 4)), end.Y + (int)Math.Round(d * Math.Sin(facing + side * Math.PI / 4))));
        return cells;
    }

    private void RaiseIceWalls(AttackUse use, int set, (int X, int Y) end, (double X, double Y) way, double now)
    {
        double until = now + use.Value(set, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        foreach (var cell in GlacialWalls(end, way, AreaCells(use.Value(set, "wall_maximum_length"))))
            if (_walkable?.Invoke(cell.X, cell.Y) != false)
                _standing.Add(new(use, cell, until, false, IceCrystalLife(use, set, now)) { Wall = true, Placed = now, Id = PlaceSkillObject(GlacialWallObject, cell, now, owner: PlayerId) });
    }

    // ---- Ice Crystals and monsters ----

    /// <summary>What the client makes of the crystals' pushiness_size of 4 (FrostWallBase.ot; 0x1420ed330: times ten), as a monster's
    /// pushiness, and by how much a mover's must be greater to push a body aside (0x1420fb150: more than 9).</summary>
    public const int CrystalPushiness = 40, PushingMargin = 9;

    /// <summary>Whether a monster breaks the Ice Crystals in its way ("larger monsters will destroy Ice Crystals in their path", KeywordPopups
    /// IceCrystals): it pushes them, and they die of a push (actor_dies_on_push). The others walk round them. The crystal of
    /// Frozen Locus does neither (OrbOfIce.ot: non_blocking_but_hittable, set_actor_dies_on_push = 0).</summary>
    public static bool BreaksIceCrystals(int pushiness) => pushiness > CrystalPushiness + PushingMargin;

    // The crystals in the way of a monster that cannot push them.
    private IEnumerable<Poe2Pathfinder.Body> CrystalsBefore(int i) => _standing.Count == 0 || BreaksIceCrystals(_monsters[i].Variety?.Pushiness ?? 0) ? []
        : _standing.Where(o => o.Wall).Select(o => new Poe2Pathfinder.Body(o.Cell.X, o.Cell.Y, (int)CrystalSize));

    // A large monster that walks into a crystal breaks it; its explosion strikes what stands there, as any does.
    private List<byte[]> MonstersBreakIce(double now)
    {
        var sent = new List<byte[]>();
        foreach (var o in _standing.Where(o => o.Wall).ToList())
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !BreaksIceCrystals(_monsters[i].Variety?.Pushiness ?? 0)) continue;
                var cell = _monsterStates[i].Walk.KnownCell(now);
                if (cell == _monsterStates[i].Walk.KnownCell(now - 0.1) || !Poe2Bodies.Blocks(cell, MonsterBody(i).Size, new(o.Cell.X, o.Cell.Y, (int)CrystalSize))) continue;
                sent.AddRange(BreakCrystal(o, false, now, byMonster: true));
                break;
            }
        return sent;
    }

    private IEnumerable<byte[]> BreakCrystal(StandingObject o, bool shattered, double now, bool byMonster = false)
    {
        if (!_standing.Contains(o)) return [];
        ShatterStanding(o, now);
        double Of(string stat) => shattered ? 1 + o.Use.Value(1, stat) / 100.0 : 1;
        double more = Of("ice_crystal_shatter_detonation_damage_+%_final");
        if (byMonster && now < o.Placed + 0.5) more *= 1 + o.Use.Value(1, "ice_crystals_damage_+%_final_for_first_500_ms_when_not_killed_by_self") / 100.0;
        var use = more == 1 ? o.Use : Weaker(o.Use, more) with { More = o.Use.More * more };
        return CrystalDestroyed(o.Full, now).Concat(AttackArea(use, 1, o.Cell, SetRadius(use, 1) * Math.Sqrt(Of("ice_crystal_shatter_detonation_area_of_effect_+%_final")), now));
    }

    // ---- Plasma Blast ----

    private const string ChargedShot = "PlasmaBlastPlayer";

    /// <summary>From this share of the charge on the client no longer lets it be broken off (its clip power_shot_lightning_channel's lock,
    /// 703 to 1000 ms; the action's test 0x141c4d7b0).</summary>
    public const double ChargeLock = 0.703;

    // The bolt is charged for the attack's whole time and then leaves by itself (0x141c4c7b0: the time left is the action's); let go
    // sooner it "cannot be fired at all". What comes after the shot lasts channel_end_duration_as_%_of_use_time.
    private bool BeginCharge(uint skillId, Poe2Gems.Combat? combat, AttackPoe2 weapon, int? monster, (int X, int Y) aim, double now)
    {
        if (combat?.Shot is not { Id: ChargedShot } shot || Loads(skillId) || BoltOf(skillId, shot) is not { } bolt) return false;
        double use = PlayerAttackClock(skillId, weapon, InstanceGemsPoe2.Supported(bolt.Combat, GemModifiers(skillId))).Seconds, start = Math.Max(now, _attackFreeAt);
        double end = use * (bolt.Gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault("channel_end_duration_as_%_of_use_time") : 0) / 100;
        _timed = new(skillId, weapon, monster, aim, start, use * ChargeLock, start + use, start + use, end) { Charges = true };
        if (monster is int m) Provoke(m);
        _attackFreeAt = start + use;
        _shotFired = skillId;
        return true;
    }

    private IEnumerable<byte[]> ChargeTick(TimedChannel t, double now)
    {
        bool holds = _held is { } held && AmmoOfShot(held.SkillId) == t.Skill;
        if (holds)
        {
            t.Monster = _held!.Target is uint id ? MonsterSlot(id) : null;
            if (_held.Target is null) t.Aim = _held.Aim;
        }
        else t.LetGo ??= now;
        if (t.LetGo < t.Start + t.Least)
        {
            (_timed, _attackFreeAt) = (null, now);
            return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
        }
        if (now < t.To) return [];
        if (t.Monster is int gone && _monsterLife[gone] <= 0 && (MonsterCell(gone, now), Walk.Cell(now)) is var (fell, stands)) t.Aim = (fell.X - stands.X, fell.Y - stands.Y);
        (_timed, _attackFreeAt, _timedEnd) = (null, t.To, (false, t.End, null));
        try { BeginSkillAttack(t.Skill, t.Weapon, t.Monster is int i && _monsterLife[i] > 0 ? i : null, t.Aim, t.To); }
        finally { (_timedEnd, _shotFired) = (null, 0u); }
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }

    // Explosive Shot: "The explosion will cause a secondary Fire damage explosion from each Ignited target Hit"; its set's own lines (the
    // third set, explosive_shot.csd): "Deals 50% of Ignite Magnitude as unscalable Fire damage" and "Only one secondary explosion from each
    // Projectile explosion can Hit each target". Inferred: ignited is what burns when the explosion comes, the magnitude is the ignite's damage
    // a second (the stat's name: ignite_damage_per_second), and the weapon's damage is no part of it (display_skill_deals_secondary_damage).
    private const string SecondaryShare = "explosive_shot_secondary_explosion_ignite_damage_per_second_%_as_unscaled_fire_damage";

    private List<((int X, int Y) Cell, double Magnitude)> IgnitedIn((int X, int Y) centre, double radius, double now) =>
        [.. Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && InArea(i, centre, radius, now))
            .Select(i => (MonsterCell(i, now), _spellDots.Where(d => d.Monster == i && d.Key == "ignite" && now < d.Until).Select(d => d.PerSecond).DefaultIfEmpty(0).Max()))
            .Where(t => t.Item2 > 0)];

    private IEnumerable<byte[]> SecondaryExplosions(AttackUse use, int set, List<((int X, int Y) Cell, double Magnitude)> ignited, double now)
    {
        if (ignited.Count == 0 || use.Gem.Effect.Sets is not { } sets || set >= sets.Count || use.Value(set, SecondaryShare) is not (> 0 and var share)) yield break;
        var struck = new HashSet<int>();
        // The strongest first: what several reach takes the best of them (inferred).
        foreach (var (cell, magnitude) in ignited.OrderByDescending(t => t.Magnitude))
            foreach (var msg in AttackArea(use with { UnscalableFire = magnitude * share / 100 }, set, cell, SetRadius(use, set), now, struck.Add)) yield return msg;
    }
}
