using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The supports' mechanics added with the gem coverage work (Agents/docs/poe2-gem-coverage.md), each behind its switch
/// (on unless "0"): <see cref="Duration"/> (Game_POE2_SUPPORT_DURATION: the skill effect duration's increases and
/// "more" on the skill's durations, base_limit_+ on its minion limit, supported_minion_skill_gem_level_+ on its minions'
/// level), <see cref="Ailments"/> (Game_POE2_SUPPORT_AILMENTS: the ailment chance, effect, duration and "never" of the
/// supports on the spells' ailments) and <see cref="Minions"/> (Game_POE2_SUPPORT_MINIONS: the minion damage, damage
/// taken and life "more" on the minions a supported gem summons), <see cref="Spirit"/> (Game_POE2_SUPPORT_SPIRIT: the
/// supports' own Spirit reservation). The projectiles' pierce, fork and chain are
/// <see cref="ProjectileContinuationPoe2"/>'s (Game_POE2_PROJECTILE_CONTINUATION).
/// </summary>
public static class SupportMechanicsPoe2
{
    public static bool Duration { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_DURATION") != "0";
    public static bool Ailments { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_AILMENTS") != "0";
    public static bool Minions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_MINIONS") != "0";
    /// <summary>Game_POE2_SUPPORT_SPIRIT: a persistent skill also reserves the Spirit of the supports socketed in it that
    /// reserve their own (<see cref="Poe2Gems.Combat.SupportSpirit"/>). The supports' cost multipliers do not touch
    /// reservation (web:poe2wiki.net/wiki/Reservation: "Modifiers to cost do not have any effect on reservation").</summary>
    public static bool Spirit { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_SPIRIT") != "0";

    /// <summary>The skill effect duration stats a duration modifier scales (the stat sets' names).</summary>
    public static readonly IReadOnlySet<string> DurationStats = new HashSet<string>(StringComparer.Ordinal)
        { "base_skill_effect_duration", "base_secondary_skill_effect_duration" };

    /// <summary>A duration in ms times the supports' factor, rounded half away from zero.</summary>
    public static int ScaleMs(int ms, double factor) => factor == 1 ? ms : (int)Math.Round(ms * factor, MidpointRounding.AwayFromZero);

    static IReadOnlyDictionary<string, int> Scaled(IReadOnlyDictionary<string, int> stats, double factor) =>
        stats.Keys.Any(DurationStats.Contains)
            ? stats.ToDictionary(x => x.Key, x => DurationStats.Contains(x.Key) ? ScaleMs(x.Value, factor) : x.Value)
            : stats;

    /// <summary>
    /// A gem level's combat values with the supports' duration and limit (<see cref="Duration"/>): DurationMs and the K3
    /// stats' <see cref="DurationStats"/> (the minions', curses', offerings', warcries' and heralds' durations) times <see cref="SkillModifiers.DurationMultiplier"/>, a
    /// minion limit above 0 plus <see cref="SkillModifiers.LimitAdded"/>, and the minion level of
    /// <paramref name="minionLevelFrom"/> (the gem level the supports' added minion gem levels reach) when higher.
    /// Unchanged when off or without such supports.
    /// </summary>
    public static Poe2Gems.Combat? Lasting(Poe2Gems.Combat? combat, SkillModifiers m, Poe2Gems.Combat? minionLevelFrom = null)
    {
        if (combat is null || !Duration) return combat;
        double d = m.DurationMultiplier;
        var c = combat;
        if (d != 1)
            c = c with
            {
                DurationMs = ScaleMs(c.DurationMs, d),
                Stats = Scaled(c.Stats, d),
            };
        if (m.LimitAdded != 0 && c.MinionLimit > 0) c = c with { MinionLimit = Math.Max(1, c.MinionLimit + m.LimitAdded) };
        if (minionLevelFrom is { MinionLevel: > 0 } higher && higher.MinionLevel > c.MinionLevel) c = c with { MinionLevel = higher.MinionLevel };
        return c;
    }

    /// <summary>A spell at a gem level with the supports' duration: every part's <see cref="DurationStats"/> times
    /// <paramref name="factor"/> (Spark's and Frostbolt's flight, a ground's, a storm's, an orb's, a bomb's and a damage
    /// over time's length all come from them). Unchanged when off or at 1.</summary>
    public static SpellDef WithDuration(SpellDef def, double factor) =>
        !Duration || factor == 1 ? def : def with { Parts = [.. def.Parts.Select(p => p with { Stats = Scaled(p.Stats, factor) })] };
}
