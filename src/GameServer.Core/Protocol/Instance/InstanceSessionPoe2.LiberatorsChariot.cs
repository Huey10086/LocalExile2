using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Liberator's Chariot (the Knight's Glorious Entrance; build 27643583, ActionTypes MountedCharge, vtable 0x143a12db0): "Channel to ride into battle,
/// causing significant Stun buildup and exploding when crashing into obstacles. Provides a Banner Aura while Channelling which is placed when the
/// charge ends."
/// <list type="bullet">
/// <item>After channel_skill_start_animation_duration_override_ms (500) he rides (0x141ef7380), at his movement speed with
/// mounted_charge_movement_speed_+% as one more increase, for as long as the key is held and mana is left. shield_charge_extra_distance is kept
/// by the action but nothing of it reads that again: the ride has no longest way.</item>
/// <item>He turns towards the cell aimed at by mounted_charge_turn_rate (90 degrees a second, mounted_charge.geal; 0x14220c352) and not at all within
/// 0.99 of it, as a sprint; within 100 units of that cell he keeps the way he faces (0x141ef6adc).</item>
/// <item>An enemy that comes within the area's radius of him is hit, each once in a ride (0x141ef7a50).</item>
/// <item>The line of 275 units ahead of him is looked along for a cell of a walk value below 2 (0x141ef6c34, 0x141ef6d5d): there he crashes. The chariot
/// explodes at the end of that line (0x141ef77a0) in the area of its second stat set. Let go it explodes too if an enemy is within
/// explode_if_enemies_near_chariot_radius (20 cells) of that place (0x141ef55d0).</item>
/// </list>
/// The server says when it crashes: 0x30e for the action itself with the byte 1 (0x141ef7560); the client looks for enemies by itself when it is let go.
/// Inferred: the server's answer to a found wall is the crash (the client's code for it is left out); the banner stands where the rider is when the charge
/// ends, also when a stun ends it. Ours: a banner that stood goes when the ride begins, and its standard is not drawn (no message for it is known).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string ChariotEffect = "MountedChargePlayer";
    private const string ChariotBuff = "mounted_charge";

    private const double ChariotAhead = 275 / UnitsPerCell, ChariotStraightOn = 100 / UnitsPerCell, ChariotNear = 20, ChariotBeat = 0.05;
    private const int ChariotTurnRate = 90, ChariotGround = 2;

    // Its Banner Aura: the buff "Liberator's Banner" with the stats of the third set.
    private static readonly HandRule ChariotBanner = new(ChariotEffect, ChariotEffect, new("kansei_drift_banner",
        [("stun_threshold_+%", 0xceeu, "mounted_charge_banner_stun_threshold_+%"),
            ("base_movement_velocity_+%", 173, "mounted_charge_banner_base_movement_velocity_+%"),
            ("hit_damage_stun_multiplier_+%", Poe2SkillStatKeys.ByName["hit_damage_stun_multiplier_+%"], "mounted_charge_banner_hit_damage_stun_multiplier_+%")]));

    private sealed class Chariot(SkillCastPoe2 cast, double rides)
    {
        public SkillCastPoe2 Cast => cast;
        public double Rides => rides;               // when the start is over; it may not end before
        public bool Riding, LetGo;
        public double Due;
        public (double X, double Y) At, Way;        // where he is, where he faces
        public (int X, int Y) Place = cast.AimCell; // the cell aimed at
        public (double X, double Y)? Kept;          // the way kept near that cell
        public readonly HashSet<int> Hit = [];
        public PlacedBanner? Banner;
    }

    private Chariot? _chariot;

    /// <summary>Whether the player rides the Liberator's Chariot.</summary>
    public bool RidesChariot { get { lock (_lock) return _chariot is { Riding: true }; } }

    private bool ChariotGoesOn(uint skillId, double now) => !_chariotCut && _chariot is { } c && c.Cast.SkillId == skillId && now < c.Due + ChariotBeat;

    static void RegisterChariot(SkillRegistryPoe2 registry) =>
        registry.Add(ChariotEffect, new SkillBehaviourPoe2((s, cast) => s.BeginChariot(cast))
        {
            Echo = false,
            ReAim = (s, cast) => s.SteerChariot(cast.SkillId, cast.AimCell, cast.Now) ?? [],
            Release = (s, cast) => s.LetChariotGo(cast.SkillId, cast.Now),
        });

    private IEnumerable<byte[]> BeginChariot(SkillCastPoe2 cast)
    {
        double start = (cast.Gem?.Effect.Sets?[0].Stats.GetValueOrDefault("channel_skill_start_animation_duration_override_ms") ?? 0) / 1000.0;
        var c = new Chariot(cast, cast.Start + start) { Way = cast.Aim == (0, 0) ? UnitOf(_actionFacing) : UnitOf(cast.Aim) };
        var sent = LeaveChariot(cast.Start);
        _chariot = c;
        HoldChariot(c, c.Rides);
        Schedule(c.Rides, t => Ride(c, t), cancellable: true);
        sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target));
        return sent;
    }

    // The action goes on until its next beat; the held key's own repeat waits behind it.
    private void HoldChariot(Chariot c, double due)
    {
        c.Due = due;
        _attackFreeAt = due + ChariotBeat;
        if (_playerAction is { } action && action.SkillId == c.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
    }

    private AttackUse? ChariotUse(Chariot c, double now) => c.Cast.Gem is { } gem && TriggeredUse(c.Cast.SkillId, gem, now) is { } use
        ? use with { Aim = ((int)Math.Round(c.Way.X * 100), (int)Math.Round(c.Way.Y * 100)), Seconds = c.Cast.Seconds, Sequence = _clientSequence, Way = WayOf(c.Cast.SkillId) } : null;

    private List<byte[]> Ride(Chariot c, double now)
    {
        if (_chariot != c || _playerLife <= 0 || ChariotUse(c, now) is not { } use) return [];
        c.Riding = true;
        c.At = Centre(Walk.Cell(now));
        int faster = use.Value(0, "mounted_charge_movement_speed_+%");
        List<byte[]> sent = [.. ShowBuff(PlayerId, ChariotBuff, double.PositiveInfinity, now, c.Cast.SkillId, (ushort)(c.Cast.Effect?.Action ?? 0),
            values: [faster, ChariotTurnRate, use.Value(0, "mounted_charge_buff_cultural_banner_cooldown_speed_+%")])];
        if (_banner is { } old) sent.AddRange(TakeBannerDown(old));
        _banner = c.Banner = BannerAt(ChariotBanner, use.Value(2, "active_skill_base_area_of_effect_radius") is var radius ? AreaCells(SkillModifiers.Radius(radius, use.Modifiers.RadiusMultiplier)) : 0,
            double.PositiveInfinity, c.Cast.SkillId, stat => use.Value(2, stat), Walk.Cell(now));
        sent.AddRange(GiveSpiritStats(ChariotEffect, now, ("base_movement_velocity_+%", 173, faster), ("is_in_mounted_charge", 0x719au, 1),
            ("mounted_charge_turn_rate", 0x719eu, ChariotTurnRate)));
        sent.AddRange(BuiltUpTick(now));
        sent.AddRange(ChariotOn(c, now));
        return sent;
    }

    // Each beat: whom he has come to, whether a wall is ahead, and on along his way.
    private List<byte[]> ChariotOn(Chariot c, double now)
    {
        if (_chariot != c || _playerLife <= 0) return [];
        var sent = new List<byte[]>();
        var stands = Walk.Cell(now);
        if (Distance(stands, CellOf(c.At)) > 3) c.At = Centre(stands);      // moved by something else
        if (c.Banner is { } banner) banner.Cell = stands;
        if (ChariotUse(c, now) is not { } use) return EndChariot(c, now);
        double radius = SetRadius(use, 0);
        var (low, high) = use.Damage(0);
        for (int i = 0; i < _monsters.Count && _playerLife > 0; i++)
            if (MonsterTargetable(i, now) && InArea(i, stands, radius, now) && c.Hit.Add(i)) sent.AddRange(HitMonster(i, low, high, ChariotStun(use, 0), stands, melee: true, now, use, 0));
        if (_chariot != c || _playerLife <= 0) return sent;
        if (c.LetGo) { sent.AddRange(EndChariot(c, now)); return sent; }
        if (ChariotMeetsWall(c))
        {
            sent.Add(InstanceSkillsPoe2.DetachedActionEvent(PlayerId, (ushort)(c.Cast.Effect?.Action ?? 0), c.Cast.SkillId, _clientSequence, 0, [1]));
            sent.AddRange(EndChariot(c, now, crashed: true));
            return sent;
        }
        TurnChariot(c, ChariotBeat);
        double cells = _walkSpeed * ChariotBeat;
        var from = CellOf(c.At);
        (double X, double Y) next = (c.At.X + c.Way.X * cells, c.At.Y + c.Way.Y * cells);
        var to = CellOf(next);
        if (to != from && PlayerMoveEnd(from, (to.X - from.X, to.Y - from.Y), double.PositiveInfinity) is var open && open != to) (to, next) = (open, Centre(open));
        _backflip = from == to ? null : new(from, to, now, now + ChariotBeat, OfClip: true, Track: [c.At, next]);
        c.At = next;
        HoldChariot(c, now + ChariotBeat);
        Schedule(c.Due, t => ChariotOn(c, t), cancellable: true);
        return sent;
    }

    private static int ChariotStun(AttackUse use, int set) => use.Value(set, "active_skill_hit_damage_stun_multiplier_+%_final");

    private void TurnChariot(Chariot c, double seconds)
    {
        double dx = c.Place.X - CellOf(c.At).X, dy = c.Place.Y - CellOf(c.At).Y;
        if (dx * dx + dy * dy > ChariotStraightOn * ChariotStraightOn) c.Kept = null;
        else c.Kept ??= c.Way;
        var goal = c.Kept ?? UnitOf((dx, dy));
        double dot = Math.Clamp(c.Way.X * goal.X + c.Way.Y * goal.Y, -1, 1);
        if (dot >= ChargeStraight) { c.Way = goal; return; }
        double turn = Math.Min(Math.Acos(dot), ChariotTurnRate * Math.PI / 180 * seconds) * (c.Way.X * goal.Y - c.Way.Y * goal.X < 0 ? -1 : 1);
        c.Way = (c.Way.X * Math.Cos(turn) - c.Way.Y * Math.Sin(turn), c.Way.X * Math.Sin(turn) + c.Way.Y * Math.Cos(turn));
    }

    private static (int X, int Y) ChariotFront(Chariot c) => CellOf((c.At.X + c.Way.X * ChariotAhead, c.At.Y + c.Way.Y * ChariotAhead));

    private bool ChariotMeetsWall(Chariot c)
    {
        if (PlayerGround is not { } ground) return false;
        var (from, to) = (CellOf(c.At), ChariotFront(c));
        int steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        for (int k = 0; k <= steps; k++)
            if (ground.Walk(from.X + (int)Math.Round((double)(to.X - from.X) * k / Math.Max(1, steps)), from.Y + (int)Math.Round((double)(to.Y - from.Y) * k / Math.Max(1, steps))) < ChariotGround) return true;
        return false;
    }

    // It is over: crashed, let go or out of mana.
    private List<byte[]> EndChariot(Chariot c, double now, bool crashed = false)
    {
        if (_chariot != c) return [];
        var (front, sent) = (ChariotFront(c), new List<byte[]> { InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence) });
        EndUseWay(c.Cast.SkillId, now);
        _attackFreeAt = now;
        if (_playerAction is { } action && action.SkillId == c.Cast.SkillId) _playerAction = action with { End = now };
        if (_held?.SkillId == c.Cast.SkillId) _held = null;
        var use = ChariotUse(c, now);
        sent.AddRange(LeaveChariot(now));
        if (use is null || !crashed && !Enumerable.Range(0, _monsters.Count).Any(i => MonsterTargetable(i, now) && InArea(i, front, ChariotNear, now))) return sent;
        double radius = SetRadius(use, 1);
        var (low, high) = use.Damage(1);
        for (int i = 0; i < _monsters.Count && _playerLife > 0; i++)
            if (MonsterTargetable(i, now) && InArea(i, front, radius, now)) sent.AddRange(HitMonster(i, low, high, ChariotStun(use, 1), front, melee: true, now, use, 1));
        return sent;
    }

    // He is off it, in whatever way: its buff goes, its banner stays where he is.
    private List<byte[]> LeaveChariot(double now)
    {
        if (_chariot is not { } c) return [];
        (_chariot, _chariotCut) = (null, false);
        if (!c.Riding) return [];
        List<byte[]> sent = [.. HideBuff(PlayerId, ChariotBuff, now), .. GiveSpiritStats(ChariotEffect, now)];
        if (_banner != c.Banner || c.Banner is not { } banner || _playerLife <= 0) return sent;
        double seconds = SkillStatBag(c.Cast.SkillId).GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(c.Cast.SkillId).DurationMultiplier;
        (banner.Cell, banner.Until) = (Walk.Cell(now), now + seconds);
        sent.AddRange(BannerPlaced(now));
        if (_bannerInside == banner) sent.AddRange(ApplyBuff(PlayerId, banner.Rule.Banner!.Buff, seconds, now, c.Cast.SkillId, values: BannerBuffValues(banner)));
        return sent;
    }

    // A stun, another skill or death cut the action: CancelScheduled has dropped its next beat.
    private IEnumerable<byte[]> ChariotTick(double now) => _chariot is not null && (_playerLife <= 0 || _chariotCut) ? LeaveChariot(now) : [];

    private bool _chariotCut;

    // In the order of the buff's stats.
    private static int[]? BannerBuffValues(PlacedBanner banner) => banner.Rule != ChariotBanner ? null
        : [.. new[] { "stun_threshold_+%", "base_movement_velocity_+%", "hit_damage_stun_multiplier_+%", "base_resist_all_elements_%", BannerRegeneration,
            "base_deflection_rating_%_of_evasion_rating", "armour_%_applies_to_fire_cold_lightning_damage" }.Select(id => banner.Stats.Where(s => s.Id == id).Sum(s => s.Value))];

    // How much faster the Standards work while he rides, in percent.
    private int ChariotStandards => _chariot is { Riding: true } c ? SkillStatBag(c.Cast.SkillId).GetValueOrDefault("mounted_charge_buff_cultural_banner_cooldown_speed_+%") : 0;

    private IReadOnlyList<byte[]>? SteerChariot(uint skillId, (int X, int Y) place, double now)
    {
        if (!ChariotGoesOn(skillId, now) || _chariot is not { } c) return null;
        if (!ActionSteer || place == c.Place || now < c.Cast.Start) return [];
        c.Place = place;
        return [InstanceHeldPoe2.ActionTarget(PlayerId, place.X, place.Y, _clientSequence)];
    }

    private IEnumerable<byte[]> LetChariotGo(uint skillId, double now)
    {
        if (ChariotGoesOn(skillId, now)) _chariot!.LetGo = true;
        return [];
    }
}
