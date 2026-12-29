using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What a ground effect is, for tests and logs: its kind, centre, radius (cells), whose side made it, its object
/// id when one was sent, and when it ends.</summary>
public sealed record GroundEffectInfoPoe2(string Type, (double X, double Y) Centre, double RadiusCells, bool Hostile, uint? ObjectId, double Ends);

/// <summary>A ground effect to make: its kind (GroundEffectTypes Id) and art variation, where, how big (cells), how long,
/// whose side (<paramref name="Hostile"/>: a monster's, which hurts the player; else the player's, which hurts the
/// monsters), its damage over time per second (spread over the kind's damage types when <paramref name="Dot"/> is null),
/// and how many of one <paramref name="Key"/> may lie at once (the oldest goes).</summary>
public sealed record GroundSpecPoe2(string Type, int Variation, (double X, double Y) Centre, double RadiusCells, double Seconds,
    bool Hostile, double PerSecond = 0, IReadOnlyList<(Poe2DamageType Type, double PerSecond)>? Dot = null, string Key = "", int Limit = 8)
{
    /// <summary>What it does to a monster that stands in it, each tick (the player's ignited ground).</summary>
    public Func<int, double, IEnumerable<byte[]>>? Stand { get; init; }

    /// <summary>Whether the client gets an object for it; false when something else shows it.</summary>
    public bool Seen { get; init; } = true;
    /// <summary>What a monster's Consecrated Ground gives its side (life_regeneration_rate_per_minute_%).</summary>
    public int LifeRegenerationPerMinute { get; init; }
    /// <summary>The movement penalty (%) suffered by monsters while standing on a friendly tar patch.</summary>
    public int MovementPenalty { get; init; }
    /// <summary>How much its radius grows a second and at most, as shares of it (Encroaching Ground).</summary>
    public (double PerSecond, double Most) Grows { get; init; }

    /// <summary><see cref="Stand"/> chills or shocks in the place of the kind's own ailment (Creeping Chill).</summary>
    public bool OwnAilment { get; init; }

    /// <summary>What it covers when that is no circle (a flame wall's piece); its radius then only says how big it is.</summary>
    public Func<(double X, double Y), bool>? Covers { get; init; }

    /// <summary>The object whose ground it is, which its buffs on the player name; 0: not said.</summary>
    public uint Source { get; init; }

    /// <summary>A buff the player gets with the kind's own, before it.</summary>
    public string? Beside { get; init; }
}

