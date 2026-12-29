using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

// The PoE2 campaign past Act 1 (PORTING-POE2.md, wave 90): env Game_POE2_LATER_ACTS=1 serves every Act 2–4 and interlude
// area the level generator makes (wave 88), built from the game's WorldAreas (Poe2Campaign), with the Act 2 caravan's
// travel and the towns' World panel travel (Poe2Travel). Off by default: none of it has been seen live.
partial class Program
{
    internal static readonly bool Poe2LaterActsOn = Environment.GetEnvironmentVariable("Game_POE2_LATER_ACTS") == "1";

    // The caravan in the Hooded One's scene, so that the client lowers its side ramp (Poe2Travel.EntryScene; seen in the real
    // client on 2026-12-27): on unless Game_POE2_TOWN_SCENE=0. 1.0's messages only.
    static bool Poe2TownSceneOn = Environment.GetEnvironmentVariable("Game_POE2_TOWN_SCENE") != "0" && Poe2Build.Is100;

    // Reads WorldAreas, CaravanStops and QuestFlags from PoE2's game files (ServerLevelsPoe2's) and serves the areas; a
    // failure (no Bundles2, no Node) leaves Act 1 alone, logged.
    static void StartPoe2LaterActs()
    {
        if (!Poe2LaterActsOn) return;
        GameServer.Data.Terrain.Generation.Poe2Objects.LeagueObjectsOn = Poe2DesertedPost.Enabled;
        try { Console.WriteLine($"[gateway] {UsePoe2LaterActs(ServerLevelsPoe2.ReadGameFile)}"); }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception)
        {
            Console.WriteLine($"[gateway] Game_POE2_LATER_ACTS: the game's tables could not be read ({e.GetType().Name}: {e.Message.Split('\n')[0]}); Act 1 only");
        }
    }

    /// <summary>Serves the later acts read through <paramref name="read"/> (Poe2Campaign.Load) and turns on their travel;
    /// the line logged.</summary>
    internal static string UsePoe2LaterActs(Func<string, byte[]?> read)
    {
        var (areas, caravan) = Poe2Campaign.Load(read);
        if (TrialRoutesEnabled) IncludeTrialAreas(areas, read, TrialChallengesEnabled, TrialExpeditionsEnabled);
        Poe2Areas.ServeLaterActs(areas);
        Poe2Travel.Current = caravan;
        Poe2Travel.Enabled = true;
        var served = Poe2Areas.LaterActs;
        return $"Game_POE2_LATER_ACTS: {served.Count} areas past Act 1 served ({served.Count(a => a.Town)} towns: " +
               $"{string.Join(", ", served.Where(a => a.Town).Select(a => a.Id))}); caravan " +
               (caravan is null ? "none" : $"{caravan.Town} with {caravan.Stops.Count} stops");
    }

    /// <summary>The caravan town's exits (wave 90): Act 1's rules find none there (its ExitTransition objects are not
    /// plain exits), so one exit goes to the area the caravan is parked by (<see cref="Poe2CaravanStop"/>). None from the
    /// sandstorm (<see cref="Poe2Travel.StaysAboard"/>), which is no area.</summary>
    internal static IReadOnlyList<AreaTransitionObjectPoe2> Poe2CaravanExits(string remote, uint ticket, string? saved, ushort hash,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, IReadOnlyList<AreaTransitionObjectPoe2> exits)
    {
        if (Poe2CaravanStop(ticket, saved, hash) is not { } stop) return exits;
        var town = Poe2Areas.ByHash(hash)!;
        string? cameFrom = Poe2CameFrom(ticket);
        // Coming back from an area of the stop's other areas, the way out leads back there.
        string? by = cameFrom is not null && (stop.Area == cameFrom || stop.Also?.Contains(cameFrom) == true) ? cameFrom : stop.Area;
        if (Poe2Travel.CaravanExit(town, objects, by) is not { } exit)
        {
            Console.WriteLine($"[gateway] {remote} {town.Id}: caravan at stop {stop.Index} ({stop.Area}), but no way out to {by}");
            return exits;
        }
        Console.WriteLine($"[gateway] {remote} {town.Id}: caravan at stop {stop.Index} ({stop.Area}); its way out ({exit.GridX}, {exit.GridY}) → {by}");
        return [.. exits, exit];
    }

    static string? Poe2CameFrom(uint ticket) => Poe2Areas.CameFrom.TryGetValue(ticket, out var came) ? Poe2Areas.ByHash(came.From)?.Id : null;

    /// <summary>Where the caravan stands that a player enters: by the area the player comes from when that is a stop's, else by the
    /// stop saved with the character (<paramref name="saved"/>: the last one taken or entered from), else at the first. Null in any
    /// other area.</summary>
    internal static Poe2Travel.Stop? Poe2CaravanStop(uint ticket, string? saved, ushort hash) =>
        Poe2Travel.Enabled && Poe2Travel.Current is { } caravan && Poe2Areas.ByHash(hash)?.Id == caravan.Town
            ? caravan.Serving(Poe2CameFrom(ticket)) ?? caravan.By(saved) ?? caravan.At(0) : null;

    // The character with its caravan at the stop it enters it at: another one than the saved goes to Auth, and the flags of the
    // stops it has left (InSandstormTown) go before the area's objects are made.
    static Poe2Ticket Poe2EnterCaravan(string remote, uint id, Poe2Ticket ticket, ushort area, Poe2InventorySaves saves)
    {
        if (Poe2CaravanStop(id, ticket.CaravanStop, area) is not { } stop) return ticket;
        if (stop.Area != ticket.CaravanStop) SavePoe2CaravanStop(remote, saves, stop.Area);
        var left = Poe2Travel.Current!.FlagsLeft(stop, ticket.QuestFlags);
        if (left.Count == 0) return ticket;
        ticket = ticket with { QuestFlags = [.. ticket.QuestFlags.Except(left)] };
        SavePoe2List(remote, saves, "set_quest_flags", ticket.QuestFlags);
        return ticket;
    }

    // The stop's area goes to Auth ("set_caravan_stop") at each change.
    static void SavePoe2CaravanStop(string remote, Poe2InventorySaves saves, string area) =>
        saves.Report(new ControlRequest { Op = "set_caravan_stop", CaravanStop = area }, saved =>
        {
            if (!saved.Ok) Console.WriteLine($"[gateway] {remote} caravan stop not saved: {saved.Error ?? "no answer"}");
        });

    /// <summary>S→C 0x1e: the area the client generates, in the scene the character's flags call for
    /// (<see cref="Poe2Travel.EntryScene"/>: the caravan with its side ramp lowered), at the level of <paramref name="row"/>
    /// (<see cref="AreaInstancePoe2.For"/>; null: WorldAreas'). <paramref name="worldMapSeed"/> is what the client keeps the
    /// explored map by (<see cref="Poe2MapChecks"/>). The one Game_POE2_MAP_WORLD chooses goes first: the server's level is made with it.</summary>
    internal static AreaInstancePoe2 Poe2AreaInstance(ushort hash, uint seed, ulong instance, IEnumerable<string> flags,
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types, Poe2Areas.Area? row = null, uint worldMapSeed = 0) =>
        AreaInstancePoe2.For((uint)instance, hash, seed, row) with
        {
            WorldMapSeed = Poe2MapWorld.SeedOr(worldMapSeed),
            MiniQuestState = Poe2TownSceneOn ? Poe2Travel.EntryScene(row ?? Poe2Areas.ByHash(hash), Poe2QuestBlocking.WithClientMade(types), flags.ToHashSet(StringComparer.Ordinal)) : (byte)0,
        };

    /// <summary>The quest blockers of an area past Act 1 that the client makes itself (the caravan's side ramp): held by the
    /// session, never sent (<see cref="Poe2QuestBlocking.Held"/>). None without Game_POE2_LATER_ACTS=1 or with
    /// Game_POE2_QUEST_BLOCKERS=0.</summary>
    internal static IReadOnlyList<Poe2QuestBlocking.Held> Poe2HeldBlockers(string remote, ushort hash,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types)
    {
        if (!Poe2Travel.Enabled || !Poe2QuestBlocking.Enabled || Poe2Areas.ByHash(hash) is not { } area || Poe2Areas.Act1.Contains(area)) return [];
        var held = Poe2QuestBlocking.HeldIn(objects, Poe2QuestBlocking.WithClientMade(types));
        if (held.Count > 0)
            Console.WriteLine($"[gateway] {remote} {area.Id}: the client's own quest blockers " +
                string.Join(", ", held.Select(b => $"{b.Type.Split('/')[^1]} ({b.GridX}, {b.GridY})")));
        else if (area.Id == Poe2Travel.Current?.Town)
            Console.WriteLine($"[gateway] {remote} {area.Id}: no caravan blockers in {Poe2QuestObjects.DefaultPath}: the side ramp is not held closed " +
                              "(scripts/re/poe2/quest_objects.py)");
        return held;
    }
    // Wave 99: the later acts' NPCs, vendors and other server objects (data/poe2/server-objects-later.json), their
    // varieties and packs (monster-varieties-later.json, monster-packs-later.json), only with Game_POE2_LATER_ACTS=1; the
    // Act 1 files stay as they are and win for what both list. Game_POE2_LATER_OBJECTS: "all" (the default) sends every
    // one the server can write (ObjectLayoutsPoe2Tests reads each as the 1.0 client does), "live" only the later types
    // whose blob layout an Act 1 type has, "0" none of them.
    internal static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Poe2LaterObjectTypes(
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> act1, string path = Poe2ServerObjects.LaterPath, bool? on = null, string? mode = null)
    {
        mode ??= Environment.GetEnvironmentVariable("Game_POE2_LATER_OBJECTS") ?? "all";
        if (!(on ?? Poe2LaterActsOn) || mode == "0") return act1;
        var later = Poe2ServerObjects.LoadLater(path);
        if (later.Count == 0)
        {
            Console.WriteLine($"[gateway] Game_POE2_LATER_ACTS: no {path}: the later towns have no NPCs (scripts/re/poe2/server_objects.py with POE2_EXTRA_OBJECTS)");
            return act1;
        }
        var notes = new List<string>();
        var merged = Poe2ServerObjects.WithLater(act1, later, mode == "live", notes);
        foreach (var note in notes) Console.WriteLine($"[gateway] later objects: {note}");
        Poe2Shops.NpcShops = Poe2Shops.ShopsOf(merged.Values.Where(t => !act1.ContainsKey(t.Id)));
        Console.WriteLine($"[gateway] Game_POE2_LATER_ACTS: {merged.Count - act1.Count} object types past Act 1 ({path}, " +
                          $"Game_POE2_LATER_OBJECTS={mode}); {Poe2Shops.NpcShops.Count} vendors with their own shops");
        return merged;
    }

    internal static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2LaterVarieties(IReadOnlyDictionary<string, Poe2Monsters.Variety> act1)
    {
        if (!Poe2LaterActsOn) return act1;
        var later = Poe2Monsters.Load(Poe2Monsters.LaterPath);
        Console.WriteLine($"[gateway] Game_POE2_LATER_ACTS: {later.Count(v => !act1.ContainsKey(v.Key))} varieties past Act 1 from {Poe2Monsters.LaterPath}");
        return Poe2Monsters.WithLater(act1, later);
    }

    // The strongboxes' guards (monster-varieties-strongbox.json), not with Game_POE2_STRONGBOXES=0.
    internal static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2StrongboxVarieties(IReadOnlyDictionary<string, Poe2Monsters.Variety> others, bool? on = null) =>
        on ?? Poe2Strongboxes.Enabled ? Poe2Monsters.WithLater(others, Poe2Monsters.Load(Poe2Strongboxes.VarietiesPath)) : others;

    internal static IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> Poe2LaterPacks(IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> act1)
    {
        if (!Poe2LaterActsOn) return act1;
        var later = Poe2MonsterPacks.Load(Poe2MonsterPacks.LaterPath);
        Console.WriteLine($"[gateway] Game_POE2_LATER_ACTS: packs for {later.Count(a => !act1.ContainsKey(a.Key))} areas past Act 1 from {Poe2MonsterPacks.LaterPath}");
        return Poe2MonsterPacks.WithLater(act1, later);
    }

    // The generated level's "entranceK" points for Poe2Areas.Exits (wave 90), past Act 1 only: Act 1 keeps its rules.
    internal static IReadOnlyList<(string Room, int Index, int X, int Y)>? Poe2LaterEntrancePoints(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout) =>
        Poe2Travel.Enabled && !Poe2Areas.Act1.Contains(area) ? Poe2Campaign.EntrancePoints(layout.Points) : null;

    // Where a player arrives when Act 1's rules find no place in an area past Act 1 (Poe2Travel.FallbackArrival); null
    // otherwise (the camp's middle then, as before).
    static (int X, int Y)? Poe2LaterArrival(string remote, ushort hash, IReadOnlyList<AreaTransitionObjectPoe2> exits,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, Func<int, int, bool>? walkable)
    {
        if (!(Poe2Travel.Enabled || Poe2Endgame.Enabled) || Poe2Areas.ByHash(hash) is not { } area || Poe2Areas.Act1.Contains(area)) return null;
        if (Poe2Travel.FallbackArrival(objects, exits, walkable) is not { } at) return null;
        Console.WriteLine($"[gateway] {remote} arrives at ({at.X}, {at.Y}) in {area.Id} (no exit back: its portal, arrival marker, waypoint or first exit)");
        return at;
    }

    /// <summary>Where a player in an area past Act 1 that the server could not generate (no walk map, no objects, no way
    /// out: Agents/docs/re/011-level-generation.md, The campaign over 100 seeds) is sent at once: the first of its
    /// Poe2Travel.RescueTowns. An Act 1 area whose seed stops the generator
    /// (<see cref="ServerLevelsPoe2.AreaData.Failed"/>) sends its player to the camp. Null for any other area, also the hub and the
    /// endgame maps (<see cref="Poe2EndgameRescue"/>).</summary>
    internal static ushort? Poe2LaterRescue(string remote, ushort hash, ServerLevelsPoe2.AreaData layout)
    {
        if (layout.Failed && Poe2Areas.ByHash(hash) is { Town: false } act1 && Poe2Areas.Act1.Contains(act1))
        {
            Console.WriteLine($"[gateway] {remote} {act1.Id} was not generated (see the poe2 levels line): sending the player to G1_town");
            return Poe2Areas.ById("G1_town")!.Hash;
        }
        if (!Poe2Travel.Enabled || layout.Source != "none" || Poe2Areas.ByHash(hash) is not { } area || Poe2Areas.Act1.Contains(area)
            || Poe2Areas.EndgameAreas.Contains(area)) return null;
        if (Poe2Travel.RescueTowns(area) is not [var town, ..]) return null;
        Console.WriteLine($"[gateway] {remote} {area.Id} was not generated (see the poe2 levels line): sending the player to {town.Id}");
        return town.Hash;
    }
}
