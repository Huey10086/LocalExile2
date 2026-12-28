namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// When the arrows of a rain come down, as the client's rains time them (build 27491293). arrow_rain_fall_speed_+% (0x142717000) is
/// ((100 + rain_of_arrows_arrow_speed_+% + main hand attack speed + half the arrow speed) × (100 + half the more projectile speed) / 100 ×
/// the more attack speeds) - 100, at least -99, the halves cut towards 0. The client does not work it out from the record: it is sent.
/// Inferred: that the gem's own attack speed is one of the more ones (the client's swing time has the same three terms and no other).
/// </summary>
public static class Poe2RainFall
{
    /// <summary>1.0 stat keys arrow_rain_fall_speed_+%, rain_of_arrows_target_delay_ms and rain_hit_delay_ms.</summary>
    public static uint SpeedStat => Poe2Build.Stat(0x340d);
    public static uint TargetDelayStat => Poe2Build.Stat(0x7564);
    public static uint HitDelayStat => Poe2Build.Stat(0x5023);

    /// <summary>The first arrow after the contact (0x141efe840), its least share of the attack's time (0x1415f6690), and the most a slow
    /// rain's times grow (0x141f1f150).</summary>
    public const double FirstSeconds = 0.7, LeastShareOfAttack = 0.4, Slowest = 2.4;

    /// <summary>What an arrow of Rain of Arrows needs to come down (0x141f0a1cc), over the arrow speed alone; and what one of Lightning Rod's is in the air:
    /// 0.3 s up (0x14179e3be) and as long down again (0x14179e600 plays the same time), over the arrow speed. Recorded on the official server: 0.63 to 0.66 s
    /// after the contact, 0.55 to 0.57 with 10 % arrow speed.</summary>
    public const double DropSeconds = 0.22, RodDropSeconds = 0.6;

    /// <summary>Whether the skill's action reads the speed (0x141c119a0): RainOfArrowsNew, SwordRain, PoisonVineArrow.</summary>
    public static bool Reads(string effect) => effect is "RainOfArrowsPlayer" or RainOfSteelPoe2.Effect or "VineArrowPlayer";

    /// <summary>arrow_rain_fall_speed_+%.</summary>
    /// <param name="gemAttackSpeed">The gem level's own attack speed, percent (-20: 80 % of the weapon's).</param>
    /// <param name="rainSpeed">rain_of_arrows_arrow_speed_+% (the gem's quality).</param>
    public static int Percent(SkillModifiers m, int gemAttackSpeed, int rainSpeed)
    {
        int moreProjectile = (int)Math.Round((m.ProjectileSpeedMore - 1) * 100, MidpointRounding.AwayFromZero);
        double speed = (100 + rainSpeed + m.AttackSpeedIncrease + m.ProjectileSpeedIncrease / 2) * (Math.Max(0, 100 + moreProjectile / 2) / 100.0)
            * Math.Max(0, m.AttackSpeedMore) * Math.Max(0, 1 + gemAttackSpeed / 100.0);
        return Math.Max(-99, (int)Math.Round(speed - 100, MidpointRounding.AwayFromZero));
    }

    /// <summary>What the times are divided by.</summary>
    public static double Factor(int percent) => 1 + Math.Max(-99.9, percent) / 100;

    /// <summary>The factor of a time: no longer than <see cref="Slowest"/>, however short.</summary>
    public static double Stretch(int percent) => Math.Min(Slowest, 1 / Factor(percent));

    /// <summary>When the first arrow comes after the contact.</summary>
    public static double First(int percent, double attackSeconds) => Math.Max(FirstSeconds * Stretch(percent), LeastShareOfAttack * attackSeconds);

    /// <summary>What a drop takes at the skill's arrow speed (<see cref="InstanceSessionPoe2.SpeedFactor"/>).</summary>
    public static double Drop(double seconds, double arrowSpeed) => seconds / Math.Max(0.001, arrowSpeed);
}

