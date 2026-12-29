using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Spirit Walker's stags and owl feathers (build 27491293).
/// <para><b>Vivid Stampede</b> (41401): a Vivid Wisp for every <c>vivid_stag_metres_travled_per_wisp_gain</c> metres moved, up to
/// <c>vivid_stag_maximum_stag_wisps_allowed</c>; an attack consumes them all, a stag for each. The client (0x141fe53c0) starts them side by
/// side, vivid_stag_spacing apart, each 0.2 s later for every place it is from the middle one. A stag moves at 60 a second (0x141fe627a) and
/// lands on its clip's contacts (VividStag.ao bound_01: 0.592 and 1.133 s of 1.167), vivid_stag_cascade_number_of_damaging_areas times.
/// With ascendancy_vivid_stag_home_in_on_enemies_within_X_angle_in_front it turns to an enemy in that angle at its start and at each
/// landing (0x141fe5df0).</para>
/// <para><b>Primal Bounty</b> (46070): a feather every 4 seconds, up to 3 (the text's); a Dodge Roll expends up to
/// owl_feather_max_bonus_to_stack of them and empowers the next projectile skill: 2 more projectiles (the stat's own text), its projectile
/// speed and the damage gained as cold, "100% more effect" for each further feather.</para>
/// <para><b>Soaring Ground</b> (keyword SoaringGround): 30 % evasion, 40 % damage on full life and Onslaught, for a second after it is left. The
/// client lays it along the central projectile's whole way, from each frame's place to the next (0x141cfc18a).</para>
/// Inferred: the clip goes on from its start after its second landing; the shocked ground has the shockwave's area and lies at the last
/// landing; a stag looks for enemies as far as its way still goes; the empowerment lasts owl_feather_buff_timer_ms, which is the time of the
/// skill's action; the trail is a metre to each side (no stat names its width). Open: the stags' object on the client (lab).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VividStampedeEffect = "VividStampedePlayer", BountyEffect = "PrimalBountyPlayer", WispBuff = "vivid_wisp_buff",
        FeatherBuff = "owl_feather", BountyBuff = "primal_bounty_buff", SoaringType = "FeatheredGround", SoaringBuff = "feathered_ground";
    internal const double StagSpeed = 60, StagClipSeconds = 1.166, StagDelay = 0.2, FeatherSeconds = 4, SoaringLingers = 1, SoaringTrailUnits = 10;
    internal const int FeathersMost = 3, BountyProjectileCount = 2;
    private static readonly double[] StagContacts = [0.5917362570762634, 1.1333805322647095];

    private int _vividWisps, _feathers;
    private double _wispsFrom = double.NaN, _featherAt = double.NaN;

    /// <summary>The Vivid Wisps and the Primal Owl Feathers the player holds.</summary>
    public int VividWisps { get { lock (_lock) return _vividWisps; } }
    public int OwlFeathers { get { lock (_lock) return _feathers; } }

    /// <summary>Where the stags landed last, in order.</summary>
    internal List<(double At, (int X, int Y) Cell)> StagLandings { get; } = [];

    private IEnumerable<byte[]> WildspeakerTick(double now)
    {
        var bag = PassiveStatBag();
        return [.. WispTick(bag, now), .. FeatherTick(bag, now), .. SoaringTick(now)];
    }

    // ---- Vivid Stampede ----

    private IEnumerable<byte[]> WispTick(Dictionary<string, int> bag, double now)
    {
        int metres = bag.GetValueOrDefault("vivid_stag_metres_travled_per_wisp_gain"), most = bag.GetValueOrDefault("vivid_stag_maximum_stag_wisps_allowed");
        if (metres <= 0 || most <= 0 || _playerLife <= 0)
        {
            _wispsFrom = double.NaN;
            return _vividWisps == 0 ? [] : SetWisps(0, now);
        }
        double moved = MovedBy(now), each = AreaCells(10 * metres);
        if (double.IsNaN(_wispsFrom)) _wispsFrom = moved;
        int gained = (int)((moved - _wispsFrom) / each + 1e-9);
        if (gained <= 0) return [];
        _wispsFrom += gained * each;
        return SetWisps(Math.Min(most, _vividWisps + gained), now);
    }

    private IEnumerable<byte[]> SetWisps(int count, double now)
    {
        if (count == _vividWisps) return [];
        _vividWisps = count;
        return count == 0 ? RemoveBuff(PlayerId, WispBuff)
            : ApplyBuff(PlayerId, WispBuff, double.PositiveInfinity, now, SocketedSkill(VividStampedeEffect) ?? 0, stacks: count);
    }

    // The player attacks: "Expend all Vivid Wisps to trigger Vivid Stampede when you Attack".
    private void SendStags((int X, int Y) aim, double now)
    {
        if (_vividWisps == 0 || SocketedSkill(VividStampedeEffect) is not uint skill || GemOf(skill) is not { } g) return;
        if (AttackCast(skill, now) is not { } cast || !CooldownReady(cast, now) || TriggeredUse(skill, g.Gem, now) is not { } use) return;
        StartCooldown(cast with { Start = now, Triggered = true });
        int stags = _vividWisps;
        _stormMessages.AddRange(SetWisps(0, now));
        var from = Walk.Cell(now);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        (double X, double Y) way = length > 0 ? (aim.X / length, aim.Y / length) : (1, 0);
        _stormMessages.AddRange(ShowTriggered(skill, g.Gem, (from.X + aim.X, from.Y + aim.Y)));
        double apart = AreaCells(use.Value(0, "vivid_stag_spacing")), middle = (stags - 1) * 0.5, last = 0;
        for (int k = 0; k < stags; k++)
        {
            (double X, double Y) start = (from.X - way.Y * (k - middle) * apart, from.Y + way.X * (k - middle) * apart);
            double later = Math.Truncate(Math.Abs(k - Math.Floor(middle))) * StagDelay;
            last = Math.Max(last, later + LandsAt(StagLeaps(use) - 1));
            ScheduleAction(now + later, t => StagLeapsOn(use, start, way, 0, t, t));
        }
        int back = PassiveStatBag().GetValueOrDefault("ascendancy_vivid_stag_gain_wisps_on_end");
        if (back > 0) Schedule(now + last, t => _playerLife <= 0 ? []
            : SetWisps(Math.Min(PassiveStatBag().GetValueOrDefault("vivid_stag_maximum_stag_wisps_allowed"), _vividWisps + back), t));
    }

    private static int StagLeaps(AttackUse use) => Math.Max(1, use.Value(0, "vivid_stag_cascade_number_of_damaging_areas"));

    // The seconds from a stag's start to its landing `k`.
    internal static double LandsAt(int k) => k / StagContacts.Length * StagClipSeconds + StagContacts[k % StagContacts.Length];

    // A stag at `at` sets off on its leap `k`; a wall ends its way.
    private void StagLeapsOn(AttackUse use, (double X, double Y) at, (double X, double Y) way, int k, double start, double now)
    {
        int leaps = StagLeaps(use);
        if (k >= leaps || _playerLife <= 0) return;
        double seconds = LandsAt(k) - (k == 0 ? 0 : LandsAt(k - 1)), reach = StagSpeed * (LandsAt(leaps - 1) - (k == 0 ? 0 : LandsAt(k - 1)));
        way = StagTurns(at, way, reach, now);
        var next = at;
        bool blocked = false;
        for (double gone = 0; gone < StagSpeed * seconds && !blocked;)
        {
            double step = Math.Min(1, StagSpeed * seconds - gone);
            (double X, double Y) to = (next.X + way.X * step, next.Y + way.Y * step);
            if (_walkable?.Invoke((int)Math.Round(to.X), (int)Math.Round(to.Y)) == false) blocked = true;
            else (next, gone) = (to, gone + step);
        }
        Schedule(start + LandsAt(k), t =>
        {
            var cell = ((int)Math.Round(next.X), (int)Math.Round(next.Y));
            StagLandings.Add((t, cell));
            var bag = PassiveStatBag();
            double more = 1 + k * bag.GetValueOrDefault("vivid_stag_damage_%_final_per_cascade") / 100.0;
            var blow = (more == 1 ? use : Weaker(use, more) with { More = use.More * more })
                with { ShockMore = 1 + k * bag.GetValueOrDefault("vivid_stag_shock_effect_%_final_per_cascade") / 100.0 };
            double radius = SetRadius(use, 0);
            var sent = AttackArea(blow, 0, cell, radius, t).ToList();
            if (blocked) return sent;
            if (k + 1 < leaps) StagLeapsOn(use, next, way, k + 1, start, t);
            else sent.AddRange(AddGround(new("ShockedGround", 0, (cell.Item1, cell.Item2), radius, use.Value(0, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers),
                Hostile: false, Dot: [], Key: $"stag:{use.SkillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0) }, t));
            return sent;
        });
    }

    // "Vivid Stags leap towards enemies": the nearest in the angle in front of it.
    private (double X, double Y) StagTurns((double X, double Y) at, (double X, double Y) way, double reach, double now)
    {
        int angle = PassiveStatBag().GetValueOrDefault("ascendancy_vivid_stag_home_in_on_enemies_within_X_angle_in_front");
        if (angle <= 0) return way;
        double least = Math.Cos(Math.Min(360, angle) / 2.0 * Math.PI / 180), nearest = reach;
        var turned = way;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var m = MonsterPosition(i, now);
            double dx = m.X - at.X, dy = m.Y - at.Y, far = Math.Sqrt(dx * dx + dy * dy);
            if (far < 1 || far > nearest || (dx * way.X + dy * way.Y) / far < least - 1e-9) continue;
            (nearest, turned) = (far, (dx / far, dy / far));
        }
        return turned;
    }

    // ---- Primal Bounty ----

    private IEnumerable<byte[]> FeatherTick(Dictionary<string, int> bag, double now)
    {
        if (_bounty is { } held && now >= held.Until) { _bounty = null; _stormMessages.AddRange(RemoveBuff(PlayerId, BountyBuff)); }
        if (bag.GetValueOrDefault("owl_feather_max_bonus_to_stack") <= 0 || _playerLife <= 0)
        {
            _featherAt = double.NaN;
            return _feathers == 0 ? [] : SetFeathers(0, now);
        }
        double every = FeatherSeconds / Math.Max(0.01, 1 + bag.GetValueOrDefault("owl_feather_gain_frequency_+%") / 100.0);
        if (double.IsNaN(_featherAt) || _feathers >= FeathersMost) { _featherAt = now; return []; }
        int gained = (int)((now - _featherAt) / every + 1e-9);
        if (gained <= 0) return [];
        _featherAt += gained * every;
        return SetFeathers(Math.Min(FeathersMost, _feathers + gained), now);
    }

    private IEnumerable<byte[]> SetFeathers(int count, double now)
    {
        if (count == _feathers) return [];
        _feathers = count;
        return count == 0 ? RemoveBuff(PlayerId, FeatherBuff)
            : ApplyBuff(PlayerId, FeatherBuff, double.PositiveInfinity, now, SocketedSkill(BountyEffect) ?? 0, stacks: count);
    }

    // What the next projectile skill has, and the skill that has it now: its last use took it.
    private sealed record PrimalBounty(uint Granted, double Effect, double Until, int Uses = 1);
    private PrimalBounty? _bounty;
    private readonly Dictionary<uint, PrimalBounty> _bountied = [];

    // A Dodge Roll expends feathers.
    private void RollSpendsFeathers(double now)
    {
        int most = PassiveStatBag().GetValueOrDefault("owl_feather_max_bonus_to_stack"), spent = Math.Min(_feathers, most);
        if (spent <= 0 || SocketedSkill(BountyEffect) is not uint skill || GemOf(skill) is not { } g) return;
        double seconds = SkillStatBag(skill).GetValueOrDefault("owl_feather_buff_timer_ms") / 1000.0;
        _stormMessages.AddRange(SetFeathers(_feathers - spent, now));
        _bounty = new(skill, spent, now + seconds, 1 + GemModifiers(skill).Stat(EmpowersMore));
        var at = Walk.Cell(now);
        _stormMessages.AddRange(ShowTriggered(skill, g.Gem, at));
        _stormMessages.AddRange(ApplyBuff(PlayerId, BountyBuff, seconds, now, skill));
    }

    // A use of a skill: a projectile one takes the empowerment that is up.
    private void NoteBountyUse(uint skillId, double now)
    {
        _bountied.Remove(skillId);
        if (_bounty is not { } held || now >= held.Until || HittingGem(skillId) is not { } gem || !gem.Effect.Is("Projectile")
            || IsAmmunition(skillId) && Loads(skillId) || AttackCoolsDown(skillId, now)) return;
        (_bounty, _bountied[skillId]) = (held.Uses > 1 ? held with { Uses = held.Uses - 1 } : null, held);
        if (_bounty is null) _stormMessages.AddRange(RemoveBuff(PlayerId, BountyBuff));
    }

    private int BountyProjectiles(uint skillId) => _bountied.TryGetValue(skillId, out var b) ? (int)Math.Round(BountyProjectileCount * b.Effect) : 0;

    // The empowered use's speed and gained cold, as a support would give them.
    private SkillModifiers WithBounty(SkillModifiers m, uint skillId)
    {
        if (!_bountied.TryGetValue(skillId, out var b)) return m;
        var stats = SkillStatBag(b.Granted);
        m = m.Copy();
        m.ProjectileSpeedIncrease += (int)Math.Round(stats.GetValueOrDefault("multishot_empowered_projectile_speed_+%") * b.Effect);
        var key = ((DamageType?)null, DamageType.Cold);
        m.AdditionalProjectiles += BountyProjectiles(skillId);
        m.Applied.Add(0);   // it is no longer without modifiers (IsEmpty)
        m.Gain[key] = m.Gain.GetValueOrDefault(key) + (int)Math.Round(stats.GetValueOrDefault("multishot_empowered_damage_%_to_gain_as_cold") * b.Effect);
        return m;
    }

    // ---- Soaring Ground ----

    private double _soaringUntil = double.NegativeInfinity;
    private bool _onSoaring;

    /// <summary>Whether the player has the effects of Soaring Ground, Onslaught among them.</summary>
    public bool OnSoaringGround { get { lock (_lock) return _onSoaring; } }

    // The central projectile of an empowered skill went from one cell to the other: ground for each metre of it.
    private IEnumerable<byte[]> SoaringTrail(uint skillId, (double X, double Y) from, (double X, double Y) to, double now)
    {
        if (!_bountied.TryGetValue(skillId, out _)) return [];
        double seconds = PassiveStatBag().GetValueOrDefault("multishot_empowered_central_projectile_drops_feathered_ground_for_duration_ms") / 1000.0;
        if (seconds <= 0) return [];
        double radius = AreaCells(SoaringTrailUnits), far = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
        var sent = new List<byte[]>();
        int steps = (int)Math.Ceiling(far / radius);
        for (int k = 0; k <= steps; k++)
        {
            double share = steps == 0 ? 0 : (double)k / steps;
            (double X, double Y) at = (from.X + (to.X - from.X) * share, from.Y + (to.Y - from.Y) * share);
            if (_grounds.Any(g => g.Spec.Type == SoaringType && g.Ends > now + seconds - 0.5 && (g.Spec.Centre.X - at.X) * (g.Spec.Centre.X - at.X)
                + (g.Spec.Centre.Y - at.Y) * (g.Spec.Centre.Y - at.Y) < radius * radius * 0.98)) continue;
            sent.AddRange(AddGround(new(SoaringType, 0, at, radius, seconds, Hostile: false, Dot: [], Key: "soaring", Limit: 200), now));
        }
        return sent;
    }

    private IEnumerable<byte[]> SoaringTick(double now)
    {
        if (!_onSoaring && !_grounds.Exists(g => g.Spec.Type == SoaringType)) return [];
        var cell = Walk.Cell(now);
        if (_playerLife > 0 && _grounds.Exists(g => g.Spec.Type == SoaringType && Covers(g, (cell.X, cell.Y), now))) _soaringUntil = now + SoaringLingers;
        bool on = _playerLife > 0 && now < _soaringUntil;
        if (on == _onSoaring) return [];
        _onSoaring = on;
        ForgetCombatStats();
        if (!on) return [.. RemoveBuff(PlayerId, SoaringBuff), .. GiveSpiritStats(SoaringBuff, now)];
        var stats = SocketedSkill(BountyEffect) is uint skill ? SkillStatBag(skill) : [];
        int evasion = stats.GetValueOrDefault("feathered_ground_evasion_rating_+%"), damage = stats.GetValueOrDefault("feathered_ground_damage_on_full_life_+%");
        return [.. ApplyBuff(PlayerId, SoaringBuff, double.PositiveInfinity, now, values: [evasion, damage]),
            .. GiveSpiritStats(SoaringBuff, now, ("evasion_rating_+%", 0x73, evasion), ("damage_+%_when_on_full_life", 0x23e, damage),
                ("attack_speed_+%", 0x47, OnslaughtSkillSpeed), ("base_cast_speed_+%", 0xd7, OnslaughtSkillSpeed), ("base_movement_velocity_+%", 0xad, OnslaughtMovement))];
    }
}
