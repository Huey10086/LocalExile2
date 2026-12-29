using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed record Poe2TrialRoom(string Kind, Cell Entry, Cell Centre, IReadOnlyList<Cell> Objectives, IReadOnlyList<Cell> Spawns)
{
    /// <summary>Only present on the local, branching expedition. Zero is a valid terrain seed.</summary>
    public uint? RouteSeed { get; init; }
    public IReadOnlyList<Cell> Traps { get; init; } = [];
    public IReadOnlyList<Cell> Waypoints { get; init; } = [];

    public IReadOnlyList<Cell> Guards => Kind switch
    {
        "ritual" => Objectives,
        "lair" => [.. Objectives.Skip(1)],
        _ => [.. Spawns.Take(Kind == "endure" ? 8 : 4)]
    };
    public static string Slot(int room, int slot) => $"sekhemas/room/{room}/{slot}";
    public static bool IsGuard(string? placement) => placement?.StartsWith("sekhemas/room/", StringComparison.Ordinal) == true;
}
