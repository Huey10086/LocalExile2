using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Several grenades or crossbow bolts of one use (a support's additional projectiles) leave one after another, as the client's action does it
/// for a skill with <c>projectiles_crossbow_barrage</c> and more than one projectile (build 27491293, 0x141cf2dc0):
/// <list type="bullet">
/// <item>each throw but the last takes <c>crossbow_barrage_attack_time_ratio_%</c> of the attack's time (without that stat its part
/// of the throws less one), the last one all of it (0x141cfc820);</item>
/// <item>with <c>crossbow_barrage_uses_manual_cooldown_each_time</c> each throw spends a use, and with none left the action ends
/// (0x141cf5410), and a use has never more grenades than the skill has uses in all (<c>virtual_maximum_number_of_projectiles</c>,
/// 0x142762630): one with a single use throws one, over the attack's whole time;</item>
/// <item>none goes to a place of a fan (0x141d00aae): the first to the aim, each later one to the aim turned by a random angle,
/// <c>subsequent_barraging_projectile_random_angle_based_on_distance_to_target_location_%</c> (0x141cfd63f). Nothing of that angle's
/// seed changes between the throws, so the later ones go the same way.</item>
/// </list>
/// A crossbow's bolts have neither the cooldown nor the angle: they all go to the aim, and the use spends one loaded bolt, with the
/// first of them (each shot's contact, 0x141c4da20, spends it only while the action's count of throws, +0x590, is 1). Ammunition
/// without the flag (Fragmentation Rounds, Incendiary Shot, Permafrost Bolts, Shockburst Rounds: a burst; Hailstorm Rounds, Siege
/// Cascade, Stormblast Bolts, Plasma Blast) fires all of its bolts at once.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether grenades are thrown one after another, and their records say so: env <c>Game_POE2_GRENADE_SERIES</c>, on unless "0".</summary>
    public static bool GrenadeSeries { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GRENADE_SERIES") != "0";

    /// <summary>The same for a crossbow's bolts: env <c>Game_POE2_BOLT_SERIES</c>, on unless "0".</summary>
    public static bool BoltSeries { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOLT_SERIES") != "0";

    private static bool InSeries(Poe2Gems.Effect effect) => Poe2Build.Is100 && (effect.Is("Grenade") ? GrenadeSeries : BoltSeries && effect.Is("CrossbowSkill"));

    private const string SeriesFlag = "projectiles_crossbow_barrage", SeriesShare = "crossbow_barrage_attack_time_ratio_%",
        SeriesCooldown = "crossbow_barrage_uses_manual_cooldown_each_time",
        SeriesAngle = "subsequent_barraging_projectile_random_angle_based_on_distance_to_target_location_%";

    /// <summary>The client's keys of the stats (Stats rows + 1).</summary>
    internal static uint SeriesFlagKey => Poe2Build.Stat(0x459e);
    internal static uint SeriesShareKey => Poe2Build.Stat(0x45a6);
    internal static uint SeriesCooldownKey => Poe2Build.Stat(0x6fe6);
    internal static uint SeriesAngleKey => Poe2Build.Stat(0x747e);
    internal static uint SeriesMostKey => Poe2Build.Stat(0x5000);

    /// <summary>What a grenade's or a bolt's record has of it.</summary>
    internal static IReadOnlyList<(uint Key, int Value)> SeriesStats(Poe2Gems.Gem gem, SkillCooldownPoe2 cooldown)
    {
        if (!InSeries(gem.Effect) || gem.Effect.Sets is not [var set, ..] || !set.Flags.Contains(SeriesFlag)) return [];
        List<(uint, int)> stats = [(SeriesFlagKey, 1)];
        if (set.Stats.GetValueOrDefault(SeriesShare) is > 0 and var share) stats.Add((SeriesShareKey, share));
        if (set.Flags.Contains(SeriesCooldown))
        {
            stats.Add((SeriesCooldownKey, 1));
            if (cooldown.HasCooldown) stats.Add((SeriesMostKey, cooldown.Uses));
        }
        if (set.Stats.GetValueOrDefault(SeriesAngle) is not 0 and var angle) stats.Add((SeriesAngleKey, angle));
        return stats;
    }

    // Null for a skill that has no series.
    private int? ThrowsInTurn(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, double now)
    {
        if (!use.Gem.Effect.Is("Grenade") || !InSeries(use.Gem.Effect) || !use.Has(0, SeriesFlag)) return null;
        int count = AttackProjectileCount(use.SkillId, hits.Count > 0 ? hits[0].Projectiles : 1, use.Sequence);
        return use.Has(0, SeriesCooldown) && AttackCast(use.SkillId, now) is { } cast && CooldownOf(cast) is { HasCooldown: true } cooldown ? Math.Min(count, cooldown.Uses) : count;
    }

    // The throws of a use whose first grenade leaves at `contact`; how long all of them take. The first one's use is spent already.
    private double ThrowInTurn(AttackUse use, Poe2Gems.Gem gem, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, (int X, int Y) from,
        (int X, int Y) aim, double swing, double seconds, double contact, int throws)
    {
        double shorter = ShorterThrow(use, seconds, throws), leaves = (contact - swing) / seconds, start = swing;
        var later = Poe2Projectiles.Scattered(from, (from.X + aim.X, from.Y + aim.Y), use.Value(0, SeriesAngle), ReleaseSeed(use.Sequence));
        for (int n = 0; n < throws; n++)
        {
            if (n > 0 && use.Has(0, SeriesCooldown))
            {
                if (AttackCast(use.SkillId, start) is not { } cast || !CooldownReady(cast, start)) break;
                StartCooldown(cast);
            }
            double takes = n == throws - 1 ? seconds : shorter;
            GroundShot(use with { InTurn = true }, gem, hits, weapon, from, n == 0 ? aim : (later.X - from.X, later.Y - from.Y), start + leaves * takes, takes);
            start += takes;
        }
        return start - swing;
    }

    // How long each throw of a series but the last takes.
    private static double ShorterThrow(AttackUse use, double seconds, int throws) =>
        use.Value(0, SeriesShare) is > 0 and var share ? seconds * Math.Min(1, share / 100.0) : seconds / Math.Max(1, throws - 1);

    // When each of a use's bolts leaves, the first at `contact`, and how long the use takes with them; null for bolts that leave together.
    private static (double[] Leaves, double Seconds)? BoltsInTurn(AttackUse use, int bolts, double swing, double seconds, double contact)
    {
        if (bolts <= 1 || use.Gem.Effect.Is("Grenade") || !InSeries(use.Gem.Effect) || !use.Has(0, SeriesFlag)) return null;
        double shorter = ShorterThrow(use, seconds, bolts), at = (contact - swing) / seconds;
        return ([.. Enumerable.Range(0, bolts).Select(n => swing + n * shorter + at * (n == bolts - 1 ? seconds : shorter))], (bolts - 1) * shorter + seconds);
    }
}
