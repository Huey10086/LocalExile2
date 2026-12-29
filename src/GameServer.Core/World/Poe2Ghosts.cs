using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Makoru's ship in Kingsmarch (build 27491293). The ship is a room of its own beside the town; the town shows it at the pier
/// as a subscene (<c>4_town/Objects/TownSubsceneTop.ot</c>: <c>CreateSubsceneRoom( Town, 0,'1', 22,0 )</c>;
/// <c>TownSubsceneShip.ot</c>: <c>CreateSubsceneRoom( Ship, 1,'0', 14,0 )</c>: name, layer, layers seen, radius in tiles). The
/// pier has the ship's deck as ground too, at the same place relative to its anchor, and there the player walks: the people
/// drawn on it stand in the other room and cannot be clicked (seen 2026-12-25). Their <c>.ot</c> have the shared state
/// <c>ghost</c>, whose 1 hides the rendering (<c>create_state_ghost_1</c>), and <c>on_talk</c> of a ghost turns <c>next</c>, the
/// one that is drawn, as itself: a second object on the pier's deck, which only the server can create, to click on. The
/// boat's waypoint (<see cref="Poe2Travel.ShipWaypoint"/>) has the same state and is served the same way; it has no
/// <c>on_talk</c>, so nothing in its <c>.ot</c> reads <c>next</c>.
/// </summary>
public static class Poe2Ghosts
{
    public const string TownAnchor = "Metadata/Terrain/Gallows/Act4/4_town/Objects/TownSubsceneTop",
        ShipAnchor = "Metadata/Terrain/Gallows/Act4/4_town/Objects/TownSubsceneShip";

    /// <summary>The state that makes an object a ghost, and the variable its script finds the drawn one by.</summary>
    public const string State = "ghost", NextVariable = "next";

    // The ship's radius in cells (TownSubsceneShip.ot: 14 tiles of 23 cells).
    const int ShipRadius = 14 * 23;

    /// <summary>The ghosts of the area's served objects aboard, at the pier (none where the two anchors are not).</summary>
    public static IEnumerable<ServerObjectPoe2> Of(IReadOnlyList<Poe2Areas.PlacedObject> area, IReadOnlyList<ServerObjectPoe2> served)
    {
        if (area.FirstOrDefault(o => Is(o.Type, TownAnchor)) is not { } town || area.FirstOrDefault(o => Is(o.Type, ShipAnchor)) is not { } ship) yield break;
        foreach (var o in served)
            if (o.State(State) == 0 && Math.Abs(o.GridX - ship.X) <= ShipRadius && Math.Abs(o.GridY - ship.Y) <= ShipRadius)
                yield return o.WithDefault(State, 1) with { GridX = o.GridX + town.X - ship.X, GridY = o.GridY + town.Y - ship.Y, GhostOf = (o.GridX, o.GridY) };
    }

    static bool Is(string type, string other) => string.Equals(type, other, StringComparison.OrdinalIgnoreCase);
}
