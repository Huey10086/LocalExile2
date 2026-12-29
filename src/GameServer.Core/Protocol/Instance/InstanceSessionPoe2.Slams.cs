using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Attacks at the ground (PORTING-POE2.md, wave 30 follow-up): a skill used without a target object (C→S 0x1a5 with
/// a cell relative to the player) hits every monster in its area. A gem's skill takes its level's
/// <see cref="Poe2Gems.Combat"/> values: Rolling Slam adds 1000 ms to the attack, slams once at 75 % of the damage in
/// front of the player, rolls and slams again at 150 % further on. The client plays the action from the 0x1c8 echo and
/// only the server's 0x1cf hits count; without them the slam was animated but harmless (live 2026-11-05).
/// A weapon's basic attack strikes what its swing covers (<see cref="Poe2PlayerSwing"/>), at its clip's contact. For the
/// rest, and where the data has no pattern, the geometry and timing are ours: hit k of n lands at (k + 1) / (n + 1) of the attack time; the first hit's centre
/// is the weapon's reach towards the aim, the later ones' the reach plus the skill's added action distance plus
/// <see cref="RollCells"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>PoE's world units per grid cell (a tile is 23 cells and 250 units).</summary>
    public const double UnitsPerCell = 250.0 / 23;

    /// <summary>Whether areas reach further than the client's do, for the error of the walk and monster estimates: off unless
    /// <c>Game_POE2_AREA_SLACK=1</c>. The client adds nothing: dx² + dy² ≤ (radius + the target's targeting size)² on whole cells
    /// (<see cref="InArea"/>). The reach is ours, not the client's; the switch is there to compare the two in the real game.</summary>
    public static bool AreaSlackOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AREA_SLACK") == "1";

    /// <summary>Cells added to an area's radius (<see cref="AreaSlackOn"/>): none.</summary>
    public static double AreaSlack => AreaSlackOn ? ReachSlack : 0;

    // The same for a spear in the ground that a Detonator's area sets off (its object has no size: ground_spear.ot, object_size 0).
    private static double ObjectSlack => AreaSlackOn ? 1 : 0;

    /// <summary>Cells an area's radius reaches further to the player: her targeting size (<see cref="Poe2ClientReach.Player"/>), as with
    /// any target. The slack stood for it before.</summary>
    public static double AreaToPlayer => AreaSlackOn ? ReachSlack : Poe2ClientReach.Player.TargetingSize;

    /// <summary>Cells added to the reach of a strike, or to <see cref="StrikeRadius"/>, where the data has no swing or area for it (ours).</summary>
    public const double StrikeSlack = ReachSlack;

    // The radius of a hit: its area's, or a strike's where it has none.
    private static double HitRadius(double units) => units > 0 ? Math.Max(StrikeRadius, AreaCells(units)) + AreaSlack : StrikeRadius + StrikeSlack;

    /// <summary>How far a skill with several hits carries the player before its last one (Rolling Slam's roll), in
    /// cells: our guess, for a player without the clips' data (InstanceSessionPoe2.MoveEnds.cs, RollsByClip).</summary>
    public const double RollCells = 3;

    // A hit of an attack at the ground: it lands at At on the monsters within Radius cells of Centre, rolling damage
    // in [Minimum, Maximum].
    private sealed record PendingAreaHit(double At, (int X, int Y) Centre, double Radius, int Minimum, int Maximum, uint SkillId = 0,
        PlayerSwing? Swing = null, int Increase = 0);

    private readonly List<PendingAreaHit> _areaHits = [];

    // A slam moves on its last contact. Wait for recovery before sending the stationary
    // direction so the client can finish the animation. New input owns movement from then on.
    private sealed record SlamTravel((int X, int Y) From, (int X, int Y) To, double Contact, double End, bool Landed = false,
        SlamMotion? Motion = null);

    // The slam's way as its clip carries the player: Cells(t) along Aim from the start, at most Limit (a monster in the way).
    private sealed record SlamMotion((int X, int Y) Aim, double Start, double End, Func<double, double> Cells, double Limit,
        AttackUse Use, double ContactReach, double Consumed = 0)
    {
        public double ClipDistance(double now) => Cells((now - Start) / (End - Start));
    }

    private (int X, int Y) SlamCell(SlamTravel travel, SlamMotion motion, double now) => AttacksPoe2.MoveEnd(travel.From, FarOf(motion.Aim),
        Math.Min(motion.Limit, motion.ClipDistance(now) - motion.Consumed), _playerWalkable);

    private (int X, int Y) SlamCentre(SlamTravel travel, SlamMotion motion, double at)
    {
        var direction = FarOf(motion.Aim);
        return Toward(SlamCell(travel, motion, at), ((int)Math.Round(direction.X), (int)Math.Round(direction.Y)), motion.ContactReach);
    }

    // A direction long enough for MoveEnd, which takes its length as the wanted distance.
    private static (double X, double Y) FarOf((int X, int Y) aim)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y) / 1000;
        return (aim.X / length, aim.Y / length);
    }

    // How far the player gets along aim before touching a live monster (the client's body test, whole cells).
    private double FreeWay((int X, int Y) from, (int X, int Y) aim, double now)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), free = double.PositiveInfinity;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0) continue;
            var (x, y) = MonsterCell(i, now);
            double along = ((x - from.X) * aim.X + (y - from.Y) * aim.Y) / length, side = ((x - from.X) * aim.Y - (y - from.Y) * aim.X) / length;
            double touch = MonsterBody(i).Size + Poe2ClientReach.Player.Size + 1;
            if (along > 0 && Math.Abs(side) < touch) free = Math.Min(free, Math.Max(0, along - Math.Sqrt(touch * touch - side * side)));
        }
        return free;
    }

    // The client says where it is during a slam it keeps playing: the rest of its way, and the hits to come, start there.
    private void AnchorSlam((int X, int Y) cell, double now)
    {
        if (_slamTravel is not { Motion: { } motion } travel) return;
        if (cell == SlamCell(travel, motion, now)) return;
        // Keep the original clock, but only apply the part of the clip after this correction.
        motion = motion with { Consumed = motion.ClipDistance(now), Limit = FreeWay(cell, motion.Aim, now) };
        _slamTravel = travel with { From = cell, Motion = motion };
        for (int i = 0; i < _skillHits.Count; i++)
            if (_skillHits[i] is var hit && hit.At > now && ReferenceEquals(hit.Use, motion.Use))
                _skillHits[i] = hit with { Centre = SlamCentre(_slamTravel, motion, hit.At) };
    }
    private SlamTravel? _slamTravel;

    private byte[]? SlamTravelTick(double now)
    {
        if (_slamTravel is not { } travel) return null;
        if (travel.Motion is { } motion && now >= motion.Start && _playerLife > 0 && _clickPath is null)
        {
            var on = SlamCell(travel, motion, now);
            Walk.SetCell(on.X, on.Y, now);
        }
        if (now < travel.Contact) return null;
        if (_playerLife <= 0 || _clickPath is not null) { _slamTravel = null; return null; }
        if (travel.Motion is not null) _slamTravel = travel with { Landed = true };
        else if (!travel.Landed)
        {
            var delta = (travel.To.X - travel.From.X, travel.To.Y - travel.From.Y);
            var cell = AttacksPoe2.MoveEnd(travel.From, delta, Distance(travel.From, travel.To), _playerWalkable);
            SetDown(cell, now);
            _slamTravel = travel with { Landed = true };
        }
        if (now < travel.End) return null;
        _slamTravel = null;
        if ((travel.Motion is not null || HeldWalkGoesOn) && Walk.Walking) return null;   // the client walks on in the direction it keeps
        var at = Walk.Cell(now);
        return InstanceMovementPoe2.DirectionMoveEcho(PlayerId, 0, 0, at.X, at.Y);
    }

    // The level's combat values of the gem behind a skill id (InstanceGemsPoe2.GemSkillId(slot)), with its supports' cost, damage
    // and area (InstanceGemsPoe2.Supported, wave 46); null for the other skills.
    internal Poe2Gems.Combat? GemCombat(uint skillId) => AtActionSpeed(GemCombatOf(skillId));

    private Poe2Gems.Combat? GemCombatOf(uint skillId) => MakeGemCombatOf(skillId);

    private Poe2Gems.Combat? MakeGemCombatOf(uint skillId)
    {
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId && ThrowGem is { } thrown)
            return KeptCombat(skillId, thrown, ThrowLevel, SupportsOf(byte.MaxValue - 3), SkillPlayerStats());
        if (DefaultStrike(skillId) is { } strike) return KeptCombat(skillId, strike, Poe2StartingSkills.PlainLevel(strike, _level).GemLevel, [], SkillPlayerStats());
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId)      // Reflection's cost is its own (InstanceSessionPoe2.Reflection.cs)
            return ReflectionGem is null && GemOf(skillId) is { } based ? KeptCombat(skillId, based.Gem, based.Level, SupportsOf(based.Slot), SkillPlayerStats()) : null;
        if (HandSkillOf(skillId) is { } hand) return KeptCombat(skillId, hand.Effect, hand.Level, SupportsOf(hand.Slot), SkillPlayerStats());
        if (SocketedGemOf(skillId) is { } inner) return KeptCombat(skillId, inner.Gem, inner.Level, SupportsOf(inner.Slot), SkillPlayerStats());
        if (ModSkillGem(skillId) is { } granted) return KeptCombat(skillId, granted.Gem, granted.Level, SupportsOf(granted.Slot), SkillPlayerStats());
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        return slot < InstanceGemsPoe2.GemSlotCount && _gems.TryGetValue((byte)slot, out var g)
            ? KeptCombat(skillId, WithSupportQuality(g.Gem.Effect.Id == TrapsPoe2.Weaver ? WithSocketedCost(g.Gem, EquippedLevel(g.Gem, g.Level, (byte)slot), skillId) : g.Gem, (byte)slot), EquippedLevel(g.Gem, g.Level, (byte)slot), SupportsOf((byte)slot), CostStatsOf((byte)slot))
            : null;
    }

    // Made again when the gem, its level, one of its supports or the player's stats are others: each of these is a new object after a change.
    private Poe2Gems.Combat? KeptCombat(uint skillId, Poe2Gems.Gem gem, int level, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports, IReadOnlyDictionary<string, int>? player)
    {
        var fit = SupportsPoe2.FitOf(gem, supports);
        if (_combatsKept.TryGetValue(skillId, out var kept) && ReferenceEquals(kept.Gem, gem) && kept.Level == level && ReferenceEquals(kept.Fit, fit)
            && ReferenceEquals(kept.Player, player))
        {
            if (KeptCheck.Now) KeptCheck.Same("combat", kept.Made, InstanceGemsPoe2.SupportedCombat(gem, level, supports, player));
            return kept.Made;
        }
        CombatsMade++;
        var made = InstanceGemsPoe2.SupportedCombat(gem, level, supports, player);
        _combatsKept[skillId] = (gem, level, fit, player, made);
        return made;
    }

    private readonly Dictionary<uint, (Poe2Gems.Gem Gem, int Level, SupportsPoe2.Fit Fit, IReadOnlyDictionary<string, int>? Player, Poe2Gems.Combat? Made)> _combatsKept = [];
    /// <summary>How often a skill's combat values were made anew (tests).</summary>
    internal int CombatsMade { get; private set; }

    // Queues the hits of an attack used at the ground from the player's cell towards aim (relative to it), swinging
    // from `now` (the arrival of the walk into reach). The action starts once the previous one has ended. Later re-aims
    // (C→S 0x1a8) move the approach but not the hits already queued. swept: a swing in place strikes the whole way from the
    // player to that distance (cells, the client's unit for it).
    private void BeginAreaAttack(uint skillId, AttackPoe2 attack, (int X, int Y) from, (int X, int Y) aim, double now, double? swept = null)
    {
        var combat = GemCombat(skillId);
        IReadOnlyList<Poe2Gems.Hit> hits = combat?.Hits is { Count: > 0 } h ? h : [new Poe2Gems.Hit(0, 0)];
        // The time the client asks the swing's animation for (InstanceSessionPoe2.PlayerAttackTime.cs).
        var clock = PlayerAttackClock(skillId, attack, combat);
        double seconds = clock.Seconds;
        string? effectId = PlayerEffectId(skillId);
        double start = Math.Max(now, _attackFreeAt);
        int? part = ClipPart(effectId, start, now);
        PlaysClipPart(effectId, part, start, seconds, now);
        var contacts = PlayerContacts(effectId, skillId, seconds, clock.ByHand, part, start);
        double weapon = attack.Range / UnitsPerCell;
        double far = (attack.Range + (combat?.AddedReach ?? 0)) / UnitsPerCell + (hits.Count > 1 ? RollCells : 0);
        if (combat is null) BeginUse(now);   // a gem's attack has begun already
        for (int k = 0; k < hits.Count; k++)
        {
            double scale = (10_000 + hits[k].Multiplier) / 10_000.0, reach = k == 0 ? weapon : far;
            bool last = k == hits.Count - 1 && hits.Count > 1;
            double at = HitTime(contacts, k, hits.Count, start, seconds, effectId);
            if (last) _slamTravel = new(from, Toward(from, aim, Math.Max(0, far - weapon)), at, start + seconds);
            _areaHits.Add(new(at, Toward(from, aim, swept / 2 ?? reach),
                swept / 2 + AreaSlack ?? (hits[k].Radius > 0 ? AreaCells(hits[k].Radius) + AreaSlack : StrikeSlack),
                (int)Math.Round(attack.MinimumDamage * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(attack.MaximumDamage * scale, MidpointRounding.AwayFromZero),
                skillId, hits[k].Radius == 0 ? SwingOf(effectId, seconds, aim, attack.Range, k, hits.Count) : null,
                AttackPassiveIncrease(skillId, attack)));
        }
        _attackFreeAt = start + seconds;
        NoteActionTiming(skillId, start, seconds);
    }

    // The cell at most `reach` cells from `from` towards `aim` (relative), `from` itself without an aim.
    private static (int X, int Y) Toward((int X, int Y) from, (int X, int Y) aim, double reach)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (length == 0) return from;
        double t = Math.Min(length, reach) / length;
        return ((int)Math.Round(from.X + aim.X * t), (int)Math.Round(from.Y + aim.Y * t));
    }

    // The area hits that have landed by now: each monster alive within the radius takes a damage roll (0x1cf, and at
    // 0 its death, experience and drop) and turns on the player.
    private IEnumerable<byte[]> AreaHitTick(double now)
    {
        var landed = _areaHits.Where(a => a.At <= now).ToList();
        if (landed.Count == 0) yield break;
        _areaHits.RemoveAll(a => a.At <= now);
        foreach (var hit in landed)
        {
            foreach (var m in BreakChestsIn(hit.Centre, hit.Radius)) yield return m;
            var player = Walk.Cell(now);
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0) continue;
                // A melee swing strikes what its damage pattern covers; without one, the area at the weapon's reach.
                if (hit.Swing is { } swing ? !Swings(swing, player, i, now) : !InArea(i, hit.Centre, hit.Radius, now)) continue;
                Provoke(i);
                int damage = Increased(_random.Next(hit.Minimum, Math.Max(hit.Minimum, hit.Maximum) + 1), hit.Increase);
                var gained = EmpoweredGain(hit.SkillId, damage);
                int before = _monsterLife[i];
                foreach (var m in WithChaosShare(gained.Chaos, damage + gained.Total, () => DamageMonsterWith(hit.SkillId, i, damage + (int)Math.Round(gained.Total), now), cold: gained.Cold)) yield return m;
                NoteHitKind(true, false, DealtTo(i, before), now);
            }
        }
    }
}
