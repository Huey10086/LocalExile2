using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Flameblast on a Solar Orb: "Flameblast can target a Solar Orb to be centred on the Orb instead of your location." The client looks for the orb
/// itself as the channel starts (FlameblastChannelled's 0x141ce9a20, 0x141ce9e10), pauses it and lets it go on when the channel ends
/// (0x141727320, SolarOrb's 0x1416eac20), so no message names it: the server keeps to the same rules.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The orb is within 24 cells (0x240 squared) of the aim moved by (-5, -5). With Player +0x44f at 2 or 3 the client takes the orb
    /// that lies best in the aim's direction within 96 cells instead; for a gamepad
    /// (<see cref="PlayerInputPoe2"/>) this server does not follow that yet.</summary>
    private const int OrbAimCellsSquared = 0x240, OrbAimShift = -5, OrbRangeSlack = 10;

    private SpellOrbState? _channelOrb;

    /// <summary>The cell of the orb the held Flameblast is on (tests).</summary>
    public (int X, int Y)? FlameblastOrb { get { lock (_lock) return _channelOrb?.Centre; } }

    // The nearest of the player's Solar Orbs at the aim that nothing stands before.
    private SpellOrbState? OrbAimedAt((int X, int Y) from, (int X, int Y) aim)
    {
        int Off(SpellOrbState o) => (o.Centre.X - aim.X - OrbAimShift) * (o.Centre.X - aim.X - OrbAimShift) + (o.Centre.Y - aim.Y - OrbAimShift) * (o.Centre.Y - aim.Y - OrbAimShift);
        return _spellOrbs.Where(o => o.Pulse is not null && Off(o) <= OrbAimCellsSquared && OrbInSight(from, o)).MinBy(Off);
    }

    private bool OrbInSight((int X, int Y) from, SpellOrbState orb) => ShotOpen() is not { } open || GridPath.Clear(open, from, orb.Centre);

    private void FlameblastStarts(SpellCast c, double now)
    {
        LetOrbGoOn(now);
        if (c.Def.First.Stat("flameblast_maximum_stages") <= 0 || OrbAimedAt(c.Cast.From, c.Cast.AimCell) is not { } orb) return;
        _channelOrb = orb;
        orb.PausedAt = now;
        orb.Timing++;
    }

    // The channel ended: the next pulse is a whole period away, and the orb lives as much shorter as that one comes later.
    private void LetOrbGoOn(double now)
    {
        if (_channelOrb is not { } orb) return;
        _channelOrb = null;
        if (orb.Ended || orb.PausedAt is not double since) return;
        double clock = (since - orb.Zero) * 1000, next = clock + orb.PeriodMs;
        orb.EndMs += orb.NextMs - next;
        orb.Zero += now - since;
        orb.PausedAt = null;
        TimeSolarOrb(orb, next);
    }

    // Each frame: the channel goes when the orb is further than its range and 10 cells or out of sight (0x1417273f0); a channel that
    // ended without its burst lets the orb go on as well.
    private void FlameblastOrbTick(double now)
    {
        if (_channelOrb is not { } orb) return;
        if (_spellChannel is not { } channel || _playerLife <= 0) { LetOrbGoOn(now); return; }
        var from = Walk.Cell(now);
        if (Distance(from, orb.Centre) <= SpellActionRange(channel.Def) + OrbRangeSlack && OrbInSight(from, orb)) return;
        _held = null;
        _stormMessages.AddRange(ReleaseRegistered(now));
    }

    // A Solar Orb's pulses from the clock time `firstMs` on, and its end.
    private void TimeSolarOrb(SpellOrbState orb, double firstMs)
    {
        int timing = ++orb.Timing;
        orb.NextMs = firstMs;
        for (double t = firstMs; t <= orb.EndMs; t += orb.PeriodMs)
        {
            double following = t + orb.PeriodMs;
            Schedule(orb.Zero + t / 1000, at =>
            {
                if (orb.Ended || orb.Timing != timing) return [];
                orb.NextMs = following;
                return orb.Pulse!(at);
            });
        }
        Schedule(orb.Zero + orb.EndMs / 1000, at => { if (!orb.Ended && orb.Timing == timing) SpellOrbEnd(orb, at); return []; });
    }
}
