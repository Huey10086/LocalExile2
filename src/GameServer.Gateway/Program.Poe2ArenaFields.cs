using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    /// <summary>The ground that the force fields of the bosses' arenas close during the fight (InstanceSessionPoe2.ArenaDoors.cs), still open. The session
    /// gets grids of its own, for a generated level's serve other sessions too: who enters again finds them open, as his fight starts again.
    /// A door whose Hull is unknown here, or any with the blockers off (Game_POE2_QUEST_BLOCKERS=0), gets no field: both sides leave the ground open.
    /// <paramref name="own"/>: the layout's grids are the session's already (Poe2ClosedByDoors made them), and what opens a door writes into them.</summary>
    internal static (ServerLevelsPoe2.AreaData Layout, IReadOnlyList<Poe2FieldGround> Fields) Poe2ArenaFields(
        ServerLevelsPoe2.AreaData layout, IEnumerable<ServerObjectPoe2> objects, Func<string, DoodadHull?> hullOf, bool on, bool own = false)
    {
        if (!on || layout.Cells is null) return (layout, []);
        var doors = objects.Where(o => string.Equals(o.TypePath, InstanceSessionPoe2.BossForceFieldDoor, StringComparison.OrdinalIgnoreCase) && o.Model is not null)
            .Select(o => (Door: o, Hull: hullOf(o.Model!))).Where(d => d.Hull is not null).ToList();
        if (doors.Count == 0) return (layout, []);
        if (!own) layout = layout with { Cells = [.. layout.Cells], ShotCells = layout.ShotCells is { } level ? [.. level] : null };
        IReadOnlyList<byte[]> grids = layout.ShotCells is { } shots ? [layout.Cells!, shots] : [layout.Cells!];
        return (layout, [.. doors.Select(d =>
        {
            var placed = new PlacedDoodad(d.Door.Model!, d.Door.GridX, d.Door.GridY, d.Door.Rotation, d.Door.Pose?.Scale ?? 1, d.Door.Pose?.Mirror ?? false);
            return Poe2FieldGround.Of((placed.X, placed.Y), placed.Angle, LongerSide(d.Hull!, placed), layout.Width, grids,
                g => Walkability.Close(new(d.Door.TypePath, d.Hull!, placed), g[0], g.Count > 1 ? g[1] : null, layout.Width, layout.Height));
        })]);
    }

    /// <summary>The Hull of a door's model; null without the game files, whose absence stops nobody from entering a captured level.</summary>
    static DoodadHull? Poe2FieldHull(string model)
    {
        try { return ServerLevelsPoe2.HullOf(model); }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception) { return null; }
    }

    // The longer side of the cells a hull closes on open ground, with the 4 cells round them that it narrows.
    static int LongerSide(DoodadHull hull, PlacedDoodad placed)
    {
        const int side = 256;
        var ground = new byte[side * side];
        Array.Fill(ground, (byte)5);
        Walkability.Close(new("", hull, placed with { X = side / 2, Y = side / 2 }), ground, null, side, side);
        var cells = Enumerable.Range(0, ground.Length).Where(i => ground[i] < 5).ToList();
        return cells.Count == 0 ? 0 : Math.Max(cells.Max(i => i % side) - cells.Min(i => i % side), cells[^1] / side - cells[0] / side) + 1;
    }
}
