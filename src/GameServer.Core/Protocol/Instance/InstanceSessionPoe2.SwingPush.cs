using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// A monster's swing takes along whom it has struck (Poe2SwingPush), the player or a minion. The client does it by itself, frame by frame; no message tells it, and the server
// goes along with it, or it has her where she stood: recorded in our own game, 29 Dec, 1.0.1, the Bramble Hulk's blows put her 8 to 10 cells aside, the
// Miller's slap and the Rust King's swings 5, each to within a cell of where this rule ends.
public sealed partial class InstanceSessionPoe2
{
    // The sweep whose hit is being dealt, and which of its patterns struck.
    private (int Monster, SweptSwing Swing, int Pattern, double Rate)? _sweepStrike;

    // What a sweep's strike sends, with the sweep known to the hit it deals (NotePush).
    private List<byte[]> OfSweep(int i, SweptSwing? swing, int pattern, double rate, Func<IEnumerable<byte[]>> strike)
    {
        var outer = _sweepStrike;
        _sweepStrike = swing is null || pattern < 0 ? null : (i, swing, pattern, rate);
        try { return [.. strike()]; }
        finally { _sweepStrike = outer; }
    }

    // Whom a swing has struck: the body's size and pushiness, where it is, whether it can be pushed then, whether it can step from one cell to the next past what
    // is in its way, and how it gets there.
    private readonly record struct SwingStruck(string Name, int Size, int Pushiness, Func<double, (int X, int Y)> Cell, Func<double, bool> Goes,
        Func<(int X, int Y), (int X, int Y), double, int, bool> Opens, Action<(int X, int Y), double> Put);

