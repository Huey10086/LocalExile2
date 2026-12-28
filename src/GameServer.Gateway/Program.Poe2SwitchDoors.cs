using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    // Each area instance's used switches, kept while the Gateway runs, as Poe2UsedShrines.
    static readonly ConcurrentDictionary<(string Instance, string Switch), bool> Poe2UsedSwitches = new();

    internal static IReadOnlySet<string> Poe2SwitchesUsed(string instanceKey) =>
        Poe2UsedSwitches.Keys.Where(k => k.Instance == instanceKey).Select(k => k.Switch).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The shut doors (<see cref="Poe2SwitchDoors"/>) close the ground, as the client does it for a TriggerableBlockage that is on
    /// (<see cref="Poe2ClosedByStrongboxes(ServerLevelsPoe2.AreaData, IReadOnlyList{Poe2Strongboxes.Placed}, Poe2Chests.Table, Func{string, DoodadHull?}, bool)"/>).
    /// A door whose Hull is unknown here, or any with the blockers off (Game_POE2_QUEST_BLOCKERS=0), is sent not blocking: both sides agree.</summary>
    internal static (ServerLevelsPoe2.AreaData Layout, IReadOnlyList<ServerObjectPoe2> Objects, IReadOnlyList<Poe2DoorGround> Doors) Poe2ClosedByDoors(
        ServerLevelsPoe2.AreaData layout, IReadOnlyList<ServerObjectPoe2> objects, Func<string, DoodadHull?> hullOf, bool on)
    {
        if (!objects.Any(o => o.Shut)) return (layout, objects, []);
        var hulls = new List<ObjectHull>();
        var sent = objects.ToArray();
        for (int i = 0; i < sent.Length; i++)
        {
            if (!sent[i].Shut) continue;
            if (on && layout.Cells is not null && sent[i].Model is { } model && hullOf(model) is { } hull)
                hulls.Add(new(sent[i].TypePath, hull, new PlacedDoodad(model, sent[i].GridX, sent[i].GridY, sent[i].Rotation, sent[i].Pose?.Scale ?? 1, sent[i].Pose?.Mirror ?? false)));
            else sent[i] = sent[i] with { Shut = false };
        }
        var (closed, doors) = layout.ClosedByDoors(hulls);
        return (closed, sent, doors);
    }
}
