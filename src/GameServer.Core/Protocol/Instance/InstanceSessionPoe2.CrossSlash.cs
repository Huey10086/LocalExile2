namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Cross Slash (build 27643583, action WolfCrossSlash, 0x141eca700 and 0x141eca840): two gouges through one place,
/// <c>wolf_cross_slash_offset</c> cells ahead of where the player stood as he began, each as far to both sides of it as the radius and turned
/// by half of <c>wolf_cross_slash_angle</c>, the first one way, the second the other, one at each contact of the clip. "Enemies can be Hit
/// separately by both gouges. Hitting a Marked enemy with both gouges will Activate the Mark and cause an additional shockwave", which comes
/// <c>wolf_pounce_mark_shockwave_delay_ms</c> after the second (0x141ecba60). The secondary radius is the "gouge width", the whole of it.
/// <para>"Fragments will be pulled into the location where the gouges cross and explode immediately" (0x141ecb0d3 and 0x141ed4960): with the second
/// gouge every Fragment that lies within <c>ice_chunk_refire_search_radius</c> cells of the crossing flies through it, one after the other over 150 ms,
/// and <c>ice_chunk_refire_overshoot_min</c> to <c>_max</c> cells past it. Unlike one that lies there it meets enemies on its way and goes off at the
/// first (0x141ed3650); that meets none lies where it came down and goes off 1.1 s after the gouge, and 80 ms and its own delay later for each before it.
/// It is pulled once only. As with every Fragment here the flight takes no time. Inferred: of those fired together still one alone can damage an enemy.</para>
/// <para>The client draws gouges and shockwave by itself.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CrossSlash = "WolfCrossSlashPlayer";

    // Whom the first gouge struck, for the second.
    private sealed class Gouges
    {
        public HashSet<int> First { get; } = [];
        public bool Second { get; set; }
    }

    private bool AddCrossSlash(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double[]? contacts, double swing, double seconds, int stun)
    {
        if (use.Gem.Effect.Id != CrossSlash || aim == (0, 0)) return false;
        var cross = Toward(from, aim, use.Value(0, "wolf_cross_slash_offset"));
        double back = Math.Atan2(-aim.Y, -aim.X), half = use.Value(0, "wolf_cross_slash_angle") * Math.PI / 360;
        int length = SkillModifiers.Radius(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        double width = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) / 2;
        var (min, max) = use.Damage(0);
        var gouges = new Gouges();
        for (int k = 0; k < 2; k++)
        {
            double a = back + (k == 0 ? half : -half);
            int x = (int)Math.Round(Math.Cos(a) * length), y = (int)Math.Round(Math.Sin(a) * length);
            _skillHits.Add(new(HitTime(contacts, k, 2, swing, seconds, CrossSlash), cross, null, width, false, min, max, stun, null, 0, Use: use)
                { Line = ((cross.X + x, cross.Y + y), (cross.X - x, cross.Y - y)), Gouges = gouges });
        }
        return true;
    }

    // A gouge has struck these.
    private IEnumerable<byte[]> AfterGouge(SkillHit hit, List<int> struck, double now)
    {
        if (hit is not { Gouges: { } gouges, Use: { } use }) return [];
        if (!gouges.Second)
        {
            gouges.Second = true;
            gouges.First.UnionWith(struck);
            return [];
        }
        PullFragments(use, hit.Centre, now);
        var sent = new List<byte[]>();
        foreach (int i in struck.Where(gouges.First.Contains).Where(i => MonsterMarked(i, now)).ToList())
        {
            sent.AddRange(ActivateMarks(i, now));
            var at = MonsterCell(i, now);
            Schedule(now + use.Value(0, "wolf_pounce_mark_shockwave_delay_ms") / 1000.0, t => AttackArea(use, 1, MonsterAlive(i) ? MonsterCell(i, t) : at, SetRadius(use, 1), t));
        }
        return sent;
    }

    private const double PullSeconds = 0.15, PulledFuse = 1.1, PulledFuseStep = 0.08;

    private void PullFragments(AttackUse use, (int X, int Y) crossing, double now)
    {
        int within = use.Value(0, "ice_chunk_refire_search_radius"), least = use.Value(0, "ice_chunk_refire_overshoot_min"), most = use.Value(0, "ice_chunk_refire_overshoot_max");
        if (within <= 0) return;
        bool Near((int X, int Y) c) => Distance(c, crossing) < within;
        bool Down(FragmentFlight f) => f.Down <= now && Near(f.Cell);   // one still in the air is not pulled
        var pulled = new List<((int X, int Y) From, Func<(int X, int Y), double, IEnumerable<byte[]>> GoesOff)>();
        foreach (var group in _fragments.ToList())
        {
            var struck = group.Struck ?? [];
            foreach (var flight in group.Flights.Where(Down)) pulled.Add((flight.Cell, (at, t) => DetonateFragments(new(group.Use, [new(at, t)], t) { Wider = group.Wider, Struck = struck }, t, pulled: true)));
            group.Flights.RemoveAll(Down);
            if (group.Flights.Count == 0) _fragments.Remove(group);
        }
        var volleys = new Dictionary<TriggeredSkill, HashSet<int>>(ReferenceEqualityComparer.Instance);
        foreach (var piece in _pieces.Where(p => p.Down <= now && Near(p.Cell)).ToList())
        {
            _pieces.Remove(piece);
            if (!volleys.TryGetValue(piece.Skill, out var struck)) volleys[piece.Skill] = struck = [];
            pulled.Add((piece.Cell, (at, t) =>
            {
                if (DetonateAgain(piece.Skill.Gem, [at]) is { Count: > 0 } again) Schedule(t + SecondBlastSeconds, u => Land(piece.Skill, again, piece.Each, u, piece.Wider));
                return Land(piece.Skill, [at], piece.Each, t, piece.Wider, struck);
            }));
        }
        double apart = pulled.Count > 1 ? Math.Floor(PullSeconds * 1000 / (pulled.Count - 1)) / 1000 : 0;
        for (int k = 0; k < pulled.Count; k++)
        {
            var (from, goesOff) = pulled[k];
            double fuse = now + PulledFuse + k * (apart + PulledFuseStep);
            Schedule(now + k * apart, t =>
            {
                double far = Distance(from, crossing), whole = far + DebuffRandom.Next(least, most + 1);
                (int X, int Y) At(double way) => far <= 0 ? from : ((int)Math.Round(from.X + (crossing.X - from.X) / far * way), (int)Math.Round(from.Y + (crossing.Y - from.Y) / far * way));
                for (int way = 0; way <= whole; way++)
                {
                    var cell = At(way);
                    if (Enumerable.Range(0, _monsters.Count).Any(i => MonsterTargetable(i, t) && InArea(i, cell, 0, t))) return goesOff(cell, t);
                }
                Schedule(fuse, u => goesOff(At(whole), u));
                return [];
            });
        }
    }

    // A skill activates the mark on the i-th monster, whichever it is: each does what it does when its own condition is met.
    private IEnumerable<byte[]> ActivateMarks(int i, double now)
    {
        ActivateSnipersMark(i, now);
        ActivateBloodhounds(i, now);
        return [.. OnMarkedFrozen(i, now), .. ActivateVoltaicMark(i, now), .. ActivateAssassinsMark(i, now), .. ActivatePredatorsMark(i, now)];
    }
}
