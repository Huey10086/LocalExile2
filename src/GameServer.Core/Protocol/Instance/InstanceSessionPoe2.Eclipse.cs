using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Eclipse (gems.json, the skill's and the buff's text, BuffDefinitions eclipse, build 27491293): Darkness gained is its Glory. While it
/// lasts, attacks count as used from Stealth, Ambushing skills count as consuming the maximum Darkness and take none, Shades do not
/// expire, less Darkness is gained and the skill gains no Glory: the four flags and two stats that the buff grants. After
/// eclipse_duration_until_darkness_drain_starts_ms the Darkness drains, eclipse_darkness_drain_+% of the first rate more after each
/// eclipse_darkness_drain_update_delay_ms; the client adds the drain to the inherent loss (0x1427bdce0). It ends with the last Darkness.
/// <para>Ours: the drain waits for no gain (the inherent loss keeps its 30 seconds), without Darkness the skill ends at once, and
/// a Shade whose own time is over goes when it ends.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EclipseKey = "eclipse", EclipseEffect = "EclipsePlayer", EclipseLoss = "darkness_loss_per_minute_from_eclipse",
        EclipseGain = "darkness_gained_+%_final_from_eclipse";
    internal const string GloryPerDarkness = "active_skill_generates_%_of_darkness_gained_as_glory",
        AmbushesAtMaximum = "ambushing_skills_count_as_consuming_maximum_darkness_instead";

    private sealed record EclipseState(double From, double Every, int Base, int More, int Gained);

    private EclipseState? _eclipse;

    /// <summary>Whether Eclipse lasts, and the Darkness it takes a minute now.</summary>
    public (bool On, int LossPerMinute) Eclipse { get { lock (_lock) return (_eclipse is not null, DarknessStat(EclipseLoss)); } }

    private IEnumerable<byte[]> BeginEclipse(SkillCastPoe2 cast)
    {
        Schedule(CastContact(cast), t =>
        {
            if (cast.Gem is not { } gem) return [];
            int Of(string stat) => gem.Effect.Stat(cast.Combat, 0, stat);
            _eclipse = new(t + Of("eclipse_duration_until_darkness_drain_starts_ms") / 1000.0, Of("eclipse_darkness_drain_update_delay_ms") / 1000.0,
                Of("eclipse_base_darkness_drain_per_minute"), Of("eclipse_darkness_drain_+%"), Of("darkness_gained_+%_final_from_eclipse_to_grant"));
            return [.. ApplyBuff(PlayerId, EclipseKey, double.PositiveInfinity, t, cast.SkillId), .. EclipseTick(t)];
        }, cancellable: true);
        return [];
    }

    // What it gives now; its end.
    private List<byte[]> EclipseTick(double now)
    {
        if (_eclipse is not { } e) return [];
        if (_playerLife <= 0 || _darkness <= 1e-9)
        {
            _eclipse = null;
            return [.. RemoveBuff(PlayerId, EclipseKey), .. GiveSpiritStats(EclipseEffect, now)];
        }
        int steps = e.Every > 0 && now >= e.From ? (int)Math.Floor((now - e.From) / e.Every + 1e-9) : 0;
        return [.. GiveSpiritStats(EclipseEffect, now, (AmbushesAtMaximum, Poe2Build.Stat(0x7090), 1), ("eclipse_cannot_gain_glory", Poe2Build.Stat(0x7093), 1),
            ("base_skills_count_as_used_from_stealth", Poe2Build.Stat(0x6d6f), 1), ("shades_do_not_expire", Poe2Build.Stat(0x7094), 1),
            (EclipseLoss, Poe2Build.Stat(0x70ac), now >= e.From ? (int)(e.Base * (100L + (long)e.More * steps) / 100) : 0), (EclipseGain, Poe2Build.Stat(0x71d3), e.Gained))];
    }

    /// <summary>What an Ambushing attack consumes: all Darkness, or with Eclipse nothing, and it counts as the maximum.</summary>
    internal int ExpendForAmbush(double now, List<byte[]> sent) =>
        DarknessStat(AmbushesAtMaximum) != 0 ? MaximumDarknessLocked() : SpendDarkness(int.MaxValue, now, sent);
}
