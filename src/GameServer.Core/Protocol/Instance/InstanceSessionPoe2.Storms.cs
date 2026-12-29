using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Chaining lightning and what it chains to (client build 27491293):
/// <list type="bullet">
/// <item>Lightning Arrow's beams (stat set LightningArrowArcPlayer): where the arrow strikes, the client starts
/// lightning_arrow_maximum_number_of_extra_targets beams (0x141f8c093), each to another target within the skill's own
/// active_skill_area_of_effect_radius of the impact (0x141f9b8a0), and each beam then chains number_of_chains times
/// (0x141d78c70) within that radius of the target it is at (0x141f8c5b0), each only with a free line to it (<see cref="ChainLines"/>). Both searches take the lightning objects before
/// the monsters, and all the beams of an arrow share one list of targets struck. The client draws the beams from the
/// skill's record; the server deals their damage.</item>
/// <item>Lightning Rod: its arrows stay in the ground for base_skill_effect_duration, at most
/// number_of_lightning_rods_allowed of them. A beam that reaches one makes it burst again (Lightning Arrow after
/// skill_lightning_rod_burst_delay_ms_override_on_damaging_lightning_rod), lightning_rod_number_of_chains_allowed
/// times.</item>
/// <item>Tornado Shot: a tornado where the shot lands (base_number_of_tornado_shots_allowed at a time, for the Nova set's
/// duration): physical damage over time and Hinder on the monsters in it. A player's arrow that flies into it is taken in,
/// and the tornado sends out base_number_of_projectiles copies of it all round, tornado_shot_projectile_damage_+%_final and
/// as far as tornado_shot_projectile_range; a copy is not copied again, but a Blazing Vortex's by another vortex. After tornado_shot_number_of_hits_allowed arrows it
/// is gone.</item>
/// </list>
/// Ours, not in the data: the order of the targets (the nearest first), and where the arrows after the first come down
/// (spread over the skill's secondary radius), and how often a tornado renews its effects.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ExtraBeamTargets = "lightning_arrow_maximum_number_of_extra_targets", RodChains = "lightning_rod_number_of_chains_allowed",
        RodLimit = "number_of_lightning_rods_allowed", RodBurstDelay = "skill_lightning_rod_burst_delay_ms_override_on_damaging_lightning_rod";

    // An arrow of Lightning Rod in the ground.
    internal sealed class GroundRod(AttackUse use, (int X, int Y) cell, double since, double until, int chains)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; } = cell;
        public double Since = since, Until = until;
        public int ChainsLeft = chains;
        public bool Charging;
        public uint Id;
        public byte Clone = InstanceSkillsPoe2.FirstDetachedClone;
    }

    internal readonly List<GroundRod> _rods = [];

    /// <summary>Where the arrows after a rain's first come down: its own rolls, so that the damage rolls do not move.</summary>
    public Random StormRandom { get; set; } = new(363);

    /// <summary>The Lightning Rod arrows in the ground: their cell, when they go and the chains they still take.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Until, int ChainsLeft)> LightningRods
    {
        get { lock (_lock) return [.. _rods.Select(r => (r.Cell, r.Until, r.ChainsLeft))]; }
    }

    // The k-th arrow of a rain comes down at the aim, the later ones within the secondary radius of it.
    private (int X, int Y) RainCell(AttackUse use, (int X, int Y) centre, int k)
    {
        if (k == 0) return centre;
        double radius = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        double far = radius * Math.Sqrt(StormRandom.NextDouble()), angle = 2 * Math.PI * StormRandom.NextDouble();
        (int X, int Y) cell = ((int)Math.Round(centre.X + far * Math.Cos(angle)), (int)Math.Round(centre.Y + far * Math.Sin(angle)));
        return _walkable is { } walkable && !walkable(cell.X, cell.Y) ? centre : cell;
    }

    // What an arrow from the sky leaves where it lands.
    private void RainLanded(AttackUse use, (int X, int Y) cell, double now, byte clone)
    {
        if (HitDebuffs && use.Gem.Effect.Id == ToxicGrowth) { GrowPustule(use, cell, now); return; }
        if (HitDebuffs && use.Gem.Effect.Id == VineArrow) { GrowVines(use, cell, now); return; }
        if (use.Own(0, TornadoHits) is int hits) { AddTornado(use, cell, Uses(use, hits), now); return; }
        if (use.Own(0, RodChains) is not int chains) return;
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        int limit = StandingLimit(use, use.Value(0, RodLimit));
        DropRods(_rods.Take(_rods.Count - limit + 1).ToList(), now);
        // The gem's quality: a chance to burst once more where it lands.
        if (use.Own(0, "lightning_rod_%_chance_for_additional_burst_on_landing") is int again && StormRandom.Next(100) < again)
            Schedule(now, t => [.. ShowRodBurst(use, cell, t), .. AttackArea(use, 0, cell, SetRadius(use, 0), t)]);
        _rods.Add(new(use, cell, now, now + seconds, Uses(use, chains)) { Clone = clone, Id = PlaceSkillObject(SkillObjectPoe2.LightningRod, cell, now, arrow: QuiverArrowRow()) });
    }

    // The arrow a rod is drawn as (its ProjectileOverrides row): the one of the look that the quiver shows, a unique's or a skin's own, else the
    // quiver's base type's.
    private int QuiverArrowRow() =>
        _quiverLooks.Row(WornLooks(empty: false).FirstOrDefault(v => v.Slot == (_weaponSet == 0 ? Poe2QuiverLooks.QuiverSlot : Poe2QuiverLooks.Quiver2Slot) && v.Type == Poe2QuiverLooks.QuiverType))
        ?? OffHand?.ArrowLook ?? 0;

    // The rods' and tornados' objects created and taken away since the last flush.
    private readonly List<byte[]> _stormMessages = [];

    private List<byte[]> StormMessages()
    {
        List<byte[]> sent = [.. _stormMessages, .. UsesGivenBack()];
        _stormMessages.Clear();
        return sent;
    }

    private uint PlaceSkillObject(string type, (int X, int Y) cell, double now, int? arrow = null, IReadOnlyList<(uint, int)>? stats = null,
        uint? owner = null, string? model = null, int life = 1, float rotation = 0,
        float scale = 1, (string, int)? variable = null)
    {
        if (!SkillObjectPoe2.Enabled) return 0;
        var (id, create) = SpawnObject(type, new SkillObjectPoe2(type, cell.X, cell.Y) { Arrow = arrow, ArrowName = RodStrikes && type == SkillObjectPoe2.LightningRod ? SkillObjectPoe2.RodName : SkillObjectPoe2.NoName, Stats = stats ?? [], Owner = owner, Model = model, Life = life, Rotation = rotation, Scale = scale, Variable = variable }.Blob(), now);
        _stormMessages.Add(create);
        return id;
    }

    /// <summary>A rod that is spent or over plays its death and is gone a second later (recorded on the official server, 50 rods).</summary>
    public const double RodGoneSeconds = 1.0;

    private void DropRods(IReadOnlyList<GroundRod> rods, double now)
    {
        foreach (var rod in rods)
        {
            _rods.Remove(rod);
            if (rod.Id == 0) continue;
            _stormMessages.AddRange(RodEvent(rod, [1]));     // its action is over
            _stormMessages.Add(InstanceCombatPoe2.LifeUpdate(rod.Id, 0));
            _removals.Add((now + RodGoneSeconds, rod.Id));
        }
    }

    private void DropTornados(IReadOnlyList<GroundTornado> tornados)
    {
        foreach (var t in tornados)
        {
            _tornados.Remove(t);
            if (t.Id != 0) _stormMessages.Add(RemoveWorldObject(t.Id));
        }
    }

    private IEnumerable<byte[]> StormTick(double now)
    {
        StandingTick(now);
        DropRods(_rods.Where(r => now >= r.Until || r.ChainsLeft <= 0 && !r.Charging).ToList(), now);
        DropTornados(_tornados.Where(t => now >= t.Until || t.HitsLeft <= 0).ToList());
        var sent = StormMessages();
        sent.AddRange(SpearTick(now));
        sent.AddRange(BloomTick(now));
        OvergrowTick(now);
        sent.AddRange(PustuleTick(now));
        ArrowRainTick(now);
        sent.AddRange(VineTick(now));
        sent.AddRange(TwisterTick(now));
        foreach (var t in _tornados)
        {
            if (now < t.Next) continue;
            t.Next = now + TornadoTickSeconds;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, t.Cell, t.Radius, now)) continue;
                Provoke(i);
                sent.AddRange(HinderMonster(i, t.Use.SkillId, now));
                if (t.PerSecond > 0) sent.AddRange(SpellAddDot(i, t.DotKey, t.PerSecond, now + TornadoTickSeconds * 1.5, now));
            }
        }
        return sent;
    }

    /// <summary>Hinder: 30 % slower movement for 4 seconds (the client's keyword text).</summary>
    public const int HinderPercent = 30, HinderSeconds = 4;

    private readonly Dictionary<int, double> _hinderedUntil = [];

    // Soul Extraction: 5 % less movement speed for each second in its cone, up to 30 % (blight_movement_speed_+%_final_per_sec and _cap,
    // which its debuff has as movement_speed_+%_final_from_blight), as long as its damage over time lasts. It grows steadily (ours).
    // The debuff itself (blight_degen) is not sent: its values are read by an implementation of its own in the client (BlightBuff).
    private readonly Dictionary<int, (double Since, double Until, int PerSecond, int Cap)> _blighted = [];

    private void BlightSlows(int i, SpellPayload part, double now)
    {
        if (part.Stat("blight_movement_speed_+%_final_per_sec") is not (< 0 and var each)) return;
        _blighted[i] = (_blighted.TryGetValue(i, out var had) && now < had.Until ? had.Since : now, now + 1, each, part.Stat("blight_movement_speed_+%_final_cap"));
    }

    /// <summary>The share of its walk speed Soul Extraction leaves a monster.</summary>
    public double MonsterBlighted(int i, double now) => _blighted.TryGetValue(i, out var b) && now < b.Until
        ? Math.Max(0, 1 + Math.Max(b.Cap, b.PerSecond * (now - b.Since)) * MonsterSlowShare(i) / 100.0) : 1;
    private readonly Dictionary<int, double> _hinderSlow = [];   // the slow of the monster's Hinder, percent

    // "{0}% chance to Hinder Enemies on Hit with Spells": the player's and the spell's own, one chance.
    private IEnumerable<byte[]> HinderOnSpellHit(int i, uint skillId, double now, int own) =>
        MonsterAlive(i) && DebuffRolled(own + S(PassiveStatBag(), "spells_chance_to_hinder_on_hit_%")) ? HinderMonster(i, skillId, now) : [];

    internal IEnumerable<byte[]> HinderMonster(int i, uint skillId, double now)
    {
        return HinderFor(i, HinderPercent * SlowMagnitude(GemModifiers(skillId)), HinderSeconds * Longer("hinder_duration_+%"), skillId, now);
    }

    // The stronger slow and the longer time stay.
    private IEnumerable<byte[]> HinderFor(int i, double slow, double seconds, uint skillId, double now)
    {
        _hinderSlow[i] = _hinderedUntil.GetValueOrDefault(i) > now ? Math.Max(slow, _hinderSlow.GetValueOrDefault(i)) : slow;
        _hinderedUntil[i] = Math.Max(_hinderedUntil.GetValueOrDefault(i), now + seconds);
        // "Enemies you Hinder are Dazed".
        IEnumerable<byte[]> dazed = S(PassiveStatBag(), "enemies_you_hinder_are_dazed") != 0 ? [.. DazeMonster(i, now, skillId)] : [];
        return HasBuff(MonsterId(i), "hinder", now + seconds / 2) ? dazed
            : dazed.Concat(ApplyBuff(MonsterId(i), "hinder", seconds, now, skillId, values: [-(int)Math.Round(_hinderSlow[i])]));
    }

    /// <summary>The share of its movement speed a hindered monster keeps.</summary>
    public double MonsterHindered(int i, double now)
    {
        double slow = _hinderedUntil.TryGetValue(i, out double until) && now < until ? _hinderSlow.GetValueOrDefault(i, HinderPercent) : 0;
        // A companion's Hinder is not the player's hit. It grants neither Daze nor "Hindered by you" bonuses
        // and never extends the owner's timed debuff. Only the strongest Hinder changes movement.
        if (InTamedHinder(i, now)) slow = Math.Max(slow, -Poe2MonsterModEffects.HinderMovementPercent);
        return slow > 0 ? 1 - slow / 100 * MonsterSlowShare(i) : 1;
    }

    private const string TornadoHits = "tornado_shot_number_of_hits_allowed";

    /// <summary>How often a tornado's damage over time is renewed on what stands in it (seconds, ours).</summary>
    public const double TornadoTickSeconds = 0.2;

    internal sealed class GroundTornado(AttackUse use, (int X, int Y) cell, double radius, double perSecond, double until, int hits)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; } = cell;
        public double Radius { get; } = radius;
        public double PerSecond { get; } = perSecond;
        public double Until = until, Next;
        public string DotKey = "tornado_shot";
        public int HitsLeft = hits;
        public uint Id;
        public bool Vortex => Use.Gem.Effect.Id == BlazingVortexEffect;
    }

    internal readonly List<GroundTornado> _tornados = [];

    /// <summary>The tornados: their cell, when they go and the arrows they still take in.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Until, int HitsLeft)> Tornados
    {
        get { lock (_lock) return [.. _tornados.Select(t => (t.Cell, t.Until, t.HitsLeft))]; }
    }

    private void AddTornado(AttackUse use, (int X, int Y) cell, int hits, double now)
    {
        const int Nova = 1;
        DropTornados(TornadosOver(use));
        // The damage over time a minute, with the increases to projectile damage (projectile_damage_modifiers_apply_to_skill_dot).
        var (type, perMinute) = TornadoDot(use, Nova);
        double increases = SkillDotFactor(AttackOffence(use.SkillId, now), type, spell: false, projectile: true, area: false);
        _tornados.Add(new(use, cell, SetRadius(use, 0), perMinute / 60 * increases,
            now + use.Value(Nova, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, hits)
            {
                DotKey = TornadoDotKey(type),
                Id = PlaceSkillObject(TornadoObject(use), cell, now, stats:
                [
                    (SkillObjectPoe2.TornadoCopies, use.Own(Nova, "base_number_of_projectiles") ?? 1),
                    (SkillObjectPoe2.TornadoCopyRange, use.Value(Nova, "tornado_shot_projectile_range")),
                    (SkillObjectPoe2.TornadoCopyDamage, use.Value(Nova, "tornado_shot_projectile_damage_+%_final")),
                    (SkillObjectPoe2.TornadoOwner, (int)PlayerId),
                ]),
            });
    }

    // "Copied Projectiles can be copied by other Vortices" (ActiveSkills blazing_vortex); Tornado Shot's text has no such line.
    private const string BlazingVortexEffect = "BlazingVortexPlayer";

    // The tornado an arrow of the player is in at this point of its flight, or null.
    private GroundTornado? TornadoAt(SkillProjectile p, double x, double y, double now) => p.Use is null || p.Copied && p.CopiedBy?.Vortex != true ? null
        : _tornados.FirstOrDefault(t => (!p.Copied || t.Vortex && t != p.CopiedBy) && t.HitsLeft > 0 && now < t.Until && Math.Sqrt((x - t.Cell.X) * (x - t.Cell.X) + (y - t.Cell.Y) * (y - t.Cell.Y)) <= t.Radius);

    /// <summary>How far the client turns a ring of copies: a TinyMT32 over eight words (0x141c3de50): the arrow's action
    /// sequence and clone index, the player's object id, the repeats left, a byte of the action's that starts at 0, and
    /// three zeros; one float in [0, 2π].</summary>
    public static float TornadoTurn(ushort sequence, byte clone, uint player) =>
        new Poe2TinyMt(sequence, clone, player, 0, 0, 0, 0, 0).Uniform(0f, 2 * MathF.PI);

    // The arrow is taken in: a ring of its copies comes out.
    private IEnumerable<SkillProjectile> Copies(SkillProjectile p, GroundTornado t, double now)
    {
        const int Nova = 1;
        t.HitsLeft--;
        int count = Math.Max(1, t.Use.Own(Nova, "base_number_of_projectiles") ?? 1);
        double more = Math.Max(0, 1 + t.Use.Value(Nova, "tornado_shot_projectile_damage_+%_final") / 100.0), length = AreaCells(t.Use.Value(Nova, "tornado_shot_projectile_range"));
        // The first goes where the client's does (0x141d06310): the player's facing at the release, as whole cells of the
        // copies' range, turned by an angle rolled from the arrow's action.
        double range = t.Use.Value(Nova, "tornado_shot_projectile_range");
        double facing = Math.Atan2(Math.Round(Math.Sin(p.Facing) * range), Math.Round(Math.Cos(p.Facing) * range))
            + TornadoTurn(p.Use!.Sequence, (byte)(2 + p.VolleyIndex), PlayerId);
        // The copy's hit, and the beams it sets off, deal the share.
        var use = Weaker(p.Use!, more);
        var ring = new VolleyHitsPoe2();
        for (int k = 0; k < count; k++)
        {
            double a = facing + 2 * Math.PI * k / count;
            var continuation = p.Continuation?.Child().Join(ring);
            yield return new SkillProjectile
            {
                X = t.Cell.X, Y = t.Cell.Y, Ux = Math.Cos(a), Uy = Math.Sin(a), Release = now, Length = length, Radius = p.Radius,
                Minimum = (int)Math.Round(p.Minimum * more), Maximum = (int)Math.Round(p.Maximum * more), Stun = p.Stun, FromPlayer = false, Copied = true, CopiedBy = t, FlameWalled = p.FlameWalled, Energised = p.Energised,
                CollisionRadius = p.CollisionRadius, CellsPerSecond = p.CellsPerSecond, Use = use, Set = p.Set, Follows = p.Follows,
                PierceLeft = p.PierceLeft, ChainsLeft = p.ChainsLeft, Continuation = continuation, Hits = continuation?.Hits ?? ring.For(use.Has(p.Set, VolleyHitsPoe2.ShotgunFlag)),
            };
        }
    }

    // The beams of an arrow that struck at `point` (the monster `struck`, or a wall).
    private IEnumerable<byte[]> ChainingBeams(AttackUse use, int set, (int X, int Y) point, int? struck, double now, GroundRod? struckRod = null)
    {
        var sent = new List<byte[]>();
        // Galvanic Rounds has neither a number of beams nor an area for them: one (inferred), as far as an effect chains.
        bool one = use.Value(0, ExtraBeamTargets) == 0 && use.Id(set) == "GalvanicRoundsBeamPlayer";
        double radius = one ? ProjectileContinuationPoe2.EffectChainRangeCells
            : AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) + AreaSlack;
        int count = one ? 1 : use.Value(0, ExtraBeamTargets) + use.Value(0, VoltaicBeamTargets), chains = ProjectileContinuationPoe2.BeamChains(use.Modifiers, use.Value(set, "number_of_chains"));
        var monsters = new HashSet<int>();
        if (struck is int first) monsters.Add(first);
        var rods = new HashSet<GroundRod>();
        if (struckRod is not null) rods.Add(struckRod);
        var (min, max) = use.Damage(set);

        void Mark((GroundRod? Rod, int Monster, (int X, int Y) Cell) target)
        {
            if (target.Rod is { } rod) rods.Add(rod);
            else monsters.Add(target.Monster);
        }
        // The beam reaches its target, then goes on from where that stands now.
        IEnumerable<byte[]> Arrive((GroundRod? Rod, int Monster, (int X, int Y) Cell) target, (int X, int Y) from, int left, double t)
        {
            var at = target.Cell;
            if (target.Rod is { } rod) ChargeRod(rod, use, t, "beam");
            else
            {
                at = MonsterCell(target.Monster, t);
                foreach (var m in HitMonster(target.Monster, min, max, 0, from, melee: false, t, use, set)) yield return m;
            }
            if (left <= 0 || BeamTargets(at, radius, 1, monsters, rods, t) is not [var next]) yield break;
            Mark(next);
            foreach (var m in Send(next, at, left - 1, t)) yield return m;
        }
        IEnumerable<byte[]> Send((GroundRod? Rod, int Monster, (int X, int Y) Cell) target, (int X, int Y) from, int left, double t)
        {
            if (!BeamsTakeTime) return Arrive(target, from, left, t);
            Schedule(t + BeamSeconds, then => Arrive(target, from, left, then));
            return [];
        }

        var beams = BeamTargets(point, radius, count, monsters, rods, now);
        beams.ForEach(Mark);
        foreach (var beam in beams) sent.AddRange(Send(beam, point, chains, now));
        return sent;
    }

    /// <summary>How long a beam takes to its target, near or far: the "contact" event of its clip (MiscBeams
    /// LightningArrowArcBeam, bow_lightning_arrow/arc_beam.ao "animate"). The client puts the event's own time into the
    /// beam's timer (0x141f8cfd8, +0x7c8), counts the target as struck when it runs out and only then looks for the next
    /// (0x141f8c400). Its random pace (0x141d97a10) changes the drawing only.</summary>
    public const double BeamSeconds = 0.0775;

    /// <summary>Whether the beams' damage comes when they arrive: on unless <c>Game_POE2_BEAM_TIME=0</c>. All at once with
    /// the arrow's own hit, a monster the beams killed could be dead before the client's arrow looked for targets, and
    /// the client draws no beam to a monster without life (0x141fa18a0).</summary>
    public static bool BeamsTakeTime { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BEAM_TIME") != "0";

    // What a beam at `from` reaches next: the lightning objects, then the monsters, that none of the use's beams struck.
    private List<(GroundRod? Rod, int Monster, (int X, int Y) Cell)> BeamTargets((int X, int Y) from, double radius, int take,
        HashSet<int> monsters, HashSet<GroundRod> rods, double now)
    {
        var found = _rods.Concat(_lodged).Where(r => !rods.Contains(r) && !(RodStrikes && r.Charging) && r.ChainsLeft > 0 && now < r.Until && Distance(r.Cell, from) <= radius && ChainLineClear(from, r.Cell))
            .OrderBy(r => Distance(r.Cell, from)).Take(take).Select(r => ((GroundRod?)r, -1, r.Cell)).ToList();
        found.AddRange(Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && !monsters.Contains(i))
            .Select(i => ((GroundRod?)null, i, MonsterCell(i, now))).Where(t => Distance(t.Item3, from) <= radius + MonsterBody(t.i).TargetingSize && ChainLineClear(from, t.Item3))
            .OrderBy(t => Distance(t.Item3, from)).Take(take - found.Count));
        return found;
    }

    /// <summary>Whether an arrow that is a source of chaining lightning strikes a rod in its way (LightningRod.ot
    /// projectiles_always_pierce_you_if_are_not_source_of_chaining_lightning_damage: only the others fly through): on
    /// unless <c>Game_POE2_ROD_STOPS_ARROWS=0</c>.</summary>
    public static bool RodStopsArrows { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROD_STOPS_ARROWS") != "0";

    // The rod (object_size 0) an arrow touches at this point of its flight, or null.
    private GroundRod? RodStruckBy(SkillProjectile p, int size, double x, double y, double now)
    {
        if (!RodStopsArrows || p.Use is not { } use || !Enumerable.Range(0, use.Count).Any(set => use.OwnFlag(set, LightningFlag))) return null;
        (int X, int Y) cell = ((int)Math.Round(x), (int)Math.Round(y));
        return _rods.FirstOrDefault(r => now < r.Until && r.ChainsLeft > 0 && !(RodStrikes && r.Charging) && !p.Hits.Objects.Contains(r)
            && Poe2Projectiles.Touches(cell, size, r.Cell, 0));
    }

    /// <summary>Whether a struck rod shows it and is left alone while it charges (<c>Game_POE2_ROD_STRIKES=0</c>: as before). Recorded on the
    /// official server, 28 Dec, 1.0.1 (1,218 strikes on 210 rods): in the strike's frame the hit on the rod, "charging" for its action, off the
    /// area's list and its trigger clip for 0.1 s; exactly 4 frames later the burst, back on the list, and an effect object for the burst. None of
    /// the 1,226 arrows and beams that struck a rod struck one that was charging.</summary>
    public static bool RodStrikes { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROD_STRIKES") != "0";

    /// <summary>The burst's look (MiscAnimated LightningRodRainNova; the recorded object has exactly the length of this path and a size), drawn for a
    /// radius of 20.</summary>
    public const string RodBurstModel = "Metadata/Effects/Spells/bow_lightning_rod_rain/lightning_nova.ao";
    private const double RodBurstRadius = 20, RodBurstSeconds = 1.02;

    private const ushort RodTriggerClip = 10;
    private const float RodTriggerSeconds = 0.1f;

    private static bool IsRodAction(AttackUse use) => use.Gem.Effect.Id == "LightningRodPlayer";

    // The rod's action on the client, one of the player's: 0 and whether it charges, or 1: it is over (1.0.1: 0x1417aa800).
    private IEnumerable<byte[]> RodEvent(GroundRod rod, byte[] data) => !RodStrikes || rod.Use.Actor is not null || !IsRodAction(rod.Use) ? []
        : [InstanceSkillsPoe2.DetachedActionEvent(PlayerId, (ushort)rod.Use.Gem.Effect.Action, rod.Use.SkillId, rod.Use.Sequence, rod.Clone, data)];

    private IEnumerable<byte[]> ShowRodBurst(AttackUse use, (int X, int Y) cell, double now) => !RodStrikes || !SkillObjectPoe2.Enabled || !IsRodAction(use) ? []
        : [ShowEffect(RodBurstModel, cell, now, RodBurstSeconds, (float)(use.Value(0, "active_skill_base_area_of_effect_radius") * use.Modifiers.RadiusMultiplier / RodBurstRadius))];

    // The burst comes in the first frame that is the delay after the strike's: the server works in whole frames.
    private static double RodDelay(AttackUse by)
    {
        double seconds = by.Value(0, RodBurstDelay) / 1000.0;
        return RodStrikes ? Math.Ceiling(seconds * 1000 / FrameMs - 1e-9) * FrameMs / 1000.0 : seconds;
    }

    // A beam or an arrow (cause) reached the rod: it charges up, then bursts. The lab's log names both moments, so that a burst can be held against what set it off.
    private void ChargeRod(GroundRod rod, AttackUse by, double now, string cause)
    {
        if (rod.Charging) return;
        if (_lodged.Contains(rod))
        {
            Schedule(now, t => ExplodeLodged(rod, detonator: false, t));
            return;
        }
        rod.Charging = true;
        rod.ChainsLeft--;
        MonsterTrace?.Invoke(FormattableString.Invariant(
            $"lab-rod {rod.Id} at {rod.Cell.X},{rod.Cell.Y} charged {now:0.000} bursts {now + RodDelay(by):0.000} by {cause} of {by.Gem.Effect.Id}"));
        bool shown = RodStrikes && rod.Id != 0;
        if (shown)
        {
            var from = PlayerCellAt(now);
            _stormMessages.Add(PlayerProjectileHit(by.SkillId, rod.Id, InstanceSkillsPoe2.MeleeHitFlags,
                InstanceSkillsPoe2.HitAngle(rod.Cell.X - from.X, rod.Cell.Y - from.Y), now, use: by.Sequence));
            _stormMessages.AddRange(RodEvent(rod, [0, 1]));
            _stormMessages.Add(InstanceTasksPoe2.ListRod(rod.Id, listed: false));
            _stormMessages.Add(StunPoe2.ActorAnimation(rod.Id, RodTriggerSeconds, RodTriggerClip));
        }
        Schedule(now + RodDelay(by), t =>
        {
            rod.Charging = false;
            int set = RodSet(rod.Use);
            var burst = AttackArea(rod.Use, set, rod.Cell, SetRadius(rod.Use, set), t);
            return shown ? [.. RodEvent(rod, [0, 0]), InstanceTasksPoe2.ListRod(rod.Id, listed: true), .. burst, .. ShowRodBurst(rod.Use, rod.Cell, t)] : burst;
        });
    }
}