/// <summary>
/// Ground effects (PORTING-POE2.md, wave 81): burning, chilled, shocked, caustic and the other grounds that skills and
/// bosses leave. Each is a circle the server keeps with its kind, side, damage over time and end; every
/// <see cref="GroundTickSeconds"/> while any lies, what stands in it takes its damage over time (the strongest of a kind,
/// as PoE's grounds of one kind do not stack) and its ailment: a monster's ground hurts the player (energy shield, then
/// life, the death screen) and shows the kind's buff on it (GroundEffectTypes BuffDefinition1: ignited_ground,
/// chilled_ground, caustic_cloud ...) while it stands in it; the player's ground burns, chills and shocks the monsters
/// through the spells' damage over time and ailments. With <see cref="GroundObjects"/> the ground is also created on the
/// client (<see cref="GroundEffectObjectPoe2"/>, its GroundEffects art) and removed (0x2fa) after its end and the art's
/// fade. Hooked to the spells that leave ground (<see cref="SpellGroundHooks"/>) and to the bosses' ground skills
/// (<c>monster_cast_ground_effect_location</c>, and <see cref="BossGroundCompanions"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether grounds are made at all: off by default until the client object is seen live (a ground the
    /// client cannot draw would hurt from nothing); env <c>Game_POE2_GROUND_EFFECTS=1</c> turns them on.</summary>
    public static bool GroundEffectsOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GROUND_EFFECTS") == "1";

    /// <summary>Whether the ground effect objects are sent to the client (env <c>Game_POE2_GROUND_OBJECTS=1</c>; off by
    /// default: the object's blob is decoded statically and not yet seen live).</summary>
    public static bool GroundObjectsOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GROUND_OBJECTS") == "1";

    /// <summary>This session's switches (the statics' values unless a test sets them).</summary>
    public bool GroundEffectsEnabled { get; set; } = GroundEffectsOn;
    public bool GroundObjects { get; set; } = GroundObjectsOn;

    /// <summary>The ground effect table (data/poe2/ground-effects.json): the art rows the objects name.</summary>
    public Poe2GroundEffects GroundEffectTable { get; set; } = Poe2GroundEffects.Default;

    /// <summary>How often the grounds act (seconds; ours, as the damage over time's tick).</summary>
    public const double GroundTickSeconds = DotTickSeconds;

    /// <summary>A ground's object goes with its end, as recorded, and not a second later (env <c>Game_POE2_GROUND_ENDS</c>, on unless "0").</summary>
    public static bool GroundEndsAtOnce { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GROUND_ENDS") != "0";

    /// <summary>How long after its end a ground's object is removed. Recorded on the official server (28 Dec 2026, 1.0.1): 122 grounds were there for 5.02 to 5.07 s,
    /// others for 1.08 to 1.12, 2.07 to 2.13, 4.07 to 4.10 and 5.98 to 6.05. Not explained: 16 that stood 6.42 to 6.55 s, among them an incendiary bolt's, whose data
    /// says 6; whether they were given that time or fade longer was not read.</summary>
    public static double GroundFadeSeconds => GroundEndsAtOnce ? 0.05 : 1;

    /// <summary>Chilled ground's slow and shocked ground's more damage taken (PoE2's base chill and shock; ours for the
    /// grounds, which the tables give no magnitude for), kept while in it and <see cref="GroundLingerSeconds"/> after.</summary>
    public const double GroundChillSlow = 0.3, GroundShockMore = 0.2, GroundLingerSeconds = 0.5;

    /// <summary>A boss ground's damage a second, as a share of the move's average hit (ours: the skills' per-level damage
    /// stats are not in bosses.json).</summary>
    public const double BossGroundDotOfHit = 0.25;

    /// <summary>A boss ground skill's radius and duration without its stats (ours).</summary>
    public const int BossGroundRadiusUnits = 20, BossGroundMs = 6000;

    internal sealed class Ground
    {
        public required int Serial;
        public required GroundSpecPoe2 Spec;
        public required IReadOnlyList<(Poe2DamageType Type, double PerSecond)> Dot;
        public required GroundAilment Ailment;
        public required double Ends;
        public double Longer;   // seconds added since its end was scheduled
        public bool Overgrown;
        public uint Plant;      // the skill whose plant it is
        public double Radius(double now) => Spec.RadiusCells * (1 + Math.Min(Spec.Grows.Most, Spec.Grows.PerSecond * Math.Max(0, now - (Ends - Spec.Seconds))));
        public uint? ObjectId;
    }

    internal readonly List<Ground> _grounds = [];
    private int _groundSerial;
    private bool _groundTicking;
    private double _groundLastTick, _groundPlayerDue, _groundPlayerChaosDue;
    // The buffs the grounds show on the player now (BuffDefinitions Id).
    private readonly HashSet<string> _groundPlayerBuffs = [];

    /// <summary>The grounds lying now.</summary>
    public IReadOnlyList<GroundEffectInfoPoe2> GroundEffectsNow
    {
        get
        {
            lock (_lock)
                return [.. _grounds.Select(g => new GroundEffectInfoPoe2(g.Spec.Type, g.Spec.Centre, g.Radius(observationTime), g.Spec.Hostile, g.ObjectId, g.Ends))];
        }
    }

    /// <summary>The buffs the grounds show on the player now.</summary>
    public IReadOnlyCollection<string> GroundBuffsOnPlayer { get { lock (_lock) return [.. _groundPlayerBuffs]; } }

    /// <summary>Lays a ground (tests, live experiments): its messages (the object, when sent).</summary>
    public IReadOnlyList<byte[]> LayGround(GroundSpecPoe2 spec, double now) { lock (_lock) return [.. AddGround(spec, now)]; }

    // The buff a kind shows on what stands in it, and that buff's stats (BuffDefinitions via GroundEffectTypes).
    private Poe2Buffs.Buff? GroundBuff(string type) =>
        GroundEffectTable.Type(type)?.Buff is int row ? Buffs.FindRow(row) : null;

    /// <summary>Lays a ground now: the oldest of its key goes past its limit; the object goes out when
    /// <see cref="GroundObjects"/> is on and the table has the art.</summary>
    internal IEnumerable<byte[]> AddGround(GroundSpecPoe2 spec, double now)
    {
        if (!GroundEffectsEnabled || spec.RadiusCells <= 0 || spec.Seconds <= 0) return [];
        spec = WiderGround(spec);
        var sent = new List<byte[]>();
        var same = _grounds.Where(g => g.Spec.Key == spec.Key).ToList();
        while (same.Count >= Math.Max(1, spec.Limit))
        {
            sent.AddRange(EndGround(same[0], now, fade: false));
            same.RemoveAt(0);
        }
        var buff = GroundBuff(spec.Type);
        var (types, ailment) = Poe2GroundEffects.Behaviour(spec.Type, buff?.Stats);
        IReadOnlyList<(Poe2DamageType Type, double PerSecond)> dot = spec.Dot
            ?? [.. types.Where(_ => spec.PerSecond > 0).Select(t => (t, spec.PerSecond / types.Count))];
        var g = new Ground { Serial = ++_groundSerial, Spec = spec, Dot = dot, Ailment = ailment, Ends = now + spec.Seconds };
        _grounds.Add(g);
        measure?.Emit("ground_apply", now, spec.Hostile ? null : PlayerId, null, new { g.Serial, spec.Type, spec.Key, spec.Hostile,
            spec.RadiusCells, spec.Seconds, spec.Limit, dot = dot.Select(d => new { type = d.Type.ToString(), d.PerSecond }).ToArray() });
        sent.AddRange(ShowGround(g, spec.Seconds));
        // Its end, at its own time (the scheduler's).
        ScheduleGroundEnd(g, g.Ends);
        GroundWakeTick(now);
        return sent;
    }

    private void ScheduleGroundEnd(Ground g, double at) => Schedule(at, t =>
    {
        if (!_grounds.Contains(g)) return [];
        if (g.Longer <= 0) return EndGround(g, t, fade: true);
        double longer = g.Longer;
        g.Longer = 0;
        ScheduleGroundEnd(g, t + longer);
        return [];
    });

    // A ground stays so much longer; its object is sent anew, since the client runs the time it was given.
    private IEnumerable<byte[]> LengthenGround(Ground g, double seconds, double now)
    {
        if (seconds <= 0) return [];
        g.Ends += seconds;
        g.Longer += seconds;
        if (g.ObjectId is not uint id) return [];
        g.ObjectId = null;
        return [InstanceProtocolPoe2.RemoveObject(id), .. ShowGround(g, g.Ends - now)];
    }

    private IEnumerable<byte[]> ShowGround(Ground g, double seconds)
    {
        var spec = g.Spec;
        if (GroundObjects && spec.Seen && GroundEffectTable.Art(spec.Type, spec.Variation) is { } art)
        {
            var obj = new GroundEffectObjectPoe2((int)Math.Round(spec.Centre.X), (int)Math.Round(spec.Centre.Y), (ushort)art.Row,
                spec.RadiusCells, (float)seconds, art.Ao is [var ao, ..] ? ao : null, Team: (ushort)(spec.Hostile ? 1 : 0),
                Grows: ((int)Math.Round(spec.Grows.PerSecond * 100), (int)Math.Round(spec.Grows.Most * 100)));
            g.ObjectId = NewObjectId();
            return [InstanceProtocolPoe2.CreateObject(g.ObjectId.Value, InstanceEntities.ObjectTypeHash(GroundEffectObjectPoe2.TypePath), obj.Blob())];
        }
        return [];
    }

    // A ground ends: gone from the server at once, its object removed after the fade (at once when replaced).
    private IEnumerable<byte[]> EndGround(Ground g, double now, bool fade)
    {
        _grounds.Remove(g);
        measure?.Emit("ground_end", now, null, null, new { g.Serial, reason = fade ? "expired" : "replaced" });
        if (g.ObjectId is not uint id) return [];
        if (!fade) return [InstanceProtocolPoe2.RemoveObject(id)];
        Schedule(now + GroundFadeSeconds, _ => [InstanceProtocolPoe2.RemoveObject(id)]);
        return [];
    }

    /// <summary>Ends the grounds of a key before their time.</summary>
    internal IEnumerable<byte[]> EndGrounds(string key, double now) =>
        _grounds.Where(g => g.Spec.Key == key).ToList().SelectMany(g => EndGround(g, now, fade: false)).ToList();

    private void GroundWakeTick(double now)
    {
        if (_groundTicking) return;
        _groundTicking = true;
        _groundLastTick = now;
        Schedule(now + GroundTickSeconds, GroundTick);
    }

    // The player stands on ground of this kind.
    private bool StandsOn(string type, double now) => Walk.Look(now) is var at && _grounds.Any(g => g.Spec.Type == type && now < g.Ends && Covers(g, (at.X, at.Y), now));

    private static bool Covers(Ground g, (double X, double Y) p, double now) => g.Spec.Covers is { } shape ? shape(p) :
        (p.X - g.Spec.Centre.X) * (p.X - g.Spec.Centre.X) + (p.Y - g.Spec.Centre.Y) * (p.Y - g.Spec.Centre.Y) <= g.Radius(now) * g.Radius(now);

    private IEnumerable<byte[]> GroundTick(double now)
    {
        var sent = new List<byte[]>();
        using var globalTick = measure?.Enter(null);
        double dt = Math.Clamp(now - _groundLastTick, 0, 1);
        _groundLastTick = now;
        sent.AddRange(GroundOnPlayer(dt, now));
        sent.AddRange(GroundOnMonsters(now));
        _groundTicking = false;
        if (_grounds.Count > 0 || _groundPlayerBuffs.Count > 0) GroundWakeTick(now);
        return sent;
    }

    // The monsters' grounds on the player: the buffs of the kinds it stands in (added on entering, removed on leaving),
    // and their damage over time, the strongest of each kind and damage type.
    private IEnumerable<byte[]> GroundOnPlayer(double dt, double now)
    {
        var sent = new List<byte[]>();
        var cell = Walk.Cell(now);
        (double X, double Y) p = (cell.X, cell.Y);
        var inside = _playerLife > 0 ? _grounds.Where(g => g.Spec.Hostile && Covers(g, p, now)).ToList() : [];
        var buffs = inside.Select(g => (g.Spec.Type == "Consecration" && GroundEffectTable.Type(g.Spec.Type)?.Buff2 is int enemys ? Buffs.FindRow(enemys) : GroundBuff(g.Spec.Type))?.Id ?? $"ground:{g.Spec.Type}").ToHashSet();
        var beside = inside.Where(g => g.Spec.Beside is not null).Select(g => g.Spec.Beside!).Distinct().ToList();
        buffs.UnionWith(beside);
        foreach (var gone in _groundPlayerBuffs.Where(b => !buffs.Contains(b)).ToList())
        {
            _groundPlayerBuffs.Remove(gone);
            sent.AddRange(RemoveBuff(PlayerId, gone));
        }
        foreach (var added in beside.Concat(buffs.Except(beside)).Where(b => !_groundPlayerBuffs.Contains(b)).ToList())
        {
            _groundPlayerBuffs.Add(added);
            uint source = inside.LastOrDefault(g => g.Spec.Beside == added || GroundBuff(g.Spec.Type)?.Id == added)?.Spec.Source ?? 0;
            sent.AddRange(ApplyBuff(PlayerId, added, double.PositiveInfinity, now, sourceId: source));
        }
        var strongest = inside.SelectMany(g => g.Dot.Select(d => (Key: (g.Spec.Type, d.Type), d.PerSecond)))
            .GroupBy(x => x.Key).Select(k => (Type: k.Key.Item2, PerSecond: k.Max(x => x.PerSecond))).ToList();
        double perSecond = strongest.Sum(d => d.PerSecond), chaosPerSecond = strongest.Where(d => d.Type == Poe2DamageType.Chaos).Sum(d => d.PerSecond);
        double influx = TakenOverTime(now) * OverTimeTaken(now);   // Keeper of the Arc, Pragmatism; a shock and Withered
        (perSecond, chaosPerSecond) = (perSecond * influx, chaosPerSecond * influx);
        if (perSecond <= 0) { _groundPlayerDue = _groundPlayerChaosDue = 0; return sent; }
        NoteDotOnPlayer(now);
        _groundPlayerDue += (perSecond - chaosPerSecond) * dt;
        _groundPlayerChaosDue += chaosPerSecond * dt;
        int chaos = (int)_groundPlayerChaosDue, whole = (int)_groundPlayerDue + chaos;
        _groundPlayerDue -= whole - chaos;
        _groundPlayerChaosDue -= chaos;
        if (whole > 0)
        {
            using var shared = measure?.Enter(measure.Emit("ground_tick", now, null, PlayerId, new { candidates = inside.Select(g => g.Serial).ToArray(),
                perSecond, whole, dt, remainder = _groundPlayerDue + _groundPlayerChaosDue }));
            sent.AddRange(GroundDamagePlayer(whole, now, chaos: chaos,
                elemental: strongest.Where(d => d.Type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning).Sum(d => d.PerSecond) * influx / perSecond));
        }
        return sent;
    }

    // Damage over time on the player: the energy shield first (unless it passes it by), then life (0x1cf), the death screen
    // at 0; no hit. `chaos`: how much of it is chaos damage; `elemental`: the share of it that is elemental.
    internal IEnumerable<byte[]> GroundDamagePlayer(int damage, double now, bool pastShield = false, int chaos = 0, double elemental = 0, [System.Runtime.CompilerServices.CallerMemberName] string cause = "")
    {
        if (_playerLife <= 0 || damage <= 0 || InScene(now) || CannotBeDamaged) yield break;   // a Divine Shrine and a scene: no damage over time
        if (TrialRoutesOn && TrialChallengesOn && (SekhemasChoosing || SekhemasImmune(now))) yield break;
        (damage, chaos) = HeartstopperTakes(damage, chaos, now);
        if (damage <= 0) yield break;
        using var dot = measure?.Enter(measure.Emit("player_dot", now, null, PlayerId, new { cause, damage }));
        // The Black Doubt, "Damage over Time bypasses your Energy Shield".
        var (shield, toLife) = (pastShield || DotPassesShield) && !WornFlag("unique_body_armour_unfaltering_faith_damage_over_time_does_not_bypass_energy_shield") ? (0, damage) : ShieldTakes(damage, chaos);
        shield -= ReserveNightguard(shield, now);   // Embrace the Night, as DamagePlayer
        foreach (var m in TakeFromManaFirst(ref toLife, now, elemental)) yield return m;   // "Damage is taken from Mana before Life", over time too
        toLife -= ReserveNightguard(toLife, now);
        PutOffRecharge(shield, toLife, now);
        HoldRage(now);
        if (shield > 0)
        {
            _playerEnergyShield -= shield;
            measure?.Emit("pool", now, null, PlayerId, new { pool = "es", cause = "damage", before = _playerEnergyShield + shield, after = _playerEnergyShield, maximum = _maximumEnergyShield });
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            foreach (var m in ShieldDepleted(now)) yield return m;
        }
        bool reachedLife = toLife != 0 && !LifeHeld;
        if (reachedLife)
        {
            foreach (var m in WardTakes(ref toLife, now)) yield return m;
            toLife = Undying(toLife + PlayerBloodLoss(toLife), now);
        }
        if (TrialRoutesOn && TrialChallengesOn)
        {
            if (_chaosRun is not null && reachedLife && toLife >= _playerLife)
                foreach (var m in FailChaosTrial()) yield return m;
            foreach (var m in ResolveSekhemasDamage(damage, reachedLife ? toLife : 0, now, overTime: true)) yield return m;
        }
        if (!reachedLife) yield break;
        int before = _playerLife;
        _playerLife = Math.Max(0, _playerLife - toLife);
        LostLife(before - _playerLife);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "life", cause = "damage", before, after = _playerLife, maximum = _maximumLife });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (_playerLife > 0) yield break;
        _attack = null;
        yield return InstanceCombatPoe2.DeathScreen();
    }

    // The player's grounds on the monsters: their damage over time through the spells' (one per kind and damage type,
    // the strongest kept), chill and shock through the spells' ailments (the buff sent when it starts).
    private IEnumerable<byte[]> GroundOnMonsters(double now)
    {
        var sent = new List<byte[]>();
        foreach (var g in _grounds.Where(g => !g.Spec.Hostile).ToList())
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterTargetable(i, now) || !Covers(g, MonsterPosition(i, now), now)) continue;
                sent.AddRange(GroundTouches(g, i, now));
            }
        return sent;
    }

    // What a ground does to a monster that stands in it, or in the tornado that absorbed it.
    private List<byte[]> GroundTouches(Ground g, int i, double now)
    {
        var sent = new List<byte[]>();
        if (g.Spec.Stand is { } stand) sent.AddRange(stand(i, now));
        if (g.Spec.Type == "IgnitedGround") sent.AddRange(LightOiled(i, now));
        foreach (var (type, perSecond) in g.Dot)
            sent.AddRange(SpellAddDot(i, $"ground:{g.Spec.Type}:{type}", perSecond, now + GroundTickSeconds, now));
        if (!g.Spec.OwnAilment) sent.AddRange(GroundAilmentOn(i, g.Ailment, GroundTickSeconds + GroundLingerSeconds, now));
        return sent;
    }

    // The chill or shock of a ground for so long, the longer of it and what is there.
    private List<byte[]> GroundAilmentOn(int i, GroundAilment ailment, double seconds, double now)
    {
        var sent = new List<byte[]>();
        var a = SpellAilmentOf(i);
        uint id = MonsterId(i);
        switch (ailment)
        {
            case GroundAilment.Chill:
                bool chilled = now < a.ChillUntil;
                if (!chilled || GroundChillSlow > a.Slow) a.Slow = Math.Max(chilled ? a.Slow : 0, GroundChillSlow);
                a.ChillUntil = Math.Max(a.ChillUntil, now + seconds);
                if (!chilled || seconds > 1 && !HasBuff(id, "chilled", now + seconds - 1)) sent.AddRange(ApplyBuff(id, "chilled", a.ChillUntil - now, now, values: [-(int)Math.Round(a.Slow * 100)]));
                break;
            case GroundAilment.Shock:
                double had = ShockOf(a, now);
                LayShock(i, GroundShockMore, seconds, now);
                if (ShockOf(a, now) > had || seconds > 1 && !HasBuff(id, "shocked", now + seconds - 1)) sent.AddRange(ShowShock(i, now));
                break;
        }
        return sent;
    }

    // ---- The player's spells that leave ground ------------------------------------------------------------------------

    /// <summary>Where a spell's ground lies: round the player, at the aimed cell, or at the aim within the spell's reach.</summary>
    public enum SpellGroundAt { Player, Aim, ConeEnd }

    /// <summary>A spell that leaves ground: the kind, where, the part whose stats give its radius and duration (else the
    /// spell's first), the stats, whether it deals the spell's damage over time (false: the spell engine already burns
    /// with it, or it only chills or shocks), how many may lie at once.</summary>
    public sealed record SpellGroundHook(string Type, SpellGroundAt At, string? Part = null,
        string RadiusStat = "active_skill_base_area_of_effect_radius", string DurationStat = "base_skill_effect_duration",
        bool Damages = true, int Limit = 3, InfusionPoe2? Needs = null);

    /// <summary>
    /// The player's spells the server plays that leave ground (gems.json ActiveSkillTypes <c>CreatesGroundEffect</c>):
    /// Incinerate's IncinerateGroundPlayer part (8 s, its secondary radius 14) lies where the flames reach and ignites by
    /// that part's own fire damage (<see cref="IgnitedGroundOf"/>); Ice Nova leaves chilled ground round the player for its 8 s; Lightning Warp
    /// shocked ground where it lands for its base_secondary_skill_effect_duration (8 s); Corpse Cloud's caustic cloud
    /// (its burn is the spell engine's damage-only area) is drawn. None of Ice Nova's stats limits its grounds: each nova that
    /// consumes a Cold Infusion, a copy's too, leaves one (as many as there are infusions). Which kind each leaves is ours, from the skills'
    /// descriptions; no art variation stat names it (variation 0).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, SpellGroundHook> SpellGroundHooks = new Dictionary<string, SpellGroundHook>(StringComparer.Ordinal)
    {
        ["IncineratePlayer"] = new("IgnitedGround", SpellGroundAt.ConeEnd, Part: "IncinerateGroundPlayer",
            RadiusStat: "active_skill_base_secondary_area_of_effect_radius", Damages: false, Limit: 4, Needs: InfusionPoe2.Fire),
        ["IceNovaPlayer"] = new("ChilledGround", SpellGroundAt.Player, Part: "IceNovaColdInfusedPlayer", Damages: false, Limit: int.MaxValue, Needs: InfusionPoe2.Cold),
        ["LightningWarpPlayer"] = new("ShockedGround", SpellGroundAt.Aim, DurationStat: "base_secondary_skill_effect_duration", Damages: false, Limit: 1),
        ["CorpseCloudPlayer"] = new("CausticCloud", SpellGroundAt.Aim, Damages: false, Limit: 3),
    };

    // A spell's release: the ground it leaves, laid now (its messages go out with this tick).
    private void SpellLeavesGround(SpellCast c, (int X, int Y) from, (int X, int Y) at, double now, bool landed = false)
    {
        if (c.Def.Kind == SpellKind.Travel && !landed) return;   // where it lands, not where it was aimed (Warp)
        if (!GroundEffectsEnabled || !SpellGroundHooks.TryGetValue(c.Def.EffectId, out var hook)) return;
        if (hook.Needs is { } needs && !c.With(needs)) return;   // "Consumes ... if possible to leave"
        // A channel let go before its release does nothing (SpellReleaseAt).
        if (IsChannel(c.Def) && _spellChannel?.SkillId != c.SkillId) return;
        var part = hook.Part is { } id ? c.Def.Parts.FirstOrDefault(p => p.Id == id) ?? c.Def.First : c.Def.First;
        int units = part.Stat(hook.RadiusStat) is int r and > 0 ? r : c.Def.First.Stat(hook.RadiusStat, c.Def.First.Radius);
        int ms = part.Stat(hook.DurationStat) is int d and > 0 ? d : c.Def.First.Stat(hook.DurationStat);
        if (units <= 0 || ms <= 0) return;
        double radius = SpellRadius(units, c);
        var supports = ModifiersOf(c.Cast);
        (double X, double Y) centre = hook.At switch
        {
            SpellGroundAt.Player => (from.X, from.Y),
            SpellGroundAt.ConeEnd => SpellClamp(from, c.Aim, SpellRadius(c.Def.Main?.Radius is int m and > 0 ? m : c.Def.First.Radius, c)),
            _ => (at.X, at.Y),
        };
        if (hook.At == SpellGroundAt.ConeEnd && centre == (from.X, from.Y)) return;
        var dot = hook.Damages ? (c.Def.DotPart ?? c.Def.Main)?.Dot.Select(x => (x.Type, x.PerSecond * SpellDotMore(c, x.Type))).ToList() : [];
        // A held channel (Incinerate) releases every cast: a new ground only where none of its own lies yet. Any other cast leaves its own.
        string key = $"spell:{c.SkillId}";
        if (IsChannel(c.Def) && _grounds.Any(g => g.Spec.Key == key && Dist(g.Spec.Centre, centre) < g.Spec.RadiusCells / 2)) return;
        var spec = new GroundSpecPoe2(hook.Type, 0, centre, radius, ms / 1000.0 * GroundLonger(supports), Hostile: false, Dot: dot ?? [], Key: key, Limit: hook.Limit)
            { Grows = GroundGrowth(supports, 0, 0), Stand = hook.Type == "IgnitedGround" ? IgnitedGroundOf(c, part) : null };
        Schedule(now, t => AddGround(spec, t));
    }

    // ---- The bosses' ground skills ------------------------------------------------------------------------------------

    /// <summary>
    /// Boss moves whose ground part the scripts leave out: the move named first is followed, at its hit, by the boss's
    /// ground skill named second (its stats give the kind, art, radius and duration) at the move's aim. Ours: the
    /// pairings follow the skills' names and the guides (the Devourer's goop spray leaves its acidic vomit, Asinia's
    /// delayed ghostflame blasts leave burning ground); the server .ais that trigger them are not in the bundles.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BossGroundCompanions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["MudBurrowerGoopGT"] = "CGEMudBurrowerVomit",
        ["GATwilightOrderTenderizerGroundSlam"] = "CGETwilightOrderTenderizerGroundSlam",   // Magnus: Consecrated Ground
        ["EASWifeMonsterDelayedBlast"] = "CGEWifeGhostflameBurning",
    };

    /// <summary>The ActiveSkills kind of a boss skill that leaves ground at a location.</summary>
    public const string GroundEffectSkillKind = "monster_cast_ground_effect_location";

    // A boss move's start: a ground skill (or a move with a ground companion) lays its ground at its aim at the hit.
    private void BossMoveLeavesGround(int i, BossState b, BossMoveCastPoe2 cast)
    {
        if (!GroundEffectsEnabled || b.Data is not { } data || cast.Move.Effect is not { } effect) return;
        var skill = data.Skills.FirstOrDefault(s => s.Id == effect);
        if (skill?.Active != GroundEffectSkillKind)
            skill = BossGroundCompanions.TryGetValue(effect, out var companion) ? data.Skills.FirstOrDefault(s => s.Id == companion) : null;
        if (skill is null || BossGroundSpec(skill, cast.At, cast.Damage, $"boss:{i}:{skill.Id}") is not { } spec) return;
        Schedule(cast.HitAt, t => MonsterAlive(i) ? AddGround(spec with { Centre = cast.AimNow }, t) : []);
    }

    /// <summary>The ground a boss ground skill lays at <paramref name="at"/>: its kind and art from its
    /// <c>ground_*_art_variation</c> stat, its radius active_skill_base_area_of_effect_radius (else
    /// <see cref="BossGroundRadiusUnits"/>) Ã— (1 + active_skill_area_of_effect_radius_+%_final), its duration
    /// base_skill_effect_duration (else <see cref="BossGroundMs"/>), its damage a second <see cref="BossGroundDotOfHit"/>
    /// of the hit's average. Null without an art stat.</summary>
    public static GroundSpecPoe2? BossGroundSpec(Poe2Bosses.Skill skill, (int X, int Y) at, (int Min, int Max) hit, string key)
    {
        if (Poe2GroundEffects.FromStats(skill.Stats) is not { } art) return null;
        int units = skill.Stat("active_skill_base_area_of_effect_radius", BossGroundRadiusUnits);
        double radius = AreaCells(units) * Math.Max(0.1, 1 + skill.Stat("active_skill_area_of_effect_radius_+%_final") / 100.0);
        int ms = skill.Stat("base_skill_effect_duration") is int d and > 0 ? d : BossGroundMs;
        return new GroundSpecPoe2(art.Type, art.Variation, (at.X, at.Y), radius, ms / 1000.0, Hostile: true,
            PerSecond: (hit.Min + hit.Max) / 2.0 * BossGroundDotOfHit, Key: key, Limit: 6)
            { LifeRegenerationPerMinute = skill.Stat("life_regeneration_rate_per_minute_%") };
    }

}

