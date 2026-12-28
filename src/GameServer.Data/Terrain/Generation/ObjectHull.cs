namespace GameServer.Data.Terrain.Generation;

/// <summary>A placed server object whose model closes the ground once the client has the object: its type, its <c>Hull</c> and where it
/// stands. The level's own doodads are in the grids already (<see cref="DoodadStage"/>); these are not, for the client closes the
/// ground only for what the server sends.
/// <para>Read in build 27491293. An object that is made and has no TriggerableBlockage gets the flag +0x188 (<c>0x1421df83d</c>), and
/// one whose Positioned type is static (type +0x21) lays its model's Hull over the grids (<c>0x14218be80</c>), whatever its states say: no
/// state of it is asked. A type with a TriggerableBlockage closes the ground only while that is on (<c>0x142235dc0</c>), by
/// sections: those are left out (<see cref="DoodadStage.HullsOf"/>).</para></summary>
public sealed record ObjectHull(string Type, DoodadHull Hull, PlacedDoodad At);

public sealed partial class Walkability
{
    Walkability(int w, int h, byte[] walk, byte[] projectile) => (Width, Height, Walk, Projectile) = (w, h, walk, projectile);

    /// <summary>Lays an object's hull over the grids as the client does: the walk grid takes its walk and its projectile shapes, the
    /// projectile grid the projectile shapes alone (<c>0x14218be80</c>: the counter of the shapes goes on from the layer's number,
    /// <c>0x14218c089</c>). A shot flies over a plinth that stops a walk.</summary>
    public static void Close(ObjectHull o, byte[] walk, byte[]? projectile, int width, int height) =>
        new Walkability(width, height, walk, projectile ?? new byte[walk.Length]).Stamp(o.Hull, o.At, ownShapes: true);
}
