using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Tornado (client table 0x141e4a050-0x141e4d000): "Create a storm that sucks in enemies and deals Physical damage over time. A Tornado that overlaps an
/// Elemental Ground Surface absorbs that surface's Debuff, applying it to enemies inside the Tornado and causing the Tornado to deal extra damage of that
/// element."
/// <list type="bullet">
/// <item>The pull (0x141db3a90): every tornado_pull_interval_ms each enemy in the radius goes trunc((1 - its pushiness / tornado_pushiness) x
/// tornado_pull_strength_% x its distance) cells to the middle; one as pushy as the tornado stays, and one that stands on the middle is left alone for
/// tornado_failled_pull_cooldown_ms. The client moves its own monsters the same way, so no message says it.</item>
/// <item>It stands where it was made: its movement (0x141db26a0) asks for storm_movement_speed, which only Advancing Storm gives.</item>
/// <item>What it absorbed it keeps for its life: the client only ever adds to its elements (+0x558).</item>
/// </list>
/// </summary>
/// <remarks>Inferred: grounds of either side are absorbed and stay where they are; one of each element. Not read: how much stronger than
/// tornado_slow_%_at_max_range the slow (buff tornado_slow, "stronger the closer you are") gets inside: it is that at every distance here, and the buff
/// itself is not sent.</remarks>
public sealed partial class InstanceSessionPoe2
{
    private const string TornadoEffect = "TornadoPlayer", TornadoLimit = "number_of_tornados_allowed", TornadoElemental = "active_skill_base_elemental_damage_to_deal_per_minute";

    private sealed class Whirl(SpellGround ground, double slow)
    {
        public SpellGround Ground => ground;
        public double Slow => slow;
        public Dictionary<GroundAilment, Ground> Absorbed { get; } = [];
        public Dictionary<int, double> LeftAlone { get; } = [];
    }

    private readonly List<Whirl> _whirls = [];

    /// <summary>The cells a tornado draws an enemy by at once.</summary>
    public static int TornadoPull(double distance, int pushiness, int against, int strength) =>
        (int)((1 - pushiness / (float)against) * (strength / 100f) * (float)distance);

    /// <summary>The kinds of ground each of the player's tornados has absorbed, oldest tornado first (tests).</summary>
    public IReadOnlyList<IReadOnlyList<string>> TornadosAbsorbed { get { lock (_lock) return [.. _whirls.Select(w => w.Absorbed.Values.Select(g => g.Spec.Type).ToList())]; } }

    private double MonsterInTornado(int i, double now) => _whirls.Where(w => Inside(w, i, now)).Select(w => w.Slow).DefaultIfEmpty(0).Max() is > 0 and var slow
        ? 1 - slow / 100 * MonsterSlowShare(i) : 1;

    private bool Inside(Whirl w, int i, double now) => now < w.Ground.Until && w.Ground.DistanceTo(MonsterPosition(i, now), now) <= w.Ground.RadiusAt(now) + MonsterBody(i).TargetingSize;

