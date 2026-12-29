using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Volcano (action 0x3e32, client class 0x1438e3598, build 27491293): held to gain stages, let go to raise a volcano that
/// erupts at once, throws a projectile now and then, and more of them when it is slammed.
/// <para><b>Stages</b> (0x141f4bed0, 0x141f4c240): the first comes with the channel's own animation, half a use time in
/// (channel_start_duration_as_%_of_use_time), each further one after volcano_gain_stage_every_%_of_cast_time, at most
/// volcano_maximum_number_of_stages. Let go before the first there is no volcano (0x141f4be80).</para>
/// <para><b>The eruption</b> (0x141f4da20): the area hit, and the projectiles' count + (stages − 1) ×
/// volcano_initial_explosion_number_of_additional_projectiles_per_additional_stage of them.</para>
/// <para><b>While it stands</b> (0x141f4c7f0): skill_effect_duration, with one projectile every
/// volcano_fires_projectiles_every_x_ms / the first stat set's projectile count (0x141f4bb40), which is one without
/// supports, and one when the time is up (0x141f4de80).</para>
/// <para><b>A slam</b> (0x141f4e930): the slam set's projectiles; after volcano_slam_unscalable_limit slams it is gone.</para>
/// The client makes the volcano itself (VolcanoObjectBase.ot is no_serialise) and draws where each projectile lands from the
/// action's sequence (<see cref="Landing"/>), so the server sends no object and works out the same cells.
/// </summary>
public static class VolcanoPoe2
{
    /// <summary>The nearest a projectile lands (0x141f4e01d: active_skill_base_radius_+ + 5), in cells.</summary>
    public const int NearestCells = 5;

    /// <summary>The volcano's size in cells (VolcanoObjectBase.ot object_size).</summary>
    public const int Size = 5;

    public const double CellsPerWorldUnit = 23 / 250.0;

    /// <summary>VolcanoProjectile's speed (Projectiles row 1554), world units a second.</summary>
    public const double ProjectileSpeed = 500;

    /// <summary>The clone index of the standing volcano's action, the first the client gives (InstanceSkillsPoe2.FirstDetachedClone);
    /// the eruption is still the channel's own action, 0.</summary>
    public const byte StandingClone = InstanceSkillsPoe2.FirstDetachedClone;

    /// <summary>The stages of a channel held for <paramref name="held"/> seconds with a use time of <paramref name="use"/>.</summary>
    public static int Stages(double held, double use, double start, double every, int most)
    {
        double after = held - use * start;
        return after < 0 || use <= 0 ? 0 : Math.Min(most, 1 + (every > 0 ? (int)(after / (use * every) + 1e-6) : 0));
    }

    /// <summary>Where a spray's projectiles land (0x141f4dec0), relative to the volcano, and their speed factor: a TinyMT over
    /// eight words (sequence, clone, caster, 0, 0, the projectiles thrown before, 0, 0); a factor of 1 ± 0.2, then for each an
    /// angle and a whole distance up to <paramref name="farthest"/>. A cell within 5 is drawn again, five times at most.</summary>
    public static (IReadOnlyList<(int X, int Y)> Cells, double Speed) Landing(ushort sequence, byte clone, uint caster, int thrown, int count, int farthest)
    {
        var mt = new Poe2TinyMt(sequence, clone, caster, 0, 0, (uint)thrown, 0, 0);
        double speed = 1 + mt.Uniform(-0.2f, 0.2f);
        farthest = Math.Max(NearestCells + 1, farthest);
        var cells = new List<(int, int)>();
        for (int tries = 5; cells.Count < count;)
        {
            float angle = mt.Uniform(0f, 2 * MathF.PI), distance = mt.Range(NearestCells, farthest);
            int x = (int)(MathF.Sin(angle) * distance), y = (int)(MathF.Cos(angle) * distance);
            if (x * x + y * y <= 25 && tries-- > 0) continue;
            cells.Add((x, y));
            tries = 5;
        }
        return (cells, speed);
    }
}

public sealed partial class InstanceSessionPoe2
{
    // A volcano that stands: its cast, its place, the projectiles its action has thrown and the slams it has taken.
    internal sealed class VolcanoState(SpellCast cast, (int X, int Y) centre, int stages, double until)
    {
        public SpellCast Cast => cast;
        public (int X, int Y) Centre => centre;
        public int Stages => stages;
        public double Until => until;
        public int Thrown, Slams;
        public bool Ended;
    }

    internal readonly List<VolcanoState> _volcanoes = [];

    /// <summary>The cells of the player's volcanoes, oldest first (tests).</summary>
    public IReadOnlyList<(int X, int Y)> Volcanoes { get { lock (_lock) return [.. _volcanoes.Select(v => v.Centre)]; } }

    private static bool IsVolcano(SpellDef def) => def.First.Stat("volcano_maximum_number_of_stages") > 0;

