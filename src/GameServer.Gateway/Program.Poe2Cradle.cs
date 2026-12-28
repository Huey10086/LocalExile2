using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    // The Cradle arena is a separate island. Its transition art can stand off the
    // walk grid. Use the corresponding room's telepad for the trigger and landing.
    internal static IReadOnlyList<AreaTransitionObjectPoe2> CradleArenaExits(Poe2Areas.Area area,
        ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        if (area.Id != "G5_13" || layout.Source != "generated" || layout.Objects is not { } objects ||
            layout.Walkable is not { } walk) return exits;

        static int Distance(int x, int y, int u, int v) => Math.Max(Math.Abs(x - u), Math.Abs(y - v));
        const int clearance = 2 * InstanceSessionPoe2.ExitReach;
        Poe2RoomPoint? Pad(string suffix)
        {
            const string path = "Metadata/Terrain/Gallows/Act5/5_13/Objects/AreaTransition_";
            var anchors = objects.Where(o => o.Type == path + suffix).Take(2).ToArray();
            if (anchors.Length != 1 || string.IsNullOrEmpty(anchors[0].Room)) return null;
            var anchor = anchors[0];
            var pads = layout.Points.Where(p => p.Room == anchor.Room && p.Name == "telepad" &&
                Distance(p.X, p.Y, anchor.X, anchor.Y) <= 32).Take(2).ToArray();
            if (pads.Length != 1) return null;
            var pad = pads[0];
            return walk(pad.X, pad.Y) && !exits.Any(e => Distance(e.GridX, e.GridY, pad.X, pad.Y) <= clearance)
                ? pad : null;
        }

        var a = Pad("Arena");
        var b = Pad("ArenaExit");
        if (a is null || b is null || a.Room == b.Room || Distance(a.X, a.Y, b.X, b.Y) <= clearance)
            return exits;
        return [.. exits,
            new(a.X, a.Y, area.Hash, Rotation: a.Angle, InAreaTarget: (b.X, b.Y)),
            new(b.X, b.Y, area.Hash, Rotation: b.Angle, InAreaTarget: (a.X, a.Y))];
    }
}
