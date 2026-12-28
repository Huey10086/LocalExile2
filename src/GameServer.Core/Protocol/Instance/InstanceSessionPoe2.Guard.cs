namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Guard (KeywordPopups row 361): it takes the damage of hits before the energy shield and life, until it is used up or
/// its time is over; one at a time, at most 200 % of the maximum life. A charm's "Also grants {0} Guard" lasts as long as the
/// charm's effect. The client's buff (BuffDefinitions row 2134, name "Guard") carries the amount as the one value of its
/// trailing list: its DamageAbsorptionBuff wants at least one (0x14245c26d) and gives the first as the number to show (0x14245c460). With
/// an empty list that read ended the client (Vanguard, 2026-12-26). The number shown does not go down with the Guard: no message for that is known.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string GuardBuff = "guard_flask_damage_absorption";

    private int _guard;
    private double _guardUntil = double.NegativeInfinity, _guardSeconds;

    /// <summary>The Guard the player has left.</summary>
    public int PlayerGuard(double now) { lock (_lock) return now < _guardUntil ? _guard : 0; }

    // "If you gain Guard when you already have it, whichever buff has the higher magnitude will be kept, and that buff's duration
    // will be refreshed by an amount proportional to the magnitude of the discarded buff, but not to longer than its original
    // duration." Ours: the share is discarded / kept of the discarded one's time.
    private IEnumerable<byte[]> GainGuard(int amount, double seconds, double now)
    {
        seconds = BuffSeconds(GuardBuff, seconds);
        // "Maximum amount of Guard is based on maximum Energy Shield instead".
        if (Guarded(PlayerGuard(now), _guardUntil - now, _guardSeconds, Math.Min(amount, 2 * (WornFlag("maximum_guard_is_based_on_energy_shield") ? _maximumEnergyShield : _maximumLife)), seconds) is not { } given) return [];
        (_guard, _guardSeconds, _guardUntil) = (given.Amount, given.Original, now + given.Left);
        return ApplyBuff(PlayerId, GuardBuff, given.Left, now, data: [(uint)given.Amount], real: true);
    }

    // The Guard there is after a gain: its amount, the time it was given for and the time it has left. Null when nothing is gained.
    private static (int Amount, double Original, double Left)? Guarded(int had, double left, double hadSeconds, int amount, double seconds)
    {
        if (amount <= 0 || seconds <= 0) return null;
        if (had <= 0) return (amount, seconds, seconds);
        (int kept, int gone, double original, double time, double other) = had >= amount ? (had, amount, hadSeconds, left, seconds) : (amount, had, seconds, seconds, left);
        return (kept, original, Math.Min(original, time + other * gone / kept));
    }

    // What of a hit the Guard does not take.
    private int GuardTakes(ref int damage, double now)
    {
        int taken = Math.Min(PlayerGuard(now), Math.Max(0, damage));
        damage -= taken;
        _guard -= taken;
        return taken;
    }
}