    // The button let go.
    private IEnumerable<byte[]> VolcanoErupts(SpellCast channel, SkillCastPoe2 release)
    {
        var first = channel.Def.First;
        double now = release.Now, use = channel.Cast.Seconds;
        int stages = VolcanoPoe2.Stages(now - channel.Cast.Start, use, first.Stat("channel_start_duration_as_%_of_use_time") / 100.0,
            first.Stat("volcano_gain_stage_every_%_of_cast_time", 100) / 100.0, first.Stat("volcano_maximum_number_of_stages"));
        if (stages == 0) return [];
        var from = Walk.Cell(now);
        var at = SpellClamp(from, ReleaseAim(release, from, now), SpellActionRange(channel.Def));
        var c = channel with { Cast = channel.Cast with { From = from, Now = now } };
        // The client ends the oldest over the limit when a new one stands (0x141c14e90).
        int limit = Math.Max(1, first.Stat("volcano_base_number_of_geysers_allowed"));
        while (_volcanoes.Count >= limit) VolcanoEnd(_volcanoes[0]);
        double ends = now + first.DurationMs / 1000.0;
        var volcano = new VolcanoState(c, at, stages, ends);
        _volcanoes.Add(volcano);
        double more = c.More * (1 + (stages - 1) * first.Stat("volcano_initial_explosion_damage_+%_final_per_additional_stage") / 100.0);
        var sent = SpellHitArea(c with { More = more }, channel.Def.Main!, at, SpellRadius(first.Radius, c), now).ToList();
        if (PartOf(c, "VolcanoProjectilePlayer") is { } thrown)
            VolcanoSpray(volcano, thrown, 0, 0, SpellProjectileCount(c, thrown)
                + (stages - 1) * first.Stat("volcano_initial_explosion_number_of_additional_projectiles_per_additional_stage"), now);
        double interval = first.Stat("volcano_fires_projectiles_every_x_ms", 500) / 1000.0 / Math.Max(1, SpellProjectileCount(c, first));
        VolcanoNext(volcano, now + interval, interval, ends);
        return sent;
    }

    private void VolcanoNext(VolcanoState volcano, double at, double interval, double ends) =>
        Schedule(Math.Min(at, ends), t =>
        {
            if (volcano.Ended) return [];
            VolcanoThrow(volcano, "VolcanoProjectilePlayer", 1, t);
            if (at >= ends) VolcanoEnd(volcano); else VolcanoNext(volcano, at + interval, interval, ends);
            return [];
        });

    private void VolcanoThrow(VolcanoState volcano, string set, int? count, double now)
    {
        if (PartOf(volcano.Cast, set) is not { } part) return;
        int n = count ?? SpellProjectileCount(volcano.Cast, part);
        VolcanoSpray(volcano, part, VolcanoPoe2.StandingClone, volcano.Thrown, n, now);
        volcano.Thrown += n;
    }

    // The projectiles of one spray hit where they land. Their radius is the skill's with the set's own change (−6, −4). The time
    // in the air is the way along the ground at the projectile's speed (ours: the client's mortar arc is not read).
    private void VolcanoSpray(VolcanoState volcano, SpellPayload part, byte clone, int thrown, int count, double now)
    {
        var c = volcano.Cast;
        double radius = SpellRadius(part.Radius, c);
        int farthest = (int)(c.Def.First.Stat("active_skill_base_secondary_area_of_effect_radius") * CellsPerRadiusUnit * c.Area);
        var (cells, speed) = VolcanoPoe2.Landing(c.Cast.Sequence, clone, PlayerId, thrown, count, farthest);
        MonsterTrace?.Invoke($"lab-spray {part.Id} {cells.Count} {farthest}");      // lab only: a stone that lands beside everybody leaves no other line
        foreach (var (x, y) in cells)
        {
            var at = (volcano.Centre.X + x, volcano.Centre.Y + y);
            Schedule(now + Math.Sqrt(x * x + y * y) / (VolcanoPoe2.ProjectileSpeed * speed * VolcanoPoe2.CellsPerWorldUnit), t => SpellHitArea(c, part, at, radius, t, projectile: true));
        }
    }

    private void VolcanoEnd(VolcanoState volcano)
    {
        volcano.Ended = true;
        _volcanoes.Remove(volcano);
    }

    // A slam of the player's landed: each volcano in its area throws the slam's projectiles.
    private void SlamVolcanoes((int X, int Y) centre, double radius, double now)
    {
        foreach (var volcano in _volcanoes.Where(v => Distance(v.Centre, centre) <= radius + VolcanoPoe2.Size).ToList())
        {
            VolcanoThrow(volcano, "VolcanoSlamPlayer", null, now);
            if (++volcano.Slams >= volcano.Cast.Def.First.Stat("volcano_slam_unscalable_limit", int.MaxValue)) VolcanoEnd(volcano);
        }
    }
}