/// <summary>
/// Rain of Arrows: "Fire a hail of arrows into the air, causing them to rain from above. Consumes a Frenzy Charge to fire more arrows." The
/// client's action (0x141f0a3b0 to 0x141f0b100): its number is the projectiles × (1 + rain_of_arrows_projectile_count_multiplier_per_frenzy_charge
/// / 100 × the charges it consumed), cut to a whole one. The first is sent down 0.7 s after the contact (0x141f0a130), one more each
/// rain_of_arrows_delay_per_arrow, both by the rain's speed (<see cref="Poe2RainFall"/>), on a random one of up to 20 enemies in the skill's area
/// that none was sent to for rain_of_arrows_target_delay_ms, else on a random free cell of it (five tries). It strikes where it lands 0.22 s later
/// at the arrows' speed, over the secondary radius, but not a monster that this rain struck within rain_hit_delay_ms (0x141f0aef0).
/// <para>Inferred: that the limit's oldest rain ends when another starts, and that the free cell is spread
/// evenly over the area. Which enemy and cell are our own rolls, not the client's seeded ones.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RainOfArrows = "RainOfArrowsPlayer";

    /// <summary>The most enemies the client's action chooses from (0x141f0a4b6).</summary>
    public const int RainTargets = 20;

    private sealed class ArrowRain(AttackUse use, (int X, int Y) centre, double start, int arrows, double first, double every, double drop)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Centre { get; } = centre;
        public double Start { get; } = start;
        public double Next = start + first;
        public int Left = arrows;
        public double First { get; } = first;
        public double Every { get; } = every;
        public double Drop { get; } = drop;
        public Dictionary<int, double> SentTo { get; } = [];
        public Dictionary<int, double> Struck { get; } = [];
    }

    private readonly List<ArrowRain> _arrowRains = [];

    private void StartArrowRain(AttackUse use, (int X, int Y) centre, int projectiles, double start, double seconds)
    {
        int arrows = (int)(projectiles * (1 + use.SpiralCharges * use.Value(0, "rain_of_arrows_projectile_count_multiplier_per_frenzy_charge") / 100.0));
        int speed = RainFallSpeed(use), gap = Math.Max(1, use.Value(0, "rain_of_arrows_delay_per_arrow"));
        double frenzied = use.SpiralCharges > 0 && use.Value(0, "rain_of_arrows_arrow_delay_%_multiplier_if_consumed_frenzy_charge") is > 0 and var share ? share / 100.0 : 1;
        _arrowRains.Add(new(use, centre, start, arrows, Poe2RainFall.First(speed, seconds), gap / 1000.0 * Poe2RainFall.Stretch(speed) * frenzied,
            Poe2RainFall.Drop(Poe2RainFall.DropSeconds, SpeedFactor(use.Modifiers))));
    }

    /// <summary>arrow_rain_fall_speed_+% of a use, as its record has it (InstanceGemsPoe2.Skill).</summary>
    private static int RainFallSpeed(AttackUse use) =>
        Poe2RainFall.Percent(use.Modifiers, use.Combat?.AttackSpeed ?? 0, use.Value(0, "rain_of_arrows_arrow_speed_+%"));

    // When the arrows of a rain that comes down at once land after the contact: Vine Arrow's, Lightning Rod's; else ours.
    private static double RainLands(AttackUse use, double seconds) => use.Gem.Effect.Id == VineArrow ? Poe2RainFall.First(RainFallSpeed(use), seconds)
        : use.Gem.Effect.Id == "LightningRodPlayer" ? Poe2RainFall.Drop(Poe2RainFall.RodDropSeconds, SpeedFactor(use.Modifiers)) : RainFallSeconds;

    private void ArrowRainTick(double now)
    {
        for (int r = 0; r < _arrowRains.Count; r++)
        {
            var rain = _arrowRains[r];
            // One rain more than the limit ends it, at that one's own start: with the button held the next use begins before its first arrow.
            int limit = Math.Max(1, rain.Use.Value(0, "base_number_of_arrow_rains_allowed"));
            double ends = r + limit < _arrowRains.Count ? _arrowRains[r + limit].Start : double.PositiveInfinity;
            double radius = AreaCells(rain.Use.Value(0, "active_skill_base_area_of_effect_radius")) * rain.Use.Modifiers.RadiusMultiplier;
            for (; rain.Left > 0 && rain.Next <= now && rain.Next < ends; rain.Left--, rain.Next += rain.Every)
            {
                double at = rain.Next;
                var cell = ArrowCell(rain, radius, at);
                Schedule(at + rain.Drop, t => AttackArea(rain.Use, 0, cell,
                    AreaCells(rain.Use.Value(0, "active_skill_base_secondary_area_of_effect_radius")) * rain.Use.Modifiers.RadiusMultiplier, t, i =>
                    {
                        if (rain.Struck.TryGetValue(i, out double until) && t < until) return false;
                        rain.Struck[i] = t + rain.Use.Value(0, "rain_hit_delay_ms") / 1000.0;
                        return true;
                    }));
            }
            if (now >= ends) rain.Left = 0;
        }
        _arrowRains.RemoveAll(r => r.Left <= 0);
    }

    private (int X, int Y) ArrowCell(ArrowRain rain, double radius, double at)
    {
        var free = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && MonsterTargetable(i, at) && InArea(i, rain.Centre, radius, at)
            && !(rain.SentTo.TryGetValue(i, out double until) && at < until)).Take(RainTargets).ToList();
        if (free.Count > 0)
        {
            int i = free[StormRandom.Next(free.Count)];
            rain.SentTo[i] = at + rain.Use.Value(0, "rain_of_arrows_target_delay_ms") / 1000.0;
            return MonsterCell(i, at);
        }
        for (int k = 0; k < 5; k++)
        {
            double far = radius * Math.Sqrt(StormRandom.NextDouble()), angle = 2 * Math.PI * StormRandom.NextDouble();
            (int X, int Y) cell = ((int)Math.Round(rain.Centre.X + far * Math.Cos(angle)), (int)Math.Round(rain.Centre.Y + far * Math.Sin(angle)));
            if (_walkable?.Invoke(cell.X, cell.Y) != false) return cell;
        }
        return rain.Centre;
    }
}
