using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Monsters a room's own spawner object brings (the object is server_only: a name, a place, an angle). The Mud Burrow's
/// <c>MudGolemSpawnerBase&lt;clip&gt;</c>, recorded on the official server (2026-12-27, build 1.0.1): on each of the twelve that came into sight stood one
/// Mud Simulacrum of normal rarity (<see cref="MudGolem"/>), at the spawner's own cell, in the stance whose <c>ChangeToStance1</c> is the clip the
/// spawner's name ends in (<c>01_02</c>: <c>emerge_slam_v01_02</c>), frozen in it (<c>encase_at_start</c>). It came out as she got within 30 cells
/// (seven of seven at 28.2 to 29.7, the nearest she had been before 28.6 to 30.3), in place, for the clip's 3.7 s.
/// <c>Game_POE2_ROOM_SPAWNERS=0</c> leaves them out.
/// </summary>
public static class Poe2RoomSpawners
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROOM_SPAWNERS") != "0";

    public const string MudGolem = "Metadata/Monsters/MudGolem/MudGolemWetEncased1";
    public const string MudGolemSpawner = "Metadata/Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase";
    public const int MudGolemRisesAt = 30;

    // MudGolem.act's stances by the clip that ends each, in the file's order (MudGolemWallEncased.ot plays the same clips).
    private static readonly string[] MudGolemClips = ["01_02", "01_06", "02_011", "02_03", "04_01"];

    /// <summary>What a spawner places, in which stance (its name and its place among the ACT's), and from how near it wakes.</summary>
    public sealed record Spawned(Poe2Areas.PlacedObject Monster, string Stance, byte Number, int RisesAt);

    public static IReadOnlyList<Spawned> In(IEnumerable<Poe2Areas.PlacedObject> objects) =>
        [.. from o in objects
            where o.Type.StartsWith(MudGolemSpawner, StringComparison.OrdinalIgnoreCase)
            let n = Array.IndexOf(MudGolemClips, o.Type[MudGolemSpawner.Length..])
            where n >= 0
            select new Spawned(new(MudGolem, null, o.Room, o.X, o.Y, o.Rotation), $"stance{n + 2}", (byte)(n + 1), MudGolemRisesAt)];

    /// <summary>How such a monster waits: visible in its stance until its ChangeToStance1.</summary>
    public static Poe2MonsterEmerge.Entry Wait { get; } = new("ChangeToStance1", 5831, 5831, Via: Poe2MonsterEmerge.ViaPose, OnTransition: true);
}
