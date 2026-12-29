using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Twister: "The twister moves forward erratically, Blinding and repeatedly Hitting enemies within. If a twister touches a Whirlwind from your
/// other skills, it Consumes the Whirlwind to create additional twisters that deal more damage. Passing over Elemental Ground Surfaces or
/// Consuming an elemental Whirlwind will grant twisters extra damage of that element." The gem's own texts: "an additional twister and
/// 80 % more damage per Whirlwind stage"; on Blood Ground it gains 50 % of damage as physical (KeywordPopups BloodGroundBoost); "Twisters fired at the same time can Hit the same target no more than once per second", which the
/// client keeps in one list of all of them (0x141fafb80). It takes one element, the first (0x141fad280), and turns away from a wall
/// (0x141fabdd0).
/// <para>"Erratically": the way the client makes when it sets off, and again at a wall for the time that is left (build 27643583 0x141fbd7a0, called at
/// 0x141fbca70 and 0x141fbcf33; <see cref="TwisterWay"/>), at its Projectiles row's 750 units a second times projectile speed. No client code names
/// twister_base_movement_speed.</para>
/// <para>Inferred: the additional twisters set off from the whirlwind, and the twister that consumed it deals more damage and has its element too.
/// Ours: the clone index each twister's bends are rolled from, so they are the client's kind and not its very ones, and a wall turns it back as a
/// mirror does, where the client looks for the nearest free way to both sides (0x141fbcbb0).</para>
/// <para>Perfect Squall let go with Perfect Timing sends its second stat set, a cyclone in the arrow's place, which flies straight on through everything
/// and leaves the third set's small ones where it ends. Seen in the real client on 2026-12-27 (two uses): no arrow, the cyclone from the clip's contact
/// place on at its Projectiles row's 750 units a second, whatever active_skill_projectile_speed says, and the small ones, as fast, when it met a wall.
/// Inferred: it ends with its duration where no wall is. Ours: the small ones leave evenly to all sides, the first the way the cyclone went, and share when
/// an enemy may be hit again.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Twister = "TwisterPlayer";

    internal sealed class RunningTwister(AttackUse use, double x, double y, double ux, double uy, double start, double until, Dictionary<int, double> struck)
    {
        public AttackUse Use = use;
        public double X = x, Y = y, Ux = ux, Uy = uy, Last = start, Until = until;
        public double Start { get; set; } = start;
        public Dictionary<int, double> Struck = struck;   // of all twisters of the use: until when it is not hit again
        public DamageType? Element;
        public bool Bloody;             // it went over Blood Ground, or took a whirlwind that had
        public int Set;                 // the stat set it strikes with
        public double? Speed;           // cells a second; null: its Projectiles row's
        public List<TwisterLeg> Legs = [];      // the erratic way; none: straight on
        public Poe2TinyMt? Rolls;
        public bool Breaks;             // a cyclone: ends at a wall, and leaves the small ones
    }

    // ProjectileSpeed of Metadata/Projectiles/WindripperCyclone and WindripperTornado.
    private const double SquallSpeed = 750 / UnitsPerCell;

    private void SendCyclone(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double start, double seconds)
    {
        double length = Math.Max(1, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y)), ux = aim.X / length, uy = aim.Y / length;
        double ahead = PlayerContactAt(use.Gem.Effect.Id + "|perfect", seconds) is { } at ? Math.Max(0, -at.Y / UnitsPerCell) : 0;
        _twisters.Add(new(use, from.X + ux * ahead, from.Y + uy * ahead, ux, uy, start,
            start + use.Value(1, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, []) { Set = 1, Speed = SquallSpeed, Breaks = true });
    }

    private void BreakCyclone(RunningTwister t)
    {
        if (t.Use.Count < 3) return;
        int count = t.Use.Value(2, "base_number_of_projectiles");
        double facing = Math.Atan2(t.Uy, t.Ux), until = t.Until + t.Use.Value(2, "base_skill_effect_duration") / 1000.0 * t.Use.Modifiers.DurationMultiplier;
        var struck = new Dictionary<int, double>();
        for (int k = 0; k < count; k++)
        {
            double angle = facing + 2 * Math.PI * k / count;
            _twisters.Add(new(t.Use, t.X, t.Y, Math.Cos(angle), Math.Sin(angle), t.Until, until, struck) { Set = 2, Speed = SquallSpeed });
        }
    }

    internal readonly List<RunningTwister> _twisters = [];

    /// <summary>The twisters under way: where they are, and the element they have.</summary>
    public IReadOnlyList<(double X, double Y, DamageType? Element)> Twisters { get { lock (_lock) return [.. _twisters.Where(t => t.Last > t.Start).Select(t => (t.X, t.Y, t.Element))]; } }

    private void SendTwisters(AttackUse use, (int X, int Y) from, (int X, int Y) aim, int count, double start)
    {
        double until = start + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        var struck = new Dictionary<int, double>();
        if (DebuffRolled(use.Value(0, "twister_%_chance_for_additional_twister"))) count++;     // its quality (0x141fab8cc)
        foreach (var (ux, uy) in TwisterWays(use, aim.X, aim.Y, count)) _twisters.Add(Erratic(new(use, from.X, from.Y, ux, uy, start, until, struck)));
    }

    // The k-th twister of its use gets its way.
    private RunningTwister Erratic(RunningTwister t)
    {
        t.Rolls = new Poe2TinyMt(t.Use.Sequence, (uint)(2 + _twisters.Count(o => ReferenceEquals(o.Struck, t.Struck))), PlayerId, 0, 0, 0, 0, 0);
        t.Legs = TwisterWay(t.Rolls, (t.X, t.Y), Math.Atan2(t.Uy, t.Ux), TwisterSpeed(t), t.Until - t.Start, t.Start);
        return t;
    }

    private static double TwisterSpeed(RunningTwister t) => t.Speed ?? AttackProjectileSpeed(Twister) * SpeedFactor(t.Use.Modifiers);

    // Side by side, minimum_per_projectile_spread_angle_degrees from one to the next.
    private static IEnumerable<(double X, double Y)> TwisterWays(AttackUse use, double x, double y, int count)
    {
        double facing = Math.Atan2(y, x), apart = use.Value(0, "minimum_per_projectile_spread_angle_degrees") * Math.PI / 180;
        for (int k = 0; k < count; k++)
        {
            double angle = facing + (k - (count - 1) / 2.0) * apart;
            yield return (Math.Cos(angle), Math.Sin(angle));
        }
    }

    private IEnumerable<byte[]> TwisterTick(double now)
    {
        if (_twisters.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var t in _twisters.ToList())
        {
            double speed = TwisterSpeed(t), radius = SetRadius(t.Use, t.Set), again = t.Use.Value(t.Set, "twister_hit_interval_ms") / 1000.0;
            // A cell at a time, so that a late tick passes nothing by.
            for (; t.Last < Math.Min(now, t.Until); )
            {
                double dt = Math.Min(Math.Min(now, t.Until) - t.Last, 1 / Math.Max(1, speed));
                t.Last += dt;
                MoveTwister(t, speed * dt);
                (int X, int Y) cell = ((int)Math.Round(t.X), (int)Math.Round(t.Y));
                if (t.Set == 0)
                {
                    if (t.Element is null && (t.Element = GroundElement(cell, radius, t.Last)) is { } boost) sent.AddRange(CatalysingDischarge(t.Use.SkillId, cell, boost, now));
                    t.Bloody |= GroundsUnder(cell, radius, t.Last).Any(IsBlood);
                    TakeWhirlwind(t, cell, radius);
                }
                for (int i = 0; i < _monsters.Count; i++)
                {
                    if (_monsterLife[i] <= 0 || t.Struck.TryGetValue(i, out double until) && t.Last < until - 1e-9 || !InArea(i, cell, radius + AreaSlack, t.Last)) continue;
                    t.Struck[i] = t.Last + again;
                    var gains = new Dictionary<DamageType, double>();
                    if (t.Element is { } e) gains[e] = t.Use.Value(0, "twister_gain_%_elemental_damage_of_corresponding_type") / 100.0;
                    if (t.Bloody) gains[DamageType.Physical] = BloodGroundGain / 100.0;
                    var use = Gaining(t.Use, gains);
                    var (min, max) = use.Damage(t.Set);
                    sent.AddRange(HitMonster(i, min, max, 0, cell, melee: false, now, use, t.Set));
                }
            }
            if (now < t.Until) continue;
            _twisters.Remove(t);
            if (t.Breaks) BreakCyclone(t);
        }
        return sent;
    }

    private void MoveTwister(RunningTwister t, double by)
    {
        bool Free(double x, double y) => _walkable?.Invoke((int)Math.Round(x), (int)Math.Round(y)) != false;
        if (t.Rolls is { } rolls && t.Legs.Count > 0)
        {
            var leg = t.Legs.LastOrDefault(l => l.From <= t.Last) is { Seconds: > 0 } flown ? flown : t.Legs[0];
            var (x, y) = leg.At(t.Last);
            if (Free(x, y))
            {
                (t.X, t.Y) = (x, y);
                return;
            }
            double vx = leg.Vx + leg.Ax * (t.Last - leg.From), vy = leg.Vy + leg.Ay * (t.Last - leg.From), ahead = by / Math.Max(1e-9, Math.Sqrt(vx * vx + vy * vy));
            bool across = Free(t.X - vx * ahead, t.Y + vy * ahead), along = Free(t.X + vx * ahead, t.Y - vy * ahead);
            if (across || !along) vx = -vx;
            if (!across) vy = -vy;
            t.Legs = TwisterWay(rolls, (t.X, t.Y), Math.Atan2(vy, vx), TwisterSpeed(t), t.Until - t.Last, t.Last);
            return;
        }
        if (!Free(t.X + t.Ux * by, t.Y + t.Uy * by))
        {
            if (t.Breaks)
            {
                t.Until = t.Last;
                return;
            }
            bool acrossX = Free(t.X - t.Ux * by, t.Y + t.Uy * by), acrossY = Free(t.X + t.Ux * by, t.Y - t.Uy * by);
            if (acrossX || !acrossY) t.Ux = -t.Ux;
            if (!acrossX) t.Uy = -t.Uy;
            if (!Free(t.X + t.Ux * by, t.Y + t.Uy * by)) return;
        }
        (t.X, t.Y) = (t.X + t.Ux * by, t.Y + t.Uy * by);
    }

    private void TakeWhirlwind(RunningTwister t, (int X, int Y) cell, double radius)
    {
        if (!t.Use.Has(0, "twister_consumes_wind_storm")) return;
        if (_whirlwinds.FirstOrDefault(w => w.Use.SkillId != t.Use.SkillId && Distance(w.Cell, cell) <= WhirlwindRadius(w, w.Stages) + radius) is not { } storm) return;
        DropWhirlwind(storm);
        t.Element ??= storm.Boosts.Keys.Where(b => b != DamageType.Physical).Select(b => (DamageType?)b).FirstOrDefault();
        t.Bloody |= storm.Boosts.ContainsKey(DamageType.Physical);
        t.Use = Weaker(t.Use, 1 + storm.Stages * t.Use.Value(0, "twister_damage_+%_final_per_whirling_slash_stage") / 100.0);
        // They go to both sides of the one that is there.
        double apart = t.Use.Value(0, "minimum_per_projectile_spread_angle_degrees") * Math.PI / 180, facing = Math.Atan2(t.Uy, t.Ux);
        for (int k = 0; k < storm.Stages; k++)
        {
            double angle = facing + (k / 2 + 1) * (k % 2 == 0 ? apart : -apart);
            _twisters.Add(Erratic(new(t.Use, storm.Cell.X, storm.Cell.Y, Math.Cos(angle), Math.Sin(angle), t.Last, t.Until, t.Struck) { Element = t.Element, Bloody = t.Bloody }));
        }
    }

    // The element of an elemental ground surface that this area touches.
    private DamageType? GroundElement((int X, int Y) cell, double radius, double now) =>
        GroundsUnder(cell, radius, now).Select(g => ElementOf(g.Spec.Type)).FirstOrDefault(e => e is not null);

    private IEnumerable<Ground> GroundsUnder((int X, int Y) cell, double radius, double now) =>
        _grounds.Where(g => now < g.Ends && Math.Sqrt(Math.Pow(g.Spec.Centre.X - cell.X, 2) + Math.Pow(g.Spec.Centre.Y - cell.Y, 2)) < g.Radius(now) + radius);

    private static bool IsBlood(Ground g) => g.Spec.Type is "Blood" or "LivingBlood";

    // The use with a share of all its damage gained as the element.
    private static AttackUse Gaining(AttackUse use, DamageType element, double share) => Gaining(use, [element], share);

    private static AttackUse Gaining(AttackUse use, IReadOnlyCollection<DamageType> elements, double share) => Gaining(use, elements.ToDictionary(e => e, _ => share));

    private static AttackUse Gaining(AttackUse use, IReadOnlyDictionary<DamageType, double> gains)
    {
        if (gains.Count == 0 || use.Typed is not { } typed) return use;
        DamagePoe2 With(DamagePoe2 d) => DamagePoe2.From(e => d[e] + d.Total * gains.GetValueOrDefault(e));
        return use with { Typed = (set, multiplier) => typed(set, multiplier) is { } d ? new TypedAttackDamage(With(d.Minimum), With(d.Maximum)) : null };
    }
}
