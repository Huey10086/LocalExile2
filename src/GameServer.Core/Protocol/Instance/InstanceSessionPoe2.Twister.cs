using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Twister: "The twister moves forward erratically, Blinding and repeatedly Hitting enemies within. If a twister touches a Whirlwind from your
/// other skills, it Consumes the Whirlwind to create additional twisters that deal more damage. Passing over Elemental Ground Surfaces or
/// Consuming an elemental Whirlwind will grant twisters extra damage of that element." The gem's own texts: "an additional twister and
/// 80 % more damage per Whirlwind stage"; "Twisters fired at the same time can Hit the same target no more than once per second", which the
/// client keeps in one list of all of them (0x141fafb80). It takes one element, the first (0x141fad280), and turns away from a wall
/// (0x141fabdd0).
/// <para>Inferred: twister_base_movement_speed counts as a monster's movement speed does (cells a second), the additional twisters set off from the
/// whirlwind, and the twister that consumed it deals more damage and has its element too. Ours: it goes straight on where the text says
/// erratically, and a wall turns it back as a mirror does.</para>
/// <para>Perfect Squall let go with Perfect Timing sends its second stat set, a cyclone in the arrow's place, which flies straight on through everything
/// and leaves the third set's small ones where it ends. Seen in the real client on 2026-12-27 (two uses): no arrow, the cyclone from the clip's contact
/// place on at its Projectiles row's 750 units a second, whatever active_skill_projectile_speed says, and the small ones, as fast, when it met a wall.
/// Inferred: it ends with its duration where no wall is. Ours: the small ones leave evenly to all sides, the first the way the cyclone went, and share when
/// an enemy may be hit again.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Twister = "TwisterPlayer";

    private sealed class RunningTwister(AttackUse use, double x, double y, double ux, double uy, double start, double until, Dictionary<int, double> struck)
    {
        public AttackUse Use = use;
        public double X = x, Y = y, Ux = ux, Uy = uy, Last = start, Until = until;
        public double Start { get; set; } = start;
        public Dictionary<int, double> Struck = struck;   // of all twisters of the use: until when it is not hit again
        public DamageType? Element;
        public int Set;                 // the stat set it strikes with
        public double? Speed;           // cells a second; null: the set's twister_base_movement_speed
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

    private readonly List<RunningTwister> _twisters = [];

    /// <summary>The twisters under way: where they are, and the element they have.</summary>
    public IReadOnlyList<(double X, double Y, DamageType? Element)> Twisters { get { lock (_lock) return [.. _twisters.Where(t => t.Last > t.Start).Select(t => (t.X, t.Y, t.Element))]; } }

    private void SendTwisters(AttackUse use, (int X, int Y) from, (int X, int Y) aim, int count, double start)
    {
        double until = start + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        var struck = new Dictionary<int, double>();
        if (DebuffRolled(use.Value(0, "twister_%_chance_for_additional_twister"))) count++;     // its quality (0x141fab8cc)
        foreach (var (ux, uy) in TwisterWays(use, aim.X, aim.Y, count)) _twisters.Add(new(use, from.X, from.Y, ux, uy, start, until, struck));
    }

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
            double speed = t.Speed ?? t.Use.Value(0, "twister_base_movement_speed"), radius = SetRadius(t.Use, t.Set), again = t.Use.Value(t.Set, "twister_hit_interval_ms") / 1000.0;
            // A cell at a time, so that a late tick passes nothing by.
            for (; t.Last < Math.Min(now, t.Until); )
            {
                double dt = Math.Min(Math.Min(now, t.Until) - t.Last, 1 / Math.Max(1, speed));
                t.Last += dt;
                MoveTwister(t, speed * dt);
                (int X, int Y) cell = ((int)Math.Round(t.X), (int)Math.Round(t.Y));
                if (t.Set == 0)
                {
                    t.Element ??= GroundElement(cell, radius, t.Last);
                    TakeWhirlwind(t, cell, radius);
                }
                for (int i = 0; i < _monsters.Count; i++)
                {
                    if (_monsterLife[i] <= 0 || t.Struck.TryGetValue(i, out double until) && t.Last < until - 1e-9 || !InArea(i, cell, radius + AreaSlack, t.Last)) continue;
                    t.Struck[i] = t.Last + again;
                    var use = t.Element is { } e ? Gaining(t.Use, e, t.Use.Value(0, "twister_gain_%_elemental_damage_of_corresponding_type") / 100.0) : t.Use;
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
        t.Element ??= storm.Element;
        t.Use = Weaker(t.Use, 1 + storm.Stages * t.Use.Value(0, "twister_damage_+%_final_per_whirling_slash_stage") / 100.0);
        // They go to both sides of the one that is there.
        double apart = t.Use.Value(0, "minimum_per_projectile_spread_angle_degrees") * Math.PI / 180, facing = Math.Atan2(t.Uy, t.Ux);
        for (int k = 0; k < storm.Stages; k++)
        {
            double angle = facing + (k / 2 + 1) * (k % 2 == 0 ? apart : -apart);
            _twisters.Add(new(t.Use, storm.Cell.X, storm.Cell.Y, Math.Cos(angle), Math.Sin(angle), t.Last, t.Until, t.Struck) { Element = t.Element });
        }
    }

    // The element of an elemental ground surface that this area touches.
    private DamageType? GroundElement((int X, int Y) cell, double radius, double now) =>
        _grounds.Where(g => now < g.Ends && Math.Sqrt(Math.Pow(g.Spec.Centre.X - cell.X, 2) + Math.Pow(g.Spec.Centre.Y - cell.Y, 2)) < g.Spec.RadiusCells + radius)
            .Select(g => ElementOf(g.Spec.Type)).FirstOrDefault(e => e is not null);

    // The use with a share of all its damage gained as the element.
    private static AttackUse Gaining(AttackUse use, DamageType element, double share) => Gaining(use, [element], share);

    private static AttackUse Gaining(AttackUse use, IReadOnlyCollection<DamageType> elements, double share)
    {
        if (elements.Count == 0 || use.Typed is not { } typed) return use;
        DamagePoe2 With(DamagePoe2 d) => DamagePoe2.From(e => d[e] + (elements.Contains(e) ? d.Total * share : 0));
        return use with { Typed = (set, multiplier) => typed(set, multiplier) is { } d ? new TypedAttackDamage(With(d.Minimum), With(d.Maximum)) : null };
    }
}
