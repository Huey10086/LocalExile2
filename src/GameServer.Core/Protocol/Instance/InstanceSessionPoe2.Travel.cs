using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Travel out of the later acts' towns (PORTING-POE2.md, wave 90; <see cref="Poe2Travel"/>, only with
/// Game_POE2_LATER_ACTS=1): the caravan's stop picked on the World panel (C→S 0x143) and a World panel pin of one of the
/// town's own connections (C→S 0x5b without that area's waypoint). Either sends the change area (0x2f1) as an exit does:
/// the transfer arrives by the destination's exit back to the town.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the caravan's stops and the towns' connections can be travelled to (Game_POE2_LATER_ACTS=1).</summary>
    public bool LaterActsTravel { get; init; }

    /// <summary>Why the last travel request was refused (for the Gateway's log), or null.</summary>
    public string? TravelRefused { get; private set; }

    private string? _travelNote;

    /// <summary>What a town's travel did about missing quest flags (<see cref="Poe2Travel.Gate"/>), once, for the Gateway's log.</summary>
    public string? TakeTravelNote() { lock (_lock) return Interlocked.Exchange(ref _travelNote, null); }

    // Whether the character may go there from this town; the reason is kept for the log.
    private bool GateOpen(Poe2Areas.Area to)
    {
        (bool open, _travelNote) = Poe2Travel.Gate(_area!, to, _questFlags, _quests.EnteredFlags);
        TravelRefused = open ? null : _travelNote;
        return open;
    }

    private static string NotServed(string area) => $"{area} is not served (Game_POE2_LATER_ACTS, Game_POE2_ENDGAME)";

    /// <summary>The caravan stop the player took last (CaravanStops row): set with the change area, or with the player still aboard
    /// (<see cref="Poe2Travel.StaysAboard"/>); null before. <see cref="OnCaravanStop"/> gets its area, to save.</summary>
    public int? CaravanStopTaken { get; private set; }

    /// <summary>Gets the area of each caravan stop taken (<see cref="Accounts.Character.Poe2CaravanStop"/>).</summary>
    public Action<string>? OnCaravanStop { get; init; }

    private IReadOnlyList<byte[]>? HandleTravel(ReadOnlySpan<byte> message)
    {
        if (Poe2Travel.ReadCaravanStop(message) is not int stop) return null;
        if (!LaterActsTravel) return [];
        if (LeavingTo is not null) return [];
        if (Poe2Travel.StaysAboard(_area, stop) is { } aboard)
        {
            // The way out made on entry leads to the stop the caravan has left: not taken any more (ExitIndex). It stays drawn.
            (CaravanStopTaken, _exitWalk, TravelRefused) = (stop, null, null);
            OnCaravanStop?.Invoke(aboard.Area);
            return [.. CaravanStopFlags(stop)];
        }
        var (to, why) = Poe2Travel.CaravanDestination(_area, stop, _questFlags);
        if (to is null)
        {
            TravelRefused = why;
            return [];
        }
        if (!GateOpen(to)) return [];
        (LeavingTo, LeavingAtWaypoint, CaravanStopTaken, TravelRefused) = (to.Hash, false, stop, null);
        OnCaravanStop?.Invoke(to.Id);
        return [.. CaravanStopFlags(stop), InstanceProtocolPoe2.ChangeArea(to.Hash)];   // wave 103: InSandstormTown ...
    }

    // Where the player stood when an option opened the World panel as the ship's ("Set Sail": SendOpenScreen( WaypointScreen, 0, 3 )).
    // It holds until they walk or use something else: the client closes the panel for a walk.
    private (int X, int Y)? _shipPanelAt;

    // A World panel pin without the destination's waypoint: one of the town's own connections (Poe2Travel.TownConnection), or
    // from the ship's panel, at whatever dock, one of the port's (Poe2Travel.ShipDestination).
    private IReadOnlyList<byte[]>? TownTravel(InstanceWaypointsPoe2.Travel travel)
    {
        if (!LaterActsTravel) return null;
        var to = Poe2Travel.TownConnection(_area, travel.AreaHash16);
        if (to is null && _shipPanelAt is { } at && at == Walk.Cell(observationTime)) to = Poe2Travel.ShipDestination(_area, travel.AreaHash16);
        if (to is null) return null;
        if (!GateOpen(to)) return [];
        (LeavingTo, LeavingAtWaypoint) = (to.Hash, false);
        return [InstanceProtocolPoe2.ChangeArea(to.Hash)];
    }

    private IReadOnlyList<byte[]> NoWayTo(InstanceWaypointsPoe2.Travel travel)
    {
        TravelRefused = $"no active waypoint and no way from {_area?.Id ?? "here"} to {Poe2Areas.ByHash(travel.AreaHash16)?.Id ?? $"area 0x{travel.AreaHash16:x4}"}";
        return [];
    }
}
