using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    // The standalone deck has a rope ladder but no WorldAreas connection.
    // Use the pending transfer only for this character's current voyage.
    // After a fresh login without a transfer the port is the safe landing.
    internal static IReadOnlyList<AreaTransitionObjectPoe2> Poe2ShipExits(uint ticket, ushort hash,
        ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        if (!Poe2Travel.Enabled || Poe2Areas.ByHash(hash)?.Id != "G4_ship" || layout.Source != "generated"
            || layout.Objects is not { } objects || layout.Walkable is not { } walk ||
            Poe2Areas.ById("G4_town") is not { Town: true } port) return exits;
        var from = Poe2Areas.CameFrom.TryGetValue(ticket, out var arrival) && !arrival.ByPortal
            ? Poe2Areas.ByHash(arrival.From) : null;
        var destination = Poe2Travel.IsShore(from) ? from! : port;
        var ladders = objects.Where(o => o.Type == "Metadata/QuestObjects/Four_Act4/ShipRopeLadderTransition").Take(2).ToArray();
        if (ladders is not [var ladder] || !objects.Any(o => o.Room == ladder.Room &&
            o.Type == "Metadata/QuestObjects/Four_Act4/Dinghy")) return exits;
        var pads = layout.Points.Where(p => p.Name == "telepad" && p.Room == ladder.Room &&
            Math.Max(Math.Abs(p.X - ladder.X), Math.Abs(p.Y - ladder.Y)) <= 32 && walk(p.X, p.Y)).Take(2).ToArray();
        if (pads is not [var pad] || exits.Any(e => Math.Max(Math.Abs(e.GridX - pad.X),
            Math.Abs(e.GridY - pad.Y)) <= 2 * InstanceSessionPoe2.ExitReach)) return exits;
        return [.. exits, new(pad.X, pad.Y, destination.Hash, Rotation: pad.Angle)];
    }
}
