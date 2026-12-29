namespace GameServer.Core.World;

/// <summary>One defender's shared attack evasion sequence. Critical confirmation is an independent random check
/// and must not advance this sequence. Times are seconds on the area's game clock.</summary>
public sealed class EvasionEntropy
{
    public int Value { get; private set; } = -1;
    public double LastAt { get; private set; } = double.NegativeInfinity;

    /// <summary>The value the client starts its own counter with (0x14232ede0): one step of the minimal standard generator (16807, by
    /// Schrage) from target id × 436 + the attacking action's sequence, modulo 100.</summary>
    public static int ClientStart(uint target, ushort sequence)
    {
        int seed = unchecked((int)(target * 436 + sequence)), high = seed / 127773;
        int next = unchecked(16807 * (seed - high * 127773) - 2836 * high);
        return (next < 0 ? next + int.MaxValue : next) % 100;
    }

    /// <param name="start">The value a new count starts with (<see cref="ClientStart"/>); null: any.</param>
    public bool Hits(int chance, double now, Random random, int? start = null)
    {
        if (Value < 0 || now - LastAt > 3.33 || now < LastAt) Value = start ?? random.Next(100);
        LastAt = now;
        Value += Math.Clamp(chance, 5, 100);
        if (Value < 100) return false;
        Value -= 100;
        return true;
    }

    /// <summary>A failed confirmation downgrades an already accepted critical attack to a normal hit.</summary>
    public static bool ConfirmsCritical(int chance, Random random) =>
        chance >= 100 || DamageModel.Hits(chance, random.Next(100));
}
