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
}
