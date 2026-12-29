namespace GameServer.Core.Protocol.Instance;

// How a hit on a monster becomes a whole number: each type's part is rounded down once, after everything that changes it (resistances,
// armour, shock, curses, Toughness), and the parts are added. Recorded on the official server, 28 Dec, 1.0.1: all 572 different hits
// lie within a point of the range this gives; rounded after the resistances and again after the shock, three lie two or three points under
// (RecordedHitsPoe2Tests). Damage over time and hits on the player are not covered by that recording and keep their own rounding.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a hit's types are rounded down once each (env <c>Game_POE2_TYPES_ROUNDED_DOWN=0</c>: the sum rounded after each step).</summary>
    public static bool TypesRoundedDown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TYPES_ROUNDED_DOWN") != "0";

    // The attack's roll before it was made whole, over the whole one: what a target or the projectile's way adds is worked out as a share of
    // the hit, and as a share of the whole number it would take that rounding along, as often as the addition has the hit. 1 where the range
    // is another than the player's stats give (a hit that deals a share of the damage).
    private static double Unrounded(AttackUse? use, int set, DamagePoe2? ends, int whole, double at, int minimum, int maximum)
    {
        if (!TypesRoundedDown || whole <= 0) return 1;
        if (ends is { Total: > 0 } picked) return picked.Total / whole;
        return use?.TypedOf(set) is { } typed && typed.Whole == (minimum, maximum) && typed.At(at).Total is > 0 and var exact ? exact / whole : 1;
    }

    // The exact parts of the hit that DamageMonster is given next, as WholeHit of their sum.
    private DamagePoe2? _exactParts;

    // DamageMonster with the exact parts of the hit. Its messages are made at once, so that nothing else takes the parts.
    private List<byte[]> WithParts(DamagePoe2 parts, Func<IEnumerable<byte[]>> damage)
    {
        var before = _exactParts;
        _exactParts = parts;
        try { return damage().ToList(); }
        finally { _exactParts = before; }
    }

    private DamagePoe2? TakeExactParts(int damage)
    {
        var parts = _exactParts;
        _exactParts = null;
        return parts is { } p && WholeHit(p.Total) == damage ? p : null;     // another damage than the one the parts were told for: not its parts
    }

    // The parts after `factor`, each rounded down; a hit that does damage does at least 1, as WholeHit.
    internal static int WholeParts(DamagePoe2 parts, double factor)
    {
        double whole = 0;
        foreach (var t in DamagePoe2.Types) whole += Math.Floor(parts[t] * factor + 1e-6);     // 1e-6: 75 x 1.2 is 90, not 89.99
        return parts.Total * factor <= 0 ? 0 : (int)Math.Clamp(whole, 1, int.MaxValue);
    }
}
