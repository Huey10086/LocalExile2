using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    /// <summary>An object the server sends closes the ground by its model's shape, as in the client (<see cref="GameServer.Data.Terrain.Generation.ObjectHull"/>).
    /// In every area: the client's walk grid was recorded in the High Templar's Estate (2026-12-27) and differed from ours at its four
    /// plinths only; the other areas have the client's rule, not a record. Game_POE2_SENT_HULLS=0 turns it off, a list of area ids turns it on in
    /// those only.</summary>
    internal static ServerLevelsPoe2.AreaData Poe2ClosedBySent(string remote, string area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<ServerObjectPoe2> sent) =>
        Poe2ClosedBySent(remote, area, layout, sent, Environment.GetEnvironmentVariable("Game_POE2_SENT_HULLS"));

    internal static ServerLevelsPoe2.AreaData Poe2ClosedBySent(string remote, string area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<ServerObjectPoe2> sent, string? wanted)
    {
        if (!Poe2SentHullsIn(area, wanted)) return layout;
        return Poe2Closed(remote, area, layout, layout.ClosedBy(sent));
    }

    /// <summary>The same for what the server places itself once the level's own objects are known: the shrines (the essences' crystals have a body
    /// instead). Those places are ours, so a captured grid lacks them too.</summary>
    internal static ServerLevelsPoe2.AreaData Poe2ClosedByPlaced(string remote, string area, ServerLevelsPoe2.AreaData layout, IEnumerable<ServerObjectPoe2> placed,
        Func<ServerObjectPoe2, ObjectHull?> closing, string? wanted) =>
        !Poe2SentHullsIn(area, wanted) ? layout : Poe2Closed(remote, area, layout, layout.ClosedUnder([.. placed.Select(closing).OfType<ObjectHull>()]));

    static ServerLevelsPoe2.AreaData Poe2Closed(string remote, string area, ServerLevelsPoe2.AreaData layout, ServerLevelsPoe2.AreaData closed)
    {
        if (closed != layout)
            Console.WriteLine($"[gateway] {remote} {area}: {closed.Cells!.Zip(layout.Cells!).Count(c => c.First == 0 && c.Second != 0)} cells closed by objects the server sends");
        return closed;
    }

    static bool Poe2SentHullsIn(string area, string? wanted) =>
        wanted is null or "" or "1" || wanted.Split(',', StringSplitOptions.TrimEntries).Contains(area, StringComparer.OrdinalIgnoreCase);

    /// <summary>The chests that stay a wall (<see cref="Poe2Chests.ClosingGround"/>) close the ground of a generated level: the 96 tombs of G2_4_3, as in the
    /// client's own whole map of it (lab, 2026-12-27, seed 1). A captured walk grid is the client's own, with what it had been sent.</summary>
    internal static ServerLevelsPoe2.AreaData Poe2ClosedByChests(string remote, string area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<ChestObjectPoe2> chests, Poe2Chests.Table table,
        Func<string, DoodadHull?> hullOf, string? wanted)
    {
        if (layout.Source != "generated" || !Poe2SentHullsIn(area, wanted)) return layout;
        var hulls = new List<ObjectHull>();
        foreach (var c in Poe2Chests.ClosingGround(chests, table))
            if (hullOf(c.Model!) is { } hull) hulls.Add(new(c.TypePath, hull, new PlacedDoodad(c.Model!, c.GridX, c.GridY, c.Rotation)));
        if (hulls.Count > 0) Console.WriteLine($"[gateway] {remote} {area}: {hulls.Count} chests close the ground");
        return layout.ClosedUnder(hulls);
    }

    /// <summary>On unless Game_POE2_STRONGBOX_WALLS=0: a strongbox is a wall, for the client (<see cref="ChestObjectPoe2.Blocking"/>) and in the server's grids alike.
    /// Not seen in the real client yet: Strongbox.ot says start_blocked, but that the official server switches it on is inferred.</summary>
    internal static bool Poe2StrongboxWalls { get; private set; } = Environment.GetEnvironmentVariable("Game_POE2_STRONGBOX_WALLS") != "0";

    /// <summary>The strongboxes close the ground, as the client does it for a TriggerableBlockage that is on with no section named (<c>0x142235dc0</c>: all of
    /// the model's, laid by <c>0x14218be80</c> like any other hull). They stay a wall when opened: nothing in their .ot lifts it. A box's place is ours,
    /// so no captured grid has it.</summary>
    internal static ServerLevelsPoe2.AreaData Poe2ClosedByStrongboxes(ServerLevelsPoe2.AreaData layout, IReadOnlyList<Poe2Strongboxes.Placed> boxes, Poe2Chests.Table table,
        Func<string, DoodadHull?> hullOf, bool on) => !on ? layout : layout.ClosedUnder([.. boxes.Select(b => Poe2Strongboxes.ObjectOf(b, table)).OfType<ChestObjectPoe2>()
            .Select(c => c.Model is { } model && hullOf(model) is { } hull ? new ObjectHull(c.TypePath, hull, new PlacedDoodad(model, c.GridX, c.GridY, c.Rotation)) : null).OfType<ObjectHull>()]);

    static ServerLevelsPoe2.AreaData Poe2ClosedByStrongboxes(ServerLevelsPoe2.AreaData layout, IReadOnlyList<Poe2Strongboxes.Placed> boxes) =>
        Poe2StrongboxWalls ? Poe2ClosedByStrongboxes(layout, boxes, Poe2ChestTable.Value, ServerLevelsPoe2.HullOf, true) : layout;

    /// <summary>The level's own chests and the quest's, as far as this server sends them: placed the same at every entry.</summary>
    internal static IReadOnlyList<ChestObjectPoe2> Poe2StandingChests(IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerLevelsPoe2.AreaData layout, Poe2Chests.Table table, bool chests, bool quests) =>
        [.. chests ? Poe2Chests.FromLevel(Poe2ChestPlaces(objects, layout), table, new Random(0)) : [],
            .. quests ? Poe2QuestObjects.ChestsIn(Poe2QuestChestPlaces(layout)).Select(p => p with { Type = Poe2QuestObjects.ChestTemplate(p.Type) }).Where(p => table.Types.TryGetValue(p.Type, out var t) && Poe2Chests.Writable(t))
                .Select(p => Poe2Chests.Of(table.Types[p.Type], p.X, p.Y, p.Rotation)) : []];
}