    /// <summary>Whether a swing takes her along in the knockback of the same hit, from the cell where that ends (env <c>Game_POE2_SWING_ENDS_KNOCKBACK</c>, on unless "0").
    /// The client has her on that cell at once and shows the way there; the swing's steps begin from it, and she is put where they end. Ten blows of the Husband's combo
    /// in our own game, 29 Dec, 1.0.1, each with a knockback: so counted, with him turned to her, five end in exactly the client's cell (one of them takes no step, being
    /// out of reach from there) and two within 1.5; the other three fit only with him turned 15 to 75 degrees off, and his facing is not recorded. The server made the knockback alone and had her about 6.5 cells from her client.</summary>
    public static bool SwingEndsKnockback { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SWING_ENDS_KNOCKBACK") != "0";

    private bool SwingMayTake(double now)
    {
        if (!SwingEndsKnockback || _backflip is not { Knocked: true } knock) return MayBeShoved(now);
        _backflip = null;
        bool may = MayBeShoved(now);
        _backflip = knock;
        return may;
    }

    private (int X, int Y) SwingFindsHer(double now) => SwingEndsKnockback && _backflip is { Knocked: true } knock ? knock.To : Walk.Cell(now);

    private void TakenBySwing((int X, int Y) cell, double now)
    {
        if (SwingEndsKnockback && _backflip is { Knocked: true }) _backflip = null;
        ShoveNow(PlayersBody, cell, now);
    }

    // The swing's hit on the player lands at `at`: from then to the end of its sweep it takes her along.
    private void SwingTakesAlong(int monster, double at) => SwingTakesAlong(monster, at, new SwingStruck("player", Poe2ClientReach.Player.Size, Poe2Shove.PlayerPushiness,
        SwingFindsHer, SwingMayTake, Opens, TakenBySwing));

    // The same for a minion: by the pushiness of its kind (none: it stays, 0x14210672b), over ground wide enough for it. Her other minions are in nobody's way (inferred, as for a push of hers).
    private void SwingTakesAlong(int monster, double at, Minion m)
    {
        if (m.Monster.Variety is not { Pushiness: > 0 } v) return;
        var (size, need) = (BodyOf(v).Size, BodyOf(v).ObjectSize + 1);
        SwingTakesAlong(monster, at, new SwingStruck(FormattableString.Invariant($"minion 0x{m.Id:x}"), size, v.Pushiness, t => MinionCell(m, t), _ => m is { Life: > 0, DiesAt: null, Ridden: false },
            (a, b, t, pushiness) =>
            {
                if (WalkArea is { } area ? area.Walk(b.X, b.Y) < need : _walkable?.Invoke(b.X, b.Y) == false) return false;
                if (!MonsterBodiesEnabled) return true;
                var bodies = new List<Poe2Shove.Body>();
                for (int j = 0; j < _monsters.Count; j++)
                    if (InTheWay(j, t)) bodies.Add(new(j, _monsterStates[j].Walk.StandsOn(t), MonsterBody(j).Size, _monsters[j].Variety?.Pushiness ?? 0, MonsterLands(j)));
                bodies.RemoveAll(o => Distance(o.Cell, a) > size + o.Size + ShoveRoom);
                if (Poe2Shove.Aside(new(FixedBody, a, size, pushiness), b, bodies) is not { } aside) return false;
                foreach (var (id, cell) in aside) ShoveNow(id, cell, t);
                return true;
            }, (cell, t) => m.Walk.PushedTo(cell, t)));
    }

    private void SwingTakesAlong(int monster, double at, SwingStruck struck)
    {
        if (!Poe2SwingPush.Enabled || !AreaPushes || _sweepStrike is not { } strike || strike.Monster != monster || _monsters[monster].Variety is not { } v
            || strike.Swing.Patterns.ElementAtOrDefault(strike.Pattern) is not { Push: not null, Keys.Length: > 0 } p) return;
        int pushiness = Poe2SwingPush.Pushiness(p, v.Pushiness);
        if (pushiness <= struck.Pushiness + Poe2Shove.Margin) return;
        var swing = strike.Swing;
        var reach = SweepReach(v);
        var facing = Poe2AnimationClock.SwingFacing(swing.Facing, v.MaximumAttackDistance);
        double lasts = Math.Max(swing.Lasts, 1e-3), begun = double.NaN, last = p.Keys[^1][0];
        int left = Poe2SwingPush.Limit(p);
        ScheduleAction(at, Frame);

        void Frame(double t)
        {
            if (!MonsterAlive(monster) || !struck.Goes(t) || left <= 0) return;
            var her = struck.Cell(t);
            var from = p.Stays ? swing.From : ActionCell(monster, swing.From, swing.Sequence, t);
            // The sweep is where it met her, and goes on from there at the swing's speed.
            if (double.IsNaN(begun))
                begun = Poe2AnimationClock.SweepProgress(p, facing, (her.X - from.X, her.Y - from.Y), reach.ActorScale, reach) is { } met
                    && Poe2AnimationClock.FractionAt(p.Keys, met) is { } fraction ? fraction : last;
            double share = begun + (t - at) * strike.Rate / lasts;
            var course = Poe2SwingPush.Course(p, her, from, facing, struck.Size, Poe2AnimationClock.ProgressAt(p.Keys, share), reach, left, (a, b) => struck.Opens(a, b, t, pushiness));
            if (course.Count > 0)
            {
                left -= course.Count;
                MonsterTrace?.Invoke(FormattableString.Invariant($"lab-swing-push {t:0.00} by 0x{MonsterId(monster):x} {swing.Key} {struck.Name} from {her.X},{her.Y} to {course[^1].X},{course[^1].Y}"));
                struck.Put(course[^1], t);
            }
            if (share < last) ScheduleAction(t + FrameMs / 1000.0, Frame);
        }
    }

    // One step of hers: onto ground wide enough for her, with whoever is in the way put aside by the swing's pushiness.
    private bool Opens((int X, int Y) a, (int X, int Y) b, double t, int pushiness)
    {
        if (_playerWalkable?.Invoke(b.X, b.Y) == false) return false;
        if (!PlayerBodiesEnabled) return true;
        var (end, shoved) = PlayerPushedPast(a, b, t, pushiness);
        if (end != b) return false;
        foreach (var (id, cell) in shoved) ShoveNow(id, cell, t);
        return true;
    }
}
