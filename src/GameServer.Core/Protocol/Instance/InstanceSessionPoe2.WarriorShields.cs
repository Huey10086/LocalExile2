using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Warrior's shield held up (Agents/docs/poe2-gem-mechanics.md, "A raised shield"): Raise Shield, Resonating Shield and Shield
/// Charge block every hit that can be blocked while their action lasts (ActiveSkillTypes ActiveBlock); Raise Shield let go within
/// raise_shield_base_retaliation_duration_ms of a block strikes back with a bash, and Shield Charge runs until it meets an enemy.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RaiseShieldEffect = "ShieldBlockPlayer", ShieldChargeEffect = "ShieldChargePlayer";

    private const double ChargeEndSeconds = 0.75;

    private double _shieldBlockedAt = double.NegativeInfinity;

    // Raise Shield let go: the bash, when it blocked within the retaliation time. One strike at the enemy aimed at, else the nearest in
    // reach (inferred: the client's area for it is not read), with the bonus reach of its own data.
    private void ShieldBash(SkillCastPoe2 raised, double now, double released)
    {
        if (raised.Effect?.Id != RaiseShieldEffect || BlockingGem is not { } gem || gem.At(BlockingSkillLevel)?.Combat is not { } combat) return;
        double window = (gem.Effect.Sets?[0].Stats.GetValueOrDefault("raise_shield_base_retaliation_duration_ms") ?? 0) / 1000.0;
        if (now - _shieldBlockedAt > window) return;
        _shieldBlockedAt = double.NegativeInfinity;
        // All of it at the blow: `now` may be ahead of the session's time, when the button is let go before the shield may come down.
        Schedule(now, t =>
        {
            var hand = Poe2StartingSkills.WeaponStats(0, 0, combat.AttackTimeMs, Poe2StartingSkills.UnarmedAttackDistance);
            var weapon = AttackPoe2.Of(new GrantedSkillPoe2(Poe2StartingSkills.BlockingSkillId, 0, 0, hand)) ?? new AttackPoe2(0, 0, combat.AttackTimeMs, Poe2StartingSkills.UnarmedAttackDistance);
            var bash = new AttackUse(Poe2StartingSkills.BlockingSkillId, gem, combat, weapon, BlockingModifiers(), false);
            int most = Poe2ClientReach.PlayerMeleeMaximumDistance(Poe2StartingSkills.UnarmedAttackDistance, bash.Value(0, "melee_strike_bonus_attack_distance"));
            double Reach(int i) => Poe2ClientReach.Reach(most, Poe2ClientReach.Player, MonsterBody(i));
            int stun = combat.Hits is [var hit, ..] ? hit.Stun : 0;
            var at = Walk.Cell(t);
            int? target = raised.Monster is int aimed && MonsterAlive(aimed) && Distance(at, MonsterCell(aimed, t)) <= Reach(aimed) ? aimed : null;
            target ??= Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && Distance(at, MonsterCell(i, t)) <= Reach(i))
                .OrderBy(i => Distance(at, MonsterCell(i, t))).Select(i => (int?)i).FirstOrDefault();
            if (target is not int m) return [];
            var sent = NoteSkillUse(Poe2StartingSkills.BlockingSkillId, t, strikes: true).ToList();
            var use = WithPlayerDamage(bash, t, hand);
            var (min, max) = use.Damage(0);
            sent.AddRange(HitMonster(m, min, max, stun, at, melee: true, t, use, 0));
            return sent;
        });
    }

    // Resonating Shield is a channel that goes on until the server ends it. Without that the client went on beating the shield after the button was up, and
    // the next use waited for the beat it was in, 130 ms (lab 2026-12-27). The beat begun plays out first, as Cyclone's stroke.
    private const string ResonatingShieldEffect = "ResonatingShieldPlayer";

    private ushort? _beats;     // the sequence of its last action
    private bool _beatGoesOn;   // while a further beat of it begins

    // The next beat of the held shield is one more loop of the client's action, which takes no 0x1c8, as a further spin of Cyclone. With one the client
    // kept it waiting behind the channel, and when that was ended it began this one and beat on, out of step with the server (lab 2026-12-27: a target
    // fell 126 ms after the drawn beat). Null: the first beat, or the client's action was cut since.
    private IReadOnlyList<byte[]>? BeatOn(HeldUse held, AttackPoe2 attack, double now)
    {
        if (_beats is not ushort sequence || sequence != _clientSequence || GemOf(held.SkillId)?.Gem.Effect.Id != ResonatingShieldEffect
            || _playerAction is not { } action || action.SkillId != held.SkillId || now > action.End + 0.05) return null;
        _beatGoesOn = true;
        try
        {
            CancelAttack(now);
            if (!BeginSkillAttack(held.SkillId, attack, null, held.Aim, now)) return null;
        }
        finally { _beatGoesOn = false; }
        NoteHeavyStunWindow(held.SkillId, now);
        NoteClientAction(held.SkillId, Math.Max(now, _attackFreeAt));
        NotePlayerAction(held.SkillId, now);
        return [];
    }

    private List<byte[]> EndBeats(double now)
    {
        if (_beats is not ushort sequence) return [];
        _beats = null;
        if (_clientSequence != sequence) return [];
        if (now >= _attackFreeAt) return [InstanceSkillsPoe2.FinishChannel(PlayerId, sequence)];
        Schedule(_attackFreeAt, _ => _clientSequence == sequence ? [InstanceSkillsPoe2.FinishChannel(PlayerId, sequence)] : [], cancellable: true);
        return [];
    }

    // The client's charge turns by 120 degrees a second at most (0x14200dca0: 2.0944), and not at all while its way and the wanted one are
    // within the angle of this cosine.
    private const double ChargeTurn = 2 * Math.PI / 3, ChargeStraight = 0.99;

    // The client's frames in the lab, and how many of them lie between two searches of its path.
    private const int ChargeFrames = 30, ChargeSearch = 3;

    // Shield Charge, from its use to where it ends. Its wind-up is the start clip, which every stance's ChargeStart plays first (shield_charge.atl): he runs from its
    // event start_charge on, at the clip's end, and the clip takes the attack's time, 0.6 s at no attack speed (filmed 2026-12-27: 536 ms at 12 % more, 0.6 / 1.12).
    private sealed class Charging(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, int? target, (int X, int Y) aim)
    {
        public readonly AttackUse Use = use;
        public readonly IReadOnlyList<Poe2Gems.Hit> Hits = hits;
        public int? Target = target;                // whom he runs at
        public (int X, int Y)? Place;               // where the cursor was moved to since
        public (double X, double Y) Way = Unit(aim), Goal = Unit(aim);     // where he runs now, and where he turns to without an enemy
        public (int X, int Y) From;                 // the cell the run began at
        public double Began, FreeAt, Planned = double.NaN, Speed, Gone;    // Gone: the cells run when the way was last worked out, at Planned
        public List<(double X, double Y)> Track = [];
        public List<double> Lengths = [];
        public List<(double X, double Y)> Ways = [];
        public long First, After;                   // what that way has scheduled: the orders [First, After)
        public AttackUse? Strikes;

        public bool Runs => !double.IsNaN(Planned);

        // The place after so many cells of the way: every frame but the last runs a whole step, so the places lie evenly in time but for that one.
        public (double X, double Y) At(double gone)
        {
            int i = Lengths.FindIndex(r => r >= gone);
            if (i <= 0) return i < 0 ? Track[^1] : Track[0];
            double part = (gone - Lengths[i - 1]) / (Lengths[i] - Lengths[i - 1]);
            return (Track[i - 1].X + (Track[i].X - Track[i - 1].X) * part, Track[i - 1].Y + (Track[i].Y - Track[i - 1].Y) * part);
        }

        private static (double X, double Y) Unit((int X, int Y) aim) =>
            Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y) is > 0 and var length ? (aim.X / length, aim.Y / length) : (0, 0);
    }

    private Charging? _charging;

    // Its way (0x14200cf40): on for shield_charge_extra_distance (over once the player is that many cells from where the run began, or after 5 s) at
    // shield_charge_base_movement_speed with the player's movement speed, up to the first enemy or wall. It begins the way the use was aimed and turns to where
    // its enemy stands now, without one to the direction of its aim (0x14200dca0, flag +0xcc4 of 0x14200c8b0). The places frame by frame, and at each how many
    // cells it has run and how he then faces: he turns with every frame, the path he runs is sought anew every 0.1 s (0x14200e340).
    private void PlanCharge(Charging c, double now)
    {
        double cells = c.Use.Value(0, "shield_charge_extra_distance");
        var at = c.Runs ? c.At(c.Gone) : Centre(c.From);
        (c.Planned, c.Track, c.Lengths, c.Ways) = (now, [at], [c.Gone], [c.Way]);
        if (c.Way == (0, 0)) return;
        double step = Math.Max(1, c.Speed) / ChargeFrames, most = cells + 100;     // with room for what walks into his way (ours)
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && Distance(c.From, MonsterCell(i, now)) <= most).ToList();
        var course = c.Way;
        for (int k = 1; now + (double)k / ChargeFrames is var t && t <= c.Began + 5; k++)
        {
            var goal = c.Goal;
            if (c.Target is int m && MonsterAlive(m))
            {
                var stands = Centre(MonsterCellAhead(m, now, t));
                double x = stands.X - at.X, y = stands.Y - at.Y, far = Math.Sqrt(x * x + y * y);
                if (far > 0) goal = c.Goal = (x / far, y / far);
            }
            if (c.Way.X * goal.X + c.Way.Y * goal.Y is var dot && dot < ChargeStraight)
            {
                double turn = Math.Min(Math.Acos(Math.Max(-1, dot)), ChargeTurn / ChargeFrames) * (c.Way.X * goal.Y - c.Way.Y * goal.X < 0 ? -1 : 1);
                c.Way = (c.Way.X * Math.Cos(turn) - c.Way.Y * Math.Sin(turn), c.Way.X * Math.Sin(turn) + c.Way.Y * Math.Cos(turn));
            }
            if ((k - 1) % ChargeSearch == 0) course = c.Way;
            var here = CellOf(at);
            double left = cells - Distance(c.From, here);
            (double X, double Y) next = (at.X + course.X * Math.Min(step, left), at.Y + course.Y * Math.Min(step, left));
            var there = CellOf(next);
            var open = there == here ? there : PlayerMoveEnd(here, (there.X - here.X, there.Y - here.Y), double.PositiveInfinity);
            var bodies = near.Select(i => (Cell: MonsterCellAhead(i, now, t), MonsterBody(i).Size)).Select(b => new Poe2Pathfinder.Body(b.Cell.X, b.Cell.Y, b.Size)).ToList();
            var stop = Poe2Bodies.WalkUntilBlocked([here, open], Poe2MonsterVolley.PlayerSize, bodies)[^1];
            bool stopped = stop != there;
            if (stopped) next = Centre(stop);
            double ran = Math.Sqrt((next.X - at.X) * (next.X - at.X) + (next.Y - at.Y) * (next.Y - at.Y));
            if (ran > 0)
            {
                at = next;
                c.Track.Add(at);
                c.Lengths.Add(c.Lengths[^1] + ran);
                c.Ways.Add(c.Way);
            }
            if (stopped || left <= step) break;
        }
    }

    // The run begins, where the player then stands.
    private double AddShieldCharge(Charging c, double now)
    {
        c.From = Walk.Cell(now);
        c.Began = now;
        c.Speed = c.Use.Value(0, "shield_charge_base_movement_speed") * Math.Max(1000, 10000 + MovementPermyriad) / 10000;
        return RunCharge(c, now);
    }

    /// <summary>Whether a Shield Charge under way follows the cursor: env <c>Game_POE2_ACTION_STEER</c>, on unless "0". In lockstep the client only asks (the
    /// re-aims of a held key) and turns when the server answers S→C 0x1cb (wire 0x1de, reader 0x14246b830, handler 0x1425326e0): the action then looks for an
    /// enemy within 10 cells of the new place, or runs in that direction (0x14200d1b0). A client whose action has ended, or is another one, drops the message.
    /// It goes to this class alone: an action without a re-aim of its own would lose its target object by it (0x14222d890).</summary>
    public static bool ActionSteerDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACTION_STEER") != "0";

    /// <summary>This session's <see cref="ActionSteerDefault"/>.</summary>
    public bool ActionSteer { get; set; } = ActionSteerDefault;

    private const int ChargeSeeks = 10;     // cells round the new place (0x14200d20d)

    // The cursor moved, to a cell or onto an enemy, while the key of the running (or starting) charge is down: null when there is none. The client's re-aims come
    // every 75 ms, as its camera moves on with him; one that changes neither the enemy nor the place gets no answer. Which of several enemies within the 10 cells
    // the client takes is inferred: the nearest.
    private IReadOnlyList<byte[]>? SteerCharge(uint skillId, (int X, int Y) place, int? monster, double now)
    {
        if (!ActionSteer || _charging is not { } c || c.Use.SkillId != skillId || c.Use.Sequence != _clientSequence || _playerLife <= 0) return null;
        int? target = monster ?? Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && Distance(place, MonsterCell(i, now)) <= ChargeSeeks)
            .OrderBy(i => Distance(place, MonsterCell(i, now))).Select(i => (int?)i).FirstOrDefault();
        // The held key's next charge goes there too, not back to the enemy the key was pressed on (inferred: that is where the cursor is).
        var stands = Walk.Cell(now);
        if (_held is { } held && held.SkillId == skillId)
            _held = held with { Target = target is int m ? MonsterId(m) : null, Aim = (place.X - stands.X, place.Y - stands.Y) };
        if (target is not null ? target == c.Target : place == c.Place) return [];
        double gone = c.Runs ? Math.Min(c.Lengths[^1], c.Gone + (now - c.Planned) * c.Speed) : 0;
        var at = c.Runs ? CellOf(c.At(gone)) : Walk.Cell(now);
        (c.Target, c.Place) = (target, place);
        double dx = place.X - at.X, dy = place.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length > 0) c.Goal = (dx / length, dy / length);
        if (c.Runs)
        {
            int frame = c.Lengths.FindIndex(r => r >= gone);
            c.Way = c.Ways[frame < 0 ? ^1 : frame];
            if (length == 0) c.Goal = c.Way;
            c.Gone = gone;
            _scheduled.RemoveAll(s => s.Order >= c.First && s.Order < c.After);
            _skillHits.RemoveAll(h => ReferenceEquals(h.Use, c.Strikes));
            double end = RunCharge(c, now);
            ScheduleAction(end, t => { if (!Channels(skillId)) EndUseWay(skillId, t); }, cancellable: true);
            c.After = _scheduleOrder;
            _attackFreeAt = Math.Max(end, c.FreeAt);
        }
        return [InstanceHeldPoe2.ActionTarget(PlayerId, place.X, place.Y, _clientSequence)];
    }

    // "Dealing damage to enemies in an area, and extra damage to the enemies you collided with": its two stat sets. The share
    // of the damage for the distance grows evenly with it (inferred). Its acceleration takes 0 ms, so it is always fully charged.
    // Where the enemies go is asked at the run's start, and at each turn of the cursor; whom it met again at the end.
    // Where it ends the server ends the channel, as any other's: the client ran on through its dead enemy until the button was up (lab 2026-12-27).
    private double RunCharge(Charging c, double now)
    {
        c.First = _scheduleOrder;
        PlanCharge(c, now);
        var (use, speed, whole, way) = (c.Use, Math.Max(1, c.Speed), c.Lengths[^1], c.Ways[^1]);
        double cells = use.Value(0, "shield_charge_extra_distance"), arrive = now + (whole - c.Gone) / speed;
        int size = Poe2MonsterVolley.PlayerSize;
        var (here, end) = (CellOf(c.Track[0]), CellOf(c.Track[^1]));
        int last = c.Track.Count - 1;
        _backflip = end == here ? null : new(here, end, now, arrive, OfClip: true, Track: [.. Enumerable.Range(0, last + 1).Select(k => c.At(c.Gone + (whole - c.Gone) * k / last))]);
        double more = 1 + use.Value(0, "base_additional_damage_from_distance_+%_final") / 100.0 * (cells > 0 ? Math.Min(1, Distance(c.From, end) / cells) : 0);
        var charge = (more == 1 ? use : Weaker(use, more) with { More = use.More * more }) with { StunMore = 1 + use.Value(0, "shield_charge_hit_damage_stun_multiplier_when_fully_charged_+%_final") / 100.0 };
        c.Strikes = charge;
        foreach (var o in _shieldWall)
            if (c.Track.FindIndex(p => Distance(CellOf(p), o.Cell) <= size + ShieldWallSize + speed / ChargeFrames / 2) is >= 0 and var k)
                Schedule(now + (c.Lengths[k] - c.Gone) / speed, t => ShatterWall((cell, _) => cell == o.Cell, t, "charge", use.Sequence, c.From));
        AddAreaHits(charge, [.. c.Hits.Take(1)], use.Weapon, arrive, end, end);
        Schedule(arrive, t =>
        {
            if (_charging == c) _charging = null;
            if (!Channels(use.SkillId)) EndUseWay(use.SkillId, t);
            return _clientSequence == use.Sequence ? [InstanceSkillsPoe2.FinishChannel(PlayerId, use.Sequence)] : [];
        }, cancellable: true);
        // Its end clip (shield_charge_end_*, 750 ms in every stance) moves him on until a body or a wall is in the way.
        RunOut(ShieldChargeEffect + "|end", arrive, ChargeEndSeconds, ((int)Math.Round(way.X * 1000), (int)Math.Round(way.Y * 1000)), arrive, end);
        StompCharge(use, whole, gone => CellOf(c.At(gone)), now, arrive, c.Gone);
        if (use.Count > 1)
            Schedule(arrive, t =>
            {
                var sent = new List<byte[]>();
                var (min, max) = charge.Damage(1);
                for (int i = 0; i < _monsters.Count; i++)
                    if (_playerLife > 0 && MonsterAlive(i) && Distance(end, MonsterCell(i, t)) <= size + MonsterBody(i).Size + ReachSlack)
                        sent.AddRange(HitMonster(i, min, max, use.Value(1, "active_skill_hit_damage_stun_multiplier_+%_final"), end, melee: true, t, charge, 1));
                return sent;
            }, cancellable: true);
        c.After = _scheduleOrder;
        return arrive;
    }
}
