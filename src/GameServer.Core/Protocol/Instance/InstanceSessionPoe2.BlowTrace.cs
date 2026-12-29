using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lab's line for a blow of a monster or boss at the player, at the moment the server decides it, also when it misses
/// (<see cref="MonsterTrace"/>; nothing is made or sent without it, and no rule reads it): "blow 0x&lt;monster&gt; &lt;skill&gt;
/// seq=&lt;action, or -&gt; kind=&lt;melee|shape|circle|shot&gt; at=&lt;x,y&gt; shape=&lt;reach|circle|sector|rect|ring|cone|line|path|other&gt;
/// r=&lt;cells&gt; w=&lt;width or inner radius&gt; arc=&lt;degrees&gt; dir=&lt;dx,dy&gt; grow=&lt;ms after the contact&gt; her=&lt;x,y&gt; inside=&lt;0|1&gt;
/// result=&lt;hit|evaded|blocked|rolled|scene|immune|dot|volley|spared|none|out&gt;". What a slack adds is in r. A shot that ends
/// without a hit has the nearest it came to the player in r; "volley": another shot of the same volley had struck already.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>What a blow's line says of its shape (cells, degrees).</summary>
    internal readonly record struct BlowShape(string Kind, string Shape, (double X, double Y) At, double Radius, double Width = 0,
        double Arc = 0, (double X, double Y) Way = default, double Grow = 0)
    {
        internal static BlowShape Of(Poe2GeometryAttack.Cast c, double seconds) => new("shape",
            c.Data.Shape switch { 1 => "circle", 2 => "sector", 3 => "rect", 4 => "ring", _ => "other" }, c.Centre,
            c.Data.Shape == 3 ? c.Length : c.Radius, c.Data.Shape switch { 3 => c.Width, 4 => c.Inner, _ => 0 },
            c.Data.Shape is 2 or 4 ? c.Arc * 180 / Math.PI : 0, c.Direction, seconds * 1000);
    }

    // Lab only, the line of HitMonster and SpellHitTraced for a skill whose hits go by neither.
    private void TraceHit(int i, string effect, (int X, int Y) from, int before, double now)
    {
        if (MonsterTrace is not { } trace || before <= 0) return;
        var (at, her) = (MonsterCell(i, now), PlayerCellAt(now));
        trace($"lab-hit {MonsterId(i)} by {effect} actor {PlayerId} from {from.X},{from.Y} at {at.X},{at.Y} her {her.X},{her.Y} life {before}->{_monsterLife[i]}");
    }

    // Lab only: both lines of a hit by KindRoll, which DamageMonster weakens as a whole: each type has its share of the life lost
    // (of a hit that kills, what was rolled).
    private void TraceKindHit(int i, string effect, (int X, int Y) from, IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, int before, double now)
    {
        if (MonsterTrace is null || before <= 0) return;
        double sum = rolled.Sum(r => (double)r.Amount), taken = sum > 0 && _monsterLife[i] > 0 ? (before - _monsterLife[i]) / sum : 1;
        TraceParts(i, DamagePoe2.From(e => rolled.Where(r => TypeOf(r.Type) == e).Sum(r => r.Amount * taken)), LastSpellCritical);
        TraceHit(i, effect, from, before, now);
    }

    // What became of the hit just dealt: DamagePlayer leaves LastDefence None where it stops before the defences.
    private string BlowResult(double now) => LastDefence != DefenceOutcome.None ? LastDefence.ToString().ToLowerInvariant()
        : InScene(now) ? "scene" : CannotBeDamaged ? "immune" : "none";

    internal void TraceBlow(int i, string? skill, ushort? sequence, in BlowShape shape, double now, bool inside, string? result = null)
    {
        if (MonsterTrace is not { } trace) return;
        var her = Walk.Cell(now);
        string seq = sequence is { } s && s != NoActionSequence ? s.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-";
        trace(FormattableString.Invariant($"blow 0x{MonsterId(i):x} {skill ?? (shape.Kind == "melee" ? "melee" : "?")} seq={seq} kind={shape.Kind} at={shape.At.X:0.##},{shape.At.Y:0.##} shape={shape.Shape} r={shape.Radius:0.##} w={shape.Width:0.##} arc={shape.Arc:0.##} dir={shape.Way.X:0.###},{shape.Way.Y:0.###} grow={shape.Grow:0} her={her.X},{her.Y} inside={(inside ? 1 : 0)} result={result ?? (inside ? BlowResult(now) : "out")}"));
    }

    // A swept swing that is over without having come to the player (each swing once).
    private void TraceSweepMissed(int i, MonsterState s, SweptSwing swing, double now)
    {
        if (MonsterTrace is null || s.SwingTarget is not null || s.BlowTold == s.SwingSequence) return;
        s.BlowTold = s.SwingSequence;
        TraceBlow(i, _monsters[i].Attack?.Effect, s.SwingSequence, new("melee", "reach", swing.From, MonsterReach(i) + DodgeSlack), now, inside: false);
    }

    private void TraceShot(MonsterShot shot, (double X, double Y) from, double radius, double now, bool inside, string? result = null)
    {
        if (MonsterTrace is null) return;
        TraceBlow(shot.Monster, shot.Attack.Effect ?? shot.Attack.Projectile?.Id, shot.Sequence, new("shot", "path", from, radius, Way: (shot.Ux, shot.Uy)), now, inside, result);
    }

    // Lab only, the same line for a hit of one of the player's minions: by "minion:" and its type, the actor is the minion.
    private void TraceMinionHit(Minion m, int i, int before, double now)
    {
        if (MonsterTrace is not { } trace || before <= 0) return;
        var (from, at, her) = (m.Walk.Cell(now), MonsterCell(i, now), PlayerCellAt(now));
        trace($"lab-hit {MonsterId(i)} by minion:{m.Monster.VarietyId.Split('/')[^1]} actor {m.Id} from {from.X},{from.Y} at {at.X},{at.Y} her {her.X},{her.Y} life {before}->{_monsterLife[i]}");
    }

    // Lab only: what the hit whose "lab-hit" line follows takes of each type after the defences, and whether it is critical.
    private void TraceParts(int i, DamagePoe2 parts, bool critical) =>
        MonsterTrace?.Invoke(FormattableString.Invariant($"lab-part {MonsterId(i)} {parts.Physical:0.##} {parts.Fire:0.##} {parts.Cold:0.##} {parts.Lightning:0.##} {parts.Chaos:0.##} {(critical ? 1 : 0)}"));

    // Lab only: the area by which the i-th monster was last reached, for the trace of the hit that follows (TraceArea). Of a
    // cone the radius is its length, of a line or a square half its width.
    private readonly Dictionary<int, (double X, double Y, double Radius, double At)> _reachedBy = [];

    private bool ReachedNow(bool inside, int i, double x, double y, double radius, double now)
    {
        if (inside && MonsterTrace is not null) _reachedBy[i] = (x, y, radius, now);
        return inside;
    }

    // Lab only, before the line of a hit: the circle that reached the monster at this moment, if one did.
    private void TraceArea(int i, double now)
    {
        if (_reachedBy.Remove(i, out var by) && by.At == now)
            MonsterTrace?.Invoke(FormattableString.Invariant($"lab-area {MonsterId(i)} {by.X:0.##} {by.Y:0.##} {by.Radius:0.###}"));
    }
}