    private IEnumerable<byte[]> RaiseTornado(SpellCast c, SpellPayload main, (int X, int Y) at, double radius, double now)
    {
        var first = c.Def.First;
        var m = ModifiersOf(c.Cast);
        var dot = main.Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(c, d.Type))).ToList();
        var ground = new SpellGround((at.X, at.Y), (at.X, at.Y), radius, dot, now + Math.Max(1000, main.DurationMs > 0 ? main.DurationMs : first.DurationMs) / 1000.0, $"ground:{c.SkillId}")
        {
            Grown = GrowingRadius(c, main.Radius > 0 ? main.Radius : first.Radius),
            Way = StormWay(m, c, at),
            Storm = c.Def.Types.Contains("Storm"), Laid = (c, main),
        };
        var sent = SpellAddGround(ground, first.Stat(TornadoLimit) + m.Stat(TornadoLimit), now);
        var whirl = new Whirl(ground, first.Stat("tornado_slow_%_at_max_range"));
        _whirls.RemoveAll(w => !_spellGrounds.Contains(w.Ground));
        _whirls.Add(whirl);
        double every = first.Stat("tornado_pull_interval_ms") / 1000.0;
        double elemental = first.Stat(TornadoElemental) / 60.0;
        int strength = first.Stat("tornado_pull_strength_%"), against = first.Stat("tornado_pushiness");
        double alone = first.Stat("tornado_failled_pull_cooldown_ms") / 1000.0;
        sent.AddRange(Absorb(now));
        if (every > 0) Schedule(now + every, Turn);
        return sent;

        IEnumerable<byte[]> Turn(double t)
        {
            if (t >= ground.Until || !_spellGrounds.Contains(ground)) { _whirls.Remove(whirl); return []; }
            var messages = Absorb(t);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && Inside(whirl, i, t))
                {
                    foreach (var g in whirl.Absorbed.Values) messages.AddRange(GroundTouches(g, i, t));
                    Pull(i, t);
                }
            Schedule(t + every, Turn);
            return messages;
        }

        List<byte[]> Absorb(double t)
        {
            var (x, y) = ground.CentreAt(t);
            var discharges = new List<byte[]>();
            foreach (var g in _grounds.ToList())
                if (ElementOfGround(g.Ailment) is { } element && !whirl.Absorbed.ContainsKey(g.Ailment)
                    && Math.Sqrt(Math.Pow(g.Spec.Centre.X - x, 2) + Math.Pow(g.Spec.Centre.Y - y, 2)) <= g.Radius(t) + ground.RadiusAt(t))
                {
                    whirl.Absorbed[g.Ailment] = g;
                    dot.Add((element, elemental * SpellDotMore(c, element)));
                    if (ElementOf(g.Spec.Type) is { } boost) discharges.AddRange(CatalysingDischarge(c.SkillId, ((int)x, (int)y), boost, t));
                }
            return discharges;
        }

        void Pull(int i, double t)
        {
            var centre = ground.CentreAt(t);
            PullTo((X: (int)centre.X, Y: (int)centre.Y), i, strength, against, alone, whirl.LeftAlone, t);
        }
    }

    // One step of the client's pull (0x141db3a90), a tornado's or a Shocking Rift's.
    private void PullTo((int X, int Y) middle, int i, int strength, int against, double alone, Dictionary<int, double> leftAlone, double t)
    {
        int pushiness = _monsters[i].Variety?.Pushiness ?? 0;
        if (against <= 0 || pushiness >= against || MonsterPinned(i, t) || leftAlone.TryGetValue(i, out double until) && t < until) return;
        var cell = MonsterCell(i, t);
        double distance = Distance(cell, middle);
        if (distance <= MonsterBody(i).ObjectSize) { leftAlone[i] = t + alone; return; }
        int cells = TornadoPull(distance, pushiness, against, strength);
        if (cells <= 0) return;
        var to = (X: cell.X + (int)Math.Round((middle.X - cell.X) / distance * cells), Y: cell.Y + (int)Math.Round((middle.Y - cell.Y) / distance * cells));
        var end = MonsterLands(i) is { } lands ? Poe2MoveEnd.Of(cell, to, lands, lands) : to;
        if (MonsterBodiesEnabled) end = Poe2Bodies.WalkUntilBlocked([cell, end], MonsterBody(i).Size, BodiesRound(i, t))[^1];
        if (end != cell) _monsterStates[i].Walk.Place(end, t);
    }

    private static Poe2DamageType? ElementOfGround(GroundAilment ailment) => ailment switch
    {
        GroundAilment.Ignite => Poe2DamageType.Fire,
        GroundAilment.Chill => Poe2DamageType.Cold,
        GroundAilment.Shock => Poe2DamageType.Lightning,
        _ => null,
    };
}