/// <summary>Boss scripts' access to the grounds (<see cref="InstanceSessionPoe2.AddGround"/>).</summary>
public static class BossGroundPoe2
{
    /// <summary>At <paramref name="at"/> (seconds), the boss's ground skill <paramref name="effect"/> (one of its
    /// GrantedEffects with a <c>ground_*_art_variation</c> stat) lays its ground at <paramref name="centre"/>, its damage
    /// a share of <paramref name="hit"/> (the boss's plain hit without).</summary>
    public static void LeaveGround(this BossContextPoe2 b, string effect, (int X, int Y) centre, double at, (int Min, int Max)? hit = null)
    {
        var session = b.Session;
        if (session.BossTable.Find(b.Monster.VarietyId)?.Skills.FirstOrDefault(s => s.Id == effect) is not { } skill
            || InstanceSessionPoe2.BossGroundSpec(skill, centre, hit ?? b.Hit, $"boss:{b.Index}:{effect}") is not { } spec) return;
        b.Schedule(at, t => b.Life > 0 ? session.AddGround(spec, t) : []);
    }

    /// <summary>A ground of a kind the script gives (when the boss's data has no such skill): <paramref name="type"/> a
    /// GroundEffectTypes Id, radius in cells, its damage a second.</summary>
    public static void LeaveGround(this BossContextPoe2 b, string type, int variation, (int X, int Y) centre, double radiusCells,
        double seconds, double perSecond, double at)
    {
        var session = b.Session;
        var spec = new GroundSpecPoe2(type, variation, (centre.X, centre.Y), radiusCells, seconds, Hostile: true, PerSecond: perSecond,
            Key: $"boss:{b.Index}:{type}", Limit: 6);
        b.Schedule(at, t => b.Life > 0 ? session.AddGround(spec, t) : []);
    }
}
